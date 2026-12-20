using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace Relatude.DB.Web;

/// <summary>
/// The page's head tags (<see cref="PageHead"/>) where a layout places them, in place of having them added as the page
/// is written: <c>&lt;relatude-head /&gt;</c>, or <see cref="For"/> from code. A layout that places them gets all of
/// them and nothing is added after.
/// </summary>
public static class RelatudeHead {
    static readonly object key = new();

    /// <summary>Whether the request's layout placed the head tags itself.</summary>
    public static bool Placed(HttpContext http) => http.Items.ContainsKey(key);

    /// <summary>The head tags of the request's page, marking them as placed.</summary>
    public static HtmlString For(HttpContext http) {
        http.Items[key] = true;
        return new HtmlString(PageHead.Of(http, placed: true)?.Html() ?? "");
    }
}

/// <summary><c>&lt;relatude-head /&gt;</c>: the page's head tags (<see cref="RelatudeHead"/>), in a layout's head.</summary>
[HtmlTargetElement("relatude-head", TagStructure = TagStructure.WithoutEndTag)]
public sealed class RelatudeHeadTagHelper(IHttpContextAccessor accessor) : TagHelper {
    public override void Process(TagHelperContext context, TagHelperOutput output) {
        output.TagName = null;
        output.Content.SetHtmlContent(accessor.HttpContext is { } http ? RelatudeHead.For(http).Value ?? "" : "");
    }
}
