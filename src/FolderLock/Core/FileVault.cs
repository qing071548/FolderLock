using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Xml;

namespace FolderLock.Core
{
    /// <summary>
    /// Header for a single-file FolderLock container. The layout mirrors VaultHeader
    /// (136 bytes) but uses its own magic ("FLOCKF1\0") so a file container is never
    /// mistaken for a folder vault.
    /// </summary>
    public sealed class FileVaultHeader
    {
        public const int Size = 136;
        public const int PrefixSize = 104;
        public const int KeyCheckOffset = 104;
        public const int PayloadLengthOffset = 96;
        public const int SaltOffset = 16;
        public const int WrapIvOffset = 32;
        public const int WrappedKeyOffset = 48;
        public const uint CurrentVersion = 1;

        private static readonly byte[] MagicBytes =
            new byte[] { 0x46, 0x4C, 0x4F, 0x43, 0x4B, 0x46, 0x31, 0x00 }; // FLOCKF1\0

        public uint Version = CurrentVersion;
        public int Iterations;
        public byte[] Salt = new byte[16];
        public byte[] WrapIV = new byte[16];
        public byte[] WrappedKey = new byte[48];
        public long PayloadLength;
        public byte[] KeyCheck = new byte[32];

        public byte[] BuildPrefix()
        {
            if (Salt == null || Salt.Length != 16) throw new VaultCorruptedException("加密文件头部数据无效。");
            if (WrapIV == null || WrapIV.Length != 16) throw new VaultCorruptedException("加密文件头部数据无效。");
            if (WrappedKey == null || WrappedKey.Length != 48) throw new VaultCorruptedException("加密文件头部数据无效。");
            byte[] data = new byte[PrefixSize];
            Buffer.BlockCopy(MagicBytes, 0, data, 0, 8);
            WriteUInt32(data, 8, Version);
            WriteUInt32(data, 12, unchecked((uint)Iterations));
            Buffer.BlockCopy(Salt, 0, data, SaltOffset, 16);
            Buffer.BlockCopy(WrapIV, 0, data, WrapIvOffset, 16);
            Buffer.BlockCopy(WrappedKey, 0, data, WrappedKeyOffset, 48);
            WriteInt64(data, PayloadLengthOffset, PayloadLength);
            return data;
        }

        public byte[] BuildBytes()
        {
            byte[] prefix = BuildPrefix();
            byte[] data = new byte[Size];
            Buffer.BlockCopy(prefix, 0, data, 0, PrefixSize);
            Buffer.BlockCopy(KeyCheck, 0, data, KeyCheckOffset, 32);
            return data;
        }

        public static FileVaultHeader Parse(byte[] data, int offset, int count)
        {
            if (data == null || count < Size || offset < 0 || offset + Size > data.Length)
                throw new VaultCorruptedException("加密文件不完整或已损坏。");
            for (int i = 0; i < 8; i++)
            {
                if (data[offset + i] != MagicBytes[i])
                    throw new VaultCorruptedException("这不是有效的 FolderLock 加密文件，或文件已损坏。");
            }
            FileVaultHeader h = new FileVaultHeader();
            h.Version = ReadUInt32(data, offset + 8);
            uint iters = ReadUInt32(data, offset + 12);
            h.PayloadLength = ReadInt64(data, offset + PayloadLengthOffset);
            Buffer.BlockCopy(data, offset + SaltOffset, h.Salt, 0, 16);
            Buffer.BlockCopy(data, offset + WrapIvOffset, h.WrapIV, 0, 16);
            Buffer.BlockCopy(data, offset + WrappedKeyOffset, h.WrappedKey, 0, 48);
            Buffer.BlockCopy(data, offset + KeyCheckOffset, h.KeyCheck, 0, 32);
            if (h.Version != CurrentVersion)
                throw new VaultCorruptedException("加密文件格式版本不受支持。");
            if (iters < 10000 || iters > 1000000)
                throw new VaultCorruptedException("加密文件头部参数无效。");
            h.Iterations = (int)iters;
            if (h.PayloadLength < 64 || h.PayloadLength > Int64.MaxValue - Size ||
                ((h.PayloadLength - 48) % 16) != 0)
                throw new VaultCorruptedException("加密文件长度信息无效或文件已损坏。");
            return h;
        }

        private static void WriteUInt32(byte[] b, int o, uint v)
        {
            b[o] = (byte)v; b[o + 1] = (byte)(v >> 8); b[o + 2] = (byte)(v >> 16); b[o + 3] = (byte)(v >> 24);
        }

        private static void WriteInt64(byte[] b, int o, long v)
        {
            ulong u = unchecked((ulong)v);
            for (int i = 0; i < 8; i++) b[o + i] = (byte)(u >> (8 * i));
        }

        private static uint ReadUInt32(byte[] b, int o)
        {
            return (uint)(b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24));
        }

