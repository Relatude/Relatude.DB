using Relatude.DB.AI;
using Relatude.DB.Common;
using Relatude.DB.Datamodels;
using Relatude.DB.Datamodels.Properties;
using Relatude.DB.DataStores.Indexes;
using Relatude.DB.DataStores.Sets;
using Relatude.DB.IO;
using Relatude.DB.Query.Data;
using System.Diagnostics;
using System.Text.RegularExpressions;
namespace Relatude.DB.DataStores.Definitions.PropertyTypes;

/// <summary>
/// A property that can say which words a set of nodes holds, by reading its word index backwards.
/// Only a property indexed by words has one at all, and only some engines can walk their own terms,
/// so unlike <see cref="IGeoProperty"/> this can answer no - and when it does there is nothing to
/// fall back to: tokenizing the nodes again would be a different answer arrived at a different way.
/// </summary>
internal interface IWordCountProperty {
    bool CanCountWords(QueryContext ctx);
    bool TryCountWords(IdSet ids, WordCountOptions options, QueryContext ctx, out WordCountSet words);
    /// <summary>About how long a count would take; zero when the words cannot be counted at all.</summary>
    TimeSpan EstimateCountWordsDuration(WordCountOptions options, QueryContext ctx);
}

internal class StringProperty : ValueProperty<string>, IPropertyContainsValue, IWordCountProperty {
    SetRegister _sets;
    public StringProperty(StringPropertyModel pm, Definition def) : base(pm, def) {
        _isSystemTextIndexPropertyId = pm.Id == NodeConstants.SystemTextIndexPropertyId;
        PrefixSearch = pm.PrefixSearch;
        DefaultValue = pm.DefaultValue;
        _sets = def.Sets;
        InfixSearch = pm.InfixSearch;
        IndexedByWords = pm.IndexedByWords;
        IndexedBySemantic = pm.IndexedBySemantic;
        PropertyIdForVectors = pm.PropertyIdForEmbeddings;
        MinLength = pm.MinLength;
        MaxLength = pm.MaxLength;
        MinWordLength = pm.MinWordLength;
        MaxWordLength = pm.MaxWordLength;
        try {
            RegularExpression = pm.RegularExpression;
        } catch (ArgumentException ex) {
            throw new Exception("The RegularExpression of the property " + pm.CodeName + " is not valid. " + RegularExpressionErrors.Describe(ex), ex);
        }
        if (pm.LegalValues != null) _legalValues = new(pm.LegalValues, StringComparer.Ordinal);
        IgnoreDuplicateEmptyValues = pm.IgnoreDuplicateEmptyValues;
        StringType = pm.StringType;
        CaseSensitive = pm.CaseSensitive;
        _model = pm;
        _hasTransforms = pm.Trim || pm.CaseTransform != CaseTransform.NoTransform;
        if (!string.IsNullOrEmpty(pm.LegalCharacters)) _legalCharacters = [.. pm.LegalCharacters];
    }
    readonly StringPropertyModel _model;
    readonly bool _hasTransforms;
    readonly HashSet<char>? _legalCharacters;
    readonly HashSet<string>? _legalValues;
    IndexUtil<IWordIndex> _indexUtil = new();
    public IWordIndex GetWordIndex(QueryContext ctx) => _indexUtil.GetIndex(ctx);
    internal override void Initalize(DataStoreLocal store, Definition def, SettingsLocal config, IIOProvider io, AIEngine? ai) {
        if (IndexedByWords) {
            _indexUtil.Initalize(this, culture => IndexFactory.CreateWordIndex(store, this, culture, "words"));
        }
        base.Initalize(store, def, config, io, ai);
    }
    protected override void WriteValue(string v, IAppendStream stream) => stream.WriteString(v);
    /// <summary>Whether the words of this property can be counted over a set of nodes: it has to be
    /// indexed by words, and the engine holding that index has to be one that can walk its terms
    /// (the memory trie and the native text index).</summary>
    public bool CanCountWords(QueryContext ctx) => IndexedByWords && GetWordIndex(ctx) is IWordCountIndex { CanCountWords: true };
    public bool TryCountWords(IdSet ids, WordCountOptions options, QueryContext ctx, out WordCountSet words) {
        if (IndexedByWords && GetWordIndex(ctx) is IWordCountIndex counter && counter.CanCountWords) {
            words = counter.CountWords(ids, options);
            return true;
        }
        words = WordCountSet.Empty;
        return false;
    }
    public TimeSpan EstimateCountWordsDuration(WordCountOptions options, QueryContext ctx)
        => IndexedByWords && GetWordIndex(ctx) is IWordCountIndex { CanCountWords: true } counter ? counter.EstimateCountWordsDuration(options) : TimeSpan.Zero;
    protected override string ReadValue(IReadStream stream) => stream.ReadString();
    readonly public string? DefaultValue;
    readonly public int MinLength = 0;
    readonly public int MaxLength = int.MaxValue;
    readonly public StringValueType StringType;
    readonly public bool PrefixSearch;
    readonly public bool InfixSearch;
    readonly public bool IndexedByWords;
    readonly public bool IndexedBySemantic;
    readonly public Guid PropertyIdForVectors = Guid.Empty;
    readonly public bool IgnoreDuplicateEmptyValues;
    readonly public bool CaseSensitive;
    readonly public int MinWordLength = 3;
    readonly public int MaxWordLength = 30;
    readonly bool _isSystemTextIndexPropertyId;
    private string? _regularExpression;
    private Regex? _regEx;
    public string? RegularExpression {
        get => _regularExpression;
        private set {
            _regularExpression = value;
            // matched on every write, inside the write lock: a pattern that backtracks without end must
            // fail the write (RegexMatchTimeoutException) rather than hold the lock
            _regEx =string.IsNullOrEmpty(_regularExpression) ? null : new Regex(_regularExpression, RegexOptions.None, TimeSpan.FromSeconds(1));
        }
    }
    public override PropertyType PropertyType => PropertyType.String;
    public override object NormalizeValue(object value) {
        if (!_hasTransforms || value is not string s) return value;
        var stored = _model.ApplyTransforms(s);
        return string.Equals(stored, s, StringComparison.Ordinal) ? s : stored;
    }
    protected override IValueIndex<string> WrapValueIndex(IValueIndex<string> index)
        => UniqueValues && !CaseSensitive ? new CaseInsensitiveUniqueIndex(index) : index;
    public override bool ContainsValue(object value, QueryContext ctx) {
        var index = GetValueIndex(ctx);
        return index is CaseInsensitiveUniqueIndex caseInsensitive ? caseInsensitive.ContainsValueIgnoringCase((string)value) : index.ContainsValue((string)value);
    }
    public override void ValidateValue(object value, INodeData node) {
        var v = (string)value;
        if (v.Length > MaxLength) throw ConstraintMessages.TooLong(this, v, MaxLength);
        if (v.Length < MinLength) throw ConstraintMessages.TooShort(this, v, MinLength);
        if (_legalCharacters != null && v.Any(c => !_legalCharacters.Contains(c))) throw ConstraintMessages.IllegalCharacters(this, v, v.Where(c => !_legalCharacters.Contains(c)));
        if (_regEx != null && !_regEx.IsMatch(v)) throw ConstraintMessages.NoPatternMatch(this, v, _regularExpression!, _model.RegularExpressionMessage);
        var emptyMeansNotSet = v.Length == 0;
        if (_legalValues != null && !emptyMeansNotSet && !_legalValues.Contains(v)) throw ConstraintMessages.NotLegalValue(this, v, _model.LegalValues!);
    }
    /// <summary>The search as the word index is asked: without its stop words, with the store's replacements.</summary>
    internal TermSet TermsOf(string search, IWordIndex? wordIndex, DataStoreLocal db)
        => TermSet.Parse(search, MinWordLength, MaxWordLength, InfixSearch, wordIndex?.StopWords, db.SearchWordsInForce);
    ISemanticIndex? tryGetSemanticIndex(DataStoreLocal db, QueryContext ctx) {
        if (db._ai != null && IndexedBySemantic) {
            if (!db._definition.Properties.TryGetValue(this.PropertyIdForVectors, out var semProp))
                throw new Exception("Semantic property for vectors is not defined. ");
            if (semProp is FloatArrayProperty fa) {
                if (!fa.Indexed) throw new Exception("Semantic property " + semProp.CodeName + " is not indexed. ");
                if (!fa.Indexed) throw new NullReferenceException("Semantic index is null. ");
                return fa.GetSemanticIndex(ctx);
            } else {
                throw new Exception("Property for semantic index is not a SemanticProperty. ");
            }
        }
        return null;
    }
    public IdSet SearchForIdSet(string search, double ratioSemantic, float minimumVectorSimilarity, bool orSearch, int maxWordsEval, DataStoreLocal db, QueryContext ctx) {
        ISemanticIndex? semanticIndex = tryGetSemanticIndex(db, ctx);
        var wordIndex = IndexedByWords ? GetWordIndex(ctx) : null;
        var textSearches = TermsOf(search, wordIndex, db);
        var semanticText = SearchUtil.StripOperators(search); // the vector side gets the words, not the syntax
        if (IndexedByWords && IndexedBySemantic && ratioSemantic < 1 && ratioSemantic > 0) {
            var wordHits = wordIndex == null ? IdSet.Empty : wordIndex.SearchForIdSetUnranked(textSearches, orSearch, maxWordsEval);
            var sematicHits = semanticIndex == null || semanticIndex.MaxCount(search) == 0 ? IdSet.Empty : semanticIndex.SearchForIdSetUnranked(semanticText, minimumVectorSimilarity);
            return _sets.Union(wordHits, sematicHits);
        } else if (IndexedByWords && (ratioSemantic < 1 || !IndexedBySemantic)) {
            if (wordIndex == null) throw new NullReferenceException(nameof(wordIndex));
            return wordIndex.SearchForIdSetUnranked(textSearches, orSearch, maxWordsEval);
        } else if (IndexedBySemantic && (ratioSemantic > 0 || !IndexedByWords)) {
            if (semanticIndex == null) throw new NullReferenceException(nameof(MemorySemanticIndex));
            return semanticIndex.SearchForIdSetUnranked(semanticText, minimumVectorSimilarity);
        } else {
            return IdSet.Empty;
        }
    }
    internal IEnumerable<RawSearchHit> SearchForRankedHitData(IdSet baseSet, string search, double ratioSemantic, float minimumVectorSimilarity, bool orSearch, int pageIndex,
        int pageSize, int maxHitsEvaluated, int maxWordsEvaluated, DataStoreLocal db, QueryContext ctx, out int totalHits, out double innerSearchTimeMs) {
        ISemanticIndex? semanticIndex = tryGetSemanticIndex(db, ctx);
        var semanticText = SearchUtil.StripOperators(search); // the vector side gets the words, not the syntax
        if (ratioSemantic > 1) ratioSemantic = 1;
        else if (ratioSemantic < 0) ratioSemantic = 0;
        var useSemantic = ratioSemantic > 0.01 && IndexedBySemantic;
        var useWords = ratioSemantic < 0.99 && IndexedByWords;

        var wordIndex = IndexedByWords ? GetWordIndex(ctx) : null;
        var textSearches = TermsOf(search, wordIndex, db);

        //if (useSemantic && semanticIndex == null) throw new Exception("Current setup does not have a semantic index configured. ");
        if (useSemantic && (semanticIndex == null || semanticIndex.MaxCount(search) == 0)) useSemantic = false;

        //if (useWords && wordIndex == null) throw new Exception("Current setup does not have a text index configured. ");
        if (useWords && wordIndex == null) useWords = false;

        if (!useSemantic && !useWords) {
            totalHits = 0;
            innerSearchTimeMs = 0;
            return [];
        }

        List<RawSearchHit> wordHits;
        List<RawSearchHit> semanticHits;
        var sw = Stopwatch.StartNew();
        if (useWords && !useSemantic && maxHitsEvaluated == int.MaxValue) { // the index looks at the nodes of the base set alone, and answers the page
            var page = wordIndex!.SearchForRankedHitData(textSearches, baseSet, pageIndex, pageSize, maxWordsEvaluated, orSearch, out totalHits);
            innerSearchTimeMs = sw.Elapsed.TotalMilliseconds;
            return page;
        }
        // The word and vector indexes are shared by every node type in the store, and hold nodes the
        // query's own filters exclude, so the top hits of an index are not the top hits of the query.
        // Each index is asked for the whole evaluated window, and the hits outside the base set are
        // removed before anything is paged or counted. Asking an index for one page and filtering it
        // afterwards returns short or empty pages, and a total counted over nodes the query can never
        // return, whenever such nodes rank higher.
        if (useWords) {
            wordHits = [.. wordIndex!.SearchForRankedHitData(textSearches, 0, maxHitsEvaluated, maxHitsEvaluated, maxWordsEvaluated, orSearch, out _)
                .Where(h => baseSet.Has(h.NodeId))];
        } else {
            wordHits = [];
        }
        if (useSemantic) {
            semanticHits = [.. semanticIndex!.SearchForHitData(semanticText, maxHitsEvaluated, maxHitsEvaluated, minimumVectorSimilarity, out _)
                .Where(h => baseSet.Has(h.NodeId))];
        } else {
            semanticHits = [];
        }
        innerSearchTimeMs = sw.Elapsed.TotalMilliseconds;
        if (!useWords && !useSemantic) { // no search
            totalHits = 0;
            return [];
        }
        if (useWords && !useSemantic) { // only words
            totalHits = wordHits.Count;
            return wordHits.Skip(pageIndex * pageSize).Take(pageSize);
        }
        if (!useWords && useSemantic) { // only semantic
            totalHits = semanticHits.Count;
            return semanticHits.Skip(pageIndex * pageSize).Take(pageSize);
        }

        // Reciprocal Rank Fusion (RRF), score = 1 / (rank + k), where k is a constant
        const float k = 60; // constant to dampen the effect of lower ranked results, 60 is a commonly used value
        var ratio = (float)ratioSemantic;
        var wordHitsRanked = wordHits.Select((h, rank) => new RawSearchHit { NodeId = h.NodeId, Score = (1f / (rank + 1f + k)) });
        var semanticHitsRanked = semanticHits.Select((h, rank) => new RawSearchHit { NodeId = h.NodeId, Score = (1f / (rank + 1f + k)) });
        var combined = semanticHitsRanked.ToDictionary(h => h.NodeId, h => h.Score * ratio); // weighted score by semantic ratio
        foreach (var hit in wordHitsRanked) {
            var score = hit.Score * (1f - ratio); // weighted score by (1 - semantic ratio)
            if (combined.TryGetValue(hit.NodeId, out var s2)) score += s2;
            combined[hit.NodeId] = score;
        }
        totalHits = combined.Count;
        return combined.OrderByDescending(kv => kv.Value)
            .Select(kv => new RawSearchHit { NodeId = kv.Key, Score = kv.Value })
            .Skip(pageIndex * pageSize).Take(pageSize);

    }
    internal TextSample GetTextSample(TermSet search, string sourceText, int maxLength) {
        return new TextSample(search, sourceText, maxLength);
    }
    internal string GetSemanticSample(string search, string sourceText, DataStoreLocal db, QueryContext ctx) {
        ISemanticIndex? semanticIndex = tryGetSemanticIndex(db, ctx);
        return semanticIndex!.GetSample(search, sourceText);
    }
    internal string GetSemanticContextText(string question, string sourceText, DataStoreLocal db, QueryContext ctx) {
        ISemanticIndex? semanticIndex = tryGetSemanticIndex(db, ctx);
        return semanticIndex!.GetContextText(question, sourceText);
    }
    internal string GetWordContextText(string question, string sourceText) {
        return sourceText;
    }
    public override object ValueForIndex(IIndex index, object value)
        => StringType == StringValueType.HTML && index is IWordIndex && value is string html ? HtmlText.ToText(html) : value;
    override public bool IsNodeRelevantForIndex(Guid nodeTypeId, IIndex index) {
        // special handling for system text index property, allowing different node types to be indexed or not
        if (!_isSystemTextIndexPropertyId) return true;
        if (index is DataStores.Indexes.MemorySemanticIndex) {
            return Definition.NodeTypes[nodeTypeId].Model.SemanticIndex!.Value;
        }
        if (index is DataStores.Indexes.IWordIndex) {
            return Definition.NodeTypes[nodeTypeId].Model.TextIndex!.Value;
        }
        throw new Exception("Internal text index property should only be indexed by semantic or word index. ");
    }
    public override bool SatisfyValueRequirement(object? value1, object? value2, ValueRequirement requirement) {
        var v1 = StringPropertyModel.ForceValueType(value1, out _);
        var v2 = StringPropertyModel.ForceValueType(value2, out _);
        return requirement switch {
            ValueRequirement.Equal => v1 == v2,
            ValueRequirement.NotEqual => v1 != v2,
            _ => throw new NotImplementedException(),
        };
    }
    public override bool AreValuesEqual(object v1, object v2) {
        if (v1 is string s1 && v2 is string s2) return s1 == s2;
        return false;
    }
}
