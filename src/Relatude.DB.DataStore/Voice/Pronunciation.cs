using System.Text.RegularExpressions;

namespace Relatude.DB.Voice;

/// <summary>
/// How a voice says a word, wherever it is in a text: <see cref="Say"/> in other letters ("sequel" for SQL), or
/// <see cref="Ipa"/> by its sounds in the phonetic alphabet, with Say for the voices that take none. A word is found
/// whole, in any case unless it is written in capitals.
/// </summary>
public sealed record Pronunciation(string Word) {
    public string? Say { get; init; }
    public string? Ipa { get; init; }
    /// <summary>The language of the texts it is for: "en" is every English, "en-GB" one. Null is every language.</summary>
    public string? Language { get; init; }
}

/// <summary>
/// Pronunciations as text, a word a line: <c>SQL = sequel</c>, <c>en: tomato = /təˈmeɪtoʊ/</c>,
/// <c>nb: Relatude = rela-tyde /rɛlaˈtyːdə/</c>.
/// </summary>
public static partial class Pronunciations {
    public const int MaxWordChars = 100, MaxSaidChars = 200;

    /// <summary>The words of a text. A line that says nothing of a word is passed over.</summary>
    public static Pronunciation[] Parse(string? text) {
        var words = new List<Pronunciation>();
        foreach (var line in (text ?? "").Split('\n')) {
            if (Line().Match(line.Trim()) is not { Success: true } match) continue;
            var (language, said, ipa) = (match.Groups["language"].Value, match.Groups["say"].Value.Trim(), match.Groups["ipa"].Value.Trim());
            if (said.Length == 0 && ipa.Length == 0) continue;
            words.Add(new Pronunciation(match.Groups["word"].Value.Trim()) {
                Say = said.Length == 0 ? null : said, Ipa = ipa.Length == 0 ? null : ipa, Language = language is "" or "*" ? null : language,
            });
        }
        return [.. words];
    }

    public static string ToText(IEnumerable<Pronunciation> words) => string.Join('\n', words.Select(w =>
        // a word such as "re: foo" would be read as one of a language
        (w.Language is { Length: > 0 } language ? language + ": " : Prefix().IsMatch(w.Word) ? "*: " : "") + w.Word.Trim() + " ="
        + (string.IsNullOrWhiteSpace(w.Say) ? "" : " " + w.Say.Trim()) + (string.IsNullOrWhiteSpace(w.Ipa) ? "" : " /" + CleanIpa(w.Ipa) + "/")));

    /// <summary>What keeps a voice from saying the word so, or null. A sound may still be one that a certain voice does not know.</summary>
    public static string? ProblemOf(Pronunciation word) {
        if (string.IsNullOrWhiteSpace(word.Word)) return "Write the word.";
        if (word.Word.Length > MaxWordChars) return $"A word is at most {MaxWordChars} characters.";
        if (word.Word.AsSpan().IndexOfAny('=', '\n', '\r') >= 0) return "A word cannot have = or a line break in it.";
        if (!word.Word.Any(char.IsLetterOrDigit)) return "There is no letter in the word.";
        if (word.Language is { Length: > 0 } language && !Code().IsMatch(language)) return $"\"{language}\" is no language code: use one such as en or nb-NO.";
        if (string.IsNullOrWhiteSpace(word.Say) && string.IsNullOrWhiteSpace(word.Ipa)) return "Write how the word is said.";
        if (word.Say?.Length > MaxSaidChars || word.Ipa?.Length > MaxSaidChars) return $"How it is said is at most {MaxSaidChars} characters.";
        if (word.Say?.AsSpan().IndexOfAny('/', '\n', '\r') >= 0) return "Write how it is said in ordinary letters, without /.";
        if (string.IsNullOrWhiteSpace(word.Ipa)) return null;
        var ipa = CleanIpa(word.Ipa);
        // a letter with a mark over it, such as ã, is two: the sound and what is done with it
        foreach (var rune in ipa.Normalize(System.Text.NormalizationForm.FormD).EnumerateRunes()) if (!isSound(rune.Value)) return $"\"{rune}\" is not a sound of the phonetic alphabet (IPA).";
        return ipa.Any(c => char.IsLetter(c) && c is not (>= '\u02B0' and <= '\u02FF')) ? null : "There is no sound in the phonetic spelling.";
    }

    /// <summary>As a dictionary writes it, /təˈmeɪtoʊ/ or [təˈmeɪtoʊ], without what is around it, and with the ' and : people type as the marks for stress and length.</summary>
    public static string CleanIpa(string ipa) {
        var sounds = ipa.Trim();
        if (sounds.Length > 1 && (sounds[0], sounds[^1]) is ('/', '/') or ('[', ']')) sounds = sounds[1..^1].Trim();
        return sounds.Replace('\'', 'ˈ').Replace('’', 'ˈ').Replace(',', 'ˌ').Replace(':', 'ː');
    }

    static bool isSound(int c) => c is >= 'a' and <= 'z' or >= 0x0250 and <= 0x02FF or >= 0x0300 and <= 0x036F or >= 0x01C0 and <= 0x01C3 or >= 0x1D00 and <= 0x1DBF
        || "æðøħŋœβθχ‿|‖. ".Contains((char)Math.Min(c, char.MaxValue));

    [GeneratedRegex(@"^(?:(?<language>\*|[A-Za-z]{2,3}(?:-[A-Za-z0-9]{2,8})*):\s+)?(?<word>[^=]*[^=\s])\s*=\s*(?<say>[^/]*?)\s*(?:/(?<ipa>[^/]+)/)?$")]
    private static partial Regex Line();
    [GeneratedRegex(@"^(?:\*|[A-Za-z]{2,3}(?:-[A-Za-z0-9]{2,8})*):\s")]
    private static partial Regex Prefix();
    [GeneratedRegex(@"^[A-Za-z]{2,3}(?:-[A-Za-z0-9]{2,8})*$")]
    private static partial Regex Code();
}
