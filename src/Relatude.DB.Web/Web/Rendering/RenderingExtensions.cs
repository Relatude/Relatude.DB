using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Relatude.DB.Web;
using Relatude.DB.Web.Rendering;
using Relatude.DB.NodeServer;

public static class RelatudeWebRenderingExtensions {
    /// <summary>
    /// The content routing core, which AddRelatudeWeb() adds, with the code defaults, selectors and template kinds of
    /// <paramref name="configure"/>. Every call adds to the same options, which apply at once. Adds the checks made when
    /// pages are saved, and a check of the options logged when the store opens.
    /// </summary>
    public static T AddRendering<T>(this T web, Action<ContentRenderingOptions>? configure = null) where T : RelatudeWebBuilder {
        var services = web.Services;
        var options = RelatudeWebBuilder.Options<ContentRenderingOptions>(services);
        configure?.Invoke(options);
        RelatudeWebBuilder.Options<RelatudeRequestOptions>(services);
        services.AddHttpContextAccessor();
        services.TryAddScoped<RelatudeRequest>();
        services.TryAddSingleton<IRelatudeDB>(_ => new RelatudeDB()); // AddRelatudeDB() adds it too; rendering can be added without
        services.TryAddSingleton<ContentResolver>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<MatcherPolicy, ContentEndpointMatcherPolicy>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IStoreInitializer, TemplateStoreInitializer>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IStoreInitializer, SiteRootsInitializer>()); // the sites as the URLs' roots
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IStoreOpenHandler, SearchWordsOpenHandler>()); // the installation's stop words
        RelatudeWebBuilder.Options<RedirectOptions>(services);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IStoreInitializer, RedirectsInitializer>()); // the redirects, kept as pages move
        RelatudeWebBuilder.Options<SiteMetaOptions>(services);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IStoreInitializer, SiteMetaInitializer>()); // the sites' Meta settings and sitemaps
        RelatudeWebBuilder.Options<DynamicObjectOptions>(services);
        services.TryAddScoped<DynamicObjects>(); // the objects in texts
        services.AddHostedService<TemplateCheckService>();
        return web;
    }

    /// <summary>Renders <see cref="RazorViewTarget"/>s and <see cref="MvcControllerTarget"/>s. Adds controllers with views.</summary>
    public static T AddMvcRendering<T>(this T web) where T : RelatudeWebBuilder {
        web.AddRendering();
        var assembly = typeof(RelatudeContentController).Assembly;
        web.Services.AddControllersWithViews().ConfigureApplicationPartManager(manager => {
            if (!manager.ApplicationParts.OfType<AssemblyPart>().Any(p => p.Assembly == assembly)) manager.ApplicationParts.Add(new AssemblyPart(assembly));
        });
        web.Services.TryAddScoped<MvcContentRouteTransformer>();
        web.Services.TryAddEnumerable(ServiceDescriptor.Scoped<IObjectViews, RazorObjectViews>());
        return web;
    }

    /// <summary>Renders <see cref="RazorPageTarget"/>s. Adds Razor Pages.</summary>
    public static T AddRazorPagesRendering<T>(this T web) where T : RelatudeWebBuilder {
        web.AddRendering();
        web.Services.AddRazorPages();
        web.Services.TryAddScoped<PageContentRouteTransformer>();
        web.Services.TryAddEnumerable(ServiceDescriptor.Scoped<IObjectViews, RazorObjectViews>());
        return web;
    }
}

public static class RelatudeWebEndpointExtensions {
    /// <summary>
    /// Maps the store's URLs: pages to the adapters that were added, and one endpoint for stored files and
    /// <see cref="ResultTarget"/>s; and the video player's script and data (<see cref="VideoPlayer"/>). The routes are catch-alls, so the host's explicit routes win. Content with
    /// nothing to render it falls through to MapFallback or a 404.
    /// </summary>
    public static IEndpointRouteBuilder MapRelatudeWeb(this IEndpointRouteBuilder endpoints, string pattern = "{**url}") {
        var registered = endpoints.ServiceProvider.GetRequiredService<IServiceProviderIsService>();
        if (!registered.IsService(typeof(ContentResolver))) {
            throw new InvalidOperationException("Content routing is not added. Call AddRelatudeWeb() first.");
        }
        if (registered.IsService(typeof(MvcContentRouteTransformer))) endpoints.MapDynamicControllerRoute<MvcContentRouteTransformer>(pattern);
        if (registered.IsService(typeof(PageContentRouteTransformer))) endpoints.MapDynamicPageRoute<PageContentRouteTransformer>(pattern);
        VideoPlayer.Map(endpoints);
        endpoints.Map(pattern, ContentEndpointMatcherPolicy.ExecuteAsync)
            .WithMetadata(new ContentEndpointMetadata())
            .WithDisplayName("Relatude content");
        return endpoints;
    }
}
