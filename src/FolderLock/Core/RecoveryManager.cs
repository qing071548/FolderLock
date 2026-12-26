using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Xml;

namespace FolderLock.Core
{
    /// <summary>
    /// Metadata for a mobile recovery ticket. No recovery code is written to disk;
    /// only the code-derived verifier and the wrapped master key are persisted.
    /// </summary>
    public sealed class RecoveryRecord
    {
        public string Id = "";
        public string Kind = "";
        public string Path = "";
        public string Name = "";
        public string CreatedUtc = "";
        public int Iterations;
        public byte[] Salt = new byte[16];
        public byte[] WrapIv = new byte[16];
        public byte[] WrappedKey = new byte[48];
        public byte[] KeyCheck = new byte[32];

        public bool IsFolder { get { return String.Equals(Kind, RecoveryManager.KindFolder, StringComparison.OrdinalIgnoreCase); } }
        public string KindLabel { get { return IsFolder ? "文件夹" : "加密文件"; } }
    }

    public sealed class RecoveryTicket
    {
        public RecoveryRecord Record;
        public string RecoveryCode;
        public string Url;
        public string Token = "";
    }

    /// <summary>
    /// Optional password recovery: a random recovery code is shown only through the
    /// mobile ticket page; the app stores an encrypted copy of the vault master key
    /// that can only be opened with that code.
    /// </summary>
    public sealed class RecoveryManager
    {
        public const string KindFolder = "folder";
        public const string KindFile = "file";
        public const int CodeIterations = 200000;
        public const string RecordFileName = "recovery.xml";
        private const string CheckLabel = "FolderLock recovery check v1";
        private const string CodeAlphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

        /// <summary>The static page opened by a phone browser when scanning a recovery QR.</summary>
        public static string RecoveryPageBaseUrl = "https://qing071548.github.io/FolderLock/recovery.html";

        private readonly VaultManager _folders;
        private readonly string _recordPath;

        public RecoveryManager(VaultManager folders)
        {
            if (folders == null) throw new ArgumentNullException("folders");
            _folders = folders;
            _recordPath = System.IO.Path.Combine(folders.DataDirectory, RecordFileName);
        }

        public string RecordPath { get { return _recordPath; } }

        public RecoveryRecord[] GetRecords()
        {
            return LoadRecords().ToArray();
        }

        public RecoveryRecord FindByPath(string targetPath)
        {
            string norm = SafeNormalize(targetPath);
            foreach (RecoveryRecord r in LoadRecords())
            {
                string p = SafeNormalize(r.Path);
                if (String.Equals(p, norm, StringComparison.OrdinalIgnoreCase)) return r;
            }
            return null;
        }

        /// <summary>Create (or replace) a recovery record after the object was protected.</summary>
        public RecoveryTicket CreateRecord(string kind, string targetPath, string password)
        {
            string norm = FsUtil.Normalize(targetPath);
            byte[] master = ReadAndVerifyMaster(kind, norm, password);
            try
            {
                List<RecoveryRecord> records = LoadRecords();
                records.RemoveAll(delegate(RecoveryRecord r) { return SamePath(r.Path, norm); });
                RecoveryTicket ticket = BuildTicket(kind, norm, master, records);
                SaveRecords(records);
                return ticket;
            }
            finally
            {
                if (master != null) Array.Clear(master, 0, master.Length);
            }
        }

        public RecoveryTicket CreateRecordFromMaster(string kind, string targetPath, byte[] masterKey)
        {
            // Kept for tests and future migration paths; callers in the UI use CreateRecord.
            if (masterKey == null || masterKey.Length != CryptoBox.MasterKeySize)
                throw new VaultOperationException("主密钥无效。");
            string norm = FsUtil.Normalize(targetPath);
            List<RecoveryRecord> records = LoadRecords();
            records.RemoveAll(delegate(RecoveryRecord r) { return SamePath(r.Path, norm); });
            RecoveryTicket ticket = BuildTicket(kind, norm, masterKey, records);
            SaveRecords(records);
            return ticket;
        }

        public bool RemoveForPath(string targetPath)
        {
            string norm = SafeNormalize(targetPath);
            List<RecoveryRecord> records = LoadRecords();
            int removed = records.RemoveAll(delegate(RecoveryRecord r) { return SamePath(r.Path, norm); });
            if (removed > 0)
            {
                SaveRecords(records);
                return true;
            }
            return false;
        }

