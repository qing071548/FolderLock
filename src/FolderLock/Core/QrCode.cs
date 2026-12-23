using System;
using System.Collections.Generic;
using System.Text;

namespace FolderLock.Core
{
    /// <summary>
    /// Small self-contained QR Code encoder (byte mode, error correction level M).
    /// It is used only for the recovery ticket URL, so no network or third-party
    /// service is needed to render the code. The algorithm follows ISO/IEC 18004.
    /// </summary>
    internal static class QrCode
    {
        private const int EccMedium = 1;

        private static readonly int[] EccCodewordsPerBlock =
        {
            -1, 10, 16, 26, 18, 24, 16, 18, 22, 22, 26, 30, 22, 22, 24, 24, 28, 28, 26, 26, 26, 26, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28
        };

        private static readonly int[] NumErrorCorrectionBlocks =
        {
            -1, 1, 1, 1, 2, 2, 4, 4, 4, 5, 5, 5, 8, 9, 9, 10, 10, 11, 13, 14, 16, 17, 17, 18, 20, 21, 23, 25, 26, 28, 29, 31, 33, 35, 37, 38, 40, 43, 45, 47, 49
        };

        public static bool[,] EncodeText(string text)
        {
            byte[] data = Encoding.UTF8.GetBytes(text ?? String.Empty);
            int version = 0;
            for (int v = 1; v <= 40; v++)
            {
                int countBits = NumCharCountBits(v);
                int dataBits = 4 + countBits + data.Length * 8;
                if (data.Length < (1 << countBits) && dataBits <= DataCodewordsFor(v, EccMedium) * 8)
                {
                    version = v;
                    break;
                }
            }
            if (version == 0)
                throw new VaultOperationException("手机找回凭证链接过长，无法生成二维码。");

            List<bool> bits = new List<bool>();
            AppendBits(bits, 0x4, 4);
            AppendBits(bits, data.Length, NumCharCountBits(version));
            foreach (byte b in data) AppendBits(bits, b, 8);
            int dataCapacityBits = DataCodewordsFor(version, EccMedium) * 8;
            for (int i = 0; i < 4 && bits.Count < dataCapacityBits; i++) bits.Add(false);
            while (bits.Count % 8 != 0) bits.Add(false);
            int usedCodewords = bits.Count / 8;
            byte[] dataCodewords = new byte[dataCapacityBits / 8];
            for (int i = 0; i < bits.Count; i++)
                if (bits[i]) dataCodewords[i >> 3] |= (byte)(1 << (7 - (i & 7)));
            byte pad = 0xEC;
            for (int i = usedCodewords; i < dataCodewords.Length; i++)
            {
                dataCodewords[i] = pad;
                pad ^= (byte)(0xEC ^ 0x11);
            }

            byte[] allCodewords = AddEccAndInterleave(dataCodewords, version, EccMedium);
            return BuildMatrix(version, EccMedium, allCodewords);
        }

        private static int NumCharCountBits(int version)
        {
            return version <= 9 ? 8 : (version <= 26 ? 16 : 16);
        }

        private static int GetNumRawDataModules(int ver)
        {
            int result = (16 * ver + 128) * ver + 64;
            if (ver >= 2)
            {
                int numAlign = ver / 7 + 2;
                result -= (25 * numAlign - 10) * numAlign - 55;
                if (ver >= 7) result -= 36;
            }
            return result;
        }

        private static int DataCodewordsFor(int ver, int ecl)
        {
            return GetNumRawDataModules(ver) / 8
                   - EccCodewordsPerBlock[ver] * NumErrorCorrectionBlocks[ver];
        }

        private static void AppendBits(List<bool> bits, int value, int length)
        {
            for (int i = length - 1; i >= 0; i--) bits.Add(((value >> i) & 1) != 0);
        }

