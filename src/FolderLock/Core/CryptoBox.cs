using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace FolderLock.Core
{
    public sealed class VaultWrongPasswordException : Exception
    {
        public VaultWrongPasswordException() : base("密码错误，无法进入。") { }
    }

    public sealed class VaultCorruptedException : Exception
    {
        public VaultCorruptedException(string message) : base(message) { }
    }

    public sealed class VaultOperationException : Exception
    {
        public VaultOperationException(string message) : base(message) { }
        public VaultOperationException(string message, Exception inner) : base(message, inner) { }
    }

    /// <summary>
    /// Clear-text vault header. Layout (little endian):
    ///   0   magic "FLOCKV1\0" (8)
    ///   8   format version (uint32)
    ///   12  PBKDF2 iterations (uint32)
    ///   16  PBKDF2 salt (16)
    ///   32  key-wrap IV (16)
    ///   48  AES-256-CBC encrypted master key (48)
    ///   96  payload length (int64)
    ///   104 key check HMAC-SHA256 over bytes 0..103 (32)
    /// total 136 bytes.
    /// </summary>
    public sealed class VaultHeader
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
            new byte[] { 0x46, 0x4C, 0x4F, 0x43, 0x4B, 0x56, 0x31, 0x00 }; // FLOCKV1\0

        public uint Version = CurrentVersion;
        public int Iterations;
        public byte[] Salt = new byte[16];
        public byte[] WrapIV = new byte[16];
        public byte[] WrappedKey = new byte[48];
        public long PayloadLength;
        public byte[] KeyCheck = new byte[32];

        public byte[] BuildPrefix()
        {
            if (Salt == null || Salt.Length != 16) throw new VaultCorruptedException("保险箱头部数据无效。");
            if (WrapIV == null || WrapIV.Length != 16) throw new VaultCorruptedException("保险箱头部数据无效。");
            if (WrappedKey == null || WrappedKey.Length != 48) throw new VaultCorruptedException("保险箱头部数据无效。");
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

        public static VaultHeader Parse(byte[] data, int offset, int count)
        {
            if (data == null || count < Size || offset < 0 || offset + Size > data.Length)
                throw new VaultCorruptedException("保险箱文件不完整或已损坏。");
            for (int i = 0; i < 8; i++)
            {
                if (data[offset + i] != MagicBytes[i])
                    throw new VaultCorruptedException("这不是有效的 FolderLock 加密文件夹，或保险箱文件已损坏。");
            }
            VaultHeader h = new VaultHeader();
            h.Version = ReadUInt32(data, offset + 8);
            uint iters = ReadUInt32(data, offset + 12);
            h.PayloadLength = ReadInt64(data, offset + PayloadLengthOffset);
            Buffer.BlockCopy(data, offset + SaltOffset, h.Salt, 0, 16);
            Buffer.BlockCopy(data, offset + WrapIvOffset, h.WrapIV, 0, 16);
            Buffer.BlockCopy(data, offset + WrappedKeyOffset, h.WrappedKey, 0, 48);
            Buffer.BlockCopy(data, offset + KeyCheckOffset, h.KeyCheck, 0, 32);
            if (h.Version != CurrentVersion)
                throw new VaultCorruptedException("保险箱格式版本不受支持。");
            if (iters < 10000 || iters > 1000000)
                throw new VaultCorruptedException("保险箱头部参数无效。");
            h.Iterations = (int)iters;
            if (h.PayloadLength < 64 || h.PayloadLength > Int64.MaxValue - Size || ((h.PayloadLength - 48) % 16) != 0)
                throw new VaultCorruptedException("保险箱长度信息无效或文件已损坏。");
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

    internal static class CryptoBox
    {
        public const int DefaultIterations = 310000;
        public const int MasterKeySize = 32;

        public static byte[] RandomBytes(int length)
        {
            byte[] data = new byte[length];
            using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider())
            {
                rng.GetBytes(data);
            }
            return data;
        }

        public static byte[] DerivePasswordKeys(string password, byte[] salt, int iterations)
        {
            byte[] passwordBytes = Encoding.UTF8.GetBytes(password ?? String.Empty);
            try
            {
                // .NET Framework 4.7.2+ supports SHA-256 here. This is deliberately
                // stronger than the default PBKDF2-HMAC-SHA1 constructor.
                using (Rfc2898DeriveBytes kdf = new Rfc2898DeriveBytes(passwordBytes, salt, iterations, HashAlgorithmName.SHA256))
                {
                    return kdf.GetBytes(64);
                }
            }
            finally
            {
                Array.Clear(passwordBytes, 0, passwordBytes.Length);
            }
        }

        public static VaultHeader CreateHeader(byte[] passwordEncKey, byte[] passwordMacKey, byte[] salt,
            int iterations, byte[] masterKey, long payloadLength)
        {
            VaultHeader h = new VaultHeader();
            h.Version = VaultHeader.CurrentVersion;
            h.Iterations = iterations;
            h.Salt = (byte[])salt.Clone();
            h.WrapIV = RandomBytes(16);
            h.WrappedKey = AesCbcEncrypt(masterKey, passwordEncKey, h.WrapIV);
            h.PayloadLength = payloadLength;
            h.KeyCheck = HmacSha256(passwordMacKey, h.BuildPrefix());
            return h;
        }

        public static byte[] UnwrapMasterKey(VaultHeader header, byte[] passwordEncKey, byte[] passwordMacKey)
        {
            byte[] expectedCheck = HmacSha256(passwordMacKey, header.BuildPrefix());
            if (!FixedTimeEquals(expectedCheck, header.KeyCheck))
                throw new VaultWrongPasswordException();
            byte[] masterKey;
            try
            {
                masterKey = AesCbcDecrypt(header.WrappedKey, passwordEncKey, header.WrapIV);
            }
            catch (CryptographicException)
            {
                throw new VaultCorruptedException("保险箱密钥数据已损坏。");
            }
            if (masterKey.Length != MasterKeySize)
                throw new VaultCorruptedException("保险箱密钥长度无效。");
            return masterKey;
        }

        public static byte[] HmacSha256(byte[] key, byte[] data)
        {
            using (HMACSHA256 hmac = new HMACSHA256(key))
            {
                return hmac.ComputeHash(data);
            }
        }

        public static void DeriveDataKeys(byte[] masterKey, out byte[] encKey, out byte[] macKey)
        {
            encKey = HmacSha256(masterKey, Encoding.UTF8.GetBytes("FolderLock data encryption v1"));
            macKey = HmacSha256(masterKey, Encoding.UTF8.GetBytes("FolderLock data authentication v1"));
        }

        public static byte[] AesCbcEncrypt(byte[] plain, byte[] key, byte[] iv)
        {
            using (AesCryptoServiceProvider aes = new AesCryptoServiceProvider())
            {
                aes.KeySize = 256;
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;
                aes.Key = key;
                aes.IV = iv;
                using (MemoryStream output = new MemoryStream())
                {
                    using (CryptoStream cs = new CryptoStream(output, aes.CreateEncryptor(), CryptoStreamMode.Write))
                    {
                        cs.Write(plain, 0, plain.Length);
                        cs.FlushFinalBlock();
                    }
                    return output.ToArray();
                }
            }
        }

        public static byte[] AesCbcDecrypt(byte[] cipher, byte[] key, byte[] iv)
        {
            using (AesCryptoServiceProvider aes = new AesCryptoServiceProvider())
            {
                aes.KeySize = 256;
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;
                aes.Key = key;
                aes.IV = iv;
                using (MemoryStream output = new MemoryStream())
                {
                    using (CryptoStream cs = new CryptoStream(output, aes.CreateDecryptor(), CryptoStreamMode.Write))
                    {
                        cs.Write(cipher, 0, cipher.Length);
                        cs.FlushFinalBlock();
                    }
                    return output.ToArray();
                }
            }
        }

        public static bool FixedTimeEquals(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
            return diff == 0;
        }

        public static byte[] ReadExact(Stream stream, int count)
        {
            byte[] data = new byte[count];
            int read = 0;
            while (read < count)
            {
                int n = stream.Read(data, read, count - read);
                if (n <= 0) throw new EndOfStreamException("数据意外结束。");
                read += n;
            }
            return data;
        }
    }

    /// <summary>Write-through stream that feeds every ciphertext byte into an HMAC.</summary>
    internal sealed class HmacWriteStream : Stream
    {
        private readonly Stream _inner;
        private readonly HMACSHA256 _hmac;

        public HmacWriteStream(Stream inner, HMACSHA256 hmac)
        {
            _inner = inner;
            _hmac = hmac;
        }

        public override bool CanRead { get { return false; } }
        public override bool CanSeek { get { return false; } }
        public override bool CanWrite { get { return true; } }
        public override long Length { get { throw new NotSupportedException(); } }
        public override long Position { get { throw new NotSupportedException(); } set { throw new NotSupportedException(); } }
        public override void Flush() { _inner.Flush(); }
        public override int Read(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }
        public override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }
        public override void SetLength(long value) { throw new NotSupportedException(); }

        public override void Write(byte[] buffer, int offset, int count)
        {
            _inner.Write(buffer, offset, count);
            _hmac.TransformBlock(buffer, offset, count, null, 0);
        }
    }

    /// <summary>Read-only window over a seekable stream that never reads past the ciphertext.</summary>
    internal sealed class BoundedReadStream : Stream
    {
        private readonly Stream _inner;
        private long _remaining;

        public BoundedReadStream(Stream inner, long length)
        {
            _inner = inner;
            _remaining = length;
        }

        public override bool CanRead { get { return true; } }
        public override bool CanSeek { get { return false; } }
        public override bool CanWrite { get { return false; } }
        public override long Length { get { throw new NotSupportedException(); } }
        public override long Position { get { throw new NotSupportedException(); } set { throw new NotSupportedException(); } }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }
        public override void SetLength(long value) { throw new NotSupportedException(); }
        public override void Write(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_remaining <= 0) return 0;
            if (count > _remaining) count = (int)_remaining;
            int n = _inner.Read(buffer, offset, count);
            if (n > 0) _remaining -= n;
            return n;
        }
    }
}
