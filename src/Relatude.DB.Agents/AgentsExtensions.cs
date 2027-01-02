using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Relatude.DB.Agents.App;
using Relatude.DB.Agents.Mcp;
using Relatude.DB.NodeServer;
using Relatude.DB.NodeServer.Operations;

public static class AgentsExtensions {
    /// <summary>
    /// Gives an AI agent working on this application tools for its database, over MCP at /relatude.db/mcp: the model as it
    /// is in force, queries, nodes to read and write, the logs, recent errors and the guides. Only while the application
    /// runs in Development, and only for requests from this machine; in any other environment it does nothing.
    /// </summary>
    public static IHostApplicationBuilder AddRelatudeAgents(this IHostApplicationBuilder builder, Action<AgentsOptions>? configure = null) {
        if (!builder.Environment.IsDevelopment()) return builder;
        var options = builder.Services.Where(d => !d.IsKeyedService).Select(d => d.ImplementationInstance).OfType<AgentsOptions>().FirstOrDefault();
        if (options == null) {
            options = new AgentsOptions();
            var errors = new RecentErrors();
            builder.Services.AddSingleton(options);
            builder.Services.AddSingleton(errors);
            builder.Services.AddSingleton<ILoggerProvider>(errors);
            builder.Services.TryAddSingleton<OperationRegistry>();
            builder.Services.TryAddSingleton<IRelatudeDB>(_ => new RelatudeDB());
            builder.Services.AddSingleton<AppTools>();
            builder.Services.AddTransient<IStartupFilter, AppMcpStartupFilter>();
            McpToolEndpoint.AddServices(builder.Services);
        }
        configure?.Invoke(options);
        return builder;
    }
}