        private static byte[] AddEccAndInterleave(byte[] data, int ver, int ecl)
        {
            int numBlocks = NumErrorCorrectionBlocks[ver];
            int blockEccLen = EccCodewordsPerBlock[ver];
            int rawCodewords = GetNumRawDataModules(ver) / 8;
            int numShortBlocks = numBlocks - rawCodewords % numBlocks;
            int shortBlockLen = rawCodewords / numBlocks;
            List<byte[]> dataBlocks = new List<byte[]>();
            List<byte[]> eccBlocks = new List<byte[]>();
            byte[] rsDiv = ReedSolomonComputeDivisor(blockEccLen);
            int k = 0;
            for (int i = 0; i < numBlocks; i++)
            {
                int datLen = shortBlockLen - blockEccLen + (i < numShortBlocks ? 0 : 1);
                byte[] dat = new byte[datLen];
                Array.Copy(data, k, dat, 0, datLen);
                k += datLen;
                byte[] ecc = ReedSolomonComputeRemainder(dat, rsDiv);
                if (i < numShortBlocks)
                {
                    byte[] padded = new byte[datLen + 1];
                    Array.Copy(dat, padded, datLen);
                    dat = padded;
                }
                dataBlocks.Add(dat);
                eccBlocks.Add(ecc);
            }
            byte[] result = new byte[rawCodewords];
            k = 0;
            for (int i = 0; i < shortBlockLen - blockEccLen + 1; i++)
            {
                for (int j = 0; j < numBlocks; j++)
                {
                    if (i != shortBlockLen - blockEccLen || j >= numShortBlocks)
                        result[k++] = dataBlocks[j][i];
                }
            }
            for (int i = 0; i < blockEccLen; i++)
                for (int j = 0; j < numBlocks; j++)
                    result[k++] = eccBlocks[j][i];
            if (k != rawCodewords)
                throw new VaultOperationException("二维码数据块编码异常。");
            return result;
        }

        private static byte[] ReedSolomonComputeDivisor(int degree)
        {
            byte[] result = new byte[degree];
            result[degree - 1] = 1;
            byte root = 1;
            for (int i = 0; i < degree; i++)
            {
                for (int j = 0; j < result.Length; j++)
                {
                    result[j] = ReedSolomonMultiply(result[j], root);
                    if (j + 1 < result.Length) result[j] ^= result[j + 1];
                }
                root = ReedSolomonMultiply(root, 0x02);
            }
            return result;
        }

        private static byte[] ReedSolomonComputeRemainder(byte[] data, byte[] divisor)
        {
            byte[] result = new byte[divisor.Length];
            foreach (byte b in data)
            {
                int factor = b ^ result[0];
                Array.Copy(result, 1, result, 0, result.Length - 1);
                result[result.Length - 1] = 0;
                for (int i = 0; i < result.Length; i++)
                    result[i] ^= ReedSolomonMultiply(divisor[i], (byte)factor);
            }
            return result;
        }

        private static byte ReedSolomonMultiply(byte x, byte y)
        {
            int z = 0;
            for (int i = 7; i >= 0; i--)
            {
                z = (z << 1) ^ ((z >> 7) * 0x11D);
                z ^= ((y >> i) & 1) * x;
            }
            return (byte)z;
        }

        private static bool[,] BuildMatrix(int ver, int ecl, byte[] dataCodewords)
        {
            int size = ver * 4 + 17;
            bool[,] modules = new bool[size, size];
            bool[,] isFunction = new bool[size, size];
            DrawFunctionPatterns(modules, isFunction, ver);
            DrawCodewords(modules, isFunction, dataCodewords);
            int minPenalty = Int32.MaxValue, bestMask = 0;
            for (int mask = 0; mask < 8; mask++)
            {
                ApplyMask(modules, isFunction, mask);
                DrawFormatBits(modules, isFunction, ver, ecl, mask);
                int penalty = GetPenaltyScore(modules);
                if (penalty < minPenalty) { minPenalty = penalty; bestMask = mask; }
                ApplyMask(modules, isFunction, mask);
            }
            ApplyMask(modules, isFunction, bestMask);
            DrawFormatBits(modules, isFunction, ver, ecl, bestMask);
            return modules;
        }

