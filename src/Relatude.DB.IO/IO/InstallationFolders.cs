namespace Relatude.DB.IO;

/// <summary>
/// The folders an installation has below its root, by name. They were all lower case once (relatude.settings,
/// relatude.data), and an installation from then keeps its folders: a file system that tells the case of letters
/// apart would not find them under the names they have now, so a folder is looked for whatever its case
/// (<see cref="NameIn"/>) and only a new one is made with the name here.
/// </summary>
public static class InstallationFolders {
    public const string Settings = "Relatude.Settings";
    public const string Data = "Relatude.Data";
    public const string Temp = "Relatude.Data.Temp";
    static readonly string[] names = [Settings, Data, Temp];

    /// <summary>The name the folder has below <paramref name="root"/>: the one that is there, whatever the case of its
    /// letters, else <paramref name="name"/>.</summary>
    public static string NameIn(string root, string name) {
        try {
            if (Directory.Exists(Path.Combine(root, name)) || !Directory.Exists(root)) return name;
            foreach (var folder in Directory.EnumerateDirectories(root)) {
                var found = Path.GetFileName(folder);
                if (string.Equals(found, name, StringComparison.OrdinalIgnoreCase)) return found;
            }
        } catch {
            // a root that cannot be listed: the name as given
        }
        return name;
    }

    /// <summary>
    /// A path relative to <paramref name="root"/> whose first folder is one of the installation's, with that folder
    /// named as it is below the root. Any other path, and a rooted one, is returned as it is.
    /// </summary>
    public static string Relative(string root, string relativePath) {
        if (string.IsNullOrEmpty(relativePath) || Path.IsPathRooted(relativePath)) return relativePath;
        var cut = relativePath.IndexOfAny(['/', '\\']);
        var first = cut < 0 ? relativePath : relativePath[..cut];
        foreach (var name in names) {
            if (string.Equals(first, name, StringComparison.OrdinalIgnoreCase)) return NameIn(root, first) + relativePath[first.Length..];
        }
        return relativePath;
    }

    /// <summary><paramref name="relativePath"/> below <paramref name="root"/>, by <see cref="Relative"/>.</summary>
    public static string PathIn(string root, string relativePath) => Path.Combine(root, Relative(root, relativePath));
}
