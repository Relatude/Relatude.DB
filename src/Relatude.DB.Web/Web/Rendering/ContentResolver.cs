using Relatude.DB.NodeServer;
using Relatude.DB.Web.Models;
using Relatude.DB.Web;

namespace Relatude.DB.Web.Rendering;

/// <summary>
/// The content a request's URL addresses, with its template and the culture the URL matched.
/// <paramref name="TemplateByType"/> is true when the page names no template and one was found by its type.
/// <paramref name="TypeDefault"/> is what the code default for the content's type gives, when no template applies.
/// </summary>
public sealed record ContentMatch(IItem Content, ITemplate? Template, Guid CultureId = default, string? CultureCode = null,
    bool TemplateByType = false, RenderTarget? TypeDefault = null);

/// <summary>The content a request addresses and what renders it.</summary>
public sealed record ContentRender(ContentMatch Content, RenderTarget Target);

/// <summary>What renders a piece of content. A target whose adapter is not registered is not routed.</summary>
public abstract record RenderTarget;
/// <summary>A Razor view rendered by <see cref="RelatudeContentController"/> with the content node as its model (AddMvcRendering).</summary>
public sealed record RazorViewTarget(string View) : RenderTarget;
/// <summary>An action of a conventionally routed host controller (AddMvcRendering).</summary>
public sealed record MvcControllerTarget(string Controller, string Action = "Index", string? Area = null) : RenderTarget;
/// <summary>A Razor Page by its path below the pages root, such as "/Landing" (AddRazorPagesRendering).</summary>
public sealed record RazorPageTarget(string Page, string? Area = null) : RenderTarget;
/// <summary>Any IResult, such as a RazorComponentResult or JSON. Needs no adapter.</summary>
public sealed record ResultTarget(Func<HttpContext, ContentMatch, IResult> Render) : RenderTarget;

/// <summary>
/// How content renders. The first target wins: selectors, in the order added; for a page with a template, its
/// kind; for content without one, the code default for the closest type.
/// </summary>
public sealed class ContentRenderingOptions {
    internal List<Func<HttpContext, ContentMatch, RenderTarget?>> Selectors { get; } = [];
    internal List<(Type Kind, Func<ITemplate, RenderTarget> Render)> Kinds { get; } = [];
    /// <summary>Code defaults by node type. <c>Fixed</c> is the target when it does not depend on the content, for the startup check.</summary>
    internal Dictionary<Type, (Func<IItem, RenderTarget?> Render, RenderTarget? Fixed)> Defaults { get; } = [];
    internal bool ViewPerTypeOn { get; private set; }
    /// <summary>Whether any selector was added with <see cref="Select"/>.</summary>
    public bool HasSelectors => Selectors.Count > 0;

    /// <summary>Decides for all content before anything else. Return null to leave it to the templates and defaults.</summary>
    public ContentRenderingOptions Select(Func<HttpContext, ContentMatch, RenderTarget?> select) {
        Selectors.Add(select);
        return this;
    }

    /// <summary>
    /// Renders templates of a kind of the host's own, a subtype of ITemplate such as <c>IBlazorTemplate</c>.
    /// Kinds are asked in the order added, before the built-in ones.
    /// </summary>
    public ContentRenderingOptions TemplateKind<T>(Func<T, RenderTarget> render) where T : ITemplate {
        Kinds.Add((typeof(T), t => render((T)t)));
        return this;
    }

    /// <summary>
    /// The default for content of type <typeparamref name="T"/> and its subtypes when no template applies. The
    /// default for the closest type wins; a template as close as a default wins over it. Defining a type again replaces it.
    /// </summary>
    public ContentRenderingOptions Render<T>(RenderTarget target) where T : IItem {
        Defaults[typeof(T)] = (_ => target, target);
        return this;
    }

    /// <summary>The default for content of type <typeparamref name="T"/>, decided per node. Null leaves it unrendered, or to ViewPerType().</summary>
    public ContentRenderingOptions Render<T>(Func<T, RenderTarget?> select) where T : IItem {
        Defaults[typeof(T)] = (item => select((T)item), null);
        return this;
    }

