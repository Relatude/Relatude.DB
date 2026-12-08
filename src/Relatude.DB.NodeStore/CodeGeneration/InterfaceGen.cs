using Relatude.DB.Common;
using Relatude.DB.Datamodels;
using Relatude.DB.Datamodels.Properties;
using Relatude.DB.DataStores;
using Relatude.DB.Query;
using System.Text;
using Relatude.DB.Nodes;

namespace Relatude.DB.CodeGeneration;

/// <summary>
/// Generates the class the store makes for a model interface: a view of a node, reading the fields of its typed
/// values. The first set gives the view values of its own, so the node it was made of is never written to.
/// </summary>
internal static class InterfaceGen {
    // members that are not of the model, named so that no member of a model meets them
    internal const string Node = "__rdbNode", Store = "__rdbStore", Path = "__rdbPath", Values = "__rdbValues", Own = "__rdbOwn",
        Write = "__rdbWrite", CreateNodeData = "__rdbCreateNodeData";
    static readonly string _nodeData = typeof(INodeDataExternal).FullName!;
    static readonly string _store = typeof(NodeStore).FullName!;
    static readonly string _path = typeof(PropertyPath).FullName!;
    static readonly string _shell = typeof(NodeDataShell).FullName!;
    static readonly string _withRelations = typeof(NodeDataWithRelations).FullName!;
    static readonly string _file = typeof(FileValue).FullName!;
    static readonly string _password = typeof(PasswordValue).FullName!;

