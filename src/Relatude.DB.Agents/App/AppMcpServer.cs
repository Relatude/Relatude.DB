using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Relatude.DB.Agents.Mcp;
using Relatude.DB.NodeServer.Operations;

namespace Relatude.DB.Agents.App;

/// <summary>The application's tools over MCP, for an agent on the same machine.</summary>
sealed class AppMcpServer(AppTools tools) : McpToolServer {
    static readonly ToolCaller thisMachine = new(Datamodels.NodeConstants.MasterAdminUserId, "This machine");

    public override string Name => "relatude-app";
    public override string Title => "Relatude.DB application";
    public override string Version { get; } = typeof(AppMcpServer).Assembly.GetName().Version?.ToString() ?? "0";
    public override string Instructions => "Tools for the application you are working on, as it runs now, on its Relatude.DB database. Call app_overview first. "
        + "The datamodel is the application's C# classes: change them in code and start the application again, then model_describe says what came of it. "
        + "errors_recent has the exceptions behind a failed request or a database that did not open. guide has how to write models, queries and pages.";

    public override async Task<ToolCaller?> SignInAsync(HttpContext http) =>
        IsLoopbackHost(http.Request) && tools.Server()?.Authentication.Describe(http).ViaLocalhost == true
            ? thisMachine
            : await Refuse(http, 403, "The application's tools are for an agent on the same machine alone, and need the server setting NoLoginRequiredForLocalhost. ");

    public override IReadOnlyList<Operation> Listed(HttpContext http, ToolCaller caller) => tools.Listed(caller);

    public override Task<JsonElement> CallAsync(string tool, JsonElement? arguments, ToolCaller caller, Action<McpPicture> show, HttpContext http, CancellationToken cancellation) =>
        tools.CallAsync(tool, arguments, caller, http, cancellation);
}

/// <summary>
/// Puts the endpoint before the application's own pipeline, so it needs no call beside AddRelatudeAgents() and answers
/// while the database opens, and when it did not.
/// </summary>
sealed class AppMcpStartupFilter(AppTools tools, AgentsOptions options) : IStartupFilter {
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app => {
        if (path() is { } at) {
            app.MapWhen(http => http.Request.Path.StartsWithSegments(at, StringComparison.OrdinalIgnoreCase), branch => {
                branch.UseRouting();
                branch.UseEndpoints(endpoints => McpToolEndpoint.Map(endpoints, at, new AppMcpServer(tools)));
            });
        }
        next(app);
    };

    // none in an application that never started the database's server
    string? path() => !string.IsNullOrWhiteSpace(options.Path) ? "/" + options.Path.Trim().Trim('/') : tools.Server() is { } server ? server.ApiUrlRoot + "/mcp" : null;
}
