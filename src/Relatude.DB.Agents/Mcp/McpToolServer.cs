using System.Net;
using System.Text.Json;
using Relatude.DB.NodeServer.Operations;

namespace Relatude.DB.Agents.Mcp;

/// <summary>A picture shown to the agent beside a tool's answer.</summary>
public sealed record McpPicture(string ContentType, byte[] Bytes);

/// <summary>
/// One MCP endpoint (<see cref="McpToolEndpoint.Map"/>): what it says of itself, who a request is from, and the tools it
/// has for them. An application may have several, each with its own tools.
/// </summary>
public abstract class McpToolServer {
    public abstract string Name { get; }
    public abstract string Title { get; }
    public abstract string Version { get; }
    /// <summary>What a model is told as it connects: what the tools are for and where to begin.</summary>
    public abstract string Instructions { get; }

    /// <summary>Who a request is from; null where it was refused, and answered (<see cref="Refuse"/>). Asked at every request.</summary>
    public abstract Task<ToolCaller?> SignInAsync(HttpContext http);

    public abstract IReadOnlyList<Operation> Listed(HttpContext http, ToolCaller caller);

    /// <summary>Calls a tool and answers its JSON. An <see cref="OperationRefusedException"/> is said to the model, which can then correct itself.</summary>
    public abstract Task<JsonElement> CallAsync(string tool, JsonElement? arguments, ToolCaller caller, Action<McpPicture> show, HttpContext http, CancellationToken cancellation);

    /// <summary>Answers a request with a refusal; null, for <see cref="SignInAsync"/> to answer.</summary>
    protected static async Task<ToolCaller?> Refuse(HttpContext http, int status, string message, string? authenticate = null) {
        http.Response.StatusCode = status;
        if (authenticate != null) http.Response.Headers.WWWAuthenticate = authenticate;
        await http.Response.WriteAsJsonAsync(new { error = message });
        return null;
    }

    /// <summary>
    /// Whether the request names this machine as its host. Asked beside where it comes from, as a host name outside can be
    /// pointed at 127.0.0.1, and a page there then reaches what is on this machine.
    /// </summary>
    public static bool IsLoopbackHost(HttpRequest request) {
        var host = request.Host.Host;
        return host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
            || IPAddress.TryParse(host.Trim('[', ']'), out var address) && IsLoopback(address);
    }

    public static bool IsLoopback(IPAddress? address) {
        if (address == null) return false;
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        return IPAddress.IsLoopback(address);
    }
}
