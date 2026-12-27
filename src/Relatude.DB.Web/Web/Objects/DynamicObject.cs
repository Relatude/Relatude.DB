using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Html;
using Relatude.DB.Nodes;

namespace Relatude.DB.Web;

/// <summary>
/// An object an editor puts in a text, written out as the page is: a list of links, say. The text holds an element with
/// its kind and its settings, and the page what <see cref="RenderAsync"/> makes of them:
/// <code>&lt;relatude-object kind="links" settings="{&amp;quot;max&amp;quot;:5}"&gt;&lt;/relatude-object&gt;</code>
/// Derive from <see cref="DynamicObject{TSettings}"/>, and add it with <c>AddDynamicObject&lt;T&gt;()</c>.
/// </summary>
public interface IDynamicObject {
    /// <summary>What the element's kind says. Of two with one key, the one added last is used.</summary>
    string Key { get; }
    /// <summary>What an editor chooses it by.</summary>
    string Title { get; }
    string? Description => null;
    /// <summary>An icon by the editing system's name for it, or SVG source.</summary>
    string? Icon => null;
    /// <summary>The class its settings are read into: with a constructor of its own that gives each its default.</summary>
    Type SettingsType { get; }
    /// <summary>
    /// What the page shows, or null for nothing. It has <see cref="DynamicObjectOptions.Timeout"/>; one that fails leaves
    /// the rest of the page as it is.
    /// </summary>
    ValueTask<IHtmlContent?> RenderAsync(object settings, DynamicObjectContext context);
}

/// <summary>An object in a text with settings of the type given (<see cref="IDynamicObject"/>).</summary>
public abstract class DynamicObject<TSettings> : IDynamicObject where TSettings : class, new() {
    public abstract string Key { get; }
    public abstract string Title { get; }
    public virtual string? Description => null;
    public virtual string? Icon => null;
    public Type SettingsType => typeof(TSettings);
    protected abstract ValueTask<IHtmlContent?> RenderAsync(TSettings settings, DynamicObjectContext context);
    ValueTask<IHtmlContent?> IDynamicObject.RenderAsync(object settings, DynamicObjectContext context) => RenderAsync((TSettings)settings, context);
}

/// <summary>What an object in a text is written with: the request, whose eyes it is read with, and the page it is on.</summary>
public sealed class DynamicObjectContext {
    readonly IEnumerable<IObjectViews> _views;
    internal DynamicObjectContext(RelatudeRequest request, IEnumerable<IObjectViews> views) => (Request, _views) = (request, views);

    public RelatudeRequest Request { get; }
    /// <summary>The store as whoever sees the page reads it: read with this one, so nobody is shown what they may not read.</summary>
    public required NodeStore Db { get; init; }
    /// <summary>The page the text is on, or null where it is on none.</summary>
    public object? Page { get; init; }
    /// <summary>Whether an editor is looking: in a preview, or where the object is set up.</summary>
    public bool IsPreview { get; init; }
    public CancellationToken Cancellation { get; init; }

    /// <summary>
    /// The site's own view of the object, rendered with the model; null when it has none, for the object to write
    /// something of its own. A view named Links is <c>Views/Shared/Objects/Links.cshtml</c> (or below <c>Pages/Shared</c>).
    /// </summary>
    public async ValueTask<IHtmlContent?> ViewAsync(string name, object? model) {
        foreach (var views in _views) {
            if (await views.RenderAsync(name, model, this) is { } made) return made;
        }
        return null;
    }

    /// <summary>Text, escaped.</summary>
    public IHtmlContent Text(string? text) => new HtmlString(HtmlEncoder.Default.Encode(text ?? ""));
}

/// <summary>Where a site's own views of objects are found, such as Razor's; asked in the order they are added, null for one that has none by the name.</summary>
public interface IObjectViews {
    ValueTask<IHtmlContent?> RenderAsync(string name, object? model, DynamicObjectContext context);
}

/// <summary>How objects in texts are written, for the site.</summary>
public sealed class DynamicObjectOptions {
    /// <summary>How long one may take before the page goes on without it.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(2);
    /// <summary>Whether the pages the site writes are looked through for them; off, only <see cref="DynamicObjects"/> writes them.</summary>
    public bool InPages { get; set; } = true;
    /// <summary>Whether any is added: without one no page is looked through.</summary>
    internal bool Any { get; set; }
}
