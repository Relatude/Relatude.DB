using System.Diagnostics;
namespace Relatude.DB.Common;

/// <summary>
/// Thrown when a file was still held by another process after the whole retry budget was spent.
/// A distinct type so callers can tell "someone else has it" apart from "the contents are broken" -
/// the two need opposite responses, and confusing them costs a needless index rebuild.
/// </summary>
public class FileLockedException(string message, Exception? innerException)
    : IOException(message, innerException) {
}

/// <summary>A file an open found held by another process, and how that ended.</summary>
/// <param name="Path"></param>
/// <param name="MetUtc">When the file was first found held.</param>
/// <param name="Waited">How long the open waited for it.</param>
/// <param name="Attempts"></param>
/// <param name="Released">Whether it was let go of within the wait.</param>
/// <param name="Holders">Who held it, as <see cref="FileLockHolders"/> says it, or null where that cannot be told.</param>
/// <param name="Error">What the file system said.</param>
/// <param name="Outcome">What was done about it, when it was more than waiting.</param>
/// <param name="Waiting">The wait has only begun: told at once, so a listener can ask the holder to let go. Its end is told in an event of its own.</param>
public sealed record FileLockEvent(string Path, DateTime MetUtc, TimeSpan Waited, int Attempts, bool Released, string? Holders, string Error, string? Outcome = null, bool Waiting = false) {
    public string Describe() {
        var text = "\"" + Path + "\" was held by another process at " + MetUtc.ToString("yyyy-MM-dd HH:mm:ss") + " UTC. "
            + (Holders ?? "Who held it could not be told here. ");
        if (Outcome != null) text += Outcome + " ";
        else if (Released) text += "It was let go of after " + Waited.TotalSeconds.ToString("0.0") + " s, on attempt " + Attempts + ". ";
        else text += "It was still held after " + Waited.TotalSeconds.ToString("0.0") + " s and " + Attempts + " attempt(s). ";
        return text + "The file system said: " + Error;
    }
}

/// <summary>
/// Opens files that another process may still be holding.
/// <para>This exists because of how hosts hand an application over. Azure App Service recycles with
/// the workers overlapping - the new process starts before the old one has finished stopping - so the
/// new process reaches its database open while the previous one still owns the log and the index
/// files. Container platforms and IIS do the same thing during a deploy, and a backup agent can hold
/// a file for a moment at any time. The lock always clears within seconds; the only wrong answer is
/// to give up on the first attempt.</para>
/// <para>Only a sharing violation is retried. Everything else - a missing file, a bad path, a corrupt
/// header - fails immediately, because waiting cannot help and a swallowed error is worse than a slow
/// one.</para>
/// </summary>
public static class FileOpenRetry {

