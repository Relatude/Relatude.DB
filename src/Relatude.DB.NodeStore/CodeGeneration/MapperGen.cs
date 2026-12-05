using Relatude.DB.Common;
using Relatude.DB.Datamodels;
using Relatude.DB.Datamodels.Properties;
using Relatude.DB.Nodes;
using Relatude.DB.Query;
using System.Reflection;
using System.Text;

namespace Relatude.DB.CodeGeneration;

internal static class MapperGen {
    public static List<(string className, string code)> GenerateValueMappers(Datamodel datamodel) {
        return datamodel.NodeTypes.Values.Where(t => t.Id != NodeConstants.BaseNodeTypeId)
            .Select(c => (c.FullName + "Mapper", getMapperSourceCode(c, datamodel))).ToList();
    }
    static string getMapperSourceCode(NodeTypeModel nodeDef, Datamodel datamodel) {
        // Using fully qualified names to reduce potential naming conflicts.
        // Making use of nameof() to make generation more resilient to refactoring.
        var sb = new StringBuilder();
        sb.AppendLine("using System;");
        sb.AppendLine("using System.Linq;");
        sb.AppendLine("using System.Collections.Generic;");
        var nsp = nodeDef.Namespace ?? string.Empty;
        sb.AppendLine("namespace _" + nsp + ";");
        var attributeName = nameof(TypeGuidAttribute);
        attributeName = typeof(TypeGuidAttribute).Namespace + "." + attributeName.Remove(attributeName.Length - "Attribute".Length);
        sb.AppendLine("[" + attributeName + "(Guid = \"" + nodeDef.Id + "\")]");
        sb.Append("public sealed class _" + nodeDef.CodeName + " :");
        sb.AppendLine(typeof(IValueMapper).Namespace + "." + nameof(IValueMapper) + "{");
        CodeUtils.Generate_CreateStaticGuids(sb, nodeDef, datamodel);
        generate_CreateNodeDataFromObject(sb, nodeDef, datamodel);
        generate_NodeDataToObject(sb, nodeDef, datamodel);
        generate_GetCreatedType(sb, nodeDef, datamodel);
        generate_TryGetId(sb, nodeDef, datamodel);
        sb.AppendLine("}"); // end class
        return sb.ToString();
    }
    static void generate_CreateNodeDataFromObject(StringBuilder sb, NodeTypeModel nodeDef, Datamodel datamodel) {
        var nsp = nodeDef.Namespace ?? string.Empty;
        var classTypeName = string.IsNullOrEmpty(nsp) ? nodeDef.CodeName : nsp + "." + nodeDef.CodeName;
        sb.Append("public " + typeof(INodeDataExternal).Namespace + "." + nameof(INodeDataExternal) + " " + nameof(IValueMapper.CreateNodeDataFromObject) + "(object obj");
        sb.Append(", " + typeof(RelatedCollection).Namespace + "." + nameof(RelatedCollection) + " related");
        sb.Append(", " + typeof(NodeStore).Namespace + "." + nameof(NodeStore) + " store");
        sb.Append(", " + typeof(PropertyPath).Namespace + "." + nameof(PropertyPath) + "? propertyPath");
        sb.AppendLine("){");

        if (nodeDef.IsInterface) { // the object holds typed values already and hands over a copy of them
            sb.AppendLine("return ((" + InterfaceGen.ClassName(nodeDef) + ")obj)." + InterfaceGen.CreateNodeData + "(related, store, propertyPath);");
            sb.AppendLine("}");
            return;
        }

        var slots = TypedValuesGen.Slots(nodeDef);
        var clrType = DatamodelSourceLoader.FindBackingClrType(nodeDef.FullName);
        sb.AppendLine("var values = new " + TypedValuesGen.FullClassName(nodeDef) + "();");
        for (var word = 0; word << 6 < slots.Count; word++) sb.AppendLine("ulong set" + word + " = 0UL;");
        sb.AppendLine("var node = (" + classTypeName + ")obj;");
        AppendIds(sb, nodeDef);

        foreach (var s in slots.Where(s => !s.property.Internal)) {
            var p = s.property;
            var pIdName = CodeUtils.GuidName(p.Id);
            var field = "values." + pIdName;
            var member = "node." + p.CodeName;
            var mark = "set" + (s.slot >> 6) + " |= " + (1UL << (s.slot & 63)) + "UL;";
            if (p is IntegerPropertyModel intP && intP.IsEnum) { // if enum need cast to int
                sb.AppendLine(field + " = (int)" + member + "; " + mark);
            } else if (p is EmbeddedPropertyModel) {
                sb.AppendLine("{");
                sb.AppendLine("var nodePath = propertyPath == null ? new (gid) : propertyPath." + nameof(PropertyPath.CreatePathToInnerNode) + "(gid);");
                var newPath = "nodePath." + nameof(NodePath.CreatePropertyPath) + "(" + pIdName + ")";
                sb.AppendLine(field + " = " + member + "." + nameof(Embedded<object>.GetNodeDataMap) + "(" + newPath + ", " + pIdName + "_KeyProperty, store.Mapper); " + mark);
                sb.AppendLine("}");
            } else if (p is ReferencePropertyModel refP) {
                if (refP.ReferenceValueType == ReferenceValueType.Wrapper) {
                    sb.AppendLine(field + " = " + member + "." + nameof(IReference.Id) + "; " + mark);
                } else { // plain node-typed member: null means "leave stored value unchanged" (missing values are preserved on update)
                    sb.AppendLine("if(" + member + " != null) { " + field + " = store.Mapper." + nameof(NodeMapper.GetIdGuidOrCreate) + "(" + member + "); " + mark + " }");
                }
            } else if (p is ReferencesPropertyModel refsP) {
                if (refsP.ReferenceValueType == ReferenceValueType.Wrapper) {
                    // clone: the stored value must never alias the wrapper's mutable array
                    sb.AppendLine(field + " = (" + typeof(Guid).FullName + "[])" + member + "." + nameof(IReferences.Ids) + ".Clone(); " + mark);
                } else { // plain collection of node-typed members: null means "leave stored value unchanged"
                    sb.AppendLine("if(" + member + " != null) { " + field + " = " + member + ".Select(n => store.Mapper." + nameof(NodeMapper.GetIdGuidOrCreate) + "(n)).ToArray(); " + mark + " }");
                }
            } else if (p is FilePropertyModel) {
                sb.AppendLine("{");
                sb.AppendLine("var nodePath = propertyPath == null ? new (gid) : propertyPath." + nameof(PropertyPath.CreatePathToInnerNode) + "(gid);");
                var newPath = "nodePath." + nameof(NodePath.CreatePropertyPath) + "(" + pIdName + ")";
                sb.AppendLine(member + " = " + typeof(FileValue).Namespace + "." + nameof(FileValue) + "." + nameof(FileValue.CopyAndEnsurePropertyPath) + "(" + member + ", " + newPath + ");");
                sb.AppendLine(field + " = " + member + "; " + mark);
                sb.AppendLine("}");
            } else if (p is PasswordPropertyModel) {
                // null is no change: the stored password stays
                sb.AppendLine(field + " = " + member + " ?? " + typeof(PasswordValue).FullName + "." + nameof(PasswordValue.Empty) + "; " + mark);
            } else if (!memberIsOfFieldType(clrType, p, s.kind)) {
                // a class written for a model of another source may hold the value as another type: the store forces it
                sb.AppendLine("values.Add(" + pIdName + ", (object)" + member + ");");
            } else if (s.kind < ValueKind.Utf8) {
                sb.AppendLine(field + " = " + member + "; " + mark);
            } else { // null is left out, and what an update leaves out the save of a whole object resets
                var value = p is EnumArrayPropertyModel ? "(int[])(object)x" : "x";
                sb.AppendLine("{ var x = " + member + "; if(x != null) { " + field + " = " + value + "; " + mark + " } }");
            }
        }

        if (!string.IsNullOrEmpty(nodeDef.NameOfAddressProperty)) {
            // the [AddressProperty] marker member has no property model of its own; its value maps to
            // the system address property. Empty means "no address given" so an update keeps the stored one.
            var address = slots.First(s => s.property.Id == NodeConstants.SystemAddressPropertyId);
            sb.AppendLine("if(!string.IsNullOrEmpty(node." + nodeDef.NameOfAddressProperty + ")) { values." + CodeUtils.GuidName(address.property.Id)
                + " = node." + nodeDef.NameOfAddressProperty + "; set" + (address.slot >> 6) + " |= " + (1UL << (address.slot & 63)) + "UL; }");
        }
        for (var word = 0; word << 6 < slots.Count; word++) sb.AppendLine("values." + nameof(TypedValues.MarkSet) + "(" + word + ", set" + word + ");");
        AppendNodeAndRelated(sb, nodeDef, "values");
        sb.AppendLine("}");
    }
    // The id of the node an object is: the generated code reads it as "node", an object of the model's type.
    internal static void AppendIds(StringBuilder sb, NodeTypeModel nodeDef) {
        if (!string.IsNullOrEmpty(nodeDef.NameOfPublicIdProperty)) {
            sb.Append("Guid gid = ");
            switch (nodeDef.DataTypeOfPublicId) {
                case DataTypePublicId.Guid: sb.AppendLine("node." + nodeDef.NameOfPublicIdProperty + ";"); break;
                case DataTypePublicId.String: sb.AppendLine("string.IsNullOrEmpty(node." + nodeDef.NameOfPublicIdProperty + ") ? Guid.Empty: Guid.Parse(node." + nodeDef.NameOfPublicIdProperty + ");"); break;
                default: throw new Exception("Unknown datatype of public id: " + nodeDef.DataTypeOfPublicId);
            }
        } else {
            sb.AppendLine("Guid gid = Guid.Empty;");
        }
        if (!string.IsNullOrEmpty(nodeDef.NameOfInternalIdProperty)) {
            sb.Append("int uid = ");
            switch (nodeDef.DataTypeOfInternalId) {
                case DataTypeInternalId.Int: sb.AppendLine("(int)node." + nodeDef.NameOfInternalIdProperty + ";"); break;
                case DataTypeInternalId.Long: sb.AppendLine("(int)node." + nodeDef.NameOfInternalIdProperty + ";"); break;
                case DataTypeInternalId.String: sb.AppendLine("int.Parse(node." + nodeDef.NameOfInternalIdProperty + ");"); break;
                default: throw new Exception("Unknown datatype of public id: " + nodeDef.DataTypeOfPublicId);
            }
        } else {
            sb.AppendLine("int uid = 0;");
        }
        sb.AppendLine("if(uid == 0 && gid == Guid.Empty) gid = Guid.NewGuid();"); // ensure that at least one gid is set
    }
    // The node made of the values, and the related objects of "node" that are written with it.
    internal static void AppendNodeAndRelated(StringBuilder sb, NodeTypeModel nodeDef, string values) {
        void helper(string name, string? prop, string val, string typeDec = "var") =>
            sb.AppendLine($"{typeDec} {name} = {(string.IsNullOrEmpty(prop) ? val : $"node.{prop}")};");

        helper("createdUtc", nodeDef.NameOfCreatedUtcProperty, "DateTime.MinValue");
        helper("changedUtc", nodeDef.NameOfChangedUtcProperty, "DateTime.UtcNow");

        sb.Append("var nodeData = new " + typeof(NodeData).Namespace + "." + nameof(NodeData) + "(");
        sb.Append("gid, uid, " + CodeUtils.GuidName(nodeDef.Id));
        sb.Append(", createdUtc, changedUtc, " + values);
        sb.Append(", null");
        sb.AppendLine(");");

        sb.AppendLine("if(related!=null){");
        foreach (var p in nodeDef.AllProperties.Values.Where(p => !p.Internal && p is RelationPropertyModel relProp && relProp.RelationValueType != RelationValueType.Native)) {
            sb.AppendLine("if(node." + p.CodeName + " != null) related.Add(" + CodeUtils.GuidName(p.Id) + ", node, node." + p.CodeName + ");");
        }
        sb.AppendLine("}");

        sb.AppendLine("return nodeData;");
    }
    // Whether the member a class holds a property in is of the type of the property's field. The model builder sees
    // to it for a model read from classes; a class without one found here is generated from the model.
    static bool memberIsOfFieldType(Type? clrType, PropertyModel p, ValueKind kind) {
        if (clrType == null) return true;
        Type? member;
        try {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            member = clrType.GetProperty(p.CodeName, flags)?.PropertyType ?? clrType.GetField(p.CodeName, flags)?.FieldType;
        } catch (AmbiguousMatchException) {
            return false;
        }
        if (member == null) return true;
        return kind switch {
            ValueKind.Bool => member == typeof(bool),
            ValueKind.Int32 => member == typeof(int),
            ValueKind.Int64 => member == typeof(long),
            ValueKind.Double => member == typeof(double),
            ValueKind.Single => member == typeof(float),
            ValueKind.Decimal => member == typeof(decimal),
            ValueKind.Guid => member == typeof(Guid),
            ValueKind.DateTime => member == typeof(DateTime),
            ValueKind.DateTimeOffset => member == typeof(DateTimeOffset),
            ValueKind.TimeSpan => member == typeof(TimeSpan),
            ValueKind.GeoCoordinate => member == typeof(GeoCoordinate),
            ValueKind.String => member == typeof(string),
            ValueKind.StringArray => member == typeof(string[]),
            ValueKind.GuidArray => member == typeof(Guid[]),
            ValueKind.Int32Array => member.IsArray && member.GetElementType()!.IsEnum,
            ValueKind.ByteArray => member == typeof(byte[]),
            ValueKind.SingleArray => member == typeof(float[]),
            _ => false,
        };
    }
    static void generate_GetCreatedType(StringBuilder sb, NodeTypeModel nodeDef, Datamodel dm) {
        string typeName;
        if (nodeDef.IsInterface) {
            typeName = InterfaceGen.ClassName(nodeDef);
        } else {
            var nsp = nodeDef.Namespace ?? string.Empty;
            typeName = string.IsNullOrEmpty(nsp) ? nodeDef.CodeName : nsp + "." + nodeDef.CodeName;
        }
        sb.Append("public Type " + nameof(IValueMapper.GetCreatedType) + "(){ return typeof(" + typeName + ");}");
    }
    static void generate_NodeDataToObject(StringBuilder sb, NodeTypeModel nodeDef, Datamodel dm) {

        sb.Append("public object " + nameof(IValueMapper.NodeDataToObject) + "(");
        sb.Append(typeof(INodeDataExternal).Namespace + "." + nameof(INodeDataExternal) + " nodeData, ");
        sb.Append(typeof(NodeStore).Namespace + "." + nameof(NodeStore) + " store,");
        sb.Append(typeof(PropertyPath).Namespace + "." + nameof(PropertyPath) + "? propertyPath");
        sb.AppendLine("){");
        if (nodeDef.IsInterface) {
            // propertyPath is passed on so that the object can address its own properties, needed by file values
            sb.AppendLine("return new " + InterfaceGen.ClassName(nodeDef) + "(store, nodeData, propertyPath);");
            sb.AppendLine("}");
            return;
        }
        sb.AppendLine("var relations = nodeData." + nameof(INodeDataExternal.Relations) + ";");
        {
            var nsp = nodeDef.Namespace ?? string.Empty;
            var classTypeName = string.IsNullOrEmpty(nsp) ? nodeDef.CodeName : nsp + "." + nodeDef.CodeName;
            if (DatamodelSourceLoader.FindBackingClrType(nodeDef.FullName) is { IsAbstract: true }) {
                // an abstract class has no objects, and no node is of its type: the store refuses to make one (IsAbstract)
                sb.AppendLine("throw new System.InvalidOperationException(\"" + nodeDef.FullName + " is an abstract class: no node is of its type, only of the types inheriting from it. \");");
                sb.AppendLine("}");
                return;
            }
            sb.AppendLine("var obj = new " + classTypeName + "();");
            if (!string.IsNullOrEmpty(nodeDef.NameOfPublicIdProperty)) {
                sb.Append("obj." + nodeDef.NameOfPublicIdProperty + " = ");
                switch (nodeDef.DataTypeOfPublicId) {
                    case DataTypePublicId.Guid: sb.AppendLine("nodeData." + nameof(INodeDataExternal.Id) + ";"); break;
                    case DataTypePublicId.String: sb.AppendLine("nodeData." + nameof(INodeDataExternal.Id) + ".ToString();"); break;
                    default: throw new Exception("Unknown datatype of public id: " + nodeDef.DataTypeOfPublicId);
                }
            }
            if (!string.IsNullOrEmpty(nodeDef.NameOfInternalIdProperty)) {
                sb.Append("obj." + nodeDef.NameOfInternalIdProperty + " = ");
                switch (nodeDef.DataTypeOfInternalId) {
                    case DataTypeInternalId.Int: sb.AppendLine("(int)nodeData." + nameof(INodeDataExternal.__Id) + ";"); break;
                    case DataTypeInternalId.Long: sb.AppendLine("(long)nodeData." + nameof(INodeDataExternal.__Id) + ";"); break;
                    case DataTypeInternalId.String: sb.AppendLine("nodeData." + nameof(INodeDataExternal.__Id) + ".ToString();"); break;
                    default: throw new Exception("Unknown datatype of public id: " + nodeDef.DataTypeOfPublicId);
                }
            }
            void h1(string? name, string? prop) {
                if (!string.IsNullOrEmpty(name))
                    sb.AppendLine("obj." + name + " = nodeData." + prop + ";");
            }
            h1(nodeDef.NameOfCreatedUtcProperty, nameof(INodeDataExternal.CreatedUtc));
            h1(nodeDef.NameOfChangedUtcProperty, nameof(INodeDataExternal.ChangedUtc));
            h1(nodeDef.NameOfAddressProperty, nameof(INodeDataExternal.Address));

            if (!string.IsNullOrEmpty(nodeDef.NameOfMetaProperty)) {
                sb.AppendLine("obj." + nodeDef.NameOfMetaProperty + " = new " + typeof(NodeMeta).Namespace + "." + nameof(NodeMeta) + "(nodeData);");
            }
        }
        var valuesType = TypedValuesGen.FullClassName(nodeDef);
        var slots = TypedValuesGen.Slots(nodeDef).ToDictionary(s => s.property.Id);
        var withRelations = typeof(NodeDataWithRelations).Namespace + "." + nameof(NodeDataWithRelations);
        // the fields of the node's typed values; a node holding its values another way is read into new ones
        sb.AppendLine("var tv = " + typeof(TypedValues).FullName + "." + nameof(TypedValues.Of) + "<" + valuesType + ">(nodeData);");
        foreach (var p in nodeDef.AllProperties.Values.Where(p => !p.Internal)) {
            var pIdName = CodeUtils.GuidName(p.Id);
            var member = "obj." + p.CodeName;
            if (p.PropertyType == PropertyType.Relation) {
                if (p is not RelationPropertyModel rp) throw new Exception("PropertyModel " + p.ToString() + " is not a RelationPropertyModel.");
                var relation = dm.Relations[rp.RelationId];
                var nodeType = dm.FindFirstCommonBase(rp.FromTargetToSource ? relation.SourceTypes : relation.TargetTypes);
                if (rp.RelationValueType == RelationValueType.Native) {
                    if (rp.IsMany) { // Native many relation
                        sb.AppendLine("if(relations." + nameof(IRelations.TryGetManyRelation) + "(" + pIdName + ", out var v" + pIdName + ")){");
                    } else { // Native one relation
                        sb.AppendLine(withRelations + " v" + pIdName + " = null;");
                        sb.AppendLine("bool? v" + pIdName + "_IsSet = false;");
                        sb.AppendLine("relations." + nameof(IRelations.LookUpOneRelation) + "(" + pIdName + ", out var v" + pIdName + "_Included, ref v" + pIdName + ", ref v" + pIdName + "_IsSet);");
                        sb.AppendLine("if(v" + pIdName + "_Included){");
                    }
                    { // If included:
                        sb.Append(member + ".");
                        if (rp.IsMany) {
                            sb.Append(nameof(IManyProperty.Initialize));
                            var relVal = "(" + withRelations + "[])v" + pIdName;
                            sb.AppendLine("(store, nodeData." + nameof(INodeDataExternal.Id) + ", " + pIdName + ", " + relVal + ");");
                        } else {
                            sb.Append(nameof(IOneProperty.Initialize));
                            var relVal = "(" + withRelations + ")v" + pIdName;
                            sb.AppendLine("(store, nodeData." + nameof(INodeDataExternal.Id) + ", " + pIdName + ", " + relVal + ", true);"); // Fix: isSet is always true....
                        }
                        sb.AppendLine("");
                    }
                    sb.AppendLine("}else{");
                    { // If not included:
                        sb.Append(member + ".");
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
                } else if (rp.IsMany) { // non-native many relation
                    sb.AppendLine("if(relations." + nameof(IRelations.TryGetManyRelation) + "(" + pIdName + ", out var v" + pIdName + ")) {");
                    sb.Append(member + " = ");
                    var input = withRelations + "[])v" + pIdName;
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
                } else { // non-native one relation
                    sb.Append("if(relations." + nameof(IRelations.TryGetOneRelation) + "(" + pIdName + ", out var v" + pIdName + ") && v" + pIdName + "!=null) ");
                    sb.Append(member + " = ");
                    sb.Append("store.Get<" + nodeType + ">((" + typeof(INodeDataExternal).Namespace + "." + nameof(INodeDataExternal) + ")v" + pIdName + ");");
                }
                continue;
            }
            if (!slots.TryGetValue(p.Id, out var s)) throw new Exception("The property " + p.CodeName + " of " + nodeDef.FullName + " has no field in the typed values of its type. ");
            var field = "tv." + pIdName;
            var has = "tv." + nameof(TypedValues.Has) + "(" + s.slot + ")";
            if (p is EmbeddedPropertyModel { EmbeddedValueType: EmbeddedValueType.InnerNodeList or EmbeddedValueType.InnerNode } list) {
                // an Embedded<T> or EmbeddedOne<T> is getter-only (the model builder refuses a setter), so the
                // instance the class made is filled rather than replaced
                var innerTypeMapName = typeof(InnerNodeDataMap<object>).Namespace + "." + nameof(InnerNodeDataMap<object>) + "<" + CodeUtils.GetInnerPropertyKeyPropertyTypeName(list, dm) + ">";
                sb.AppendLine("{");
                sb.AppendLine("var target = " + member + ";");
                sb.AppendLine("if(target == null) throw new Exception(\"The embedded property " + nodeDef.CodeName + "." + p.CodeName + " is null. Initialise it where it is declared: { get; } = " + (list.EmbeddedValueType == EmbeddedValueType.InnerNode ? "new()" : "[]") + ";\");");
                sb.AppendLine("var v = " + field + ";");
                sb.AppendLine("if(v != null) target." + nameof(EmbeddedMap<object, object>.Initialize) + "((" + innerTypeMapName + ")v, store.Mapper);");
                sb.AppendLine("else target." + nameof(EmbeddedMap<object, object>.Clear) + "();");
                sb.AppendLine("}");
            } else if (p.PropertyType == PropertyType.Embedded) {
                var keyType = CodeUtils.GetInnerPropertyKeyPropertyTypeName((EmbeddedPropertyModel)p, dm);
                var innerTypeMapName = typeof(InnerNodeDataMap<object>).Namespace + "." + nameof(InnerNodeDataMap<object>) + "<" + keyType + ">";
                sb.AppendLine("{");
                sb.AppendLine("var v = " + field + ";");
                sb.AppendLine("if(v != null) " + member + " = new((" + innerTypeMapName + ")v, store.Mapper);");
                sb.AppendLine("else " + member + " = [];");
                sb.AppendLine("}");
            } else if (p.PropertyType == PropertyType.Reference) {
                if (p is not ReferencePropertyModel refP) throw new Exception("PropertyModel " + p.ToString() + " is not a ReferencePropertyModel.");
                if (refP.ReferenceValueType == ReferenceValueType.Wrapper) {
                    sb.AppendLine("{");
                    sb.AppendLine(typeof(Guid).FullName + " vT = " + typeof(Guid).FullName + "." + nameof(Guid.Empty) + ";");
                    sb.AppendLine(withRelations + "? reference = null; ");
                    sb.AppendLine("if(" + has + "){");
                    sb.AppendLine("vT = " + field + ";");
                    sb.AppendLine("if(relations." + nameof(IRelations.TryGetReference) + "(" + pIdName + ", out var r)) reference = r; ");
                    sb.AppendLine("}");
                    sb.AppendLine(member + "." + nameof(IReference.Initialize) + "(store, vT, reference);");
                    sb.AppendLine("}");
                } else { // plain node-typed member, only populated when preloaded
                    var nodeType = CodeUtils.CommonBaseWithClrType(dm, refP.NodeTypes, "reference property " + p.CodeName).FullName;
                    sb.AppendLine("{");
                    sb.AppendLine("if(relations." + nameof(IRelations.TryGetReference) + "(" + pIdName + ", out var r) && r != null) " + member + " = store.Get<" + nodeType + ">((" + typeof(INodeDataExternal).Namespace + "." + nameof(INodeDataExternal) + ")r);");
                    sb.AppendLine("}");
                }
            } else if (p.PropertyType == PropertyType.References) {
                if (p is not ReferencesPropertyModel refsP) throw new Exception("PropertyModel " + p.ToString() + " is not a ReferencesPropertyModel.");
                if (refsP.ReferenceValueType == ReferenceValueType.Wrapper) {
                    sb.AppendLine("{");
                    sb.AppendLine("var vT = " + field + ";");
                    sb.AppendLine(withRelations + "[]? references = null; ");
                    sb.AppendLine("if(vT == null) vT = " + typeof(Array).FullName + "." + nameof(Array.Empty) + "<" + typeof(Guid).FullName + ">();");
                    sb.AppendLine("else if(relations." + nameof(IRelations.TryGetReferences) + "(" + pIdName + ", out var r)) references = r; ");
                    sb.AppendLine(member + "." + nameof(IReferences.Initialize) + "(store, vT, references);");
                    sb.AppendLine("}");
                } else { // plain collection of node-typed members, only populated when preloaded
                    var nodeType = CodeUtils.CommonBaseWithClrType(dm, refsP.NodeTypes, "references property " + p.CodeName).FullName;
                    sb.AppendLine("{");
                    sb.Append("if(relations." + nameof(IRelations.TryGetReferences) + "(" + pIdName + ", out var r) && r != null) ");
                    sb.Append(member + " = store." + nameof(NodeStore.GetRelated) + "<" + nodeType + ">(r)");
                    if (refsP.ReferenceValueType == ReferenceValueType.Array) {
                        sb.AppendLine(".ToArray();");
                    } else if (refsP.ReferenceValueType == ReferenceValueType.List || refsP.ReferenceValueType == ReferenceValueType.Collection) {
                        sb.AppendLine(".ToList();");
                    } else {
                        sb.AppendLine(";"); // IEnumerable
                    }
                    sb.AppendLine("}");
                }
            } else if (p.PropertyType == PropertyType.File) {
                var fileValueName = typeof(FileValue).Namespace + "." + nameof(FileValue);
                sb.AppendLine("{");
                sb.AppendLine("var nodePath = propertyPath == null ? new(nodeData.Id) : propertyPath." + nameof(PropertyPath.CreatePathToInnerNode) + "(nodeData.Id);");
                sb.AppendLine("var filePropertyPath = nodePath." + nameof(NodePath.CreatePropertyPath) + "(" + pIdName + ");");
                sb.AppendLine("var fv = " + field + ";");
                sb.AppendLine("if (fv != null) " + member + " = " + fileValueName + "." + nameof(FileValue.CopyAndEnsurePropertyPath) + "(fv, filePropertyPath);");
                sb.AppendLine("else " + member + " = " + fileValueName + "." + nameof(FileValue.CreateEmptyWithPropertyPath) + "(filePropertyPath);");
                sb.AppendLine("}");
            } else if (p.PropertyType == PropertyType.Password) {
                // the object's own copy, which can verify and read the password with the store's keys and be
                // changed without changing what the store holds
                var passwordValueName = typeof(PasswordValue).FullName;
                sb.AppendLine("{");
                sb.AppendLine("var pv = " + field + ";");
                sb.AppendLine("if (pv != null) " + member + " = " + passwordValueName + "." + nameof(PasswordValue.CopyForReader) + "(pv, store." + nameof(NodeStore.Datastore) + "." + nameof(DataStores.IDataStore.Passwords) + ");");
                sb.AppendLine("else " + member + " = " + passwordValueName + "." + nameof(PasswordValue.Empty) + ";");
                sb.AppendLine("}");
            } else if (p is EnumArrayPropertyModel enumArrayP) {
                // stored as a true int[]: convert element-wise so the object holds a real
                // enum-typed array (a covariance cast would leave the runtime type int[])
                sb.AppendLine("{");
                sb.AppendLine("var vi = " + field + ";");
                sb.AppendLine("if(vi != null){");
                sb.AppendLine("var vt = new " + enumArrayP.FullEnumTypeName + "[vi.Length];");
                sb.AppendLine("for(var n = 0; n < vi.Length; n++) vt[n] = (" + enumArrayP.FullEnumTypeName + ")vi[n];");
                sb.AppendLine(member + " = vt;");
                sb.AppendLine("} else {");
                sb.AppendLine(member + " = " + p.GetDefaultValueAsCode() + ";");
                sb.AppendLine("}");
                sb.AppendLine("}");
            } else if (p is StringPropertyModel sp && (sp.StringType == StringValueType.HTML || sp.StringType == StringValueType.Markdown)) {
                // HTML/Markdown values are stored with internal rdb: link tokens; reads emit current public URLs
                sb.AppendLine("{ var v = " + field + "; " + member + " = v != null ? store." + nameof(NodeStore.ExternalizeContentLinks) + "(v)! : " + CodeUtils.DefaultAsCode(nodeDef, p) + "; }");
            } else if (s.kind < ValueKind.Utf8) {
                var cast = p is IntegerPropertyModel { IsEnum: true } ? "(" + CodeUtils.GetTypeName(p, dm) + ")" : "";
                sb.AppendLine(member + " = " + has + " ? " + cast + field + " : " + CodeUtils.DefaultAsCode(nodeDef, p) + ";");
            } else {
                var defaultCode = CodeUtils.DefaultAsCode(nodeDef, p);
                sb.AppendLine(member + " = " + field + (defaultCode == "null" ? "" : " ?? " + defaultCode) + ";");
            }
        }
        sb.AppendLine("return obj;");
        sb.AppendLine("}"); // end method
    }
    static void generate_TryGetId(StringBuilder sb, NodeTypeModel nodeDef, Datamodel datamodel) {
        var nsp = nodeDef.Namespace ?? string.Empty;
        var classTypeName = string.IsNullOrEmpty(nsp) ? nodeDef.CodeName : nsp + "." + nodeDef.CodeName;

        sb.AppendLine("public bool " + nameof(IValueMapper.TryGetIdGuidAndCreateIfPossible) + "(object obj, out Guid id){");
        sb.AppendLine("var node = (" + classTypeName + ")obj;");
        if (!string.IsNullOrEmpty(nodeDef.NameOfPublicIdProperty)) {
            sb.Append("id = ");
            switch (nodeDef.DataTypeOfPublicId) {
                case DataTypePublicId.Guid: sb.AppendLine("node." + nodeDef.NameOfPublicIdProperty + ";"); break;
                case DataTypePublicId.String: sb.AppendLine("string.IsNullOrEmpty(node." + nodeDef.NameOfPublicIdProperty + ") ? Guid.Empty: Guid.Parse(node." + nodeDef.NameOfPublicIdProperty + ");"); break;
                default: throw new Exception("Unknown datatype of public id: " + nodeDef.DataTypeOfPublicId);
            }
            sb.AppendLine("if(id == Guid.Empty){");
            sb.AppendLine("  id = Guid.NewGuid();");
            switch (nodeDef.DataTypeOfPublicId) {
                case DataTypePublicId.Guid: sb.AppendLine("  node." + nodeDef.NameOfPublicIdProperty + " = id;"); break;
                case DataTypePublicId.String: sb.AppendLine("  node." + nodeDef.NameOfPublicIdProperty + " = id.ToString();"); break;
                default: throw new Exception("Unknown datatype of public id: " + nodeDef.DataTypeOfPublicId);
            }
            sb.AppendLine("}");
            sb.AppendLine("return true;");
        } else {
            sb.AppendLine("id = Guid.Empty;");
            sb.AppendLine("return false;");
        }
        sb.AppendLine("}");

        sb.AppendLine("public bool " + nameof(IValueMapper.TryGetIdGuid) + "(object obj, out Guid id){");
        sb.AppendLine("var node = (" + classTypeName + ")obj;");
        if (!string.IsNullOrEmpty(nodeDef.NameOfPublicIdProperty)) {
            sb.Append("id = ");
            switch (nodeDef.DataTypeOfPublicId) {
                case DataTypePublicId.Guid: sb.AppendLine("node." + nodeDef.NameOfPublicIdProperty + ";"); break;
                case DataTypePublicId.String: sb.AppendLine("string.IsNullOrEmpty(node." + nodeDef.NameOfPublicIdProperty + ") ? Guid.Empty: Guid.Parse(node." + nodeDef.NameOfPublicIdProperty + ");"); break;
                default: throw new Exception("Unknown datatype of public id: " + nodeDef.DataTypeOfPublicId);
            }
            sb.AppendLine("if(id == Guid.Empty) return false;");
            sb.AppendLine("return true;");
        } else {
            sb.AppendLine("id = Guid.Empty;");
            sb.AppendLine("return false;");
        }
        sb.AppendLine("}");

        sb.AppendLine("public bool " + nameof(IValueMapper.TryGetIdUInt) + "(object obj, out int id){");
        sb.AppendLine("var node = (" + classTypeName + ")obj;");
        if (!string.IsNullOrEmpty(nodeDef.NameOfInternalIdProperty)) {
            sb.Append("id = ");
            switch (nodeDef.DataTypeOfInternalId) {
                case DataTypeInternalId.Int: sb.AppendLine("(int)node." + nodeDef.NameOfInternalIdProperty + ";"); break;
                case DataTypeInternalId.Long: sb.AppendLine("(int)node." + nodeDef.NameOfInternalIdProperty + ";"); break;
                case DataTypeInternalId.String: sb.AppendLine("int.Parse(node." + nodeDef.NameOfInternalIdProperty + ");"); break;
                default: throw new Exception("Unknown datatype of public id: " + nodeDef.DataTypeOfPublicId);
            }
            sb.AppendLine("return true;");
        } else {
            sb.AppendLine("id = 0;");
            sb.AppendLine("return false;");
        }
        sb.AppendLine("}");


    }
}