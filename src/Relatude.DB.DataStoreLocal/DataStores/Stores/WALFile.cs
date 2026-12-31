using System.Buffers;
using Relatude.DB.Common;
using Relatude.DB.Datamodels;
using Relatude.DB.DataStores.Definitions;
using Relatude.DB.DataStores.Indexes;
using Relatude.DB.DataStores.Transactions;
using Relatude.DB.IO;
using Relatude.DB.Serialization;
using Relatude.DB.Transactions;

namespace Relatude.DB.DataStores.Stores;

/// <summary>Confirms the log positions of node records just written, a batch at a time so the node store is locked once per batch and not once per node.</summary>
internal delegate void RegisterNodeSegmentsCallbackFunc(ReadOnlySpan<(int id, NodeSegment segment)> segments);
/// <summary>Receives one node segment read from the log: its index in the request and its bytes, <paramref name="buffer"/>[<paramref name="offset"/>..+<paramref name="length"/>]. The buffer is only lent for the call.</summary>
internal delegate void NodeSegmentBytesHandler(int index, byte[] buffer, int offset, int length);
/// unharmed: the log file is open as before. Failures of the store itself are never this.
internal sealed class LogCopyException(string message, Exception inner) : Exception(message, inner);
// WAL (Write Ahead Log) store, used to store all changes to the database
// Threadsafe read operations to support multiple read queries at the same time
// Write operations are NOT threadsafe, including FlushDisk, but store is designed to be used with a single writer thread
internal class WALFile : IDisposable {
    // File format is designed to detect and repair from a partially completed write
    // and also make it possible to extract data if file is corrupted.
    // It uses markers to indicate start and end of log file, if an corruption is found, the reader skips to the next transaction start marker.
    // Version 1001 added a 20 byte version-chain header to every node action, right before the node
    // data: [transaction timestamp: 8][position of previous add of same node: 8][its length: 4].
    // Positions are per file, so each log file (primary and secondary) carries its own internally
    // consistent chain. Files with version 1000 keep getting 1000-format records appended, so a file
    // never mixes formats; the primary upgrades at the next log rewrite, the secondary when it is
    // reset or recreated.
    // Version 1002 added who wrote each transaction and what kind of write it is to the transaction's
    // header, right after the action count: [writer: 16][flags: 1]. The history reader names the person
    // behind every change from it, deletes, links and binning too, and leaves a truncation's copy out.
    // Version 1003 is 1002 encrypted: every byte at the same place, the actions and their checksums encrypted
    // (see LogCipher). A file is made 1003 when the database encrypts its log, and keeps the format it was made in.
    public readonly static long _logVersioNumber = 1002; // file format version written to new files
    public readonly static long _logVersionNumberEncrypted = 1003; // 1002 with its actions encrypted
    public readonly static long _logVersionNumberV1001 = 1001; // version-chain headers, no writer in the transaction header
    public readonly static long _logVersionNumberV1000 = 1000; // legacy format without version-chain headers
    internal const int TransactionWriterHeaderSize = 17; // v1002 transactions: [writer:16][flags:1] after the action count
    /// <summary>Whether a log file of the format version is one this version reads and appends to.</summary>
    internal static bool IsKnownFormat(long version) => version == _logVersionNumberEncrypted || version == _logVersioNumber || version == _logVersionNumberV1001 || version == _logVersionNumberV1000;
    /// <summary>Whether the actions of a log file of the format are encrypted (1003).</summary>
    internal static bool IsEncrypted(long version) => version == _logVersionNumberEncrypted;
    /// <summary>Whether node actions of the format carry the version-chain header (1001 and later).</summary>
    internal static bool HasVersionChain(long version) => version >= _logVersionNumberV1001;
    /// <summary>Whether transactions of the format carry their writer and flags (1002 and later).</summary>
    internal static bool HasTransactionWriter(long version) => version >= _logVersioNumber;
    internal const int VersionHeaderSize = 20; // v1001 node actions: [timestamp:8][prevAddPos:8][prevAddLen:4] right before the node data
    public readonly static Guid _logStartMarker = new Guid("01114d5b-d268-4ece-a498-2b7961c1a3f8"); // just a unique number
    public readonly static Guid _transactionStartMarker = new Guid("a02520c1-60aa-426b-b002-76c76e71a8be"); // just a unique number
    public readonly static Guid _transactionEndMarker = new Guid("8ad9629a-dd38-4641-94f4-c7e10c1e2eea"); // just a unique number
    public readonly static Guid _actionMarker = new Guid("52a6fb71-979e-4184-94c7-93724a5278d8"); // just a unique number
    public readonly static Guid _completionMarker = new Guid("c4e8f2a1-7b3d-4f96-a05e-2d91b6c3e874");
    readonly static Guid _chainStateMarker = new Guid("b7c9d1f3-4a52-4b1e-9e0d-6c2f8a1d5e73"); // frames the version-chain section of the state file
    const long posOfFirstTransaction = 64; // start of first transaction
    internal Guid FileId { get; private set; } // a unique id for the file, created at start up and links til file to a statefile
    internal string[] FileKey { get; private set; }
    readonly Definition _definition;
    readonly RegisterNodeSegmentsCallbackFunc _registerAndConfrimeNodeWrite; // callback to store to register byte position a node in log file
    readonly LogQueue _workQueue; // queue for write operations, to make sure they are written in bacthes for better performance
    IIOProvider _io;
    IIOProvider? _ioSecondary;
    IAppendStream _appendStream;
    IAppendStream? _secondaryAppendStream;
    string[]? _secondaryFileKey;
    long _lastTimestampID;
    long _formatVersion; // format version of the primary log file
    long _secondaryFormatVersion; // format version of the secondary log file
    Guid _secondaryFileId;
    readonly LogEncryption _encryption; // the keys log files are read with, and whether a new one is made encrypted
    LogCipher? _cipher; // of the primary log file, null for a plain one
    LogCipher? _secondaryCipher;
    internal LogCipher? Cipher => _cipher;
    internal LogCipher? SecondaryCipher => _secondaryAppendStream != null ? _secondaryCipher : null;
    internal LogEncryption Encryption => _encryption;
    // version-chain heads: the node data position of the last WRITTEN add per node, per file, in
    // write order. The writer links each new node record to the entry here, giving each file a
    // backward chain of the node's versions. Kept by the (single) log writer, read by state saves
    // and version walks on other threads, hence the lock. The primary heads only cover nodes
    // written this session: the remove of a version written earlier carries that version's segment
    // on the action, so nothing has to be seeded at open.
    readonly System.Threading.Lock _chainLock = new();
    ValueByIdMap<NodeSegment> _chainHeads = new();
    readonly ValueByIdMap<NodeSegment> _secondaryChainHeads = new();
    // Node bytes are read outside the store lock, at positions noted under it. Everything that closes,
    // reopens, swaps, copies or disposes the primary stream takes this gate exclusively, which waits for
    // those reads to finish first - see LogReadGate for the rules that keep it free of deadlocks.
    readonly LogReadGate _gate = new();
    /// <summary>Keeps the log file in place, at the positions the node store hands out, until disposed.
    /// Take it while holding the store's read lock; read with it after letting that lock go.</summary>
    internal LogReadGate.Lease AcquireReadLease() => _gate.EnterRead();
    internal int ReadLeasesOut => _gate.LeasesOut;
    public WALFile(string[] fileKey, Definition definition, IIOProvider io, RegisterNodeSegmentsCallbackFunc confirmWrite, IIOProvider? ioSecondary, string[]? secondaryFileKey, LogEncryption? encryption = null) {
        FileKey = fileKey;
        _encryption = encryption ?? LogEncryption.None;
        _io = io;
        _definition = definition;
        _registerAndConfrimeNodeWrite = confirmWrite;
        _workQueue = new(write);
        _lastTimestampID = 0;
        _ioSecondary = ioSecondary;
        _secondaryFileKey = secondaryFileKey;
        _appendStream = getWriteStream(_io, FileKey, false, out _formatVersion, out _cipher); // open primary log file, to lock file, even though it may not be used right away
    }
    public void OpenForAppending() {
        _gate.EnterExclusive();
        try {
            _appendStream = getWriteStream(_io, FileKey, false, out _formatVersion, out _cipher);
            if (_ioSecondary != null && _secondaryFileKey != null) {
                _secondaryAppendStream = getWriteStream(_ioSecondary, _secondaryFileKey, true, out _secondaryFormatVersion, out _secondaryCipher);
            }
        } finally {
            _gate.ExitExclusive();
        }
    }
    public void Close() {
        _gate.EnterExclusive(); // reads in flight finish on the open file first
        try {
            try { _appendStream.Dispose(); }
            finally { _secondaryAppendStream?.Dispose(); }
        } finally {
            _gate.ExitExclusive();
        }
    }
    static long getFirstTimestampIfAny(IAppendStream appendStream) {
        // full 8 byte timestamp must be present ( a torn write may leave a shorter file ), and a file without
        // transactions may hold a completion stamp there instead
        if (appendStream.Length >= posOfFirstTransaction + 8 && appendStream.GetGuid(posOfFirstTransaction - 16) == _transactionStartMarker) {
            return appendStream.GetLong(posOfFirstTransaction);
        } else {
            return 0;
        }
    }
    /// <summary>Reads the log through its own stream, which stays open: the file is held against other
    /// processes the whole time. Nothing may be appended while the reader is used.</summary>
    internal LogReader ReadLog(long fromTransactionAtPos, long fromTimestamp, long skipTransactionsOlderThan = long.MinValue)
        => new(_appendStream, _definition, fromTransactionAtPos, fromTimestamp, skipTransactionsOlderThan, _cipher);
    public long FirstTimestamp { get; private set; }
    public long LastTimestamp { get => _lastTimestampID; }
    public long FileSize { // requires file to be opened
        get {
            return _appendStream.Length;
        }
    }
    IAppendStream getWriteStream(IIOProvider io, string[] fileKey, bool isSecondaryLog, out long formatVersion, out LogCipher? cipher) {
        IAppendStream? s = null;
        cipher = null;
        try {
            s = io.OpenAppend(fileKey);
            if (s.Length == 0) {
                s.WriteMarker(_logStartMarker);// from pos 0
                formatVersion = _encryption.Encrypt ? _logVersionNumberEncrypted : _logVersioNumber;
                s.WriteVerifiedLong(formatVersion); // from pos 16
                if (!isSecondaryLog) {
                    FileId = Guid.NewGuid(); // do not create new file id for secondary log
                } else {
                    _secondaryFileId = FileId;
                }
                s.WriteGuid(FileId); // from pos 32
                // now at pos 48
                FirstTimestamp = 0;
                if (_encryption.Encrypt) cipher = new LogCipher(_encryption.Keys.Key!, FileId); // the file id is the salt of the file's key
            } else {
                if (s.GetGuid(0) != _logStartMarker) throw new IOException("Unable to open log file. Data is not compatible. ");
                var version = s.GetVerifiedLong(16);
                if (!IsKnownFormat(version)) throw new IOException("Incompatible log file format version number. Expected version " + _logVersioNumber + ", " + _logVersionNumberV1001 + " or " + _logVersionNumberV1000 + " but found " + version + " .");
                formatVersion = version;
                var readFileId = s.GetGuid(32);
                if (!isSecondaryLog) {
                    if (FileId == Guid.Empty) FileId = readFileId;
                    else if (readFileId != FileId) throw new Exception("FileId mismatch. ");
                    FirstTimestamp = getFirstTimestampIfAny(s);
                } else {
                    _secondaryFileId = readFileId;
                }
                // the key that reads its first actions is the file's; none of the database's doing so stops the open
                if (IsEncrypted(version)) cipher = LogCipher.Find(_encryption.Keys, readFileId, s, fileKey.FileName());
            }
            return s;
        } catch {
            s?.Dispose();
            throw;
        }
    }
    long write(ExecutedPrimitiveTransaction[] transactions, Action<string, int>? progress, int actionCount, int transactionCount) {
        Action<string, int>? progress1 = progress != null ? (_ioSecondary != null ? (msg, perc) => progress("Primary: " + msg, perc / 2) : progress) : null;
        var written = writeStatic(transactions, _appendStream, _formatVersion, _definition.Datamodel, _registerAndConfrimeNodeWrite,
            HasVersionChain(_formatVersion) ? _chainHeads : null, _chainLock, progress1, actionCount, transactionCount, _cipher);
        if (_ioSecondary != null) {
            Action<string, int>? progress2 = progress != null ? (msg, perc) => progress("Secondary: " + msg, 50 + (perc / 2)) : null;
            if (_secondaryAppendStream == null) _secondaryAppendStream = getWriteStream(_ioSecondary, _secondaryFileKey!, true, out _secondaryFormatVersion, out _secondaryCipher);
            writeStatic(transactions, _secondaryAppendStream, _secondaryFormatVersion, _definition.Datamodel, null,
                HasVersionChain(_secondaryFormatVersion) ? _secondaryChainHeads : null, _chainLock, progress2, actionCount, transactionCount, _secondaryCipher);
        }
        return written;
    }
    const int _confirmBatchSize = 1024; // node positions are confirmed to the store in batches of this size (one store lock per batch)
    static long writeStatic(ExecutedPrimitiveTransaction[] transactions, IAppendStream stream, long formatVersion, Datamodel datamodel, RegisterNodeSegmentsCallbackFunc? regCallback,
        ValueByIdMap<NodeSegment>? chainHeads, System.Threading.Lock chainLock, Action<string, int>? progress, int actionCount, int transactionCount, LogCipher? cipher) {
        long bytesStartPos = stream.Length;
        if (progress != null) progress("Flushing " + transactionCount + " transactions and " + actionCount + " actions", 0);
        int transactionsWritten = 0;
        int actionsWritten = 0;
        var confirmed = regCallback != null ? new List<(int id, NodeSegment segment)>(_confirmBatchSize) : null;
        foreach (var transaction in transactions) {
            transactionsWritten++;
            stream.WriteMarker(_transactionStartMarker);  // marking end of a new transaction, making it possible to separate each transaction in a corrupted file
            stream.WriteLong(transaction.Timestamp);
            stream.WriteVerifiedInt(transaction.ExecutedActions.Count);
            if (HasTransactionWriter(formatVersion)) { // a file keeps the format it was made in, so an older file gets no writer
                stream.WriteGuid(transaction.Writer);
                stream.Append([(byte)transaction.Flags], 1);
            }
            // an update is written as remove(old) + add(new) within one transaction, and the add must
            // chain to the version the remove ended; entries removed here stay reachable until the
            // transaction ends, so only a delete that stands at transaction end breaks the chain:
            Dictionary<int, NodeSegment>? removedInTransaction = null;
            // A transaction that touches the same node twice - two properties written in one save -
            // writes remove/add twice, and the second add must NOT chain to the first: the chain
            // carries the transaction's timestamp on every link and a reader walks it while the
            // timestamps strictly decrease, so a link to a version of the same transaction stops the
            // walk dead and the node appears to have no history at all. It is also the right history:
            // the state between two actions of one transaction was never committed and is not a
            // version. So every add of a node in a transaction chains where the first one did.
            Dictionary<int, NodeSegment>? chainedInTransaction = null;
            foreach (var action in transaction.ExecutedActions) {
                actionsWritten++;
                stream.WriteMarker(_actionMarker);
                var ms = new MemoryStream();
                var na = action as PrimitiveNodeAction;
                NodeSegment previousVersion = default;
                if (na != null && chainHeads != null) {
                    lock (chainLock) {
                        if (chainedInTransaction == null || !chainedInTransaction.TryGetValue(na.Node.__Id, out previousVersion)) {
                            if (!chainHeads.TryGetValue(na.Node.__Id, out previousVersion) && removedInTransaction != null)
                                removedInTransaction.TryGetValue(na.Node.__Id, out previousVersion);
                        }
                    }
                }
                PToBytes.ActionBase(action, datamodel, ms, formatVersion, transaction.Timestamp, previousVersion, out long nodeSegmentRelativeOffset, out int nodeSegmentLength);
                var actionData = ms.ToArray();
                var checksum = actionData.GetChecksum(); // of the plain bytes, also in an encrypted file
                var segmentStreamPosition = stream.Length + 8; // add 8 as first byte is for array length, we only want exact position of node data bytes
                if (cipher != null) checksum = cipher.ApplyToAction(transaction.Timestamp, segmentStreamPosition, actionData, checksum);
                stream.WriteByteArray(actionData);
                if (actionsWritten % 93 == 0 && progress != null) // update progress every 93 actions
                    progress("Flushing " + transactionsWritten + " of " + transactionCount + " transactions and " + actionsWritten + " of " + actionCount + " actions", (int)((transactionsWritten / (double)transactionCount) * 100));
                stream.WriteUInt(checksum);
                if (na != null) {
                    var absolutePosition = segmentStreamPosition + nodeSegmentRelativeOffset;
                    if (absolutePosition == 0) throw new Exception();
                    var segment = new NodeSegment(absolutePosition, nodeSegmentLength);
                    if (chainHeads != null) {
                        lock (chainLock) { // chains link adds only
                            if (na.Operation == PrimitiveOperation.Add) {
                                chainHeads.Set(na.Node.__Id, segment);
                                removedInTransaction?.Remove(na.Node.__Id);
                                // where this transaction's adds of the node chain to, for any that follow
                                (chainedInTransaction ??= [])[na.Node.__Id] = previousVersion;
                            } else {
                                // the last written add: written this session, or the version the remove found in the node store
                                if (!chainHeads.TryGetValue(na.Node.__Id, out var lastAdd) && na.Segment.HasValue) lastAdd = na.Segment.Value;
                                if (lastAdd.Length > 0) (removedInTransaction ??= [])[na.Node.__Id] = lastAdd;
                                chainHeads.Remove(na.Node.__Id);
                            }
                        }
                    }
                    if (confirmed != null) {
                        confirmed.Add((na.Node.__Id, segment));
                        if (confirmed.Count >= _confirmBatchSize) {
                            regCallback!(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(confirmed));
                            confirmed.Clear();
                        }
                    }
                }
            }
            if (confirmed is { Count: > 0 }) { // the rest of this transaction's nodes are readable from the file now
                regCallback!(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(confirmed));
                confirmed.Clear();
            }
            stream.WriteMarker(_transactionEndMarker);  // marking end of a new transaction, making it possible to separate each transaction in a corrupted file
        }
        if (progress != null) progress("Flushed " + transactionCount + " transactions and " + actionCount + " actions", 100);
        long bytesWritten = stream.Length - bytesStartPos;
        return bytesWritten;
    }
    public long GetPositionAfterLastTransaction() {
        return _appendStream.Length;
    }
    public long NewTimestamp() {
        var nowUtc = DateTime.UtcNow.Ticks;
        return nowUtc > _lastTimestampID ? _lastTimestampID = nowUtc : ++_lastTimestampID;
    }
    /// <summary>
    /// Takes back the newest timestamp when the transaction it was handed to writes nothing to the log (it
    /// changed nothing, or it failed). The clock goes back to <paramref name="previous"/>, so the engines, the
    /// indexes and the state file are never stamped with a timestamp the log does not contain - at the next
    /// open that reads as lost writes and rebuilds everything. Only the newest timestamp can go back: one
    /// handed out after it stays, and the clock with it.
    /// </summary>
    internal void ReturnUnusedTimestamp(long timestamp, long previous) {
        if (_lastTimestampID == timestamp && previous < timestamp) _lastTimestampID = previous;
    }
    public void QueDiskWrites(ExecutedPrimitiveTransaction transaction) {
        // No locks needed, as _workQueue is threadsafe
        if (FirstTimestamp == 0) FirstTimestamp = transaction.Timestamp;
        _workQueue.Add(transaction);
    }
    /// <summary>True while transactions are queued and not yet written to the log file. No lock, an estimate like <see cref="GetQueueActionCount"/>.</summary>
    public bool HasQueuedWrites => _workQueue.EstimateTransactionCount > 0;
    public void DequeuAllTransactionWritesAndFlushStreamsThreadSafe(bool deepFlush) => DequeuAllTransactionWritesAndFlushStreamsThreadSafe(deepFlush, null, out _, out _, out _);
    public void DequeuAllTransactionWritesAndFlushStreamsThreadSafe(bool deepFlush, Action<string, int>? progress, out int transactionCount, out int actionCount, out long bytesWritten) {
        // write everything to stream, no locks needed as _workQueue is threadsafe ( and write method uses locks)
        _workQueue.DequeAllWorkThreadSafe(progress, out transactionCount, out actionCount, out bytesWritten);
        _appendStream.Flush(deepFlush);
        if (_secondaryAppendStream != null) _secondaryAppendStream.Flush(deepFlush);
    }
    static int batchLimit = 1024 * 1024 * 10; // 10MB. Too low, and we get too many calls to io stream, to high and allocate unnecessary memory
    static int deltaLimit = 1024 * 200; // 200K. Too low and we get to many batches, too high and we read a lot of unnecessary data
    // the whole purpose is to reduce time wasted on io or network latency
    // we get as many as we can that fit in the batch limit, and we group segments that are close into one call,
    // even though we read some unnecessary data, it is still faster than making a lot of calls to the io stream
    // this is particularly important if the io stream is remote or an Azure blob store
    public byte[][] ReadNodeSegments(NodeSegment[] segments, out int diskReads) {
        var result = new byte[segments.Length][];
        ReadNodeSegments(segments, (index, buffer, offset, length) => result[index] = buffer.AsSpan(offset, length).ToArray(), CancellationToken.None, out diskReads);
        return result;
    }
    // how many batches one call reads at the same time; reads of scattered nodes are bound by latency, the
    // more so on remote storage, and the deserializing in the handler runs alongside
    static readonly int _parallelBatchReads = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);
    /// <summary>
    /// Reads node segments in batches - segments close together in the file are read with one call - and
    /// hands each one to <paramref name="handler"/>, with its index in <paramref name="segments"/> and its
    /// bytes. The buffer is lent for the call only: the handler copies or deserializes, it never keeps it.
    /// The handler may run on several threads at once, each call for a different index. No store lock is
    /// needed: the caller holds a read lease (see <see cref="AcquireReadLease"/>) or the store's read lock,
    /// and a lease of its own is taken here as well.
    /// </summary>
    internal void ReadNodeSegments(NodeSegment[] segments, NodeSegmentBytesHandler handler, CancellationToken cancel, out int diskReads) {
        diskReads = 0;
        var count = segments.Length;
        if (count == 0) return;
        using var lease = _gate.EnterRead();
        var stream = _appendStream; // the same stream for every batch: the lease keeps it from being swapped
        var cipher = _cipher;
        // an encrypted node is read with the version-chain header before it, which holds its transaction's timestamp
        var pre = cipher != null ? VersionHeaderSize : 0;
        if (count == 1) {
            var segment = segments[0];
            var buffer = new byte[pre + segment.Length];
            stream.Get(segment.AbsolutePosition - pre, buffer.Length, buffer);
            cipher?.DecryptNode(segment.AbsolutePosition, buffer);
            diskReads = 1;
            handler(0, buffer, pre, segment.Length);
            return;
        }
        // 1 order segments by position
        // 2 group segments that are close (deltaLimit) into one read, reading the gaps too: fewer calls to the
        //   stream, which may have a significant latency (remote disk, Azure blob)
        // 3 a batch spans at most batchLimit bytes, as it is read into one buffer
        var positions = new long[count];
        var order = new int[count];
        for (var i = 0; i < count; i++) {
            positions[i] = segments[i].AbsolutePosition;
            order[i] = i;
        }
        Array.Sort(positions, order);
        var batches = new List<(int first, int end, long start, int length)>(); // ranges in order[]
        var batchFirst = 0;
        var batchStart = segments[order[0]].AbsolutePosition - pre;
        var lastEnd = segments[order[0]].AbsolutePosition + segments[order[0]].Length;
        for (var i = 1; i < count; i++) {
            var seg = segments[order[i]];
            var segEnd = seg.AbsolutePosition + seg.Length;
            var gap = seg.AbsolutePosition - lastEnd;
            var spanWithNext = Math.Max(lastEnd, segEnd) - batchStart;
            if (gap > deltaLimit || spanWithNext > batchLimit) {
                batches.Add((batchFirst, i, batchStart, (int)(lastEnd - batchStart)));
                batchFirst = i;
                batchStart = seg.AbsolutePosition - pre;
                lastEnd = segEnd;
            } else if (segEnd > lastEnd) {
                lastEnd = segEnd;
            }
        }
        batches.Add((batchFirst, count, batchStart, (int)(lastEnd - batchStart)));
        void readBatch(int b) {
            cancel.ThrowIfCancellationRequested();
            var (first, end, start, length) = batches[b];
            var buffer = ArrayPool<byte>.Shared.Rent(length);
            try {
                stream.Get(start, length, buffer);
                var decrypted = -1L; // a segment asked for twice lies in the buffer once, and is decrypted once
                for (var i = first; i < end; i++) {
                    var index = order[i];
                    var seg = segments[index];
                    var at = (int)(seg.AbsolutePosition - start);
                    if (cipher != null && seg.AbsolutePosition != decrypted) {
                        cipher.DecryptNode(seg.AbsolutePosition, buffer.AsSpan(at - pre, pre + seg.Length));
                        decrypted = seg.AbsolutePosition;
                    }
                    handler(index, buffer, at, seg.Length);
                }
            } finally {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }
        if (batches.Count == 1 || _parallelBatchReads == 1) {
            for (var b = 0; b < batches.Count; b++) readBatch(b);
        } else {
            try {
                // the token is only polled (in readBatch), never handed over: Parallel.For would register with it,
                // and a lazily read result can carry the token of a query whose token source is disposed
                Parallel.For(0, batches.Count, new ParallelOptions { MaxDegreeOfParallelism = _parallelBatchReads }, readBatch);
            } catch (AggregateException err) when (err.InnerExceptions.Count > 0) {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(err.InnerExceptions[0]).Throw();
                throw; // not reached
            }
        }
        diskReads = batches.Count;
    }
    // how long a dispose waits for reads still in flight; it holds no store lock, so queries may still be running
    const int _disposeWaitForReadersMs = 10_000;
    public void Dispose() {
        // a failed flush must still close the log: the store reopens it in this process after a failed open
        try {
            DequeuAllTransactionWritesAndFlushStreamsThreadSafe(true);
        } finally {
            _gate.Close(_disposeWaitForReadersMs); // no new reads; the ones in flight finish first, within reason
            try { _appendStream.Dispose(); }
            finally { _secondaryAppendStream?.Dispose(); }
        }
    }
    /// <summary>
    /// Where a revert cut an encrypted log file, an empty transaction stamped with the newest timestamp cut away is
    /// written: everything written after is then stamped later, also after a restart with the clock set back, so
    /// no timestamp is used twice at the places the cut freed (see <see cref="LogCipher"/>). A plain file is left as it is.
    /// </summary>
    internal static void AppendTimestampFloor(IIOProvider io, string[] fileKey, long timestamp) {
        using var stream = io.OpenAppend(fileKey);
        if (stream.Length < LogFileScan.HeaderLength || !IsEncrypted(stream.GetVerifiedLong(16))) return;
        stream.WriteMarker(_transactionStartMarker);
        stream.WriteLong(timestamp);
        stream.WriteVerifiedInt(0);
        stream.WriteGuid(Guid.Empty);
        stream.Append([(byte)TransactionLogFlags.System], 1);
        stream.WriteMarker(_transactionEndMarker);
        stream.Flush(true);
    }
    internal void ReplaceDataFile(string[] newFileKey, long lastTimestamp) {
        FirstTimestamp = 0; // 0 means it will be read from file
        // transactions queued during a rewrite carry timestamps newer than the new file's last timestamp,
        // so the timestamp may only move forward, otherwise duplicate timestamps could be issued after the swap:
        EnsureTimestamps(lastTimestamp);
        DequeuAllTransactionWritesAndFlushStreamsThreadSafe(true);
        // positions handed out before the swap point into the old file: reads with them finish before it closes
        _gate.EnterExclusive();
        try {
            Close();
            FileKey = newFileKey;
            FileId = Guid.Empty; // reset file id, so that it is read from new file
            OpenForAppending();
        } finally {
            _gate.ExitExclusive();
        }
        // the primary version chains now live in the new file, where every node's head is the segment
        // the store registers for it. The secondary log is untouched by a rewrite, so its chains continue:
        lock (_chainLock) _chainHeads = new();
    }
    internal void AppendCompletionStamp() {
        DequeuAllTransactionWritesAndFlushStreamsThreadSafe(true);
        LogFileScan.AppendCompletionStamp(_appendStream);
    }
    internal void StoreTimestamp(long timestamp) {
        if (timestamp < _lastTimestampID) throw new Exception("New timestamp is less than last timestamp. ");
        _lastTimestampID = timestamp;
        QueDiskWrites(new(new(), timestamp));
        DequeuAllTransactionWritesAndFlushStreamsThreadSafe(true);
    }
    public void EnsureTimestamps(long readTimestamp) {
        if (readTimestamp <= _lastTimestampID) return;
        _lastTimestampID = readTimestamp;
    }
    internal int GetQueueActionCount() {
        return _workQueue.GetQueueActionCount();
    }
    internal void AddInfo(DataStoreInfo s) {
        s.LogWritesQueuedTransactions = _workQueue.EstimateTransactionCount;
        s.LogWritesQueuedActions = _workQueue.GetQueueActionCount();
        s.LogFileKey = FileKey.AsKeyString();
        try {
            s.LogFileSize = _appendStream?.Length ?? 0;
            s.LogEncrypted = _cipher != null;
            s.SecondaryLogEncrypted = _secondaryAppendStream != null && _secondaryCipher != null;
        } catch { } // file may be closed....
        try {
            s.SecondaryLogFileSize = _secondaryAppendStream?.Length ?? 0;
        } catch { } // file may be closed....
    }
    /// <summary>Where a copy of the log ends: the stream it is read from and the length it had, at the end
    /// of a transaction, when the copy was begun.</summary>
    internal readonly record struct CopyPoint(IAppendStream Stream, long Length);
    /// <summary>Under the store's write lock, where no transaction commits: writes what is queued and answers
    /// how far the log reaches. A copy of the file up to there is whole, whatever is appended after.</summary>
    internal CopyPoint BeginCopy() {
        DequeuAllTransactionWritesAndFlushStreamsThreadSafe(true);
        return new(_appendStream, _appendStream.Length);
    }
    /// <summary>Copies the log file up to <paramref name="point"/>, with no store lock held: the log only grows,
    /// so writers and readers go on meanwhile. It is read through its own stream, so it stays open, and held
    /// against other processes, all the while, a part at a time under a read lease: a close of the store waits
    /// for one part, not the whole copy, and the copy then fails. A copy that fails - a destination storage
    /// gone away, say - throws <see cref="LogCopyException"/>; the log file is as it was.</summary>
    /// <param name="target">How the copy is kept: encrypted, with which key, or plain. Null keeps it as the log is.
    /// A copy kept otherwise than the log is converted as it is copied, every byte staying where it was.</param>
    internal void Copy(CopyPoint point, string[] newLogFileKey, IIOProvider? destinationIO = null, Action<int>? progress = null, LogEncryption? target = null) {
        if (destinationIO == null) destinationIO = _io;
        if (newLogFileKey.IsSameKey(FileKey) && _io == destinationIO) throw new Exception("Cannot copy to same file. ");
        LogCipher? destCipher = null;
        var sourceCipher = _cipher;
        try {
            (var version, destCipher) = LogCopy.TargetOf(_formatVersion, sourceCipher, FileId, target);
            destinationIO.DeleteFileIfItExists(newLogFileKey);
            using IAppendStream writeStream = destinationIO.OpenAppend(newLogFileKey);
            CopyRange(point, 0, point.Length, writeStream, version, destCipher, progress);
            LogFileScan.AppendCompletionStamp(writeStream);
        } catch (Exception ex) {
            // the stream is disposed by now; a half written copy must not pass for a whole one
            try { destinationIO.DeleteFileIfItExists(newLogFileKey); } catch { }
            throw new LogCopyException("Error copying log file. ", ex);
        } finally {
            if (!ReferenceEquals(destCipher, sourceCipher)) destCipher?.Dispose();
        }
    }
    /// <summary>Copies a stretch of the log file onto the end of a stream, converted to the cipher given (null for
    /// plain), a part at a time under a read lease. From 0 the header is written, with the log's own file id.</summary>
    internal void CopyRange(CopyPoint point, long from, long to, IAppendStream destination, long version, LogCipher? destCipher, Action<int>? progress = null) {
        var source = new LeasedLogFile(this, point);
        var same = ReferenceEquals(destCipher, _cipher);
        LogCopy.Convert(source, _formatVersion, same ? null : _cipher, from, to, destination, version, FileId, same ? null : destCipher,
            progress == null ? null : (done, all) => progress((int)(done * 100 / Math.Max(1, all))));
    }
    // the log file in use as a copy reads it: through its own stream, a part at a time under a read lease
    sealed class LeasedLogFile(WALFile wal, CopyPoint point) : History.IHistoryLogFile {
        public long Length() => point.Length;
        public bool Read(long position, int count, byte[] buffer) {
            using (wal._gate.EnterRead()) { // throws once the log is closed
                if (!ReferenceEquals(wal._appendStream, point.Stream)) throw new Exception("The log file was replaced while it was copied. ");
                if (position + count > point.Stream.Length) return false;
                point.Stream.Get(position, count, buffer);
            }
            return true;
        }
    }
    // Only while nothing is appended: the copy ends at the length the log has when it starts.
    void copyTo(IAppendStream destination, Action<int>? progress) {
        var length = _appendStream.Length;
        var buffer = new byte[4 * 1024 * 1024];
        for (var position = 0L; position < length;) {
            var count = (int)Math.Min(buffer.Length, length - position);
            _appendStream.Get(position, count, buffer);
            destination.Append(buffer, count);
            position += count;
            progress?.Invoke((int)(position * 100 / length));
        }
    }
    internal void EnsureSecondaryLogFile(long activityId, DataStoreLocal store, bool resetSecondaryFile) {
        if (!store.Settings.SecondaryBackupLog) {
            store.LogInfo("Secondary backup log not enabled. ");
            return;
        }
        if (_ioSecondary == null) throw new Exception("Secondary IO provider not configured. ");
        if (_secondaryFileKey == null) throw new Exception("Secondary file key not configured. ");
        if (_secondaryAppendStream != null) {
            _secondaryAppendStream.Dispose();
            _secondaryAppendStream = null;
        }
        if (resetSecondaryFile) {
            store.LogInfo("Resetting secondary log file. ");
            _ioSecondary.DeleteFileIfItExists(_secondaryFileKey);
        }
        var hasSecondary = _ioSecondary.ExistsAndIsNotEmpty(_secondaryFileKey);
        if (!hasSecondary) {
            store.LogInfo("Creating secondary log file from primary. ");
            store.UpdateActivity(activityId, "Creating secondary log file from primary. ", 0);
            // the primary is read through its own stream: it stays open, and held against other processes
            using (var copy = _ioSecondary.OpenAppend(_secondaryFileKey)) {
                copyTo(copy, progress => store.UpdateActivity(activityId, "Creating secondary log file from primary. ", progress));
            }
            _secondaryAppendStream = getWriteStream(_ioSecondary, _secondaryFileKey, true, out _secondaryFormatVersion, out _secondaryCipher);
            // A byte-identical copy of the primary: every node's written segment is a valid head in
            // it. At store open the node store is still empty here and the heads are seeded later
            // (SeedChainHeads); at a runtime reset they are copied now:
            lock (_chainLock) {
                _secondaryChainHeads.Clear();
                if (HasVersionChain(_secondaryFormatVersion)) {
                    foreach (var (id, segment) in store._nodes.WrittenSegments()) _secondaryChainHeads.Set(id, segment);
                }
            }
        } else {
            store.LogInfo("Secondary log file active. ");
            // Add checks for latest timestamp match between primary and secondary log files

            // check if timestamps match?...
            //var latestPrimaryTimestamp = WALFile.GetLastTimestampInLog(_io, fileKey);
            //var latestSecondaryTimestamp = WALFile.GetLastTimestampInLog(_io2, fileKey2);
            //if(latestPrimaryTimestamp!= latestSecondaryTimestamp) {
            //    throw new Exception("Primary and secondary log files are out of sync. ");
            //}
            _secondaryAppendStream = getWriteStream(_ioSecondary, _secondaryFileKey, true, out _secondaryFormatVersion, out _secondaryCipher);
        }
    }

    /// <summary>
    /// Brings the secondary log in line with how the log is to be kept: converted into a file beside it, every byte
    /// at the same place, and put in its place. Null when it is as it should be, or there is none. A secondary of a
    /// format that cannot be converted is made again from the primary. Under the store's write lock, queue written.
    /// </summary>
    internal string? ConvertSecondary(LogEncryption target, DataStoreLocal store, long activityId) {
        if (_ioSecondary == null || _secondaryFileKey == null || _secondaryAppendStream == null) return null;
        LogCipher? destCipher;
        long version;
        try {
            (version, destCipher) = LogCopy.TargetOf(_secondaryFormatVersion, _secondaryCipher, _secondaryFileId, target);
        } catch (NotSupportedException) {
            EnsureSecondaryLogFile(activityId, store, true);
            return "The secondary log was of an older format and was made again from the log file.";
        }
        if (ReferenceEquals(destCipher, _secondaryCipher)) return null;
        string[] temp = [.. _secondaryFileKey[..^1], "secondary.converting.bin"];
        var secondary = _secondaryAppendStream;
        secondary.Flush(true);
        var length = secondary.Length;
        _ioSecondary.DeleteFileIfItExists(temp);
        try {
            using (var dest = _ioSecondary.OpenAppend(temp)) {
                LogCopy.Convert(new StreamLogFile(secondary), _secondaryFormatVersion, _secondaryCipher, 0, length, dest, version, _secondaryFileId, destCipher,
                    (done, all) => store.UpdateActivity(activityId, "Converting the secondary log file", (int)(done * 100 / Math.Max(1, all))));
                dest.Flush(true);
            }
        } catch {
            _ioSecondary.DeleteFileIfItExists(temp);
            destCipher?.Dispose();
            throw;
        }
        secondary.Dispose();
        _secondaryAppendStream = null;
        _ioSecondary.DeleteFileIfItExists(_secondaryFileKey);
        if (_ioSecondary.CanRenameFile) {
            _ioSecondary.RenameFile(temp, _secondaryFileKey);
        } else {
            _ioSecondary.CopyFile(temp, _secondaryFileKey);
            _ioSecondary.DeleteFileIfItExists(temp);
        }
        destCipher?.Dispose(); // the file's own is found as it is opened
        _secondaryAppendStream = getWriteStream(_ioSecondary, _secondaryFileKey, true, out _secondaryFormatVersion, out _secondaryCipher);
        return "The secondary log is now " + (IsEncrypted(_secondaryFormatVersion) ? "encrypted" : "plain") + ".";
    }
    sealed class StreamLogFile(IAppendStream stream) : History.IHistoryLogFile {
        public long Length() => stream.Length;
        public bool Read(long position, int count, byte[] buffer) {
            if (position + count > stream.Length) return false;
            stream.Get(position, count, buffer);
            return true;
        }
    }

    #region History reader

    /// <summary>The format version of the log file in use, and of the secondary log (0 when it is not open).</summary>
    internal long FormatVersion => _formatVersion;
    internal long SecondaryFormatVersion => _secondaryAppendStream != null ? _secondaryFormatVersion : 0;
    internal Guid SecondaryFileId => _secondaryFileId;
    internal bool HasSecondaryStream => _secondaryAppendStream != null;
    /// <summary>
    /// For the history reader: how long the log file in use (or the secondary log) is now, read through the log's own
    /// stream under a read lease, so a swap, a revert or a close waits for it and it never holds the file. -1 when the
    /// stream is not open.
    /// </summary>
    internal long LengthForHistory(bool secondary) {
        using var lease = _gate.EnterRead();
        var stream = secondary ? _secondaryAppendStream : _appendStream;
        return stream?.Length ?? -1;
    }
    /// <summary>For the history reader: <paramref name="count"/> bytes from <paramref name="position"/> into the start of
    /// <paramref name="buffer"/>, through the log's own stream under a read lease held for this read alone. False when the
    /// stream is not open or does not reach that far.</summary>
    internal bool ReadForHistory(bool secondary, long position, int count, byte[] buffer) {
        using var lease = _gate.EnterRead();
        var stream = secondary ? _secondaryAppendStream : _appendStream;
        if (stream == null || position < 0 || position + count > stream.Length) return false;
        stream.Get(position, count, buffer);
        return true;
    }

    #endregion

    #region Version chains

    /// <summary>
    /// Establishes the secondary version-chain heads after a store open, once the state file and the
    /// log replay have produced the final node segments. The log files are read through their own
    /// streams, which stay open. The primary heads start empty (see the field). The secondary heads
    /// come from the persisted chain state brought up to date by replaying the secondary's tail;
    /// without usable persisted state they fall back to the node segments when the secondary is a
    /// byte-identical copy of the primary, and otherwise start empty (chains in the file stay intact
    /// but new records start fresh chains).
    /// </summary>
    internal void SeedChainHeads(WalChainState? persisted, IEnumerable<KeyValuePair<int, NodeSegment>> nodeSegments, Action<string> logInfo, Action<string, Exception?> logError) {
        if (_ioSecondary != null && _secondaryFileKey != null) _secondaryAppendStream ??= getWriteStream(_ioSecondary, _secondaryFileKey, true, out _secondaryFormatVersion, out _secondaryCipher);
        lock (_chainLock) {
            _chainHeads = new();
            _secondaryChainHeads.Clear();
            var secondary = _secondaryAppendStream;
            if (secondary == null) return;
            var secondarySize = secondary.Length;
            if (secondarySize < posOfFirstTransaction) return; // holds no transactions yet
            if (!HasVersionChain(_secondaryFormatVersion)) return; // legacy format, carries no chains
            if (persisted != null && persisted.SecondaryFileId == _secondaryFileId && persisted.SecondaryLength <= secondarySize) {
                foreach (var kv in persisted.Heads) {
                    if (kv.Value.AbsolutePosition + kv.Value.Length <= secondarySize) _secondaryChainHeads.Set(kv.Key, kv.Value);
                }
                if (persisted.SecondaryLength < secondarySize) replaySecondaryTail(secondary, persisted.SecondaryLength, logError);
            } else if (_secondaryFileId == FileId && secondarySize == _appendStream.Length) {
                // the secondary is a byte-identical copy of the primary (same file id, same length,
                // and identical files receive identical appends), so the primary segments are valid in it
                foreach (var kv in nodeSegments) if (kv.Value.Length > 0) _secondaryChainHeads.Set(kv.Key, kv.Value);
            } else {
                logInfo("No usable version-chain state for the secondary log file. Node version chains in the secondary log restart from here; older chains in the file stay readable but unreachable. ");
            }
        }
    }
    // brings persisted secondary heads up to date with records written after the last state save
    // (an unclean shutdown leaves the state file behind the log files)
    void replaySecondaryTail(IAppendStream secondary, long fromPosition, Action<string, Exception?> logError) {
        using var reader = new LogReader(secondary, _definition, fromPosition, 0, long.MinValue, _secondaryCipher);
        while (reader.ReadNextTransaction(out var transaction, false, logError, out _)) {
            foreach (var a in transaction.ExecutedActions) {
                if (a is not PrimitiveNodeAction na || na.Segment == null) continue;
                if (na.Operation == PrimitiveOperation.Add) _secondaryChainHeads.Set(na.Node.__Id, na.Segment.Value);
                else _secondaryChainHeads.Remove(na.Node.__Id);
            }
        }
    }
    /// <summary>Persists the secondary version-chain heads as part of the state file. The primary
    /// heads are not written: they equal the node segments, which the state file already holds.
    /// Requires the same quiescence as the rest of the state save (queue drained, under the write lock).</summary>
    internal void SaveChainState(IAppendStream stream) {
        stream.WriteMarker(_chainStateMarker);
        stream.RecordChecksum();
        var hasSecondary = _secondaryAppendStream != null && HasVersionChain(_secondaryFormatVersion);
        stream.WriteBool(hasSecondary);
        if (hasSecondary) {
            stream.WriteGuid(_secondaryFileId);
            stream.WriteVerifiedLong(_secondaryAppendStream!.Length);
            lock (_chainLock) {
                stream.WriteVerifiedInt(_secondaryChainHeads.Count);
                foreach (var kv in _secondaryChainHeads) {
                    stream.WriteUInt((uint)kv.Key);
                    stream.WriteLong(kv.Value.AbsolutePosition);
                    stream.WriteVerifiedInt(kv.Value.Length);
                }
            }
        }
        stream.WriteChecksum();
        stream.WriteGuid(_chainStateMarker);
    }
    internal static WalChainState? ReadChainState(BufferReader stream) {
        stream.ValidateMarker(_chainStateMarker);
        stream.RecordChecksum();
        WalChainState? result = null;
        if (stream.ReadBool()) {
            var fileId = stream.ReadGuid();
            var length = stream.ReadVerifiedLong();
            var count = stream.ReadVerifiedInt();
            var heads = new ValueByIdMap<NodeSegment>(count);
            for (var i = 0; i < count; i++) {
                var id = (int)stream.ReadUInt();
                var pos = stream.ReadLong();
                var len = stream.ReadVerifiedInt();
                heads.Set(id, new NodeSegment(pos, len));
            }
            result = new WalChainState { SecondaryFileId = fileId, SecondaryLength = length, Heads = heads };
        }
        stream.ValidateChecksum();
        stream.ValidateMarker(_chainStateMarker);
        return result;
    }
    /// <summary>
    /// Collects versions of a node strictly older than the current one by walking the version
    /// chains backwards, first in the primary log (history since the last rewrite), then in the
    /// secondary log (history across rewrites). Reads straight from the log files — one read per
    /// version, nothing cached. Duplicates (the overlap between the files) are removed by
    /// timestamp; the caller merges, orders and caps the result. Caller must hold the store's read lock.
    /// Of each file it reads until it has the writes behind <paramref name="maxCount"/> versions: a write whose
    /// content (<paramref name="contentOf"/>) is that of the write after it, or of the node as it is now, is no version
    /// of its own and is not counted.
    /// </summary>
    internal List<NodeVersionRecord> CollectOlderVersions(int id, Guid nodeGuid, NodeSegment currentSegment, int maxCount, byte[] currentContent, Func<INodeDataInternal, byte[]> contentOf) {
        var results = new List<NodeVersionRecord>();
        var seenTimestamps = new HashSet<long>();
        if (HasVersionChain(_formatVersion)) {
            NodeSegment start;
            bool skipFirst;
            if (currentSegment.AbsolutePosition > 0) {
                start = currentSegment; // the head is the current version; only its back pointer is used
                skipFirst = true;
            } else {
                // the current version is still queued and not in the file yet, so the last written
                // add is itself an older version and is included
                lock (_chainLock) _chainHeads.TryGetValue(id, out start);
                skipFirst = false;
            }
            walkChain(_appendStream, _cipher, FileKey.AsKeyString(), start, skipFirst, nodeGuid, maxCount, currentContent, contentOf, seenTimestamps, results);
        }
        if (_secondaryAppendStream != null && HasVersionChain(_secondaryFormatVersion) && _secondaryFileKey != null) {
            NodeSegment head;
            lock (_chainLock) _secondaryChainHeads.TryGetValue(id, out head);
            // the secondary head is the current version, or one the primary walk already covered
            // (the primary is written first within a flush), so it is always skipped
            walkChain(_secondaryAppendStream, _secondaryCipher, _secondaryFileKey.AsKeyString(), head, skipFirst: true, nodeGuid, maxCount, currentContent, contentOf, seenTimestamps, results);
        }
        return results;
    }
    void walkChain(IAppendStream stream, LogCipher? cipher, string source, NodeSegment segment, bool skipFirst, Guid nodeGuid, int maxCount, byte[] newer, Func<INodeDataInternal, byte[]> contentOf, HashSet<long> seenTimestamps, List<NodeVersionRecord> results) {
        var pos = segment.AbsolutePosition;
        var len = segment.Length;
        var lastTimestamp = long.MaxValue;
        var first = true;
        var collected = 0;
        while (pos > VersionHeaderSize && len > 0) {
            if (pos + len > stream.Length) break;
            var buffer = new byte[VersionHeaderSize + len];
            stream.Get(pos - VersionHeaderSize, buffer.Length, buffer);
            cipher?.DecryptNode(pos, buffer);
            var timestamp = BitConverter.ToInt64(buffer, 0);
            var prevPos = BitConverter.ToInt64(buffer, 8);
            var prevLen = BitConverter.ToInt32(buffer, 16);
            if (timestamp <= 0 || timestamp >= lastTimestamp) break; // chain timestamps decrease strictly; anything else is a broken chain
            if (!(first && skipFirst)) {
                INodeDataInternal node;
                byte[] content;
                try {
                    node = FromBytes.NodeData(_definition.Datamodel, new MemoryStream(buffer, VersionHeaderSize, len, false), null);
                    content = contentOf(node);
                } catch {
                    break; // stop at anything unreadable and return what was found
                }
                if (node.Id != nodeGuid) break; // internal node ids can be reused; the chain has crossed into another node's history
                if (!content.AsSpan().SequenceEqual(newer)) {
                    if (collected == maxCount) break; // every write of the last version asked for is read
                    collected++;
                    newer = content;
                }
                if (seenTimestamps.Add(timestamp)) results.Add(new NodeVersionRecord(timestamp, source, node, content));
            }
            lastTimestamp = timestamp;
            first = false;
            pos = prevPos;
            len = prevLen;
        }
    }

    #endregion

}

/// <summary>The secondary log's version-chain heads as persisted in (and read back from) the state file.</summary>
internal sealed class WalChainState {
    public required Guid SecondaryFileId { get; init; }
    /// <summary>The secondary log file's length at the state save; the tail after it is replayed at open to bring the heads up to date.</summary>
    public required long SecondaryLength { get; init; }
    public required ValueByIdMap<NodeSegment> Heads { get; init; }
}

/// <summary>One version of a node found by a chain walk: its transaction timestamp, the log file it
/// was read from, the deserialized node, and what it holds apart from what is indexed of it.</summary>
internal readonly record struct NodeVersionRecord(long Timestamp, string Source, INodeDataInternal Node, byte[] Content);
