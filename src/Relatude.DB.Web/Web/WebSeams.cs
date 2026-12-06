using Relatude.DB.Web.Models;
using Relatude.DB.Common;
using Relatude.DB.Datamodels;
using Relatude.DB.Nodes;

namespace Relatude.DB.Web;

// What a site on Relatude.DB.Web asks of an editing system on top of it, such as Relatude.CMS: each an optional service,
// and the site works as it is without one.

/// <summary>
/// What a request previews: versions of nodes read in place of what readers read, the time the site is read at, and
/// older versions of nodes. Found by an <see cref="IRequestPreviews"/>.
/// </summary>
public sealed class RequestPreview {
    /// <summary>The versions the request reads in place of the published ones: a revision id by node id.</summary>
    public IReadOnlyDictionary<Guid, Guid> Versions { get; init; } = new Dictionary<Guid, Guid>();

    /// <summary>
    /// The nodes of <see cref="Versions"/> whose page is looked for at the URL of the version previewed. The rest are
    /// found by <see cref="PageAt"/> alone, as a preview may hold many.
    /// </summary>
    public IReadOnlySet<Guid> Named { get; init; } = new HashSet<Guid>();

    /// <summary>The time the site is read at (UTC), when it is not now: release and expiry dates are read as they will be then.</summary>
    public DateTime? NowUtc { get; init; }

    /// <summary>Older versions of nodes, by node id: each node's values as they were. Null for none.</summary>
    public IReadOnlyDictionary<Guid, INodeDataExternal>? Older { get; init; }

    /// <summary>
    /// The node of the page the preview shows at a path, given the context the request reads its URLs in, for a preview
    /// that knows its pages' paths; null when it shows none there.
    /// </summary>
    public Func<string, QueryContext, Guid?>? PageAt { get; init; }
}

/// <summary>What a request previews, or null when it previews nothing. Asked once a request, by <see cref="RelatudeRequest"/>.</summary>
public interface IRequestPreviews {
    RequestPreview? Find(RelatudeRequest request);
}

/// <summary>
/// A user who may read the stored files a request asks for besides its visitor, such as the editor of an editing system
/// whose browser asks for a draft's pictures: the file is read as that user reads in edit view. Null for none.
/// </summary>
public interface IRequestFileReader {
    Guid? UserOf(HttpContext http);
}

/// <summary>
/// Whether the page a request renders marks the fields it shows (<see cref="RelatudeField"/>), for an editing system's
/// preview to find them. Without one no page is marked.
/// </summary>
public interface IFieldMarks {
    bool Wanted(HttpContext http);
}

/// <summary>
/// A problem of a template node that the rendering checks do not know of, such as a template of a kind of the editing
/// system's own; null when there is none. Every one registered is asked, by <see cref="Rendering.TemplateCheck"/>.
/// </summary>
public interface ITemplateCheck {
    string? ProblemOf(NodeStore db, ITemplate template);
}

/// <summary>Where a site's content is edited: the editing system's name and the address of its interface.</summary>
public sealed record ContentEditorLink(string Name, string Url);

/// <summary>
/// Where the site's content is edited, which the pages a site in Development shows when it has nothing to show name
/// (see <see cref="Rendering.DevelopmentPages"/>); null when there is nowhere. Without one those pages name none.
/// </summary>
public interface IContentEditorLinks {
    ContentEditorLink? Find(HttpContext http);
}
