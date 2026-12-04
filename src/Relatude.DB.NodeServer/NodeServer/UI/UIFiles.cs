using Microsoft.Net.Http.Headers;

namespace Relatude.DB.NodeServer.UI;

static class UIFiles {
    /// <summary>A file as the admin UI shows or downloads it, ranges answered so a video can be played and sought in.</summary>
    public static IResult Serve(HttpContext http, Stream? stream, string? fileName, bool attachment, string? contentType, bool cached) {
        http.Response.GetTypedHeaders().CacheControl = cached ? new() { Public = true, MaxAge = TimeSpan.FromDays(30) } : new() { NoCache = true };
        if (fileName != null) {
            http.Response.Headers.ContentDisposition = new ContentDispositionHeaderValue(attachment ? "attachment" : "inline") {
                FileName = new string([.. fileName.Where(c => c <= 127)]), // for browsers that do not read FileNameStar
                FileNameStar = fileName,
            }.ToString();
        }
        if (stream == null) return Results.Empty;
        return Results.Stream(stream, contentType, enableRangeProcessing: true);
    }
}
