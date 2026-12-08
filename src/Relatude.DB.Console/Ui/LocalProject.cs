using System.Text.RegularExpressions;

namespace Relatude.DB.Cli.Ui;

/// <summary>The web project a folder holds: its own .csproj, else the web projects below it.</summary>
public static partial class LocalProject {
    static readonly string[] _skipped = ["bin", "obj", "node_modules", ".git", ".vs", ".idea"];

    /// <summary>The projects one could publish from the folder, the most likely first.</summary>
    public static List<string> Candidates(string folder) {
        var own = Directory.GetFiles(folder, "*.csproj");
        if (own.Length > 0) return [.. own.OrderByDescending(isWeb).ThenBy(p => p, StringComparer.OrdinalIgnoreCase)];
        var found = new List<string>();
        walk(new DirectoryInfo(folder), 0, found);
        return [.. found.Where(isWeb).OrderBy(p => p.Count(c => c == Path.DirectorySeparatorChar)).ThenBy(p => p, StringComparer.OrdinalIgnoreCase)];
    }

    static void walk(DirectoryInfo dir, int depth, List<string> found) {
        if (depth > 3 || found.Count > 50) return;
        IEnumerable<DirectoryInfo> subs;
        try {
            found.AddRange(dir.GetFiles("*.csproj").Select(f => f.FullName));
            subs = dir.GetDirectories();
        } catch (UnauthorizedAccessException) {
            return;
        }
        foreach (var sub in subs) {
            if (_skipped.Contains(sub.Name, StringComparer.OrdinalIgnoreCase) || sub.Name.StartsWith('.')) continue;
            walk(sub, depth + 1, found);
        }
    }

    static bool isWeb(string project) {
        try {
            return File.ReadAllText(project).Contains("Microsoft.NET.Sdk.Web", StringComparison.OrdinalIgnoreCase);
        } catch (IOException) {
            return false;
        }
    }

    public static string NameOf(string project) => Path.GetFileNameWithoutExtension(project);

    /// <summary>A short name hosting takes, made from any name: lower-case letters, digits and hyphens.</summary>
    public static string SlugOf(string name) {
        var lower = name.Trim().ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD);
        var ascii = new string([.. lower.Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark)])
            .Replace("æ", "ae").Replace("ø", "o").Replace("å", "a").Replace("ß", "ss");
        var slug = nonSlug().Replace(ascii, "-").Trim('-');
        if (slug.Length > 40) slug = slug[..40].TrimEnd('-');
        return slug.Length == 0 ? "site" : slug;
    }

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex nonSlug();
}
