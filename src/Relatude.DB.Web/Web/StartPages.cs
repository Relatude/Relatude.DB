using Relatude.DB.Nodes;
using Relatude.DB.NodeServer;
using Relatude.DB.Web.Models;

namespace Relatude.DB.Web;

/// <summary>
/// What a request for "/" shows (<see cref="RelatudeRequestOptions.StartPage"/>): a page, a redirect to another address,
/// or a problem said to whoever asks. Null from the option leaves "/" to the URL manager, as for any other address.
/// </summary>
public sealed record StartPageAnswer {
    /// <summary>The page to show.</summary>
    public Guid? Page { get; init; }
    /// <summary>The site the page was chosen for, when it was chosen by site.</summary>
    public Guid? Site { get; init; }
    /// <summary>The address to send the visitor to, with a 302.</summary>
    public string? RedirectTo { get; init; }
    /// <summary>Why nothing can be shown, which "/" answers with a 500.</summary>
    public string? Problem { get; init; }

    public static StartPageAnswer Show(Guid page, Guid? site = null) => new() { Page = page, Site = site };
    public static StartPageAnswer Redirect(string url, Guid? site = null) => new() { RedirectTo = url, Site = site };
    public static StartPageAnswer Fail(string problem) => new() { Problem = problem };
}

/// <summary>
/// How the default finds what "/" shows, by the sites the URLs' roots are (<see cref="SiteRoots"/>), for code of one's own to use
/// (<see cref="RelatudeRequestOptions.StartPage"/>): first the site, then its start page.
/// <list type="number">
/// <item>No site: a problem saying so.</item>
/// <item>The request's host is a domain (<see cref="IDomain"/>): its site. A secondary domain is sent on to the site's
/// primary one, query string and all, but on this computer (<see cref="IsLocal"/>), which shows the site.</item>
/// <item>Else the only site, or the installation's default site (<see cref="IInstallation.DefaultSite"/>), else a
/// problem saying it must be set.</item>
/// <item>The site's start page (<see cref="ISite.StartPage"/>), else the site page itself.</item>
/// </list>
/// </summary>
public static class StartPages {
    /// <summary>Whether the request is for the root, "/", whatever its query string.</summary>
    public static bool IsRoot(HttpRequest request) => request.Path.Value is null or "" or "/";

    /// <summary>The store the default reads with: as the master admin, published, in any culture.</summary>
    public static NodeStore StoreOf(RelatudeRequest current) =>
        current.Http.RequestServices.GetRequiredService<IRelatudeDB>().AdminDB.Context.CultureFallbacks().Create();

    /// <summary>The default rule, over <see cref="SiteRoots"/>. Null for a datamodel with no sites, which leaves "/" to the URL manager.</summary>
    public static StartPageAnswer? Default(RelatudeRequest current) {
        var db = StoreOf(current);
        var roots = SiteRoots.Of(db);
        if (!roots.Supported) return null;
        if (roots.All.Count == 0) return StartPageAnswer.Fail("There is no site to show at \"/\". Make a site: a page of a type that inherits ISite, at the top of the page tree.");
        var request = current.Http.Request;
        if (roots.SiteOf(request.Host.Value?.ToLowerInvariant()) is var (site, secondary)) {
            if (secondary && !IsLocal(request.Host) && roots.HostOf(site) is { } primary && !string.Equals(primary, request.Host.Value, StringComparison.OrdinalIgnoreCase)) {
                return StartPageAnswer.Redirect(request.Scheme + "://" + primary + request.PathBase + "/" + request.QueryString, site);
            }
            return Show(db, roots, site);
        }
        if (roots.DefaultSite != Guid.Empty) return Show(db, roots, roots.DefaultSite);
        return StartPageAnswer.Fail($"There are {roots.All.Count} sites and \"{request.Host}\" is none of their domains, so \"/\" does not know which to show. "
            + "Give the site the domain, or choose the default site in the installation's settings (IInstallation.DefaultSite).");
    }

    /// <summary>The site's start page, else the site page itself.</summary>
    public static StartPageAnswer Show(NodeStore db, SiteRoots roots, Guid site) {
        var page = roots.StartPageOf(site);
        return StartPageAnswer.Show(page != site && db.Datastore.TryGet(page, out _, db.QueryContext) ? page : site, site);
    }

    /// <summary>Whether the host is this computer (localhost, a name under .localhost, a loopback address), where nothing is redirected.</summary>
    public static bool IsLocal(HostString host) {
        var name = host.Host.Trim('[', ']');
        return name.Equals("localhost", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
            || System.Net.IPAddress.TryParse(name, out var address) && System.Net.IPAddress.IsLoopback(address);
    }

    /// <summary>A domain's host as typed, without a scheme, path or spaces, lower case: "https://www.Example.com/" is "www.example.com".</summary>
    public static string HostOf(string? domainHost) {
        var host = (domainHost ?? "").Trim();
        var scheme = host.IndexOf("://", StringComparison.Ordinal);
        if (scheme >= 0) host = host[(scheme + 3)..];
        var end = host.IndexOfAny(['/', '?', '#']);
        return (end >= 0 ? host[..end] : host).ToLowerInvariant();
    }
}
