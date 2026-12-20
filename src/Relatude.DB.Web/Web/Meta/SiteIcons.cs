using System.Text.Json.Nodes;
using Relatude.DB.Common;
using Relatude.DB.FileConversion;
using Relatude.DB.Web.Models;

namespace Relatude.DB.Web;

/// <summary>
/// A site's icons and manifest, from its settings' <see cref="ISiteMeta.Icon"/>: /icon.svg (for an SVG), the PNG sizes
/// browsers and phones ask for (180, 192, 512, and /favicon.ico, answered as a 32 pixel PNG) made by the store's
/// conversions of the icon, or of <see cref="ISiteMeta.IconPng"/> when the icon is an SVG, and /manifest.webmanifest.
/// The head links them with the icon's hash, so a new icon is a new address.
/// </summary>
public static class SiteIcons {
    public static readonly HashSet<string> Paths = ["/favicon.ico", "/icon.svg", "/apple-touch-icon.png", "/icon-192.png", "/icon-512.png", "/manifest.webmanifest"];

    static int? sizeOf(string path) => path switch {
        "/favicon.ico" => 32,
        "/apple-touch-icon.png" => 180,
        "/icon-192.png" => 192,
        "/icon-512.png" => 512,
        _ => null,
    };

    static bool isSvg(FileValue? f) => f is { IsEmpty: false } && f.Format == FileFormat.Svg;

    /// <summary>The picture the PNG sizes are made of: the icon when it is no SVG, else the PNG made of it; null for none.</summary>
    public static FileValue? RasterOf(ISiteMeta s) =>
        s.Icon is { IsEmpty: false } icon && !isSvg(icon) && icon.FileType == FileType.Image ? icon
        : s.IconPng is { IsEmpty: false } png && png.FileType == FileType.Image ? png : null;

    static string version(FileValue f) => "?v=" + (f.Hash.Length >= 8 ? f.Hash[..8] : f.Hash);

    /// <summary>The icon links a page's head gets; none when the site has no icon.</summary>
    public static List<HeadIcon> LinksOf(ISiteMeta s) {
        var links = new List<HeadIcon>();
        var raster = RasterOf(s);
        if (raster != null) links.Add(new("icon", "/favicon.ico" + version(raster), "image/png", "32x32"));
        if (isSvg(s.Icon)) links.Add(new("icon", "/icon.svg" + version(s.Icon), "image/svg+xml"));
        if (raster != null) links.Add(new("apple-touch-icon", "/apple-touch-icon.png" + version(raster), "image/png", "180x180"));
        return links;
    }

    /// <summary>The site's manifest: its name, short name, start address, colours and the two icons.</summary>
    public static string Manifest(ISiteMeta s, string? siteName) {
        var manifest = new JsonObject {
            ["name"] = siteName ?? "",
            ["short_name"] = string.IsNullOrWhiteSpace(s.ShortName) ? siteName ?? "" : s.ShortName.Trim(),
            ["start_url"] = "/",
            ["display"] = "browser",
        };
        if (!string.IsNullOrWhiteSpace(s.ThemeColor)) {
            manifest["theme_color"] = s.ThemeColor.Trim();
            manifest["background_color"] = s.ThemeColor.Trim();
        }
        if (RasterOf(s) is { } raster) {
            manifest["icons"] = new JsonArray(
                new JsonObject { ["src"] = "/icon-192.png" + version(raster), ["sizes"] = "192x192", ["type"] = "image/png" },
                new JsonObject { ["src"] = "/icon-512.png" + version(raster), ["sizes"] = "512x512", ["type"] = "image/png" });
        }
        return manifest.ToJsonString(new() { WriteIndented = true });
    }

    /// <summary>The answer to an icon's or the manifest's address; null when the site has nothing for it.</summary>
    public static async Task<IResult?> AnswerAsync(HttpContext http, IndexVerdict verdict, SiteMeta meta, string path) {
        var s = verdict.Settings;
        var db = meta.Store;
        if (path == "/manifest.webmanifest") {
            var name = verdict.Site != Guid.Empty && db.TryGet<ISite>(verdict.Site, out var site) ? site.Name : null;
            return SiteMetaFiles.Text(http, Manifest(s, name), "application/manifest+json; charset=utf-8");
        }
        if (path == "/icon.svg") {
            if (!isSvg(s.Icon) || s.Icon.PropertyPath is not { } svgPath) return null;
            var svg = await db.Datastore.GetFileStream(svgPath, db.QueryContext);
            return await serve(http, svg, "icon.svg", "image/svg+xml", true);
        }
        if (sizeOf(path) is not { } size || RasterOf(s) is not { PropertyPath: { } rasterPath }) return null;
        var adjustment = new FileAdjustmentImage { Width = size, Height = size, CropMode = ImageCropMode.Fit, RequestedFormat = FileFormat.Png };
        var made = await db.Datastore.GetFileStreamAndStateForUrl(rasterPath, adjustment, -1, db.QueryContext, firstInQueue: true);
        return await serve(http, made.Stream, Path.GetFileName(path), "image/png", made.IsReady);
    }

    static Task<IResult> serve(HttpContext http, Stream stream, string name, string contentType, bool cacheable) =>
        FileHandler.HandleFileAsync(http, stream, name, null, contentType, cacheable);
}
