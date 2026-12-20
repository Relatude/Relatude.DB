using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Routing.Matching;
using Relatude.DB.Web;
using Relatude.DB.Common;

namespace Relatude.DB.Web.Rendering;

/// <summary>The MVC adapter: <see cref="MvcControllerTarget"/> to its action, <see cref="RazorViewTarget"/> to <see cref="RelatudeContentController"/>.</summary>
public sealed class MvcContentRouteTransformer(ContentResolver resolver, RelatudeRequest current) : DynamicRouteValueTransformer {
    // null is how a transformer says "no match", though the base declares a non-nullable return
#pragma warning disable CS8609
    public override async ValueTask<RouteValueDictionary?> TransformAsync(HttpContext httpContext, RouteValueDictionary values) {
#pragma warning restore CS8609
        await current.AuthenticateAsync(); // routing runs before the authentication middleware, and the visitor decides what is read
        if (current.Redirect is { Acts: true }) return null; // a forced redirect: the content endpoint answers it
        var render = resolver.GetRender(httpContext);
        return render != null && TrySetRouteValues(render.Target, values) ? values : null;
    }

    /// <summary>Sets the route values that render <paramref name="target"/>. False for targets MVC does not render. For hosts that compose their own transformer.</summary>
    public static bool TrySetRouteValues(RenderTarget target, RouteValueDictionary values) {
        switch (target) {
            case MvcControllerTarget c: return set(values, c.Controller, c.Action, c.Area);
            case RazorViewTarget: return set(values, RelatudeContentController.Name, nameof(RelatudeContentController.Render), null);
            default: return false;
        }
    }

    static bool set(RouteValueDictionary values, string controller, string action, string? area) {
        values["controller"] = controller;
        values["action"] = action;
        if (area != null) values["area"] = area;
        else values.Remove("area");
        return true;
    }
}

/// <summary>The Razor Pages adapter: <see cref="RazorPageTarget"/> to its page.</summary>
public sealed class PageContentRouteTransformer(ContentResolver resolver, RelatudeRequest current) : DynamicRouteValueTransformer {
#pragma warning disable CS8609
    public override async ValueTask<RouteValueDictionary?> TransformAsync(HttpContext httpContext, RouteValueDictionary values) {
#pragma warning restore CS8609
        await current.AuthenticateAsync();
        if (current.Redirect is { Acts: true }) return null;
        if (resolver.GetRender(httpContext)?.Target is not RazorPageTarget page) return null;
        values["page"] = page.Page;
        if (page.Area != null) values["area"] = page.Area;
        else values.Remove("area");
        return values;
    }
}

/// <summary>Renders a <see cref="RazorViewTarget"/>: the named view, with the content node as its model.</summary>
[ApiExplorerSettings(IgnoreApi = true)]
public sealed class RelatudeContentController(ContentResolver resolver) : Controller {
    public const string Name = "RelatudeContent";

    public IActionResult Render() {
        var render = resolver.GetRender(HttpContext);
        if (render?.Target is not RazorViewTarget target) return NotFound();
        return View(target.View, render.Content.Content);
    }
}

// The adapter for stored files and ResultTargets: a catch-all endpoint, kept out of matching by the policy
// below unless the request is for one of them, so it never shadows the host's routes or MapFallback.
internal sealed class ContentEndpointMetadata;

internal sealed class ContentEndpointMatcherPolicy : MatcherPolicy, IEndpointSelectorPolicy {
    public override int Order => 0;

    public bool AppliesToEndpoints(IReadOnlyList<Endpoint> endpoints) =>
        endpoints.Any(e => e.Metadata.GetMetadata<ContentEndpointMetadata>() != null);

    public async Task ApplyAsync(HttpContext httpContext, CandidateSet candidates) {
        for (var i = 0; i < candidates.Count; i++) {
            if (!candidates.IsValidCandidate(i) || candidates[i].Endpoint.Metadata.GetMetadata<ContentEndpointMetadata>() == null) continue;
            var resolver = httpContext.RequestServices.GetService<ContentResolver>();
            if (resolver != null) await httpContext.RequestServices.GetRequiredService<RelatudeRequest>().AuthenticateAsync();
            var ours = resolver != null && (startAnswer(httpContext) is { RedirectTo: not null } or { Problem: not null } || redirectOf(httpContext) != null || (resolver.IsDenied(httpContext)
                ? await canAnswerDenied(httpContext)
                : resolver.GetFile(httpContext) != null || resolver.GetRender(httpContext)?.Target is ResultTarget || nothingRenders(httpContext, resolver) != null))
                || resolver != null && resolver.GetContent(httpContext) == null && !resolver.IsDenied(httpContext) && SiteMetaFiles.Claims(httpContext);
            if (!ours) candidates.SetValidity(i, false);
        }
    }

