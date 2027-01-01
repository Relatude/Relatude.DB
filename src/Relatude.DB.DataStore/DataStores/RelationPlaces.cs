namespace Relatude.DB.DataStores;

/// <summary>
/// Where a new node of a type may go at a relation's end, by the relation's rules, for the user who asks: only nodes that
/// user reads, and that the store would let them link one to. A page at a time, as there may be very many.
/// </summary>
public sealed class RelationPlaces {
    /// <summary>
    /// No rule limits where one goes, so none are listed. The nodes it could go to may still say no: ask
    /// about each with <see cref="IDataStore.FitsRelationRules"/>.
    /// </summary>
    public bool Free { get; init; }
    /// <summary>What it is related to by itself: the defaults that are there and take it. One at most where the end holds one node.</summary>
    public Guid[] Defaults { get; init; } = [];
    /// <summary>The nodes it may go to, in no order that means anything.</summary>
    public Guid[] Places { get; init; } = [];
    /// <summary>
    /// What to give as <c>from</c> for the next page. Null when these were the last. A page may hold fewer than asked for, or
    /// none, and there still be a next: a call looks at a limited number of nodes. It is a position, so what is written between
    /// two pages can move a node from one to the other.
    /// </summary>
    public int? Next { get; init; }
    /// <summary>How many nodes met on the way to this page that the rules allow, but that hold as many as they may already.</summary>
    public int Full { get; init; }
    /// <summary>How many met on the way to this page that the rules allow, but that the user may not put one in.</summary>
    public int Refused { get; init; }
}

/// <summary>Whether a node may be related to another, or the first reason it may not.</summary>
public enum RelationMatch {
    Fits,
    /// <summary>There is no such node for the user who asks.</summary>
    Missing,
    /// <summary>The relation cannot hold it, whatever the rules: its type, or it would end up below itself.</summary>
    NotTaken,
    /// <summary>It is in another site than the one asked about.</summary>
    OtherSite,
    /// <summary>The rules of the node's own type say no.</summary>
    OwnRules,
    /// <summary>The rules of the other node's type say no.</summary>
    OthersRules,
    /// <summary>The user may not link them, or not make one there.</summary>
    Refused,
    /// <summary>One of the two holds as many as it may.</summary>
    Full,
}

/// <param name="Match">Whether the node may be related to this one.</param>
/// <param name="Leads">
/// Whether a node it may be related to is somewhere below this one. True as well where there are too many of them to follow.
/// False when it was not asked.
/// </param>
public readonly record struct RelationFit(RelationMatch Match, bool Leads);

/// <summary>A node at one end of a relation, and the one it is linked to.</summary>
public readonly record struct RelationLink(Guid Node, Guid Other);

/// <summary>What breaks a limit of a relation, as <see cref="IDataStore.GetRelationLimitBreaks"/> finds it.</summary>
/// <param name="Limit">The limit, by its name on <see cref="Datamodels.RelationModel"/>.</param>
/// <param name="Count">How many nodes are linked to more than they may be, or how many links make a node reach itself.</param>
/// <param name="Nodes">The first of those nodes.</param>
public sealed record RelationLimitBreak(string Limit, int Count, Guid[] Nodes);

/// <summary>Links the rules have no place for, as <see cref="IDataStore.GetRelationsOutsideRules"/> finds them.</summary>
public sealed class RelationsOutside {
    /// <summary>All the links of a node come on one page, so a page may hold more than asked for.</summary>
    public RelationLink[] Links { get; init; } = [];
    /// <summary>What to give as <c>from</c> for the next page. Null when these were the last. A page may be empty and there still be a next.</summary>
    public int? Next { get; init; }
    /// <summary>How many nodes were looked at for this page.</summary>
    public int Looked { get; init; }
}
