using System.Text;
namespace Relatude.DB.Common;

/// <summary>
/// What the indexing task writes to a version of a node: its search text and, where links are indexed, what it links
/// to. A part that is null is left as the version holds it.
/// </summary>
public class TextExtract(int nodeId, string? text, Guid? revisionId) {
    public int NodeId { get; } = nodeId;
    public string? Text { get; } = text;
    public Guid? RevisionId { get; } = revisionId;
    /// <summary>The nodes the version links to, when they differ from the ones it holds.</summary>
    public Guid[]? LinkNodes { get; init; }
    /// <summary>The URLs the version links to, when they differ from the ones it holds.</summary>
    public string[]? LinkUrls { get; init; }
}

public enum TextIndexType {
    PlainTextSearch,
    SemanticTextSearch,
}