        public void RemoveById(string id)
        {
            List<RecoveryRecord> records = LoadRecords();
            records.RemoveAll(delegate(RecoveryRecord r) { return String.Equals(r.Id, id, StringComparison.Ordinal); });
            SaveRecords(records);
        }

        /// <summary>Check a recovery code without changing anything.</summary>
        public byte[] UnwrapMasterKey(RecoveryRecord record, string recoveryCode)
        {
            if (record == null) throw new VaultOperationException("找不到找回记录。");
            string normalized = NormalizeCode(recoveryCode);
            if (normalized.Length != 26)
                throw new VaultWrongPasswordException();
            byte[] derived = null;
            try
            {
                derived = CryptoBox.DerivePasswordKeys(normalized, record.Salt, record.Iterations);
                byte[] encKey = new byte[32], macKey = new byte[32];
                Buffer.BlockCopy(derived, 0, encKey, 0, 32);
                Buffer.BlockCopy(derived, 32, macKey, 0, 32);
                byte[] check = CryptoBox.HmacSha256(macKey, Encoding.UTF8.GetBytes(CheckLabel + "|" + record.Id));
                if (!CryptoBox.FixedTimeEquals(check, record.KeyCheck))
                    throw new VaultWrongPasswordException();
                byte[] master;
                try { master = CryptoBox.AesCbcDecrypt(record.WrappedKey, encKey, record.WrapIv); }
                catch (CryptographicException) { throw new VaultCorruptedException("找回凭证数据已损坏。"); }
                if (master == null || master.Length != CryptoBox.MasterKeySize)
                    throw new VaultCorruptedException("找回凭证密钥长度无效。");
                return master;
            }
            finally
            {
                if (derived != null) Array.Clear(derived, 0, derived.Length);
            }
        }