    /// <summary>Renders <typeparamref name="T"/> with a view; no name: the type's name without a leading I (IArticle: Article).</summary>
    public ContentRenderingOptions RenderRazorView<T>(string? view = null) where T : IItem =>
        Render<T>(new RazorViewTarget(string.IsNullOrWhiteSpace(view) ? TemplateRules.ViewName(typeof(T).Name) : view.Trim()));

    /// <summary>Renders <typeparamref name="T"/> with the view the node decides, such as <c>p => p.InStock ? "Product" : "SoldOut"</c>.</summary>
    public ContentRenderingOptions RenderRazorView<T>(Func<T, string?> view) where T : IItem =>
        Render<T>(node => view(node) is { Length: > 0 } name ? new RazorViewTarget(name) : null);

    /// <summary>Renders <typeparamref name="T"/> with an action of a conventionally routed controller.</summary>
    public ContentRenderingOptions RenderMvcController<T>(string controller, string action = "Index", string? area = null) where T : IItem =>
        Render<T>(new MvcControllerTarget(controller, action, area));

    /// <summary>Renders <typeparamref name="T"/> with a Razor Page: "Landing" and "/Landing" both mean Pages/Landing.cshtml.</summary>
    public ContentRenderingOptions RenderRazorPage<T>(string page, string? area = null) where T : IItem =>
        Render<T>(new RazorPageTarget(page.StartsWith('/') ? page : "/" + page, area));

    /// <summary>Renders <typeparamref name="T"/> with any IResult.</summary>
    public ContentRenderingOptions RenderResult<T>(Func<HttpContext, T, IResult> render) where T : IItem =>
        Render<T>(new ResultTarget((http, m) => render(http, (T)m.Content)));

    /// <summary>The last resort: content nothing else renders gets the view named after its type, without a leading I. Off by default.</summary>
    public ContentRenderingOptions ViewPerType() {
        ViewPerTypeOn = true;
        return this;
    }

    /// <summary>What the template's kind renders it with, or null for a plain ITemplate, which only a selector renders.</summary>
    public RenderTarget? TargetOf(ITemplate template) {
        foreach (var (kind, render) in Kinds) {
            if (kind.IsInstanceOfType(template)) return render(template);
        }
        return template switch {
            IRazorViewTemplate v => new RazorViewTarget(v.ViewName),
            IMvcControllerTemplate c => new MvcControllerTarget(c.Controller, string.IsNullOrWhiteSpace(c.Action) ? "Index" : c.Action.Trim()),
            IRazorPageTemplate p => new RazorPageTarget(p.PagePath),
            _ => null,
        };
    }

}

/// <summary>
/// Decides what renders the content a request addresses, once per request, for whoever asks first: the route
/// adapters, the content endpoint, [FromContent] or GetContent. The request itself, the visitor, the URL and the
/// node, is <see cref="RelatudeRequest"/>; this reads it through the request's services, as endpoint routing
/// can run before the host's middleware. Override <see cref="Resolve"/> to find content another way, such as
/// preview links.
/// </summary>
public class ContentResolver(IRelatudeDB db, ContentRenderingOptions options) {
    public ContentMatch? GetContent(HttpContext http) => once(ref state(http).Content, () => Resolve(http.Request));

    public ContentRender? GetRender(HttpContext http) =>
        once(ref state(http).Render, () => GetContent(http) is { } content ? select(http, content) : null);

    /// <summary>What <see cref="GetRender"/> answered, when the request has asked it; null when it has not, so nothing is resolved.</summary>
    public ContentRender? RenderAsked(HttpContext http) => http.Features.Get<RequestState>() is { Render.Done: true } s ? s.Render.Value : null;

