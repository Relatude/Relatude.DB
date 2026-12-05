using Relatude.DB.Common;
using Relatude.DB.Datamodels;
using Relatude.DB.Datamodels.Properties;
namespace Relatude.DB.Serialization;

public static partial class FromBytes {
    // NodeData
    public static INodeDataInternal NodeData(Datamodel datamodel, Stream stream, PropertyPath? propertyPath) { // Reading

        // reading header:
        var guid = stream.ReadGuid();
        var __id = (int)stream.ReadUInt();
        if (__id != 0) { // special handling of older version: ( wasting 4 bytes for version info )
            return read_Legacy_0(datamodel, stream, guid, __id);
        }
        var version = (NodeDataStorageVersions)stream.ReadInt();
        __id = (int)stream.ReadUInt(); // casting remains from older format, too much hassle to change now
        var nodeTypeId = stream.ReadGuid();

        return version switch {
            NodeDataStorageVersions.Legacy1 => read_Legacy_1(datamodel, stream, guid, __id, nodeTypeId),
            //NodeDataStorageVersions.l => read_NodeData_Legacy2(datamodel, stream, guid, __id, nodeTypeId),
            NodeDataStorageVersions.NodeData => read_NodeData(datamodel, stream, guid, __id, nodeTypeId, propertyPath),
            NodeDataStorageVersions.RevisionContainer => read_NodeDataRevisions(datamodel, stream, guid, __id, nodeTypeId),
            _ => throw new NotSupportedException("NodeData version " + version + " is not supported. "),
        };
    }
    static NodeData read_Legacy_0(Datamodel datamodel, Stream stream, Guid guid, int __id) {
        var nodeTypeId = stream.ReadGuid();
        var collectionId = stream.ReadGuid();
        var lcid = stream.ReadInt();
        var derivedFromLCID = stream.ReadInt();
        var readAccess = stream.ReadGuid();
        var writeAccess = stream.ReadGuid();
        var createdUtc = stream.ReadDateTime();
        var changedUtc = stream.ReadDateTime();
        var valueCount = stream.ReadInt();
        var valueCount2 = stream.ReadInt();
        if (valueCount != valueCount2 || valueCount < 0 || valueCount > 10000) throw new Exception("Binary data corruption. ");
        var nodePath = new NodePath(new NodeKey(guid, __id));
        var values = readValues(datamodel, stream, nodeTypeId, nodePath, valueCount);
        return new NodeData(guid, __id, nodeTypeId, createdUtc, changedUtc, values, null);
    }
    static NodeData read_Legacy_1(Datamodel datamodel, Stream stream, Guid guid, int __id, Guid nodeTypeId) {
        var createdUtc = stream.ReadDateTime();
        var changedUtc = stream.ReadDateTime();
        var valueCount = stream.ReadInt();
        if (valueCount > 10000) throw new Exception("Binary data corruption. ");
        var nodePath = new NodePath(new NodeKey(guid, __id));
        var values = readValues(datamodel, stream, nodeTypeId, nodePath, valueCount);
        return new NodeData(guid, __id, nodeTypeId, createdUtc, changedUtc, values, null);
    }
    static NodeDataRevision read_NodeDataRevision(Datamodel datamodel, Stream stream, Guid guid, int __id, Guid nodeTypeId) {
        var revisionGuid = stream.ReadGuid();
        var createdUtc = stream.ReadDateTime();
        var changedUtc = stream.ReadDateTime();
        stream.ReadStringOrNull(); // the display name nodes once had
        string? address = stream.ReadStringOrNull();

        // Node data meta:
        var metaArray = stream.ReadByteArray();
        var meta = IInnerNodeMeta.FromBytes(metaArray);

        // Node data properties
        var valueCount = stream.ReadInt();
        if (valueCount > 10000) throw new Exception("Binary data corruption. ");
        var nodePath = new NodePath(new NodeKey(guid, __id));
        var values = readValues(datamodel, stream, nodeTypeId, nodePath, valueCount);

        var newNodeData = new NodeDataRevision(guid, __id, nodeTypeId, createdUtc, changedUtc, values, meta, revisionGuid);
        return newNodeData;
    }
    static NodeData read_NodeData(Datamodel datamodel, Stream stream, Guid guid, int __id, Guid nodeTypeId, PropertyPath? propertyPath) {
        var createdUtc = stream.ReadDateTime();
        var changedUtc = stream.ReadDateTime();
        stream.ReadStringOrNull(); // the display name nodes once had
        string? address = stream.ReadStringOrNull();

        // Node data meta:
        var metaArray = stream.ReadByteArray();
        var meta = IInnerNodeMeta.FromBytes(metaArray);

        // Node data properties
        var valueCount = stream.ReadInt();
        if (valueCount > 10000) throw new Exception("Binary data corruption. ");
        var nodePath = propertyPath == null ? new NodePath(new NodeKey(guid, __id)) : propertyPath.CreatePathToInnerNode(guid);
        var values = readValues(datamodel, stream, nodeTypeId, nodePath, valueCount);

        return new NodeData(guid, __id, nodeTypeId, createdUtc, changedUtc, values, meta);
    }
    static NodeDataRevisions read_NodeDataRevisions(Datamodel datamodel, Stream stream, Guid guid, int __id, Guid nodeTypeId) {
        var versionCount = stream.ReadInt();
        if (versionCount < 0 || versionCount > 10000) throw new Exception("Binary data corruption. ");
        var versions = new NodeDataRevision[versionCount];
        for (int v = 0; v < versionCount; v++) {
            versions[v] = read_NodeDataRevision(datamodel, stream, guid, __id, nodeTypeId);
        }
        return new(guid, __id, nodeTypeId, versions);
    }

