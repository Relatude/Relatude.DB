using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.ViewEngines;
using Relatude.DB.Web.Models;
using Relatude.DB.Common;
using Relatude.DB.Nodes;
using Relatude.DB.NodeServer;
using Relatude.DB.Transactions;

namespace Relatude.DB.Web.Rendering;

// The checks, so a configuration mistake reaches the editor or the log rather than a visitor.

/// <summary>Registers the plugins below on every store with the page model, whatever order the host's setup calls come in.</summary>
internal sealed class TemplateStoreInitializer(ContentRenderingOptions options) : IStoreInitializer {
    public void Initialize(NodeStore store) {
        if (!store.Datastore.Datamodel.NodeTypesByFullName.ContainsKey(typeof(IPage).FullName!)) return;
        store.RegisterTransactionPlugin(new PageTemplatePlugin(options));
        store.RegisterTransactionPlugin(new TemplatePlugin());
    }
}

/// <summary>Refuses a page whose template is not for its type, and a page without a template whose type matches several equally.</summary>
internal sealed class PageTemplatePlugin(ContentRenderingOptions options) : NodeTransactionPlugin<IPage> {
    public override void OnBeforeNodeAction(NodeKey nodeId, NodeOperation operation, Transaction transaction, NodeHelper<IPage> helper) {
        if (operation is NodeOperation.DeleteOrFail or NodeOperation.DeleteIfExists or NodeOperation.ReIndex or NodeOperation.ChangeType) return;
        var page = helper.GetNode();
        var dm = Database.Datastore.Datamodel;
        var typeId = Database.Mapper.GetNodeTypeId(page.GetType());
        if (page.Template.TryGet(out var template)) {
            if (!TemplateRules.Fits(dm, typeId, template)) throw new InvalidOperationException(TemplateRules.NotForType(dm, page.Name, typeId, template));
        } else if (!page.Template.IsSet() && operation is not (NodeOperation.InsertOrFail or NodeOperation.InsertIfNotExists)) {
            // not on an insert: CreateAndInsert inserts the empty node and sets the template in an update of the same
            // transaction, which a plugin cannot see coming; the update is checked
            var choice = TemplateRules.Choose(dm, typeId, TemplateRules.All(Database), options, TemplateRules.SiteFor(Database, page.Id));
            if (choice.Tied) throw new InvalidOperationException(TemplateRules.Ambiguous(dm, typeId, choice));
        }
    }
}

/// <summary>Lets the template cache know a template was written.</summary>
internal sealed class TemplatePlugin : NodeTransactionPlugin<ITemplate> {
    public override void OnAfterNodeAction(NodeKey nodeId, NodeOperation operation, ResultingOperation resultingOperation) => TemplateRules.Changed();
    public override void OnAfterPropertyAction(NodeKey nodeId, Guid[] propertyIds, NodePropertyOperation operation) => TemplateRules.Changed();
}

/// <summary>Runs <see cref="TemplateCheck"/> when the store opens and again after templates change, and logs what it finds.</summary>
internal sealed class TemplateCheckService(IRelatudeDB db, ContentRenderingOptions options, IServiceProvider services, ILogger<TemplateCheckService> logger) : BackgroundService {
    protected override async Task ExecuteAsync(CancellationToken stoppingToken) {
        (object? Model, int Version) done = default;
        while (!stoppingToken.IsCancellationRequested) {
            try {
                if (db.IsOpen) {
                    var now = ((object?)db.AdminDB.Datastore.Datamodel, TemplateRules.Version);
                    if (now != done) {
                        done = now;
                        foreach (var (level, message) in TemplateCheck.Run(db.AdminDB, options, services)) logger.Log(level, "{Problem}", message);
                    }
                }
            } catch (Exception e) {
                logger.LogWarning(e, "Checking the templates failed.");
            }
            try { await Task.Delay(2000, stoppingToken); } catch (OperationCanceledException) { return; }
        }
    }
}

