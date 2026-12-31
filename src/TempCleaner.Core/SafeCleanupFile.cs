using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace TempCleaner
{
    // Both desktop and CLI cleanup use the same Windows handle and snapshot checks.
    public static class SafeCleanupFile
    {
        private const uint ReadAttributes = 0x80;
        private const uint DeleteAccess = 0x10000;
        private const uint ShareRead = 1;
        private const uint ShareAll = 7;
        private const uint OpenExisting = 3;
        private const uint OpenLinkOrDirectory = 0x02200000;
        private const int FileDispositionInfo = 4;
        private const int FileDispositionInfoEx = 21;
        private const uint DeleteIgnoringReadOnly = 0x11;

        public sealed class Snapshot
        {
            private readonly FileInformation info;

            internal Snapshot(FileInformation information) { info = information; }
            public FileAttributes Attributes { get { return (FileAttributes)info.Attributes; } }
            public bool IsDirectory { get { return (Attributes & FileAttributes.Directory) != 0; } }
            public long WrittenFileTime { get { return info.Written; } }
            public long Length { get { return ((long)info.SizeHigh << 32) | info.SizeLow; } }

            public bool Matches(Snapshot other)
            {
                return IsDirectory == other.IsDirectory &&
                    info.Volume == other.info.Volume && info.IndexHigh == other.info.IndexHigh &&
                    info.IndexLow == other.info.IndexLow && info.Created == other.info.Created &&
                    (IsDirectory || (Length == other.Length && info.Written == other.info.Written &&
                        info.Links == other.info.Links));
            }
        }

        public sealed class DirectoryGuard : IDisposable
        {
            private readonly List<SafeFileHandle> handles = new List<SafeFileHandle>();
            public Snapshot Snapshot { get; private set; }

            internal DirectoryGuard(string path, string approvedRoot, Snapshot approvedSnapshot)
            {
                var ancestry = new Stack<string>();
                for (string part = path; part != null; part = Path.GetDirectoryName(part))
                    ancestry.Push(part);

                try
                {
                    foreach (string part in ancestry)
                    {
                        // Omit write/delete sharing while each ancestor is held.
                        SafeFileHandle handle = Open(part, ReadAttributes, ShareRead);
                        handles.Add(handle);
                        Snapshot = Inspect(handle);
                        if (!Snapshot.IsDirectory)
                            throw new IOException("An ancestor is not a directory.");
                        if (approvedSnapshot != null && String.Equals(part, approvedRoot, StringComparison.OrdinalIgnoreCase) &&
                            !approvedSnapshot.Matches(Snapshot))
                            throw new IOException("The approved cleanup directory changed after analysis.");
                    }
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            public void Dispose()
            {
                for (int i = handles.Count - 1; i >= 0; i--)
                    handles[i].Dispose();
                handles.Clear();
            }
        }

        public static DirectoryGuard GuardDirectory(string path)
        {
            return new DirectoryGuard(LocalPath(path), null, null);
        }

        public static DirectoryGuard GuardDirectory(string path, string root, Snapshot expectedRoot)
        {
            return new DirectoryGuard(LocalPath(path), LocalPath(root), expectedRoot);
        }

        public static Snapshot ReadEntry(string path)
        {
            using (SafeFileHandle handle = Open(LocalPath(path), 0, ShareAll))
                return Inspect(handle);
        }

        public static long DeleteEntry(string path, Snapshot expected, string root, Snapshot expectedRoot)
        {
            string full = LocalPath(path);
            string approvedRoot = LocalPath(root);
            if (expected == null || expectedRoot == null ||
                !full.StartsWith(approvedRoot + "\\", StringComparison.OrdinalIgnoreCase))
                throw new IOException("The entry is outside the approved cleanup directory.");

            using (new DirectoryGuard(Path.GetDirectoryName(full), approvedRoot, expectedRoot))
            using (SafeFileHandle handle = Open(full, DeleteAccess | ReadAttributes, 0))
            {
                Snapshot current = Inspect(handle);
                if (!expected.Matches(current))
                    throw new IOException("The entry changed after analysis.");

                uint disposition = DeleteIgnoringReadOnly;
                if (!SetFileInformationByHandle(handle, FileDispositionInfoEx, ref disposition, 4))
                {
                    int error = Marshal.GetLastWin32Error();
                    if (error != 1 && error != 50 && error != 87)
                        throw new Win32Exception(error);

                    disposition = 1;
                    if (!SetFileInformationByHandle(handle, FileDispositionInfo, ref disposition, 1))
                        throw new Win32Exception(Marshal.GetLastWin32Error());
                }
                return current.IsDirectory ? 0 : current.Length;
            }
        }

        private static string LocalPath(string path)
        {
            if (String.IsNullOrEmpty(path) || path.Length < 3 || path[1] != ':' ||
                path[2] != '\\' || path.IndexOf(':', 2) >= 0)
                throw new IOException("Cleanup requires an absolute local drive path.");
            string full = Path.GetFullPath(path);
            return full.Length == 3 ? full : full.TrimEnd('\\');
        }

        private static SafeFileHandle Open(string path, uint access, uint share)
        {
            var handle = CreateFileW(@"\\?\" + path, access, share, IntPtr.Zero,
                OpenExisting, OpenLinkOrDirectory, IntPtr.Zero);
            if (handle.IsInvalid)
            {
                int error = Marshal.GetLastWin32Error();
                handle.Dispose();
                throw new Win32Exception(error);
            }
            return handle;
        }

        private static Snapshot Inspect(SafeFileHandle handle)
        {
            FileInformation info;
            if (!GetFileInformationByHandle(handle, out info))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            if (((FileAttributes)info.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("A junction or other reparse point was skipped.");
            return new Snapshot(info);
        }

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        internal struct FileInformation
        {
            internal uint Attributes;
            internal long Created;
            internal long Accessed;
            internal long Written;
            internal uint Volume;
            internal uint SizeHigh;
            internal uint SizeLow;
            internal uint Links;
            internal uint IndexHigh;
            internal uint IndexLow;
        }

        [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFileW(string path, uint access, uint share,
            IntPtr security, uint creation, uint flags, IntPtr template);

        [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
        private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out FileInformation information);

        [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
        private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int informationClass,
            ref uint information, uint size);
    }
}
