using Relatude.DB.Common;
using Relatude.DB.Datamodels;
using System.Collections;
using System.Diagnostics.CodeAnalysis;
namespace Relatude.DB.Nodes;

interface IEmbeddedMap {
    PropertyPath? PropertyPath { get; }
}
interface IEmbedded {
}
public class Embedded<TValue> : EmbeddedMap<Guid, TValue>, IEmbedded where TValue : notnull {
    public Embedded() { }
    public Embedded(InnerNodeDataMap<Guid> nodeDataMap, NodeMapper mapper) : base(nodeDataMap, mapper) {
    }
}
public class EmbeddedMap<TKey, TValue> : IEnumerable<TValue>, IEmbeddedMap where TKey : notnull
where TValue : notnull {
    InnerNodeDataMap<TKey>? _nodeDataMap;
    NodeMapper? _mapper;
    List<TValue>? _raw;
    // of a list not read from the store: where it was last written, and the mirrors added to it, each before the item
    // at its index, with the content it shows where the list was given it
    PropertyPath? _writtenAt;
    NodeMapper? _writtenBy;
    List<(int index, NodeData mirror, object? shown)>? _rawMirrors;
    bool _ownsMap; // false when _nodeDataMap may be shared with the data store (cache and queued WAL writes)
    public EmbeddedMap() {
        _raw = [];
    }
    public PropertyPath? PropertyPath => _nodeDataMap?.PropertyPath ?? _writtenAt;
    public EmbeddedMap(InnerNodeDataMap<TKey> nodeDataMap, NodeMapper mapper) {
        _nodeDataMap = nodeDataMap;
        _mapper = mapper;
    }
    /// <summary>
    /// Makes this collection hold what the store read. The mappers call it for an <see cref="Embedded{TValue}"/> on a
    /// class, which is getter-only, so the store fills the collection the class made rather than assigning a new one.
    /// </summary>
    public void Initialize(InnerNodeDataMap<TKey> nodeDataMap, NodeMapper mapper) {
        _nodeDataMap = nodeDataMap;
        _mapper = mapper;
        _raw = null;
        _rawMirrors = null;
        _ownsMap = false;
    }
    void ensureWritableMap() {
        // copy on first write: the wrapped map comes straight from the store's shared node data and
        // must never be mutated through this wrapper (a background WAL flush may be serializing it)
        if (_nodeDataMap != null && !_ownsMap) {
            _nodeDataMap = (InnerNodeDataMap<TKey>)_nodeDataMap.Copy();
            _ownsMap = true;
        }
    }
    public TValue this[TKey key] {
        get {
            if (_nodeDataMap != null && _mapper != null) {
                var nodeData = _nodeDataMap[key];
                return (TValue)_mapper.CreateObjectFromNodeData(nodeData, _nodeDataMap.PropertyPath);
            } else if (_raw != null) {
                throw new InvalidOperationException("Cannot access Embedded by key until node is persisted to datastore. ");
            } else {
                throw new InvalidOperationException("Embedded is not properly initialized. ");
            }
        }
        set {
            if (_nodeDataMap != null && _mapper != null) {
                var nodeData = _mapper.CreateNodeDataFromObject(value, null, _nodeDataMap.PropertyPath);
                if (nodeData is not NodeData nd) throw new ArgumentException("The value must be of type NodeData.");
                if (!EqualityComparer<TKey>.Default.Equals(_nodeDataMap.EvalKey(nd), key)) throw new ArgumentException("The provided key does not match the value key.", nameof(key));
                ensureWritableMap();
                _nodeDataMap[key] = nd;
            } else if (_raw != null) {
                throw new InvalidOperationException("Cannot access Embedded by key until node is persisted to datastore. ");
            } else {
                throw new InvalidOperationException("Embedded is not properly initialized. ");
            }
        }
    }
    public int Count => _raw != null ? _raw.Count + (_rawMirrors?.Count(m => m.shown != null) ?? 0) : _nodeDataMap?.Count ?? 0;
    public bool IsReadOnly => false;
    public void Add(TValue value) {
        if (_raw != null) {
            _raw.Add(value);
            return;
        } else if (_nodeDataMap != null && _mapper != null) {
            var data = _mapper.CreateNodeDataFromObject(value, null, _nodeDataMap.PropertyPath);
            if (data is not NodeData nodeData) throw new ArgumentException("The value must be of type NodeData.");
            ensureWritableMap();
            _nodeDataMap.Add(nodeData);
        } else {
            throw new InvalidOperationException("Embedded is not properly initialized. ");
        }
    }
    /// <summary>
    /// Adds a mirror: an item that shows the content of another node's embedded property, the one given. The content
    /// is kept and edited in that node, and every list holding a mirror of it shows it: read, the item is the content
    /// itself, in the version the reader reads. The node holding the content must be stored first, and its content be
    /// of a type the list takes: a source of any type (IReusableBlock's EmbeddedOne&lt;object&gt;) is checked here.
    /// </summary>
    public void AddMirror<TSource>(EmbeddedOne<TSource> source) where TSource : notnull {
        ArgumentNullException.ThrowIfNull(source);
        var (path, content, mapper) = source.Shown();
        if (!typeof(TValue).IsAssignableFrom(typeof(TSource)) && mapper.CreateObjectFromNodeData(content, path) is not TValue) {
            throw new ArgumentException("The content is not a " + typeof(TValue).Name + ", which is what this list holds. ", nameof(source));
        }
        // as a reader is handed it, so the list shows the content before it is read again; stored, it is the mark alone
        var mirror = content.CopySharingAs(Guid.NewGuid());
        mirror.AddOrUpdate(NodeConstants.SystemMirrorOfPropertyId, markOf(path));
        add(mirror, mapper, path);
    }
    /// <summary>
    /// Adds a mirror of the embedded property at the path, for code without the typed node: <paramref name="nodeType"/>
    /// is the node type of the content it shows.
    /// </summary>
    public void AddMirror(PropertyPath source, Guid nodeType) {
        ArgumentNullException.ThrowIfNull(source);
        add(NodeData.Mirror(Guid.NewGuid(), nodeType, markOf(source)), null, null);
    }
    static Guid[] markOf(PropertyPath source) {
        if (!source.NodePath.NodeKey.HasGuid || source.NodePath.Path.Length > 0) throw new ArgumentException("A mirror shows an embedded property of a node, named by the node's id and the property's: not one of an inner node. ", nameof(source));
        return [source.NodePath.NodeKey.Guid, source.PropertyId];
    }
    void add(NodeData mirror, NodeMapper? shownBy, PropertyPath? shownAt) {
        if (_raw != null) {
            (_rawMirrors ??= []).Add((_raw.Count, mirror, shownBy?.CreateObjectFromNodeData(mirror, shownAt)));
        } else if (_nodeDataMap != null) {
            if (typeof(TKey) != typeof(Guid)) throw new InvalidOperationException("A list keyed by a property of its items cannot hold a mirror: two mirrors of one node would have the same key. ");
            ensureWritableMap();
            _nodeDataMap.Add(mirror);
        } else {
            throw new InvalidOperationException("Embedded is not properly initialized. ");
        }
    }
    /// <summary>
    /// For an item that is a mirror, the node and the embedded property of it whose content the item shows; null for
    /// an item that is the list's own. Of a list read from the store.
    /// </summary>
    public PropertyPath? MirrorOf(TKey key) {
        if (_nodeDataMap == null) throw new InvalidOperationException("Cannot access Embedded by key until node is persisted to datastore. ");
        return _nodeDataMap.TryGetValue(key, out var node) ? node.MirrorOf : null;
    }
    // what a mirror of this list shows: where it is stored, and its first item
    internal (PropertyPath path, NodeData content, NodeMapper mapper) Shown() {
        var path = PropertyPath ?? throw new InvalidOperationException("A mirror shows content that is stored: insert the node holding it first, then add the mirror. ");
        if (_nodeDataMap != null && _mapper != null) {
            foreach (var node in _nodeDataMap) return (path, node, _mapper);
        } else if (_raw is { Count: > 0 } && _writtenBy != null && _writtenBy.CreateNodeDataFromObject(_raw[0], null, path) is NodeData made) {
            return (path, made, _writtenBy);
        }
        throw new InvalidOperationException("The embedded property is empty, so there is nothing for a mirror to show: set its content first. ");
    }
    public void Clear() {
        if (_raw != null) {
            _raw.Clear();
            _rawMirrors = null;
        } else if (_nodeDataMap != null) {
            ensureWritableMap();
            _nodeDataMap.Clear();
        } else {
            throw new InvalidOperationException("Embedded is not properly initialized. ");
        }
    }
    public bool Contains(TKey key) {
        if (_raw != null) {
            throw new InvalidOperationException("Cannot access Embedded by key until node is persisted to datastore. ");
        } else if (_nodeDataMap != null) {
            return _nodeDataMap.ContainsKey(key);
        } else {
            throw new InvalidOperationException("Embedded is not properly initialized. ");
        }
    }
    public IEnumerable<KeyValuePair<TKey, TValue>> KeysAndValues() {
        if (_raw != null) {
            throw new InvalidOperationException("Cannot access Embedded by key until node is persisted to datastore. ");
        } else if (_nodeDataMap != null && _mapper != null) {
            foreach (var node in _nodeDataMap) {
                var key = _nodeDataMap.EvalKey(node);
                var value = (TValue)_mapper.CreateObjectFromNodeData(node, _nodeDataMap.PropertyPath);
                yield return new KeyValuePair<TKey, TValue>(key, value);
            }
        } else {
            throw new InvalidOperationException("Embedded is not properly initialized. ");
        }
    }
    public bool Remove(TKey key) {
        if (_raw != null) {
            throw new InvalidOperationException("Cannot access Embedded by key until node is persisted to datastore. ");
        } else if (_nodeDataMap != null) {
            ensureWritableMap();
            return _nodeDataMap.Remove(key);
        } else {
            throw new InvalidOperationException("Embedded is not properly initialized. ");
        }
    }
    public bool TryGetValue(TKey key, [MaybeNullWhen(false)] out TValue value) {
        if (_raw != null) {
            throw new InvalidOperationException("Cannot access Embedded by key until node is persisted to datastore. ");
        } else if (_nodeDataMap != null && _mapper != null) {
            if (_nodeDataMap.TryGetValue(key, out var node)) {
                value = (TValue)_mapper.CreateObjectFromNodeData(node, _nodeDataMap.PropertyPath);
                return true;
            }
            value = default;
            return false;
        } else {
            throw new InvalidOperationException("Embedded is not properly initialized. ");
        }
    }
    public InnerNodeDataMap<TKey> GetNodeDataMap(PropertyPath propPath, Guid keyPropertyId, NodeMapper mapper) {
        if (_raw != null) {
            var nodeDatas = _raw.Select(r => {
                if (mapper.CreateNodeDataFromObject(r, null, propPath) is not NodeData nd)
                    throw new ArgumentException("The Inner nodes must be of type NodeData and not use revisions etc.");
                return nd;
            }).ToList();
            if (_rawMirrors != null) for (var i = _rawMirrors.Count - 1; i >= 0; i--) nodeDatas.Insert(Math.Min(_rawMirrors[i].index, nodeDatas.Count), _rawMirrors[i].mirror);
            _writtenAt = propPath;
            _writtenBy = mapper;
            return new InnerNodeDataMap<TKey>(propPath, keyPropertyId, nodeDatas);
        } else if (_nodeDataMap != null) {
            _ownsMap = false; // the instance is handed to the data store and may now be shared, next mutation must copy first
            return _nodeDataMap;
        } else {
            throw new InvalidOperationException("Embedded is not properly initialized. ");
        }
    }

    public IEnumerator<TValue> GetEnumerator() {
        if (_raw != null) {
            for (var i = 0; i <= _raw.Count; i++) {
                if (_rawMirrors != null) foreach (var m in _rawMirrors) if (m.shown != null && (m.index == i || i == _raw.Count && m.index > i)) yield return (TValue)m.shown;
                if (i < _raw.Count) yield return _raw[i];
            }
        } else if (_nodeDataMap != null && _mapper != null) {
            foreach (var nodeData in _nodeDataMap) {
                yield return (TValue)_mapper.CreateObjectFromNodeData(nodeData, _nodeDataMap.PropertyPath);
            }
        } else {
            throw new InvalidOperationException("Embedded is not properly initialized. ");
        }
    }

    IEnumerator IEnumerable.GetEnumerator() {
        return GetEnumerator();
    }

}