/// <summary>
/// The rendering checked against the code: every view, controller action and Razor Page a template or a code
/// default names exists, a template of no kind that renders has a selector that might, and no node type matches several equally.
/// </summary>
public static class TemplateCheck {
    public static IEnumerable<(LogLevel Level, string Message)> Run(NodeStore db, ContentRenderingOptions options, IServiceProvider services) {
        var dm = db.Datastore.Datamodel;
        if (!dm.NodeTypesByFullName.ContainsKey(typeof(ITemplate).FullName!)) yield break; // a site of no pages, such as an API
        var templates = TemplateRules.All(db);
        foreach (var template in templates) {
            var name = $"The template \"{template.Name}\"";
            foreach (var id in template.NodeTypes ?? []) {
                if (!dm.NodeTypes.ContainsKey(id)) yield return (LogLevel.Warning, $"{name} lists the node type {id}, which is not in the datamodel.");
            }
            if (options.TargetOf(template) is not { } target) {
                // only a selector renders it, and which pages a selector takes is not known up front
                if (options.Selectors.Count == 0) yield return (LogLevel.Error, $"{name} is not a view, controller or Razor Page template, and there is no selector to render it.");
            } else if (Problem(target, services) is { } problem) {
                yield return (LogLevel.Error, $"{name}: {problem}");
            } else {
                foreach (var check in services.GetServices<ITemplateCheck>()) {
                    if (check.ProblemOf(db, template) is { } more) yield return (LogLevel.Error, $"{name}: {more}");
                }
            }
        }
        foreach (var (type, (_, target)) in options.Defaults) {
            if (!dm.NodeTypesByFullName.ContainsKey(type.FullName!)) {
                yield return (LogLevel.Warning, $"The code default for {type.Name} is for a type that is not in the datamodel.");
            } else if (target != null && Problem(target, services) is { } problem) {
                yield return (LogLevel.Error, $"The code default for {type.Name}: {problem}");
            }
        }
        if (!dm.NodeTypesByFullName.TryGetValue(typeof(IItem).FullName!, out var itemType)) yield break;
        var pageType = dm.NodeTypesByFullName.GetValueOrDefault(typeof(IPage).FullName!);
        foreach (var type in dm.NodeTypes.Values.Where(t => t.ThisAndAllInheritedTypes.ContainsKey(itemType.Id))) {
            var isPage = pageType != null && type.ThisAndAllInheritedTypes.ContainsKey(pageType.Id);
            var choice = TemplateRules.Choose(dm, type.Id, isPage ? templates : [], options);
            if (choice.TiedTemplates is { } tied) {
                var keys = string.Join(" and ", tied.Select(t => $"\"{t.Name}\""));
                yield return (LogLevel.Information, $"Every {type.CodeName} has to set its template: {keys} fit it equally.");
            } else if (choice.Tied) {
                yield return (LogLevel.Error, TemplateRules.Ambiguous(dm, type.Id, choice));
            }
        }
    }

    /// <summary>Why the target cannot be rendered, or null when its view, action or page exists.</summary>
    public static string? Problem(RenderTarget target, IServiceProvider services) {
        var registered = services.GetRequiredService<IServiceProviderIsService>();
        var actions = services.GetService<IActionDescriptorCollectionProvider>()?.ActionDescriptors.Items ?? [];
        switch (target) {
            case RazorViewTarget view:
                if (!registered.IsService(typeof(MvcContentRouteTransformer))) return "views need MVC rendering, AddMvcRendering().";
                return viewProblem(view.View, services);
            case MvcControllerTarget c:
                if (!registered.IsService(typeof(MvcContentRouteTransformer))) return "controllers need MVC rendering, AddMvcRendering().";
                var found = actions.OfType<ControllerActionDescriptor>().Where(a => same(a.ControllerName, c.Controller) && same(a.ActionName, c.Action) && same(area(a), c.Area)).ToList();
                if (found.Count == 0) return $"no action {c.Action} on a controller {c.Controller}{(c.Area == null ? "" : " in the area " + c.Area)} was found.";
                if (found.All(a => a.AttributeRouteInfo != null)) return $"{c.Controller}.{c.Action} is attribute-routed, and content routes only reach conventionally routed actions.";
                return null;
            case RazorPageTarget p:
                if (!registered.IsService(typeof(PageContentRouteTransformer))) return "Razor Pages need Razor Pages rendering, AddRazorPagesRendering().";
                if (actions.OfType<PageActionDescriptor>().Any(a => same(a.ViewEnginePath, p.Page) && same(a.AreaName, p.Area))) return null;
                return $"no Razor Page {p.Page}{(p.Area == null ? "" : " in the area " + p.Area)} was found.";
            default:
                return null;
        }
    }

    static string? viewProblem(string view, IServiceProvider services) {
        var engine = services.GetRequiredService<ICompositeViewEngine>();
        using var scope = services.CreateScope();
        var route = new RouteData();
        route.Values["controller"] = RelatudeContentController.Name;
        route.Values["action"] = nameof(RelatudeContentController.Render);
        var context = new ActionContext(new DefaultHttpContext { RequestServices = scope.ServiceProvider }, route, new ActionDescriptor());
        var result = view.StartsWith('~') || view.StartsWith('/') ? engine.GetView(null, view, isMainPage: true) : engine.FindView(context, view, isMainPage: true);
        return result.Success ? null : $"no view \"{view}\" was found (searched {string.Join(", ", result.SearchedLocations)}).";
    }

    static string? area(ActionDescriptor action) => action.RouteValues.TryGetValue("area", out var value) && !string.IsNullOrEmpty(value) ? value : null;
    static bool same(string? a, string? b) => string.Equals(a ?? "", b ?? "", StringComparison.OrdinalIgnoreCase);
}
