using System.Text;

namespace Relatude.DB.Web.Html;

/// <summary>
/// HTML as Markdown, by the HTML reader (<see cref="HtmlReader"/>): headings, paragraphs, line breaks, lists, links,
/// pictures, emphasis, code, quotes, rules and tables. Scripts, styles and anything not shown are left out; other
/// elements give their text. For text an AI reads, not for a round trip.
/// </summary>
public static class HtmlMarkdown {
    public static string Of(string? html) {
        if (string.IsNullOrWhiteSpace(html)) return "";
        var md = new Writer();
        var reader = new HtmlReader(html.AsSpan());
        var skip = 0;
        var lists = new Stack<(bool Ordered, int Number)>();
        var links = new Stack<string?>();
        var pre = 0;
        List<List<string>>? table = null;
        List<string>? row = null;
        StringBuilder? cell = null;
        while (reader.Read()) {
            var name = reader.Name.ToString().ToLowerInvariant();
            switch (reader.Kind) {
                case HtmlTokenKind.Text:
                    if (skip > 0) break;
                    var text = HtmlEntities.Decode(reader.Raw.ToString());
                    if (cell != null) cell.Append(collapse(text));
                    else if (pre > 0) md.Raw(text);
                    else md.Text(collapse(text));
                    break;
                case HtmlTokenKind.StartTag:
                    if (HtmlReader.IsRawTextElement(reader.Name) && !reader.IsSelfClosing || name is "template" or "noscript" or "svg" or "button" or "select") { skip++; break; }
                    if (skip > 0) break;
                    switch (name) {
                        case "h1" or "h2" or "h3" or "h4" or "h5" or "h6": md.Block(); md.Raw(new string('#', name[1] - '0') + " "); break;
                        case "p" or "div" or "section" or "article" or "figure" or "header" or "footer" or "main": md.Block(); break;
                        case "br": md.Line(); break;
                        case "hr": md.Block(); md.Raw("---"); md.Block(); break;
                        case "ul": lists.Push((false, 0)); md.Block(); break;
                        case "ol": lists.Push((true, 0)); md.Block(); break;
                        case "li":
                            md.Line();
                            var depth = Math.Max(0, lists.Count - 1);
                            if (lists.Count > 0 && lists.Peek().Ordered) {
                                var (o, n) = lists.Pop();
                                lists.Push((o, n + 1));
                                md.Raw(new string(' ', depth * 3) + (n + 1) + ". ");
                            } else md.Raw(new string(' ', depth * 2) + "- ");
                            break;
                        case "strong" or "b": md.Text("**"); break;
                        case "em" or "i": md.Text("*"); break;
                        case "code": if (pre == 0) md.Text("`"); break;
                        case "pre": md.Block(); md.Raw("```\n"); pre++; break;
                        case "blockquote": md.Block(); md.Raw("> "); break;
                        case "a": links.Push(attr(reader.Attributes, "href")); md.Text("["); break;
                        case "img":
                            if (attr(reader.Attributes, "src") is { Length: > 0 } src) md.Text("![" + (attr(reader.Attributes, "alt") ?? "") + "](" + src + ")");
                            break;
                        case "table": md.Block(); table = []; break;
                        case "tr": if (table != null) table.Add(row = []); break;
                        case "td" or "th": cell = new StringBuilder(); break;
                    }
                    break;
                case HtmlTokenKind.EndTag:
                    if (HtmlReader.IsRawTextElement(reader.Name) || name is "template" or "noscript" or "svg" or "button" or "select") { if (skip > 0) skip--; break; }
                    if (skip > 0) break;
                    switch (name) {
                        case "h1" or "h2" or "h3" or "h4" or "h5" or "h6" or "p" or "div" or "section" or "article" or "figure" or "header" or "footer" or "main": md.Block(); break;
                        case "ul" or "ol": if (lists.Count > 0) lists.Pop(); md.Block(); break;
                        case "strong" or "b": md.Text("**"); break;
                        case "em" or "i": md.Text("*"); break;
                        case "code": if (pre == 0) md.Text("`"); break;
                        case "pre": if (pre > 0) pre--; md.Raw("\n```"); md.Block(); break;
                        case "blockquote": md.Block(); break;
                        case "a":
                            var href = links.Count > 0 ? links.Pop() : null;
                            md.Text(string.IsNullOrEmpty(href) || href.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase) ? "]" : "](" + href + ")");
                            break;
                        case "td" or "th":
                            if (cell != null && row != null) row.Add(cell.ToString().Trim().Replace("|", "\\|"));
                            cell = null;
                            break;
                        case "table":
                            if (table is { Count: > 0 }) md.Raw(tableOf(table));
                            table = null;
                            row = null;
                            md.Block();
                            break;
                    }
                    break;
            }
        }
        return md.ToString();
    }

    static string? attr(HtmlAttributeReader attributes, string name) {
        foreach (var a in attributes) if (a.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) return HtmlEntities.Decode(a.Value.ToString());
        return null;
    }

    static string collapse(string text) {
        var b = new StringBuilder(text.Length);
        var space = false;
        foreach (var c in text) {
            if (char.IsWhiteSpace(c)) { space = true; continue; }
            if (space && b.Length > 0) b.Append(' ');
            else if (space && b.Length == 0) b.Append(' ');
            space = false;
            b.Append(c);
        }
        if (space) b.Append(' ');
        return b.ToString();
    }

    static string tableOf(List<List<string>> rows) {
        var width = rows.Max(r => r.Count);
        if (width == 0) return "";
        var b = new StringBuilder();
        for (var i = 0; i < rows.Count; i++) {
            var cells = rows[i].Concat(Enumerable.Repeat("", width - rows[i].Count));
            b.Append("| ").Append(string.Join(" | ", cells)).Append(" |\n");
            if (i == 0) b.Append('|').Append(string.Concat(Enumerable.Repeat(" --- |", width))).Append('\n');
        }
        return b.ToString().TrimEnd('\n');
    }

    // paragraphs a blank line apart, no space at a line's start, no more than one blank line
    sealed class Writer {
        readonly StringBuilder _b = new();
        int _breaks = 2;

        public void Block() { while (_breaks < 2) { _b.Append('\n'); _breaks++; } }
        public void Line() { if (_breaks == 0) { _b.Append('\n'); _breaks = 1; } }

        public void Text(string text) {
            if (_breaks > 0) text = text.TrimStart();
            if (text.Length == 0) return;
            _b.Append(text);
            _breaks = 0;
        }

        public void Raw(string text) {
            if (text.Length == 0) return;
            _b.Append(text);
            _breaks = text.EndsWith('\n') ? 1 : 0;
        }

        public override string ToString() {
            var lines = _b.ToString().Split('\n').Select(l => l.TrimEnd());
            var text = string.Join('\n', lines);
            while (text.Contains("\n\n\n")) text = text.Replace("\n\n\n", "\n\n");
            return text.Trim();
        }
    }
}
