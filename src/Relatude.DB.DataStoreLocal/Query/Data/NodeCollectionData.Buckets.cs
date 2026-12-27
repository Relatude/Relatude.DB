using Relatude.DB.Common;
using Relatude.DB.Datamodels;

namespace Relatude.DB.Query.Data;

internal partial class NodeCollectionData : IBucketSource {
    /// <summary>
    /// The facet primitives handed back as id sets (see <see cref="IBucketSource"/>). The buckets are
    /// the ones a pivot level would have (<see cref="GroupBuckets"/>) and each is cut against this collection with FilterFacets, so a bucket holds exactly the nodes of
    /// this result that carry the value. No node is read.
    ///
    /// When the property has more distinct values than buckets are wanted, the buckets are counted
    /// first (one pass, CountFacets) and only the largest are filtered: filtering every value of a
    /// high-cardinality property would build one id set per value, most of them tiny.
    /// </summary>
    public IReadOnlyList<ValueBucket> Bucket(PivotGroupSpec group, int maxBuckets, QueryContext ctx) {
        if (!_def.Properties.TryGetValue(group.PropertyId, out var prop)) throw new Exception("Unknown property " + group.PropertyId + ". ");
        if (GroupBuckets.WhyNot(prop, group) is { } why) throw new Exception("The property \"" + prop.CodeName + "\" cannot be bucketed: " + why + ". ");
        if (_ids.Count == 0) return [];
        var facets = GroupBuckets.Of(prop, group, _ids, ctx);
        var values = facets.Values;
        if (values.Count == 0) return [];
        var rangeFacet = facets.IsRangeFacet == true;
        if (maxBuckets > 0 && values.Count > maxBuckets) {
            prop.CountFacets(_ids, facets, ctx, nodeIdsCoverIndex: false);
            // the largest survive; OrderByDescending is stable, so equal counts keep the natural order
            var keep = values.Where(v => v.Count > 0).OrderByDescending(v => v.Count).Take(maxBuckets).ToHashSet();
            values = values.Where(keep.Contains).ToList();
        }
        var result = new List<ValueBucket>(values.Count);
        foreach (var fv in values) {
            var selected = fv.Clone();
            selected.Selected = true;
            var set = prop.FilterFacets(new Facets(prop.Model, rangeFacet, [selected]), _ids, ctx);
            if (set.Count == 0) continue;
            var value = fv.Clone();
            value.Selected = false;
            value.Count = set.Count;
            result.Add(new ValueBucket(value, set.Enumerate(), set.Count));
        }
        return result;
    }
}
