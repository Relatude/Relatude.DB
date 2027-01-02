using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Relatude.DB.NodeServer.Operations;

namespace Relatude.DB.Agents.Mcp;

/// <summary>
/// Serves <see cref="McpToolServer"/>s over Streamable HTTP. What a server says and its tools are set for the requests of
/// its own endpoint alone, so an application's other MCP endpoints are as they were.
/// </summary>
public static class McpToolEndpoint {
    const string item = "relatude.mcp";
    sealed record Signed(McpToolServer Server, ToolCaller Caller);

    /// <summary>Adds the MCP server the endpoints run on; called once or many times.</summary>
    public static IServiceCollection AddServices(IServiceCollection services) {
        services.AddHttpContextAccessor();
        if (!services.Any(d => d.ServiceType == typeof(IPostConfigureOptions<HttpServerTransportOptions>) && d.ImplementationType == typeof(PerEndpoint))) {
            services.AddMcpServer().WithHttpTransport();
            services.TryAddEnumerable(ServiceDescriptor.Singleton<IPostConfigureOptions<HttpServerTransportOptions>, PerEndpoint>());
        }
        return services;
    }

    public static void Map(IEndpointRouteBuilder endpoints, string path, McpToolServer server) {
        endpoints.MapMcp(path).Add(endpoint => {
            // the MCP server's own handler, behind the sign-in
            var next = endpoint.RequestDelegate;
            if (next == null) return;
            endpoint.RequestDelegate = async http => {
                // a page in a browser on this machine could otherwise post here: an agent sends no Origin, a page always its own
                if (http.Request.Headers.Origin.FirstOrDefault() is { Length: > 0 } origin && !sameOrigin(origin, http.Request)) {
                    http.Response.StatusCode = 403;
                    await http.Response.WriteAsJsonAsync(new { error = "Requests from another site are not answered. " });
                    return;
                }
                if (await server.SignInAsync(http) is not { } caller) return;
                http.Items[item] = new Signed(server, caller);
                await next(http);
            };
        });
    }

    static bool sameOrigin(string origin, HttpRequest request) =>
        Uri.TryCreate(origin, UriKind.Absolute, out var uri)
        && string.Equals(uri.Scheme, request.Scheme, StringComparison.OrdinalIgnoreCase)
        && string.Equals(uri.Authority, request.Host.Value, StringComparison.OrdinalIgnoreCase);

    sealed class PerEndpoint : IPostConfigureOptions<HttpServerTransportOptions> {
        public void PostConfigure(string? name, HttpServerTransportOptions options) {
            var before = options.ConfigureSessionOptions;
            options.ConfigureSessionOptions = async (http, server, cancellation) => {
                if (before != null) await before(http, server, cancellation);
                if (http.Items[item] is not Signed { Server: var mine }) return;
                server.ServerInfo = new Implementation { Name = mine.Name, Title = mine.Title, Version = mine.Version };
                server.ServerInstructions = mine.Instructions;
                server.Handlers.ListToolsHandler = list;
                server.Handlers.CallToolHandler = call;
            };
        }
    }

    static (HttpContext Http, McpToolServer Server, ToolCaller Caller) request(IServiceProvider? services) {
        var http = services?.GetService<IHttpContextAccessor>()?.HttpContext ?? throw new InvalidOperationException("The tools are served over HTTP alone. ");
        return http.Items[item] is Signed signed ? (http, signed.Server, signed.Caller) : throw new InvalidOperationException("The request was not signed in. ");
    }

    static ValueTask<ListToolsResult> list(RequestContext<ListToolsRequestParams> context, CancellationToken cancellation) {
        var (http, server, caller) = request(context.Services);
        return ValueTask.FromResult(new ListToolsResult {
            Tools = [.. server.Listed(http, caller).Select(tool => new Tool {
                Name = ToolSet.NameOf(tool),
                Title = tool.Title,
                Description = tool.Description,
                InputSchema = tool.InputSchema ?? ToolJson.NoArguments,
                Annotations = new ToolAnnotations {
                    Title = tool.Title,
                    ReadOnlyHint = tool.ReadOnly,
                    DestructiveHint = tool.Destructive,
                    IdempotentHint = tool.Idempotent || tool.ReadOnly,
                    OpenWorldHint = false, // the application and nothing beyond it
                },
            })],
        });
    }

    static async ValueTask<CallToolResult> call(RequestContext<CallToolRequestParams> context, CancellationToken cancellation) {
        var (http, server, caller) = request(context.Services);
        JsonElement? arguments = context.Params?.Arguments is { } given ? JsonSerializer.SerializeToElement(given) : null;
        var shown = new List<McpPicture>();
        try {
            var answer = await server.CallAsync(context.Params?.Name ?? "", arguments, caller, picture => { lock (shown) shown.Add(picture); }, http, cancellation);
            var result = new CallToolResult { Content = [new TextContentBlock { Text = answer.GetRawText() }, .. shown.Select(p => ImageContentBlock.FromBytes(p.Bytes, p.ContentType))] };
            if (answer.ValueKind == JsonValueKind.Object) result.StructuredContent = answer;
            return result;
        } catch (OperationRefusedException refusal) {
            return new CallToolResult { IsError = true, Content = [new TextContentBlock { Text = refusal.Message.Trim() }] };
        }
    }
}