    public static List<(string className, string code)> GetImplementations(Datamodel datamodel) {
        return datamodel.NodeTypes.Values.Where(c => c.IsInterface && c.Id != NodeConstants.BaseNodeTypeId)
            .Select(c => (c.FullName + "InterfaceImplementation", getImplementationCode(c, datamodel))).ToList();
    }
    internal static string ClassName(NodeTypeModel nodeDef) => GeneratedNamespace(nodeDef.Namespace) + ".__" + nodeDef.CodeName;
    // One namespace with no dots for each model namespace: generated code names everything in full, and inside the
    // model's own namespace a part of it named as a root namespace (Site.Relatude.Models) would be found first.
    internal static string GeneratedNamespace(string? modelNamespace)
        => "__rdb_" + (modelNamespace ?? string.Empty).Replace("_", "__").Replace('.', '_');
    static string getImplementationCode(NodeTypeModel nodeDef, Datamodel datamodel) {
        StringBuilder sb = new StringBuilder();
        sb.AppendLine("using System;");
        sb.AppendLine("using System.Linq;");
        sb.AppendLine("using System.Collections.Generic;");
        sb.AppendLine("namespace " + GeneratedNamespace(nodeDef.Namespace) + ";");

        var valuesType = TypedValuesGen.FullClassName(nodeDef);
        var slots = TypedValuesGen.Slots(nodeDef).ToDictionary(s => s.property.Id);

        sb.Append("public sealed class __" + nodeDef.CodeName + " :");
        sb.AppendLine(nodeDef.FullName + " ," + typeof(INodeShellAccess).FullName + " {");
        sb.AppendLine("readonly " + _nodeData + " " + Node + ";");
        sb.AppendLine("readonly " + _store + " " + Store + ";");
        sb.AppendLine("readonly " + _path + " " + Path + ";");
        sb.AppendLine(valuesType + " " + Values + ";");
        sb.AppendLine("bool " + Own + ";");

        sb.AppendLine("public __" + nodeDef.CodeName + "(" + _store + " store, " + _nodeData + " nodeData, " + _path + " propertyPath){");
        sb.AppendLine(Store + " = store;");
        sb.AppendLine(Node + " = nodeData;");
        sb.AppendLine(Path + " = propertyPath;");
        sb.AppendLine(Values + " = nodeData." + nameof(INodeData.TypedValues) + " as " + valuesType + ";");
        sb.AppendLine("if(" + Values + " == null) { " + Values + " = " + typeof(TypedValues).FullName + "." + nameof(TypedValues.Of) + "<" + valuesType + ">(nodeData); " + Own + " = true; }");
        if (!string.IsNullOrEmpty(nodeDef.NameOfMetaProperty)) {
            sb.AppendLine("this." + nodeDef.NameOfMetaProperty + " = new " + typeof(NodeMeta).FullName + "(nodeData);");
        }
        sb.AppendLine("}");

        // made when asked for: the node the object is, with the values it has been given
        sb.AppendLine("[System.Text.Json.Serialization.JsonIgnore]");
        sb.AppendLine("public " + _shell + " " + nameof(INodeShellAccess.__NodeDataShell) + " { get { return new " + _shell + "(" + Store + ", "
            + Own + " ? " + _shell + "." + nameof(NodeDataShell.WithValues) + "(" + Node + ", " + Values + ") : " + Node + "); } }");

        sb.AppendLine(valuesType + " " + Write + "() {");
        sb.AppendLine("if(!" + Own + ") { " + Values + " = (" + valuesType + ")" + Values + "." + nameof(TypedValues.CopyFields) + "(); " + Own + " = true; }");
        sb.AppendLine("return " + Values + ";");
        sb.AppendLine("}");

        // system properties:
        if (!string.IsNullOrEmpty(nodeDef.NameOfPublicIdProperty)) {
            string typeName = nodeDef.DataTypeOfPublicId switch {
                DataTypePublicId.Guid => "Guid",
                DataTypePublicId.String => "string",
                _ => throw new Exception("Unknown datatype of public id: " + nodeDef.DataTypeOfPublicId),
            };
            sb.AppendLine("public " + typeName + " " + nodeDef.NameOfPublicIdProperty + "{ ");
            sb.AppendLine("get { return " + Node + "." + nameof(INodeData.Id) + "; } ");
            sb.AppendLine("set { " + Node + "." + nameof(INodeData.Id) + " = value; } ");
            sb.AppendLine(" }");
        }
        if (!string.IsNullOrEmpty(nodeDef.NameOfInternalIdProperty)) {
            sb.AppendLine("public int " + nodeDef.NameOfInternalIdProperty + "{ ");
            sb.AppendLine("get { return " + Node + "." + nameof(INodeData.__Id) + "; } ");
            sb.AppendLine("set { " + Node + "." + nameof(INodeData.__Id) + " = value; } ");
            sb.AppendLine(" }");
        }
        if (!string.IsNullOrEmpty(nodeDef.NameOfMetaProperty)) {
            sb.AppendLine("public " + typeof(NodeMeta).FullName + " " + nodeDef.NameOfMetaProperty + "{ get; set; }");
        }
        if (!string.IsNullOrEmpty(nodeDef.NameOfCreatedUtcProperty)) {
            sb.AppendLine("public DateTime " + nodeDef.NameOfCreatedUtcProperty + "{ get { return " + Node + "." + nameof(INodeData.CreatedUtc) + "; } }");
        }
        if (!string.IsNullOrEmpty(nodeDef.NameOfChangedUtcProperty)) {
            sb.AppendLine("public DateTime " + nodeDef.NameOfChangedUtcProperty + "{ get { return " + Node + "." + nameof(INodeData.ChangedUtc) + "; } }");
        }
        if (!string.IsNullOrEmpty(nodeDef.NameOfAddressProperty)) {
            sb.AppendLine("public string " + nodeDef.NameOfAddressProperty + "{ get { return " + Node + "." + nameof(INodeData.Address) + "; } }");
        }

        // regular properties:
        CodeUtils.Generate_CreateStaticGuids(sb, nodeDef, datamodel);
        foreach (var p in nodeDef.AllProperties.Values.Where(p => !p.Internal)) {
            var typeName = CodeUtils.GetTypeName(p, datamodel);
            var pIdName = CodeUtils.GuidName(p.Id);
            if (p.PropertyType == PropertyType.Relation) {
                relation(sb, p, typeName, datamodel);
                continue;
            }
            if (!slots.TryGetValue(p.Id, out var s)) throw new Exception("The property " + p.CodeName + " of " + nodeDef.FullName + " has no field in the typed values of its type. ");
            var field = Values + "." + pIdName;
            var has = Values + "." + nameof(TypedValues.Has) + "(" + s.slot + ")";
            var defaultCode = CodeUtils.DefaultAsCode(nodeDef, p);
            // a set of null leaves the property without a value, which reads as its default
            string set(string value) => "set { var w = " + Write + "(); if(value == null) w." + nameof(TypedValues.Remove) + "(" + s.slot + "); else { w." + pIdName + " = " + value + "; w."
                + nameof(TypedValues.MarkSet) + "(" + s.slot + "); } } ";
            if (p.PropertyType == PropertyType.Embedded) {
                var keyType = CodeUtils.GetInnerPropertyKeyPropertyTypeName((EmbeddedPropertyModel)p, datamodel);
                var innerTypeMapName = typeof(InnerNodeDataMap<object>).Namespace + "." + nameof(InnerNodeDataMap<object>) + "<" + keyType + ">";
                sb.AppendLine(typeName + "? _" + p.CodeName + " = null;");
                sb.AppendLine("public " + typeName + " " + p.CodeName + "{ ");
                sb.AppendLine("get {");
                sb.AppendLine("if(_" + p.CodeName + " == null) {");
                sb.AppendLine("var v = " + field + " as " + innerTypeMapName + ";");
                sb.AppendLine("if (v == null) _" + p.CodeName + " = new();");
                sb.AppendLine("else _" + p.CodeName + " = new (v, " + Store + ".Mapper);");
                sb.AppendLine("}");
                sb.AppendLine("return _" + p.CodeName + ";");
                sb.AppendLine("} ");
                sb.AppendLine("set { throw new Exception(\"Embedded properties cannot be set. They are automatically initialized. \"); } ");
                sb.AppendLine(" }");
            } else if (p.PropertyType == PropertyType.Reference) {
                if (p is not ReferencePropertyModel refP) throw new Exception("Expected reference property model for property: " + p.CodeName);
                sb.AppendLine(typeName + "? _" + p.CodeName + " = null;");
                sb.AppendLine("public " + typeName + " " + p.CodeName + "{ ");
                sb.AppendLine("get {");
                sb.AppendLine("if(_" + p.CodeName + " == null) {");
                sb.AppendLine(_withRelations + "? reference = null; ");
                sb.AppendLine("if(" + Node + "." + nameof(INodeData.Relations) + "." + nameof(IRelations.TryGetReference) + "(" + pIdName + ", out var r)) reference = r; ");
                var stored = has + " ? " + field + " : " + defaultCode;
                if (refP.ReferenceValueType == ReferenceValueType.Wrapper) {
                    sb.AppendLine("_" + p.CodeName + " = new ();");
                    sb.AppendLine("_" + p.CodeName + "." + nameof(IReference.Initialize) + "(" + Store + ", " + stored + ", reference);");
                    sb.AppendLine("}");
                    sb.AppendLine("return _" + p.CodeName + ";");
                    sb.AppendLine("} ");
                    sb.AppendLine("set { throw new Exception(\"Reference properties cannot be set. They are automatically initialized. \"); } ");
                } else { // plain node-typed member: use preloaded reference or lazy load from store
                    sb.AppendLine("if(reference != null) _" + p.CodeName + " = " + Store + ".Get<" + typeName + ">((" + _nodeData + ")reference);");
                    sb.AppendLine("else _" + p.CodeName + " = " + Store + "." + nameof(NodeStore.GetReferencedNodeOrDefault) + "<" + typeName + ">(" + stored + ");");
                    sb.AppendLine("}");
                    sb.AppendLine("return _" + p.CodeName + ";");
                    sb.AppendLine("} ");
                    sb.AppendLine("set { _" + p.CodeName + " = value; } ");
                }
                sb.AppendLine(" }");
            } else if (p.PropertyType == PropertyType.References) {
                if (p is not ReferencesPropertyModel refsP) throw new Exception("Expected references property model for property: " + p.CodeName);
                sb.AppendLine(typeName + "? _" + p.CodeName + " = null;");
                sb.AppendLine("public " + typeName + " " + p.CodeName + "{ ");
                sb.AppendLine("get {");
                sb.AppendLine("if(_" + p.CodeName + " == null) {");
                sb.AppendLine(_withRelations + "[]? references = null; ");
                sb.AppendLine("if(" + Node + "." + nameof(INodeData.Relations) + "." + nameof(IRelations.TryGetReferences) + "(" + pIdName + ", out var r)) references = r; ");
                var stored = "(" + field + " ?? " + defaultCode + ")";
                if (refsP.ReferenceValueType == ReferenceValueType.Wrapper) {
                    sb.AppendLine("_" + p.CodeName + " = new ();");
                    sb.AppendLine("_" + p.CodeName + "." + nameof(IReferences.Initialize) + "(" + Store + ", " + stored + ", references);");
                    sb.AppendLine("}");
                    sb.AppendLine("return _" + p.CodeName + ";");
                    sb.AppendLine("} ");
                    sb.AppendLine("set { throw new Exception(\"References properties cannot be set. They are automatically initialized. \"); } ");
                } else { // plain collection of node-typed members: use preloaded references or lazy load from store
                    var nodeType = CodeUtils.CommonBaseWithClrType(datamodel, refsP.NodeTypes, "references property " + p.CodeName).FullName;
                    string toShape = refsP.ReferenceValueType switch {
                        ReferenceValueType.Array => ".ToArray()",
                        ReferenceValueType.List or ReferenceValueType.Collection => ".ToList()",
                        _ => "", // IEnumerable
                    };
                    sb.AppendLine("if(references != null) _" + p.CodeName + " = " + Store + "." + nameof(NodeStore.GetRelated) + "<" + nodeType + ">(references)" + toShape + ";");
                    sb.AppendLine("else _" + p.CodeName + " = " + Store + "." + nameof(NodeStore.GetReferencedNodes) + "<" + nodeType + ">(" + stored + ")" + toShape + ";");
                    sb.AppendLine("}");
                    sb.AppendLine("return _" + p.CodeName + ";");
                    sb.AppendLine("} ");
                    sb.AppendLine("set { _" + p.CodeName + " = value; } ");
                }
                sb.AppendLine(" }");
            } else if (p.PropertyType == PropertyType.File) {
                // the stored value is given the path of its property when read, so it can address itself in the file
                // APIs, and kept, so changes to it last until the node is written
                sb.AppendLine(typeName + "? _" + p.CodeName + " = null;");
                sb.AppendLine("public " + typeName + " " + p.CodeName + "{ ");
                sb.AppendLine("get {");
                sb.AppendLine("if(_" + p.CodeName + " == null) _" + p.CodeName + " = " + _file + "." + nameof(FileValue.CopyAndEnsurePropertyPath) + "(" + field + ", "
                    + _shell + "." + nameof(NodeDataShell.PathOf) + "(" + Node + ", " + Path + ", " + pIdName + "));");
                sb.AppendLine("return _" + p.CodeName + ";");
                sb.AppendLine("} ");
                sb.AppendLine("set { _" + p.CodeName + " = null; var w = " + Write + "(); if(value == null) w." + nameof(TypedValues.Remove) + "(" + s.slot + "); else { w." + pIdName + " = value; w."
                    + nameof(TypedValues.MarkSet) + "(" + s.slot + "); } } ");
                sb.AppendLine(" }");
            } else if (p.PropertyType == PropertyType.Password) {
                // the object's own copy of the stored value, which can verify and read the password with the store's
                // keys: a password set on it is the one written back
                sb.AppendLine(typeName + "? _" + p.CodeName + " = null;");
                sb.AppendLine("public " + typeName + " " + p.CodeName + "{ ");
                sb.AppendLine("get {");
                sb.AppendLine("if(_" + p.CodeName + " == null) _" + p.CodeName + " = " + _password + "." + nameof(PasswordValue.CopyForReader) + "("
                    + field + " ?? " + _password + "." + nameof(PasswordValue.Empty) + ", "
                    + Store + "." + nameof(NodeStore.Datastore) + "." + nameof(IDataStore.Passwords) + ");");
                sb.AppendLine("return _" + p.CodeName + ";");
                sb.AppendLine("} ");
                sb.AppendLine("set { _" + p.CodeName + " = null; var w = " + Write + "(); w." + pIdName + " = value ?? " + _password + "." + nameof(PasswordValue.Empty) + "; w."
                    + nameof(TypedValues.MarkSet) + "(" + s.slot + "); } ");
                sb.AppendLine(" }");
            } else if (s.kind < ValueKind.Utf8) {
                var isEnum = p is IntegerPropertyModel { IsEnum: true };
                sb.AppendLine("public " + typeName + " " + p.CodeName + "{ ");
                sb.AppendLine("get { return " + has + " ? " + (isEnum ? "(" + typeName + ")" : "") + field + " : " + defaultCode + "; } ");
                sb.AppendLine("set { var w = " + Write + "(); w." + pIdName + " = " + (isEnum ? "(int)" : "") + "value; w." + nameof(TypedValues.MarkSet) + "(" + s.slot + "); } ");
                sb.AppendLine(" }");
            } else if (p is EnumArrayPropertyModel) {
                // held as an int[], which an array of the enum is to the runtime: no copy either way
                sb.AppendLine("public " + typeName + " " + p.CodeName + "{ ");
                sb.AppendLine("get { var a = " + field + "; return a == null ? " + defaultCode + " : (" + typeName + ")(object)a; } ");
                sb.AppendLine(set("(int[])(object)value"));
                sb.AppendLine(" }");
            } else if (p is StringPropertyModel { StringType: StringValueType.HTML or StringValueType.Markdown }) {
                // stored with internal rdb: link tokens: a read gives the current public URLs
                sb.AppendLine("public " + typeName + " " + p.CodeName + "{ ");
                sb.AppendLine("get { var s = " + field + "; if(s == null) return " + defaultCode + "; return s.Length > 0 ? " + Store + "." + nameof(NodeStore.ExternalizeContentLinks) + "(s) : s; } ");
                sb.AppendLine(set("value"));
                sb.AppendLine(" }");
            } else {
                sb.AppendLine("public " + typeName + " " + p.CodeName + "{ ");
                sb.AppendLine("get { return " + field + (defaultCode == "null" ? "" : " ?? " + defaultCode) + "; } ");
                sb.AppendLine(set("value"));
                sb.AppendLine(" }");
            }
        }
        createNodeData(sb, nodeDef, valuesType);
        sb.AppendLine(" }"); // end of class
        return sb.ToString();
    }

