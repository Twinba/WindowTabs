using System;
using System.ComponentModel;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Bemo.Win32
{
    /// Read-only filesystem observations. No directory is created and no lexical fallback
    /// is used when a native observation fails or a reparse target cannot be followed.
    public static class WorkspaceProfilePath
    {
        public sealed class DirectoryIdentity
        {
            public string CanonicalPath { get; }
            private readonly string anchorId, missingPath;
            internal DirectoryIdentity(string path, string anchor, string missing)
            { CanonicalPath = path; anchorId = anchor; missingPath = missing; }
            public bool IsSameExistingDirectory(DirectoryIdentity other)
            {
                return other != null && missingPath.Length == 0 && other.missingPath.Length == 0 &&
                    string.Equals(anchorId, other.anchorId, StringComparison.OrdinalIgnoreCase);
            }
            public bool SameAs(DirectoryIdentity other)
            {
                return other != null && (string.Equals(CanonicalPath, other.CanonicalPath, StringComparison.OrdinalIgnoreCase) ||
                    (string.Equals(anchorId, other.anchorId, StringComparison.OrdinalIgnoreCase) &&
                     string.Equals(missingPath, other.missingPath, StringComparison.OrdinalIgnoreCase)));
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct FileInformation
        {
            public uint Attributes;
            public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime, LastAccessTime, LastWriteTime;
            public uint VolumeSerialNumber, FileSizeHigh, FileSizeLow, NumberOfLinks, FileIndexHigh, FileIndexLow;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security,
                                                         uint disposition, uint flags, IntPtr template);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetFinalPathNameByHandleW(SafeFileHandle handle, StringBuilder name, uint capacity, uint flags);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out FileInformation information);

        private static bool DrivePath(string path)
        {
            return path.Length >= 3 && ((path[0] >= 'A' && path[0] <= 'Z') || (path[0] >= 'a' && path[0] <= 'z'))
                && path[1] == ':' && path[2] == '\\';
        }

        private static string VolumeRoot(string path)
        {
            if (!path.StartsWith(@"\\?\Volume{", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("A local volume identity could not be verified");
            int end = path.IndexOf('}', 11);
            Guid volume;
            if (end < 0 || !Guid.TryParse(path.Substring(10, end - 9), out volume) || volume == Guid.Empty ||
                (path.Length > end + 1 && path[end + 1] != '\\'))
                throw new ArgumentException("Invalid volume namespace");
            return @"\\?\Volume{" + volume.ToString("D") + @"}\";
        }

        private static void Segment(string segment, bool dots)
        {
            if (dots && (segment == "." || segment == "..")) return;
            if (segment.Length == 0 || segment == "." || segment == ".." || segment.EndsWith(".") || segment.EndsWith(" "))
                throw new ArgumentException("Ambiguous profile path component");
            foreach (char c in segment)
                if (c < 32 || "<>:\"/\\|?*".IndexOf(c) >= 0)
                    throw new ArgumentException("Invalid profile path component");
            string stem = segment.Split('.')[0].TrimEnd(' ').ToUpperInvariant();
            if (stem == "CON" || stem == "PRN" || stem == "AUX" || stem == "NUL" || stem == "CONIN$" || stem == "CONOUT$" ||
                (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && "123456789¹²³".IndexOf(stem[3]) >= 0))
                throw new ArgumentException("Device names cannot identify a profile directory");
        }

        /// Accept ordinary absolute drive paths and canonical local extended/volume paths.
        /// UNC/network/device namespaces cannot prove independent local profile identities.
        public static string Normalize(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("An absolute profile path is required");
            string text = path.Replace('/', '\\');
            bool extended = text.StartsWith(@"\\?\", StringComparison.Ordinal);
            string root, tail;
            if (extended && !DrivePath(text.Substring(4)))
            {
                root = VolumeRoot(text);
                int separator = text.IndexOf('\\', 4);
                tail = separator < 0 ? "" : text.Substring(separator + 1);
            }
            else
            {
                if (extended) text = text.Substring(4);
                if (!DrivePath(text)) throw new ArgumentException("A fully qualified local drive or volume path is required");
                root = char.ToUpperInvariant(text[0]) + @":\";
                tail = text.Substring(3);
            }
            if (extended && tail.Contains(@"\\")) throw new ArgumentException("An extended profile path must be canonical");
            foreach (string segment in tail.Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries)) Segment(segment, !extended);
            string result = root + tail;
            if (!root.StartsWith(@"\\?\", StringComparison.Ordinal)) result = Path.GetFullPath(result);
            root = Root(result);
            tail = result.Substring(root.Length);
            foreach (string segment in tail.Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries)) Segment(segment, false);
            return result.Length == root.Length ? root : result.TrimEnd('\\');
        }

        private static string Root(string path)
        {
            return DrivePath(path) ? path.Substring(0, 3) : VolumeRoot(path);
        }
        private static string Native(string path) { return DrivePath(path) ? @"\\?\" + path : path; }
        private static bool Missing(int error) { return error == 2 || error == 3; }
        private static Exception Failure(int error) { return new Win32Exception(error, "Filesystem identity could not be verified (Windows error " + error + ")"); }

        private static bool Observe(string path, bool directory, out string finalPath, out string objectId)
        {
            finalPath = objectId = null;
            // OPEN_EXISTING, metadata-only, share read/write/delete, follow reparse points.
            using (var handle = CreateFileW(Native(path), 0, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero))
            {
                if (handle.IsInvalid)
                {
                    int error = Marshal.GetLastWin32Error();
                    if (!Missing(error)) throw Failure(error);
                    // A dangling junction is not an absent directory. Inspect the entry itself.
                    using (var entry = CreateFileW(Native(path), 0, 7, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero))
                    {
                        if (!entry.IsInvalid) throw new InvalidOperationException("An existing filesystem entry has an unverifiable target");
                        int entryError = Marshal.GetLastWin32Error();
                        if (!Missing(entryError)) throw Failure(entryError);
                    }
                    return false;
                }
                FileInformation info;
                if (!GetFileInformationByHandle(handle, out info)) throw Failure(Marshal.GetLastWin32Error());
                if (((info.Attributes & 0x10) != 0) != directory)
                    throw new InvalidOperationException("Unexpected filesystem object type");
                var buffer = new StringBuilder(32768);
                uint length = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Capacity, 1); // NORMALIZED | VOLUME_NAME_GUID
                if (length == 0) throw Failure(Marshal.GetLastWin32Error());
                if (length >= buffer.Capacity) throw new InvalidOperationException("Filesystem identity exceeds the supported path size");
                finalPath = buffer.ToString().TrimEnd('\\');
                string volume = VolumeRoot(finalPath);
                ulong index = ((ulong)info.FileIndexHigh << 32) | info.FileIndexLow;
                if (index == 0) throw new InvalidOperationException("Filesystem object identity is unavailable");
                objectId = volume + index.ToString("X16");
                return true;
            }
        }

        public static string ResolveFile(string path)
        {
            string final, id;
            if (!Observe(Normalize(path), false, out final, out id)) throw new FileNotFoundException("Executable identity is unavailable");
            return id;
        }

        public static string ResolveDirectory(string path) { return ObserveDirectory(path).CanonicalPath; }

        public static DirectoryIdentity ObserveDirectory(string path)
        {
            string current = Normalize(path), final, id;
            string root = Root(current);
            var remaining = new List<string>();
            // Ascend only through proven absent entries. Do not inspect unrelated ancestors
            // above the first existing directory (which may have different access rights).
            while (true)
            {
                if (Observe(current, true, out final, out id))
                {
                    string suffix = string.Join("\\", remaining);
                    return new DirectoryIdentity(suffix.Length == 0 ? final : final + "\\" + suffix, id, suffix);
                }
                if (string.Equals(current, root, StringComparison.OrdinalIgnoreCase))
                    throw new DirectoryNotFoundException("Profile volume is unavailable");
                int separator = current.LastIndexOf('\\');
                string segment = current.Substring(separator + 1);
                if (segment.IndexOf('~') >= 0) throw new InvalidOperationException("A missing short-name profile alias cannot be verified");
                remaining.Insert(0, segment);
                current = separator < root.Length ? root : current.Substring(0, separator);
            }
        }
    }
}