    // a value stored under a former property (NodeTypeModel.FormerPropertyIds) is read as the property it became
    static Guid readAs(NodeTypeModel nodeType, Guid id, out bool former) {
        former = nodeType.AllFormerPropertyIds.TryGetValue(id, out var now);
        return former ? now : id;
    }
    // a value the node holds under the property itself wins over a former one, read before or after it
    static void addValue(Properties<object> values, NodeTypeModel nodeType, Guid id, bool former, object value) {
        if (nodeType.AllFormerPropertyIds.Count == 0) values.Add(id, value);
        else if (!former) values.SetOrRemoveIfNull(id, value);
        else if (!values.ContainsKey(id)) values.Add(id, value);
    }
    // the stored values of properties the type has, each forced to its property's type, then the defaults of the rest
    static NodeValues readValues(Datamodel datamodel, Stream stream, Guid nodeTypeId, NodePath nodePath, int valueCount) {
        if (!datamodel.NodeTypes.TryGetValue(nodeTypeId, out var nodeType)) {
            nodeType = datamodel.NodeTypes[NodeConstants.BaseNodeTypeId]; // fallback if unknown
        } else if (datamodel.ValueFactories is { } factories && factories.TryGetValue(nodeTypeId, out var factory)) {
            return readTypedValues(datamodel, stream, nodeType, factory, nodePath, valueCount);
        }
        var values = new Properties<object>(valueCount);
        var allProps = nodeType.AllProperties;
        // adding only valid props and force type if needed, adding default for missing:
        for (int i = 0; i < valueCount; i++) {
            var id = readAs(nodeType, stream.ReadGuid(), out var former);
            var propType = (PropertyType)stream.ReadUInt();
            var bytes = stream.ReadByteArray();
            if (datamodel.Properties.TryGetValue(id, out var propDef)) {
                var value = toPropertyValue(bytes, propType, datamodel, propDef, nodePath);
                if (allProps.ContainsKey(id)) {
                    value = forceValueType(propDef.PropertyType, value);
                    if (value != null) addValue(values, nodeType, id, former, value);
                }
            }
        }
        if (allProps.Count > values.Count) {
            foreach (var (property, shared) in nodeType.GetDefaultsOfMissing()) {
                if (!values.ContainsKey(property.Id)) values.Add(property.Id, shared ?? nodeType.GetDefaultValue(property));
            }
        }
        return new GenericValues(values);
    }
    static TypedValues readTypedValues(Datamodel datamodel, Stream stream, NodeTypeModel nodeType, TypedValuesFactory factory, NodePath nodePath, int valueCount) {
        var values = factory.Create();
        var shape = factory.Shape;
        for (int i = 0; i < valueCount; i++) {
            var id = readAs(nodeType, stream.ReadGuid(), out var former);
            var propType = (PropertyType)stream.ReadUInt();
            var bytes = stream.ReadByteArray();
            var slot = shape.SlotOf(id);
            if (slot < 0) { // no field of the type: read as the generic values are, and held only if the type has the property
                if (datamodel.Properties.TryGetValue(id, out var propDef)) {
                    var value = toPropertyValue(bytes, propType, datamodel, propDef, nodePath);
                    if (nodeType.AllProperties.ContainsKey(id)) {
                        value = forceValueType(propDef.PropertyType, value);
                        if (value == null) continue;
                        if (former) values.Add(id, value);
                        else values.Set(id, value);
                    }
                }
                continue;
            }
            if (former && values.Contains(id)) continue; // a value the node holds under the property itself wins
            var property = factory.Properties[slot];
            if (propType == property.PropertyType && setField(values, slot, shape.Kinds[slot], bytes)) continue;
            var forced = forceValueType(property.PropertyType, toPropertyValue(bytes, propType, datamodel, property, nodePath));
            if (forced != null) values.Set(slot, forced);
        }
        factory.AddDefaults(values);
        return values;
    }
    // a value stored as the type of its field goes straight into it, with no object made of it
    static bool setField(TypedValues values, int slot, ValueKind kind, byte[] bytes) {
        switch (kind) {
            case ValueKind.Bool: values.SetBool(slot, BitConverter.ToBoolean(bytes)); return true;
            case ValueKind.Int32: values.SetInt32(slot, BitConverter.ToInt32(bytes)); return true;
            case ValueKind.Int64: values.SetInt64(slot, BitConverter.ToInt64(bytes)); return true;
            case ValueKind.Double: values.SetDouble(slot, BitConverter.ToDouble(bytes)); return true;
            case ValueKind.Single: values.SetSingle(slot, BitConverter.ToSingle(bytes)); return true;
            case ValueKind.Decimal: values.SetDecimal(slot, DecimalPropertyModel.ToDecimal(bytes)); return true;
            case ValueKind.Guid: values.SetGuid(slot, new Guid(bytes)); return true;
            case ValueKind.DateTime: values.SetDateTime(slot, new DateTime(BitConverter.ToInt64(bytes), DateTimeKind.Utc)); return true;
            case ValueKind.DateTimeOffset: values.SetDateTimeOffset(slot, DateTimeOffsetPropertyModel.GetValue(bytes)); return true;
            case ValueKind.TimeSpan: values.SetTimeSpan(slot, new TimeSpan(BitConverter.ToInt64(bytes))); return true;
            case ValueKind.GeoCoordinate: values.SetGeoCoordinate(slot, GeoCoordinatePropertyModel.GetValue(bytes)); return true;
            case ValueKind.Utf8: values.SetUtf8(slot, bytes); return true;
            default: return false;
        }
    }
    static object toPropertyValue(byte[] bytes, PropertyType propType, Datamodel datamodel, PropertyModel propDef, NodePath parent) {
        return propType switch {
            PropertyType.String => RelatudeDBGlobals.Encoding.GetString(bytes),
            PropertyType.Integer => BitConverter.ToInt32(bytes),
            PropertyType.Long => BitConverter.ToInt64(bytes),
            PropertyType.Guid => new Guid(bytes),
            PropertyType.DateTime => new DateTime(BitConverter.ToInt64(bytes), DateTimeKind.Utc),
            PropertyType.DateTimeOffset => DateTimeOffsetPropertyModel.GetValue(bytes),
            PropertyType.Boolean => NodeValues.Boxed(BitConverter.ToBoolean(bytes)),
            PropertyType.Decimal => DecimalPropertyModel.ToDecimal(bytes),
            PropertyType.StringArray => StringArrayPropertyModel.GetValue(bytes),
            PropertyType.GuidArray => GuidArrayPropertyModel.GetValue(bytes),
            PropertyType.References => GuidArrayPropertyModel.GetValue(bytes),
            PropertyType.EnumArray => EnumArrayPropertyModel.GetValue(bytes),
            PropertyType.GeoCoordinate => GeoCoordinatePropertyModel.GetValue(bytes),
            PropertyType.Double => BitConverter.ToDouble(bytes),
            PropertyType.Float => BitConverter.ToSingle(bytes),
            PropertyType.TimeSpan => new TimeSpan(BitConverter.ToInt64(bytes)),
            PropertyType.File => FilePropertyModel.GetValue(bytes, parent.CreatePropertyPath(propDef.Id)),
            PropertyType.Password => PasswordPropertyModel.GetValue(bytes),
            PropertyType.ByteArray => bytes,
            PropertyType.FloatArray => FloatArrayPropertyModel.GetValue(bytes),
            PropertyType.Embedded => innerNodesPropertyModelGetValue(bytes, datamodel, (EmbeddedPropertyModel)propDef, parent),
            PropertyType.Reference => new Guid(bytes),
            _ => throw new NotSupportedException("Reading property type " + propType + " is not supported. "),
        };
    }
    private static IInnerNodeDataMap innerNodesPropertyModelGetValue(byte[] bytes, Datamodel datamodel, EmbeddedPropertyModel propDef, NodePath parent) {
        var ms = new MemoryStream(bytes);
        var version = ms.ReadInt();
        if (version != ToBytes.innerNodesPropertyModelGetBytes_VERSION)
            throw new NotSupportedException("Version " + version + " of Embedded property type is not supported. ");
        var count = ms.ReadInt();
        var count2 = ms.ReadInt();
        if (count != count2 || count > 100000 || count < 0) throw new Exception("Binary data corruption. ");
        var nodes = new List<NodeData>(count);
        for (int i = 0; i < count; i++) {
            var nodeDataArray = ms.ReadByteArray();
            try {
                using var nodeMemStr = new MemoryStream(nodeDataArray);
                var nodeData = NodeData(datamodel, nodeMemStr, parent.CreatePropertyPath(propDef.Id)) as NodeData; // recursive ( inner of inner nodes )
                if (nodeData is null) throw new Exception("Internal error. Failed to read inner node data. ");
                nodes.Add(nodeData);
            } catch (Exception ex) { // just skip?...
                throw new Exception("Failed to read inner node data at index " + i + ". ", ex);
            }
        }
        var propertyPath = parent.CreatePropertyPath(propDef.Id);
        return propDef.CreateInnerNodeDataMap(propertyPath, nodes);
    }

