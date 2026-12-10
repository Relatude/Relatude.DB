using System.Text.Json;
using System.Text.RegularExpressions;
using Relatude.DB.Cli.Ui;

namespace Relatude.DB.Cli.Commands;

/// <summary>
/// "relatude skills": the AI agent skills of the Relatude packages a project references, copied into the project,
/// so the agent's guide is that of the version the project builds against. A package carries them in its skill
/// folder: skill/SKILL.md is the package's own, skill/&lt;name&gt;/SKILL.md one more.
/// </summary>
public static partial class SkillsCommand {
    sealed record Skill(string Name, string Package, string Version, string Folder, bool Root);

    public static Task<int> RunAsync(CommandArgs args) {
        args.Accept("project", "check", "references");
        var given = Path.GetFullPath(args.SinglePositional("folder") ?? Directory.GetCurrentDirectory());
        var folder = File.Exists(given) ? Path.GetDirectoryName(given)! : given;
        if (!Directory.Exists(folder)) throw new UsageException("There is no folder " + folder + ".");
        var project = LocalProject.Single(folder, File.Exists(given) ? given : args.Get("project"));
        var check = args.Flag("check");

        var skills = Find(project);
        if (skills.Count == 0) {
            throw new CliException("The packages " + LocalProject.NameOf(project) + " references carry no skills. They come with Relatude.DB.Server and Relatude.DB.CMS, referenced as packages.");
        }
        var roots = Targets(folder);
        var rows = new List<(string Skill, string Package, string Version, string State)>();
        foreach (var skill in skills) {
            var changed = false;
            var isNew = false;
            foreach (var (relative, source) in filesOf(skill, args.Flag("references"))) {
                foreach (var root in roots) {
                    var target = Path.Combine(root, skill.Name, relative);
                    var bytes = File.ReadAllBytes(source);
                    if (File.Exists(target) && File.ReadAllBytes(target).AsSpan().SequenceEqual(bytes)) continue;
                    changed = true;
                    isNew |= relative == "SKILL.md" && !File.Exists(target);
                    if (check) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.WriteAllBytes(target, bytes);
                }
            }
            rows.Add((skill.Name, skill.Package, skill.Version, !changed ? "current" : check ? (isNew ? "missing" : "differs") : isNew ? "added" : "updated"));
        }

        var behind = rows.Count(r => r.State != "current");
        if (args.Flag("json")) {
            Output.Json(new { Folders = roots.Select(r => Path.GetRelativePath(folder, r).Replace('\\', '/')), Skills = rows.Select(r => new { r.Skill, r.Package, r.Version, r.State }) });
        } else {
            Output.Table(rows.Select(r => (r.Skill, r.State + "  (" + r.Package + " " + r.Version + ")")));
            if (check && behind > 0) Output.WriteLine("Run \"relatude skills\" to bring them up to date.");
        }
        return Task.FromResult(check && behind > 0 ? 1 : 0);
    }

    /// <summary>The skills of the packages a restored project references, a name once: the first package to carry it.</summary>
    static List<Skill> Find(string project) {
        var assets = Path.Combine(Path.GetDirectoryName(project)!, "obj", "project.assets.json");
        if (!File.Exists(assets)) throw new CliException("The project has not been restored: run \"dotnet restore\" first, so its packages are known.");
        using var json = JsonDocument.Parse(File.ReadAllText(assets));
        var root = json.RootElement;
        var packageFolders = root.TryGetProperty("packageFolders", out var folders) ? folders.EnumerateObject().Select(f => f.Name).ToList() : [];
        var found = new List<Skill>();
        if (!root.TryGetProperty("libraries", out var libraries)) return found;
        foreach (var library in libraries.EnumerateObject()) {
            if (!library.Value.TryGetProperty("type", out var type) || type.GetString() != "package") continue;
            if (!library.Value.TryGetProperty("path", out var path) || path.GetString() is not { Length: > 0 } relative) continue;
            var parts = library.Name.Split('/');
            foreach (var packages in packageFolders) {
                var skillFolder = Path.Combine(packages, relative, "skill");
                if (!Directory.Exists(skillFolder)) continue;
                var own = Path.Combine(skillFolder, "SKILL.md");
                if (File.Exists(own)) add(new(nameIn(own) ?? parts[0].ToLowerInvariant().Replace('.', '-'), parts[0], parts[^1], skillFolder, true));
                foreach (var named in Directory.GetDirectories(skillFolder).Order(StringComparer.Ordinal)) {
                    if (File.Exists(Path.Combine(named, "SKILL.md"))) add(new(Path.GetFileName(named), parts[0], parts[^1], named, false));
                }
                break;
            }
        }
        return [.. found.OrderBy(s => s.Name, StringComparer.Ordinal)];

        void add(Skill skill) {
            if (safeName().IsMatch(skill.Name) && !found.Any(f => f.Name == skill.Name)) found.Add(skill);
        }
    }

    /// <summary>The skill's files by their path in it: SKILL.md, and with references the files beside it.</summary>
    static IEnumerable<(string Relative, string Source)> filesOf(Skill skill, bool references) {
        yield return ("SKILL.md", Path.Combine(skill.Folder, "SKILL.md"));
        if (!references) yield break;
        // the package's own skill shares its folder with the others: only its references are its own
        var from = skill.Root ? Path.Combine(skill.Folder, "references") : skill.Folder;
        if (!Directory.Exists(from)) yield break;
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)) {
            var relative = Path.GetRelativePath(skill.Folder, file).Replace('\\', '/');
            if (relative != "SKILL.md") yield return (relative, file);
        }
    }

    /// <summary>Where a project keeps skills: the folders it has, else those of the agents it is set up for, else both.</summary>
    static List<string> Targets(string folder) {
        var claude = Path.Combine(folder, ".claude", "skills");
        var agents = Path.Combine(folder, ".agents", "skills");
        var has = new[] { claude, agents }.Where(Directory.Exists).ToList();
        if (has.Count > 0) return has;
        var wanted = new List<string>();
        if (File.Exists(Path.Combine(folder, "CLAUDE.md")) || Directory.Exists(Path.Combine(folder, ".claude"))) wanted.Add(claude);
        if (File.Exists(Path.Combine(folder, "AGENTS.md")) || Directory.Exists(Path.Combine(folder, ".agents"))) wanted.Add(agents);
        return wanted.Count > 0 ? wanted : [claude, agents];
    }

    static string? nameIn(string skillFile) {
        foreach (var line in File.ReadLines(skillFile).Take(12)) {
            if (frontMatterName().Match(line) is { Success: true } m) return m.Groups[1].Value.Trim().Trim('"', '\'');
        }
        return null;
    }

    [GeneratedRegex(@"^name:\s*(\S.*)$")]
    private static partial Regex frontMatterName();

    // a name becomes a folder: nothing that could leave the skills folder
    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,63}$")]
    private static partial Regex safeName();
}