    // The node handed to the store when the object is written: a copy of the object's values, so the store never
    // gets what the object writes to, with every property of the model in it, as the mapper of a class gives.
    static void createNodeData(StringBuilder sb, NodeTypeModel nodeDef, string valuesType) {
        sb.AppendLine("internal " + _nodeData + " " + CreateNodeData + "(" + typeof(RelatedCollection).FullName + " related, " + _store + " store, " + _path + " propertyPath){");
        sb.AppendLine(nodeDef.FullName + " node = this;");
        MapperGen.AppendIds(sb, nodeDef);
        sb.AppendLine("var c = (" + valuesType + ")" + Values + "." + nameof(TypedValues.CopyFields) + "();");
        foreach (var s in TypedValuesGen.Slots(nodeDef)) {
            var p = s.property;
            var pIdName = CodeUtils.GuidName(p.Id);
            var field = "c." + pIdName;
            var mark = "c." + nameof(TypedValues.MarkSet) + "(" + s.slot + ");";
            var remove = "c." + nameof(TypedValues.Remove) + "(" + s.slot + ");";
            var member = "this." + p.CodeName;
            var held = "this._" + p.CodeName;
            if (p.Internal) {
                // what the store makes itself is not handed back to it; an address only by a type with a member for it
                if (p.Id == NodeConstants.SystemAddressPropertyId && !string.IsNullOrEmpty(nodeDef.NameOfAddressProperty)) sb.AppendLine("if(string.IsNullOrEmpty(" + field + ")) " + remove);
                else sb.AppendLine(remove);
                continue;
            }
            var defaultCode = CodeUtils.DefaultAsCode(nodeDef, p);
            if (p is EmbeddedPropertyModel) {
                sb.AppendLine("{");
                sb.AppendLine("var nodePath = propertyPath == null ? new (gid) : propertyPath." + nameof(PropertyPath.CreatePathToInnerNode) + "(gid);");
                sb.AppendLine(field + " = " + member + "." + nameof(Embedded<object>.GetNodeDataMap) + "(nodePath." + nameof(NodePath.CreatePropertyPath) + "(" + pIdName + "), " + pIdName + "_KeyProperty, store.Mapper); " + mark);
                sb.AppendLine("}");
            } else if (p is ReferencePropertyModel refP) {
                if (refP.ReferenceValueType == ReferenceValueType.Wrapper) {
                    sb.AppendLine("if(" + held + " != null) { " + field + " = " + held + "." + nameof(IReference.Id) + "; " + mark + " } else if(!c." + nameof(TypedValues.Has) + "(" + s.slot + ")) { " + field + " = " + defaultCode + "; " + mark + " }");
                } else { // read through the member: null, as of a node that is gone, leaves the stored value as it is
                    sb.AppendLine("{ var x = " + member + "; if(x != null) { " + field + " = store.Mapper." + nameof(NodeMapper.GetIdGuidOrCreate) + "(x); " + mark + " } else " + remove + " }");
                }
            } else if (p is ReferencesPropertyModel refsP) {
                if (refsP.ReferenceValueType == ReferenceValueType.Wrapper) {
                    // clone: the stored value must never alias the wrapper's mutable array
                    sb.AppendLine("if(" + held + " != null) { " + field + " = (System.Guid[])" + held + "." + nameof(IReferences.Ids) + ".Clone(); " + mark + " } else if(" + field + " == null) { " + field + " = " + defaultCode + "; " + mark + " }");
                } else { // read through the member, which leaves out the ids of nodes that are gone
                    sb.AppendLine("{ var x = " + member + "; if(x != null) { " + field + " = x.Select(n => store.Mapper." + nameof(NodeMapper.GetIdGuidOrCreate) + "(n)).ToArray(); " + mark + " } else " + remove + " }");
                }
            } else if (p is FilePropertyModel) {
                sb.AppendLine("{");
                sb.AppendLine("var nodePath = propertyPath == null ? new (gid) : propertyPath." + nameof(PropertyPath.CreatePathToInnerNode) + "(gid);");
                sb.AppendLine(field + " = " + _file + "." + nameof(FileValue.CopyAndEnsurePropertyPath) + "(" + member + ", nodePath." + nameof(NodePath.CreatePropertyPath) + "(" + pIdName + ")); " + mark);
                sb.AppendLine("}");
            } else if (p is PasswordPropertyModel) {
                sb.AppendLine(field + " = " + member + "; " + mark);
            } else if (s.kind < ValueKind.Utf8) {
                var value = p is IntegerPropertyModel { IsEnum: true } ? "(int)(" + defaultCode + ")" : defaultCode;
                sb.AppendLine("if(!c." + nameof(TypedValues.Has) + "(" + s.slot + ")) { " + field + " = " + value + "; " + mark + " }");
            } else {
                var value = p is EnumArrayPropertyModel ? "System.Array.Empty<int>()" : defaultCode;
                // without a value and without a default, the property is left out: the save resets it
                if (value == "null") sb.AppendLine("if(" + field + " == null) " + remove);
                else sb.AppendLine("if(" + field + " == null) { " + field + " = " + value + "; " + mark + " }");
            }
        }
        MapperGen.AppendNodeAndRelated(sb, nodeDef, "c");
        sb.AppendLine("}");
    }

