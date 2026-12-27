using Microsoft.Extensions.DependencyInjection.Extensions;
using Relatude.DB.Web.Models;
using Relatude.DB.Web;
using Relatude.DB.Datamodels;
using Relatude.DB.NodeServer;

/// <summary>Returned by AddRelatudeWeb() for adding optional parts, such as content rendering by MVC or Razor Pages.</summary>
public class RelatudeWebBuilder(IServiceCollection services) {
    public IServiceCollection Services { get; } = services;

    /// <summary>
    /// The one instance of an options class in the service collection, added when it has none, so every setup call
    /// configures the same object and what runs outside DI, such as the store's plugins, sees what the services see.
    /// </summary>
    public static T Options<T>(IServiceCollection services) where T : class, new() {
        var options = services.Where(d => !d.IsKeyedService).Select(d => d.ImplementationInstance).OfType<T>().FirstOrDefault();
        if (options == null) services.AddSingleton(options = new T());
        return options;
    }
}

public static class RelatudeWebBuilderExtensions {
    /// <summary>
    /// Adds Relatude.DB and a site on it: the request as Relatude reads it (RelatudeRequest), content routing (pages and
    /// stored files, mapped by MapRelatudeWeb()), the video player (<see cref="VideoPlayer"/>) and the request timer (<c>?rdebug=timer</c>). Rendering systems are
    /// added on the returned builder. <paramref name="configure"/> sets how a request is read: who the visitor is, which
    /// culture, and what content the visitor may not read answers.
    /// </summary>
    public static RelatudeWebBuilder AddRelatudeWeb(this IHostApplicationBuilder builder, Action<RelatudeRequestOptions>? configure = null) {
        builder.AddRelatudeDB();
        var services = builder.Services;
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IStartupFilter, RequestTimerStartupFilter>()); // ?rdebug=timer
        RelatudeWebBuilder.Options<VideoPlayerSettings>(services);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IStartupFilter, VideoScriptStartupFilter>()); // the video player's script on pages with a player
        RelatudeWebBuilder.Options<SiteMetaOptions>(services);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IStartupFilter, SiteMetaStartupFilter>()); // noindex headers, head tags and the site's own HTML
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IStartupFilter, DynamicObjectStartupFilter>()); // the objects in texts, written as the page is
        // the sites as the URLs' roots, kept as they are written (SiteUrls.Manager)
        var web = new RelatudeWebBuilder(services).AddRendering();
        configure?.Invoke(RelatudeWebBuilder.Options<RelatudeRequestOptions>(services));
        return web;
    }
}

public static class RelatudeWebObjectExtensions {
    /// <summary>
    /// Adds an object editors can put in a text (<see cref="IDynamicObject"/>). It is made for each request that writes
    /// one, so it may take the request's services. One with a key there is already takes its place.
    /// </summary>
    public static RelatudeWebBuilder AddDynamicObject<TObject>(this RelatudeWebBuilder web) where TObject : class, IDynamicObject {
        web.Services.AddDynamicObject<TObject>();
        return web;
    }

    /// <summary>Adds an object editors can put in a text (<see cref="IDynamicObject"/>).</summary>
    public static IServiceCollection AddDynamicObject<TObject>(this IServiceCollection services) where TObject : class, IDynamicObject {
        RelatudeWebBuilder.Options<DynamicObjectOptions>(services).Any = true;
        return services.AddScoped<IDynamicObject, TObject>();
    }

    /// <summary>Adds an object editors can put in a text, made by the function given.</summary>
    public static IServiceCollection AddDynamicObject(this IServiceCollection services, Func<IServiceProvider, IDynamicObject> make) {
        RelatudeWebBuilder.Options<DynamicObjectOptions>(services).Any = true;
        return services.AddScoped(make);
    }

    /// <summary>Sets how objects in texts are written: how long one may take, and whether pages are looked through for them.</summary>
    public static T ConfigureDynamicObjects<T>(this T web, Action<DynamicObjectOptions> configure) where T : RelatudeWebBuilder {
        configure(RelatudeWebBuilder.Options<DynamicObjectOptions>(web.Services));
        return web;
    }
}

public static class RelatudeWebVideoPlayerExtensions {
    /// <summary>Sets where the video player's script and data are served, the qualities it offers and whether its script is added to pages.</summary>
    public static T ConfigureVideoPlayer<T>(this T web, Action<VideoPlayerSettings> configure) where T : RelatudeWebBuilder {
        configure(RelatudeWebBuilder.Options<VideoPlayerSettings>(web.Services));
        return web;
    }
}

public static class RelatudeWebSiteMetaExtensions {
    /// <summary>
    /// Sets what the sites may have of Meta (<see cref="SiteMeta"/>): <c>o.Enabled = false</c> takes all of it out, and
    /// each part can be turned off for every site; <see cref="SiteMetaOptions.Indexable"/> has the last word on indexing.
    /// </summary>
    public static T ConfigureSiteMeta<T>(this T web, Action<SiteMetaOptions> configure) where T : RelatudeWebBuilder {
        configure(RelatudeWebBuilder.Options<SiteMetaOptions>(web.Services));
        return web;
    }
}

public static class RelatudeWebRedirectExtensions {
    /// <summary>Sets how the site redirects: whether it does, and whether a page whose address changes leaves a redirect behind.</summary>
    public static T ConfigureRedirects<T>(this T web, Action<RedirectOptions> configure) where T : RelatudeWebBuilder {
        configure(RelatudeWebBuilder.Options<RedirectOptions>(web.Services));
        return web;
    }
}

public static class RelatudeWebAppExtensions {
    /// <summary>Adds Relatude.DB's middleware to the application, for a site on it.</summary>
    public static IApplicationBuilder UseRelatudeWeb(this WebApplication app) {
        app.UseRelatudeDB();
        return app;
    }
}

public static class RelatudeWebDatamodelExtensions {
    /// <summary>
    /// Adds a site's base model to a datamodel: IItem, IPage, IReusableBlock, ISite with its domains (IDomain) and the installation (IInstallation), the page tree RTree, ITemplate and the
    /// template kinds, and the users and groups (IWebUser, IWebUserGroup), with Relatude.DB's own models they build on
    /// (Relatude.DB.Native.Models: IId, IName and IMeta, the collections ISite is one of, and the engine's users, groups
    /// and cultures).
    /// </summary>
    public static Datamodel AddWebModel(this Datamodel dm) {
        // the engine's models: IItem is an IId, IName and IMeta, and ISite an ISystemCollection, and a datamodel must
        // hold every base type of its types. Adding them again, as hosts do, is harmless
        dm.AddNamespace<Relatude.DB.Native.Models.ISystemUser>();
        dm.Add<IItem>();
        dm.Add<IPage>();
        dm.Add<EmbeddedFile>();
        dm.Add<IReusableBlock>();
        dm.Add<ISite>();
        dm.Add<IDomain>();
        dm.Add<RSitePrimaryDomain>();
        dm.Add<RSiteSecondaryDomains>();
        dm.Add<IInstallation>();
        dm.Add<IRedirect>();
        dm.Add<ISiteMeta>();
        dm.Add<RTree>();
        dm.Add<ITemplate>();
        dm.Add<IRazorViewTemplate>();
        dm.Add<IMvcControllerTemplate>();
        dm.Add<IRazorPageTemplate>();
        dm.Add<IWebUser>();
        dm.Add<IWebUserGroup>();
        return dm;
    }
}