    public static async Task ExecuteAsync(HttpContext http) {
        var resolver = http.RequestServices.GetRequiredService<ContentResolver>();
        var start = startAnswer(http);
        var result = start?.RedirectTo is { } to ? Results.Redirect(to)
            : start?.Problem is { } problem ? (DevelopmentPages.On(http) ? DevelopmentPages.NoStartPage(http, problem)
                : Results.Text(problem, "text/plain; charset=utf-8", statusCode: StatusCodes.Status500InternalServerError))
            : redirectOf(http) is { } redirect ? (redirect.Status == 410 ? Results.StatusCode(StatusCodes.Status410Gone)
                : Results.Redirect(redirect.Url!, permanent: redirect.Status is 301 or 308, preserveMethod: redirect.Status is 307 or 308))
            : resolver.IsDenied(http) ? (signedIn(http) ? Results.Forbid() : Results.Challenge())
            : resolver.GetFile(http) is { } file ? await serveFile(http, file)
            : resolver.GetRender(http) is { Target: ResultTarget target } render ? target.Render(http, render.Content)
            : nothingRenders(http, resolver) is { } unrendered ? DevelopmentPages.NothingRenders(http, unrendered)
            : await SiteMetaFiles.AnswerAsync(http) ?? Results.NotFound();
        await result.ExecuteAsync(http);
    }

    // a page of the store's that nothing renders, said in Development (a 404 elsewhere, from no endpoint at all)
    static ContentMatch? nothingRenders(HttpContext http, ContentResolver resolver) =>
        DevelopmentPages.On(http) && resolver.GetContent(http) is { } content && resolver.GetRender(http) == null ? content : null;

    // an address that is a redirect's: one that leads nowhere is left to whatever answers an address with nothing at it
    static RedirectAnswer? redirectOf(HttpContext http) =>
        http.RequestServices.GetRequiredService<RelatudeRequest>().Redirect is { Acts: true } redirect ? redirect : null;

    // "/" sent elsewhere, or with nothing to show and why
    static StartPageAnswer? startAnswer(HttpContext http) => http.RequestServices.GetRequiredService<RelatudeRequest>().StartPage;

    // content the visitor may not read: a login redirect needs an authentication scheme to redirect with
    static async Task<bool> canAnswerDenied(HttpContext http) {
        if (!http.RequestServices.GetRequiredService<RelatudeRequestOptions>().LoginRedirect) return false;
        if (signedIn(http)) return true;
        var schemes = http.RequestServices.GetService<IAuthenticationSchemeProvider>();
        return schemes != null && await schemes.GetDefaultChallengeSchemeAsync() != null;
    }

    // as the request reads the visitor: a sign-in for a user the store does not have reads as anonymous, so it is asked to sign in again
    static bool signedIn(HttpContext http) => http.RequestServices.GetRequiredService<RelatudeRequest>().IsAuthenticated;

    // read as the visitor, or as another user who may read the files (RelatudeRequest.FileDB); FileHandler answers range requests,
    // which video and audio make
    static async Task<IResult> serveFile(HttpContext http, UrlKeys file) {
        if (http.RequestServices.GetRequiredService<RelatudeRequest>().FileDB is not { } db) return Results.NotFound();
        if (file is { Target: UrlTarget.PropertyAdjusted, PropertyPath: { } path, Adjustment: { } adjustment }) {
            // a picture made of the file: of the file in the store's context, which GetUrlContentAsync does not hand on to
            // the conversion, so a draft's picture would be made of the published file
            if (!db.Datastore.TryGetValue<object>(path, out var value, db.QueryContext) || value is not FileValue { IsEmpty: false }) return Results.NotFound();
            // a browser waits for it: ahead of background conversions. As a URL asks, which starts nothing that costs credits
            // (a transcript is served once it is made)
            var made = await db.Datastore.GetFileStreamAndStateForUrl(path, adjustment, -1, db.QueryContext, firstInQueue: true);
            var name = Path.GetFileNameWithoutExtension(made.FileValue.Name) + FileFormatUtil.GetExtensionWithDot(made.RequestedFormat);
            return await FileHandler.HandleFileAsync(http, made.Stream, name, null, FileFormatUtil.GetContentType(made.RequestedFormat), made.IsReady);
        }
        // a node, inner node or property the token names may be gone, or never was
        if (file is { Target: UrlTarget.Property, PropertyPath: { } stored } && !db.Datastore.TryGetValue<object>(stored, out _, db.QueryContext)) return Results.NotFound();
        var content = await db.GetUrlContentAsync(file, firstInQueue: true);
        if (content.Stream == null) return Results.NotFound(); // the property holds no file
        return await FileHandler.HandleFileAsync(http, content.Stream, content.FileName, content.Attachment, content.ContentType, content.Cacheable);
    }
}