        /// <summary>
        /// Verify the recovery code against the current container and replace the object's
        /// password. The master key is unchanged, so the data is not rewritten. A fresh
        /// recovery code is returned and the old one becomes invalid.
        /// </summary>
        public RecoveryTicket ResetPassword(RecoveryRecord record, string recoveryCode, string newPassword)
        {
            if (record == null) throw new VaultOperationException("找不到找回记录。");
            if (newPassword == null || newPassword.Length < VaultManager.MinPasswordLength)
                throw new VaultOperationException("新密码至少需要 " + VaultManager.MinPasswordLength + " 个字符。");
            byte[] master = UnwrapMasterKey(record, recoveryCode);
            try
            {
                if (record.IsFolder)
                {
                    string folder = FsUtil.Normalize(record.Path);
                    VaultStatus status = _folders.GetStatus(folder);
                    if (status == VaultStatus.Unlocked)
                        throw new VaultOperationException("这个文件夹当前处于解锁状态。请先返回主界面点击“立即锁定”，再找回密码。");
                    if (status != VaultStatus.Locked)
                        throw new VaultOperationException("这个文件夹当前不可重置密码，请确认文件夹仍处于加密状态。");
                    string container = VaultManager.ContainerPath(folder);
                    using (FileStream fs = new FileStream(FsUtil.Long(container), FileMode.Open, FileAccess.ReadWrite, FileShare.None, 131072))
                    {
                        if (fs.Length < VaultHeader.Size) throw new VaultCorruptedException("保险箱文件不完整或已损坏。");
                        byte[] headerBytes = CryptoBox.ReadExact(fs, VaultHeader.Size);
                        VaultHeader header = VaultHeader.Parse(headerBytes, 0, headerBytes.Length);
                        if (fs.Length != VaultHeader.Size + header.PayloadLength)
                            throw new VaultCorruptedException("保险箱文件长度异常或已损坏。");
                        VerifyContainerMac(fs, VaultHeader.Size, header.PayloadLength, master);

                        byte[] salt = CryptoBox.RandomBytes(16);
                        byte[] derived = CryptoBox.DerivePasswordKeys(newPassword, salt, CryptoBox.DefaultIterations);
                        byte[] encKey = new byte[32], macKey = new byte[32];
                        Buffer.BlockCopy(derived, 0, encKey, 0, 32);
                        Buffer.BlockCopy(derived, 32, macKey, 0, 32);
                        VaultHeader next = CryptoBox.CreateHeader(encKey, macKey, salt, CryptoBox.DefaultIterations, master, header.PayloadLength);
                        byte[] nextBytes = next.BuildBytes();
                        fs.Position = 0;
                        fs.Write(nextBytes, 0, nextBytes.Length);
                        fs.Flush(true);
                        Array.Clear(derived, 0, derived.Length);
                    }
                    _folders.Refresh();
                }
                else
                {
                    string container = FsUtil.Normalize(record.Path);
                    if (!FsUtil.PathExists(container))
                        throw new VaultOperationException("加密文件不存在，无法找回密码。");
                    using (FileStream fs = new FileStream(FsUtil.Long(container), FileMode.Open, FileAccess.ReadWrite, FileShare.None, 131072))
                    {
                        if (fs.Length < FileVaultHeader.Size) throw new VaultCorruptedException("加密文件不完整或已损坏。");
                        byte[] headerBytes = CryptoBox.ReadExact(fs, FileVaultHeader.Size);
                        FileVaultHeader header = FileVaultHeader.Parse(headerBytes, 0, headerBytes.Length);
                        if (fs.Length != FileVaultHeader.Size + header.PayloadLength)
                            throw new VaultCorruptedException("加密文件长度异常或已损坏。");
                        VerifyContainerMac(fs, FileVaultHeader.Size, header.PayloadLength, master);

                        byte[] salt = CryptoBox.RandomBytes(16);
                        byte[] derived = CryptoBox.DerivePasswordKeys(newPassword, salt, CryptoBox.DefaultIterations);
                        byte[] encKey = new byte[32], macKey = new byte[32];
                        Buffer.BlockCopy(derived, 0, encKey, 0, 32);
                        Buffer.BlockCopy(derived, 32, macKey, 0, 32);
                        FileVaultHeader next = new FileVaultHeader();
                        next.Version = FileVaultHeader.CurrentVersion;
                        next.Iterations = CryptoBox.DefaultIterations;
                        next.Salt = salt;
                        next.WrapIV = CryptoBox.RandomBytes(16);
                        next.WrappedKey = CryptoBox.AesCbcEncrypt(master, encKey, next.WrapIV);
                        next.PayloadLength = header.PayloadLength;
                        next.KeyCheck = CryptoBox.HmacSha256(macKey, next.BuildPrefix());
                        byte[] nextBytes = next.BuildBytes();
                        fs.Position = 0;
                        fs.Write(nextBytes, 0, nextBytes.Length);
                        fs.Flush(true);
                        Array.Clear(derived, 0, derived.Length);
                    }
                }

                // The old code must stop working now. Replace its record with a new ticket.
                List<RecoveryRecord> records = LoadRecords();
                records.RemoveAll(delegate(RecoveryRecord r) { return String.Equals(r.Id, record.Id, StringComparison.Ordinal) || SamePath(r.Path, record.Path); });
                RecoveryTicket ticket = BuildTicket(record.Kind, FsUtil.Normalize(record.Path), master, records);
                SaveRecords(records);
                return ticket;
            }
            finally
            {
                if (master != null) Array.Clear(master, 0, master.Length);
            }
        }

        /// <summary>Format a recovery code for display, e.g. ABCD-EFGH-...</summary>
        public static string FormatCode(string normalized)
        {
            string n = NormalizeCode(normalized);
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < n.Length; i++)
            {
                if (i > 0 && i % 4 == 0) sb.Append('-');
                sb.Append(n[i]);
            }
            return sb.ToString();
        }

        public static string NormalizeCode(string code)
        {
            StringBuilder sb = new StringBuilder();
            if (code == null) return "";
            foreach (char raw in code)
            {
                char c = Char.ToUpperInvariant(raw);
                if (c == '-' || c == ' ' || c == '\t' || c == '\r' || c == '\n' || c == '_') continue;
                if (c == 'O') c = '0';
                else if (c == 'I' || c == 'L') c = '1';
                if (CodeAlphabet.IndexOf(c) < 0) return "";
                sb.Append(c);
            }
            return sb.ToString();
        }