    static object? forceValueType(PropertyType valueType, object value) {
        if (value is null) throw new Exception("Internal error. Property values cannot be null. ");
        return valueType switch {
            PropertyType.Boolean => BooleanPropertyModel.ForceValueType(value, out _),
            PropertyType.Decimal => DecimalPropertyModel.ForceValueType(value, out _),
            PropertyType.Integer => IntegerPropertyModel.ForceValueType(value, out _),
            PropertyType.Long => LongPropertyModel.ForceValueType(value, out _),
            PropertyType.String => StringPropertyModel.ForceValueType(value, out _),
            PropertyType.StringArray => StringArrayPropertyModel.ForceValueType(value, out _),
            PropertyType.GuidArray => GuidArrayPropertyModel.ForceValueType(value, out _),
            PropertyType.References => GuidArrayPropertyModel.ForceValueType(value, out _),
            PropertyType.EnumArray => EnumArrayPropertyModel.ForceValueType(value, out _),
            PropertyType.Double => DoublePropertyModel.ForceValueType(value, out _),
            PropertyType.Float => FloatPropertyModel.ForceValueType(value, out _),
            PropertyType.Guid => GuidPropertyModel.ForceValueType(value, out _),
            PropertyType.DateTime => DateTimePropertyModel.ForceValueType(value, out _),
            PropertyType.DateTimeOffset => DateTimeOffsetPropertyModel.ForceValueType(value, out _),
            PropertyType.GeoCoordinate => GeoCoordinatePropertyModel.ForceValueType(value, out _),
            PropertyType.TimeSpan => TimeSpanPropertyModel.ForceValueType(value, out _),
            PropertyType.ByteArray => ByteArrayPropertyModel.ForceValueType(value, out _),
            PropertyType.FloatArray => FloatArrayPropertyModel.ForceValueType(value, out _),
            PropertyType.File => FilePropertyModel.ForceValueType(value, out _),
            // a value stored when the property was of another type is dropped: no text becomes a password by itself
            PropertyType.Password => value as PasswordValue ?? PasswordValue.FromStored(string.Empty),
            PropertyType.Embedded => EmbeddedPropertyModel.ForceValueType(value, out _),
            PropertyType.Reference => ReferencePropertyModel.ForceValueType(value, out _),
           _=> null
            //_ => throw new NotSupportedException("It is not possible to force type \"" + valueType + "\". "),
        };
    }
}
