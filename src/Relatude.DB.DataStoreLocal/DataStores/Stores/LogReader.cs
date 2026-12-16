using System.Diagnostics.CodeAnalysis;
using Relatude.DB.Common;
using Relatude.DB.DataStores.Definitions;
using Relatude.DB.IO;
using Relatude.DB.Serialization;
using Relatude.DB.Transactions;
using Relatude.DB.DataStores.Transactions;

namespace Relatude.DB.DataStores.Stores;
/// <summary>
/// Loads all transactions from log file, starting from given timestamp position
/// If throwErrors is true, then all errors are thrown as exceptions, otherwise they are added to errors list, 
/// and loading continues, all transaction are validated with a checksum
/// </summary>
/// <exception cref="Exception"></exception>
internal class LogReader : IDisposable {
    IReadStream? _readStream;
    long _lastTimestampID;
    readonly Definition _definition;
    long _fileSize;
    long _formatVersion = WALFile._logVersionNumberV1000;
    readonly long _skipTransactionsOlderThan;
    readonly LogCipher? _cipher; // of an encrypted log file (format 1003), which its actions are decrypted with
    /// <param name="fileKey"></param>

    /// <param name="definition"></param>
    /// <param name="io"></param>
    /// <param name="fromTransactionAtPos"></param>
    /// <param name="fromTimestamp"></param>    /// <param name="skipTransactionsOlderThan">A transaction with an older timestamp is read past - no checksums, no
    /// deserialization - and returned with no actions, for a caller that already holds everything it changed.
    /// Decided per transaction, as timestamps in a log are not in order everywhere (a rewritten log is not).</param>
    public LogReader(string[] fileKey, Definition definition, IIOProvider io, long fromTransactionAtPos, long fromTimestamp, long skipTransactionsOlderThan = long.MinValue, LogCipher? cipher = null)
        : this(definition, io.GetFileSizeOrZeroIfUnknown(fileKey), position => io.OpenRead(fileKey, position), fromTransactionAtPos, fromTimestamp, skipTransactionsOlderThan, cipher) { }
    /// <summary>Reads a log file through the append stream that has it open, which stays open: the file is
    /// not let go of while it is read, so no other process can take it in the meantime.</summary>
    internal LogReader(IAppendStream log, Definition definition, long fromTransactionAtPos, long fromTimestamp, long skipTransactionsOlderThan = long.MinValue, LogCipher? cipher = null)
        : this(definition, log.Length, position => new StoreStreamAppendRead(log, position), fromTransactionAtPos, fromTimestamp, skipTransactionsOlderThan, cipher) { }
    LogReader(Definition definition, long fileSize, Func<long, IReadStream> open, long fromTransactionAtPos, long fromTimestamp, long skipTransactionsOlderThan, LogCipher? cipher) {
        _fileSize = fileSize;
        _cipher = cipher;
        if (_fileSize > 0) _readStream = verifyFileAndOpen(open, fromTransactionAtPos, out _formatVersion);
        if (WALFile.IsEncrypted(_formatVersion) && _cipher == null) {
            Dispose();
            throw new LogKeyException("The log file is encrypted and was opened without its key. ");
        }
        _definition = definition;
        _lastTimestampID = fromTimestamp;
        _skipTransactionsOlderThan = skipTransactionsOlderThan;
    }
    static IReadStream verifyFileAndOpen(Func<long, IReadStream> open, long fromTransactionAtPos, out long formatVersion) {
        var readStream = open(0);
        try {
            readStream.ValidateMarker(WALFile._logStartMarker);
            var version = readStream.ReadVerifiedLong();
            if (!WALFile.IsKnownFormat(version)) throw new IOException("Incompatible log file format version number. Expected version " + WALFile._logVersioNumber + ", " + WALFile._logVersionNumberV1001 + " or " + WALFile._logVersionNumberV1000 + " but found " + version + " .");
            formatVersion = version;
            readStream.ReadGuid(); // the file id
            if (fromTransactionAtPos > 0) { // reopen at a specific position
                readStream.Dispose();
                readStream = open(fromTransactionAtPos);
            }
            return readStream;
        } catch {
            readStream.Dispose(); // do not leak an open file handle on validation errors
            throw;
        }
    }
    public long LastReadTimestamp { get => _lastTimestampID; }
    public bool ReadNextTransaction([MaybeNullWhen(false)] out ExecutedPrimitiveTransaction transaction, bool throwOnErrors, Action<string, Exception?> log, out long byteSizeOfTransaction) {
        while (_readStream != null && _readStream.More()) {
            var foundMarker = _readStream.MoveToNextValidMarker(WALFile._transactionStartMarker);
            if (!foundMarker) break;
            var from = _readStream.Position;
            try {
                transaction = tryReadNext(_readStream, _definition, _formatVersion, _skipTransactionsOlderThan, log, ref _lastTimestampID, out byteSizeOfTransaction, _cipher);
                return true;
            } catch (Exception error) {
                var to = _readStream.Position;
                var errMsg = "Corruption or partially written transactions found in log file. Transaction size: " + (to - from).ToByteString() + ". Timestamp UTC: " + new DateTime(_lastTimestampID, DateTimeKind.Utc);
#if DEBUG
                log(errMsg, error);
#else
                log(errMsg, null);
#endif
                if (throwOnErrors)
                    throw new LogReadException(errMsg, error);
            }
        }
        transaction = null;
        byteSizeOfTransaction = 0;
        return false;
    }
    static ExecutedPrimitiveTransaction tryReadNext(IReadStream readStream, Definition def, long formatVersion, long skipTransactionsOlderThan, Action<string, Exception?> log, ref long lastTimestampID, out long byteSizeOfTransaction, LogCipher? cipher) {
        var startPosition = readStream.Position;
        var timestamp = readStream.ReadLong();
        var noActions = readStream.ReadVerifiedInt();
        var writer = Guid.Empty;
        var flags = TransactionLogFlags.None;
        if (WALFile.HasTransactionWriter(formatVersion)) {
            writer = readStream.ReadGuid();
            flags = (TransactionLogFlags)readStream.ReadOneByte();
        }
        if (timestamp < skipTransactionsOlderThan) { // the markers are still checked, so a damaged transaction is reported as one
            for (var i = 0; i < noActions; i++) {
                readStream.ValidateMarker(WALFile._actionMarker);
                readStream.SkipByteArray();
                readStream.Skip(sizeof(uint)); // the checksum of the action
            }
            readStream.ValidateMarker(WALFile._transactionEndMarker);
            if (lastTimestampID < timestamp) lastTimestampID = timestamp;
            byteSizeOfTransaction = readStream.Position - startPosition;
            return new ExecutedPrimitiveTransaction([], timestamp, writer, flags);
        }
        var actions = new List<PrimitiveActionBase>(noActions);
        for (var i = 0; i < noActions; i++) {
            readStream.ValidateMarker(WALFile._actionMarker);
            var segmentStreamPosition = readStream.Position + 8; // add 8 as first byte is for array length, we only want exact position of node data bytes
            var actionData = readStream.ReadByteArray();
            var checkSum = readStream.ReadUInt();
            if (cipher != null) checkSum = cipher.ApplyToAction(timestamp, segmentStreamPosition, actionData, checkSum);
            if (checkSum != actionData.GetChecksum()) throw new IOException("Data in log file is corrupted. ");
            var ms = new MemoryStream(actionData, false);
            var action = PFromBytes.ActionBase(def.Datamodel, ms, formatVersion, out var nodeSegmentRelativeOffset, out var nodeSegmenLength);
            if (action is PrimitiveNodeAction na) { // check that loaded node is of known type
                if (def.NodeTypes.ContainsKey(na.Node.NodeType)) {
                    var absolutePosition = segmentStreamPosition + nodeSegmentRelativeOffset;
                    na.Segment = new NodeSegment(absolutePosition, nodeSegmenLength);
                    actions.Add(action);
                } else {
                    // unknown node types are ignored
#if DEBUG
                    log("Unknown node type found in log file: " + na.Node.NodeType + ", ignoring this action.", null);
#endif
                }
            } else if (action is PrimitiveRelationAction ra) { // check that loaded relation is of known type
                if (def.Relations.ContainsKey(ra.RelationId)) {
                    actions.Add(action);
                } else {
                    // unknown relation types are ignored
#if DEBUG
                    log("Unknown relation type found in log file: " + ra.RelationId + ", ignoring this action.", null);
#endif
                }
            } else if (action is PrimitiveRelationReorderAction rra) { // check that loaded relation is of known type
                if (def.Relations.ContainsKey(rra.RelationId)) {
                    actions.Add(action);
                } else {
                    // unknown relation types are ignored
#if DEBUG
                    log("Unknown relation type during reorder found in log file: " + rra.RelationId + ", ignoring this action.", null);
#endif
                }
            } else { // cultures and collections....
                throw new NotSupportedException("Unknown action type: " + action.GetType().Name);
            }
        }
        readStream.ValidateMarker(WALFile._transactionEndMarker);
        var t = new ExecutedPrimitiveTransaction(actions, timestamp, writer, flags);
        if (lastTimestampID < t.Timestamp) lastTimestampID = t.Timestamp;
        byteSizeOfTransaction = readStream.Position - startPosition;
        return t;
    }
    public void Dispose() {
        _readStream?.Dispose();
        _readStream = null;
    }
    internal long FileSize => _fileSize;
    internal long Position => _readStream == null ? 0 : _readStream.Position;
}

