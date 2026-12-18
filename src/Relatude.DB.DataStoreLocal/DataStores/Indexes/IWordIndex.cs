using Relatude.DB.Common;
using Relatude.DB.DataStores.Sets;
namespace Relatude.DB.DataStores.Indexes;
public interface IWordIndex : IIndex {
    //int MaxCount(string value, bool orSearch);
    IdSet SearchForIdSetUnranked(TermSet search, bool orSearch, int maxWordsEval);
    IEnumerable<string> SuggestSpelling(string query, bool boostCommonWords);
    List<RawSearchHit> SearchForRankedHitData(TermSet search, int pageIndex, int pageSize, int maxHitsEvaluated,int maxWordsEvaluated, bool orSearch, out int totalHits);
    /// <summary>The words the index leaves out, which a search in it leaves out too; null for none.</summary>
    SpanStringSet? StopWords { get; }
    /// <summary>Empties the index, to be filled again as at a state load.</summary>
    void Reset();
}
