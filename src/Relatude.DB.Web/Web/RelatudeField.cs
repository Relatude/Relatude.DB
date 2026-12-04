using System.Linq.Expressions;
using System.Reflection;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;
using Relatude.DB.NodeServer;
using Relatude.DB.Common;
using Relatude.DB.Native.Models;
using Relatude.DB.Nodes;

namespace Relatude.DB.Web;

/// <summary>
/// Marks where a template shows a field, so an editing system's preview, such as the CMS's, finds it exactly rather than by its text: the
/// attribute <c>data-relatude-field</c> on the element that shows it. Its value names the field:
/// <list type="bullet">
/// <item><c>Headline</c>, a property of the page's own node;</item>
/// <item><c>{node}/Name</c>, of another node, by its Guid;</item>
/// <item><c>{node}/Paragraphs/{inner}/Title</c>, of an inner node, by its holder, the embedded property and its Guid;</item>
/// <item><c>{node}/Sections/{section}/Paragraphs/{inner}/Title</c>, of an inner node an inner node holds, each step down
/// an embedded property and an inner node in it, up to <see cref="MaxDepth"/> deep.</item>
/// </list>
/// Without the node first (an odd number of parts: <c>Headline</c>, <c>Paragraphs/{inner}/Title</c>) a mark is the page's
/// own node's, which the page says on the finder's tag or in <c>data-relatude-page</c>.
/// The element's text need not be the value: a formatted date, a price with its unit or a picture shown as a background
/// is found as surely. Razor templates mark with <see cref="RelatudeFieldTagHelper"/> (<c>relatude-for</c>), code that
/// writes HTML itself with <see cref="Attribute(HttpContext, Expression{Func{object}}, object)"/>. Both write the
/// attribute only on the pages a preview loads (<see cref="IsShown"/>), so a visitor's HTML is as it was.
/// </summary>
public static class RelatudeField {
    public const string AttributeName = "data-relatude-field";

    /// <summary>
    /// Whether the request is a page whose fields are marked: one an editing system's preview loads (<see cref="IFieldMarks"/>).
    /// No page is marked without one.
    /// </summary>
    public static bool IsShown(HttpContext http) => http.RequestServices.GetService<IFieldMarks>()?.Wanted(http) == true;

    /// <summary>
    /// The attribute, with a space before it, for HTML written in code, or an empty string on a visitor's page:
    /// <c>"&lt;h3" + RelatudeField.Attribute(http, () =&gt; article.Name) + "&gt;"</c>. For an inner node's field,
    /// <paramref name="embedded"/> is the holder's <see cref="Embedded{TValue}"/> the inner node is from.
    /// </summary>
    public static string Attribute(HttpContext http, Expression<Func<object?>> field, object? embedded = null) =>
        attribute(ValueOf(http, field, embedded));

    /// <summary>The attribute for a node named by itself, its <see cref="Guid"/> or its id as a string, and one of its properties.</summary>
    public static string Attribute(HttpContext http, object node, string property) => attribute(ValueOf(http, node, property));

    static string attribute(string? value) => value == null ? "" : " " + AttributeName + "=\"" + HtmlEncoder.Default.Encode(value) + "\"";

    /// <summary>
    /// The attribute's value for the field the expression reads, <c>() =&gt; Model.Headline</c>, or null on a visitor's page
    /// or when what it reads from is no node. An expression that reads no property throws, on every page, so a mistake in
    /// a template shows at once.
    /// </summary>
    public static string? ValueOf(HttpContext http, Expression<Func<object?>> field, object? embedded = null) {
        var (holder, property) = memberOf(field);
        if (!IsShown(http)) return null;
        object? node;
        try {
            node = evaluate(holder);
        } catch {
            return null; // what the template reads from is not there (a null on the way): nothing to mark
        }
        return embedded == null ? ValueOf(http, node, property) : innerValue(http, embedded, node, property);
    }