    static void relation(StringBuilder sb, PropertyModel p, string typeName, Datamodel datamodel) {
        if (p is not RelationPropertyModel rp) throw new Exception("Expected relation property model for property: " + p.CodeName);
        var pIdName = CodeUtils.GuidName(p.Id);
        sb.AppendLine("" + typeName + " _" + p.CodeName + " = null;");
        sb.AppendLine("public " + typeName + " " + p.CodeName + "{ ");
        if (rp.RelationValueType == RelationValueType.Native) {
            sb.AppendLine("set{ throw new Exception(\"Relations properties cannot be set. \"); }");
        } else {
            sb.AppendLine("set{ _" + p.CodeName + " = value;}");
        }
        sb.AppendLine("get{");
        sb.AppendLine("if(_" + p.CodeName + " == null) {");
        sb.AppendLine("var nodeData = this." + Node + ";");
        sb.AppendLine("var store = this." + Store + ";");
        sb.AppendLine("var relations = nodeData.Relations;");

        var relation = datamodel.Relations[rp.RelationId];
        var nodeType = datamodel.FindFirstCommonBase(rp.FromTargetToSource ? relation.SourceTypes : relation.TargetTypes);
        if (rp.RelationValueType == RelationValueType.Native) {
            sb.AppendLine("_" + p.CodeName + " = new ();");
            if (rp.IsMany) {
                sb.AppendLine("if(relations." + nameof(IRelations.TryGetManyRelation) + "(" + pIdName + ", out var v" + pIdName + ")){");
            } else {
                sb.AppendLine(_withRelations + " v" + pIdName + " = null;");
                sb.AppendLine("bool? v" + pIdName + "_IsSet = false;");
                sb.AppendLine("relations." + nameof(IRelations.LookUpOneRelation) + "(" + pIdName + ", out var v" + pIdName + "_Included, ref v" + pIdName + ", ref v" + pIdName + "_IsSet);");
                sb.AppendLine("if(v" + pIdName + "_Included){");
            }
            { // If included:
                sb.Append("_" + p.CodeName + ".");
                if (rp.IsMany) {
                    sb.Append(nameof(IManyProperty.Initialize));
                    var relVal = "(" + _withRelations + "[])v" + pIdName;
                    sb.AppendLine("(store, nodeData." + nameof(INodeDataExternal.Id) + ", " + pIdName + ", " + relVal + ");");
                } else {
                    sb.Append(nameof(IOneProperty.Initialize));
                    var relVal = "(" + _withRelations + ")v" + pIdName;
                    sb.AppendLine("(store, nodeData." + nameof(INodeDataExternal.Id) + ", " + pIdName + ", " + relVal + ", true);"); // Fix: isSet is always true....
                }
                sb.AppendLine("");
            }
            sb.AppendLine("}else{");
            { // If not included:
                sb.Append("_" + p.CodeName + ".");
                if (rp.IsMany) {
                    sb.Append(nameof(IManyProperty.Initialize));
                    sb.AppendLine("(store, nodeData." + nameof(INodeDataExternal.Id) + ", " + pIdName + ", null);");
                } else {
                    sb.Append(nameof(IOneProperty.Initialize));
                    sb.AppendLine("(store, nodeData." + nameof(INodeDataExternal.Id) + ", " + pIdName + ", null, null);");
                }
                sb.AppendLine("");
            }
            sb.AppendLine("}");
        } else if (rp.IsMany) {  // but not native
            sb.AppendLine("if(relations." + nameof(IRelations.TryGetManyRelation) + "(" + pIdName + ", out var v" + pIdName + ")) {");
            sb.Append("_" + p.CodeName + " = ");
            var input = _withRelations + "[])v" + pIdName;
            sb.Append("store." + nameof(NodeStore.GetRelated) + "<" + nodeType + ">(");
            if (rp.RelationValueType == RelationValueType.Array) {
                sb.Append("(" + input + ").ToArray();");
            } else if (rp.RelationValueType == RelationValueType.List) {
                sb.Append("(" + input + ").ToList();");
            } else if (rp.RelationValueType == RelationValueType.Collection) {
                sb.Append("(" + input + ").ToList();"); // special collection could be added here for better performance.... using Ienumerable but still with count....
            } else {
                sb.Append("(" + input + ");"); // IEnumerable
            }
            sb.AppendLine("");
            sb.AppendLine("}");
        } else { // single relation, not native
            sb.Append("if(relations." + nameof(IRelations.TryGetOneRelation) + "(" + pIdName + ", out var v" + pIdName + ") && v" + pIdName + "!=null) ");
            sb.Append("_" + p.CodeName + " = ");
            sb.Append("store.Get<" + nodeType + ">((" + _nodeData + ")v" + pIdName + ");");
        }

        sb.AppendLine(" }");
        sb.AppendLine("return _" + p.CodeName + ";");
        sb.AppendLine(" }");
        sb.AppendLine(" }");
    }
}
