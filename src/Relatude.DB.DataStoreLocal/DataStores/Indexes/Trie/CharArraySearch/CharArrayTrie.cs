using Relatude.DB.IO;
using Relatude.DB.Common;
using Relatude.DB.DataStores.Indexes.Trie.CharArraySearch.Trie;
using Relatude.DB.DataStores.Sets;
using Relatude.DB.Query.Data;
using System.Linq.Expressions;
using System.Diagnostics;
namespace Relatude.DB.DataStores.Indexes.Trie.CharArraySearch;
// not threadsafe
public class CharArrayTrie : IDisposable {
    public bool PrefixSearch { get; }
    public bool InfixSearch { get; }
    public int MaxWordLength { get; }
    public int MinWordLength { get; }
    /// <summary>The stop words the index leaves out, when its owner has any.</summary>
    public WordIndexWords? Words { get; init; }
    DocWordCounts _docWordCounts = new();
    readonly WordCountCostModel _countCost = new(); // what CountWords is expected to cost, calibrated by what it did cost
    CharArrayTrie<HitCounts> _trie;
    InFixVariations? _infixTrie;

    public CharArrayTrie(int minWordLength, int maxWordLength, bool prefixSearch, bool infixSearch) {
        MinWordLength = Math.Max(1, minWordLength); // 0 would allow empty words, crashing the tokenizer and trie
        MaxWordLength = Math.Max(MinWordLength, maxWordLength);
        PrefixSearch = prefixSearch;
        InfixSearch = infixSearch;
        _trie = new();
        if (InfixSearch) _infixTrie = new(MinWordLength);
    }
    void indexWord(char[] word, int nodeId, byte count) {
        if (_trie.TryGet(word, out var hits)) {
            hits.Add(new WordHit(nodeId, count));
        } else {
            _trie.Add(word, new([new(nodeId, count)]));
        }
        // must also run for the first occurrence of a word, the infix trie dedupes repeats internally
        if (InfixSearch && _infixTrie != null) _infixTrie.Add(new string(word), word);
    }
    public void IndexText(string text, int nodeId) {
        if (string.IsNullOrEmpty(text)) return;
        var entries = IndexUtil.Clean(text, MinWordLength, MaxWordLength, out var wordCount, Words?.StopWords);
        _docWordCounts.Add(nodeId, wordCount);
        foreach (var kv in entries) indexWord(kv.Key, nodeId, kv.Value);
    }
    void deIndexWord(char[] word, int nodeId, byte wordHits) {
        if (_trie.TryGet(word, out var hits)) {
            hits.RemoveIfPresent(new(nodeId, wordHits)); // remove the nodeId from the hits, but leaves empty nodes in the trie to improve performance
            //if (hits.Count == 1) {
            //    _trie.Remove(word);
            //} else {
            //    hits.RemoveIfPresent(new(nodeId, wordHits));
            //}
        } else {
            throw new Exception("Deindexed content does not match indexed. ");
        }
    }
    public void DeIndexText(string text, int nodeId) {
        if (string.IsNullOrEmpty(text)) return;
        var entries = IndexUtil.Clean(text, MinWordLength, MaxWordLength, out var wordCount, Words?.StopWords);
        _docWordCounts.Remove(nodeId, wordCount);
        foreach (var kv in entries) deIndexWord(kv.Key, nodeId, kv.Value);
    }
    public bool Contains(string cleanedWord) {
        return _trie.Contains(cleanedWord.ToCharArray());
    }
    /// <summary>No document and no word: the state a bulk load (see <see cref="WordIndexLoader"/>) starts from.</summary>
    public bool IsEmpty => _trie.IsEmpty && _docWordCounts.DocCount == 0;
    /// <summary>
    /// Fills the empty index in one pass: the word counts of every document, then the trie built
    /// from <paramref name="count"/> distinct words in ordinal order with their hit lists, then the
    /// infix variations of every word. What IndexText does one document at a time, for a whole
    /// corpus at once - the loader that gathers the words and hits is <see cref="WordIndexLoader"/>.
    /// </summary>
    internal void BulkLoad(string[] words, HitCounts?[] hits, int count, IEnumerable<KeyValuePair<int, int>> docWordCounts) {
        if (!IsEmpty) throw new InvalidOperationException("Bulk loading requires an empty index. ");
        foreach (var kv in docWordCounts) _docWordCounts.Add(kv.Key, kv.Value);
        _trie.BuildFromSorted(words, hits, count);
        if (InfixSearch && _infixTrie != null) {
            for (var i = 0; i < count; i++) _infixTrie.Add(words[i], words[i].ToCharArray());
        }
    }
    public int GetHitCount(string cleanedWord) {
        if (_trie.TryGet(cleanedWord.ToCharArray(), out var hits)) {
            return hits.Count;
        } else {
            return 0;
        }
    }
    public int SearchCount(TermSet query, bool orSearch, int maxWordsEval) {
        return SearchIdsUnsorted(query, orSearch,maxWordsEval).Count; // TODO: optimize this to not return all ids, also if only one search term not need for hashset...
    }
    public ICollection<int> SearchIdsUnsorted(TermSet expressions, bool orSearch, int maxWordsEval) {
        // Be careful with changes as some logic doubles with Search() method...
        if (expressions.Terms.Length == 0) return [];
        // fast path: a single plain term needs no set combining and matches at most one word,
        // whose hit list already holds distinct node ids - collect them straight into the best
        // set representation (bit set when large). The general path below pays a hash insert
        // per id, which dominated the cold cost of one-word searches with many hits.
        if (expressions.Terms.Length == 1 && expressions.Terms[0] is { Prefix: false, Infix: false, Fuzzy: false, Alternatives: null }) {
            var singleWord = expressions.Terms[0].Word;
            if (singleWord.Length > MaxWordLength) singleWord = singleWord[..MaxWordLength];
            if (singleWord.Length < MinWordLength) return []; // same gate as below: words this short are never indexed
            foreach (var hits in _trie.SearchExact(singleWord.ToCharArray())) {
                if (hits == null) throw new NullReferenceException();
                return IdSet.CollectUnique(nodeIds(hits));
            }
            return [];
            static IEnumerable<int> nodeIds(HitCounts hits) {
                foreach (var wordHit in hits.Values) yield return wordHit.NodeId;
            }
        }
        List<HashSet<int>> results = [];
        foreach (var expression in expressions.Terms) {
            var ids = new HashSet<int>();
            var searched = false;
            foreach (var alternative in expression.Words) {
                var word = alternative;
                if (word.Length > MaxWordLength) word = word[..MaxWordLength];
                if (word.Length < MinWordLength) continue; // same gate as Search(), words below min length are never indexed
                searched = true;
                foreach (var w in getWordVariations(word, expression.Infix, expression.Fuzzy, maxWordsEval)) {
                    foreach (var hits in expression.Prefix ? _trie.SearchPrefix(w, maxWordsEval) : _trie.SearchExact(w)) {
                        if (hits == null) throw new NullReferenceException();
                        foreach (var wordHit in hits.Values) {
                            ids.Add(wordHit.NodeId);
                        }
                    }
                }
            }
            if (!searched) continue;
            if (!orSearch && ids.Count == 0) return []; // AND search with a term without hits can never match
            results.Add(ids);
        }
        return orSearch ? SearchSetOperations.Union(results) : SearchSetOperations.Intersection(results);
    }
    public IEnumerable<string> Suggest(string query, bool boostCommonWords) {
        var word = query.ToLowerInvariant().ToCharArray(); // index only contains lowercased words
        if (word.Length < MinWordLength) return new List<string>();
        return _trie.Suggest(word, int.MaxValue)
            .Where(f => f.Value != null && f.Value.Count > 0) // skip words no longer present in any document
            .OrderBy(f => f.LevDist / (boostCommonWords ? (double)f.Value!.Count : 1d))
            .Take(10)
            .Select(f => new string(f.Word));
    }
    //IEnumerable<Term> expandTermsWithFuzzyMathes(Term[] terms) {
    //    var result = new List<Term>();
    //    foreach (var term in terms) {
    //        result.Add(term);
    //        if (term.Fuzzy) {
    //            var hits = _trie.Suggest(term.Word.ToCharArray());
    //            foreach (var hit in hits) {
    //                var similarTerm = new Term(new string(hit.Word), false, false, false);
    //                result.Add(similarTerm);
    //                Console.WriteLine($"Fuzzy match for '{term.Word}' found: '{similarTerm.Word}' with Levenshtein distance {hit.LevDist}");
    //            }
    //        }
    //    }
    //    return result;
    //}
    List<char[]> getWordVariations(string word, bool infix, bool fuzzy, int maxWordsEval) {
        // first variation is always the word itself, infix and fuzzy expansions are deduped
        // (the infix trie returns the word itself too, without dedup exact matches would be scored twice)
        var variations = new List<char[]>() { word.ToCharArray() };
        if (!infix && !fuzzy) return variations;
        var seen = new HashSet<string>() { word };
        if (infix && _infixTrie != null) {
            foreach (var w in _infixTrie.Retrieve(word)) {
                if (variations.Count >= maxWordsEval) return variations;
                if (seen.Add(new string(w))) variations.Add(w);
            }
        }
        if (fuzzy) {
            foreach (var w in fuzzyVariations(word, maxWordsEval)) {
                if (variations.Count >= maxWordsEval) return variations;
                if (seen.Add(new string(w))) variations.Add(w);
            }
        }
        return variations;
    }
    char[][] fuzzyVariations(string word, int max) {
        var result = _trie.Suggest(word.ToCharArray(), max).Select(f => f.Word).ToArray();
        //Console.WriteLine($"Fuzzy variations for '{word}': {string.Join(", ", result.Select(r => new string(r)))}");
        return result;
    }
    public IEnumerable<KeyValuePair<int, double>> Search(TermSet searches, out int totalHits, bool sorted, int skip, int take, int maxHitsEval, int maxWordsEval, bool orSearch) { // Be careful with changes as some logic doubles with SearchIdsUnsorted() method...
        totalHits = 0;
        if (searches.Terms.Length == 0) return [];
        var results = new List<Dictionary<int, double>>();
        var totalDocDount = _docWordCounts.DocCount;
        var averageDocWordCount = _docWordCounts.AverageWordCount;
        int alternativeTotalCount = -1;
        double score = 0;
        foreach (var expression in searches.Terms) {
            var scorePerNodeId = new Dictionary<int, double>();
            var searched = false;
            foreach (var alternative in expression.Words) {
                var word = alternative;
                if (word.Length > MaxWordLength) word = word.Substring(0, MaxWordLength);
                if (word.Length < MinWordLength) continue;
                searched = true;
                var variation = 1;
                foreach (var w in getWordVariations(word, expression.Infix, expression.Fuzzy, maxWordsEval)) {
                    var matches = expression.Prefix ? _trie.SearchPrefix(w, maxWordsEval) : _trie.SearchExact(w);
                    foreach (var hits in matches) {
                        if (hits == null) throw new NullReferenceException();
                        double docsWithHit = hits.Count;
                        foreach (var hit in hits.Values.Take(maxHitsEval)) {
                            if (sorted) {
                                if (!_docWordCounts.TryGet(hit.NodeId, out var docWordCount)) continue; // stale hit, doc no longer has a word count (partially deindexed), skip it instead of failing the search
                                var bm25 = BM25.Score(hit.Hits, docsWithHit, docWordCount, averageDocWordCount, totalDocDount);
                                score = bm25 / variation; // isFirstVariation == exact match
                            }
                            if (scorePerNodeId.TryGetValue(hit.NodeId, out var score0)) {
                                scorePerNodeId[hit.NodeId] = score0 + score;
                            } else {
                                scorePerNodeId.Add(hit.NodeId, score);
                            }
                        }
                    }
                    variation++;
                }
            }
            if (!searched) continue;
            if (!orSearch && scorePerNodeId.Count == 0) return []; // AND search with a term without hits can never match
            results.Add(scorePerNodeId);
        }
        IEnumerable<KeyValuePair<int, double>> result = orSearch ? SearchSetOperations.Union(results) : SearchSetOperations.Intersection(results);
        totalHits = alternativeTotalCount > -1 ? alternativeTotalCount : result.Count();
        if (sorted) result = result.OrderByDescending(i => i.Value);
        if (skip > 0) result = result.Skip(skip);
        if (take > 0) result = result.Take(take);
        return result;
    }
    /// <summary>
    /// Which words the given nodes hold, and how often. Every term of the index is visited and its
    /// postings tested for membership of the set, so the cost is the size of the index rather than
    /// the size of the set: counting the words of three nodes costs what counting three million
    /// costs. <see cref="WordCountOptions.MaxPostingsEvaluated"/> is what bounds that.
    ///
    /// Single threaded on purpose. The walk itself is read-only and runs under the store's read
    /// lock, but <see cref="IdSet.Has"/> builds its lookup accelerator on first use, so several
    /// threads probing one set would race over it. Splitting the root's children across threads is
    /// the obvious next step if this ever becomes the slow part, and wants that accelerator built
    /// up front and a per-thread heap merged at the end.
    /// </summary>
    public WordCountSet CountWords(IdSet subset, WordCountOptions options) {
        if (subset.Count == 0) return WordCountSet.Empty;
        var timer = Stopwatch.StartNew();
        var maxWords = Math.Max(1, options.MaxWords);
        var minDocuments = Math.Max(1, options.MinDocuments);
        var minLength = Math.Max(MinWordLength, options.MinWordLength);
        var ignore = options.Ignore == null || options.Ignore.Count == 0 ? null : new SpanStringSet(options.Ignore);
        var excludeNumbers = options.ExcludeNumbers;
        var budget = options.MaxPostingsEvaluated > 0 ? options.MaxPostingsEvaluated : long.MaxValue;
        // The best so far as a min-heap: its top is the word the next one has to beat, which is also
        // what lets the walk put off making a string until a word has earned one.
        var best = new PriorityQueue<WordCount, WordCount>(Comparer<WordCount>.Create((a, b) => WordCount.Descending.Compare(b, a)));
        var distinct = 0;
        long evaluated = 0;
        var truncated = false;
        _trie.Walk((word, hits) => {
            if (truncated || hits == null) return;
            // the index's own count of the word, pending lazy removal already subtracted. It may
            // still include a hit on a partially deindexed node - the same number BM25 scores with,
            // and one an id set cannot contain, so it only ever shows up in DocumentsInIndex
            var postings = hits.Count;
            if (postings == 0) return; // a word left behind by deindexing, the trie keeps the node
            if (word.Length < minLength) return;
            if (ignore != null && ignore.Contains(word)) return;
            // both tests are made on the span, before the word has earned a string of its own
            if (excludeNumbers && WordCountOptions.IsNumber(word)) return;
            if (evaluated + postings > budget) {
                // the walk cannot be stopped from inside, but from here on it only visits terms and
                // never their postings, which is the cheap half of it
                truncated = true;
                return;
            }
            evaluated += postings;
            var documents = 0;
            long occurrences = 0;
            foreach (var hit in hits.Values) {
                if (!subset.Has(hit.NodeId)) continue;
                documents++;
                occurrences += hit.Hits;
            }
            if (documents == 0) return;
            distinct++;
            if (documents < minDocuments) return;
            if (best.Count >= maxWords) {
                var weakest = best.Peek();
                // strictly worse is dropped without a string; a tie goes on to be enqueued, because
                // ties are settled by the word itself and that means having it
                if (documents < weakest.Documents || (documents == weakest.Documents && occurrences < weakest.Occurrences)) return;
            }
            var counted = new WordCount(new string(word), documents, occurrences, postings);
            best.Enqueue(counted, counted);
            if (best.Count > maxWords) best.Dequeue();
        });
        var words = best.UnorderedItems.Select(i => i.Element).ToArray();
        Array.Sort(words, WordCount.Descending);
        _countCost.Record(evaluated, timer.Elapsed);
        return new WordCountSet(words, distinct, (int)_docWordCounts.DocCount, evaluated, truncated);
    }
    /// <summary>What <see cref="CountWords"/> would cost now: the documents' words in all, as the
    /// most postings the walk can visit, at the rate the last big count ran at (see
    /// <see cref="WordCountCostModel"/>).</summary>
    public TimeSpan EstimateCountWordsDuration(WordCountOptions options) => _countCost.Estimate(_docWordCounts.TotalWordCount, options);
    public int GetTotalWordCount() => 0;
    public int GetTotalTextLength() => 0;
    public int GetUniqueWordCount() => _trie.CountWords();
    public void ReadState(IReadStream stream) {

        // word counts
        _docWordCounts = new DocWordCounts();
        _docWordCounts.ReadState(stream);

        // read word trie
        _trie = new();
        _trie.Read(stream);
        if (InfixSearch && _infixTrie != null) _trie.ForEachWord(word => _infixTrie.Add(word, word.ToCharArray()));

        // read values
        var wordCount = stream.ReadVerifiedInt();
        for (int n = 0; n < wordCount; n++) {
            var word = stream.ReadString();
            var cKey = word.ToCharArray();
            if (_trie.TryGetValueNodeRef(cKey, out var nodeRef)) {
                if (nodeRef.Value == null) {
                    var nodeIds = stream.ReadIntArray();
                    var hits = stream.ReadByteArray();
                    var wordHits = new WordHit[nodeIds.Length];
                    for (int m = 0; m < hits.Length; m++) wordHits[m] = new WordHit(nodeIds[m], hits[m]);
                    nodeRef.Value = new(wordHits);
                } else {
                    throw new InvalidDataException(); // all word nodes should be empty
                }
            } else {
                throw new InvalidDataException(); // all words should match
            }
        }
    }
    public void WriteState(IAppendStream stream) {
        
        // word counts
        _docWordCounts.WriteState(stream);

        // word trie
        _trie.Write(stream);

        // values
        stream.WriteVerifiedInt(_trie.CountWords());
        _trie.ForEachWordAndValue((word, value) => {
            stream.WriteString(word);
            if (value == null) throw new NullReferenceException();
            var hits = value.Values.ToArray(); // single enumeration
            var nodeIds = new int[hits.Length];
            var counts = new byte[hits.Length];
            for (int i = 0; i < hits.Length; i++) {
                nodeIds[i] = hits[i].NodeId;
                counts[i] = hits[i].Hits;
            }
            stream.WriteIntArray(nodeIds);
            stream.WriteByteArray(counts);
        });

    }
    public void CompressMemory() {
        _trie.ForEachValue(v => v?.Compress());
        // logic to remove empty nodes added later....
    }
    public void Dispose() {
    }
    public void ClearCache() {

    }
}
