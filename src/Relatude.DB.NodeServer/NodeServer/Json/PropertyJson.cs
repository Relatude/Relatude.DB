using System.Globalization;
using System.Text.Json;
using Relatude.DB.Common;
using Relatude.DB.Datamodels.Properties;

namespace Relatude.DB.NodeServer.Json;

public static class PropertyJson {
    /// <summary>
    /// A value given as JSON, as the property's own type. Anything unparsable is an error
    /// rather than a silent default: the store's own coercion would turn a mistyped id into
    /// Guid.Empty and a mistyped number into 0, and the save would look like it worked.
    /// </summary>
    public static object Parse(PropertyModel property, JsonElement e) {
        switch (property) {
            case BooleanPropertyModel:
                return e.ValueKind switch {
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    JsonValueKind.String when bool.TryParse(e.GetString(), out var b) => b,
                    _ => throw bad(property, e),
                };
            case IntegerPropertyModel:
                return number<int>(property, e, s => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null);
            case LongPropertyModel:
                return number<long>(property, e, s => long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null);
            case DoublePropertyModel:
                return number<double>(property, e, s => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null);
            case FloatPropertyModel:
                return number<float>(property, e, s => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null);
            case DecimalPropertyModel:
                return number<decimal>(property, e, s => decimal.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null);
            case StringPropertyModel:
                return e.ValueKind == JsonValueKind.String ? e.GetString() ?? "" : e.ToString();
            case StringArrayPropertyModel:
                return array(property, e).Select(x => x.ValueKind == JsonValueKind.String ? x.GetString() ?? "" : x.ToString()).ToArray();
            case EnumArrayPropertyModel:
                return array(property, e).Select(x => (int)number<int>(property, x, s => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null)).ToArray();
            case ReferencesPropertyModel or GuidArrayPropertyModel:
                return array(property, e).Select(x => guid(property, x)).Where(g => g != Guid.Empty).ToArray();
            case ReferencePropertyModel or GuidPropertyModel:
                return guid(property, e);
            case DateTimePropertyModel: {
                    var s = text(property, e);
                    if (string.IsNullOrWhiteSpace(s)) return default(DateTime);
                    // a value without a zone is read as UTC: the store keeps UTC and the form says so
                    if (!DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var dt)) throw bad(property, e);
                    return DateTime.SpecifyKind(dt, DateTimeKind.Utc);
                }
            case DateTimeOffsetPropertyModel: {
                    var s = text(property, e);
                    if (string.IsNullOrWhiteSpace(s)) return default(DateTimeOffset);
                    if (!DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dto)) throw bad(property, e);
                    return dto;
                }
            case TimeSpanPropertyModel: {
                    var s = text(property, e);
                    if (string.IsNullOrWhiteSpace(s)) return TimeSpan.Zero;
                    if (!TimeSpan.TryParse(s, CultureInfo.InvariantCulture, out var ts)) throw bad(property, e);
                    return ts;
                }
            case PasswordPropertyModel: {
                    // { set, storage } sets a password, { clear: true } takes it away, anything else leaves it as it is.
                    // The message never quotes what was posted, which may be the password.
                    if (e.ValueKind != JsonValueKind.Object) return PasswordValue.Empty;
                    try {
                        return JsonSerializer.Deserialize<PasswordValue>(e.GetRawText()) ?? PasswordValue.Empty;
                    } catch (JsonException ex) {
                        throw new Exception(property.CodeName + " takes { set, storage } to set a password or { clear: true } to remove it. " + ex.Message);
                    }
                }
            case GeoCoordinatePropertyModel: {
                    if (e.ValueKind == JsonValueKind.Object) {
                        if (e.TryGetProperty("latitude", out var lat) && e.TryGetProperty("longitude", out var lon)
                            && lat.ValueKind == JsonValueKind.Number && lon.ValueKind == JsonValueKind.Number) {
                            return new GeoCoordinate(lat.GetDouble(), lon.GetDouble());
                        }
                        throw bad(property, e);
                    }
                    var s = text(property, e);
                    if (string.IsNullOrWhiteSpace(s)) return GeoCoordinate.Empty;
                    if (!GeoCoordinate.TryParse(s, out var geo)) throw bad(property, e);
                    return geo;
                }
            default:
                throw new Exception("Property " + property.CodeName + " (" + property.PropertyType + ") cannot be edited here. ");
        }
    }
    static object number<T>(PropertyModel property, JsonElement e, Func<string, T?> tryParse) where T : struct {
        var s = e.ValueKind switch {
            JsonValueKind.Number => e.GetRawText(),
            JsonValueKind.String => e.GetString(),
            _ => throw bad(property, e),
        };
        if (string.IsNullOrWhiteSpace(s)) return default(T);
        return tryParse(s) ?? throw bad(property, e);
    }
    static string? text(PropertyModel property, JsonElement e) => e.ValueKind switch {
        JsonValueKind.String => e.GetString(),
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        JsonValueKind.Number => e.GetRawText(),
        _ => throw bad(property, e),
    };
    static Guid guid(PropertyModel property, JsonElement e) {
        var s = text(property, e);
        if (string.IsNullOrWhiteSpace(s)) return Guid.Empty;
        return Guid.TryParse(s, out var g) ? g : throw bad(property, e);
    }
    static IEnumerable<JsonElement> array(PropertyModel property, JsonElement e) {
        if (e.ValueKind != JsonValueKind.Array) throw bad(property, e);
        return e.EnumerateArray();
    }
    static Exception bad(PropertyModel property, JsonElement e)
        => new("\"" + e + "\" is not a valid value for " + property.CodeName + " (" + property.PropertyType + "). ");
}