        private static long ReadInt64(byte[] b, int o)
        {
            ulong u = 0;
            for (int i = 0; i < 8; i++) u |= ((ulong)b[o + i]) << (8 * i);
            return unchecked((long)u);
        }
    }

    /// <summary>
    /// A temporarily unlocked file. The original encrypted container is kept as the
    /// protection record; re-locking uses the same master key so recovery tickets remain valid.
    /// </summary>
    public sealed class FileVaultSession : IDisposable
    {
        public string ContainerPath { get; private set; }
        public string PlaintextPath { get; private set; }
        internal FileVaultHeader Header { get; private set; }
        internal byte[] MasterKey { get; private set; }
        internal byte[] PasswordMacKey { get; private set; }
        private bool _disposed;

        internal FileVaultSession(string containerPath, string plaintextPath, FileVaultHeader header,
            byte[] masterKey, byte[] passwordMacKey)
        {
            ContainerPath = containerPath;
            PlaintextPath = plaintextPath;
            Header = header;
            MasterKey = (byte[])masterKey.Clone();
            PasswordMacKey = (byte[])passwordMacKey.Clone();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (MasterKey != null) { Array.Clear(MasterKey, 0, MasterKey.Length); MasterKey = null; }
            if (PasswordMacKey != null) { Array.Clear(PasswordMacKey, 0, PasswordMacKey.Length); PasswordMacKey = null; }
        }
    }

    /// <summary>
    /// One-file encryption. A protected file is replaced by "&lt;original name&gt;.flock".
    /// Entering the password restores a plaintext copy for temporary use while keeping the
    /// container and the recovery record. Re-locking encrypts the changed file back into the
    /// same container. Protection is only removed by the explicit RemoveFileProtection calls.
    /// The payload is authenticated before any plaintext is written to the destination.
    /// </summary>
    public sealed class FileVaultManager
    {
        public const string Extension = ".flock";
        private const int MaxMetadataBytes = 65536;
        private static readonly byte[] MetadataMagic =
            new byte[] { 0x46, 0x4C, 0x4F, 0x43, 0x4B, 0x46, 0x31, 0x00 }; // FLOCKF1\0

        private readonly VaultManager _folders;
        private readonly string _appDir;
        private readonly string _dataDir;
        private const string FileIndexName = "encrypted-files.xml";
        private const string UnlockedStateName = "unlocked-files.xml";
        private readonly Dictionary<string, FileVaultSession> _sessions =
            new Dictionary<string, FileVaultSession>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _unlockedRecords =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public FileVaultManager(VaultManager folders)
        {
            if (folders == null) throw new ArgumentNullException("folders");
            _folders = folders;
            _appDir = folders.AppDirectory;
            _dataDir = folders.DataDirectory;
            LoadUnlockedRecords();
        }

        public static bool IsContainerPath(string path)
        {
            return !String.IsNullOrEmpty(path) &&
                   path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);
        }

        public static string ContainerPathFor(string sourcePath)
        {
            return sourcePath + Extension;
        }

        /// <summary>
        /// Lists the .flock containers that FolderLock created. This index is only
        /// for the management UI; encryption and decryption never trust it.
        /// </summary>
        public string[] GetEncryptedFilePaths()
        {
            List<string> result = new List<string>();
            try
            {
                string index = Path.Combine(_dataDir, FileIndexName);
                if (!File.Exists(index)) return new string[0];
                XmlDocument document = new XmlDocument();
                document.XmlResolver = null;
                document.Load(index);
                XmlNodeList nodes = document.SelectNodes("/FolderLock/Files/File");
                if (nodes != null)
                {
                    foreach (XmlNode node in nodes)
                    {
                        XmlElement element = node as XmlElement;
                        if (element == null) continue;
                        string value = element.GetAttribute("path");
                        if (String.IsNullOrWhiteSpace(value)) continue;
                        try { value = FsUtil.Normalize(value); }
                        catch { continue; }
                        bool duplicate = false;
                        foreach (string existing in result)
                        {
                            if (String.Equals(existing, value, StringComparison.OrdinalIgnoreCase)) { duplicate = true; break; }
                        }
                        if (!duplicate) result.Add(value);
                    }
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("Reading encrypted file index failed", ex);
                return new string[0];
            }
            return result.ToArray();
        }

        public void RememberEncryptedFile(string containerPath)
        {
            try
            {
                if (String.IsNullOrWhiteSpace(containerPath)) return;
                string norm = FsUtil.Normalize(containerPath);
                if (!IsContainerPath(norm)) return;
                List<string> entries = new List<string>(GetEncryptedFilePaths());
                foreach (string entry in entries)
                {
                    if (String.Equals(entry, norm, StringComparison.OrdinalIgnoreCase)) return;
                }
                entries.Add(norm);
                SaveEncryptedFilePaths(entries);
            }
            catch (Exception ex)
            {
                // The container and its password remain authoritative. A UI index
                // problem must never make an otherwise successful encryption fail.
                AppLog.Error("Could not record encrypted file " + containerPath, ex);
            }
        }

        public void ForgetEncryptedFile(string containerPath)
        {
            try
            {
                if (String.IsNullOrWhiteSpace(containerPath)) return;
                string norm = FsUtil.Normalize(containerPath);
                List<string> entries = new List<string>(GetEncryptedFilePaths());
                int removed = entries.RemoveAll(delegate(string entry)
                {
                    return String.Equals(entry, norm, StringComparison.OrdinalIgnoreCase);
                });
                if (removed > 0) SaveEncryptedFilePaths(entries);
            }
            catch (Exception ex)
            {
                AppLog.Error("Could not remove encrypted file record " + containerPath, ex);
            }
        }

        private void SaveEncryptedFilePaths(List<string> entries)
        {
            Directory.CreateDirectory(_dataDir);
            XmlDocument document = new XmlDocument();
            XmlElement root = document.CreateElement("FolderLock");
            document.AppendChild(root);
            XmlElement files = document.CreateElement("Files");
            root.AppendChild(files);
            foreach (string entry in entries)
            {
                XmlElement item = document.CreateElement("File");
                item.SetAttribute("path", entry);
                files.AppendChild(item);
            }
            string index = Path.Combine(_dataDir, FileIndexName);
            string temp = index + ".tmp";
            document.Save(temp);
            File.Copy(temp, index, true);
            File.Delete(temp);
        }

        private string UnlockedStatePath
        {
            get { return Path.Combine(_dataDir, UnlockedStateName); }
        }

        private void LoadUnlockedRecords()
        {
            _unlockedRecords.Clear();
            try
            {
                string state = UnlockedStatePath;
                if (!File.Exists(state)) return;
                XmlDocument document = new XmlDocument();
                document.XmlResolver = null;
                document.Load(state);
                XmlNodeList nodes = document.SelectNodes("/FolderLock/Unlocked/File");
                if (nodes == null) return;
                foreach (XmlNode node in nodes)
                {
                    XmlElement element = node as XmlElement;
                    if (element == null) continue;
                    string container = element.GetAttribute("container");
                    string plain = element.GetAttribute("plain");
                    if (String.IsNullOrWhiteSpace(container) || String.IsNullOrWhiteSpace(plain)) continue;
                    try
                    {
                        container = FsUtil.Normalize(container);
                        plain = FsUtil.Normalize(plain);
                    }
                    catch { continue; }
                    if (IsContainerPath(container)) _unlockedRecords[container] = plain;
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("Reading unlocked file state failed", ex);
                _unlockedRecords.Clear();
            }
        }

        private void SaveUnlockedRecords()
        {
            try
            {
                Directory.CreateDirectory(_dataDir);
                string state = UnlockedStatePath;
                if (_unlockedRecords.Count == 0)
                {
                    if (File.Exists(state)) File.Delete(state);
                    return;
                }
                XmlDocument document = new XmlDocument();
                XmlElement root = document.CreateElement("FolderLock");
                document.AppendChild(root);
                XmlElement unlocked = document.CreateElement("Unlocked");
                root.AppendChild(unlocked);
                foreach (KeyValuePair<string, string> pair in _unlockedRecords)
                {
                    XmlElement item = document.CreateElement("File");
                    item.SetAttribute("container", pair.Key);
                    item.SetAttribute("plain", pair.Value);
                    unlocked.AppendChild(item);
                }
                string temp = state + ".tmp";
                document.Save(temp);
                File.Copy(temp, state, true);
                File.Delete(temp);
            }
            catch (Exception ex)
            {
                AppLog.Error("Saving unlocked file state failed", ex);
            }
        }

        public bool HasActiveSession(string containerPath)
        {
            if (String.IsNullOrWhiteSpace(containerPath)) return false;
            try { return _sessions.ContainsKey(FsUtil.Normalize(containerPath)); }
            catch { return false; }
        }

        public bool HasPendingUnlockRecord(string containerPath)
        {
            if (String.IsNullOrWhiteSpace(containerPath)) return false;
            try
            {
                string norm = FsUtil.Normalize(containerPath);
                string plain;
                if (!_unlockedRecords.TryGetValue(norm, out plain)) return false;
                return !_sessions.ContainsKey(norm) && FsUtil.PathExists(norm) && FsUtil.PathExists(plain);
            }
            catch { return false; }
        }

        public string GetPlaintextPath(string containerPath)
        {
            if (String.IsNullOrWhiteSpace(containerPath)) return null;
            try
            {
                string norm = FsUtil.Normalize(containerPath);
                FileVaultSession session;
                if (_sessions.TryGetValue(norm, out session)) return session.PlaintextPath;
                string plain;
                return _unlockedRecords.TryGetValue(norm, out plain) ? plain : null;
            }
            catch { return null; }
        }

        public string[] GetUnlockedFilePaths()
        {
            return new List<string>(_sessions.Keys).ToArray();
        }

        public string[] GetPendingUnlockFilePaths()
        {
            List<string> result = new List<string>();
            foreach (KeyValuePair<string, string> pair in _unlockedRecords)
            {
                if (_sessions.ContainsKey(pair.Key)) continue;
                if (FsUtil.PathExists(pair.Key) && FsUtil.PathExists(pair.Value)) result.Add(pair.Key);
            }
            return result.ToArray();
        }

        public void DisposeSessions()
        {
            foreach (FileVaultSession session in _sessions.Values)
            {
                try { session.Dispose(); } catch { }
            }
            _sessions.Clear();
        }

        public string EncryptFile(string sourcePath, string password)
        {
            if (String.IsNullOrWhiteSpace(sourcePath))
                throw new VaultOperationException("文件路径为空。");
            if (password == null || password.Length < VaultManager.MinPasswordLength)
                throw new VaultOperationException("密码至少需要 " + VaultManager.MinPasswordLength + " 个字符。");

            string norm = FsUtil.Normalize(sourcePath);
            if (FsUtil.IsReparsePoint(norm))
                throw new VaultOperationException("不能加密符号链接或联接点，请选择它指向的真实文件。");
            if (FsUtil.DirectoryExists(norm))
                throw new VaultOperationException("请选择一个文件，而不是文件夹。");
            if (!FsUtil.PathExists(norm))
                throw new VaultOperationException("文件不存在： " + norm);
            if (IsContainerPath(norm))
                throw new VaultOperationException("这个文件已经是一个 FolderLock 加密文件。");
            if (VaultManager.IsInternalName(Path.GetFileName(norm)))
                throw new VaultOperationException("文件名以 .flock 开头，是 FolderLock 的保留名称，不能作为普通文件加密。");
            EnsureOutsideFolderLock(norm);
            if (_folders.MatchProtectedPath(norm) != null)
                throw new VaultOperationException("这个文件位于 FolderLock 已保护的文件夹中，已经随文件夹一起加密，无需单独加密。");
            FileAttributes attrs = (FileAttributes)FsUtil.GetAttributesRaw(norm);
            if ((attrs & FileAttributes.System) != 0 || (attrs & FileAttributes.ReadOnly) != 0)
                throw new VaultOperationException("系统文件或只读文件不支持加密，请先取消只读属性并确认它不是系统文件。");

            string container = ContainerPathFor(norm);
            if (FsUtil.PathExists(container))
                throw new VaultOperationException("目标位置已存在加密文件：“" + container + "”。请先重命名或移走它。");
            string dir = Path.GetDirectoryName(norm);
            if (String.IsNullOrEmpty(dir)) throw new VaultOperationException("文件路径无效。");

            string fileName = Path.GetFileName(norm);
            byte[] sourceMeta = BuildMetadata(fileName, 0, 0); // only to validate the name before opening
            string tempFile = Path.Combine(dir, ".flock-encrypt-" + Guid.NewGuid().ToString("N") + ".tmp");
            byte[] derived = null;
            byte[] masterKey = null;
            byte[] dataEnc = null;
            byte[] dataMac = null;
            bool tempCreated = false;
            bool containerCreated = false;
            try
            {
                long sourceLength;
                long writeTicks;
                byte[] metadata;
                using (FileStream source = new FileStream(FsUtil.Long(norm), FileMode.Open, FileAccess.Read, FileShare.Read, 131072))
                {
                    sourceLength = source.Length;
                    writeTicks = File.GetLastWriteTimeUtc(FsUtil.Long(norm)).ToFileTimeUtc();
                    metadata = BuildMetadata(fileName, sourceLength, writeTicks);

                    byte[] salt = CryptoBox.RandomBytes(16);
                    derived = CryptoBox.DerivePasswordKeys(password, salt, CryptoBox.DefaultIterations);
                    byte[] pwdEnc = new byte[32];
                    byte[] pwdMac = new byte[32];
                    Buffer.BlockCopy(derived, 0, pwdEnc, 0, 32);
                    Buffer.BlockCopy(derived, 32, pwdMac, 0, 32);
                    masterKey = CryptoBox.RandomBytes(32);
                    long plainLength = 8L + metadata.Length + sourceLength;
                    long cipherLength = ((plainLength / 16L) + 1L) * 16L;
                    long payloadLength = 16L + cipherLength + 32L;

                    FileVaultHeader header = new FileVaultHeader();
                    header.Version = FileVaultHeader.CurrentVersion;
                    header.Iterations = CryptoBox.DefaultIterations;
                    header.Salt = salt;
                    header.WrapIV = CryptoBox.RandomBytes(16);
                    header.WrappedKey = CryptoBox.AesCbcEncrypt(masterKey, pwdEnc, header.WrapIV);
                    header.PayloadLength = payloadLength;
                    header.KeyCheck = CryptoBox.HmacSha256(pwdMac, header.BuildPrefix());
                    byte[] headerBytes = header.BuildBytes();

                    CryptoBox.DeriveDataKeys(masterKey, out dataEnc, out dataMac);
                    byte[] iv = CryptoBox.RandomBytes(16);
                    using (FileStream fs = new FileStream(FsUtil.Long(tempFile), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 131072))
                    {
                        tempCreated = true;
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
                                    byte[] lenBytes = BitConverter.GetBytes((long)metadata.Length);
                                    cs.Write(lenBytes, 0, 8);
                                    cs.Write(metadata, 0, metadata.Length);
                                    byte[] buffer = new byte[131072];
                                    long remaining = sourceLength;
                                    while (remaining > 0)
                                    {
                                        int want = (int)Math.Min(buffer.Length, remaining);
                                        int n = source.Read(buffer, 0, want);
                                        if (n <= 0)
                                            throw new VaultOperationException("文件在加密过程中变小或被删除；请关闭占用它的程序后重试。");
                                        cs.Write(buffer, 0, n);
                                        remaining -= n;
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
                    long expectedSize = FileVaultHeader.Size + payloadLength;
                    long actualSize = new FileInfo(FsUtil.Long(tempFile)).Length;
                    if (actualSize != expectedSize)
                        throw new VaultOperationException("加密后的文件大小异常，已中止。");
                }

                // The source handle was held for read only; make sure nobody changed it
                // after we closed it and before we commit/remove it.
                if (!FsUtil.PathExists(norm) ||
                    new FileInfo(FsUtil.Long(norm)).Length != sourceLength ||
                    File.GetLastWriteTimeUtc(FsUtil.Long(norm)).ToFileTimeUtc() != writeTicks)
                    throw new VaultOperationException("加密期间原文件发生了变化，已取消本次加密。请关闭正在写入它的程序后重试。");

                FsUtil.Move(tempFile, container);
                containerCreated = true;
                try
                {
                    FsUtil.ForceDeleteFile(norm);
                }
                catch (Exception ex)
                {
                    try { FsUtil.ForceDeleteFile(container); containerCreated = false; } catch { }
                    throw new VaultOperationException("无法移除原文件（可能被其他程序占用），本次加密已取消：" + ex.Message, ex);
                }
                if (FsUtil.PathExists(norm))
                {
                    try { FsUtil.ForceDeleteFile(container); containerCreated = false; } catch { }
                    throw new VaultOperationException("原文件未能移除，本次加密已取消，请关闭占用它的程序后重试。");
                }
                RememberEncryptedFile(container);
                return container;
            }
            finally
            {
                if (derived != null) Array.Clear(derived, 0, derived.Length);
                if (masterKey != null) Array.Clear(masterKey, 0, masterKey.Length);
                if (dataEnc != null) Array.Clear(dataEnc, 0, dataEnc.Length);
                if (dataMac != null) Array.Clear(dataMac, 0, dataMac.Length);
                if (tempCreated && !containerCreated)
                {
                    try { if (FsUtil.PathExists(tempFile)) FsUtil.ForceDeleteFile(tempFile); } catch { }
                }
            }
        }

        public string UnlockFile(string containerPath, string password)
        {
            if (String.IsNullOrWhiteSpace(containerPath))
                throw new VaultOperationException("加密文件路径为空。");
            if (password == null) throw new VaultWrongPasswordException();
            string container = FsUtil.Normalize(containerPath);
            if (FsUtil.DirectoryExists(container))
                throw new VaultOperationException("请选择一个 .flock 加密文件，而不是文件夹。");
            if (!FsUtil.PathExists(container))
                throw new VaultOperationException("加密文件不存在： " + container);
            if (!IsContainerPath(container))
                throw new VaultOperationException("这不是 FolderLock 加密文件（扩展名必须是 " + Extension + "）。");
            if (FsUtil.IsReparsePoint(container))
                throw new VaultOperationException("不能解密符号链接或联接点，请选择它指向的真实文件。");
            EnsureOutsideFolderLock(container);
            if (_folders.MatchProtectedPath(container) != null)
                throw new VaultOperationException("这个文件位于 FolderLock 已保护的文件夹中，请通过文件夹解锁流程处理。");
            if (Path.GetFileName(container).Equals(Extension, StringComparison.OrdinalIgnoreCase))
                throw new VaultOperationException("加密容器名称无效。");

            FileVaultSession active;
            if (_sessions.TryGetValue(container, out active))
            {
                if (FsUtil.PathExists(active.PlaintextPath))
                {
                    // An already-unlocked file may be requested again (for example by
                    // double-clicking its .flock container). Still verify the password,
                    // otherwise a wrong password would be accepted for an active session.
                    FileVaultHeader checkHeader;
                    byte[] checkMaster = null, checkMac = null;
                    try
                    {
                        AuthenticateContainer(container, password, out checkHeader, out checkMaster, out checkMac);
                    }
                    finally
                    {
                        if (checkMaster != null) Array.Clear(checkMaster, 0, checkMaster.Length);
                        if (checkMac != null) Array.Clear(checkMac, 0, checkMac.Length);
                    }
                    return active.PlaintextPath;
                }
                _sessions.Remove(container);
                try { active.Dispose(); } catch { }
                _unlockedRecords.Remove(container);
                SaveUnlockedRecords();
            }

            string dir = Path.GetDirectoryName(container);
            if (String.IsNullOrEmpty(dir)) throw new VaultOperationException("加密文件路径无效。");
            string tempFile = Path.Combine(dir, ".flock-decrypt-" + Guid.NewGuid().ToString("N") + ".tmp");
            byte[] derived = null, pwdEnc = null, pwdMac = null, masterKey = null, dataEnc = null, dataMac = null;
            FileVaultHeader parsedHeader = null;
            bool tempCreated = false;
            bool tempMoved = false;
            string destination = null;
            try
            {
                using (FileStream fs = new FileStream(FsUtil.Long(container), FileMode.Open, FileAccess.Read, FileShare.Read, 131072))
                {
                    if (fs.Length < FileVaultHeader.Size)
                        throw new VaultCorruptedException("加密文件不完整或已损坏。");
                    byte[] headerBytes = CryptoBox.ReadExact(fs, FileVaultHeader.Size);
                    FileVaultHeader header = FileVaultHeader.Parse(headerBytes, 0, headerBytes.Length);
                    parsedHeader = header;
                    if (fs.Length != FileVaultHeader.Size + header.PayloadLength)
                        throw new VaultCorruptedException("加密文件长度异常或文件已损坏。");

                    derived = CryptoBox.DerivePasswordKeys(password, header.Salt, header.Iterations);
                    pwdEnc = new byte[32]; pwdMac = new byte[32];
                    Buffer.BlockCopy(derived, 0, pwdEnc, 0, 32);
                    Buffer.BlockCopy(derived, 32, pwdMac, 0, 32);
                    byte[] expectedCheck = CryptoBox.HmacSha256(pwdMac, header.BuildPrefix());
                    if (!CryptoBox.FixedTimeEquals(expectedCheck, header.KeyCheck))
                        throw new VaultWrongPasswordException();
                    try { masterKey = CryptoBox.AesCbcDecrypt(header.WrappedKey, pwdEnc, header.WrapIV); }
                    catch (CryptographicException) { throw new VaultCorruptedException("加密文件密钥数据已损坏。"); }
                    if (masterKey == null || masterKey.Length != CryptoBox.MasterKeySize)
                        throw new VaultCorruptedException("加密文件密钥长度无效。");
                    CryptoBox.DeriveDataKeys(masterKey, out dataEnc, out dataMac);

                    VerifyPayload(fs, header, dataMac);

                    fs.Position = FileVaultHeader.Size;
                    byte[] iv = CryptoBox.ReadExact(fs, 16);
                    long cipherLength = header.PayloadLength - 16L - 32L;
                    try
                    {
                        using (BoundedReadStream bounded = new BoundedReadStream(fs, cipherLength))
                        using (AesCryptoServiceProvider aes = new AesCryptoServiceProvider())
                        {
                            aes.KeySize = 256;
                            aes.Mode = CipherMode.CBC;
                            aes.Padding = PaddingMode.PKCS7;
                            aes.Key = dataEnc;
                            aes.IV = iv;
                            CryptoStream cs = new CryptoStream(bounded, aes.CreateDecryptor(), CryptoStreamMode.Read);
                            try
                            {
                                byte[] metaLenBytes = CryptoBox.ReadExact(cs, 8);
                                long metaLen = BitConverter.ToInt64(metaLenBytes, 0);
                                if (metaLen < 28 || metaLen > MaxMetadataBytes)
                                    throw new VaultCorruptedException("加密文件元数据无效或文件已损坏。");
                                byte[] metadata = CryptoBox.ReadExact(cs, (int)metaLen);
                                string restoredName;
                                long fileLength;
                                long writeTicks;
                                ParseMetadata(metadata, out restoredName, out fileLength, out writeTicks);
                                destination = Path.Combine(dir, restoredName);
                                if (FsUtil.PathExists(destination))
                                    throw new VaultOperationException("原位置已存在同名文件：“" + destination + "”。请先重命名或移走它，再解密。");

                                using (FileStream output = new FileStream(FsUtil.Long(tempFile), FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072))
                                {
                                    tempCreated = true;
                                    byte[] buffer = new byte[131072];
                                    long remaining = fileLength;
                                    while (remaining > 0)
                                    {
                                        int want = (int)Math.Min(buffer.Length, remaining);
                                        int n = cs.Read(buffer, 0, want);
                                        if (n <= 0)
                                            throw new VaultCorruptedException("加密文件内容不完整或已损坏。");
                                        output.Write(buffer, 0, n);
                                        remaining -= n;
                                    }
                                    if (cs.Read(buffer, 0, 1) != 0)
                                        throw new VaultCorruptedException("加密文件内容长度异常或已损坏。");
                                    output.Flush(true);
                                }
                                try
                                {
                                    DateTime mtime = DateTime.FromFileTimeUtc(writeTicks);
                                    if (mtime.Year < 1601) mtime = DateTime.UtcNow;
                                    File.SetLastWriteTimeUtc(FsUtil.Long(tempFile), mtime);
                                }
                                catch { try { File.SetLastWriteTimeUtc(FsUtil.Long(tempFile), DateTime.UtcNow); } catch { } }
                            }
                            finally
                            {
                                // A partly read decryptor can throw a padding error while being
                                // disposed; never let that mask an explicit conflict/validation error.
                                try { cs.Dispose(); } catch (CryptographicException) { }
                            }
                        }
                    }
                    catch (CryptographicException)
                    {
                        throw new VaultCorruptedException("加密文件数据已损坏，无法解密。");
                    }
                }

                FsUtil.Move(tempFile, destination);
                tempMoved = true;
                // Keep the encrypted container and the recovery record. The plaintext
                // copy is only a temporary working copy that Re-lockFile encrypts again.
                _sessions[container] = new FileVaultSession(container, destination, parsedHeader, masterKey, pwdMac);
                _unlockedRecords[container] = destination;
                SaveUnlockedRecords();
                return destination;
            }
            finally
            {
                if (derived != null) Array.Clear(derived, 0, derived.Length);
                if (pwdEnc != null) Array.Clear(pwdEnc, 0, pwdEnc.Length);
                if (pwdMac != null) Array.Clear(pwdMac, 0, pwdMac.Length);
                if (masterKey != null) Array.Clear(masterKey, 0, masterKey.Length);
                if (dataEnc != null) Array.Clear(dataEnc, 0, dataEnc.Length);
                if (dataMac != null) Array.Clear(dataMac, 0, dataMac.Length);
                if (tempCreated && !tempMoved)
                {
                    try { if (FsUtil.PathExists(tempFile)) FsUtil.ForceDeleteFile(tempFile); } catch { }
                }
            }
        }

        /// <summary>
        /// Encrypts the temporary plaintext copy back into the original .flock container.
        /// The master key, salt and wrapped-key fields are preserved, so the existing
        /// recovery ticket for this file keeps working after every re-lock.
        /// </summary>
        public void RelockFile(string containerPath)
        {
            if (String.IsNullOrWhiteSpace(containerPath))
                throw new VaultOperationException("加密文件路径为空。");
            string container = FsUtil.Normalize(containerPath);
            FileVaultSession session;
            if (!_sessions.TryGetValue(container, out session))
                throw new VaultOperationException("这个文件当前没有已解锁的临时副本，无需重新锁定。");
            RelockSession(session);
        }

        /// <summary>
        /// After an unclean exit the container and the temporary plaintext both remain.
        /// This verifies the original password and locks the current plaintext back into
        /// the container instead of leaving it exposed.
        /// </summary>
        public string RecoverUncleanFile(string containerPath, string password)
        {
            if (String.IsNullOrWhiteSpace(containerPath))
                throw new VaultOperationException("加密文件路径为空。");
            if (password == null) throw new VaultWrongPasswordException();
            string container = FsUtil.Normalize(containerPath);
            string plaintext;
            if (!_unlockedRecords.TryGetValue(container, out plaintext) || !FsUtil.PathExists(plaintext))
                throw new VaultOperationException("没有找到这个文件的临时解锁记录，无法恢复。");
            FileVaultSession active;
            if (_sessions.TryGetValue(container, out active))
            {
                RelockSession(active);
                return plaintext;
            }
            FileVaultHeader header;
            byte[] masterKey;
            byte[] pwdMac;
            AuthenticateContainer(container, password, out header, out masterKey, out pwdMac);
            FileVaultSession session = null;
            try
            {
                session = new FileVaultSession(container, plaintext, header, masterKey, pwdMac);
                RelockSession(session);
                return plaintext;
            }
            finally
            {
                if (masterKey != null) Array.Clear(masterKey, 0, masterKey.Length);
                if (pwdMac != null) Array.Clear(pwdMac, 0, pwdMac.Length);
                if (session != null) session.Dispose();
            }
        }

        private void AuthenticateContainer(string container, string password, out FileVaultHeader header,
            out byte[] masterKey, out byte[] passwordMacKey)
        {
            header = null;
            masterKey = null;
            passwordMacKey = null;
            byte[] derived = null, pwdEnc = null;
            try
            {
                using (FileStream fs = new FileStream(FsUtil.Long(container), FileMode.Open, FileAccess.Read, FileShare.Read, 131072))
                {
                    if (fs.Length < FileVaultHeader.Size)
                        throw new VaultCorruptedException("加密文件不完整或已损坏。");
                    byte[] headerBytes = CryptoBox.ReadExact(fs, FileVaultHeader.Size);
                    FileVaultHeader parsed = FileVaultHeader.Parse(headerBytes, 0, headerBytes.Length);
                    if (fs.Length != FileVaultHeader.Size + parsed.PayloadLength)
                        throw new VaultCorruptedException("加密文件长度异常或文件已损坏。");
                    derived = CryptoBox.DerivePasswordKeys(password, parsed.Salt, parsed.Iterations);
                    pwdEnc = new byte[32];
                    byte[] mac = new byte[32];
                    Buffer.BlockCopy(derived, 0, pwdEnc, 0, 32);
                    Buffer.BlockCopy(derived, 32, mac, 0, 32);
                    byte[] expected = CryptoBox.HmacSha256(mac, parsed.BuildPrefix());
                    if (!CryptoBox.FixedTimeEquals(expected, parsed.KeyCheck))
                        throw new VaultWrongPasswordException();
                    byte[] unwrapped;
                    try { unwrapped = CryptoBox.AesCbcDecrypt(parsed.WrappedKey, pwdEnc, parsed.WrapIV); }
                    catch (CryptographicException) { throw new VaultCorruptedException("加密文件密钥数据已损坏。"); }
                    if (unwrapped == null || unwrapped.Length != CryptoBox.MasterKeySize)
                        throw new VaultCorruptedException("加密文件密钥长度无效。");
                    header = parsed;
                    masterKey = unwrapped;
                    passwordMacKey = mac;
                }
            }
            finally
            {
                if (derived != null) Array.Clear(derived, 0, derived.Length);
                if (pwdEnc != null) Array.Clear(pwdEnc, 0, pwdEnc.Length);
            }
        }

        private void RelockSession(FileVaultSession session)
        {
            string container = session.ContainerPath;
            string plaintext = session.PlaintextPath;
            if (!FsUtil.PathExists(container))
                throw new VaultOperationException("加密容器不存在，无法重新锁定：" + container);
            if (!FsUtil.PathExists(plaintext))
                throw new VaultOperationException("已解锁的原文件不存在，无法重新锁定：" + plaintext);
            if (FsUtil.DirectoryExists(plaintext) || FsUtil.IsReparsePoint(plaintext))
                throw new VaultOperationException("已解锁文件路径异常，无法重新锁定。");
            EnsureOutsideFolderLock(plaintext);
            FileAttributes attrs = (FileAttributes)FsUtil.GetAttributesRaw(plaintext);
            if ((attrs & FileAttributes.System) != 0 || (attrs & FileAttributes.ReadOnly) != 0)
                throw new VaultOperationException("已解锁文件被设为系统或只读属性，请先取消只读属性再重新锁定。");

            string dir = Path.GetDirectoryName(container);
            if (String.IsNullOrEmpty(dir)) throw new VaultOperationException("加密文件路径无效。");
            string tempFile = Path.Combine(dir, ".flock-relock-" + Guid.NewGuid().ToString("N") + ".tmp");
            byte[] dataEnc = null, dataMac = null;
            try
            {
                long sourceLength;
                long writeTicks;
                byte[] metadata;
                using (FileStream source = new FileStream(FsUtil.Long(plaintext), FileMode.Open, FileAccess.Read, FileShare.Read, 131072))
                {
                    sourceLength = source.Length;
                    writeTicks = File.GetLastWriteTimeUtc(FsUtil.Long(plaintext)).ToFileTimeUtc();
                    metadata = BuildMetadata(Path.GetFileName(plaintext), sourceLength, writeTicks);
                    CryptoBox.DeriveDataKeys(session.MasterKey, out dataEnc, out dataMac);
                    long plainLength = 8L + metadata.Length + sourceLength;
                    long cipherLength = ((plainLength / 16L) + 1L) * 16L;
                    long payloadLength = 16L + cipherLength + 32L;

                    FileVaultHeader header = new FileVaultHeader();
                    header.Version = session.Header.Version;
                    header.Iterations = session.Header.Iterations;
                    header.Salt = (byte[])session.Header.Salt.Clone();
                    header.WrapIV = (byte[])session.Header.WrapIV.Clone();
                    header.WrappedKey = (byte[])session.Header.WrappedKey.Clone();
                    header.PayloadLength = payloadLength;
                    header.KeyCheck = CryptoBox.HmacSha256(session.PasswordMacKey, header.BuildPrefix());
                    byte[] headerBytes = header.BuildBytes();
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
                                    byte[] lenBytes = BitConverter.GetBytes((long)metadata.Length);
                                    cs.Write(lenBytes, 0, 8);
                                    cs.Write(metadata, 0, metadata.Length);
                                    byte[] buffer = new byte[131072];
                                    long remaining = sourceLength;
                                    while (remaining > 0)
                                    {
                                        int want = (int)Math.Min(buffer.Length, remaining);
                                        int n = source.Read(buffer, 0, want);
                                        if (n <= 0)
                                            throw new VaultOperationException("已解锁文件在重新锁定过程中变小或被删除；请关闭占用它的程序后重试。");
                                        cs.Write(buffer, 0, n);
                                        remaining -= n;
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
                    if (new FileInfo(FsUtil.Long(tempFile)).Length != FileVaultHeader.Size + payloadLength)
                        throw new VaultOperationException("重新锁定后的文件大小异常，已中止。");
                }

                if (!FsUtil.PathExists(plaintext) ||
                    new FileInfo(FsUtil.Long(plaintext)).Length != sourceLength ||
                    File.GetLastWriteTimeUtc(FsUtil.Long(plaintext)).ToFileTimeUtc() != writeTicks)
                    throw new VaultOperationException("重新锁定期间文件发生了变化，请关闭正在写入它的程序后重试。");

                string backup = container + ".flock-bak-" + Guid.NewGuid().ToString("N");
                FsUtil.Move(container, backup);
                bool newMoved = false;
                try
                {
                    FsUtil.Move(tempFile, container);
                    newMoved = true;
                    try { FsUtil.ForceDeleteFile(plaintext); }
                    catch (Exception ex)
                    {
                        throw new VaultOperationException("新的加密容器已生成，但无法移除已解锁的明文文件，请关闭占用它的程序后重试：" + ex.Message, ex);
                    }
                    if (FsUtil.PathExists(plaintext))
                        throw new VaultOperationException("已解锁的明文文件未能移除，重新锁定已取消，请关闭占用它的程序后重试。");
                    _sessions.Remove(container);
                    try { session.Dispose(); } catch { }
                    _unlockedRecords.Remove(container);
                    SaveUnlockedRecords();
                    RememberEncryptedFile(container);
                    try { FsUtil.ForceDeleteFile(backup); } catch (Exception ex) { AppLog.Error("Could not remove old file container backup " + backup, ex); }
                }
                catch
                {
                    if (newMoved)
                    {
                        try { FsUtil.ForceDeleteFile(container); } catch { }
                    }
                    try { FsUtil.Move(backup, container); } catch (Exception ex) { AppLog.Error("Could not restore file container after failed relock " + container, ex); }
                    throw;
                }
            }
            finally
            {
                if (dataEnc != null) Array.Clear(dataEnc, 0, dataEnc.Length);
                if (dataMac != null) Array.Clear(dataMac, 0, dataMac.Length);
                try { if (FsUtil.PathExists(tempFile)) FsUtil.ForceDeleteFile(tempFile); } catch { }
            }
        }

        public string RemoveUnlockedFileProtection(string containerPath)
        {
            if (String.IsNullOrWhiteSpace(containerPath))
                throw new VaultOperationException("加密文件路径为空。");
            string container = FsUtil.Normalize(containerPath);
            FileVaultSession session;
            if (!_sessions.TryGetValue(container, out session))
                throw new VaultOperationException("这个文件当前没有已解锁的临时副本，无法移除保护。");
            string plaintext = session.PlaintextPath;
            if (!FsUtil.PathExists(plaintext))
                throw new VaultOperationException("已解锁的原文件不存在，无法移除保护：" + plaintext);
            try
            {
                if (FsUtil.PathExists(container)) FsUtil.ForceDeleteFile(container);
            }
            catch (Exception ex)
            {
                throw new VaultOperationException("无法删除加密容器，尚未移除保护：" + ex.Message, ex);
            }
            _sessions.Remove(container);
            try { session.Dispose(); } catch { }
            _unlockedRecords.Remove(container);
            SaveUnlockedRecords();
            ForgetEncryptedFile(container);
            return plaintext;
        }

        public string RemoveFileProtection(string containerPath, string password)
        {
            if (String.IsNullOrWhiteSpace(containerPath))
                throw new VaultOperationException("加密文件路径为空。");
            string container = FsUtil.Normalize(containerPath);
            FileVaultSession active;
            if (_sessions.TryGetValue(container, out active))
            {
                // Removing protection is destructive, so even an already-unlocked
                // session must re-confirm the password that the dialog collected.
                FileVaultHeader checkHeader;
                byte[] checkMaster = null, checkMac = null;
                try
                {
                    AuthenticateContainer(container, password, out checkHeader, out checkMaster, out checkMac);
                }
                finally
                {
                    if (checkMaster != null) Array.Clear(checkMaster, 0, checkMaster.Length);
                    if (checkMac != null) Array.Clear(checkMac, 0, checkMac.Length);
                }
                return RemoveUnlockedFileProtection(container);
            }
            string destination = UnlockFile(container, password);
            try
            {
                FsUtil.ForceDeleteFile(container);
            }
            catch (Exception ex)
            {
                throw new VaultOperationException("文件已解密并恢复到原位置，但加密容器无法删除，尚未移除保护：" +
                    container + "。请关闭占用它的程序后重试：" + ex.Message, ex);
            }
            FileVaultSession session;
            if (_sessions.TryGetValue(container, out session))
            {
                _sessions.Remove(container);
                try { session.Dispose(); } catch { }
            }
            _unlockedRecords.Remove(container);
            SaveUnlockedRecords();
            ForgetEncryptedFile(container);
            return destination;
        }

        private void EnsureOutsideFolderLock(string norm)
        {
            if (FsUtil.IsSameOrInside(norm, _appDir) || FsUtil.IsSameOrInside(norm, _dataDir))
                throw new VaultOperationException("不能加密或解密 FolderLock 程序自身目录中的文件。");
        }

        private static void VerifyPayload(FileStream fs, FileVaultHeader header, byte[] dataMac)
        {
            fs.Position = FileVaultHeader.Size;
            byte[] iv = CryptoBox.ReadExact(fs, 16);
            long remaining = header.PayloadLength - 16L - 32L;
            using (HMACSHA256 hmac = new HMACSHA256(dataMac))
            {
                hmac.TransformBlock(iv, 0, iv.Length, null, 0);
                byte[] buffer = new byte[131072];
                while (remaining > 0)
                {
                    int want = (int)Math.Min(buffer.Length, remaining);
                    int n = fs.Read(buffer, 0, want);
                    if (n <= 0) throw new VaultCorruptedException("加密文件不完整或已损坏。");
                    hmac.TransformBlock(buffer, 0, n, null, 0);
                    remaining -= n;
                }
                hmac.TransformFinalBlock(new byte[0], 0, 0);
                byte[] tag = CryptoBox.ReadExact(fs, 32);
                if (!CryptoBox.FixedTimeEquals(hmac.Hash, tag))
                    throw new VaultCorruptedException("加密文件已损坏或被篡改。");
            }
        }

        private static byte[] BuildMetadata(string fileName, long fileLength, long writeTicks)
        {
            if (String.IsNullOrEmpty(fileName)) throw new VaultOperationException("文件名为空。");
            byte[] name = Encoding.UTF8.GetBytes(fileName);
            if (name.Length == 0 || name.Length > 4096) throw new VaultOperationException("文件名过长。");
            using (MemoryStream ms = new MemoryStream())
            using (BinaryWriter bw = new BinaryWriter(ms, Encoding.UTF8, true))
            {
                bw.Write(MetadataMagic);
                bw.Write(name.Length);
                bw.Write(fileLength);
                bw.Write(writeTicks);
                bw.Write(name);
                return ms.ToArray();
            }
        }

        private static void ParseMetadata(byte[] metadata, out string fileName, out long fileLength, out long writeTicks)
        {
            fileName = null; fileLength = 0; writeTicks = 0;
            if (metadata == null || metadata.Length < 28) throw new VaultCorruptedException("加密文件元数据无效或文件已损坏。");
            for (int i = 0; i < 8; i++)
                if (metadata[i] != MetadataMagic[i]) throw new VaultCorruptedException("加密文件元数据无效或文件已损坏。");
            int nameLength = BitConverter.ToInt32(metadata, 8);
            fileLength = BitConverter.ToInt64(metadata, 12);
            writeTicks = BitConverter.ToInt64(metadata, 20);
            if (nameLength <= 0 || nameLength > 4096 || metadata.Length != 28 + nameLength || fileLength < 0)
                throw new VaultCorruptedException("加密文件元数据无效或文件已损坏。");
            try { fileName = Encoding.UTF8.GetString(metadata, 28, nameLength); }
            catch { throw new VaultCorruptedException("加密文件元数据无效或文件已损坏。"); }
            if (String.IsNullOrEmpty(fileName) || fileName == "." || fileName == ".." ||
                fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                fileName.IndexOf('\\') >= 0 || fileName.IndexOf('/') >= 0 ||
                fileName.IndexOf(':') >= 0)
                throw new VaultCorruptedException("加密文件元数据包含无效文件名。");
            if (fileName.StartsWith(".flock", StringComparison.OrdinalIgnoreCase))
                throw new VaultCorruptedException("加密文件元数据包含保留名称。");
        }
    }
}
