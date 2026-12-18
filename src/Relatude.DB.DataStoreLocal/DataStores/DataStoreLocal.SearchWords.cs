using Relatude.DB.Common;
using Relatude.DB.DataStores.Indexes;
using System.Diagnostics;
namespace Relatude.DB.DataStores;

// The stop words and replacements of searches (SearchWords). The word indexes leave the stop words out and so do
// searches in them, so the two must agree: the store keeps the words in force with its index record, which it reads
// before it makes its indexes and before it can read a node. A stop word added is left out of searches at once and
// of what is indexed from then on. One taken off stays left out (Held) until the word indexes are made again, as
// they lack it for everything indexed meanwhile. A list is a language's; an index of a culture leaves out the lists
// of its culture's code as it was when the indexes were last made, an index of no culture all of them.
public sealed partial class DataStoreLocal {
    sealed class SearchWordsRecord {
        public SearchWords Words { get; set; } = new();
        /// <summary>Stop words taken off since the word indexes were made, by the key of their list.</summary>
        public Dictionary<string, string[]> Held { get; set; } = [];
        public bool AddedSinceRebuild { get; set; }
        public Dictionary<Guid, string> CultureCodes { get; set; } = [];
    }
    SearchWordsRecord? _searchWords; // null: none were ever set
    bool _wordIndexesBeingMade;
    readonly Dictionary<string, (Guid? culture, WordIndexWords words)> _wordIndexWords = [];
    /// <summary>The replacements a search goes by.</summary>
    internal SearchWords? SearchWordsInForce => _searchWords?.Words;
    internal WordIndexWords wordsOfIndex(string uniqueKey, Guid? cultureId) {
        var words = new WordIndexWords { StopWords = stopWordsOf(cultureId) };
        lock (_wordIndexWords) _wordIndexWords[uniqueKey] = (cultureId, words);
        return words;
    }
    SpanStringSet? stopWordsOf(Guid? cultureId) {
        var record = _searchWords;
        if (record == null) return null;
        string? code = null;
        if (cultureId is { } id && id != Guid.Empty && !record.CultureCodes.TryGetValue(id, out code)) {
            // a culture made since: written with the record when its indexes are (syncCultureIndexes)
            if (_nativeModelStore != null && _nativeModelStore.TryGetCultureCode(id, out var known) && !string.IsNullOrEmpty(known)) record.CultureCodes[id] = code = known;
        }
        var words = new HashSet<string>();
        foreach (var (key, list) in record.Words.StopWords) if (SearchWords.AppliesTo(key, code)) words.UnionWith(list);
        foreach (var (key, list) in record.Held) if (SearchWords.AppliesTo(key, code)) words.UnionWith(list);
        return words.Count == 0 ? null : new SpanStringSet(words);
    }
    void applyStopWords() {
        lock (_wordIndexWords) foreach (var (culture, words) in _wordIndexWords.Values) words.StopWords = stopWordsOf(culture);
    }
    Dictionary<Guid, string> cultureCodes(Dictionary<Guid, string>? kept) {
        var codes = kept == null ? [] : new Dictionary<Guid, string>(kept);
        foreach (var id in _nativeModelStore.CultureIdsInOrder) {
            if (!codes.ContainsKey(id) && _nativeModelStore.TryGetCultureCode(id, out var code) && !string.IsNullOrEmpty(code)) codes[id] = code;
        }
        return codes;
    }
    // the word indexes hold everything again, with the stop words as they are now
    void wordIndexesMadeAgain() {
        if (_searchWords == null) return;
        _searchWords.Held = [];
        _searchWords.AddedSinceRebuild = false;
        applyStopWords();
    }
    SearchWordsState searchWordsState() => new() {
        Words = _searchWords?.Words,
        StillLeftOut = _searchWords == null ? [] : new(_searchWords.Held),
        IndexesHoldStopWords = _searchWords?.AddedSinceRebuild ?? false,
        HasWordIndexes = hasWordsIndexed(),
    };
    public SearchWordsState GetSearchWords() {
        _lock.EnterReadLock();
        try {
            return searchWordsState();
        } finally {
            _lock.ExitReadLock();
        }
    }
    public SearchWordsState SetSearchWords(SearchWords words) {
        words = SearchWords.Parse(words.StopWordsText(), words.ReplacementsText()); // words as the indexes hold them
        _lock.EnterWriteLock();
        try {
            validateDatabaseState();
            var before = _searchWords;
            if (before != null && before.Words.SameAs(words)) return searchWordsState();
            var indexed = hasWordsIndexed();
            var leftOutBefore = new Dictionary<string, string[]>();
            if (before != null) {
                foreach (var key in before.Words.StopWords.Keys.Union(before.Held.Keys)) {
                    leftOutBefore[key] = [.. before.Words.StopWords.GetValueOrDefault(key, []).Union(before.Held.GetValueOrDefault(key, []))];
                }
            }
            var held = new Dictionary<string, string[]>();
            var added = before?.AddedSinceRebuild ?? false;
            if (indexed) {
                foreach (var (key, list) in leftOutBefore) {
                    string[] takenOff = [.. list.Except(words.StopWords.GetValueOrDefault(key, []))];
                    if (takenOff.Length > 0) held[key] = takenOff;
                }
                foreach (var (key, list) in words.StopWords) {
                    if (list.Except(leftOutBefore.GetValueOrDefault(key, [])).Any()) added = true;
                }
            }
            _searchWords = new() { Words = words, Held = held, AddedSinceRebuild = added, CultureCodes = cultureCodes(before?.CultureCodes) };
            applyStopWords();
            writeIndexRecord();
            _sets.ClearCache();
            LogInfo("Search words set: " + words.StopWords.Values.Sum(l => l.Length).To1000N() + " stop words in " + words.StopWords.Count + " lists, "
                + words.Replacements.Length + " replacements. ");
            return searchWordsState();
        } finally {
            _lock.ExitWriteLock();
        }
    }
    /// <summary>
    /// Empties every word index and fills it from the nodes, under the write lock: nothing reads or writes
    /// meanwhile. Stopped half way, the next open makes them from the log.
    /// </summary>
    public void RebuildWordIndexes(Action<double>? progress = null) {
        if (RevertWindowIsActive) throw new InvalidOperationException("The word indexes cannot be made again while a revert window is active. ");
        var activityId = RegisterActvity(DataStoreActivityCategory.RunningTask, "Making the word indexes again");
        try {
            FlushToDisk(true, activityId); // most of it before the lock
            _lock.EnterWriteLock();
            try {
                if (_revertWindow != null) throw new InvalidOperationException("The word indexes cannot be made again while a revert window is active. ");
                FlushToDisk(true, activityId);
                validateDatabaseState();
                var indexes = _definition.GetAllIndexes().OfType<IWordIndex>().Cast<IIndex>().ToList();
                if (_searchWords != null) _searchWords.CultureCodes = cultureCodes(null);
                wordIndexesMadeAgain();
                _wordIndexesBeingMade = true;
                writeIndexRecord();
                try {
                    Engines.BeginTransaction();
                    foreach (var index in indexes) ((IWordIndex)index).Reset();
                    var checkpointAt = 20000;
                    fillIndexes(indexes, "word index", (read, total) => {
                        UpdateActivity(activityId, "Making the word indexes again", total == 0 ? 100 : (int)(100L * read / total));
                        progress?.Invoke(total == 0 ? 1 : (double)read / total);
                        if (read < checkpointAt) return;
                        checkpointAt = read + 20000;
                        // what a persisted index has gathered goes to disk, so memory holds a part of it at a time
                        Engines.CommitTransaction(_wal.LastTimestamp);
                        Engines.MakeDurable(_wal.LastTimestamp);
                        Engines.BeginTransaction();
                    });
                    Engines.CommitTransaction(_wal.LastTimestamp);
                    Engines.MakeDurable(_wal.LastTimestamp);
                    foreach (var index in indexes) index.SaveStateForMemoryIndexes(_wal.LastTimestamp, _wal.FileId);
                    markEnginesChanged();
                } catch (Exception err) {
                    throw createCriticalErrorAndSetDbToErrorState("Failed making the word indexes again. ", err);
                }
                _wordIndexesBeingMade = false;
                writeIndexRecord();
                _sets.ClearCache();
            } finally {
                _lock.ExitWriteLock();
            }
        } finally {
            DeRegisterActivity(activityId);
        }
    }
}
