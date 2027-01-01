using Relatude.DB.Datamodels;
using Relatude.DB.DataStores.Definitions;

namespace Relatude.DB.DataStores;

public sealed partial class DataStoreLocal {
    const int limitExamples = 3;
    public RelationLimitBreak[] GetRelationLimitBreaks(Guid relationId, int maxCountTo, int maxCountFrom, bool disallowCircularReferences) =>
        findPlaces(null, _ => {
            if (!_definition.Relations.TryGetValue(relationId, out var relation)) return [];
            var (to, from) = Relation.MaxCountsOf(relation.RelationType, maxCountTo, maxCountFrom);
            var breaks = new List<RelationLimitBreak>();
            over(nameof(RelationModel.MaxCountTo), to, fromTargetToSource: false);
            if (!relation.IsSymmetric) over(nameof(RelationModel.MaxCountFrom), from, fromTargetToSource: true);
            if (disallowCircularReferences) add(nameof(RelationModel.DisallowCircularReferences), closingLinks(relation));
            return breaks.ToArray();

            void over(string limit, int most, bool fromTargetToSource) {
                if (most < int.MaxValue) add(limit, relation.DistinctIds(fromTargetToSource).Where(id => relation.CountRelated(id, fromTargetToSource) > most));
            }
            void add(string limit, IEnumerable<int> ids) {
                var (count, first) = (0, new List<Guid>());
                foreach (var id in ids) if (count++ < limitExamples) first.Add(_guids.GetGuid(id));
                if (count > 0) breaks.Add(new(limit, count, [.. first]));
            }
        });

    // the node each link leads from that closes a circle, when the links are followed one after the other
    static IEnumerable<int> closingLinks(Relation relation) {
        var done = new Dictionary<int, bool>(); // false while it is on the way being followed
        var way = new Stack<(int id, int from, IEnumerator<int> next)>();
        foreach (var start in relation.DistinctIds(fromTargetToSource: false)) {
            if (done.ContainsKey(start)) continue;
            enter(start, 0);
            while (way.TryPeek(out var at)) {
                if (!at.next.MoveNext()) {
                    done[at.id] = true;
                    way.Pop();
                    continue;
                }
                var next = at.next.Current;
                if (relation.IsSymmetric && next == at.from) continue; // the link it came by, seen from this end
                if (!done.TryGetValue(next, out var isDone)) enter(next, at.id);
                else if (!isDone) yield return at.id;
            }
        }
        void enter(int id, int from) {
            done[id] = false;
            way.Push((id, from, relation.GetRelated(id, false).Enumerate().GetEnumerator()));
        }
    }
}
