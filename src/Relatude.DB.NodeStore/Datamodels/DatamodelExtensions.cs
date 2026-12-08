using Relatude.DB.Common;
using System.Reflection;
using Relatude.DB.Nodes;
using Relatude.DB.Query;

namespace Relatude.DB.Datamodels;
// Extensions neede for building model from types and compiling model classes
public static class DatamodelExtensions {
    static bool excludeTypeAsNodeType(Type type) {
        if (type.IsAbstract && type.IsSealed) return true; // ignore static classes
        if (type.IsEnum) return true;
        return false;

    }
    public static void AddNamespace<T>(this Datamodel datamodel, bool autoDeduceRelations = false) {
        var assembly = typeof(T).Assembly;
        var namespaces = typeof(T).Namespace;
        if (namespaces == null) throw new Exception("The type " + typeof(T).FullName + " has no namespace, so it cannot be used to add a namespace of model types. "
            + "Move the model types into a namespace, or add them individually with Add<T>(). ");
        foreach (var type in assembly.GetTypes()) {
            if (excludeTypeAsNodeType(type)) continue;
            if (type.Namespace != namespaces) continue;
            datamodel.Add(type, true, autoDeduceRelations);
        }
    }
    /// <summary>
    /// Adds every model type of the assembly whose namespace matches <paramref name="nameSpace"/>: one
    /// namespace, or a pattern with <c>*</c> wildcards (see <see cref="DatamodelSource.NamespaceMatches"/>).
    /// </summary>
    public static void AddAssembly(this Datamodel datamodel, Assembly assembly, string nameSpace, bool autoDeduceRelations = false) {
        if (string.IsNullOrEmpty(nameSpace)) throw new Exception("A namespace is required when adding model types from the assembly " + assembly.GetName().Name
            + ". Specify the namespace that contains the model types. ");
        foreach (var type in assembly.GetTypes()) {
            if (excludeTypeAsNodeType(type)) continue;
            if (type.Name.StartsWith('<')) continue; // compiler generated
            if (!DatamodelSource.NamespaceMatches(nameSpace, type.Namespace)) continue;
            datamodel.Add(type, true, autoDeduceRelations);
        }
    }
    /// <summary>
    /// Whether a namespace is one models are taken from by convention: one with the parts <c>Relatude.Models</c> or
    /// <c>Models.Relatude</c> next to each other after at least one part of its own, as in <c>MySite.Relatude.Models</c>,
    /// <c>MySite.Relatude.Models.Blocks</c> and <c>MySite.Models.Relatude</c>.
    /// </summary>
    public static bool IsModelNamespace(string? nameSpace) {
        if (string.IsNullOrEmpty(nameSpace)) return false;
        var parts = nameSpace.Split('.');
        for (var i = 1; i < parts.Length - 1; i++) {
            if (parts[i] == "Relatude" && parts[i + 1] == "Models") return true;
            if (parts[i] == "Models" && parts[i + 1] == "Relatude") return true;
        }
        return false;
    }
    /// <summary>
    /// Adds every model type of the assembly that is in a namespace models are taken from by convention
    /// (<see cref="IsModelNamespace"/>), and answers how many types it looked at there. A server does this for the
    /// application's own assembly; call it for a class library that holds models.
    /// </summary>
    public static int AddModelsByConvention(this Datamodel datamodel, Assembly assembly, bool autoDeduceRelations = false) {
        var found = 0;
        foreach (var type in assembly.GetTypes()) {
            if (excludeTypeAsNodeType(type)) continue;
            if (type.Name.StartsWith('<')) continue; // compiler generated
            if (!IsModelNamespace(type.Namespace)) continue;
            datamodel.Add(type, true, autoDeduceRelations);
            found++;
        }
        return found;
    }
    public static void Add<T>(this Datamodel datamodel, bool includeAllReferencedModels = true, bool autoDeduceRelations = false) {
        datamodel.Add(typeof(T), includeAllReferencedModels, autoDeduceRelations);
    }
    public static void Add(this Datamodel datamodel, Type type, bool includeAllReferencedModels = true, bool autoDeduceRelations = false) {
        if (includeAllReferencedModels) foreach (var refType in getRefTypes(type)) datamodel.addType(refType, autoDeduceRelations);
        datamodel.addType(type, autoDeduceRelations);
    }
    static void addType(this Datamodel datamodel, Type t, bool autoDeduceRelations) {
        if (datamodel.HasInitialized()) throw new Exception("Cannot add the type " + t.FullName + " to the datamodel: the datamodel is already initialized. "
            + "All types must be added before the store is created. ");
        if (t.InheritsFromOrImplements<IRelationProperty>()) return; // skip
        if (t.GetCustomAttribute<ExcludeAttribute>() != null) return; // skip excluded types
        if (t.InheritsFromOrImplements<IRelation>()) {
            var r = BuildUtils.CreateRelationModelFromType(t);
            if (datamodel.Relations.ContainsKey(r.Id)) return;
            r.DatamodelSourceId = datamodel.CurrentSourceId;
            datamodel.Relations.Add(r.Id, r);
        } else {
            bool noZeroArgConstructor = t.GetConstructors().All(c => c.GetParameters().Length > 0);
            // an abstract class is a node type no node is of (NodeTypeModel.IsAbstract), so none is ever made of it
            if (!t.IsInterface && !t.IsAbstract && noZeroArgConstructor) {
                throw new Exception("The node type " + t.FullName + " must have a public parameterless constructor, "
                    + "so instances can be created when reading nodes from the store. ");
            }
            var c = BuildUtils.CreateNodeTypeModelFromType(t, autoDeduceRelations);
            if (datamodel.NodeTypes.TryGetValue(c.Id, out var c2)) {
                if (c.FullName == c2.FullName) return; // ignore, allow same class more than one time
                throw new Exception("The types " + c.FullName + " and " + c2.FullName + " have the same id " + c.Id + ". "
                    + "Node type ids must be unique - this usually comes from a copy-pasted Id in a [Node] attribute. Give one of them a new id. ");
            }
            c.DatamodelSourceId = datamodel.CurrentSourceId;
            datamodel.NodeTypes.Add(c.Id, c);
        }
        // remember Assembly Reference:
        datamodel.Assemblies.Add(t.Assembly);
    }
    static HashSet<Type> standardPropertyObjectTypes = [ // not relations
        typeof(string),typeof(string[]), typeof(DateTime), typeof(DateTimeOffset), typeof(Guid), typeof(Guid[]), typeof(TimeSpan), typeof(object), typeof(byte[]), typeof(decimal)
        , typeof(GeoCoordinate)
        , typeof(FileValue)
        , typeof(PasswordValue)
        , typeof(IEmbedded)
        , typeof(IEmbeddedMap)
        , typeof(IEmbeddedOne)
    ];
    static HashSet<Type> getRefTypes(Type t) {
        var types = new HashSet<Type>();
        getReferencedTypes(t, types);
        return types;
    }
    static void getReferencedTypes(Type t, HashSet<Type> types) {
        if (types.Contains(t)) return;
        if (t == typeof(NodeMeta))
            return; // ignore special class
        types.Add(t);
        foreach (var m in t.GetMembers()) {
            var type = m is FieldInfo f ? f.FieldType : m is PropertyInfo p ? p.PropertyType : null;
            if (type == null) continue;
            if (type.InheritsFromOrImplementsAny(standardPropertyObjectTypes)) continue;
            if (type.IsPrimitive)
                continue;
            if (type.IsEnum) continue;
            if (type.IsGenericType) {
                foreach (var g in type.GetGenericArguments()) {
                    getReferencedTypes(g, types);
                }
            } else if (type.IsArray) {
                getReferencedTypes(type.GetElementType()!, types);
            } else {
                getReferencedTypes(type, types);
            }
        }
    }
    internal static NodeAttribute GetOrCreateNodeAttributeWithId(Type type) {
        if (!BuildUtils.TryGetAttribute<NodeAttribute>(type, out var attr)) attr = new NodeAttribute();
        if (attr.Id == null) {
            attr.Id = (type.FullName + string.Empty).GenerateHashGuid().ToString();
        } else {
            if (!Guid.TryParse(attr.Id, out _)) throw new Exception("Specified guid (" + attr.Id + ") for " + type.FullName + " is not a valid guid. ");
        }
        return attr;
    }
}
