using System.Text;
using System.Text.Json;

namespace Relatude.DB.NodeServer.Settings;

/// <summary>
/// Whether a settings file has comments somebody wrote. Saving a change to the project rewrites the file
/// without them, so the admin UI asks first - but not about the lines the server puts at the top itself.
/// </summary>
static class SettingsComments {
    /// <param name="ownHeaders">How the first line the server writes at the top begins, for the files that have one.</param>
    public static bool Any(string? text, params string[] ownHeaders) {
        if (string.IsNullOrWhiteSpace(text)) return false;
        try {
            var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(text.TrimStart('\uFEFF')), new JsonReaderOptions { CommentHandling = JsonCommentHandling.Allow, AllowTrailingCommas = true });
            var start = text.TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
            var inOwnHeader = ownHeaders.Any(h => start.StartsWith(h, StringComparison.Ordinal));
            while (reader.Read()) {
                if (reader.TokenType != JsonTokenType.Comment) inOwnHeader = false;
                else if (!inOwnHeader) return true;
            }
            return false;
        } catch (JsonException) {
            return false; // no file to rewrite: the move says what is wrong with it
        }
    }
    public static bool AnyIn(string? path, params string[] ownHeaders) {
        try {
            return path != null && File.Exists(path) && Any(File.ReadAllText(path), ownHeaders);
        } catch (Exception error) when (error is IOException or UnauthorizedAccessException) {
            return false;
        }
    }
}
