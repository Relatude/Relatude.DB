namespace Relatude.DB.DataStores.Indexes.TextIndexing;

/// <summary>
/// Finds the terms within a Levenshtein distance of a word in a sorted run of terms. The distance is worked out a letter
/// of the term at a time and kept for each length of its beginning, so a term costs only the letters it does not share
/// with the one before; and a beginning that is already too far from the word rules out every term that has it, which are
/// next to each other and passed over together.
/// </summary>
internal sealed class SimilarTerms(string word, int maxDistance) {
    const int _tooFar = 1000;
    readonly int _width = word.Length + 1;
    int[] _rows = firstRow(word.Length); // row n: the distances of the term's first n letters to every beginning of the word
    char[] _term = new char[64];
    int _known; // letters of _term the rows hold for

    static int[] firstRow(int length) {
        var rows = new int[(length + 1) * 8];
        for (var i = 0; i <= length; i++) rows[i] = i;
        return rows;
    }

    /// <summary>The distance when it is within the limit, else -1; <paramref name="deadLetters"/> then says how many of the term's first letters rule it out, 0 when it takes the whole term.</summary>
    public int Distance(ReadOnlySpan<char> term, out int deadLetters) {
        deadLetters = 0;
        var shared = 0;
        var most = Math.Min(_known, term.Length);
        while (shared < most && _term[shared] == term[shared]) shared++;
        if (_term.Length < term.Length) _term = new char[term.Length * 2];
        term.CopyTo(_term);
        _known = shared;
        // past this length no term is near enough, but what it begins with may still be another's
        var letters = Math.Min(term.Length, word.Length + maxDistance);
        if (_rows.Length < (letters + 1) * _width) Array.Resize(ref _rows, (letters + 1) * _width * 2);
        for (var n = shared + 1; n <= letters; n++) {
            var above = _rows.AsSpan((n - 1) * _width, _width);
            var row = _rows.AsSpan(n * _width, _width);
            var c = term[n - 1];
            var least = row[0] = n;
            for (var j = 1; j < row.Length; j++) {
                var d = Math.Min(above[j], row[j - 1]) + 1;
                var same = above[j - 1] + (word[j - 1] == c ? 0 : 1);
                if (same < d) d = same;
                row[j] = d;
                if (d < least) least = d;
            }
            _known = n;
            if (least > maxDistance) {
                deadLetters = n;
                return -1;
            }
        }
        var distance = term.Length > letters ? _tooFar : _rows[letters * _width + word.Length];
        return distance <= maxDistance ? distance : -1;
    }
    /// <summary>The first text after every one that begins with these letters; null when there is none.</summary>
    public static string? After(ReadOnlySpan<char> letters) {
        letters = letters.TrimEnd(char.MaxValue);
        return letters.IsEmpty ? null : string.Concat(letters[..^1], [(char)(letters[^1] + 1)]);
    }
}
