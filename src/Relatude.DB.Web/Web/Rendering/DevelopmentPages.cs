using System.Net;
using System.Text;
using Relatude.DB.NodeServer;

namespace Relatude.DB.Web.Rendering;

/// <summary>
/// What a site running in Development shows where it would otherwise answer with nothing that says why: a page the
/// store has that nothing renders (a 404 elsewhere), and "/" with no site to show (a 500 with the reason in plain text
/// elsewhere). Each says what to do, and names where the content is edited when an <see cref="IContentEditorLinks"/> says.
/// The status codes are the same as elsewhere.
/// </summary>
public static class DevelopmentPages {
    /// <summary>Whether the request is answered with these pages: the site runs in Development and asks with GET or HEAD.</summary>
    public static bool On(HttpContext http) =>
        (HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method))
        && http.RequestServices.GetService<IHostEnvironment>()?.IsDevelopment() == true;

    /// <summary>A page the store has at the address that nothing renders: no template, none chosen by type, no code default.</summary>
    public static IResult NothingRenders(HttpContext http, ContentMatch content) {
        var db = http.RequestServices.GetRequiredService<IRelatudeDB>().AdminDB;
        var type = TemplateRules.TypeName(db.Datastore.Datamodel, db.Mapper.GetNodeTypeId(content.Content.GetType()));
        var view = TemplateRules.ViewName(type);
        var body = new StringBuilder()
            .Append("<p>The address <code>").Append(e(http.Request.Path.Value ?? "/")).Append("</code> is the page <b>").Append(e(content.Content.Name ?? "Untitled"))
            .Append("</b>, of the type <code>").Append(e(type)).Append("</code>, and nothing renders it: it has no template, no template is chosen for its type, ")
            .Append("and no code default renders that type.</p>")
            .Append("<p>Give the type a code default in <code>Program.cs</code>, with a view <code>Views/Shared/").Append(e(view)).Append(".cshtml</code>:</p>")
            .Append("<pre>.AddRendering(o =&gt; o.RenderRazorView&lt;").Append(e(type)).Append("&gt;(\"").Append(e(view)).Append("\"))</pre>")
            .Append("<p>A code default for a type it inherits, such as <code>IPage</code>, renders it too. Or give the page a template.</p>");
        return page(http, "Nothing renders this page", body, "Edit the page", StatusCodes.Status404NotFound,
            "Shown in Development only: elsewhere the address answers 404.");
    }

    /// <summary>"/" with nothing to show, and why (<see cref="StartPageAnswer.Problem"/>).</summary>
    public static IResult NoStartPage(HttpContext http, string problem) {
        var body = new StringBuilder().Append("<p>").Append(e(problem)).Append("</p>");
        return page(http, "Nothing to show at \"/\"", body, "Make a site", StatusCodes.Status500InternalServerError,
            "Shown in Development only: elsewhere \"/\" answers 500 with the reason in plain text.");
    }

    static IResult page(HttpContext http, string title, StringBuilder body, string editWord, int status, string note) {
        var editor = http.RequestServices.GetServices<IContentEditorLinks>().Select(l => l.Find(http)).FirstOrDefault(l => l != null);
        if (editor != null) body.Append("<p><a class=\"go\" href=\"").Append(e(editor.Url)).Append("\">").Append(e(editWord)).Append(" in ").Append(e(editor.Name)).Append("</a></p>");
        var html = "<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width\">"
            + "<meta name=\"robots\" content=\"noindex\"><title>" + e(title) + "</title><style>"
            + "body{font:15px/1.55 system-ui,sans-serif;max-width:46rem;margin:12vh auto;padding:0 24px;color:#1b1f24;background:#f6f7f9}"
            + "h1{font-size:22px;margin:0 0 16px}code,pre{font:13px ui-monospace,Consolas,monospace}code{background:#e9ecf0;padding:1px 5px;border-radius:4px}"
            + "pre{background:#1b1f24;color:#e9ecf0;padding:12px 14px;border-radius:6px;overflow-x:auto}"
            + "a.go{display:inline-block;background:#1f6feb;color:#fff;text-decoration:none;padding:7px 14px;border-radius:6px}"
            + ".note{color:#5f6b7a;font-size:13px;margin-top:28px}"
            + "</style></head><body><h1>" + e(title) + "</h1>" + body + "<p class=\"note\">" + e(note) + "</p></body></html>";
        return Results.Content(html, "text/html; charset=utf-8", Encoding.UTF8, status);
    }

    static string e(string text) => WebUtility.HtmlEncode(text);
}
