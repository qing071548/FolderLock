using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;

namespace FolderLock.Core
{
    internal static class FsUtil
    {
        private const int MoveFileReplaceExisting = 0x1;
        private const int MoveFileWriteThrough = 0x8;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool MoveFileExW(string existingFileName, string newFileName, int flags);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetFileAttributesW(string fileName, uint attributes);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetFileAttributesW(string fileName);

        private const uint InvalidFileAttributes = 0xFFFFFFFF;

        public static string Normalize(string path)
        {
            if (String.IsNullOrWhiteSpace(path)) throw new VaultOperationException("文件夹路径为空。");
            string full = Path.GetFullPath(path.Trim());
            string root = Path.GetPathRoot(full);
            if (full.Length > root.Length)
                full = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return full;
        }

        public static string Long(string path)
        {
            if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) return path;
            if (path.StartsWith(@"\\", StringComparison.Ordinal))
                return @"\\?\UNC\" + path.Substring(2);
            return @"\\?\" + path;
        }

        public static bool IsSameOrInside(string candidate, string root)
        {
            if (String.IsNullOrEmpty(candidate) || String.IsNullOrEmpty(root)) return false;
            candidate = NormalizeLoose(candidate);
            root = NormalizeLoose(root);
            if (String.Equals(candidate, root, StringComparison.OrdinalIgnoreCase)) return true;
            string prefix = root.EndsWith("\\", StringComparison.Ordinal) ? root : root + "\\";
            return candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }

        private static string NormalizeLoose(string path)
        {
            try { return Normalize(path); }
            catch { return path.TrimEnd('\\', '/'); }
        }

        public static bool DirectoryExists(string path)
        {
            return (GetFileAttributesW(Long(path)) & 0x10) != 0 && GetFileAttributesW(Long(path)) != InvalidFileAttributes;
        }

        public static bool PathExists(string path)
        {
            return GetFileAttributesW(Long(path)) != InvalidFileAttributes;
        }

        public static bool IsReparsePoint(string path)
        {
            uint attrs = GetFileAttributesW(Long(path));
            if (attrs == InvalidFileAttributes) return false;
            return (attrs & 0x400) != 0;
        }

        public static uint GetAttributesRaw(string path)
        {
            return GetFileAttributesW(Long(path));
        }

        public static void Move(string source, string destination)
        {
            if (!MoveFileExW(Long(source), Long(destination), 0))
            {
                int err = Marshal.GetLastWin32Error();
                throw new IOException("无法移动“" + source + "”： " + new Win32Exception(err).Message);
            }
        }

        public static void MoveReplace(string source, string destination)
        {
            if (!MoveFileExW(Long(source), Long(destination), MoveFileReplaceExisting | MoveFileWriteThrough))
            {
                int err = Marshal.GetLastWin32Error();
                throw new IOException("无法替换“" + destination + "”： " + new Win32Exception(err).Message);
            }
        }

        public static void ForceDeleteDirectory(string path)
        {
            string lp = Long(path);
            if (!Directory.Exists(lp)) return;
            foreach (string file in Directory.GetFiles(lp))
            {
                try { File.SetAttributes(file, FileAttributes.Normal); } catch { }
                File.Delete(file);
            }
            foreach (string dir in Directory.GetDirectories(lp))
            {
                ForceDeleteDirectory(dir);
            }
            try { File.SetAttributes(lp, FileAttributes.Normal); } catch { }
            Directory.Delete(lp, false);
        }

        public static void ForceDeleteFile(string path)
        {
            string lp = Long(path);
            if (!File.Exists(lp)) return;
            try { File.SetAttributes(lp, FileAttributes.Normal); } catch { }
            File.Delete(lp);
        }

        public static string SafeRelativeCombine(string root, string relativePath)
        {
            if (String.IsNullOrEmpty(relativePath))
                throw new VaultCorruptedException("保险箱清单包含空路径。");
            if (relativePath.IndexOf(':') >= 0 || relativePath.StartsWith("\\", StringComparison.Ordinal) ||
                relativePath.StartsWith("/", StringComparison.Ordinal) || Path.IsPathRooted(relativePath))
                throw new VaultCorruptedException("保险箱清单包含非法绝对路径。");
            char[] invalid = Path.GetInvalidFileNameChars();
            string normalized = relativePath.Replace('/', '\\');
            string[] parts = normalized.Split('\\');
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i];
                if (part.Length == 0 || part == "." || part == "..")
                    throw new VaultCorruptedException("保险箱清单包含非法相对路径。");
                if (part.IndexOfAny(invalid) >= 0)
                    throw new VaultCorruptedException("保险箱清单包含非法文件名字符。");
                if (i == 0 && VaultManager.IsInternalName(part))
                    throw new VaultCorruptedException("保险箱清单包含保留名称。");
            }
            string rootNorm = Normalize(root);
            string full = Path.GetFullPath(Path.Combine(rootNorm, normalized));
            if (!IsSameOrInside(full, rootNorm) || String.Equals(full, rootNorm, StringComparison.OrdinalIgnoreCase))
                throw new VaultCorruptedException("保险箱清单试图写入文件夹之外的位置。");
            return full;
        }

        public static string CombineLong(string root, string relativePath)
        {
            return Long(Path.Combine(root, relativePath.Replace('/', '\\')));
        }
    }
}
