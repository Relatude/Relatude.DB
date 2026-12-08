using Relatude.DB.CodeGeneration;
using Relatude.DB.IO;
using System.Reflection;

namespace Relatude.DB.Datamodels;

/// <summary>
/// Loads a configured datamodel source into a datamodel: registers the source metadata on the
/// model, tags everything the source adds with its id, and (for file-based sources) with the file
/// each type came from. Shared by the server and the CLI.
///
/// A source that turns out to hold no model types - an empty namespace, a folder without files, a
/// folder that is not there yet - is loaded as an empty source rather than treated as an error: it
/// is registered on the model and can be written to, which is how the data model editor adds the
/// first type to a source that has just been configured. It leaves a line in
/// <see cref="Datamodel.SourceNotices"/> so the same situation, when it is a typo instead, is still
/// reported. What cannot be recovered from - an assembly that will not load, a type name that does
/// not resolve, JSON that is invalid, C# that does not compile - still throws.
/// </summary>
public static class DatamodelSourceLoader {
    /// <summary>
    /// The folder, relative to the application's folder, that the model files of a runtime types source with no
    /// <see cref="DatamodelSource.Filepath"/> go into: one subfolder per source, named after it
    /// (<see cref="DefaultPath"/>). It sits in the default database's folder, beside datamodels/ where the
    /// editor keeps its drafts and history.
    /// </summary>
    public const string DefaultRuntimeTypesFolder = InstallationFolders.Data + "/" + FileKeyUtility.ModelSourcesFolderName;
    /// <summary>Where runtime types sources without a Filepath read from before October 2026, named in the
    /// note an empty source leaves when that folder is still there.</summary>
    const string legacyJsonFolder = "Models/Json";
    public const string DefaultCSharpFolder = "Models/CSharp";
    /// <param name="dm">The datamodel the source is combined into.</param>
    /// <param name="source">The source to load.</param>
    /// <param name="rootFolder">The folder relative file paths resolve against — the application's folder (the root data folder).</param>
    /// <param name="resolveIO">Resolves an IO provider by id, only needed for legacy JsonFile sources using FileIO.</param>
    public static void Load(Datamodel dm, DatamodelSource source, string rootFolder, Func<Guid, IIOProvider?>? resolveIO = null) {
        register(dm, source, () => {
            switch (source.Type) {
                case DatamodelSourceType.CompiledTypes:
                    loadAssemblySource(dm, source);
                    stampSourceCodeFiles(dm, source, rootFolder);
                    break;
                case DatamodelSourceType.RuntimeTypes:
                    loadJsonSource(dm, source, rootFolder, resolveIO);
                    break;
                default:
                    throw new NotSupportedException("Unknown datamodel source type: " + source.Type);
            }
        });
    }
    /// <summary>
    /// Loads model types by compiling the C# files of a folder in memory, registering them the way
    /// <see cref="Load"/> registers a configured source. C# files are not a configurable source kind:
    /// this is here for the datamodel editor's dry run, which proves the code it is about to write into
    /// a compiled source compiles, and reads back what it says, without the application being rebuilt.
    /// The source names the file or folder in <see cref="DatamodelSource.Filepath"/> and may narrow what
    /// is taken from it with <see cref="DatamodelSource.Namespace"/>.
    /// </summary>
    public static void LoadCSharpFiles(Datamodel dm, DatamodelSource source, string rootFolder) {
        register(dm, source, () => loadCSharpSource(dm, source, rootFolder));
    }
    // what every kind of load has in common: the checks, the source on the model, and the source id
    // everything added while it loads is tagged with
    static void register(Datamodel dm, DatamodelSource source, Action load) {
        // a turned off source is not a source at all: it is not registered either, so nothing on the
        // model claims to come from it
        if (!source.Enabled) return;
        if (source.Id == Guid.Empty) throw new Exception("The datamodel source has no Id. Every datamodel source must have a unique id. ");
        if (source.Type == DatamodelSourceType.Code) throw new Exception(
            "The datamodel source type Code is reserved for model types added directly from code at startup and cannot be configured as a source. ");
        if (dm.Sources.Any(s => s.Id == source.Id)) throw new Exception(
            "Two datamodel sources have the same id " + source.Id + ". Every datamodel source must have a unique id. ");
        dm.Sources.Add(source);
        dm.CurrentSourceId = source.Id;
        try {
            load();
        } finally {
            // anything added outside a configured source (e.g. the OnDatamodelInit event) is tagged as code:
            dm.CurrentSourceId = DatamodelSource.CodeSourceId;
        }
    }
    /// <summary>Records why a source came out empty. Not an error - see the class summary.</summary>
    static void note(Datamodel dm, DatamodelSource source, string message) {
        var name = string.IsNullOrEmpty(source.Name) ? source.Id.ToString() : source.Name;
        dm.SourceNotices.Add("The datamodel source \"" + name + "\" adds no types: " + message);
    }
    /// <summary>
    /// The assembly a <see cref="DatamodelSourceType.CompiledTypes"/> source reads: the one named by
    /// <see cref="DatamodelSource.Reference"/>, or the entry assembly - the current project - when that is
    /// null or empty. Throws, with the fix in the message, when it cannot be loaded.
    /// </summary>
    public static Assembly ResolveAssembly(string? reference) {
        if (string.IsNullOrEmpty(reference)) {
            return Assembly.GetEntryAssembly()
                ?? throw new Exception("No assembly reference is set and there is no entry assembly. Set Reference to the assembly name containing the model types. ");
        }
        try {
            return Assembly.Load(reference);
        } catch (Exception ex) {
            throw new Exception("The assembly \"" + reference + "\" could not be loaded: " + ex.Message
                + " Check that the name is spelled correctly (without the .dll extension) and that the assembly is referenced by, or copied to, the application. ", ex);
        }
    }
    static void loadAssemblySource(Datamodel dm, DatamodelSource source) {
        var assembly = ResolveAssembly(source.Reference);
        if (string.IsNullOrEmpty(source.Namespace)) throw new Exception(
            "The datamodel source has no Namespace. Set Namespace to the namespace containing the model types in " + assembly.GetName().Name + ". ");
        var typesBefore = dm.NodeTypes.Count + dm.Relations.Count;
        dm.AddAssembly(assembly, source.Namespace, DatamodelSource.AutoDeduceRelations);
        if (dm.NodeTypes.Count + dm.Relations.Count == typesBefore) {
            string[] available;
            try {
                available = assembly.GetTypes().Select(t => t.Namespace).Where(n => !string.IsNullOrEmpty(n)).Distinct().OrderBy(n => n).ToArray()!;
            } catch { available = []; }
            note(dm, source, "no model types were found in the namespace \"" + source.Namespace + "\" of the assembly " + assembly.GetName().Name
                + " (or all of them were already added by an earlier datamodel source), so it is loaded as an empty source. "
                + "Check the namespace for typos if it was meant to hold types. "
                + (available.Length == 0 ? "" : "Namespaces in the assembly: " + string.Join(", ", available.Take(20)) + (available.Length > 20 ? ", ..." : "") + ". "));
        }
    }
    // A compiled source whose C# folder is known gets the declaring file stamped on its types, the
    // way file based sources do, so the datamodel editor knows where to write a changed type. Syntax
    // only, and never a reason for the open to fail: a folder that is missing or unreadable simply
    // leaves the file names empty, and the editor reports that when it is asked to write.
    static void stampSourceCodeFiles(Datamodel dm, DatamodelSource source, string rootFolder) {
        var folder = ResolveSourceCodeFolder(source, rootFolder);
        if (folder == null || !Directory.Exists(folder)) return;
        Dictionary<string, string> fileByType;
        try { fileByType = ModelSourceFiles.MapTypesToFiles(folder); } catch { return; }
        foreach (var nt in dm.NodeTypes.Values) {
            if (nt.DatamodelSourceId == source.Id && fileByType.TryGetValue(nt.FullName, out var file))
                nt.DatamodelSourceFilename = Path.GetRelativePath(folder, file);
        }
        foreach (var r in dm.Relations.Values) {
            if (r.DatamodelSourceId == source.Id && fileByType.TryGetValue(r.FullName(), out var file))
                r.DatamodelSourceFilename = Path.GetRelativePath(folder, file);
        }
    }
    /// <summary>
    /// The folder holding the C# files a compiled source is built from (<see cref="DatamodelSource.SourceCodePath"/>
    /// resolved against the application's folder), or null when the source does not name one.
    /// </summary>
    public static string? ResolveSourceCodeFolder(DatamodelSource source, string rootFolder) {
        if (string.IsNullOrEmpty(source.SourceCodePath)) return null;
        var path = source.SourceCodePath;
        if (!Path.IsPathRooted(path)) path = Path.GetFullPath(InstallationFolders.PathIn(rootFolder, path));
        return path;
    }
    static void loadJsonSource(Datamodel dm, DatamodelSource source, string rootFolder, Func<Guid, IIOProvider?>? resolveIO) {
        if (source.FileIO != null) { // legacy variant reading through an IO provider
            var io = resolveIO?.Invoke(source.FileIO.Value);
            if (io == null) throw new Exception("No IO provider with id " + source.FileIO.Value + " is configured. ");
            if (string.IsNullOrEmpty(source.Reference)) throw new Exception("The datamodel source has no Reference. Set Reference to the file name of the JSON datamodel. ");
            var key = source.Reference.SplitKey();
            if (!io.ExistsAndIsNotEmpty(key)) { // not written yet: an empty source, the same as a folder without files
                note(dm, source, "the provider holds no file \"" + source.Reference + "\" yet, so it is loaded as an empty source. ");
                return;
            }
            dm.AddDatamodel(deserialize(io.ReadAllTextUTF8(key), source.Reference), source.Id, source.Reference);
            return;
        }
        var (files, baseFolder, emptyReason) = ResolveFiles(ResolveFilePath(source, rootFolder), DefaultPath(source), "*.json");
        if (emptyReason != null) {
            // the default folder moved: a source configured without a path may still have its files in the old one
            if (string.IsNullOrEmpty(source.Filepath) && Directory.Exists(Path.Combine(rootFolder, legacyJsonFolder))) emptyReason +=
                "Until October 2026 a source without a Filepath read from \"" + legacyJsonFolder + "\", which exists: set Filepath to \""
                + legacyJsonFolder + "\" to go on reading from there, or move its files into \"" + DefaultPath(source) + "\". ";
            note(dm, source, emptyReason);
            return;
        }
        var typesBefore = dm.NodeTypes.Count + dm.Relations.Count;
        foreach (var file in files) {
            var imported = deserialize(File.ReadAllText(file), file);
            registerAssembliesOfBackingClrTypes(dm, imported);
            dm.AddDatamodel(imported, source.Id, Path.GetRelativePath(baseFolder, file));
        }
        if (dm.NodeTypes.Count + dm.Relations.Count == typesBefore) note(dm, source,
            "the file" + (files.Count == 1 ? "" : "s") + " " + string.Join(", ", files.Select(Path.GetFileName))
            + " define no types, so it is loaded as an empty source. ");
    }
    // A JSON file only defines the model; a node type the application has a plain class for (no
    // attributes needed) is mapped onto that class, so the mapper must compile against its assembly.
    // Reflection sources record their assemblies as they add types - for JSON types they are found
    // here. A type with no class gets one generated when the store opens (RuntimeTypeGen).
    static void registerAssembliesOfBackingClrTypes(Datamodel dm, Datamodel imported) {
        foreach (var nt in imported.NodeTypes.Values) {
            if (nt.Id == NodeConstants.BaseNodeTypeId) continue;
            var clr = FindBackingClrType(nt.FullName);
            if (clr != null) dm.Assemblies.Add(clr.Assembly);
        }
    }
    /// <summary>
    /// The application's own class for a type of a runtime types source: a class with the type's full name in
    /// an assembly loaded from a file, or null. Assemblies loaded from memory are left out, and with them the
    /// mapper assemblies, which hold the classes a store generated for types without one - those must never
    /// pass for the application's class.
    /// </summary>
    public static Type? FindBackingClrType(string fullName) {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies()) {
            if (assembly.IsDynamic || assembly.Location.Length == 0) continue;
            Type? clr = null;
            try { clr = assembly.GetType(fullName, throwOnError: false); } catch { }
            if (clr != null) return clr;
        }
        return null;
    }
    static Datamodel deserialize(string json, string file) {
        try {
            return DatamodelJson.Deserialize(json);
        } catch (System.Text.Json.JsonException ex) {
            throw new Exception("The datamodel file \"" + file + "\" contains invalid JSON or an invalid datamodel: " + ex.Message, ex);
        }
    }
    // Compiles the source's C# files into one assembly and takes its model types. Only reached through
    // LoadCSharpFiles: see there for why compiling model code at open is no longer a source kind.
    static void loadCSharpSource(Datamodel dm, DatamodelSource source, string rootFolder) {
        var (files, baseFolder, emptyReason) = ResolveFiles(ResolveFilePath(source, rootFolder, DefaultCSharpFolder), DefaultCSharpFolder, "*.cs");
        if (emptyReason != null) {
            note(dm, source, emptyReason);
            return; // nothing to compile: an empty source, ready for the editor to write the first type into
        }
        var compiled = ModelCodeCompiler.CompileAndLoad(files, "RelatudeModel");
        dm.AssemblyImages[compiled.Assembly.GetName().Name!] = compiled.Image;
        var typesBefore = dm.NodeTypes.Count + dm.Relations.Count;
        if (!string.IsNullOrEmpty(source.Namespace)) {
            dm.AddAssembly(compiled.Assembly, source.Namespace, DatamodelSource.AutoDeduceRelations);
        } else {
            foreach (var type in compiled.Assembly.GetTypes()) {
                if (type.Name.StartsWith('<')) continue; // compiler generated
                if (type.IsAbstract && type.IsSealed) continue; // static classes
                if (type.IsEnum || type.IsNested) continue;
                dm.Add(type, true, DatamodelSource.AutoDeduceRelations);
            }
        }
        if (dm.NodeTypes.Count + dm.Relations.Count == typesBefore) note(dm, source,
            "no model types were found in the compiled source file" + (files.Count == 1 ? "" : "s") + " "
            + string.Join(", ", files.Select(Path.GetFileName))
            + (string.IsNullOrEmpty(source.Namespace) ? "" : " in the namespace \"" + source.Namespace + "\"")
            + ", so it is loaded as an empty source. ");
        // several files compile as one assembly, so the file each type came from is stamped afterwards:
        foreach (var nt in dm.NodeTypes.Values) {
            if (nt.DatamodelSourceId == source.Id && compiled.FileByTypeFullName.TryGetValue(nt.FullName, out var file))
                nt.DatamodelSourceFilename = Path.GetRelativePath(baseFolder, file);
        }
        foreach (var r in dm.Relations.Values) {
            if (r.DatamodelSourceId == source.Id && compiled.FileByTypeFullName.TryGetValue(r.FullName(), out var file))
                r.DatamodelSourceFilename = Path.GetRelativePath(baseFolder, file);
        }
    }
    /// <summary>
    /// The files at a resolved source path (<see cref="ResolveFilePath(DatamodelSource, string)"/>),
    /// which may name a file or a folder (all matching files, recursively). Also returns the folder
    /// filenames are stored relative to, and - when there is nothing to read - why, since that is a
    /// note rather than an error: the folder of a source that has just been added does not exist
    /// until its first type is written into it. <paramref name="defaultPath"/> is what an empty
    /// Filepath stands for, named in that note.
    /// </summary>
    public static (List<string> files, string baseFolder, string? emptyReason) ResolveFiles(string path, string defaultPath, string pattern) {
        if (File.Exists(path)) return ([path], Path.GetDirectoryName(path)!, null);
        if (Directory.Exists(path)) {
            var files = Directory.GetFiles(path, pattern, SearchOption.AllDirectories)
                .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                         && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
            return (files, path, files.Count == 0 ? "the folder \"" + path + "\" holds no " + pattern + " files, so it is loaded as an empty source. " : null);
        }
        // the path is not there: a folder unless it names a file
        var baseFolder = Path.HasExtension(path) ? Path.GetDirectoryName(path)! : path;
        return ([], baseFolder, "the path \"" + path + "\" does not exist, so it is loaded as an empty source. "
            + "Set Filepath to a " + pattern + " file or a folder holding such files if that is not intended "
            + "(relative paths resolve against the application's folder; when Filepath is empty, \"" + defaultPath + "\" is used). ");
    }
    /// <summary>
    /// The absolute file or folder path a runtime types source reads from, whether or not it exists yet:
    /// Filepath, else <see cref="DefaultPath"/>, resolved against the application's folder.
    /// </summary>
    public static string ResolveFilePath(DatamodelSource source, string rootFolder) => ResolveFilePath(source, rootFolder, DefaultFolder(source));
    /// <summary>
    /// The absolute file or folder path a file based source reads from, whether or not it exists yet:
    /// Filepath, else the default folder combined with Reference, else the default folder, resolved
    /// against the application's folder. The default folder is <see cref="DefaultFolder"/> for a runtime
    /// source and <see cref="DefaultCSharpFolder"/> for the editor's dry run over C# files.
    /// </summary>
    public static string ResolveFilePath(DatamodelSource source, string rootFolder, string defaultFolder) {
        var path = !string.IsNullOrEmpty(source.Filepath) ? source.Filepath
            : !string.IsNullOrEmpty(source.Reference) ? Path.Combine(defaultFolder, source.Reference)
            : defaultFolder;
        if (!Path.IsPathRooted(path)) path = Path.GetFullPath(InstallationFolders.PathIn(rootFolder, path));
        return path;
    }
    /// <summary>
    /// The folder a runtime types source with no Filepath reads from, relative to the application's folder:
    /// Relatude.Data/modelsources/{name} (<see cref="DefaultRuntimeTypesFolder"/>, <see cref="FolderNameOf"/>).
    /// It follows the name, so a source renamed without a Filepath would look for its files in a folder
    /// of the new name; the data model editor and the settings page write the old folder into the
    /// source's Filepath when they rename one.
    /// </summary>
    public static string DefaultFolder(DatamodelSource source) => DefaultRuntimeTypesFolder + "/" + FolderNameOf(source);
    /// <summary>
    /// What a runtime types source with no Filepath reads, relative to the application's folder: its
    /// <see cref="DefaultFolder"/>, or the file <see cref="DatamodelSource.Reference"/> names in it.
    /// </summary>
    public static string DefaultPath(DatamodelSource source) =>
        string.IsNullOrEmpty(source.Reference) ? DefaultFolder(source) : DefaultFolder(source) + "/" + source.Reference;
    /// <summary>
    /// The name of a source's own folder below <see cref="DefaultRuntimeTypesFolder"/>: the source's name,
    /// with what no file system takes in a name (path separators, &lt; &gt; : " | ? * and control
    /// characters) made '_' and the trailing dots and spaces Windows would drop left off - the same on
    /// every system, so one settings file names one folder wherever it runs. A name that leaves nothing,
    /// or nothing but dots, gives the source id instead, and a name Windows reserves (CON, NUL, COM1...)
    /// gets a '_' in front.
    /// </summary>
    public static string FolderNameOf(DatamodelSource source) {
        var name = new string((source.Name ?? "").Trim().Select(c => c < ' ' || "<>:\"/\\|?*".Contains(c) ? '_' : c).ToArray()).TrimEnd('.', ' ');
        if (name.Trim('.').Length == 0) return source.Id.ToString();
        if (reservedNames.Contains(name.Split('.')[0].TrimEnd(' '))) name = "_" + name;
        return name;
    }
    static readonly HashSet<string> reservedNames = new(StringComparer.OrdinalIgnoreCase) {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };
}