        private static void DrawFunctionPatterns(bool[,] modules, bool[,] isFunction, int ver)
        {
            int size = modules.GetLength(0);
            for (int i = 0; i < size; i++)
            {
                SetFunction(modules, isFunction, 6, i, i % 2 == 0);
                SetFunction(modules, isFunction, i, 6, i % 2 == 0);
            }
            DrawFinder(modules, isFunction, 3, 3);
            DrawFinder(modules, isFunction, size - 4, 3);
            DrawFinder(modules, isFunction, 3, size - 4);
            int[] align = GetAlignmentPatternPositions(ver);
            int numAlign = align.Length;
            for (int i = 0; i < numAlign; i++)
            {
                for (int j = 0; j < numAlign; j++)
                {
                    if ((i == 0 && j == 0) || (i == 0 && j == numAlign - 1) || (i == numAlign - 1 && j == 0))
                        continue;
                    DrawAlignment(modules, isFunction, align[i], align[j]);
                }
            }
            DrawFormatBits(modules, isFunction, ver, EccMedium, 0);
            if (ver >= 7) DrawVersion(modules, isFunction, ver);
        }

        private static void DrawFinder(bool[,] modules, bool[,] isFunction, int cx, int cy)
        {
            int size = modules.GetLength(0);
            for (int dy = -4; dy <= 4; dy++)
            {
                for (int dx = -4; dx <= 4; dx++)
                {
                    int dist = Math.Max(Math.Abs(dx), Math.Abs(dy));
                    int xx = cx + dx, yy = cy + dy;
                    if (xx >= 0 && xx < size && yy >= 0 && yy < size)
                        SetFunction(modules, isFunction, xx, yy, dist != 2 && dist != 4);
                }
            }
        }

        private static void DrawAlignment(bool[,] modules, bool[,] isFunction, int cx, int cy)
        {
            for (int dy = -2; dy <= 2; dy++)
                for (int dx = -2; dx <= 2; dx++)
                    SetFunction(modules, isFunction, cx + dx, cy + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
        }

        private static int[] GetAlignmentPatternPositions(int ver)
        {
            if (ver == 1) return new int[0];
            int numAlign = ver / 7 + 2;
            int step = (ver == 32) ? 26 : ((ver * 4 + numAlign * 2 + 1) / (numAlign * 2 - 2)) * 2;
            int[] result = new int[numAlign];
            result[0] = 6;
            for (int i = numAlign - 1, pos = ver * 4 + 10; i >= 1; i--, pos -= step) result[i] = pos;
            return result;
        }

        private static void DrawFormatBits(bool[,] modules, bool[,] isFunction, int ver, int ecl, int mask)
        {
            int size = modules.GetLength(0);
            int data = (FormatBits(ecl) << 3) | mask;
            int rem = data;
            for (int i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
            int bits = ((data << 10) | rem) ^ 0x5412;
            for (int i = 0; i <= 5; i++) SetFunction(modules, isFunction, 8, i, ((bits >> i) & 1) != 0);
            SetFunction(modules, isFunction, 8, 7, ((bits >> 6) & 1) != 0);
            SetFunction(modules, isFunction, 8, 8, ((bits >> 7) & 1) != 0);
            SetFunction(modules, isFunction, 7, 8, ((bits >> 8) & 1) != 0);
            for (int i = 9; i < 15; i++) SetFunction(modules, isFunction, 14 - i, 8, ((bits >> i) & 1) != 0);
            for (int i = 0; i < 8; i++) SetFunction(modules, isFunction, size - 1 - i, 8, ((bits >> i) & 1) != 0);
            for (int i = 8; i < 15; i++) SetFunction(modules, isFunction, 8, size - 15 + i, ((bits >> i) & 1) != 0);
            SetFunction(modules, isFunction, 8, size - 8, true);
        }

        private static int FormatBits(int ecl)
        {
            switch (ecl)
            {
                case 0: return 1;
                case 1: return 0;
                case 2: return 3;
                case 3: return 2;
            }
            return 0;
        }

        private static void DrawVersion(bool[,] modules, bool[,] isFunction, int ver)
        {
            int rem = ver;
            for (int i = 0; i < 12; i++) rem = (rem << 1) ^ ((rem >> 11) * 0x1F25);
            int bits = (ver << 12) | rem;
            for (int i = 0; i < 18; i++)
            {
                bool bit = ((bits >> i) & 1) != 0;
                int a = modules.GetLength(0) - 11 + i % 3;
                int b = i / 3;
                SetFunction(modules, isFunction, a, b, bit);
                SetFunction(modules, isFunction, b, a, bit);
            }
        }

        private static void SetFunction(bool[,] modules, bool[,] isFunction, int x, int y, bool isDark)
        {
            if (x < 0 || y < 0 || x >= modules.GetLength(0) || y >= modules.GetLength(0)) return;
            modules[y, x] = isDark;
            isFunction[y, x] = true;
        }

        private static void DrawCodewords(bool[,] modules, bool[,] isFunction, byte[] data)
        {
            int size = modules.GetLength(0);
            int i = 0;
            for (int right = size - 1; right >= 1; right -= 2)
            {
                if (right == 6) right = 5;
                for (int vert = 0; vert < size; vert++)
                {
                    for (int j = 0; j < 2; j++)
                    {
                        int x = right - j;
                        bool upward = ((right + 1) & 2) == 0;
                        int y = upward ? size - 1 - vert : vert;
                        if (!isFunction[y, x] && i < data.Length * 8)
                        {
                            modules[y, x] = ((data[i >> 3] >> (7 - (i & 7))) & 1) != 0;
                            i++;
                        }
                    }
                }
            }
        }

        private static void ApplyMask(bool[,] modules, bool[,] isFunction, int mask)
        {
            int size = modules.GetLength(0);
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    if (isFunction[y, x]) continue;
                    bool invert;
                    switch (mask)
                    {
                        case 0: invert = (x + y) % 2 == 0; break;
                        case 1: invert = y % 2 == 0; break;
                        case 2: invert = x % 3 == 0; break;
                        case 3: invert = (x + y) % 3 == 0; break;
                        case 4: invert = (x / 3 + y / 2) % 2 == 0; break;
                        case 5: invert = x * y % 2 + x * y % 3 == 0; break;
                        case 6: invert = (x * y % 2 + x * y % 3) % 2 == 0; break;
                        default: invert = ((x + y) % 2 + x * y % 3) % 2 == 0; break;
                    }
                    if (invert) modules[y, x] = !modules[y, x];
                }
            }
        }

