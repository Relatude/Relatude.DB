using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Relatude.DB.Datamodels;
using Relatude.DB.DataStores;
using Relatude.DB.Native.Models;
using Relatude.DB.NodeServer.Operations;
using Relatude.DB.Nodes;

namespace Relatude.DB.Agents.App;

/// <summary>How the application is doing: app_overview, logs and errors_recent.</summary>
public sealed partial class AppTools {
    static readonly TimeSpan countWait = TimeSpan.FromSeconds(1);

    async Task<object?> overview(AppToolContext ctx) {
        NodeStore? store = null;
        string? closed = null;
        try {
            store = await open(ctx.Cancellation);
        } catch (OperationRefusedException e) {
            closed = e.Message.Trim();
        }
        var server = Server();
        var at = container;
        var addresses = ctx.Http?.RequestServices.GetService<IServer>()?.Features.Get<IServerAddressesFeature>()?.Addresses.ToArray();
        var origin = ctx.Http == null ? addresses?.FirstOrDefault() : ctx.Http.Request.Scheme + "://" + ctx.Http.Request.Host;
        var errors = _errors.Get(warnings: false);
        return new {
            application = _environment.ApplicationName, environment = _environment.EnvironmentName, folder = _environment.ContentRootPath,
            startedUtc = Process.GetCurrentProcess().StartTime.ToUniversalTime(), addresses,
            adminUI = server == null || origin == null ? null : origin + server.ApiUrlRoot,
            database = new {
                name = at?.Settings.Name, state = at?.StateName ?? (_db.IsOpen ? "Open" : "Closed"), problem = closed,
                opening = at?.OpeningStep, percent = at?.GetOpeningProgress()?.ProgressPercentage,
                info = store == null ? null : infoOf(store),
            },
            types = store == null ? null : counts(store),
            languages = store == null ? null : languages(store),
            errors = new { count = errors.Sum(e => e.Count), last = errors.FirstOrDefault() is { } last ? new { last.LastUtc, last.Message, exception = last.Exception?.Split('\n')[0] } : null },
            // what the server said as it started, which explains a database that is not there
            startUp = store == null ? server?.GetStartUpLog().TakeLast(15).Select(l => l.Item2.Trim()) : null,
            guides = Guides.Topics.Select(t => t.Name),
        };
    }

    // a model of the application's types alone has none
    static string[]? languages(NodeStore store) =>
        store.Datamodel.NodeTypesByShortName.ContainsKey(nameof(ISystemCulture)) && store.Query<ISystemCulture>().Execute().Select(c => c.CultureCode).ToArray() is { Length: > 0 } codes ? codes : null;

    static object infoOf(NodeStore store) {
        var info = store.Datastore.GetInfo();
        return new { nodes = info.NodeCount, relations = info.RelationCount, logBytes = info.LogFileSize, tasksWaiting = info.QueuedTasksPending + info.QueuedTasksPendingPersisted };
    }

    /// <summary>The application's own types, each with its nodes, those of the types inheriting from it too, and its libraries' that have any; none counted while a write holds the database.</summary>
    static object counts(NodeStore store) {
        var all = QueryContext.AllContent.WithLockWait(countWait);
        var found = new SortedDictionary<string, object?>(StringComparer.Ordinal);
        foreach (var type in store.Datamodel.NodeTypes.Values.Where(t => !ModelDescription.IsNative(t))) {
            if (type.IsInnerNode) {
                if (!ModelDescription.IsLibrary(type)) found[type.FullName] = "embedded in other nodes";
                continue;
            }
            try {
                var count = store.QueryType(type.Id, all).Count();
                if (count > 0 || !ModelDescription.IsLibrary(type)) found[type.FullName] = count;
            } catch (Exception e) when (e is not OperationCanceledException) {
                found[type.FullName] = null;
            }
        }
        return found;
    }

    async Task<object?> logs(AppToolContext ctx) {
        // a container has its logs when its database did not open, too
        var logger = container?.GetLogger() ?? (await open(ctx.Cancellation)).Datastore.Logger;
        var key = ToolJson.Text(ctx.Arguments, "log");
        if (string.IsNullOrWhiteSpace(key)) return new { logs = await LogReader.ReadAsync(logger, LogReader.List, ctx.Cancellation) };
        var given = JsonSerializer.SerializeToNode(ctx.Arguments)!.AsObject();
        given["take"] ??= 30;
        given["chars"] ??= 500;
        var arguments = JsonSerializer.SerializeToElement(given);
        return await LogReader.ReadAsync(logger, l => ToolJson.Flag(ctx.Arguments, "statistics")
            ? LogReader.Statistics(l, key, arguments, DateTime.UtcNow)
            : LogReader.Entries(l, key, arguments, DateTime.UtcNow), ctx.Cancellation);
    }

    Task<object?> errors(AppToolContext ctx) {
        var search = ToolJson.Text(ctx.Arguments, "search")?.Trim();
        var take = Math.Clamp(ToolJson.Number(ctx.Arguments, "take") ?? 10, 1, 50);
        var found = _errors.Get(ToolJson.Flag(ctx.Arguments, "warnings"))
            .Where(e => string.IsNullOrEmpty(search) || holds(e.Message) || holds(e.Exception) || holds(e.Request)).ToArray();
        var at = container;
        var warnings = ToolJson.Flag(ctx.Arguments, "warnings") ? at?.GetTrace(1000, out _).Where(t => t.Type is SystemLogEntryType.Warning or SystemLogEntryType.Error && (string.IsNullOrEmpty(search) || holds(t.Text) || holds(t.Details))).ToArray() : null;
        return Task.FromResult<object?>(new {
            databaseDidNotOpen = at is { StartUpException: { } failure } && !_db.IsOpen ? new { atUtc = at.StartUpExceptionDateTimeUTC, exception = RecentErrors.TextOf(failure) } : null,
            errors = found.Take(take).Select(e => new { lastUtc = e.LastUtc, count = e.Count, level = e.Level, e.Category, e.Message, e.Request, e.Exception }),
            database = warnings is { Length: > 0 } ? warnings.Take(take).Select(w => new { utc = w.Timestamp, level = w.Type, message = w.Text.Trim(), w.Details }) : null,
            more = found.Length > take ? found.Length - take : (int?)null,
            note = found.Length == 0 ? "None since the application started. " : null,
        });
        bool holds(string? text) => text?.Contains(search!, StringComparison.OrdinalIgnoreCase) == true;
    }
}