    /// <summary>The attribute's value for a node named by itself, its <see cref="Guid"/> or its id as a string, or null on a visitor's page.</summary>
    public static string? ValueOf(HttpContext http, object? node, string? property) {
        if (!IsShown(http) || node == null || !isCodeName(property)) return null;
        return idOf(http, node) is { } id ? id + "/" + property : null;
    }

    static string? innerValue(HttpContext http, object embedded, object? inner, string property) {
        if (inner == null || store(http) is not { } db) return null;
        // an Embedded<T> knows where it is: its holder and its property, and for one an inner node holds, the inner nodes
        // down to it from the node, each an embedded property and an inner node in it
        if (embedded.GetType().GetProperty(nameof(EmbeddedMap<Guid, object>.PropertyPath))?.GetValue(embedded) is not PropertyPath path
            || !path.NodePath.NodeKey.HasGuid || path.NodePath.Path.Length >= MaxDepth) return null;
        string? codeName(Guid id) => db.Datamodel.Properties.TryGetValue(id, out var p) ? p.CodeName : null;
        var parts = new List<string> { path.NodePath.NodeKey.Guid.ToString() };
        foreach (var step in path.NodePath.Path) {
            if (codeName(step.ParentPropertyId) is not { } embeddedName) return null;
            parts.Add(embeddedName);
            parts.Add(step.InnerNodeId.ToString());
        }
        if (codeName(path.PropertyId) is not { } holderName || idOf(http, inner) is not { } id) return null;
        parts.Add(holderName);
        parts.Add(id.ToString());
        parts.Add(property);
        return string.Join('/', parts);
    }

    /// <summary>The most inner nodes deep a field is marked: the preview's finder reads no deeper.</summary>
    public const int MaxDepth = 8;

    static Guid? idOf(HttpContext http, object node) {
        switch (node) {
            case Guid g: return g == Guid.Empty ? null : g;
            case string s: return Guid.TryParse(s, out var parsed) && parsed != Guid.Empty ? parsed : null;
            case IId { Id: var id } when id != Guid.Empty: return id;
        }
        try {
            return store(http)?.Mapper.TryGetIdGuid(node, out var id) == true && id != Guid.Empty ? id : null;
        } catch {
            return null; // no node type of the datamodel's
        }
    }

    static NodeStore? store(HttpContext http) =>
        http.RequestServices.GetService<IRelatudeDB>() is { IsOpen: true } db ? db.AdminDB : null;

    static bool isCodeName(string? s) {
        if (string.IsNullOrEmpty(s) || !(char.IsLetter(s[0]) || s[0] == '_')) return false;
        foreach (var c in s) if (!(char.IsLetterOrDigit(c) || c == '_')) return false;
        return true;
    }

    /// <summary>What the expression reads a property of, and the property: <c>() =&gt; Model.Price</c> gives Model and Price.</summary>
    static (Expression Holder, string Property) memberOf(Expression<Func<object?>> field) {
        var body = field.Body;
        while (body is UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked or ExpressionType.TypeAs } u) body = u.Operand;
        if (body is MemberExpression { Expression: { } holder, Member: PropertyInfo or FieldInfo } member) return (holder, member.Member.Name);
        throw new ArgumentException("A field is marked by the property it shows, as in () => Model.Headline or () => article.Name, not by "
            + field.Body + ".", nameof(field));
    }

    /// <summary>The value of what a property is read from: a captured variable, Model, or a property of one, read directly; anything else compiled.</summary>
    static object? evaluate(Expression e) {
        switch (e) {
            case ConstantExpression c: return c.Value;
            case MemberExpression m: {
                var target = m.Expression == null ? null : evaluate(m.Expression);
                if (target == null && m.Expression != null) return null;
                return m.Member switch {
                    FieldInfo f => f.GetValue(target),
                    PropertyInfo p => p.GetValue(target),
                    _ => compile(m),
                };
            }
            case UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked or ExpressionType.TypeAs } u: return evaluate(u.Operand);
            default: return compile(e);
        }
    }

    static object? compile(Expression e) =>
        Expression.Lambda<Func<object?>>(Expression.Convert(e, typeof(object))).Compile(preferInterpretation: true)();
}

