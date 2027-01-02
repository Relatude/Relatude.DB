namespace Relatude.DB.Datamodels;

/// <summary>Who settled a switch a type may leave unset.</summary>
public enum SwitchOrigin { Own, Inherited, Default }

/// <summary>
/// Which nodes a text search passes by, as their types have no text index, and why: the search itself only answers nothing.
/// For a model a store has settled the switches of (<see cref="Datamodel.SetIndexDefaults"/>).
/// </summary>
public static class TextSearchReach {
    const int mostNamed = 8;

    /// <summary>Whether a search of a type's nodes can find any: it, or a type below it, has a text index.</summary>
    public static bool FindsAny(NodeTypeModel searched) => searched.ThisAndDescendingTypes.Values.Any(t => t.TextIndex == true);

    /// <summary>
    /// The types with nodes that a search of a type passes by. A type that says itself that its text is not indexed was
    /// meant to be left out, as were those of the libraries, so they are named only where no type searched is indexed.
    /// </summary>
    public static NodeTypeModel[] PassedBy(NodeTypeModel searched, Func<NodeTypeModel, bool> hasNodes) {
        var without = searched.ThisAndDescendingTypes.Values
            .Where(t => t.TextIndex != true && !t.IsInnerNode && !t.IsAbstract && t.Id != NodeConstants.BaseNodeTypeId)
            .OrderBy(t => t.CodeName, StringComparer.Ordinal).ToArray();
        NodeTypeModel[] unmeant = [.. without.Where(t => t.TextIndexOrigin != SwitchOrigin.Own && !ModelDescription.IsLibrary(t)).Where(hasNodes)];
        return unmeant.Length > 0 || FindsAny(searched) ? unmeant : [.. without.Where(hasNodes)];
    }

    /// <summary>Why a search passes by these types, and what to write for it not to: for a developer. Null for none.</summary>
    public static string? Why(IReadOnlyCollection<NodeTypeModel> passedBy) {
        NodeTypeModel[] unsaid = [.. passedBy.Where(t => t.TextIndexOrigin == SwitchOrigin.Default)], said = [.. passedBy.Where(t => t.TextIndexOrigin != SwitchOrigin.Default)];
        var why = "";
        if (unsaid.Length > 0) why += names(unsaid) + (unsaid.Length == 1 ? " has" : " have") + " no text index, so no text search finds " + (unsaid.Length == 1 ? "its" : "their") + " nodes: nothing in the model says otherwise, and the database's setting LocalSettings.EnableTextIndexByDefault is off. "
            + "Turn the setting on (in Relatude.Settings/relatude.db.json), or write [Node(TextIndex = BoolValue.True)] on the type. ";
        if (said.Length > 0) why += names(said) + (said.Length == 1 ? " has" : " have") + " no text index, so no text search finds " + (said.Length == 1 ? "its" : "their") + " nodes: TextIndex = BoolValue.False is on the type or on one it inherits from. "
            + "[Node(TextIndex = BoolValue.True)] on the type itself has the last word. ";
        return why.Length == 0 ? null : why;
    }

    static string names(NodeTypeModel[] types) {
        var named = types.Take(mostNamed).Select(t => t.CodeName).ToArray();
        if (types.Length > named.Length) return string.Join(", ", named) + " and " + (types.Length - named.Length) + " more";
        return named.Length == 1 ? named[0] : string.Join(", ", named[..^1]) + " and " + named[^1];
    }
}
