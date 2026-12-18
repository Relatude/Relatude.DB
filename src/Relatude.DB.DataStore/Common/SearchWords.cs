using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
namespace Relatude.DB.Common;

/// <summary>
/// The words a database leaves out of its word indexes and its searches (stop words, by language), and the words
/// a search looks for in place of the ones typed (replacements). Set with <c>IDataStore.SetSearchWords</c>; the
/// database keeps them with its indexes.
/// </summary>
public sealed partial class SearchWords {
    /// <summary>The key of the stop words of every language.</summary>
    public const string AllLanguages = "*";
    /// <summary>Stop words by language code ("en", "nb-NO"), lower case, <see cref="AllLanguages"/> for every language.</summary>
    public Dictionary<string, string[]> StopWords { get; set; } = [];
    /// <summary>
    /// A line a rule: "bike, bicycle" has a search for either find both, "colour => color" has a search for the
    /// first look for the second alone ("a, b => c, d": a or b look for c and d).
    /// </summary>
    public string[] Replacements { get; set; } = [];

    /// <summary>A word as the indexes hold it, or null when it is none or more than one.</summary>
    public static string? Word(string? text) {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var cleaned = IndexUtil.Clean(text, 1, 200);
        return cleaned.Length == 0 || cleaned.Contains(SearchConst.DIVIDER) ? null : cleaned;
    }
    [GeneratedRegex(@"^\s*(\*|[A-Za-z]{2,3}(?:-[A-Za-z0-9]{2,8})*)\s*:(.*)$")]
    private static partial Regex languageLine();
    static readonly char[] _between = [',', ';', ' ', '\t'];
    /// <summary>
    /// Reads the two texts: stop words a language a line ("en: the, and"; a line naming no language is every
    /// language's), replacements a rule a line.
    /// </summary>
    public static SearchWords Parse(string? stopWords, string? replacements) {
        var byLanguage = new Dictionary<string, List<string>>();
        foreach (var line in linesOf(stopWords)) {
            var m = languageLine().Match(line);
            var key = m.Success ? m.Groups[1].Value.ToLowerInvariant() : AllLanguages;
            var rest = m.Success ? m.Groups[2].Value : line;
            if (!byLanguage.TryGetValue(key, out var words)) byLanguage[key] = words = [];
            foreach (var part in rest.Split(_between, StringSplitOptions.RemoveEmptyEntries)) {
                if (Word(part) is { } word && !words.Contains(word)) words.Add(word);
            }
        }
        var rules = new List<string>();
        foreach (var line in linesOf(replacements)) {
            if (ruleOf(line) is not (var from, var to)) continue;
            var rule = to == null ? string.Join(", ", from) : string.Join(", ", from) + " => " + string.Join(", ", to);
            if (!rules.Contains(rule)) rules.Add(rule);
        }
        return new SearchWords {
            StopWords = byLanguage.Where(kv => kv.Value.Count > 0).ToDictionary(kv => kv.Key, kv => kv.Value.ToArray()),
            Replacements = [.. rules],
        };
    }
    static IEnumerable<string> linesOf(string? text) => (text ?? "").Split('\n', '\r').Select(l => l.Trim()).Where(l => l.Length > 0);
    // (from, null): words that find each other; (from, to): words searched for as others
    static (string[] from, string[]? to)? ruleOf(string line) {
        var arrow = line.IndexOf("=>", StringComparison.Ordinal);
        var from = wordsOf(arrow < 0 ? line : line[..arrow]);
        if (arrow < 0) return from.Length > 1 ? (from, null) : null;
        var to = wordsOf(line[(arrow + 2)..]);
        return from.Length > 0 && to.Length > 0 ? (from, to) : null;
    }
    static string[] wordsOf(string text) => [.. text.Split(_between, StringSplitOptions.RemoveEmptyEntries).Select(Word).OfType<string>().Distinct()];
    /// <summary>The stop words as <see cref="Parse"/> reads them.</summary>
    public string StopWordsText() {
        var sb = new StringBuilder();
        foreach (var (key, words) in StopWords.OrderBy(kv => kv.Key == AllLanguages ? "" : kv.Key, StringComparer.Ordinal)) {
            if (words.Length == 0) continue;
            if (sb.Length > 0) sb.Append('\n');
            sb.Append(key).Append(": ").Append(string.Join(", ", words));
        }
        return sb.ToString();
    }
    /// <summary>The replacements as <see cref="Parse"/> reads them.</summary>
    public string ReplacementsText() => string.Join("\n", Replacements);
    /// <summary>Whether a list of stop words is for a culture: its own code, its language's, or every language's.</summary>
    public static bool AppliesTo(string listKey, string? cultureCode) {
        if (listKey == AllLanguages) return true;
        if (string.IsNullOrEmpty(cultureCode)) return true; // read by every language
        if (cultureCode.Equals(listKey, StringComparison.OrdinalIgnoreCase)) return true;
        if (cultureCode.StartsWith(listKey + "-", StringComparison.OrdinalIgnoreCase)) return true;
        // "no" is Norwegian, whose cultures are nb and nn
        return listKey == "no" && (AppliesTo("nb", cultureCode) || AppliesTo("nn", cultureCode));
    }
    Dictionary<string, string[]>? _searched;
    /// <summary>What a search for the word looks for in its place: the first word, and the others beside it.</summary>
    public bool TryGetSearched(string word, out string[] searched) {
        _searched ??= searchedByWord();
        return _searched.TryGetValue(word, out searched!);
    }
    Dictionary<string, string[]> searchedByWord() {
        var result = new Dictionary<string, string[]>();
        foreach (var line in Replacements) {
            if (ruleOf(line) is not (var from, var to)) continue;
            foreach (var word in from) {
                string[] found = to ?? [word, .. from.Where(w => w != word)];
                result[word] = result.TryGetValue(word, out var before) ? [.. before.Union(found)] : found;
            }
        }
        return result;
    }
    /// <summary>Whether the two say the same.</summary>
    public bool SameAs(SearchWords? other) => other != null && StopWordsText() == other.StopWordsText() && ReplacementsText() == other.ReplacementsText();
}
/// <summary>The search words a database has, and how its word indexes stand to them.</summary>
public sealed class SearchWordsState {
    /// <summary>The words in force; null when none were ever set.</summary>
    public SearchWords? Words { get; init; }
    /// <summary>
    /// Words taken off the stop words that are still left out of searches, by language: the indexes lack them
    /// until they are made again (<c>IDataStore.RebuildWordIndexes</c>).
    /// </summary>
    public Dictionary<string, string[]> StillLeftOut { get; init; } = [];
    /// <summary>Stop words were added since the indexes were made, so the indexes hold words no search uses.</summary>
    public bool IndexesHoldStopWords { get; init; }
    /// <summary>Whether the datamodel has anything indexed by words.</summary>
    public bool HasWordIndexes { get; init; }
    [JsonIgnore]
    public bool RebuildAdvised => IndexesHoldStopWords || StillLeftOut.Count > 0;
}
/// <summary>The stop words one word index leaves out, which the database sets (null for none).</summary>
public sealed class WordIndexWords {
    volatile SpanStringSet? _stopWords;
    public SpanStringSet? StopWords { get => _stopWords; set => _stopWords = value; }
}
