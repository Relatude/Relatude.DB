using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Relatude.DB.Cli.Commands;

namespace Relatude.DB.Cli.Ui;

/// <summary>A refusal or failure of the hosting service, in its own words where it gave any.</summary>
public sealed class HostingCallException(string message, int status) : Exception(message) {
    public int Status { get; } = status;
}

/// <summary>What the service made of a zip sent to an app.</summary>
public sealed record TakenDeployment(int? Number, string[] Warnings, Guid? OperationId, bool Source);

/// <summary>
/// Relatude hosting's REST API (/api/hosting on the license server) as a personal key reaches it, or as a deploy
/// token does: a token is for one app and has routes of its own. Answers are handed on as JSON: the page reads them
/// as the portal does.
/// </summary>
public sealed class HostingClient : IDisposable {
    public const string DeployTokenPrefix = "rdbd_";
    readonly HttpClient _http;
    public string Service { get; }
    public bool IsDeployToken { get; }

    public HostingClient(string service, string key, HttpMessageHandler? handler = null) {
        Service = service.TrimEnd('/');
        IsDeployToken = key.Trim().StartsWith(DeployTokenPrefix, StringComparison.Ordinal);
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.BaseAddress = new Uri(Service + "/");
        _http.Timeout = Timeout.InfiniteTimeSpan;
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key.Trim());
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("relatude-cli/" + NewCommand.DefaultPackageVersion);
    }

    public Task<JsonElement> OverviewAsync(CancellationToken ct) => sendAsync(HttpMethod.Get, "api/hosting", null, ct);

    public Task<JsonElement> AppAsync(Guid id, CancellationToken ct) => sendAsync(HttpMethod.Get, "api/hosting/apps/" + id, null, ct);

    public Task<JsonElement> CreateAppAsync(Guid serverId, string name, string slug, Guid? licenseId, CancellationToken ct) =>
        sendAsync(HttpMethod.Post, "api/hosting/apps", JsonContent.Create(new { serverId, name, slug, licenseId }), ct);

    public Task<JsonElement> OperationAsync(Guid id, CancellationToken ct) =>
        sendAsync(HttpMethod.Get, (IsDeployToken ? "api/hosting/deploy/operations/" : "api/hosting/operations/") + id, null, ct);

    /// <summary>The app a deploy token is for, and what an upload to it may be.</summary>
    public Task<JsonElement> DeployTargetAsync(CancellationToken ct) => sendAsync(HttpMethod.Get, "api/hosting/deploy", null, ct);

    public async Task<string?> AddressAsync(Guid appId, CancellationToken ct) {
        var answer = IsDeployToken ? await DeployTargetAsync(ct) : await AppAsync(appId, ct);
        return answer.GetProperty("app").GetProperty("address").GetString();
    }

    /// <summary>Sends a zip to an app: the output of dotnet publish, or source with the project to build in it.</summary>
    public async Task<TakenDeployment> UploadAsync(Guid appId, string zipPath, string name, string? project, IProgress<long> sent, CancellationToken ct) {
        var content = new ProgressContent(zipPath, sent);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
        var query = "?name=" + Uri.EscapeDataString(name) + (project is { Length: > 0 } ? "&project=" + Uri.EscapeDataString(project) : "");
        if (IsDeployToken) {
            var taken = await sendAsync(HttpMethod.Post, "api/hosting/deploy" + query, content, ct);
            return new(taken.GetProperty("number").GetInt32(), [.. taken.GetProperty("warnings").EnumerateArray().Select(w => w.GetString() ?? "")],
                guidOf(taken, "operationId"), taken.GetProperty("kind").GetString() != "built");
        }
        var app = await sendAsync(HttpMethod.Post, "api/hosting/apps/" + appId + "/deployments" + query, content, ct);
        var deployment = newest(app, "deployments");
        var warnings = deployment is { } d && d.TryGetProperty("warnings", out var w) && w.GetString() is { Length: > 0 } text ? text.Split('\n') : [];
        var source = deployment is { } s && s.TryGetProperty("sourceKind", out var k) && k.GetString() != "built";
        var operation = (deployment is { } dep ? guidOf(dep, "operationId") : null) ?? newest(app, "operations")?.GetProperty("id").GetGuid();
        return new(deployment?.GetProperty("number").GetInt32(), warnings, operation, source);
    }

    static Guid? guidOf(JsonElement of, string name) => of.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetGuid() : null;

    static JsonElement? newest(JsonElement app, string list) =>
        app.TryGetProperty(list, out var items) && items.ValueKind == JsonValueKind.Array && items.GetArrayLength() > 0 ? items[0] : null;

    async Task<JsonElement> sendAsync(HttpMethod method, string path, HttpContent? content, CancellationToken ct) {
        using var request = new HttpRequestMessage(method, path) { Content = content };
        HttpResponseMessage response;
        try {
            response = await _http.SendAsync(request, ct);
        } catch (HttpRequestException e) {
            throw new HostingCallException(Service + " could not be reached: " + e.Message, 0);
        }
        using (response) {
            if (response.IsSuccessStatusCode) {
                var text = await response.Content.ReadAsStringAsync(ct);
                return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
            }
            throw new HostingCallException(await reasonAsync(response, ct), (int)response.StatusCode);
        }
    }

    static async Task<string> reasonAsync(HttpResponseMessage response, CancellationToken ct) {
        try {
            var body = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
            if (body.ValueKind == JsonValueKind.Object && body.TryGetProperty("reason", out var reason) && reason.GetString() is { Length: > 0 } text) return text;
        } catch (Exception) {
            // not JSON: the status says enough
        }
        return response.StatusCode switch {
            HttpStatusCode.Unauthorized => "The key is not known, or it has expired.",
            HttpStatusCode.Forbidden => "The key may not do that.",
            HttpStatusCode.NotFound => "The service has no such thing, or it is not one of yours.",
            HttpStatusCode.RequestEntityTooLarge => "The zip is larger than the service takes.",
            _ => "The service answered " + (int)response.StatusCode + " " + response.ReasonPhrase + ".",
        };
    }

    public void Dispose() => _http.Dispose();

    /// <summary>A file sent as it is read, telling how much has gone.</summary>
    sealed class ProgressContent(string path, IProgress<long> sent) : HttpContent {
        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context) => await SerializeToStreamAsync(stream, context, CancellationToken.None);

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken ct) {
            await using var file = File.OpenRead(path);
            var buffer = new byte[256 * 1024];
            long total = 0;
            int read;
            while ((read = await file.ReadAsync(buffer, ct)) > 0) {
                await stream.WriteAsync(buffer.AsMemory(0, read), ct);
                total += read;
                sent.Report(total);
            }
        }

        protected override bool TryComputeLength(out long length) {
            length = new FileInfo(path).Length;
            return true;
        }
    }
}
