using System.Text.Json;
using System.Text.Json.Serialization;

namespace Relatude.DB.Agents;

/// <summary>
/// How tools read their arguments and write their answers: camelCase, nulls left out, and only what JSON itself
/// needs escaped, as a model pays for every character it reads.
/// </summary>
public static class ToolJson {
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    /// <summary>A JSON Schema from its text.</summary>
    public static JsonElement Schema(string json) {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    /// <summary>The schema of a tool that takes nothing.</summary>
    public static readonly JsonElement NoArguments = Schema("""{ "type": "object", "properties": {}, "additionalProperties": false }""");

    /// <summary>The member, or null where it is missing or null.</summary>
    public static JsonElement? Given(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined) ? v : null;

    public static string? Text(JsonElement e, string name) => Given(e, name) is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;

    public static bool Flag(JsonElement e, string name) => Given(e, name) is { ValueKind: JsonValueKind.True };

    public static int? Number(JsonElement e, string name) =>
        Given(e, name) is { ValueKind: JsonValueKind.Number } v && v.TryGetDouble(out var d) ? (int)Math.Clamp(d, int.MinValue, int.MaxValue) : null;

    public static IEnumerable<JsonElement> Items(JsonElement e, string name = "items") =>
        Given(e, name) is { ValueKind: JsonValueKind.Array } items ? items.EnumerateArray() : [];
}
