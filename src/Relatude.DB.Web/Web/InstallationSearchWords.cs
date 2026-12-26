using Relatude.DB.Common;
using Relatude.DB.Nodes;
using Relatude.DB.NodeServer;
using Relatude.DB.Voice;
using Relatude.DB.Web.Models;

namespace Relatude.DB.Web;

/// <summary>
/// The stop words and word replacements of searches, as the installation node says them
/// (<see cref="IInstallation.SearchStopWords"/>, <see cref="IInstallation.SearchReplacements"/>). The database keeps
/// the ones in force with its indexes (<see cref="SearchWords"/>); they are set from the node when it is written and
/// when the database opens.
/// </summary>
public static class InstallationSearchWords {
    /// <summary>The stop words of an installation that has said none: a few of English and Norwegian.</summary>
    public const string DefaultStopWords =
        "en: the, and, of, to, in, for, with, an, that, this, was\n" +
        "nb: og, er, det, en, et, på, av, til, som, for, med, den, de, om, har, eller, ikke";

    /// <summary>
    /// The installation node, read as an administrator: null when there is none. A database should hold one; of
    /// several it is the same one every time (the lowest id), so what is saved is what is read.
    /// </summary>
    public static IInstallation? Node(NodeStore db) {
        if (!db.Datastore.Datamodel.NodeTypesByFullName.ContainsKey(typeof(IInstallation).FullName!)) return null;
        return db.Context.Admin().CultureFallbacks().Create().Query<IInstallation>().Execute().OrderBy(i => i.Id).FirstOrDefault();
    }

    /// <summary>The words the installation says; the defaults with no installation node, null for a datamodel without one.</summary>
    public static SearchWords? Read(NodeStore db) {
        if (!db.Datastore.Datamodel.NodeTypesByFullName.ContainsKey(typeof(IInstallation).FullName!)) return null;
        var installation = Node(db);
        return installation == null ? SearchWords.Parse(DefaultStopWords, null) : SearchWords.Parse(installation.SearchStopWords, installation.SearchReplacements);
    }

    /// <summary>
    /// Sets the database's search words to the installation's where they differ. Null for a datamodel without an
    /// installation, or a store that keeps no search words.
    /// </summary>
    public static SearchWordsState? Apply(NodeStore db) {
        if (Read(db) is not { } words) return null;
        try {
            var now = db.Datastore.GetSearchWords();
            return now.Words != null && now.Words.SameAs(words) ? now : db.Datastore.SetSearchWords(words);
        } catch (NotSupportedException) {
            return null;
        }
    }
}

/// <summary>How a voice says words, as the installation node has them (<see cref="IInstallation.Pronunciations"/>): given to the database when it is written and when the database opens.</summary>
public static class InstallationPronunciations {
    public static Pronunciation[] Read(NodeStore db) => Pronunciations.Parse(InstallationSearchWords.Node(db)?.Pronunciations);

    public static void Apply(NodeStore db) {
        if (db.Services.HasVoice) db.Services.VoicePronunciations = Read(db);
    }
}

/// <summary>Has every database with an installation search, and speak, by its words from the open on.</summary>
internal sealed class SearchWordsOpenHandler : IStoreOpenHandler {
    public Task OpenedAsync(NodeStore store) {
        InstallationSearchWords.Apply(store);
        InstallationPronunciations.Apply(store);
        return Task.CompletedTask;
    }
}
