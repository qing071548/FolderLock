using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Xml;

namespace FolderLock.Core
{
    public enum VaultStatus
    {
        NotConfigured,
        Locked,
        Unlocked,
        Unclean,
        Missing
    }

    public sealed class ManifestEntry
    {
        public string Path;
        public bool IsDirectory;
        public long Length;
        public long MtimeUtcTicks;
    }

    public sealed class VaultSession : IDisposable
    {
        internal string FolderPath;
        internal byte[] MasterKey;
        internal byte[] PasswordEncKey;
        internal byte[] PasswordMacKey;
        internal byte[] Salt;
        internal int Iterations;
        private bool _disposed;

        internal VaultSession(string folderPath, byte[] masterKey, byte[] passwordEncKey, byte[] passwordMacKey, byte[] salt, int iterations)
        {
            FolderPath = folderPath;
            MasterKey = masterKey;
            PasswordEncKey = passwordEncKey;
            PasswordMacKey = passwordMacKey;
            Salt = salt;
            Iterations = iterations;
        }

        public bool VerifyPassword(string password)
        {
            if (_disposed) throw new ObjectDisposedException("VaultSession");
            byte[] derived = CryptoBox.DerivePasswordKeys(password, Salt, Iterations);
            try
            {
                byte[] enc = new byte[32];
                byte[] mac = new byte[32];
                Buffer.BlockCopy(derived, 0, enc, 0, 32);
                Buffer.BlockCopy(derived, 32, mac, 0, 32);
                return CryptoBox.FixedTimeEquals(enc, PasswordEncKey) &&
                       CryptoBox.FixedTimeEquals(mac, PasswordMacKey);
            }
            finally { Array.Clear(derived, 0, derived.Length); }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (MasterKey != null) Array.Clear(MasterKey, 0, MasterKey.Length);
            if (PasswordEncKey != null) Array.Clear(PasswordEncKey, 0, PasswordEncKey.Length);
            if (PasswordMacKey != null) Array.Clear(PasswordMacKey, 0, PasswordMacKey.Length);
            if (Salt != null) Array.Clear(Salt, 0, Salt.Length);
            MasterKey = null; PasswordEncKey = null; PasswordMacKey = null; Salt = null;
        }
    }

    /// <summary>
    /// Owns the protected-folder list, every encryption operation and the in-memory
    /// session keys. No password or key is ever written to disk.
    /// </summary>
    public sealed class VaultManager : IDisposable
    {
        public const string ContainerName = ".flockvault";
        public const string MarkerDirName = ".flockopen";
        public const string MarkerName = "open.marker";
        public const string TempDirName = ".flocktmp";
        private const int MaxManifestBytes = 64 * 1024 * 1024;
        public const int MinPasswordLength = 6;

        private readonly object _gate = new object();
        private readonly string _appDir;
        private readonly string _dataDir;
        private readonly string _configPath;
        private readonly List<string> _paths = new List<string>();
        private readonly Dictionary<string, VaultSession> _sessions = new Dictionary<string, VaultSession>(StringComparer.OrdinalIgnoreCase);
        private bool _disposed;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetFileAttributesW(string fileName, uint attributes);

        public event EventHandler Changed;

        public VaultManager(string appDir, string dataDir)
        {
            if (String.IsNullOrWhiteSpace(appDir)) throw new ArgumentException("appDir");
            if (String.IsNullOrWhiteSpace(dataDir)) throw new ArgumentException("dataDir");
            _appDir = FsUtil.Normalize(appDir);
            _dataDir = FsUtil.Normalize(dataDir);
            _configPath = Path.Combine(_dataDir, "vaults.xml");
            Directory.CreateDirectory(_dataDir);
            LoadConfig();
        }

        public string AppDirectory { get { return _appDir; } }
        public string DataDirectory { get { return _dataDir; } }
        public string ConfigPath { get { return _configPath; } }

        public string[] GetProtectedPaths()
        {
            lock (_gate) { return _paths.ToArray(); }
        }

        public static bool IsInternalName(string name)
        {
            return !String.IsNullOrEmpty(name) && name.StartsWith(".flock", StringComparison.OrdinalIgnoreCase);
        }

        public static string ContainerPath(string folder) { return Path.Combine(folder, ContainerName); }
        public static string MarkerDirectory(string folder) { return Path.Combine(folder, MarkerDirName); }
        public static string MarkerPath(string folder) { return Path.Combine(folder, MarkerDirName, MarkerName); }
        public static string TempDirectory(string folder) { return Path.Combine(folder, TempDirName); }

        private void LoadConfig()
        {
            if (!File.Exists(_configPath)) return;
            try
            {
                XmlDocument doc = new XmlDocument();
                doc.XmlResolver = null;
                doc.Load(_configPath);
                XmlNodeList nodes = doc.SelectNodes("/FolderLock/Vaults/Vault");
                if (nodes != null)
                {
                    foreach (XmlNode node in nodes)
                    {
                        XmlElement el = node as XmlElement;
                        if (el == null) continue;
                        string path = el.GetAttribute("path");
                        if (String.IsNullOrWhiteSpace(path)) continue;
                        string norm = FsUtil.Normalize(path);
                        if (!ContainsPath(norm)) _paths.Add(norm);
                    }
                }
            }
            catch
            {
                // Keep running even if the XML is damaged; do not silently discard it.
                try { File.Copy(_configPath, _configPath + ".unreadable.bak", true); } catch { }
            }
        }

        private void SaveConfig()
        {
            Directory.CreateDirectory(_dataDir);
            string tmp = _configPath + ".tmp";
            XmlWriterSettings settings = new XmlWriterSettings();
            settings.Indent = true;
            settings.Encoding = new UTF8Encoding(false);
            using (XmlWriter w = XmlWriter.Create(tmp, settings))
            {
                w.WriteStartDocument();
                w.WriteStartElement("FolderLock");
                w.WriteAttributeString("version", "1");
                w.WriteStartElement("Vaults");
                foreach (string path in _paths)
                {
                    w.WriteStartElement("Vault");
                    w.WriteAttributeString("path", path);
                    w.WriteEndElement();
                }
                w.WriteEndElement();
                w.WriteEndElement();
                w.WriteEndDocument();
            }
            if (File.Exists(_configPath)) File.Delete(_configPath);
            File.Move(tmp, _configPath);
        }

