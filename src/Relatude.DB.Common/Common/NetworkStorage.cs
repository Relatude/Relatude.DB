using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
namespace Relatude.DB.Common;

/// <summary>
/// Says whether a path is on a file system another machine serves: an SMB or NFS share, the home folder
/// of an Azure App Service. Such a file system keeps a file open for a client on its own terms, so what
/// is safe on a local disk is not always safe there: a memory-mapped file can stay held on the server
/// after the process that mapped it is gone, until the operating system has written its pages back.
/// <para>Where it cannot tell, the answer is that it is: the careful way works on any disk.</para>
/// </summary>
public static class NetworkStorage {

    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _folders = new(StringComparer.OrdinalIgnoreCase);
    /// <summary><see cref="IsNetworkPath"/> for a folder, asked of the system once a folder.</summary>
    public static bool IsNetworkFolder(string folder) => _folders.GetOrAdd(folder, static f => IsNetworkPath(f, out _));

    public static bool IsNetworkPath(string path, out string why) {
        try {
            var full = Path.GetFullPath(path);
            if (OperatingSystem.IsWindows()) return onWindows(full, out why);
            if (OperatingSystem.IsLinux()) return OnLinux(full, File.ReadAllLines("/proc/self/mountinfo"), out why);
        } catch (Exception e) {
            why = "its file system could not be told (" + e.Message + ")";
            return true;
        }
        why = "its file system cannot be told on this operating system";
        return true;
    }

    // \\server\share and \\?\UNC\server\share, not \\?\C:\ or \\.\device
    internal static bool IsUnc(string path) {
        if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) return true;
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal)) return false;
        return path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal);
    }

    static bool onWindows(string full, out string why) {
        if (IsUnc(full)) {
            why = "it is a network path";
            return true;
        }
        var root = Path.GetPathRoot(full);
        if (!string.IsNullOrEmpty(root) && new DriveInfo(root).DriveType == DriveType.Network) {
            why = root + " is a network drive";
            return true;
        }
        if (IsAppServiceHome(full, Environment.GetEnvironmentVariable("WEBSITE_INSTANCE_ID"), Environment.GetEnvironmentVariable("HOME"), out why)) return true;
        // a junction or a mapped folder on the way to it
        var final = finalPathOf(full);
        if (final != null && IsUnc(final)) {
            why = "it is on " + final;
            return true;
        }
        why = "it is on a local disk";
        return false;
    }

    // App Service keeps %HOME% (C:\home, D:\home) on a file share every instance of the app sees
    internal static bool IsAppServiceHome(string full, string? instanceId, string? home, out string why) {
        why = "";
        if (string.IsNullOrEmpty(instanceId) || string.IsNullOrEmpty(home)) return false;
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(home));
        if (!full.Equals(folder, StringComparison.OrdinalIgnoreCase)
            && !full.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return false;
        why = "Azure App Service keeps " + folder + " on a file share";
        return true;
    }

    static readonly string[] _networkFileSystems = ["cifs", "smb3", "smbfs", "smb2", "nfs", "nfs4", "9p", "ceph", "glusterfs", "lustre", "afs", "ncpfs", "davfs", "gfs2", "ocfs2"];

    /// <summary>The Linux answer, from the lines of /proc/self/mountinfo: the file system of the longest mount point the path is below.</summary>
    internal static bool OnLinux(string full, string[] mountInfo, out string why) {
        string? bestPoint = null, bestType = null;
        foreach (var line in mountInfo) {
            // 36 35 98:0 /root /mount/point options optional... - fstype source superoptions
            var separator = line.IndexOf(" - ", StringComparison.Ordinal);
            if (separator < 0) continue;
            var before = line[..separator].Split(' ');
            var after = line[(separator + 3)..].Split(' ');
            if (before.Length < 5 || after.Length < 1) continue;
            var point = unescape(before[4]);
            var below = point == "/" || full == point || full.StartsWith(point + "/", StringComparison.Ordinal);
            if (!below) continue;
            // a later line with the same mount point is mounted over the earlier one
            if (bestPoint == null || point.Length >= bestPoint.Length) {
                bestPoint = point;
                bestType = after[0];
            }
        }
        if (bestType == null) {
            why = "no mount point was found for it";
            return true;
        }
        if (_networkFileSystems.Contains(bestType, StringComparer.OrdinalIgnoreCase) || bestType.StartsWith("fuse", StringComparison.OrdinalIgnoreCase)) {
            why = bestPoint + " is a " + bestType + " mount";
            return true;
        }
        why = "it is on a local disk (" + bestType + ")";
        return false;
    }
    // mountinfo writes a space, tab, newline and backslash as \040, \011, \012 and \134
    static string unescape(string value) {
        if (!value.Contains('\\')) return value;
        var sb = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++) {
            if (value[i] == '\\' && i + 3 < value.Length && isOctal(value[i + 1]) && isOctal(value[i + 2]) && isOctal(value[i + 3])) {
                sb.Append((char)Convert.ToInt32(value.Substring(i + 1, 3), 8));
                i += 3;
            } else sb.Append(value[i]);
        }
        return sb.ToString();
        static bool isOctal(char c) => c is >= '0' and <= '7';
    }

    // the path with every link on the way followed, of the nearest folder that exists
    static string? finalPathOf(string full) {
        if (!OperatingSystem.IsWindows()) return null;
        var folder = full;
        while (!string.IsNullOrEmpty(folder) && !Directory.Exists(folder)) folder = Path.GetDirectoryName(folder);
        if (string.IsNullOrEmpty(folder)) return null;
        const uint shareAll = 0x1 | 0x2 | 0x4;
        const uint openExisting = 3;
        const uint backupSemantics = 0x02000000; // what opens a folder
        using var handle = CreateFileW(folder, 0, shareAll, IntPtr.Zero, openExisting, backupSemantics, IntPtr.Zero);
        if (handle.IsInvalid) return null;
        var buffer = new char[1024];
        var length = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Length, 0);
        if (length == 0 || length >= buffer.Length) return null;
        return new string(buffer, 0, (int)length);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes,
        uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern uint GetFinalPathNameByHandleW(SafeFileHandle hFile, [Out] char[] lpszFilePath, uint cchFilePath, uint dwFlags);
}
