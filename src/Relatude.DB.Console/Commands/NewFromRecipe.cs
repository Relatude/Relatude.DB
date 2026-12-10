using System.IO.Compression;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace Relatude.DB.Cli.Commands;

/// <summary>
/// "relatude new --recipe": a project made by the new web application wizard (services.relatude.com/start), which keeps the
/// wizard's answers as a recipe under a short code. The service makes the project of the recipe and hands it out as a
/// zip, so the starters need not be in this tool. A recipe in a file (a project's relatude.json, or one an agent
/// wrote) is sent to the service first, which checks it and keeps it under a code of its own.
/// </summary>
public static class NewFromRecipe {
    public const string DefaultService = "https://services.relatude.com";

    public static async Task<int> RunAsync(CommandArgs args, string recipe) {
        var service = (args.Get("from") ?? DefaultService).TrimEnd('/');
        if (!Uri.TryCreate(service, UriKind.Absolute, out var address) || address.Scheme is not ("http" or "https")) {
            throw new UsageException("--from takes the address of a Relatude service, such as " + DefaultService + ".");
        }
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("relatude-cli/" + NewCommand.DefaultPackageVersion);

        var code = recipe.Trim();
        if (File.Exists(code) || code.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) {
            if (!File.Exists(code)) throw new CliException("There is no recipe file " + Path.GetFullPath(code) + ".");
            code = await keepAsync(http, service, await File.ReadAllTextAsync(code));
        }
        if (code.Length == 0 || code.Any(c => !char.IsAsciiLetterOrDigit(c))) {
            throw new UsageException("--recipe takes a recipe's code, as the wizard shows it, or a recipe file (relatude.json).");
        }

        byte[] zip;
        try {
            using var response = await http.GetAsync(service + "/api/start/recipes/" + code.ToLowerInvariant() + "/zip");
            if (!response.IsSuccessStatusCode) throw new CliException(await reasonAsync(response, "The service has no recipe " + code + "."));
            zip = await response.Content.ReadAsByteArrayAsync();
        } catch (HttpRequestException e) {
            throw new CliException("The service at " + service + " could not be reached: " + e.Message);
        }

        using var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read);
        // the project is in one folder of its own name, which is the folder it gets here unless another is asked for
        var top = archive.Entries.Select(e => e.FullName.Split('/')[0]).Distinct().ToArray();
        var inFolder = top.Length == 1 && archive.Entries.All(e => e.FullName.Contains('/'));
        var name = args.SinglePositional("folder name") ?? (inFolder ? top[0] : "site");
        var cwd = Directory.GetCurrentDirectory();
        var root = Path.GetFullPath(args.Get("out") ?? name, cwd);
        if (File.Exists(root)) throw new CliException("The target is a file, not a folder: " + root);
        if (Directory.Exists(root) && Directory.EnumerateFileSystemEntries(root).Any() && !args.Flag("force")) {
            throw new CliException("The folder is not empty: " + root + Environment.NewLine
                + "Pass --force to write into it anyway; files with the same names are overwritten, others are kept.");
        }

        var written = new List<string>();
        var rootWithSeparator = root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        foreach (var entry in archive.Entries) {
            var relative = inFolder ? entry.FullName[(top[0].Length + 1)..] : entry.FullName;
            if (relative.Length == 0 || relative.EndsWith('/')) continue;
            var target = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
            // a path that climbs out of the folder is no file of a project
            if (!target.StartsWith(rootWithSeparator, StringComparison.Ordinal)) throw new CliException("The project holds a file outside its folder: " + entry.FullName);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await using var from = entry.Open();
            await using var to = File.Create(target);
            await from.CopyToAsync(to);
            written.Add(relative);
        }

        var relativeRoot = Path.GetRelativePath(cwd, root);
        if (relativeRoot.StartsWith("..")) relativeRoot = root;
        if (args.Flag("json")) {
            Output.Json(new { Folder = root, Recipe = code, Service = service, Files = written });
            return 0;
        }
        Output.WriteLine("Created the project of recipe " + code + " in " + root + " (" + written.Count + " files)");
        Output.WriteLine();
        Output.WriteLine("Next:");
        Output.WriteLine("  cd " + (relativeRoot.Contains(' ') ? "\"" + relativeRoot + "\"" : relativeRoot));
        Output.WriteLine("  dotnet run          # the browser opens the site's getting-started page");
        Output.WriteLine("README.md says what is where; relatude.json holds the choices the project was made from.");
        return 0;
    }

    static async Task<string> keepAsync(HttpClient http, string service, string json) {
        try {
            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            using var response = await http.PostAsync(service + "/api/start/recipes", content);
            if (!response.IsSuccessStatusCode) throw new CliException(await reasonAsync(response, "The service refused the recipe."));
            var kept = await response.Content.ReadFromJsonAsync<JsonElement>();
            return kept.GetProperty("code").GetString() ?? throw new CliException("The service answered without a code.");
        } catch (HttpRequestException e) {
            throw new CliException("The service at " + service + " could not be reached: " + e.Message);
        }
    }

    /// <summary>The service's own words for a refusal, { reason }, or the fallback.</summary>
    static async Task<string> reasonAsync(HttpResponseMessage response, string fallback) {
        try {
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            if (body.ValueKind == JsonValueKind.Object && body.TryGetProperty("reason", out var reason) && reason.GetString() is { Length: > 0 } text) return text;
        } catch (Exception) {
            // not JSON: the status says enough
        }
        return fallback + " (HTTP " + (int)response.StatusCode + ")";
    }
}
