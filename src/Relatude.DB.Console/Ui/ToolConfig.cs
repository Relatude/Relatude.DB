using System.Text.Json;
using System.Text.Json.Serialization;

namespace Relatude.DB.Cli.Ui;

/// <summary>
/// What the tool remembers for the person using it, outside every project: the personal key for each Relatude
/// service, and which app each project publishes to. Kept in the user's own application data folder
/// (RELATUDE_TOOL_HOME puts it elsewhere), never in a project, as a key must not end up in a repository.
/// </summary>
public sealed class ToolConfig {
    public string? Service { get; set; }
    public Dictionary<string, string> Keys { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, ProjectChoice> Projects { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public sealed class ProjectChoice {
        public string? Service { get; set; }
        public Guid? AppId { get; set; }
    }

    static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web) {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };
    static readonly Lock _lock = new();

    public static string Folder => Environment.GetEnvironmentVariable("RELATUDE_TOOL_HOME") is { Length: > 0 } home
        ? home
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.Create), "Relatude", "Tool");
    public static string FilePath => Path.Combine(Folder, "tool.json");

    public static ToolConfig Read() {
        lock (_lock) {
            try {
                if (File.Exists(FilePath)) return JsonSerializer.Deserialize<ToolConfig>(File.ReadAllText(FilePath), _json) ?? new();
            } catch (JsonException) {
                // a file someone broke by hand is started again rather than stopping the tool
            }
            return new();
        }
    }

    /// <summary>Reads, changes and writes the file in one step.</summary>
    public static ToolConfig Change(Action<ToolConfig> change) {
        lock (_lock) {
            var config = Read();
            change(config);
            Directory.CreateDirectory(Folder);
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(config, _json));
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.Move(temp, FilePath, overwrite: true);
            return config;
        }
    }

    public string? KeyFor(string service) => Keys.TryGetValue(ServiceKey(service), out var key) ? key : null;

    public ProjectChoice? ChoiceFor(string projectFile) => Projects.TryGetValue(Path.GetFullPath(projectFile), out var choice) ? choice : null;

    public static string ServiceKey(string service) => service.Trim().TrimEnd('/').ToLowerInvariant();
}
