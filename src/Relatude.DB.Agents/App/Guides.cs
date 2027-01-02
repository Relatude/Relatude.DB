using System.Reflection;
using System.Text.RegularExpressions;
using Relatude.DB.NodeServer.Operations;

namespace Relatude.DB.Agents.App;

/// <summary>The guides to Relatude.DB and Relatude.DB.Web (the repository's agent skills, embedded), by topic and by section.</summary>
public static partial class Guides {
    const string prefix = "guide/";
    const int mostChars = 24_000, mostFound = 8, snippetChars = 240;

    public sealed record Section(string Heading, int Level, string Text);
    public sealed record Topic(string Name, string Title, string About, Section[] Sections) {
        public int Chars => Sections.Sum(s => s.Text.Length);
    }

    static readonly Lazy<Topic[]> _topics = new(read);
    public static IReadOnlyList<Topic> Topics => _topics.Value;

    public static object List() => new { topics = Topics.Select(t => new { topic = t.Name, t.Title, t.About }) };

    /// <summary>A topic's text, or the sections of one too long to be read at once; with a heading, that section and those below it.</summary>
    public static object Read(string name, string? heading) {
        var topic = Topics.FirstOrDefault(t => same(t.Name, name)) ?? Topics.FirstOrDefault(t => same(t.Name.Split('/')[^1], name)) ?? throw new OperationRefusedException(404, "There is no guide \"" + name + "\". The guides are " + string.Join(", ", Topics.Select(t => t.Name)) + ". ");
        if (!string.IsNullOrWhiteSpace(heading)) {
            var wanted = heading.Trim().TrimStart('#').Trim();
            var at = Array.FindIndex(topic.Sections, s => same(s.Heading, wanted));
            if (at < 0) at = Array.FindIndex(topic.Sections, s => s.Heading.Contains(wanted, StringComparison.OrdinalIgnoreCase));
            if (at < 0) throw new OperationRefusedException(404, "The guide " + topic.Name + " has no section \"" + wanted + "\". Its sections are " + string.Join("; ", topic.Sections.Select(s => s.Heading)) + ". ");
            var below = topic.Sections.Skip(at + 1).TakeWhile(s => s.Level > topic.Sections[at].Level);
            return new { topic = topic.Name, section = topic.Sections[at].Heading, text = string.Join("\n\n", below.Prepend(topic.Sections[at]).Select(s => s.Text)) };
        }
        if (topic.Chars <= mostChars) return new { topic = topic.Name, text = string.Join("\n\n", topic.Sections.Select(s => s.Text)) };
        return new { topic = topic.Name, text = topic.Sections[0].Text, sections = topic.Sections.Skip(1).Select(s => s.Heading), note = "Name a section to read it. " };
    }

    /// <summary>The sections that hold every word, those with one in the heading first; where none does, those with the most of them.</summary>
    public static object Search(string search) {
        var words = search.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var found = Topics.SelectMany(t => t.Sections.Select(s => (Topic: t, Section: s, Has: words.Count(w => holds(s.Text, w)), InHeading: words.Count(w => holds(s.Heading, w))))).Where(x => x.Has > 0).ToArray();
        var most = found.Length == 0 ? 0 : found.Max(x => x.Has);
        return new {
            sections = found.Where(x => x.Has == most).OrderByDescending(x => x.InHeading).ThenBy(x => x.Section.Text.Length).Take(mostFound)
                .Select(x => new { topic = x.Topic.Name, section = x.Section.Heading, text = snippet(x.Section.Text, words) }),
            note = most == 0 ? "No guide holds any of the words. " : most < words.Length ? "No section holds all the words: these hold the most of them. " : null,
        };
    }

    static string snippet(string text, string[] words) {
        var at = words.Select(w => text.IndexOf(w, StringComparison.OrdinalIgnoreCase)).Where(i => i >= 0).DefaultIfEmpty(0).Min();
        var from = Math.Max(0, at - snippetChars / 3);
        var to = Math.Min(text.Length, from + snippetChars);
        return (from > 0 ? "…" : "") + text[from..to].Trim() + (to < text.Length ? "…" : "");
    }

    static bool same(string a, string b) => a.Equals(b.Trim(), StringComparison.OrdinalIgnoreCase);
    static bool holds(string text, string word) => text.Contains(word, StringComparison.OrdinalIgnoreCase);

    static Topic[] read() {
        var assembly = Assembly.GetExecutingAssembly();
        return [.. assembly.GetManifestResourceNames().Where(n => n.StartsWith(prefix, StringComparison.Ordinal)).Select(resource => {
            using var reader = new StreamReader(assembly.GetManifestResourceStream(resource)!);
            // "relatude-db/SKILL.md" is relatude-db, and "relatude-db/references/queries.md" relatude-db/queries
            var name = resource[prefix.Length..].Replace('\\', '/').Replace("/references/", "/").Replace("/SKILL.md", "");
            if (name.EndsWith(".md", StringComparison.Ordinal)) name = name[..^3];
            return parse(name, reader.ReadToEnd().Replace("\r\n", "\n"));
        }).OrderBy(t => t.Name.Split('/')[0], StringComparer.Ordinal).ThenBy(t => t.Name.Contains('/')).ThenBy(t => t.Name, StringComparer.Ordinal)];
    }

    static Topic parse(string name, string text) {
        if (text.StartsWith("---\n", StringComparison.Ordinal) && text.IndexOf("\n---\n", 4, StringComparison.Ordinal) is > 0 and var end) text = text[(end + 5)..];
        var sections = new List<Section>();
        var (heading, level, lines, code) = ("", 1, new List<string>(), false);
        void close() {
            var body = string.Join("\n", lines).Trim();
            if (body.Length > 0) sections.Add(new(heading, level, body));
            lines.Clear();
        }
        foreach (var line in text.Split('\n')) {
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal)) code = !code;
            if (!code && headingLine().Match(line) is { Success: true } match) {
                close();
                (heading, level) = (match.Groups[2].Value.Trim(), match.Groups[1].Length);
            }
            lines.Add(line);
        }
        close();
        var title = sections.Count > 0 && sections[0].Heading.Length > 0 ? sections[0].Heading : name;
        var about = sections.Count == 0 ? "" : string.Join(' ', sections[0].Text.Split('\n').SkipWhile(l => l.StartsWith('#') || l.Trim().Length == 0).TakeWhile(l => l.Trim().Length > 0)).Trim();
        return new(name, title, about.Length > snippetChars ? about[..snippetChars].TrimEnd() + "…" : about, [.. sections]);
    }

    [GeneratedRegex(@"^(#{1,4})\s+(.+?)\s*#*$")]
    private static partial Regex headingLine();
}