    /// <summary>The URL's keys when it addresses a stored file, or a variant of one such as a resized image; otherwise null.</summary>
    public UrlKeys? GetFile(HttpContext http) =>
        RequestOf(http).Url is { Target: UrlTarget.Property or UrlTarget.PropertyAdjusted } keys ? keys : null;

    /// <summary>True when the URL addresses a page or a file that exists but the visitor may not read.</summary>
    public bool IsDenied(HttpContext http) => RequestOf(http).AccessDenied;

    /// <summary>The request as Relatude sees it: the visitor, the URL, the node and the store to read with.</summary>
    protected static RelatudeRequest RequestOf(HttpContext http) => http.RequestServices.GetRequiredService<RelatudeRequest>();

    /// <summary>The node the URL addresses, read as the visitor, matched by <see cref="Match"/>.</summary>
    protected virtual ContentMatch? Resolve(HttpRequest request) {
        var current = RequestOf(request.HttpContext);
        return current.Node is IItem item ? Match(item, current.Url!.CultureId, current.Url.CultureCode, current.PreviewTemplates) : null;
    }

    /// <summary>
    /// The content with its template, or with the code default for its type, however the content was found.
    /// A template not for the page's type, and equally close templates or defaults, are configuration errors and throw.
    /// </summary>
    /// <param name="templates">The page templates to choose from, in place of the published ones: a preview's.</param>
    protected ContentMatch Match(IItem item, Guid cultureId = default, string? cultureCode = null, IReadOnlyList<ITemplate>? templates = null) {
        var store = db.AdminDB; // the templates, whatever their own read access
        var dm = store.Datastore.Datamodel;
        var typeId = store.Mapper.GetNodeTypeId(item.GetType());
        if (item is IPage page && page.Template.TryGet(out var template)) {
            if (!TemplateRules.Fits(dm, typeId, template)) throw new InvalidOperationException(TemplateRules.NotForType(dm, item.Name, typeId, template));
            return new ContentMatch(item, template, cultureId, cultureCode);
        }
        var site = item is IPage ? TemplateRules.SiteFor(store, item.Id, templates) : Guid.Empty;
        var choice = TemplateRules.Choose(dm, typeId, item is IPage ? templates ?? TemplateRules.All(store) : [], options, site);
        if (choice.Tied) throw new InvalidOperationException(TemplateRules.Ambiguous(dm, typeId, choice));
        if (choice.Template != null) return new ContentMatch(item, choice.Template, cultureId, cultureCode, TemplateByType: true);
        var typeDefault = (choice.Default is { } type ? options.Defaults[type].Render(item) : null)
            ?? (options.ViewPerTypeOn ? new RazorViewTarget(TemplateRules.ViewName(TemplateRules.TypeName(dm, typeId))) : null);
        return new ContentMatch(item, null, cultureId, cultureCode, TypeDefault: typeDefault);
    }

    ContentRender? select(HttpContext http, ContentMatch content) {
        foreach (var selector in options.Selectors) {
            if (selector(http, content) is { } target) return new ContentRender(content, target);
        }
        if (content.Template is not { } template) return content.TypeDefault is { } fromType ? new ContentRender(content, fromType) : null;
        if (options.TargetOf(template) is { } fromKind) return new ContentRender(content, fromKind);
        throw new InvalidOperationException($"The template \"{template.Name}\" is not a view, controller or Razor Page template, and no selector rendered the page. "
            + "Make it one of those kinds, render its kind with AddRendering(o => o.TemplateKind<T>(…)), or decide in o.Select(…).");
    }

    static RequestState state(HttpContext http) {
        var state = http.Features.Get<RequestState>();
        if (state == null) http.Features.Set(state = new RequestState());
        return state;
    }

    // every answer is kept with whether it was worked out, since null is an answer too
    static T? once<T>(ref (T? Value, bool Done) slot, Func<T?> work) where T : class {
        if (!slot.Done) slot = (work(), true);
        return slot.Value;
    }

    sealed class RequestState {
        public (ContentMatch? Value, bool Done) Content;
        public (ContentRender? Value, bool Done) Render;
    }
}
