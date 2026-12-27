using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;

namespace Relatude.DB.Web;

/// <summary>A site's Razor views of objects in a text: <c>Views/Shared/Objects/{name}.cshtml</c> or <c>Pages/Shared/Objects/{name}.cshtml</c>.</summary>
internal sealed class RazorObjectViews(IRazorViewEngine engine, ITempDataDictionaryFactory tempData, IModelMetadataProvider metadata) : IObjectViews {
    static readonly string[] folders = ["Views", "Pages"];

    public async ValueTask<IHtmlContent?> RenderAsync(string name, object? model, DynamicObjectContext context) {
        var http = context.Request.Http;
        foreach (var folder in folders) {
            if (engine.GetView(null, "~/" + folder + "/Shared/Objects/" + name + ".cshtml", isMainPage: false) is not { Success: true, View: { } view }) continue;
            return await renderAsync(view, model, http);
        }
        return null;
    }

    async ValueTask<IHtmlContent> renderAsync(Microsoft.AspNetCore.Mvc.ViewEngines.IView view, object? model, HttpContext http) {
        var action = new ActionContext(http, http.GetRouteData() ?? new RouteData(), new ActionDescriptor());
        using var output = new StringWriter();
        var data = new ViewDataDictionary(metadata, new ModelStateDictionary()) { Model = model };
        await view.RenderAsync(new ViewContext(action, view, data, tempData.GetTempData(http), output, new HtmlHelperOptions()));
        return new HtmlString(output.ToString());
    }
}