/// <summary>
/// Marks the element as where the template shows a field, for an editing system's preview (<see cref="RelatudeField"/>):
/// <code>
/// &lt;h1 relatude-for="() =&gt; Model.Headline"&gt;@Model.Headline&lt;/h1&gt;
/// &lt;a relatude-for="() =&gt; article.Name" href="…"&gt;@article.Name&lt;/a&gt;
/// &lt;p relatude-for="() =&gt; seat.Name" relatude-in="Model.Seating"&gt;@seat.Name&lt;/p&gt;
/// &lt;a relatude-node="item.Id" relatude-property="Name" href="…"&gt;@item.Name&lt;/a&gt;
/// </code>
/// <c>relatude-for</c> is the property shown, checked when the view compiles; <c>relatude-in</c> the embedded property an
/// inner node is from; <c>relatude-node</c> and <c>relatude-property</c> a node by its id, for a view model that holds
/// only that. On a visitor's page the element is written as it is, without them.
/// </summary>
[HtmlTargetElement(Attributes = ForName)]
[HtmlTargetElement(Attributes = NodeName)]
// the void elements a field is shown in, named so Razor takes <img …> as written, without a closing slash
[HtmlTargetElement("img", Attributes = ForName, TagStructure = TagStructure.WithoutEndTag)]
[HtmlTargetElement("img", Attributes = NodeName, TagStructure = TagStructure.WithoutEndTag)]
[HtmlTargetElement("source", Attributes = ForName, TagStructure = TagStructure.WithoutEndTag)]
[HtmlTargetElement("source", Attributes = NodeName, TagStructure = TagStructure.WithoutEndTag)]
[HtmlTargetElement("input", Attributes = ForName, TagStructure = TagStructure.WithoutEndTag)]
[HtmlTargetElement("input", Attributes = NodeName, TagStructure = TagStructure.WithoutEndTag)]
[HtmlTargetElement("embed", Attributes = ForName, TagStructure = TagStructure.WithoutEndTag)]
[HtmlTargetElement("embed", Attributes = NodeName, TagStructure = TagStructure.WithoutEndTag)]
public sealed class RelatudeFieldTagHelper : TagHelper {
    const string ForName = "relatude-for";
    const string InName = "relatude-in";
    const string NodeName = "relatude-node";
    const string PropertyName = "relatude-property";

    /// <summary>The property the element shows: <c>() =&gt; Model.Headline</c>.</summary>
    [HtmlAttributeName(ForName)]
    public Expression<Func<object?>>? For { get; set; }

    /// <summary>For an inner node's property: the holder's <see cref="Embedded{TValue}"/> the inner node is from.</summary>
    [HtmlAttributeName(InName)]
    public object? In { get; set; }

    /// <summary>The node, by itself, its <see cref="Guid"/> or its id as a string, with <see cref="Property"/>.</summary>
    [HtmlAttributeName(NodeName)]
    public object? Node { get; set; }

    /// <summary>The property of <see cref="Node"/> the element shows.</summary>
    [HtmlAttributeName(PropertyName)]
    public string? Property { get; set; }

    [ViewContext, HtmlAttributeNotBound]
    public ViewContext ViewContext { get; set; } = null!;

    public override void Process(TagHelperContext context, TagHelperOutput output) {
        var http = ViewContext.HttpContext;
        var value = For != null ? RelatudeField.ValueOf(http, For, In) : RelatudeField.ValueOf(http, Node, Property);
        if (value != null) output.Attributes.SetAttribute(RelatudeField.AttributeName, value);
    }
}