        private RecoveryTicket BuildTicket(string kind, string norm, byte[] master, List<RecoveryRecord> records)
        {
            bool folder = String.Equals(kind, KindFolder, StringComparison.OrdinalIgnoreCase);
            if (!folder && !String.Equals(kind, KindFile, StringComparison.OrdinalIgnoreCase))
                throw new VaultOperationException("找回记录类型无效。");

            byte[] codeBytes = CryptoBox.RandomBytes(16);
            string normalized = EncodeBase32(codeBytes);
            byte[] salt = CryptoBox.RandomBytes(16);
            byte[] wrapIv = CryptoBox.RandomBytes(16);
            byte[] derived = CryptoBox.DerivePasswordKeys(normalized, salt, CodeIterations);
            byte[] encKey = new byte[32], macKey = new byte[32];
            Buffer.BlockCopy(derived, 0, encKey, 0, 32);
            Buffer.BlockCopy(derived, 32, macKey, 0, 32);
            RecoveryRecord record = new RecoveryRecord();
            record.Id = Guid.NewGuid().ToString("N");
            record.Kind = folder ? KindFolder : KindFile;
            record.Path = norm;
            record.Name = DisplayNameFor(norm);
            record.CreatedUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            record.Iterations = CodeIterations;
            record.Salt = salt;
            record.WrapIv = wrapIv;
            record.WrappedKey = CryptoBox.AesCbcEncrypt(master, encKey, wrapIv);
            record.KeyCheck = CryptoBox.HmacSha256(macKey, Encoding.UTF8.GetBytes(CheckLabel + "|" + record.Id));
            Array.Clear(derived, 0, derived.Length);
            Array.Clear(encKey, 0, encKey.Length);
            Array.Clear(macKey, 0, macKey.Length);
            records.Add(record);
            string formatted = FormatCode(normalized);
            string json = "{\"v\":1,\"k\":\"" + record.Kind + "\",\"n\":\"" + JsonEscape(record.Name) + "\",\"c\":\"" + normalized + "\"}";
            string token = Convert.ToBase64String(Encoding.UTF8.GetBytes(json)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
            RecoveryTicket ticket = new RecoveryTicket();
            ticket.Record = record;
            ticket.RecoveryCode = formatted;
            ticket.Token = token;
            string pageUrl = RecoveryPageBaseUrl;
            string localPage = Environment.GetEnvironmentVariable("FOLDERLOCK_RECOVERY_BASE_URL");
            if (!String.IsNullOrWhiteSpace(localPage)) pageUrl = localPage.Trim();
            ticket.Url = pageUrl + "#t=" + token;
            return ticket;
        }

        private static string EncodeBase32(byte[] data)
        {
            StringBuilder sb = new StringBuilder();
            int buffer = 0, bits = 0;
            foreach (byte b in data)
            {
                buffer = (buffer << 8) | b;
                bits += 8;
                while (bits >= 5)
                {
                    bits -= 5;
                    sb.Append(CodeAlphabet[(buffer >> bits) & 31]);
                }
            }
            if (bits > 0) sb.Append(CodeAlphabet[(buffer << (5 - bits)) & 31]);
            return sb.ToString();
        }

        private static string DisplayNameFor(string path)
        {
            string trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string name = Path.GetFileName(trimmed);
            return String.IsNullOrEmpty(name) ? path : name;
        }

        private static string JsonEscape(string value)
        {
            StringBuilder sb = new StringBuilder();
            if (value == null) return "";
            foreach (char c in value)
            {
                switch (c)
                {
                    case '\"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }

        private byte[] ReadAndVerifyMaster(string kind, string norm, string password)
        {
            if (String.Equals(kind, KindFolder, StringComparison.OrdinalIgnoreCase))
            {
                if (password == null) throw new VaultWrongPasswordException();
                string container = VaultManager.ContainerPath(norm);
                if (!File.Exists(FsUtil.Long(container)))
                    throw new VaultOperationException("找不到加密文件夹的保险箱文件： " + container);
                using (FileStream fs = new FileStream(FsUtil.Long(container), FileMode.Open, FileAccess.Read, FileShare.Read, 131072))
                {
                    if (fs.Length < VaultHeader.Size) throw new VaultCorruptedException("保险箱文件不完整或已损坏。");
                    byte[] hb = CryptoBox.ReadExact(fs, VaultHeader.Size);
                    VaultHeader h = VaultHeader.Parse(hb, 0, hb.Length);
                    if (fs.Length != VaultHeader.Size + h.PayloadLength) throw new VaultCorruptedException("保险箱文件长度异常或已损坏。");
                    byte[] derived = CryptoBox.DerivePasswordKeys(password, h.Salt, h.Iterations);
                    byte[] enc = new byte[32], mac = new byte[32];
                    Buffer.BlockCopy(derived, 0, enc, 0, 32);
                    Buffer.BlockCopy(derived, 32, mac, 0, 32);
                    byte[] master = CryptoBox.UnwrapMasterKey(h, enc, mac);
                    VerifyContainerMac(fs, VaultHeader.Size, h.PayloadLength, master);
                    Array.Clear(derived, 0, derived.Length);
                    return master;
                }
            }
            if (String.Equals(kind, KindFile, StringComparison.OrdinalIgnoreCase))
            {
                if (password == null) throw new VaultWrongPasswordException();
                if (!File.Exists(FsUtil.Long(norm))) throw new VaultOperationException("找不到加密文件： " + norm);
                using (FileStream fs = new FileStream(FsUtil.Long(norm), FileMode.Open, FileAccess.Read, FileShare.Read, 131072))
                {
                    if (fs.Length < FileVaultHeader.Size) throw new VaultCorruptedException("加密文件不完整或已损坏。");
                    byte[] hb = CryptoBox.ReadExact(fs, FileVaultHeader.Size);
                    FileVaultHeader h = FileVaultHeader.Parse(hb, 0, hb.Length);
                    if (fs.Length != FileVaultHeader.Size + h.PayloadLength) throw new VaultCorruptedException("加密文件长度异常或已损坏。");
                    byte[] derived = CryptoBox.DerivePasswordKeys(password, h.Salt, h.Iterations);
                    byte[] enc = new byte[32], mac = new byte[32];
                    Buffer.BlockCopy(derived, 0, enc, 0, 32);
                    Buffer.BlockCopy(derived, 32, mac, 0, 32);
                    byte[] expected = CryptoBox.HmacSha256(mac, h.BuildPrefix());
                    if (!CryptoBox.FixedTimeEquals(expected, h.KeyCheck))
                        throw new VaultWrongPasswordException();
                    byte[] master = CryptoBox.AesCbcDecrypt(h.WrappedKey, enc, h.WrapIV);
                    if (master == null || master.Length != CryptoBox.MasterKeySize)
                        throw new VaultCorruptedException("加密文件头部的密钥长度无效。");
                    VerifyContainerMac(fs, FileVaultHeader.Size, h.PayloadLength, master);
                    Array.Clear(derived, 0, derived.Length);
                    return master;
                }
            }
            throw new VaultOperationException("找回记录类型无效。");
        }

        private static void VerifyContainerMac(FileStream fs, int headerSize, long payloadLength, byte[] masterKey)
        {
            if (payloadLength < 48) throw new VaultCorruptedException("加密容器数据无效。");
            byte[] encKey, macKey;
            CryptoBox.DeriveDataKeys(masterKey, out encKey, out macKey);
            fs.Position = headerSize;
            long encryptedAndIv = payloadLength - 32;
            using (HMACSHA256 hmac = new HMACSHA256(macKey))
            {
                byte[] buffer = new byte[131072];
                long remaining = encryptedAndIv;
                while (remaining > 0)
                {
                    int want = (int)Math.Min(buffer.Length, remaining);
                    int n = fs.Read(buffer, 0, want);
                    if (n <= 0) throw new VaultCorruptedException("加密容器数据不完整或已损坏。");
                    hmac.TransformBlock(buffer, 0, n, null, 0);
                    remaining -= n;
                }
                hmac.TransformFinalBlock(new byte[0], 0, 0);
                byte[] actual = CryptoBox.ReadExact(fs, 32);
                if (!CryptoBox.FixedTimeEquals(hmac.Hash, actual))
                    throw new VaultCorruptedException("找回凭证与当前加密容器不匹配，或数据已损坏。");
            }
        }

        private List<RecoveryRecord> LoadRecords()
        {
            List<RecoveryRecord> list = new List<RecoveryRecord>();
            if (!File.Exists(FsUtil.Long(_recordPath))) return list;
            try
            {
                XmlDocument doc = new XmlDocument();
                doc.XmlResolver = null;
                XmlReaderSettings rs = new XmlReaderSettings();
                rs.DtdProcessing = DtdProcessing.Prohibit;
                rs.XmlResolver = null;
                using (FileStream rf = new FileStream(FsUtil.Long(_recordPath), FileMode.Open, FileAccess.Read, FileShare.Read))
                using (XmlReader xr = XmlReader.Create(rf, rs))
                {
                    doc.Load(xr);
                }
                XmlElement root = doc.DocumentElement;
                if (root == null) return list;
                foreach (XmlNode node in root.SelectNodes("Record"))
                {
                    XmlElement e = node as XmlElement;
                    if (e == null) continue;
                    RecoveryRecord r = new RecoveryRecord();
                    r.Id = e.GetAttribute("id");
                    r.Kind = e.GetAttribute("kind");
                    r.Path = e.GetAttribute("path");
                    r.Name = e.GetAttribute("name");
                    r.CreatedUtc = e.GetAttribute("createdUtc");
                    int iterations;
                    if (!Int32.TryParse(e.GetAttribute("iterations"), NumberStyles.Integer, CultureInfo.InvariantCulture, out iterations)) continue;
                    if (iterations < 10000 || iterations > 1000000) continue;
                    r.Iterations = iterations;
                    r.Salt = FromBase64(ChildText(e, "Salt"));
                    r.WrapIv = FromBase64(ChildText(e, "WrapIv"));
                    r.WrappedKey = FromBase64(ChildText(e, "WrappedKey"));
                    r.KeyCheck = FromBase64(ChildText(e, "KeyCheck"));
                    if (r.Salt.Length != 16 || r.WrapIv.Length != 16 || r.WrappedKey.Length != 48 || r.KeyCheck.Length != 32) continue;
                    if (String.IsNullOrEmpty(r.Id) || String.IsNullOrEmpty(r.Path)) continue;
                    if (!String.Equals(r.Kind, KindFolder, StringComparison.OrdinalIgnoreCase) &&
                        !String.Equals(r.Kind, KindFile, StringComparison.OrdinalIgnoreCase)) continue;
                    list.Add(r);
                }
                return list;
            }
            catch (XmlException ex)
            {
                throw new VaultCorruptedException("找回凭证记录文件已损坏：" + ex.Message);
            }
            catch (IOException ex)
            {
                throw new VaultOperationException("读取找回凭证记录失败：" + ex.Message, ex);
            }
        }

        private static string ChildText(XmlElement parent, string name)
        {
            XmlNode n = parent.SelectSingleNode(name);
            return n == null ? "" : n.InnerText.Trim();
        }

        private static byte[] FromBase64(string text)
        {
            try { return Convert.FromBase64String(text ?? ""); }
            catch (FormatException) { return new byte[0]; }
        }

        private void SaveRecords(List<RecoveryRecord> records)
        {
            Directory.CreateDirectory(_folders.DataDirectory);
            string temp = _recordPath + ".tmp";
            XmlWriterSettings settings = new XmlWriterSettings();
            settings.Indent = true;
            settings.Encoding = new UTF8Encoding(false);
            using (FileStream wf = new FileStream(FsUtil.Long(temp), FileMode.Create, FileAccess.Write, FileShare.None))
            using (XmlWriter w = XmlWriter.Create(wf, settings))
            {
                w.WriteStartDocument();
                w.WriteStartElement("FolderLockRecovery");
                w.WriteAttributeString("version", "1");
                foreach (RecoveryRecord r in records)
                {
                    w.WriteStartElement("Record");
                    w.WriteAttributeString("id", r.Id);
                    w.WriteAttributeString("kind", r.Kind);
                    w.WriteAttributeString("path", r.Path);
                    w.WriteAttributeString("name", r.Name ?? "");
                    w.WriteAttributeString("createdUtc", r.CreatedUtc ?? "");
                    w.WriteAttributeString("iterations", r.Iterations.ToString(CultureInfo.InvariantCulture));
                    w.WriteElementString("Salt", Convert.ToBase64String(r.Salt));
                    w.WriteElementString("WrapIv", Convert.ToBase64String(r.WrapIv));
                    w.WriteElementString("WrappedKey", Convert.ToBase64String(r.WrappedKey));
                    w.WriteElementString("KeyCheck", Convert.ToBase64String(r.KeyCheck));
                    w.WriteEndElement();
                }
                w.WriteEndElement();
                w.WriteEndDocument();
            }
            FsUtil.MoveReplace(temp, _recordPath);
        }

        private static string SafeNormalize(string path)
        {
            if (String.IsNullOrWhiteSpace(path)) return "";
            try { return FsUtil.Normalize(path); }
            catch { return path; }
        }

        private static bool SamePath(string a, string b)
        {
            return String.Equals(SafeNormalize(a), SafeNormalize(b), StringComparison.OrdinalIgnoreCase);
        }
    }
}
