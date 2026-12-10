using System.Text.Json;
using Relatude.DB.Cli.Ui;

namespace Relatude.DB.Cli.Commands;

/// <summary>
/// "relatude deploy": what the page of "relatude ui" does, with no page and nothing asked, for a build pipeline, a
/// terminal or an agent. The credential comes from the environment, so it is in no command line and no file.
/// </summary>
public static class DeployCommand {
    public const string TokenVariable = "RELATUDE_DEPLOY_TOKEN";
    public const string AppVariable = "RELATUDE_APP";

    public static async Task<int> RunAsync(CommandArgs args) {
        args.Accept("app", "project", "from", "source", "no-wait");
        var given = Path.GetFullPath(args.SinglePositional("folder") ?? Directory.GetCurrentDirectory());
        var folder = File.Exists(given) ? Path.GetDirectoryName(given)! : given;
        if (!Directory.Exists(folder)) throw new UsageException("There is no folder " + folder + ".");
        var project = LocalProject.Single(folder, File.Exists(given) ? given : args.Get("project"));

        var config = ToolConfig.Read();
        var remembered = config.ChoiceFor(project);
        var service = (args.Get("from") ?? remembered?.Service ?? config.Service ?? NewFromRecipe.DefaultService).TrimEnd('/');
        if (!Uri.TryCreate(service, UriKind.Absolute, out var address) || address.Scheme is not ("http" or "https")) {
            throw new UsageException("--from takes the address of a Relatude service, such as " + NewFromRecipe.DefaultService + ".");
        }
        var token = Environment.GetEnvironmentVariable(TokenVariable) is { Length: > 0 } fromEnvironment ? fromEnvironment : config.KeyFor(service);
        if (token is null) {
            throw new CliException($"There is nothing to deploy with. Set {TokenVariable} to a deploy token of the app (made in the portal, on the app's Deploy page), or connect once with \"relatude ui\".");
        }

        var hosting = new HostingClient(service, token);
        Guid appId;
        string appName;
        long max;
        try {
            (appId, appName, max) = await targetAsync(hosting, args.Get("app") ?? Environment.GetEnvironmentVariable(AppVariable), remembered?.AppId, CancellationToken.None);
        } catch (HostingCallException e) {
            hosting.Dispose();
            throw new CliException(e.Message);
        }

        var source = args.Flag("source");
        Output.Info($"Deploying {LocalProject.NameOf(project)} to {appName} on {address.Host}" + (source ? ", as source" : ""));
        PublishJob? job = null;
        // how it ended is said once, below
        void line(string text) {
            if (job is { Step: "done" } && text == job.Message) return;
            if (job?.Error is not { } error || (text != error && text != "error: " + error)) Output.Info(text);
        }
        job = PublishJob.Start(project, appId, hosting, max, new PublishOptions(source, folder, !args.Flag("no-wait"), line));
        Console.CancelKeyPress += (_, e) => {
            e.Cancel = true;
            job.Cancel();
        };
        await job.Completion;

        if (args.Flag("json")) Output.Json(new { job.State, App = appName, job.Deployment, job.Address, job.Warnings, job.Error });
        else if (job.State == "succeeded") Output.WriteLine(job.Message);
        if (job.State == "succeeded") return 0;
        if (!args.Flag("json")) Output.Error(job.Error ?? "The deployment " + job.State + ".");
        return 1;
    }

    /// <summary>
    /// The app to deploy to. A deploy token is for one app, which the service names; a personal key reaches many, so
    /// the app is the one named, else the one "relatude ui" last published the project to.
    /// </summary>
    static async Task<(Guid Id, string Name, long MaxBytes)> targetAsync(HostingClient hosting, string? named, Guid? remembered, CancellationToken ct) {
        if (hosting.IsDeployToken) {
            var target = await hosting.DeployTargetAsync(ct);
            var app = target.GetProperty("app");
            var id = app.GetProperty("id").GetGuid();
            var slug = app.GetProperty("slug").GetString() ?? "";
            if (named is { Length: > 0 } && !named.Equals(slug, StringComparison.OrdinalIgnoreCase) && !(Guid.TryParse(named, out var other) && other == id)) {
                throw new HostingCallException($"The deploy token is for {slug}, not {named}.", 0);
            }
            return (id, slug, megabytes(target));
        }
        var overview = await hosting.OverviewAsync(ct);
        var apps = overview.GetProperty("servers").EnumerateArray().SelectMany(s => s.GetProperty("apps").EnumerateArray()).ToList();
        JsonElement? found = named is { Length: > 0 }
            ? apps.Where(a => Guid.TryParse(named, out var id) ? a.GetProperty("id").GetGuid() == id : named.Equals(a.GetProperty("slug").GetString(), StringComparison.OrdinalIgnoreCase)).Cast<JsonElement?>().FirstOrDefault()
            : remembered is { } last ? apps.Where(a => a.GetProperty("id").GetGuid() == last).Cast<JsonElement?>().FirstOrDefault() : null;
        if (found is not { } chosen) {
            throw new HostingCallException(named is { Length: > 0 } ? $"You have no app called \"{named}\"."
                : "Name the app with --app (its short name or id): " + (apps.Count == 0 ? "you have none yet." : string.Join(", ", apps.Select(a => a.GetProperty("slug").GetString())) + "."), 0);
        }
        return (chosen.GetProperty("id").GetGuid(), chosen.GetProperty("slug").GetString() ?? "", megabytes(overview));
    }

    static long megabytes(JsonElement answer) => answer.TryGetProperty("maxUploadMegabytes", out var m) && m.TryGetInt64(out var mb) ? mb * 1024 * 1024 : 0;
}
