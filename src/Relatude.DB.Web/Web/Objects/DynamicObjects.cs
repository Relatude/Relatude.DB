using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Relatude.DB.Nodes;
using Relatude.DB.Web.Html;

namespace Relatude.DB.Web;

/// <summary>
/// Writes the objects in a text (<see cref="IDynamicObject"/>). The site's pages have theirs written as they are sent
/// (<see cref="DynamicObjectMiddleware"/>); HTML that goes out any other way, in an API's answer or an e-mail, is given to
/// <see cref="RenderAsync"/> first. A service of the request.
/// </summary>
public sealed class DynamicObjects(IEnumerable<IDynamicObject> objects, IEnumerable<IObjectViews> views, IServiceProvider services, DynamicObjectOptions options, ILogger<DynamicObjects> log) {
    public const string Element = "relatude-object";
    const string open = "<" + Element, close = "</" + Element + ">";

    /// <summary>How an object's settings are kept: names as camelCase, words for enums, and what is not known passed over.</summary>
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    /// <summary>Those there are, each key once: the one added last.</summary>
    public IReadOnlyList<IDynamicObject> All { get; } = [.. objects.Reverse().DistinctBy(o => o.Key, StringComparer.OrdinalIgnoreCase).Reverse()];

    public IDynamicObject? Find(string? kind) => All.FirstOrDefault(o => string.Equals(o.Key, kind, StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether the HTML holds any object: a look through it, nothing more.</summary>
    public static bool IsIn([NotNullWhen(true)] string? html) => html != null && html.Contains(open, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The HTML with each object in it written out, as the request's visitor reads it, or as <paramref name="as"/> says.
    /// What an object writes is not looked through for more.
    /// </summary>
    public async ValueTask<string> RenderAsync(string? html, ObjectReader? @as = null, CancellationToken cancellation = default) {
        if (!IsIn(html)) return html ?? "";
        var made = new StringBuilder(html.Length + 512);
        for (var at = 0; at < html.Length;) {
            var start = html.IndexOf(open, at, StringComparison.OrdinalIgnoreCase);
            var end = start < 0 ? -1 : html.IndexOf(close, start, StringComparison.OrdinalIgnoreCase);
            if (end < 0) {
                made.Append(html, at, html.Length - at);
                break;
            }
            made.Append(html, at, start - at);
            at = end + close.Length;
            made.Append(await RenderElementAsync(html[start..at], @as, cancellation));
        }
        return made.ToString();
    }

    /// <summary>An object's element written out.</summary>
    internal ValueTask<string> RenderElementAsync(string element, ObjectReader? @as = null, CancellationToken cancellation = default) =>
        RenderObjectAsync(attribute(element, "kind"), attribute(element, "settings"), @as, cancellation);

    /// <summary>An object by its kind and its settings as JSON, written out. One that is not there, or fails, is nothing to a visitor.</summary>
    public async ValueTask<string> RenderObjectAsync(string? kind, string? settings, ObjectReader? @as = null, CancellationToken cancellation = default) {
        var request = services.GetRequiredService<RelatudeRequest>();
        var preview = @as?.IsPreview ?? RelatudeField.IsShown(request.Http);
        string problem(string said) => preview || services.GetService<IHostEnvironment>()?.IsDevelopment() == true
            ? "<p class=\"relatude-object-problem\" style=\"padding:.6em 1em;border:1px dashed currentColor;opacity:.8\">" + HtmlEntities.Encode(said) + "</p>" : "";
        if (Find(kind) is not { } o) return problem("Nothing here writes an object of the kind \"" + kind + "\".");
        try {
            var read = string.IsNullOrWhiteSpace(settings) ? null : JsonSerializer.Deserialize(settings, o.SettingsType, Json);
            read ??= Activator.CreateInstance(o.SettingsType)!;
            using var time = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            time.CancelAfter(options.Timeout);
            var context = new DynamicObjectContext(request, views) { Db = @as?.Db ?? request.VisitorDB, Page = @as is { Page: { } page } ? page : @as?.Db == null ? request.Node : null, IsPreview = preview, Cancellation = time.Token };
            var content = await o.RenderAsync(read, context).AsTask().WaitAsync(options.Timeout, cancellation);
            if (content == null) return "";
            using var output = new StringWriter();
            content.WriteTo(output, System.Text.Encodings.Web.HtmlEncoder.Default);
            return output.ToString();
        } catch (OperationCanceledException) when (cancellation.IsCancellationRequested) {
            throw;
        } catch (Exception error) {
            var why = error is TimeoutException or OperationCanceledException ? "It took more than " + options.Timeout.TotalSeconds.ToString("0.#") + " seconds." : error.Message;
            log.LogError(error, "The object {Kind} in a text of {Url} could not be written: {Problem}", o.Key, request.Http.Request.Path.Value, why);
            return problem(o.Title + ": " + why);
        }
    }

    /// <summary>An object as a text holds it.</summary>
    public static string Write(string kind, object settings) => written(kind, JsonSerializer.Serialize(settings, settings.GetType(), Json), "");

    /// <summary>
    /// The HTML with each object saying, in <c>uses</c>, which nodes its settings name, as stored links: what the link index
    /// finds where they are used by. Called as a text is saved, so nobody has to keep it right.
    /// </summary>
    public static string WithUses(string html, Func<Guid, string> linkTo) {
        if (!IsIn(html)) return html;
        var made = new StringBuilder(html.Length + 128);
        for (var at = 0; at < html.Length;) {
            var start = html.IndexOf(open, at, StringComparison.OrdinalIgnoreCase);
            var end = start < 0 ? -1 : html.IndexOf(close, start, StringComparison.OrdinalIgnoreCase);
            if (end < 0) {
                made.Append(html, at, html.Length - at);
                break;
            }
            made.Append(html, at, start - at);
            at = end + close.Length;
            var element = html[start..at];
            var (kind, settings) = (attribute(element, "kind"), attribute(element, "settings"));
            var links = string.Join(' ', namedIn(settings).Distinct().Select(linkTo));
            if (links == (attribute(element, "uses") ?? "")) made.Append(element);
            else made.Append(written(kind ?? "", settings, links));
        }
        return made.ToString();
    }

    static List<Guid> namedIn(string? settings) {
        List<Guid> found = [];
        void look(JsonElement e) {
            if (e.ValueKind == JsonValueKind.String && Guid.TryParse(e.GetString(), out var id) && id != Guid.Empty) found.Add(id);
            else if (e.ValueKind == JsonValueKind.Array) foreach (var x in e.EnumerateArray()) look(x);
            else if (e.ValueKind == JsonValueKind.Object) foreach (var x in e.EnumerateObject()) look(x.Value);
        }
        try {
            if (!string.IsNullOrWhiteSpace(settings)) look(JsonDocument.Parse(settings).RootElement);
        } catch (JsonException) { }
        return found;
    }

    static string written(string kind, string? settings, string links) =>
        open + " kind=\"" + HtmlEntities.Encode(kind) + "\"" + (settings != null ? " settings=\"" + HtmlEntities.Encode(settings) + "\"" : "") + (links.Length > 0 ? " uses=\"" + HtmlEntities.Encode(links) + "\"" : "") + ">" + close;

    /// <summary>An attribute of the element's first tag, decoded; null when it has none.</summary>
    internal static string? attribute(string element, string name) {
        for (var i = open.Length; i < element.Length;) {
            while (i < element.Length && (char.IsWhiteSpace(element[i]) || element[i] == '/')) i++;
            if (i >= element.Length || element[i] == '>') return null;
            var from = i;
            while (i < element.Length && element[i] is not ('=' or '>' or '/') && !char.IsWhiteSpace(element[i])) i++;
            if (i == from) return null;
            var said = element.AsSpan(from, i - from);
            while (i < element.Length && char.IsWhiteSpace(element[i])) i++;
            var value = "";
            if (i < element.Length && element[i] == '=') {
                i++;
                while (i < element.Length && char.IsWhiteSpace(element[i])) i++;
                if (i < element.Length && element[i] is '"' or '\'') {
                    var end = element.IndexOf(element[i], i + 1);
                    if (end < 0) return null;
                    value = element[(i + 1)..end];
                    i = end + 1;
                } else {
                    from = i;
                    while (i < element.Length && element[i] != '>' && !char.IsWhiteSpace(element[i])) i++;
                    value = element[from..i];
                }
            }
            if (said.Equals(name, StringComparison.OrdinalIgnoreCase)) return HtmlEntities.Decode(value);
        }
        return null;
    }
}

/// <summary>Whose eyes an object in a text is written for, where that is not the request's visitor on the request's page.</summary>
public sealed record ObjectReader(NodeStore Db, object? Page = null, bool IsPreview = false);