        private static int GetPenaltyScore(bool[,] modules)
        {
            int size = modules.GetLength(0), result = 0;
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i < size; i++)
                {
                    bool color = pass == 0 ? modules[i, 0] : modules[0, i];
                    int run = 0;
                    int[] hist = new int[7];
                    for (int j = 0; j < size; j++)
                    {
                        bool m = pass == 0 ? modules[i, j] : modules[j, i];
                        if (m == color)
                        {
                            run++;
                            if (run == 5) result += 3;
                            else if (run > 5) result++;
                        }
                        else
                        {
                            FinderAddHistory(run, hist, size);
                            if (!color) result += FinderCountPatterns(hist) * 40;
                            color = m;
                            run = 1;
                        }
                    }
                    if (color) { FinderAddHistory(run, hist, size); run = 0; }
                    run += size;
                    FinderAddHistory(run, hist, size);
                    result += FinderCountPatterns(hist) * 40;
                }
            }
            for (int y = 0; y < size - 1; y++)
                for (int x = 0; x < size - 1; x++)
                {
                    bool c = modules[y, x];
                    if (c == modules[y, x + 1] && c == modules[y + 1, x] && c == modules[y + 1, x + 1]) result += 3;
                }
            int dark = 0;
            foreach (bool b in modules) if (b) dark++;
            int total = size * size;
            int k = (Math.Abs(dark * 20 - total * 10) + total - 1) / total - 1;
            result += Math.Max(0, k) * 10;
            return result;
        }

        private static void FinderAddHistory(int run, int[] hist, int size)
        {
            if (hist[0] == 0) run += size;
            Array.Copy(hist, 0, hist, 1, hist.Length - 1);
            hist[0] = run;
        }

        private static int FinderCountPatterns(int[] h)
        {
            int n = h[1];
            bool core = n > 0 && h[2] == n && h[3] == n * 3 && h[4] == n && h[5] == n;
            return (core && h[0] >= n * 4 && h[6] >= n ? 1 : 0)
                   + (core && h[6] >= n * 4 && h[0] >= n ? 1 : 0);
        }
    }
}
