using System.Runtime.InteropServices;
using System.Text;
namespace Relatude.DB.Common;

// chars that are LetterOrDigit are included
// chars that are "DIVIDERS" are replaced with space ( word separator )
// chars that are neither "DIVIDERS"  nor LetterOrDigit are ignored ( melts words together )
// SPACE is word separator
// TO clean a search expression, use SearchUtil...
// TO clean a text for indexing, use IndexUtil...

// Main difference is that SearchUtil allows wildcards and fuzzy characters
// IndexUtil has more optimization for speed as it is called on larger texts

public static class SearchConst {
    public const char WILDCARD = '*';
    public const char FUZZY = '~';
    public const char DIVIDER = ' ';
    public const string DIVIDERS = " \t\n\r,.=/\\?&|+-*()[]{}:";
    public const string KEEP = "'"; // keep apostrophes, as in "O'Connor" or "it's"
    public static bool Keep(char c) => char.IsLetterOrDigit(c) || SearchConst.KEEP.Contains(c);
}
public static class SearchUtil {
    /// <summary>
    /// The search text with its operators removed. A wildcard or a fuzzy marker is an instruction to
    /// the word index; an embedding model has no idea what they mean and only sees noise in the
    /// middle of the query, so the semantic half of a search is given the plain words instead.
    /// </summary>
    public static string StripOperators(string search) {
        if (string.IsNullOrEmpty(search)) return search;
        if (!search.Contains(SearchConst.WILDCARD) && !search.Contains(SearchConst.FUZZY)) return search; // by far the common case
        var sb = new StringBuilder(search.Length);
        foreach (var c in search) if (c != SearchConst.WILDCARD && c != SearchConst.FUZZY) sb.Append(c);
        return sb.ToString();
    }
    public static string Clean(string search, int minWordLength, int maxWordLength) {
        if (string.IsNullOrWhiteSpace(search)) return string.Empty;
        var sb = new StringBuilder();
        search = search.ToLowerInvariant(); // must match the invariant lowercasing used when indexing
        foreach (var c in search) {
            if (SearchConst.Keep(c) || c == SearchConst.WILDCARD || c == SearchConst.FUZZY) sb.Append(c);
            else if (SearchConst.DIVIDERS.Contains(c)) sb.Append(SearchConst.DIVIDER);
        }
        var terms = sb.ToString().Split(SearchConst.DIVIDER, StringSplitOptions.RemoveEmptyEntries);
        sb = new StringBuilder();
        foreach (var term in terms) {
            var termWithOutSpecialChars = term
                .Replace(SearchConst.WILDCARD.ToString(), string.Empty)
                .Replace(SearchConst.FUZZY.ToString(), string.Empty);
            if (termWithOutSpecialChars.Length < minWordLength) continue;
            if (sb.Length > 0) sb.Append(SearchConst.DIVIDER);
            if (term.Length > maxWordLength) sb.Append(term[..maxWordLength]);
            else sb.Append(term);
        }
        return sb.ToString();
    }
}
public static class IndexUtil {
    // A bit messy, but optimized for speed as this is called on large texts and all docs.
    // A single table lookup per character does both the classification and the lowercasing:
    //   0 = not determined yet, 1 = replace with space ( word separator ), 2 = ignore
    //   anything else = the lowercased character to include
    // A character that is kept is a letter, digit or apostrophe, so its lowercase is never 0, 1 or 2.
    const char UNSET = '\0', DIVIDER = '\u0001', IGNORE = '\u0002';
    // invariant, the cache is process wide and must not depend on the current thread culture
    static char classify(char c) => SearchConst.Keep(c) ? char.ToLowerInvariant(c) : SearchConst.DIVIDERS.Contains(c) ? DIVIDER : IGNORE;
    static readonly char[] _ascii = buildAscii(); // 256 bytes, stays in L1 and covers almost all text
    static readonly char[] _map = new char[char.MaxValue + 1]; // filled lazily, U+FFFF is a legal char in a string
    static char[] buildAscii() {
        var table = new char[128];
        for (var i = 0; i < table.Length; i++) table[i] = classify((char)i);
        return table;
    }
    static char map(char c) {
        if (c < 128) return _ascii[c];
        var m = _map[c];
        return m == UNSET ? _map[c] = classify(c) : m;
    }
    // stopWords: words left out, and not counted as words of the text
    public static Dictionary<char[], byte> Clean(string text, int minWordLength, int maxWordLength, out int wordCount, SpanStringSet? stopWords = null) {
        // rough guess at the number of distinct words, saves the dictionary a handful of rehashing growths
        var wc = new Dictionary<char[], byte>(Math.Clamp(text.Length / 10, 8, 2048), CharArrayComparer.Instance);
        var count = 0;
        var buffer = new char[maxWordLength];
        // Reusable lookup keys, one per word length. Each word is copied into the key array of its
        // own length and looked up with it. Only when the word turns out to be new does the
        // dictionary take ownership of the array and the slot get a fresh one, so repeated words
        // allocate nothing at all.
        var pool = new char[maxWordLength + 1][];
        var pos = 0;
        foreach (var c in text.AsSpan()) {
            var m = map(c);
            if (m > IGNORE) { // by far the most common case: a character of the word itself
                if (pos < maxWordLength) buffer[pos++] = m;
            } else if (m == DIVIDER) { // add word
                if (pos >= minWordLength && !stopped(stopWords, buffer, pos)) add(buffer, pos, pool, wc, ref count);
                pos = 0;
            }
        }
        if (pos >= minWordLength && !stopped(stopWords, buffer, pos)) add(buffer, pos, pool, wc, ref count);
        wordCount = count;
        return wc;
        static void add(char[] buffer, int length, char[][] pool, Dictionary<char[], byte> wc, ref int count) {
            var word = pool[length] ??= new char[length];
            buffer.AsSpan(0, length).CopyTo(word);
            count++;
            ref var occurrences = ref CollectionsMarshal.GetValueRefOrAddDefault(wc, word, out var existed);
            if (existed) {
                if (occurrences < byte.MaxValue) occurrences++;
            } else {
                occurrences = 1;
                pool[length] = null!; // the dictionary owns this array now
            }
        }
    }
    // Same as Clean above, but the words come back as strings. Faster than cleaning into char[]
    // and converting afterwards: the framework string dictionary has a hand tuned ordinal comparer,
    // where a Dictionary<char[],..> pays an interface call for every hash and every comparison.
    public static Dictionary<string, byte> CleanToStrings(string text, int minWordLength, int maxWordLength, out int wordCount, SpanStringSet? stopWords = null) {
        var wc = new Dictionary<string, byte>(Math.Clamp(text.Length / 10, 8, 2048)); // default comparer on purpose, it is the fast one
        var count = 0;
        var buffer = new char[maxWordLength];
        var pos = 0;
        foreach (var c in text.AsSpan()) {
            var m = map(c);
            if (m > IGNORE) {
                if (pos < maxWordLength) buffer[pos++] = m;
            } else if (m == DIVIDER) {
                if (pos >= minWordLength && !stopped(stopWords, buffer, pos)) add(buffer, pos, wc, ref count);
                pos = 0;
            }
        }
        if (pos >= minWordLength && !stopped(stopWords, buffer, pos)) add(buffer, pos, wc, ref count);
        wordCount = count;
        return wc;
        static void add(char[] buffer, int length, Dictionary<string, byte> wc, ref int count) {
            count++;
            // A repeated word does allocate a string that is thrown away again. Avoiding that with a
            // memo of already seen words was measured and came out slower: the allocation is cheaper
            // than the extra probe needed to find the existing instance.
            ref var occurrences = ref CollectionsMarshal.GetValueRefOrAddDefault(wc, new string(buffer, 0, length), out var existed);
            if (existed) {
                if (occurrences < byte.MaxValue) occurrences++;
            } else {
                occurrences = 1;
            }
        }
    }
    static bool stopped(SpanStringSet? stopWords, char[] buffer, int length) => stopWords != null && stopWords.Contains(buffer.AsSpan(0, length));
    public static string Clean(string text, int minWordLength, int maxWordLength) {
        var sb = new StringBuilder(text.Length);
        var buffer = new char[maxWordLength];
        var pos = 0;
        foreach (var c in text.AsSpan()) {
            var m = map(c);
            if (m > IGNORE) {
                if (pos < maxWordLength) buffer[pos++] = m;
            } else if (m == DIVIDER) {
                if (pos >= minWordLength) append(buffer, pos, sb);
                pos = 0;
            }
        }
        if (pos >= minWordLength) append(buffer, pos, sb);
        return sb.ToString();
        static void append(char[] buffer, int length, StringBuilder sb) {
            if (sb.Length > 0) sb.Append(SearchConst.DIVIDER);
            sb.Append(buffer, 0, length);
        }
    }
}
class CharArrayComparer : IEqualityComparer<char[]> {
    public static IEqualityComparer<char[]> Instance = new CharArrayComparer();
    public bool Equals(char[]? x, char[]? y) {
        if (x == null) throw new ArgumentNullException("x");
        if (y == null) throw new ArgumentNullException("y");
        if (x.Length != y.Length) return false;
        for (var i = 0; i < x.Length; i++) if (x[i] != y[i]) return false;
        return true;
    }
    public int GetHashCode(char[] array) {
        if (array.Length == 0) return 17; // guard, indexing into an empty array would throw
        unchecked {
            int hash = 17;
            hash = 31 * hash + array[0].GetHashCode();
            hash = 31 * hash + array[array.Length / 2].GetHashCode();
            hash = 31 * hash + array[array.Length - 1].GetHashCode();
            hash = 31 * hash + array.Length;
            return hash;
        }
    }
}
// A set of strings that can be probed with a span, so a candidate word never has to be turned into
// a string just to find out whether it is in the set. Open addressing with linear probing, and a hash
// over the first character, the last character and the length: the set is small and known up front,
// so the cost of the hash matters more than its quality.
public class SpanStringSet {
    readonly string[] _entries;
    readonly int _mask;
    public SpanStringSet(IEnumerable<string> words) {
        var all = words.Distinct().ToArray();
        var size = 4;
        while (size < all.Length * 4) size <<= 1; // load factor well below half, probes stay very short
        _entries = new string[size];
        _mask = size - 1;
        foreach (var w in all) {
            var i = hash(w.AsSpan()) & _mask;
            while (_entries[i] != null) i = (i + 1) & _mask;
            _entries[i] = w;
        }
    }
    static int hash(ReadOnlySpan<char> word) => (word[0] * 8191) ^ (word[^1] * 131) ^ (word.Length * 17);
    public bool Contains(ReadOnlySpan<char> word) {
        if (word.Length == 0) return false; // the hash would index out of range
        var i = hash(word) & _mask;
        while (true) {
            var e = _entries[i];
            if (e == null) return false;
            if (word.SequenceEqual(e)) return true;
            i = (i + 1) & _mask;
        }
    }
}
public class TermSet(SearchTerm[] terms) {
    public static TermSet Empty { get; } = new([]);
    public SearchTerm[] Terms { get; } = terms;
    public override string ToString() {
        if (Terms == null || Terms.Length == 0) return string.Empty;
        var sb = new StringBuilder();
        foreach (var search in Terms) {
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(search.ToString());
        }
        return sb.ToString();
    }
    /// <param name="stopWords">Words left out of the search, wildcard or fuzzy mark or not: the index lacks them.</param>
    /// <param name="searchWords">Whose replacements say what is looked for in place of a word.</param>
    public static TermSet Parse(string text, int minWordLength, int maxWordLength, bool allowInfix, SpanStringSet? stopWords = null, SearchWords? searchWords = null) {
        var cleaned = SearchUtil.Clean(text, minWordLength, maxWordLength); // leaves * ?
        if (string.IsNullOrEmpty(cleaned)) return Empty;
        var words = cleaned.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var searches = new List<SearchTerm>();
        foreach (var word in words) {
            var fuzzy = word.Contains(SearchConst.FUZZY);
            var strippedWord = fuzzy ? word.Replace(SearchConst.FUZZY.ToString(), string.Empty) : word;
            var prefix = strippedWord.EndsWith(SearchConst.WILDCARD);
            var infix = strippedWord.StartsWith(SearchConst.WILDCARD);
            strippedWord = strippedWord.Replace(SearchConst.WILDCARD.ToString(), string.Empty);
            if (strippedWord.Length == 0) continue;
            if (stopWords != null && stopWords.Contains(strippedWord)) continue;
            string[]? alternatives = null;
            if (searchWords != null && searchWords.TryGetSearched(strippedWord, out var searched)) {
                strippedWord = searched[0];
                if (searched.Length > 1) alternatives = searched[1..];
            }
            searches.Add(new(strippedWord, prefix, allowInfix ? infix : false, fuzzy, alternatives));
        }
        return new TermSet([.. searches]);
    }
}
public class SearchTerm(string word, bool prefix, bool infix, bool fuzzy, string[]? alternatives = null) {
    public string Word { get; } = word;
    /// <summary>Other words that count as this one (a replacement of the search words); null for none.</summary>
    public string[]? Alternatives { get; } = alternatives;
    /// <summary>The word and its alternatives.</summary>
    public IEnumerable<string> Words => Alternatives == null ? [Word] : [Word, .. Alternatives];
    public bool Prefix { get; } = prefix;
    public bool Infix { get; } = infix;
    public bool Fuzzy { get; } = fuzzy;
    public override string ToString() {
        var result = Word;
        if (Infix) result = SearchConst.WILDCARD + result;
        if (Fuzzy) result += SearchConst.FUZZY;
        if (Prefix) result += SearchConst.WILDCARD;
        if (Alternatives != null) result += "|" + string.Join("|", Alternatives); // part of what the sets are cached by
        return result;
    }
}


