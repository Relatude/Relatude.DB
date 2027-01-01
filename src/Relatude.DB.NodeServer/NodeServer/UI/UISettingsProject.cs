using Relatude.DB.NodeServer.Settings;
using System.Text.Json.Nodes;

namespace Relatude.DB.NodeServer.UI;

/// <summary>
/// What a settings page needs to take a change made here to the project, or back: the entry of the overrides
/// file a setting is in, which can hold more than the setting, and a save that puts what it can straight
/// into the project's file.
/// </summary>
sealed partial class UISettings {

    /// <summary>
    /// The entry of the overrides file a setting is in. Path is the entry's own, which the move and discard commands
    /// take. Wider: it holds more than the setting, as an object the project lacks is saved whole, and so
    /// is a list element added here. Stays says why one press does not save it to the project: "secret",
    /// "configured" (the configuration section decides it) or "usual" (<see cref="SettingDefinition.StaysHere"/>);
    /// null when it does. UndoBlocked says why it cannot be undone.
    /// </summary>
    internal sealed record EntryView(string Path, string Label, bool Wider, bool Added, string? Stays, string? UndoBlocked);

    /// <summary>What a save put in the project's file, and what it left on this installation. Null when the
    /// overrides file is turned off, as everything is then in the project's file.</summary>
    sealed record SavedEntries(string File, EntryView[] Moved, EntryView[] Here);

    /// <summary>The entries a database's settings at these paths are in, for a page that edits some of them itself: the scheduler.</summary>
    internal EntryView[] EntriesOf(Guid storeId, string[] paths) {
        if (paths.Length == 0 || _server.OverridesFile is not { } file) return [];
        var context = new LookupContext(SettingsOverridesFile.ToJson(_server.Settings), file);
        return [.. paths.Select(p => entryView(SettingsOverlay.OverridePath(storeId, p), context)).OfType<EntryView>()];
    }

    EntryView? entryView(string fullPath, LookupContext context) {
        var entry = context.File?.EntryHolding(fullPath);
        if (entry == null) return null;
        // the fields of a database added here are all in one entry, which is looked through for secrets once
        if (!context.Entries.TryGetValue(entry.Path, out var view)) {
            var info = describePath(entry.Path, context);
            var (moveBlocked, discardBlocked) = settingsBlocks(entry, info);
            view = makeEntryView(entry, info.Label, moveBlocked, discardBlocked, info.StaysHere, path => describePath(path, context).Definition);
            context.Entries[entry.Path] = view;
        }
        return view with { Wider = !samePath(entry.Path, fullPath) };
    }

    EntryView? customEntryView(CustomSettingsSet set, string path, object? root) {
        var entry = set.HasDataFile ? set.EntryHolding(path) : null;
        if (entry == null) return null;
        var (moveBlocked, discardBlocked) = customBlocks(set, entry.Path);
        return makeEntryView(entry, describeCustomPath(set, entry.Path, root).Label, moveBlocked, discardBlocked, customStaysHere(set, entry.Path), p => customDefinition(set, p))
            with { Wider = !samePath(entry.Path, path) };
    }

    static EntryView makeEntryView(SettingsPatch.Entry entry, string label, string? moveBlocked, string? discardBlocked, bool staysHere, Func<string, SettingDefinition?> definitionOf) {
        var stays = moveBlocked != null ? "configured"
            : definitionOf(entry.Path) is { Secret: true } or { Sensitive: true } || hasSecretIn(entry.Value, entry.Path, definitionOf) ? "secret"
            : staysHere ? "usual" : null;
        return new EntryView(entry.Path, label.Replace(wholeOfIt, ""), false, entry.Kind == SettingsPatch.EntryKind.Added, stays, discardBlocked);
    }

    const string wholeOfIt = " (all of it)";
    static bool samePath(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    static bool hasSecretIn(JsonNode? value, string path, Func<string, SettingDefinition?> definitionOf) => value switch {
        JsonObject obj => obj.Any(kv => hasSecretIn(kv.Value, path + "." + kv.Key, definitionOf)),
        JsonArray array => array.Any(item => hasSecretIn(item, SettingsPatch.idOf(item) is { } id ? path + "[" + id + "]" : path, definitionOf)),
        _ => hasValue(value) && definitionOf(path) is { Secret: true } or { Sensitive: true },
    };

    /// <summary>The value an entry gives a setting it holds, for a setting something else decides: what was saved
    /// here under the configuration's value.</summary>
    static JsonNode? valueIn(SettingsPatch.Entry? entry, string path) => entry == null ? null
        : samePath(entry.Path, path) ? entry.Value?.DeepClone()
        : SettingsPatch.Read(new JsonObject { ["_"] = entry.Value?.DeepClone() }, "_" + path[entry.Path.Length..])?.DeepClone();

    // ---- what a set of custom settings says of a path ----

    static SettingDefinition? customDefinition(CustomSettingsSet set, string path) {
        foreach (var group in set.Definition.Groups) {
            if (group.Settings.FirstOrDefault(d => samePath(d.Path, path)) is { } setting) return setting;
            if (group.List is not { } list || !path.StartsWith(list.Path + "[", StringComparison.OrdinalIgnoreCase)) continue;
            var close = path.IndexOf("].", StringComparison.Ordinal);
            if (close > 0) return list.Fields.FirstOrDefault(f => samePath(f.Path, path[(close + 2)..]));
        }
        return null;
    }

    static bool customStaysHere(CustomSettingsSet set, string path)
        => customDefinition(set, path)?.StaysHere == true
            || (set.Definition.StaysHere ?? []).Any(p => SettingsPatch.IsAtOrBelow(path, p))
            || set.Definition.Groups.Any(g => g.List is { StaysHere: true } list && SettingsPatch.IsAtOrBelow(path, list.Path));

    // ---- after a save ----

    /// <summary>
    /// The entries the settings just saved are in and, with <paramref name="toProject"/>, those that can go moved
    /// into relatude.db.json. Called before a database is reopened, so it reads from the right file.
    /// A setting put back to what the project says is in no entry.
    /// </summary>
    SavedEntries? entriesAfterSave(IEnumerable<string> changed, Guid? containerId, bool toProject) {
        if (_server.OverridesFile is not { } file) return null;
        var context = new LookupContext(SettingsOverridesFile.ToJson(_server.Settings), file);
        EntryView[] entries = [.. changed.Select(p => entryView(SettingsOverlay.OverridePath(containerId, p), context)).OfType<EntryView>().DistinctBy(e => e.Path, StringComparer.OrdinalIgnoreCase)];
        return settle(entries, toProject, _server.SettingsFileDisplay, paths => _server.MoveOverridesIntoSettingsFile(paths));
    }

    SavedEntries? customEntriesAfterSave(CustomSettingsSet set, IEnumerable<string> changed, bool toProject) {
        if (!set.HasDataFile) return null;
        var root = set.Value;
        EntryView[] entries = [.. changed.Select(p => customEntryView(set, p, root)).OfType<EntryView>().DistinctBy(e => e.Path, StringComparer.OrdinalIgnoreCase)];
        return settle(entries, toProject, set.SettingsFileDisplay, paths => set.MoveIntoSettingsFile(paths));
    }

    static SavedEntries settle(EntryView[] entries, bool toProject, string file, Func<string[], string[]> move) {
        string[] paths = toProject ? [.. entries.Where(e => e.Stays == null).Select(e => e.Path)] : [];
        var moved = (paths.Length == 0 ? [] : move(paths)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return new SavedEntries(file, [.. entries.Where(e => moved.Contains(e.Path))], [.. entries.Where(e => !moved.Contains(e.Path))]);
    }
}