        private void OnChanged()
        {
            EventHandler handler = Changed;
            if (handler != null)
            {
                try { handler(this, EventArgs.Empty); } catch { }
            }
        }

        private bool ContainsPath(string norm)
        {
            foreach (string p in _paths)
            {
                if (String.Equals(p, norm, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        /// <summary>Refresh status after external changes (e.g. folder deleted).</summary>
        public VaultStatus GetStatus(string folderPath)
        {
            string norm;
            try { norm = FsUtil.Normalize(folderPath); } catch { return VaultStatus.NotConfigured; }
            lock (_gate)
            {
                return GetStatusLocked(norm);
            }
        }

        private VaultStatus GetStatusLocked(string norm)
        {
            bool configured = ContainsPath(norm);
            bool hasSession = _sessions.ContainsKey(norm);
            if (!FsUtil.DirectoryExists(norm)) return configured ? VaultStatus.Missing : VaultStatus.NotConfigured;
            bool marker = FsUtil.PathExists(MarkerPath(norm));
            bool container = FsUtil.PathExists(ContainerPath(norm));
            if (marker) return hasSession ? VaultStatus.Unlocked : VaultStatus.Unclean;
            if (container) return hasSession ? VaultStatus.Unlocked : VaultStatus.Locked;
            if (hasSession) return VaultStatus.Unlocked;
            if (configured) return VaultStatus.Unclean;
            return VaultStatus.NotConfigured;
        }

        /// <summary>Returns the configured protected root that contains or equals location, or null.</summary>
        public string MatchProtectedPath(string location)
        {
            if (String.IsNullOrWhiteSpace(location)) return null;
            string norm;
            try { norm = FsUtil.Normalize(location); } catch { return null; }
            lock (_gate)
            {
                foreach (string p in _paths)
                {
                    if (FsUtil.IsSameOrInside(norm, p)) return p;
                }
            }
            return null;
        }

        public bool HasActiveSession(string location)
        {
            if (String.IsNullOrWhiteSpace(location)) return false;
            string norm;
            try { norm = FsUtil.Normalize(location); } catch { return false; }
            lock (_gate)
            {
                foreach (KeyValuePair<string, VaultSession> kv in _sessions)
                {
                    if (FsUtil.IsSameOrInside(norm, kv.Key)) return true;
                }
            }
            return false;
        }

        public bool IsProtectedOrInside(string location)
        {
            return MatchProtectedPath(location) != null;
        }

        private void ValidatePathForNewVault(string norm)
        {
            if (!FsUtil.DirectoryExists(norm))
                throw new VaultOperationException("文件夹不存在： " + norm);
            if (FsUtil.IsReparsePoint(norm))
                throw new VaultOperationException("不能保护符号链接或联接点文件夹，请选择它指向的真实文件夹。");
            string root = Path.GetPathRoot(norm);
            if (String.Equals(FsUtil.Normalize(root), norm, StringComparison.OrdinalIgnoreCase))
                throw new VaultOperationException("不能保护整个磁盘根目录，请选择一个具体文件夹。");
            if (FsUtil.IsSameOrInside(norm, _appDir) || FsUtil.IsSameOrInside(_appDir, norm) || FsUtil.IsSameOrInside(norm, _dataDir))
                throw new VaultOperationException("不能保护 FolderLock 程序自身或包含它的上级文件夹。请选择其他文件夹。");
            foreach (string existing in _paths)
            {
                if (String.Equals(existing, norm, StringComparison.OrdinalIgnoreCase))
                    throw new VaultOperationException("这个文件夹已经在保护列表中。");
                if (FsUtil.IsSameOrInside(norm, existing) || FsUtil.IsSameOrInside(existing, norm))
                    throw new VaultOperationException("不能嵌套保护：“" + existing + "” 与所选文件夹存在包含关系。");
            }
            if (!FsUtil.DirectoryExists(norm))
                throw new VaultOperationException("文件夹不存在。");
        }

        private void EnsureNoReservedEntries(string folder)
        {
            string lp = FsUtil.Long(folder);
            foreach (string file in Directory.GetFiles(lp))
            {
                if (IsInternalName(Path.GetFileName(file)))
                    throw new VaultOperationException("文件夹根部存在以 .flock 开头的文件（" + Path.GetFileName(file) + "），与 FolderLock 内部文件重名，请先重命名它。");
            }
            foreach (string dir in Directory.GetDirectories(lp))
            {
                if (IsInternalName(Path.GetFileName(dir)))
                    throw new VaultOperationException("文件夹根部存在以 .flock 开头的目录（" + Path.GetFileName(dir) + "），与 FolderLock 内部文件重名，请先重命名它。");
            }
        }

        private static void EnsurePasswordQuality(string password, string label)
        {
            if (password == null || password.Length < MinPasswordLength)
                throw new VaultOperationException((label ?? "密码") + "至少需要 " + MinPasswordLength + " 个字符。");
        }

        public void AddVault(string folderPath, string password)
        {
            if (String.IsNullOrWhiteSpace(folderPath)) throw new VaultOperationException("请选择要保护的文件夹。");
            EnsurePasswordQuality(password, "密码");
            string norm = FsUtil.Normalize(folderPath);
            lock (_gate)
            {
                ValidatePathForNewVault(norm);
                EnsureNoReservedEntries(norm);
                byte[] salt = CryptoBox.RandomBytes(16);
                byte[] derived = CryptoBox.DerivePasswordKeys(password, salt, CryptoBox.DefaultIterations);
                byte[] enc = new byte[32], mac = new byte[32], master = CryptoBox.RandomBytes(32);
                Buffer.BlockCopy(derived, 0, enc, 0, 32);
                Buffer.BlockCopy(derived, 32, mac, 0, 32);
                Array.Clear(derived, 0, derived.Length);
                VaultSession session = new VaultSession(norm, master, enc, mac, salt, CryptoBox.DefaultIterations);
                bool committed = false;
                try
                {
                    // Save the path first so a crash in the middle of the first
                    // lock still leaves enough information for recovery.
                    _paths.Add(norm);
                    SaveConfig();
                    try
                    {
                        LockCore(session);
                        committed = true;
                    }
                    catch
                    {
                        bool containerExists = FsUtil.PathExists(ContainerPath(norm));
                        bool markerExists = FsUtil.PathExists(MarkerPath(norm));
                        if (!containerExists && !markerExists)
                        {
                            _paths.RemoveAll(delegate(string p) { return String.Equals(p, norm, StringComparison.OrdinalIgnoreCase); });
                            SaveConfig();
                        }
                        throw;
                    }
                }
                finally
                {
                    session.Dispose();
                }
                if (committed)
                {
                    // Initial protection ends in the locked state.
                    TryCleanEmptyMarker(norm);
                    OnChanged();
                }
            }
        }

        public void Unlock(string folderPath, string password)
        {
            if (password == null) throw new VaultWrongPasswordException();
            string norm = FsUtil.Normalize(folderPath);
            lock (_gate)
            {
                if (_sessions.ContainsKey(norm))
                    throw new VaultOperationException("这个文件夹当前已经解锁。");
                VaultStatus status = GetStatusLocked(norm);
                if (status == VaultStatus.Missing)
                    throw new VaultOperationException("受保护的文件夹已不存在： " + norm);
                if (status != VaultStatus.Locked)
                    throw new VaultOperationException("文件夹状态不允许直接解锁（" + status + "），请先处理异常状态。");
                UnlockLockedVault(norm, password);
                OnChanged();
            }
        }

        /// <summary>Verifies the password and extracts a locked container, activating a session.</summary>
        private VaultSession UnlockLockedVault(string norm, string password)
        {
            string container = ContainerPath(norm);
            VaultHeader header;
            FileStream fs;
            OpenAndReadHeader(container, out header, out fs);
            using (fs)
            {
                byte[] derived = CryptoBox.DerivePasswordKeys(password, header.Salt, header.Iterations);
                byte[] enc = new byte[32], mac = new byte[32];
                Buffer.BlockCopy(derived, 0, enc, 0, 32);
                Buffer.BlockCopy(derived, 32, mac, 0, 32);
                Array.Clear(derived, 0, derived.Length);
                byte[] master = CryptoBox.UnwrapMasterKey(header, enc, mac);
                try
                {
                    byte[] dataEnc, dataMac;
                    CryptoBox.DeriveDataKeys(master, out dataEnc, out dataMac);
                    try
                    {
                        VerifyPayload(fs, header, dataMac);
                        ExtractPayload(fs, header, dataEnc, dataMac, norm);
                    }
                    finally
                    {
                        Array.Clear(dataEnc, 0, dataEnc.Length);
                        Array.Clear(dataMac, 0, dataMac.Length);
                    }
                }
                catch
                {
                    Array.Clear(master, 0, master.Length);
                    throw;
                }
                VaultSession session = new VaultSession(norm, master, enc, mac, (byte[])header.Salt.Clone(), header.Iterations);
                _sessions[norm] = session;
                return session;
            }
        }

        private void ExtractPayload(FileStream fs, VaultHeader header, byte[] dataEnc, byte[] dataMac, string rootFolder)
        {
            long cipherLen = header.PayloadLength - 48;
            string temp = TempDirectory(rootFolder);
            string staging = Path.Combine(temp, "unpack");
            if (FsUtil.DirectoryExists(temp)) FsUtil.ForceDeleteDirectory(temp);
            Directory.CreateDirectory(FsUtil.Long(staging));
            SetFileAttributesW(FsUtil.Long(temp), 0x2);
            bool markerCreated = false;
            bool movingStarted = false;
            List<ManifestEntry> entries = null;
            try
            {
                fs.Position = VaultHeader.Size;
                byte[] iv = CryptoBox.ReadExact(fs, 16);
                BoundedReadStream bounded = new BoundedReadStream(fs, cipherLen);
                using (AesCryptoServiceProvider aes = new AesCryptoServiceProvider())
                {
                    aes.KeySize = 256;
                    aes.Mode = CipherMode.CBC;
                    aes.Padding = PaddingMode.PKCS7;
                    aes.Key = dataEnc;
                    aes.IV = iv;
                    using (CryptoStream cs = new CryptoStream(bounded, aes.CreateDecryptor(), CryptoStreamMode.Read))
                    {
                        byte[] lenBytes = ReadExactStream(cs, 8);
                        long manifestCompressedLength = BitConverter.ToInt64(lenBytes, 0);
                        if (manifestCompressedLength <= 0 || manifestCompressedLength > MaxManifestBytes)
                            throw new VaultCorruptedException("保险箱清单长度无效，文件可能已损坏。");
                        byte[] compressed = ReadExactStream(cs, (int)manifestCompressedLength);
                        byte[] manifestBytes = Gunzip(compressed);
                        entries = ParseManifest(manifestBytes);
                        foreach (ManifestEntry e in entries)
                        {
                            string target = Path.Combine(rootFolder, e.Path.Replace('/', '\\'));
                            if (e.IsDirectory)
                            {
                                Directory.CreateDirectory(FsUtil.Long(Path.Combine(staging, e.Path.Replace('/', '\\'))));
                            }
                            else
                            {
                                string stageFile = Path.Combine(staging, e.Path.Replace('/', '\\'));
                                string parent = Path.GetDirectoryName(stageFile);
                                if (!Directory.Exists(FsUtil.Long(parent))) Directory.CreateDirectory(FsUtil.Long(parent));
                                using (FileStream output = new FileStream(FsUtil.Long(stageFile), FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072))
                                {
                                    CopyExact(cs, output, e.Length, dataMac, null);
                                }
                            }
                        }
                        byte[] drain = new byte[1];
                        while (cs.Read(drain, 0, 1) > 0) { }
                    }
                }
                // All plaintext has been extracted and padding validated. Refuse to
                // overwrite a file that appeared in the folder while it was locked.
                string[] topLevel = TopLevelEntries(staging);
                foreach (string name in topLevel)
                {
                    string target = Path.Combine(rootFolder, name);
                    if (FsUtil.PathExists(target))
                        throw new VaultOperationException("文件夹中已存在同名项目“" + name + "”，无法解锁。请先移走该重名项目再重试。");
                }
                CreateMarker(rootFolder);
                markerCreated = true;
                movingStarted = true;
                foreach (string name in topLevel)
                {
                    FsUtil.Move(Path.Combine(staging, name), Path.Combine(rootFolder, name));
                }
                // Re-apply timestamps after moving (a rename preserves them on NTFS,
                // but explicitly restoring makes behavior consistent across volumes).
                foreach (ManifestEntry e in ParseManifestFromStagingTopLevel(entries))
                {
                    try
                    {
                        string target = Path.Combine(rootFolder, e.Path.Replace('/', '\\'));
                        if (e.IsDirectory) Directory.SetLastWriteTimeUtc(FsUtil.Long(target), new DateTime(e.MtimeUtcTicks, DateTimeKind.Utc));
                        else File.SetLastWriteTimeUtc(FsUtil.Long(target), new DateTime(e.MtimeUtcTicks, DateTimeKind.Utc));
                    }
                    catch { }
                }
                FsUtil.ForceDeleteDirectory(temp);
                SetHiddenIfPresent(ContainerPath(rootFolder));
        }
            catch
            {
                // If no plaintext was moved out, leave the folder in the clean locked
                // state. Once files have started moving, keep the marker so the next
                // start offers recovery instead of silently exposing plaintext.
                if (markerCreated && !movingStarted)
                {
                    try { FsUtil.ForceDeleteDirectory(MarkerDirectory(rootFolder)); } catch { }
                }
                try { if (!movingStarted) FsUtil.ForceDeleteDirectory(temp); } catch { }
                throw;
            }
        }

        private static IEnumerable<ManifestEntry> ParseManifestFromStagingTopLevel(List<ManifestEntry> entries)
        {
            return entries;
        }

        private void CreateMarker(string folder)
        {
            string dir = MarkerDirectory(folder);
            Directory.CreateDirectory(FsUtil.Long(dir));
            SetFileAttributesW(FsUtil.Long(dir), 0x2);
            byte[] magic = Encoding.ASCII.GetBytes("FLOPEN1\0");
            byte[] data = new byte[magic.Length + 12];
            Buffer.BlockCopy(magic, 0, data, 0, magic.Length);
            Buffer.BlockCopy(BitConverter.GetBytes(1), 0, data, magic.Length, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(DateTime.UtcNow.Ticks), 0, data, magic.Length + 4, 8);
            File.WriteAllBytes(FsUtil.Long(MarkerPath(folder)), data);
        }

        private static void TryCleanEmptyMarker(string folder)
        {
            string dir = MarkerDirectory(folder);
            try
            {
                if (!FsUtil.DirectoryExists(dir)) return;
                FsUtil.ForceDeleteDirectory(dir);
            }
            catch { }
            SetHiddenIfPresent(ContainerPath(folder));
        }

        private static void SetHiddenIfPresent(string path)
        {
            try { if (FsUtil.PathExists(path)) SetFileAttributesW(FsUtil.Long(path), 0x2); } catch { }
        }

        private static string[] TopLevelEntries(string root)
        {
            string lp = FsUtil.Long(root);
            List<string> names = new List<string>();
            foreach (string f in Directory.GetFiles(lp)) names.Add(Path.GetFileName(f));
            foreach (string d in Directory.GetDirectories(lp)) names.Add(Path.GetFileName(d));
            names.Sort(StringComparer.Ordinal);
            return names.ToArray();
        }

        /// <summary>Re-encrypts the currently unlocked plaintext with the session key.</summary>
        public void Relock(string folderPath)
        {
            string norm = FsUtil.Normalize(folderPath);
            lock (_gate)
            {
                VaultSession session;
                if (!_sessions.TryGetValue(norm, out session))
                    throw new VaultOperationException("这个文件夹当前没有已解锁的会话。");
                LockCore(session);
                _sessions.Remove(norm);
                session.Dispose();
                OnChanged();
            }
        }

        /// <summary>Starts protection or re-locking from plaintext with fresh keys.</summary>
        private void LockCore(VaultSession session)
        {
            string folder = session.FolderPath;
            if (!FsUtil.DirectoryExists(folder)) throw new VaultOperationException("文件夹已不存在： " + folder);
            if (FsUtil.IsReparsePoint(folder)) throw new VaultOperationException("文件夹已变为符号链接或联接点，拒绝加密。");

            string temp = TempDirectory(folder);
            if (FsUtil.DirectoryExists(temp)) FsUtil.ForceDeleteDirectory(temp);
            Directory.CreateDirectory(FsUtil.Long(temp));
            SetFileAttributesW(FsUtil.Long(temp), 0x2);
            string tempFile = Path.Combine(temp, "vault.tmp");
            string container = ContainerPath(folder);
            try
            {
                EnsureNoReservedEntriesOnlyForNew(folder, session);
                List<ManifestEntry> entries;
                long plainTotal;
                byte[] manifestCompressed = BuildManifest(folder, out entries, out plainTotal);
                long plainLength = 8 + manifestCompressed.Length + plainTotal;
                long cipherLength = ((plainLength / 16L) + 1L) * 16L;
                long payloadLength = 16 + cipherLength + 32;
                byte[] salt = (byte[])session.Salt.Clone();
                int iterations = session.Iterations;
                VaultHeader header = CryptoBox.CreateHeader(session.PasswordEncKey, session.PasswordMacKey, salt, iterations, session.MasterKey, payloadLength);
                byte[] headerBytes = header.BuildBytes();
                byte[] prefixBytes = header.BuildPrefix();

                byte[] dataEnc, dataMac;
                CryptoBox.DeriveDataKeys(session.MasterKey, out dataEnc, out dataMac);
                try
                {
                    byte[] iv = CryptoBox.RandomBytes(16);
                    using (FileStream fs = new FileStream(FsUtil.Long(tempFile), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 131072))
                    {
                        fs.Write(headerBytes, 0, headerBytes.Length);
                        fs.Write(iv, 0, iv.Length);
                        using (HMACSHA256 hmac = new HMACSHA256(dataMac))
                        {
                            hmac.TransformBlock(iv, 0, iv.Length, null, 0);
                            using (HmacWriteStream macStream = new HmacWriteStream(fs, hmac))
                            using (AesCryptoServiceProvider aes = new AesCryptoServiceProvider())
                            {
                                aes.KeySize = 256;
                                aes.Mode = CipherMode.CBC;
                                aes.Padding = PaddingMode.PKCS7;
                                aes.Key = dataEnc;
                                aes.IV = iv;
                                using (CryptoStream cs = new CryptoStream(macStream, aes.CreateEncryptor(), CryptoStreamMode.Write))
                                {
                                    byte[] lenBytes = BitConverter.GetBytes((long)manifestCompressed.Length);
                                    cs.Write(lenBytes, 0, 8);
                                    cs.Write(manifestCompressed, 0, manifestCompressed.Length);
                                    foreach (ManifestEntry e in entries)
                                    {
                                        if (e.IsDirectory) continue;
                                        string source = Path.Combine(folder, e.Path.Replace('/', '\\'));
                                        using (FileStream input = new FileStream(FsUtil.Long(source), FileMode.Open, FileAccess.Read, FileShare.Read, 131072))
                                        {
                                            byte[] buffer = new byte[131072];
                                            long remaining = e.Length;
                                            while (remaining > 0)
                                            {
                                                int want = (int)Math.Min(buffer.Length, remaining);
                                                int n = input.Read(buffer, 0, want);
                                                if (n <= 0)
                                                    throw new VaultOperationException("文件在加密过程中变小或被删除：“" + e.Path + "”。请关闭占用它的程序后重试。");
                                                cs.Write(buffer, 0, n);
                                                remaining -= n;
                                            }
                                        }
                                    }
                                    cs.FlushFinalBlock();
                                }
                            }
                            hmac.TransformFinalBlock(new byte[0], 0, 0);
                            byte[] tag = hmac.Hash;
                            fs.Write(tag, 0, tag.Length);
                            fs.Flush(true);
                        }
                    }
                    long expectedSize = VaultHeader.Size + payloadLength;
                    long actualSize = new FileInfo(FsUtil.Long(tempFile)).Length;
                    if (actualSize != expectedSize)
                        throw new VaultOperationException("加密写入的保险箱大小异常，已中止锁定。actual=" + actualSize + " expected=" + expectedSize + " plain=" + plainLength + " cipher=" + cipherLength + " manifest=" + manifestCompressed.Length + " files=" + plainTotal);
                }
                finally
                {
                    Array.Clear(dataEnc, 0, dataEnc.Length);
                    Array.Clear(dataMac, 0, dataMac.Length);
                }

                // Refuse to commit if plaintext changed while we were encrypting it.
                List<ManifestEntry> verifyEntries;
                long verifyTotal;
                byte[] verifyCompressed = BuildManifest(folder, out verifyEntries, out verifyTotal);
                if (!BytesEqual(manifestCompressed, verifyCompressed))
                    throw new VaultOperationException("加密期间文件夹内容发生了变化。请关闭正在写入其中的程序后重试。");

                // Commit: replace old container atomically, then mark unlocked, then
                // delete the plaintext and finally remove the unlock marker.
                FsUtil.MoveReplace(tempFile, container);
                SetHiddenIfPresent(container);
                if (!FsUtil.PathExists(MarkerPath(folder))) CreateMarker(folder);
                // Delete every root item we snapshotted (and any newly-created
                // non-internal plaintext still present) so no readable copy remains.
                foreach (string entry in TopLevelEntries(folder))
                {
                    if (IsInternalName(entry)) continue;
                    string full = Path.Combine(folder, entry);
                    if (FsUtil.IsReparsePoint(full))
                    {
                        // Remove the link itself, not the target it points at.
                        try { File.Delete(FsUtil.Long(full)); } catch { }
                        try { Directory.Delete(FsUtil.Long(full), false); } catch { }
                        continue;
                    }
                    if (FsUtil.DirectoryExists(full)) FsUtil.ForceDeleteDirectory(full);
                    else FsUtil.ForceDeleteFile(full);
                }
                string[] leftovers = TopLevelEntries(folder);
                foreach (string name in leftovers)
                {
                    if (!IsInternalName(name))
                        throw new VaultOperationException("文件夹中仍有未能加密的内容（可能被其他程序占用）：“" + name + "”。文件夹保持解锁状态，请关闭占用程序后重试锁定。");
                }
                RemoveMarker(folder);
                FsUtil.ForceDeleteDirectory(temp);
            }
            finally
            {
                try { if (FsUtil.DirectoryExists(temp)) FsUtil.ForceDeleteDirectory(temp); } catch { }
            }
        }

        private void EnsureNoReservedEntriesOnlyForNew(string folder, VaultSession session)
        {
            // On re-lock our own internal names are expected; on first lock
            // reserved entries were rejected before this method was reached.
        }

        private static void RemoveMarker(string folder)
        {
            string dir = MarkerDirectory(folder);
            if (FsUtil.DirectoryExists(dir)) FsUtil.ForceDeleteDirectory(dir);
        }

        private static bool BytesEqual(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        public void RemoveProtection(string folderPath, string password)
        {
            string norm = FsUtil.Normalize(folderPath);
            lock (_gate)
            {
                VaultStatus status = GetStatusLocked(norm);
                if (status == VaultStatus.Missing)
                    throw new VaultOperationException("文件夹已不存在。");
                if (status == VaultStatus.NotConfigured)
                    throw new VaultOperationException("这个文件夹尚未受 FolderLock 保护。");
                if (status == VaultStatus.Unclean)
                    throw new VaultOperationException("这个文件夹处于未正常锁定的异常状态，请先恢复锁定后再取消保护。");
                VaultSession session;
                _sessions.TryGetValue(norm, out session);
                if (status == VaultStatus.Locked)
                {
                    session = UnlockLockedVault(norm, password);
                }
                else if (status == VaultStatus.Unlocked)
                {
                    if (session == null || !session.VerifyPassword(password))
                        throw new VaultWrongPasswordException();
                }
                // Password verified. Plaintext is now present in the folder.
                FsUtil.ForceDeleteFile(ContainerPath(norm));
                if (FsUtil.DirectoryExists(MarkerDirectory(norm))) FsUtil.ForceDeleteDirectory(MarkerDirectory(norm));
                if (FsUtil.DirectoryExists(TempDirectory(norm))) FsUtil.ForceDeleteDirectory(TempDirectory(norm));
                if (session != null)
                {
                    _sessions.Remove(norm);
                    session.Dispose();
                }
                _paths.RemoveAll(delegate(string p) { return String.Equals(p, norm, StringComparison.OrdinalIgnoreCase); });
                SaveConfig();
                OnChanged();
            }
        }

        /// <summary>
        /// Forgets a protection entry whose folder no longer exists. No plaintext or
        /// container is touched because the folder is already gone.
        /// </summary>
        public void RemoveMissingPath(string folderPath)
        {
            string norm = FsUtil.Normalize(folderPath);
            lock (_gate)
            {
                VaultStatus status = GetStatusLocked(norm);
                if (status != VaultStatus.Missing)
                    throw new VaultOperationException("只有已经不存在的受保护文件夹才能移除记录。");
                _paths.RemoveAll(delegate(string p) { return String.Equals(p, norm, StringComparison.OrdinalIgnoreCase); });
                SaveConfig();
                OnChanged();
            }
        }

        /// <summary>
        /// Recovery for a folder left with plaintext and the unlock marker after a
        /// crash or forced termination. keepChanges=true encrypts current content;
        /// false discards plaintext and restores the last safely locked snapshot.
        /// </summary>
        public void RecoverUnclean(string folderPath, string password, bool keepChanges)
        {
            string norm = FsUtil.Normalize(folderPath);
            lock (_gate)
            {
                VaultStatus status = GetStatusLocked(norm);
                if (status != VaultStatus.Unclean)
                    throw new VaultOperationException("这个文件夹当前不需要恢复（" + status + "）。");
                bool hasContainer = FsUtil.PathExists(ContainerPath(norm));
                if (!hasContainer)
                {
                    if (!keepChanges)
                        throw new VaultOperationException("没有可回退的加密快照。请设置一个新密码重新加密当前的内容。");
                    RecoverOrphanLocked(norm, password);
                    OnChanged();
                    return;
                }
                VaultHeader header;
                FileStream fs;
                OpenAndReadHeader(ContainerPath(norm), out header, out fs);
                byte[] derived = CryptoBox.DerivePasswordKeys(password, header.Salt, header.Iterations);
                byte[] enc = new byte[32], mac = new byte[32];
                Buffer.BlockCopy(derived, 0, enc, 0, 32);
                Buffer.BlockCopy(derived, 32, mac, 0, 32);
                Array.Clear(derived, 0, derived.Length);
                byte[] master;
                try
                {
                    using (fs)
                    {
                        master = CryptoBox.UnwrapMasterKey(header, enc, mac);
                        byte[] de, dm;
                        CryptoBox.DeriveDataKeys(master, out de, out dm);
                        try { VerifyPayload(fs, header, dm); }
                        finally { Array.Clear(de, 0, de.Length); Array.Clear(dm, 0, dm.Length); }
                    }
                }
                catch
                {
                    Array.Clear(enc, 0, enc.Length); Array.Clear(mac, 0, mac.Length);
                    throw;
                }
                if (keepChanges)
                {
                    VaultSession session = new VaultSession(norm, master, enc, mac, (byte[])header.Salt.Clone(), header.Iterations);
                    try
                    {
                        if (FsUtil.DirectoryExists(TempDirectory(norm))) FsUtil.ForceDeleteDirectory(TempDirectory(norm));
                        LockCore(session);
                    }
                    finally { session.Dispose(); }
                }
                else
                {
                    Array.Clear(master, 0, master.Length);
                    Array.Clear(enc, 0, enc.Length);
                    Array.Clear(mac, 0, mac.Length);
                    if (FsUtil.DirectoryExists(TempDirectory(norm))) FsUtil.ForceDeleteDirectory(TempDirectory(norm));
                    foreach (string entry in TopLevelEntries(norm))
                    {
                        if (IsInternalName(entry)) continue;
                        string full = Path.Combine(norm, entry);
                        if (FsUtil.IsReparsePoint(full))
                        {
                            try { File.Delete(FsUtil.Long(full)); } catch { }
                            try { Directory.Delete(FsUtil.Long(full), false); } catch { }
                        }
                        else if (FsUtil.DirectoryExists(full)) FsUtil.ForceDeleteDirectory(full);
                        else FsUtil.ForceDeleteFile(full);
                    }
                    RemoveMarker(norm);
                    SetHiddenIfPresent(ContainerPath(norm));
                }
                OnChanged();
            }
        }

        /// <summary>Re-protects plaintext whose container was lost, using a new password.</summary>
        public void RecoverOrphanLocked(string folderPath, string newPassword)
        {
            EnsurePasswordQuality(newPassword, "新密码");
            string norm = FsUtil.Normalize(folderPath);
            lock (_gate)
            {
                VaultStatus status = GetStatusLocked(norm);
                if (status != VaultStatus.Unclean)
                    throw new VaultOperationException("这个文件夹当前不需要重新加密。");
                if (FsUtil.PathExists(ContainerPath(norm)))
                    throw new VaultOperationException("文件夹中仍有加密快照，请使用原密码恢复。");
                if (!FsUtil.DirectoryExists(norm))
                    throw new VaultOperationException("文件夹不存在。");
                byte[] salt = CryptoBox.RandomBytes(16);
                byte[] derived = CryptoBox.DerivePasswordKeys(newPassword, salt, CryptoBox.DefaultIterations);
                byte[] enc = new byte[32], mac = new byte[32], master = CryptoBox.RandomBytes(32);
                Buffer.BlockCopy(derived, 0, enc, 0, 32);
                Buffer.BlockCopy(derived, 32, mac, 0, 32);
                Array.Clear(derived, 0, derived.Length);
                VaultSession session = new VaultSession(norm, master, enc, mac, salt, CryptoBox.DefaultIterations);
                try
                {
                    if (FsUtil.DirectoryExists(TempDirectory(norm))) FsUtil.ForceDeleteDirectory(TempDirectory(norm));
                    LockCore(session);
                }
                finally { session.Dispose(); }
                OnChanged();
            }
        }

        public void Refresh()
        {
            OnChanged();
        }

        private static void OpenAndReadHeader(string containerPath, out VaultHeader header, out FileStream fs)
        {
            fs = null;
            try
            {
                fs = new FileStream(FsUtil.Long(containerPath), FileMode.Open, FileAccess.Read, FileShare.Read, 65536);
                long fileLength = fs.Length;
                if (fileLength < VaultHeader.Size)
                    throw new VaultCorruptedException("保险箱文件不完整或已损坏。");
                byte[] headerBytes = CryptoBox.ReadExact(fs, VaultHeader.Size);
                header = VaultHeader.Parse(headerBytes, 0, headerBytes.Length);
                if (fileLength != VaultHeader.Size + header.PayloadLength)
                    throw new VaultCorruptedException("保险箱文件大小与头部记录不一致，可能被截断或损坏。");
            }
            catch
            {
                if (fs != null) { fs.Dispose(); fs = null; }
                throw;
            }
        }

        private static void VerifyPayload(FileStream fs, VaultHeader header, byte[] dataMac)
        {
            long cipherLen = header.PayloadLength - 48;
            fs.Position = VaultHeader.Size;
            byte[] iv = CryptoBox.ReadExact(fs, 16);
            using (HMACSHA256 hmac = new HMACSHA256(dataMac))
            {
                hmac.TransformBlock(iv, 0, iv.Length, null, 0);
                byte[] buffer = new byte[131072];
                long remaining = cipherLen;
                while (remaining > 0)
                {
                    int want = (int)Math.Min(buffer.Length, remaining);
                    int n = fs.Read(buffer, 0, want);
                    if (n <= 0) throw new VaultCorruptedException("保险箱密文数据不完整。");
                    hmac.TransformBlock(buffer, 0, n, null, 0);
                    remaining -= n;
                }
                byte[] tag = CryptoBox.ReadExact(fs, 32);
                hmac.TransformFinalBlock(new byte[0], 0, 0);
                byte[] computed = hmac.Hash;
                if (!CryptoBox.FixedTimeEquals(tag, computed))
                    throw new VaultCorruptedException("保险箱完整性校验失败，密文可能已损坏或被篡改。");
            }
        }

        private static byte[] ReadExactStream(Stream stream, int count)
        {
            byte[] data = new byte[count];
            int read = 0;
            while (read < count)
            {
                int n = stream.Read(data, read, count - read);
                if (n <= 0) throw new VaultCorruptedException("保险箱清单数据不完整，文件可能已损坏。");
                read += n;
            }
            return data;
        }

        private static void CopyExact(Stream input, Stream output, long length, byte[] unused, object unused2)
        {
            byte[] buffer = new byte[131072];
            long remaining = length;
            while (remaining > 0)
            {
                int want = (int)Math.Min(buffer.Length, remaining);
                int n = input.Read(buffer, 0, want);
                if (n <= 0) throw new VaultCorruptedException("保险箱内容数据不完整，文件可能已损坏。");
                output.Write(buffer, 0, n);
                remaining -= n;
            }
        }

        private static byte[] BuildManifest(string folder, out List<ManifestEntry> entries, out long totalFileBytes)
        {
            entries = new List<ManifestEntry>();
            totalFileBytes = 0;
            string lp = FsUtil.Long(folder);
            string[] files = Directory.GetFiles(lp);
            string[] dirs = Directory.GetDirectories(lp);
            List<string> top = new List<string>();
            foreach (string f in files) top.Add(Path.GetFileName(f));
            foreach (string d in dirs) top.Add(Path.GetFileName(d));
            top.Sort(StringComparer.Ordinal);
            foreach (string name in top)
            {
                if (IsInternalName(name)) continue;
                string full = Path.Combine(folder, name);
                FileAttributes attrs = File.GetAttributes(FsUtil.Long(full));
                if ((attrs & FileAttributes.ReparsePoint) != 0)
                    throw new VaultOperationException("文件夹中包含符号链接或联接点（" + name + "）。为保证不把链接目标一并加密，请先移除或移走它。");
                if ((attrs & FileAttributes.Directory) != 0)
                    AddDirectoryToManifest(folder, full, "", entries, ref totalFileBytes);
                else
                {
                    FileInfo info = new FileInfo(FsUtil.Long(full));
                    ManifestEntry e = new ManifestEntry();
                    e.Path = name;
                    e.IsDirectory = false;
                    e.Length = info.Length;
                    e.MtimeUtcTicks = info.LastWriteTimeUtc.Ticks;
                    entries.Add(e);
                    totalFileBytes = checked(totalFileBytes + info.Length);
                }
            }
            MemoryStream raw = new MemoryStream();
            using (BinaryWriter w = new BinaryWriter(raw, Encoding.UTF8, true))
            {
                w.Write((long)entries.Count);
                foreach (ManifestEntry e in entries)
                {
                    w.Write(e.IsDirectory ? (byte)1 : (byte)0);
                    w.Write(e.Path);
                    w.Write(e.Length);
                    w.Write(e.MtimeUtcTicks);
                }
                w.Flush();
            }
            return Gzip(raw.ToArray());
        }

        private static void AddDirectoryToManifest(string root, string fullPath, string relativePrefix, List<ManifestEntry> entries, ref long totalFileBytes)
        {
            DirectoryInfo di = new DirectoryInfo(FsUtil.Long(fullPath));
            string rel = relativePrefix.Length == 0 ? di.Name : relativePrefix + "/" + di.Name;
            ManifestEntry de = new ManifestEntry();
            de.Path = rel;
            de.IsDirectory = true;
            de.Length = 0;
            de.MtimeUtcTicks = di.LastWriteTimeUtc.Ticks;
            entries.Add(de);
            string[] files = Directory.GetFiles(FsUtil.Long(fullPath));
            string[] dirs = Directory.GetDirectories(FsUtil.Long(fullPath));
            List<string> names = new List<string>();
            foreach (string f in files) names.Add(Path.GetFileName(f));
            foreach (string d in dirs) names.Add(Path.GetFileName(d));
            names.Sort(StringComparer.Ordinal);
            foreach (string name in names)
            {
                string child = Path.Combine(fullPath, name);
                FileAttributes attrs = File.GetAttributes(FsUtil.Long(child));
                if ((attrs & FileAttributes.ReparsePoint) != 0)
                    throw new VaultOperationException("文件夹中包含符号链接或联接点（" + rel + "/" + name + "）。请先移除它后再加密。");
                if ((attrs & FileAttributes.Directory) != 0)
                    AddDirectoryToManifest(root, child, rel, entries, ref totalFileBytes);
                else
                {
                    FileInfo info = new FileInfo(FsUtil.Long(child));
                    ManifestEntry e = new ManifestEntry();
                    e.Path = rel + "/" + name;
                    e.IsDirectory = false;
                    e.Length = info.Length;
                    e.MtimeUtcTicks = info.LastWriteTimeUtc.Ticks;
                    entries.Add(e);
                    totalFileBytes = checked(totalFileBytes + info.Length);
                }
            }
        }

        private static byte[] Gzip(byte[] data)
        {
            using (MemoryStream output = new MemoryStream())
            {
                using (GZipStream gz = new GZipStream(output, CompressionMode.Compress, true))
                {
                    gz.Write(data, 0, data.Length);
                }
                return output.ToArray();
            }
        }

        private static byte[] Gunzip(byte[] data)
        {
            try
            {
                using (MemoryStream input = new MemoryStream(data))
                using (GZipStream gz = new GZipStream(input, CompressionMode.Decompress))
                using (MemoryStream output = new MemoryStream())
                {
                    byte[] buffer = new byte[81920];
                    int n;
                    while ((n = gz.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        output.Write(buffer, 0, n);
                        if (output.Length > MaxManifestBytes)
                            throw new VaultCorruptedException("保险箱清单异常过大。");
                    }
                    return output.ToArray();
                }
            }
            catch (VaultCorruptedException) { throw; }
            catch (Exception ex)
            {
                throw new VaultCorruptedException("保险箱清单无法解压：" + ex.Message);
            }
        }

        private static List<ManifestEntry> ParseManifest(byte[] raw)
        {
            List<ManifestEntry> entries = new List<ManifestEntry>();
            try
            {
                using (MemoryStream ms = new MemoryStream(raw, false))
                using (BinaryReader r = new BinaryReader(ms, Encoding.UTF8, true))
                {
                    long count = r.ReadInt64();
                    if (count < 0 || count > 2000000)
                        throw new VaultCorruptedException("保险箱清单条目数量异常。");
                    HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    for (long i = 0; i < count; i++)
                    {
                        byte type = r.ReadByte();
                        if (type != 0 && type != 1) throw new VaultCorruptedException("保险箱清单包含未知条目类型。");
                        ManifestEntry e = new ManifestEntry();
                        e.IsDirectory = type == 1;
                        e.Path = r.ReadString();
                        e.Length = r.ReadInt64();
                        e.MtimeUtcTicks = r.ReadInt64();
                        if (e.Path.Length == 0 || e.Path.Length > 32767)
                            throw new VaultCorruptedException("保险箱清单路径长度异常。");
                        string[] parts = e.Path.Split('/');
                        char[] invalid = Path.GetInvalidFileNameChars();
                        if (parts.Length == 0 || VaultManager.IsInternalName(parts[0]) || VaultManager.IsInternalName(e.Path))
                            throw new VaultCorruptedException("保险箱清单与内部文件冲突。");
                        foreach (string part in parts)
                        {
                            if (part.Length == 0 || part == "." || part == ".." || part.IndexOfAny(invalid) >= 0)
                                throw new VaultCorruptedException("保险箱清单包含非法相对路径。");
                            string stem = part;
                            int dot = stem.IndexOf('.');
                            if (dot >= 0) stem = stem.Substring(0, dot);
                            stem = stem.TrimEnd(' ');
                            string upper = stem.ToUpperInvariant();
                            if (upper == "CON" || upper == "PRN" || upper == "AUX" || upper == "NUL" ||
                                (upper.Length == 4 && (upper.StartsWith("COM") || upper.StartsWith("LPT")) && upper[3] >= '1' && upper[3] <= '9'))
                                throw new VaultCorruptedException("保险箱清单包含系统保留名称。");
                        }
                        if (!seen.Add(e.Path)) throw new VaultCorruptedException("保险箱清单包含重复路径。");
                        if (!e.IsDirectory && (e.Length < 0 || e.Length > Int64.MaxValue / 2))
                            throw new VaultCorruptedException("保险箱清单文件长度异常。");
                        entries.Add(e);
                    }
                    if (ms.Position != raw.Length) throw new VaultCorruptedException("保险箱清单尾部包含多余数据。");
                }
            }
            catch (VaultCorruptedException) { throw; }
            catch (Exception ex)
            {
                throw new VaultCorruptedException("保险箱清单格式损坏：" + ex.Message);
            }
            return entries;
        }

        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
                foreach (VaultSession s in _sessions.Values) s.Dispose();
                _sessions.Clear();
            }
        }
    }
}