    /// <summary>Long enough to cover a host handover, short enough not to look like a hang.</summary>
    public static TimeSpan DefaultTimeout { get; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Where a wait is reported when the caller passes no logger of its own. Most of the callers are
    /// deep in the storage engines, with no logger in reach, and a wait nobody can see is
    /// indistinguishable from a hang - so this defaults to standard error, which is where a host's log
    /// stream picks it up (the Azure App Service log stream included). Set it to redirect, or to null
    /// to silence it.
    /// </summary>
    public static Action<string>? DefaultLog { get; set; } = msg => Console.Error.WriteLine("relatude.db: " + msg);

    /// <summary>
    /// Whether this exception - or anything it wraps - means another process is holding the file,
    /// rather than the file being missing or unusable.
    /// <para>Windows reports a held file as <c>ERROR_SHARING_VIOLATION</c> (32) or
    /// <c>ERROR_LOCK_VIOLATION</c> (33) in the HResult. The message check behind it covers the hosts
    /// that surface the same condition without those codes, notably SMB shares such as the Azure
    /// Files mount behind <c>/home</c> on App Service.</para>
    /// <para><see cref="UnauthorizedAccessException"/> counts, which is a deliberate trade: an SMB
    /// share can report a locked file that way, and the cost of being wrong is that a genuine
    /// permission problem takes the retry budget to surface instead of failing at once.</para>
    /// </summary>
    public static bool IsSharingViolation(Exception? err) {
        while (err != null) {
            switch (err) {
                case FileLockedException:
                    return true;
                case FileNotFoundException:
                case DirectoryNotFoundException:
                    return false; // an IOException, but retrying will not conjure the file
                case UnauthorizedAccessException:
                    return true;
                case IOException io:
                    var code = io.HResult & 0xFFFF;
                    if (code == 32 || code == 33) return true;
                    if (io.Message.Contains("another process", StringComparison.OrdinalIgnoreCase)
                        || io.Message.Contains("being used by", StringComparison.OrdinalIgnoreCase)
                        || io.Message.Contains("text file busy", StringComparison.OrdinalIgnoreCase)) return true;
                    break;
            }
            err = err.InnerException;
        }
        return false;
    }

    /// <summary>
    /// Runs <paramref name="open"/>, and while it fails because another process holds the file, waits
    /// and runs it again until <paramref name="timeout"/> is spent. Any other failure is rethrown
    /// untouched, on the attempt it happened. The waiting rhythm is <see cref="Retry"/>'s, shared with
    /// every other retry in the database.
    /// <para><paramref name="log"/> - or <see cref="DefaultLog"/> when it is null - is called at most
    /// twice: once when the wait begins, once when it ends. A wait that is never logged is
    /// indistinguishable from a hang.</para>
    /// <para>A <paramref name="timeout"/> of zero makes one attempt and lets its failure through as it is,
    /// for a caller that waits between attempts itself.</para>
    /// </summary>
    /// <exception cref="FileLockedException">The file was still held when the budget ran out.</exception>
    public static T Open<T>(string path, Func<T> open, TimeSpan? timeout = null, Action<string>? log = null) {
        log ??= DefaultLog;
        var budget = timeout ?? DefaultTimeout;
        if (budget <= TimeSpan.Zero) return open(); // one attempt, failing as it fails: the caller waits between attempts itself
        var name = Path.GetFileName(path);
        var metUtc = DateTime.UtcNow;
        string? heldBy = null;
        var explained = false;
        var firstError = "";
        return Retry.Run(open, IsSharingViolation, budget,
            onWaitStarted: (_, err) => {
                ReleaseUnreachableHandles();
                metUtc = DateTime.UtcNow;
                heldBy = FileLockHolders.Describe(path, out explained);
                firstError = err.Message;
                log?.Invoke("\"" + name + "\" is held by another process, waiting up to "
                    + budget.TotalSeconds.ToString("0") + " s for it to be released. " + heldBy + err.Message);
                report(new FileLockEvent(path, metUtc, TimeSpan.Zero, 1, false, heldBy, firstError, Waiting: true));
            },
            onWaitEnded: (attempts, elapsed) => {
                log?.Invoke("\"" + name + "\" was released by the other process after "
                    + elapsed.TotalSeconds.ToString("0.0") + " s, opened on attempt " + attempts + ".");
                report(new FileLockEvent(path, metUtc, elapsed, attempts, true, heldBy, firstError));
            },
            onExhausted: (err, attempts, elapsed) => {
                // asked again only after a long wait: the question can take seconds, more than a short wait itself
                if (DateTime.UtcNow - metUtc > askAgainAfter && FileLockHolders.Describe(path, out var explainedNow) is string now) (heldBy, explained) = (now, explainedNow);
                report(new FileLockEvent(path, metUtc, elapsed, attempts, false, heldBy, err.Message));
                return new FileLockedException(
                    "\"" + path + "\" is held by another process and was still held after "
                    + elapsed.TotalSeconds.ToString("0.0") + " s over " + attempts + " attempt(s). " + heldBy
                    + (explained ? "" : "On a host that recycles with the processes overlapping, such as Azure App Service, the previous "
                    + "process may not have finished stopping. ") + err.Message, err);
            });
    }

    static readonly TimeSpan askAgainAfter = TimeSpan.FromSeconds(15);

    static readonly AsyncLocal<Action<FileLockEvent>?> _listener = new();
    /// <summary>
    /// Hands every file this thread, and the work it starts, finds held by another process to
    /// <paramref name="onEvent"/> until the answer is disposed: a database collects them while it opens, so
    /// its critical log says which files it waited for, how long, and how each wait ended.
    /// </summary>
    public static IDisposable Listen(Action<FileLockEvent> onEvent) {
        var before = _listener.Value;
        _listener.Value = before == null ? onEvent : e => { before(e); onEvent(e); };
        return new Listening(before);
    }
    sealed class Listening(Action<FileLockEvent>? before) : IDisposable {
        public void Dispose() => _listener.Value = before;
    }
    static void report(FileLockEvent e) {
        try { _listener.Value?.Invoke(e); } catch { } // a report must never be the reason an open fails
    }
    /// <summary>Nothing is told of the held files this thread finds until the answer is disposed: for an open that is itself best effort.</summary>
    public static IDisposable Unheard() {
        var before = _listener.Value;
        _listener.Value = null;
        return new Listening(before);
    }
    /// <summary>Tells whoever listens of a held file the caller dealt with itself, without waiting here.</summary>
    public static void Report(FileLockEvent e) => report(e);

    static long _lastReleaseTicks = -10_000;
    /// <summary>
    /// Runs a full collection and the finalizers it queues, so a file handle this process lost track
    /// of - an open that failed half way - is closed before the next attempt instead of whenever the GC
    /// next happens to run. At most once every ten seconds, process wide.
    /// </summary>
    public static void ReleaseUnreachableHandles() {
        var now = Environment.TickCount64;
        var last = Interlocked.Read(ref _lastReleaseTicks);
        if (now - last < 10_000) return;
        if (Interlocked.CompareExchange(ref _lastReleaseTicks, now, last) != last) return;
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    /// <summary>Same as <see cref="Open{T}"/>, for an open that returns nothing.</summary>
    public static void Open(string path, Action open, TimeSpan? timeout = null, Action<string>? log = null) {
        Open(path, () => { open(); return true; }, timeout, log);
    }

    /// <summary>
    /// Atomically replaces <paramref name="path"/> with the fully written <paramref name="tempPath"/>
    /// (the write-to-temp-then-rename step of every manifest and marker file), retrying while another
    /// process holds either file.
    /// <para>On Windows the replace fails with <c>ERROR_ACCESS_DENIED</c> - surfacing as
    /// <see cref="UnauthorizedAccessException"/>, not a sharing violation - whenever the destination
    /// or the freshly closed temp file is open elsewhere: an antivirus scanning the new file, the search
    /// indexer, a backup or sync agent. The lock clears within milliseconds, but a single failed attempt
    /// on the flush path is reported as a critical error and takes the whole database down with it, so
    /// giving up on the first attempt is the one wrong answer.</para>
    /// <para>A rename an attempt reported as refused may have been done all the same: on an SMB share,
    /// such as the Azure Files mount behind <c>/home</c> on App Service, the server can make the rename
    /// and the client still get the error. The next attempt then finds no temp file. When an earlier
    /// attempt was refused, the temp file is gone and the destination is there, the replace is taken as
    /// done; a log rewrite once took the database down over that missing temp file. A temp file missing
    /// at the first attempt is still an error: something else took it, and that must be seen.</para>
    /// </summary>
    /// <exception cref="FileLockedException">One of the files was still held when the budget ran out.</exception>
    public static void Replace(string tempPath, string path, TimeSpan? timeout = null, Action<string>? log = null)
        => Replace(tempPath, path, timeout, log, static (from, to) => File.Move(from, to, overwrite: true));

    /// <summary><see cref="Replace(string, string, TimeSpan?, Action{string}?)"/> with the rename given,
    /// so the tests can make one that is done and reported as refused.</summary>
    internal static void Replace(string tempPath, string path, TimeSpan? timeout, Action<string>? log, Action<string, string> move) {
        var refused = false; // whether an attempt so far was reported as refused, its rename perhaps done
        Open(path, () => {
            try {
                move(tempPath, path);
            } catch (FileNotFoundException) when (refused && !File.Exists(tempPath) && File.Exists(path)) {
                (log ?? DefaultLog)?.Invoke("\"" + Path.GetFileName(path) + "\" was already in place: an earlier attempt "
                    + "reported the rename as refused, but it had been done.");
            } catch (Exception err) when (IsSharingViolation(err)) {
                refused = true;
                throw;
            }
        }, timeout, log);
    }
}
