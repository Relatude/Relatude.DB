using Relatude.DB.NodeServer.Operations;

namespace Relatude.DB.Agents;

/// <summary>
/// Who calls a tool: the user it runs as, whose rights are all it has, and the areas it is limited to besides
/// (null for no limit). Reading is never limited.
/// </summary>
public record ToolCaller(Guid? UserId, string? Name = null, IReadOnlyCollection<string>? Areas = null) {
    public const string ReadArea = "read";
    public bool Allows(string area) => area == ReadArea || Areas == null || Areas.Contains(area, StringComparer.OrdinalIgnoreCase);
    /// <summary>Which callers of the registry this is (<see cref="OperationCallers"/>): what it lists and may call.</summary>
    public IReadOnlyCollection<string> Callers { get; init; } = [OperationCallers.Agent];
    /// <summary>The most a tool may answer this caller, in characters; null is <see cref="ToolSet.MaxResultChars"/>.</summary>
    public int? MaxResultChars { get; init; }
}
