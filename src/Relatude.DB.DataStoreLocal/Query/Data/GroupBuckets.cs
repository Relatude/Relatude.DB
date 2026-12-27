using Relatude.DB.Common;
using Relatude.DB.Datamodels;
using Relatude.DB.DataStores.Definitions;
using Relatude.DB.DataStores.Definitions.PropertyTypes;
using Relatude.DB.DataStores.Sets;
using System.Globalization;

namespace Relatude.DB.Query.Data;

/// <summary>
/// The buckets one property is grouped into, for a pivot's levels and for Buckets(): one per value, ranges, given
/// ranges or calendar intervals. As definitions, without their nodes.
/// </summary>
internal static class GroupBuckets {
    // past this the buckets are counted first, so the empty ones cost no set each
    const int maxUncounted = 200;
    const int maxIntervals = 1_000_000;

    /// <summary>Why a property cannot be grouped by this way; null when it can.</summary>
    public static string? WhyNot(Property prop, PivotGroupSpec g) {
        if (prop.CanBeFacet()) return null;
        if (prop.CanBeGrouped()) return g.IsRange == false ? "every node has a value of its own, so group it by a date interval or by ranges" : null;
        if (prop is RelationProperty) return "relation properties must opt in with [RelationProperty(Facet = true)]";
        if (!prop.Indexed) return "it is not indexed";
        return prop.Model.NotFacet ? "it is marked NotFacet" : "values of type " + prop.PropertyType + " cannot be bucketed";
    }
    public static Facets Of(Property prop, PivotGroupSpec g, IdSet source, QueryContext ctx) {
        var facets = g.Interval != DateInterval.None ? intervals(prop, g, ctx) : defaults(prop, g, ctx);
        if (facets.IsRangeFacet == true && facets.Values.Count > maxUncounted) {
            prop.CountFacets(source, facets, ctx, nodeIdsCoverIndex: false);
            facets.Values.RemoveAll(v => v.Count == 0);
        }
        return facets;
    }
    static Facets defaults(Property prop, PivotGroupSpec g, QueryContext ctx) {
        var given = new Facets(prop.Model, g.IsRange);
        given.IncludeMissing = g.IncludeMissing;
        if (g.BucketCount > 0) given.RangeCount = g.BucketCount;
        foreach (var v in g.Values) given.AddValue(v.Clone());
        var facets = prop.GetDefaultFacets(given, ctx);
        facets.Sort(); // the natural bucket order (ranges keep their generated order)
        return facets;
    }
    // calendar buckets [start, next) from the first interval holding the index minimum to the one
    // holding its maximum; the ones no node of the source falls in are dropped by the caller
    static Facets intervals(Property prop, PivotGroupSpec g, QueryContext ctx) {
        var facets = new Facets(prop.Model, true);
        facets.IncludeMissing = g.IncludeMissing;
        if (prop.TryGetMinMax(ctx, out var minValue, out var maxValue)) {
            TimeSpan? offset = null;
            DateTime min, max;
            if (minValue is DateTimeOffset dtoMin && maxValue is DateTimeOffset dtoMax) { offset = dtoMin.Offset; min = dtoMin.DateTime; max = dtoMax.ToOffset(dtoMin.Offset).DateTime; }
            else if (minValue is DateTime dtMin && maxValue is DateTime dtMax) { min = dtMin; max = dtMax; }
            else throw new Exception("A date interval can only be used on a DateTime or DateTimeOffset property. \"" + prop.CodeName + "\" is " + prop.PropertyType + ". ");
            var start = floor(min, g.Interval);
            while (start <= max) {
                if (facets.Values.Count == maxIntervals) throw new Exception("The dates of \"" + prop.CodeName + "\" reach from " + min.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                    + " to " + max.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ", too far apart to group by " + g.Interval.ToString().ToLowerInvariant() + ". Use a longer interval. ");
                DateTime next;
                try { next = step(start, g.Interval); } catch (ArgumentOutOfRangeException) { next = DateTime.MaxValue; }
                // explicit boxing: without it the conditional's common type is DateTimeOffset and the
                // DateTime boundaries would silently pick up the local offset
                object from = offset.HasValue ? new DateTimeOffset(start, offset.Value) : (object)start;
                object to = offset.HasValue ? new DateTimeOffset(next, offset.Value) : (object)next;
                facets.AddValue(new FacetValue(from, to, label(start, g.Interval)) { FromInclusive = true, ToInclusive = next == DateTime.MaxValue });
                if (next == DateTime.MaxValue) break;
                start = next;
            }
        }
        if (g.IncludeMissing) facets.AddValue(new FacetValue(null));
        return facets;
    }
    static DateTime floor(DateTime d, DateInterval interval) => interval switch {
        DateInterval.Year => new DateTime(d.Year, 1, 1, 0, 0, 0, d.Kind),
        DateInterval.Quarter => new DateTime(d.Year, (d.Month - 1) / 3 * 3 + 1, 1, 0, 0, 0, d.Kind),
        DateInterval.Month => new DateTime(d.Year, d.Month, 1, 0, 0, 0, d.Kind),
        DateInterval.Week => d.Date.AddDays(-(((int)d.DayOfWeek + 6) % 7)), // ISO weeks start on Monday
        DateInterval.Day => d.Date,
        DateInterval.Hour => new DateTime(d.Year, d.Month, d.Day, d.Hour, 0, 0, d.Kind),
        _ => throw new NotSupportedException(interval.ToString()),
    };
    static DateTime step(DateTime start, DateInterval interval) => interval switch {
        DateInterval.Year => start.AddYears(1),
        DateInterval.Quarter => start.AddMonths(3),
        DateInterval.Month => start.AddMonths(1),
        DateInterval.Week => start.AddDays(7),
        DateInterval.Day => start.AddDays(1),
        DateInterval.Hour => start.AddHours(1),
        _ => throw new NotSupportedException(interval.ToString()),
    };
    static string label(DateTime start, DateInterval interval) => interval switch {
        DateInterval.Year => start.ToString("yyyy", CultureInfo.InvariantCulture),
        DateInterval.Quarter => start.ToString("yyyy", CultureInfo.InvariantCulture) + " Q" + ((start.Month - 1) / 3 + 1),
        DateInterval.Month => start.ToString("yyyy-MM", CultureInfo.InvariantCulture),
        DateInterval.Week => ISOWeek.GetYear(start).ToString(CultureInfo.InvariantCulture) + "-W" + ISOWeek.GetWeekOfYear(start).ToString("00", CultureInfo.InvariantCulture),
        DateInterval.Day => start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        DateInterval.Hour => start.ToString("yyyy-MM-dd HH:00", CultureInfo.InvariantCulture),
        _ => throw new NotSupportedException(interval.ToString()),
    };
}
