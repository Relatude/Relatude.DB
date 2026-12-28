using Relatude.DB.Common;
using Relatude.DB.DataStores.Sets;
namespace Relatude.DB.DataStores.Indexes;
public interface IWordIndex : IIndex {
    //int MaxCount(string value, bool orSearch);
    IdSet SearchForIdSetUnranked(TermSet search, bool orSearch, int maxWordsEval);
    IEnumerable<string> SuggestSpelling(string query, bool boostCommonWords);
    List<RawSearchHit> SearchForRankedHitData(TermSet search, int pageIndex, int pageSize, int maxHitsEvaluated,int maxWordsEvaluated, bool orSearch, out int totalHits);
    /// <summary>A page of the best hits among the nodes of a set, and how many hits are among them; every hit is evaluated.</summary>
    List<RawSearchHit> SearchForRankedHitData(TermSet search, IdSet within, int pageIndex, int pageSize, int maxWordsEvaluated, bool orSearch, out int totalHits) {
        var hits = SearchForRankedHitData(search, 0, int.MaxValue, int.MaxValue, maxWordsEvaluated, orSearch, out _);
        hits.RemoveAll(h => !within.Has(h.NodeId));
        totalHits = hits.Count;
        return [.. hits.Skip(pageIndex * pageSize).Take(pageSize)];
    }
    /// <summary>The words the index leaves out, which a search in it leaves out too; null for none.</summary>
    SpanStringSet? StopWords { get; }
    /// <summary>Empties the index, to be filled again as at a state load.</summary>
    void Reset();
}
