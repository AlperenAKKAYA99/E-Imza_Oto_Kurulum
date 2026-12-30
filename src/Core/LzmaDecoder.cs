using System;
using System.IO;
using System.Runtime.CompilerServices;

namespace EImzaOtoKurulum.Compression
{
    /// <summary>
    /// Uygulama içi (sıfır harici EXE / DLL bağımlılıklı) saf C# XZ / LZMA2 akış çözücüsü.
    /// Gömülü katı (solid) arşivi harici bir çıkartıcı çalıştırmadan doğrudan bellek içinde çözer.
    /// </summary>
    internal sealed class Lzma2ChunkRangeDecoder
    {
        private const uint kTopValue = 1u << 24;
        private readonly byte[] _buf;
        private int _pos;
        private readonly int _limit;

        public uint Range;
        public uint Code;

        public Lzma2ChunkRangeDecoder(byte[] chunkBuffer, int startOffset, int length)
        {
            _buf = chunkBuffer;
            _pos = startOffset;
            _limit = startOffset + length;
            Range = 0xFFFFFFFF;
            Code = 0;
            for (int i = 0; i < 5; i++)
            {
                Code = (Code << 8) | ReadByte();
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private uint ReadByte()
        {
            return _pos < _limit ? (uint)_buf[_pos++] : 0u;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public uint DecodeBit(ushort[] probs, int index)
        {
            uint p = probs[index];
            uint bound = (Range >> 11) * p;
            if (Code < bound)
            {
                Range = bound;
                probs[index] = (ushort)(p + ((2048 - p) >> 5));
                if (Range < kTopValue)
                {
                    Range <<= 8;
                    Code = (Code << 8) | ReadByte();
                }
                return 0;
            }

            Range -= bound;
            Code -= bound;
            probs[index] = (ushort)(p - (p >> 5));
            if (Range < kTopValue)
            {
                Range <<= 8;
                Code = (Code << 8) | ReadByte();
            }
            return 1;
        }

        public uint DecodeDirectBits(int numTotalBits)
        {
            uint range = Range;
            uint code = Code;
            uint result = 0;
            for (int i = numTotalBits; i > 0; i--)
            {
                range >>= 1;
                uint t = (code - range) >> 31;
                code -= range & (t - 1);
                result = (result << 1) | (1 - t);
                if (range < kTopValue)
                {
                    code = (code << 8) | ReadByte();
                    range <<= 8;
                }
            }
            Range = range;
            Code = code;
            return result;
        }

        public uint BitTree(ushort[] probs, int offset, int numBits)
        {
            uint m = 1;
            for (int i = 0; i < numBits; i++)
                m = (m << 1) + DecodeBit(probs, offset + (int)m);
            return m - (1u << numBits);
        }

        public uint BitTreeReverse(ushort[] probs, int offset, int numBits)
        {
            uint m = 1;
            uint symbol = 0;
            for (int i = 0; i < numBits; i++)
            {
                uint bit = DecodeBit(probs, offset + (int)m);
                m = (m << 1) + bit;
                symbol |= bit << i;
            }
            return symbol;
        }
    }

    internal sealed class LzmaLenModel
    {
        private readonly ushort[] _choice = new ushort[2];
        private readonly ushort[] _low = new ushort[16 << 3];
        private readonly ushort[] _mid = new ushort[16 << 3];
        private readonly ushort[] _high = new ushort[256];

        public void Reset()
        {
            XzLzma2Decoder.InitProbs(_choice);
            XzLzma2Decoder.InitProbs(_low);
            XzLzma2Decoder.InitProbs(_mid);
            XzLzma2Decoder.InitProbs(_high);
        }

        public uint Decode(Lzma2ChunkRangeDecoder rc, uint posState)
        {
            if (rc.DecodeBit(_choice, 0) == 0)
                return rc.BitTree(_low, (int)(posState << 3), 3);
            if (rc.DecodeBit(_choice, 1) == 0)
                return 8 + rc.BitTree(_mid, (int)(posState << 3), 3);
            return 16 + rc.BitTree(_high, 0, 8);
        }
    }

    public static class XzLzma2Decoder
    {
        private static readonly byte[] XzMagic = new byte[] { 0xFD, 0x37, 0x7A, 0x58, 0x5A, 0x00 };

        private const int kNumStates = 12;
        private const int kNumPosBitsMax = 4;
        private const int kNumLenToPosStates = 4;
        private const int kNumAlignBits = 4;
        private const int kStartPosModelIndex = 4;
        private const int kEndPosModelIndex = 14;
        private const int kNumFullDistances = 1 << (kEndPosModelIndex / 2);
        private const uint kMatchMinLen = 2;
        private const int kFlushThreshold = 4 * 1024 * 1024;

        internal static void InitProbs(ushort[] probs)
        {
            for (int i = 0; i < probs.Length; i++) probs[i] = 1024;
        }

        /// <summary>
        /// XZ (LZMA2) akışını çözer ve üretilen baytları sink akışına aktarır.
        /// shouldStop() true döndürdüğünde (seçili tüm paketler tamamlandığında) anında durur.
        /// </summary>
        public static void DecodeXzStream(Stream input, Stream sink, Func<bool> shouldStop)
        {
            // 1. 12-byte XZ Stream Header
            byte[] streamHdr = ReadExact(input, 12);
            for (int i = 0; i < 6; i++)
            {
                if (streamHdr[i] != XzMagic[i])
                    throw new InvalidDataException("Geçersiz XZ akış başlığı.");
            }

            int checkType = streamHdr[7] & 0x0F;
            int checkSize = GetXzCheckSize(checkType);

            byte[] compChunkBuf = new byte[1 << 16]; // Max LZMA2 compressed chunk is 64 KB

            // 2. XZ Blocks Loop
            while (true)
            {
                if (shouldStop != null && shouldStop())
                    return;

                int hdrSizeByte = input.ReadByte();
                if (hdrSizeByte < 0)
                    throw new EndOfStreamException("Beklenmeyen XZ akış sonu.");

                // 0x00 indicates XZ Index (all data blocks complete)
                if (hdrSizeByte == 0x00)
                    return;

                int blockHeaderSize = (hdrSizeByte + 1) * 4;
                byte[] blockHdr = new byte[blockHeaderSize];
                blockHdr[0] = (byte)hdrSizeByte;
                ReadExactInto(input, blockHdr, 1, blockHeaderSize - 1);

                int flags = blockHdr[1];
                int numFilters = (flags & 0x03) + 1;
                if (numFilters != 1)
                    throw new NotSupportedException("Çoklu XZ filtre zinciri desteklenmiyor.");

                int idx = 2;
                if ((flags & 0x40) != 0) ReadVli(blockHdr, ref idx); // Compressed Size
                if ((flags & 0x80) != 0) ReadVli(blockHdr, ref idx); // Uncompressed Size

                ulong filterId = ReadVli(blockHdr, ref idx);
                if (filterId != 0x21UL) // 0x21 = LZMA2
                    throw new NotSupportedException("Yalnızca LZMA2 filtresi destekleniyor.");

                ulong propsLen = ReadVli(blockHdr, ref idx);
                if (propsLen != 1)
                    throw new InvalidDataException("Geçersiz LZMA2 özellik boyutu.");

                byte dictProp = blockHdr[idx++];
                uint dictSize = DecodeLzma2DictSize(dictProp);

                long blockCompressedRead = 0;
                bool stoppedEarly = DecodeLzma2Block(input, sink, dictSize, compChunkBuf, shouldStop, ref blockCompressedRead);
                if (stoppedEarly)
                    return;

                // Block Data Padding (0..3 zero bytes to 4-byte alignment) + Block Check (CRC32/CRC64/SHA256)
                int padBytes = (int)((4 - (blockCompressedRead & 3)) & 3);
                int skipTotal = padBytes + checkSize;
                if (skipTotal > 0)
                {
                    ReadExact(input, skipTotal);
                }
            }
        }

        private static bool DecodeLzma2Block(
            Stream input,
            Stream sink,
            uint dictSize,
            byte[] compChunkBuf,
            Func<bool> shouldStop,
            ref long bytesReadCount)
        {
            if (dictSize > 300u * 1024 * 1024)
                throw new InvalidDataException("LZMA2 sözlük boyutu sınırı aşıldı.");

            int windowSize = (int)Math.Max(dictSize, 65536u);
            byte[] win = new byte[windowSize];
            int pos = 0;
            int streamPos = 0;
            long dictFilled = 0;

            ushort[] isMatch = new ushort[kNumStates << kNumPosBitsMax];
            ushort[] isRep = new ushort[kNumStates];
            ushort[] isRepG0 = new ushort[kNumStates];
            ushort[] isRepG1 = new ushort[kNumStates];
            ushort[] isRepG2 = new ushort[kNumStates];
            ushort[] isRep0Long = new ushort[kNumStates << kNumPosBitsMax];
            ushort[] posSlot = new ushort[kNumLenToPosStates << 6];
            ushort[] posDecoders = new ushort[kNumFullDistances - kEndPosModelIndex + 1];
            ushort[] posAlign = new ushort[1 << kNumAlignBits];
            ushort[] literal = null;

            var lenModel = new LzmaLenModel();
            var repLenModel = new LzmaLenModel();

            int lc = 0, lp = 0, pb = 0;
            uint posStateMask = 0, lpMask = 0;
            uint state = 0, rep0 = 0, rep1 = 0, rep2 = 0, rep3 = 0;
            ulong chunkTotalPos = 0;
            bool hasProps = false;

            while (true)
            {
                int control = input.ReadByte();
                if (control < 0)
                    throw new EndOfStreamException("LZMA2 blok sonu eksik.");
                bytesReadCount++;

                // 0x00 = End of LZMA2 stream
                if (control == 0x00)
                {
                    FlushWindow(win, ref pos, ref streamPos, windowSize, sink);
                    return false;
                }

                // 0x01 or 0x02 = Uncompressed raw copy chunk (ultra-fast memcpy!)
                if (control == 0x01 || control == 0x02)
                {
                    if (control == 0x01)
                    {
                        FlushWindow(win, ref pos, ref streamPos, windowSize, sink);
                        pos = 0;
                        streamPos = 0;
                        dictFilled = 0;
                        chunkTotalPos = 0;
                    }

                    int b1 = ReadByteChecked(input);
                    int b2 = ReadByteChecked(input);
                    bytesReadCount += 2;
                    int rawLen = ((b1 << 8) | b2) + 1;

                    int left = rawLen;
                    while (left > 0)
                    {
                        int space = windowSize - pos;
                        int take = left < space ? left : space;
                        ReadExactInto(input, win, pos, take);
                        bytesReadCount += take;
                        pos += take;
                        if (dictFilled < windowSize)
                            dictFilled = Math.Min(windowSize, dictFilled + take);
                        chunkTotalPos += (ulong)take;
                        left -= take;

                        if (pos >= windowSize || (pos - streamPos) >= kFlushThreshold)
                        {
                            FlushWindow(win, ref pos, ref streamPos, windowSize, sink);
                            if (shouldStop != null && shouldStop())
                                return true;
                        }
                    }

                    if (shouldStop != null && shouldStop())
                    {
                        FlushWindow(win, ref pos, ref streamPos, windowSize, sink);
                        return true;
                    }
                    continue;
                }

                if ((control & 0x80) == 0)
                    throw new InvalidDataException("Geçersiz LZMA2 kontrol baytı: 0x" + control.ToString("X2"));

                // LZMA compressed chunk
                int resetLevel = (control >> 5) & 0x03;
                int u1 = ReadByteChecked(input);
                int u2 = ReadByteChecked(input);
                int c1 = ReadByteChecked(input);
                int c2 = ReadByteChecked(input);
                bytesReadCount += 4;

                int uncompChunkLen = (((control & 0x1F) << 16) | (u1 << 8) | u2) + 1;
                int compChunkLen = ((c1 << 8) | c2) + 1;

                if (resetLevel >= 2)
                {
                    int propByte = ReadByteChecked(input);
                    bytesReadCount++;
                    if (propByte >= 9 * 5 * 5)
                        throw new InvalidDataException("Geçersiz LZMA2 özellik baytı.");

                    lc = propByte % 9;
                    int rem = propByte / 9;
                    lp = rem % 5;
                    pb = rem / 5;
                    if (lc + lp > 4)
                        throw new InvalidDataException("Geçersiz LZMA2 lc+lp toplamı.");

                    posStateMask = (1u << pb) - 1;
                    lpMask = (1u << lp) - 1;
                    int litSize = 0x300 << (lc + lp);
                    if (literal == null || literal.Length != litSize)
                        literal = new ushort[litSize];
                    hasProps = true;
                }

                if (!hasProps)
                    throw new InvalidDataException("LZMA2 özellikleri tanımlanmadan sıkıştırılmış blok geldi.");

                if (resetLevel == 3)
                {
                    FlushWindow(win, ref pos, ref streamPos, windowSize, sink);
                    pos = 0;
                    streamPos = 0;
                    dictFilled = 0;
                    chunkTotalPos = 0;
                }

                if (resetLevel >= 1)
                {
                    InitProbs(isMatch);
                    InitProbs(isRep);
                    InitProbs(isRepG0);
                    InitProbs(isRepG1);
                    InitProbs(isRepG2);
                    InitProbs(isRep0Long);
                    InitProbs(posSlot);
                    InitProbs(posDecoders);
                    InitProbs(posAlign);
                    InitProbs(literal);
                    lenModel.Reset();
                    repLenModel.Reset();
                    state = 0;
                    rep0 = 0; rep1 = 0; rep2 = 0; rep3 = 0;
                }

                ReadExactInto(input, compChunkBuf, 0, compChunkLen);
                bytesReadCount += compChunkLen;

                var rc = new Lzma2ChunkRangeDecoder(compChunkBuf, 0, compChunkLen);
                int produced = 0;
                byte prevByte = (dictFilled > 0)
                    ? win[pos == 0 ? windowSize - 1 : pos - 1]
                    : (byte)0;

                while (produced < uncompChunkLen)
                {
                    uint posState = (uint)chunkTotalPos & posStateMask;

                    if (rc.DecodeBit(isMatch, (int)((state << kNumPosBitsMax) + posState)) == 0)
                    {
                        int litBase = (int)((((uint)chunkTotalPos & lpMask) << lc) + ((uint)prevByte >> (8 - lc))) * 0x300;
                        uint symbol = 1;

                        if (state >= 7)
                        {
                            int mp = pos - (int)rep0 - 1;
                            if (mp < 0) mp += windowSize;
                            uint matchByte = win[mp];
                            do
                            {
                                uint matchBit = (matchByte >> 7) & 1;
                                matchByte <<= 1;
                                uint bit = rc.DecodeBit(literal, litBase + (int)(((1 + matchBit) << 8) + symbol));
                                symbol = (symbol << 1) | bit;
                                if (matchBit != bit)
                                {
                                    while (symbol < 0x100)
                                        symbol = (symbol << 1) | rc.DecodeBit(literal, litBase + (int)symbol);
                                    break;
                                }
                            }
                            while (symbol < 0x100);
                        }
                        else
                        {
                            do
                            {
                                symbol = (symbol << 1) | rc.DecodeBit(literal, litBase + (int)symbol);
                            }
                            while (symbol < 0x100);
                        }

                        prevByte = (byte)symbol;
                        win[pos++] = prevByte;
                        if (dictFilled < windowSize) dictFilled++;
                        if (pos >= windowSize)
                            FlushWindow(win, ref pos, ref streamPos, windowSize, sink);

                        state = state < 4 ? 0u : (state < 10 ? state - 3 : state - 6);
                        chunkTotalPos++;
                        produced++;
                        continue;
                    }

                    uint len;
                    if (rc.DecodeBit(isRep, (int)state) == 1)
                    {
                        if (rc.DecodeBit(isRepG0, (int)state) == 0)
                        {
                            if (rc.DecodeBit(isRep0Long, (int)((state << kNumPosBitsMax) + posState)) == 0)
                            {
                                state = state < 7 ? 9u : 11u;
                                int sp = pos - (int)rep0 - 1;
                                if (sp < 0) sp += windowSize;
                                prevByte = win[sp];
                                win[pos++] = prevByte;
                                if (dictFilled < windowSize) dictFilled++;
                                if (pos >= windowSize)
                                    FlushWindow(win, ref pos, ref streamPos, windowSize, sink);
                                chunkTotalPos++;
                                produced++;
                                continue;
                            }
                        }
                        else
                        {
                            uint distance;
                            if (rc.DecodeBit(isRepG1, (int)state) == 0)
                            {
                                distance = rep1;
                            }
                            else
                            {
                                if (rc.DecodeBit(isRepG2, (int)state) == 0)
                                {
                                    distance = rep2;
                                }
                                else
                                {
                                    distance = rep3;
                                    rep3 = rep2;
                                }
                                rep2 = rep1;
                            }
                            rep1 = rep0;
                            rep0 = distance;
                        }

                        len = repLenModel.Decode(rc, posState) + kMatchMinLen;
                        state = state < 7 ? 8u : 11u;
                    }
                    else
                    {
                        rep3 = rep2;
                        rep2 = rep1;
                        rep1 = rep0;
                        len = kMatchMinLen + lenModel.Decode(rc, posState);
                        state = state < 7 ? 7u : 10u;

                        uint lenToPosState = len - kMatchMinLen;
                        if (lenToPosState >= kNumLenToPosStates) lenToPosState = kNumLenToPosStates - 1;

                        uint slot = rc.BitTree(posSlot, (int)(lenToPosState << 6), 6);
                        if (slot >= kStartPosModelIndex)
                        {
                            int numDirectBits = (int)((slot >> 1) - 1);
                            rep0 = (2u | (slot & 1u)) << numDirectBits;
                            if (slot < kEndPosModelIndex)
                            {
                                rep0 += rc.BitTreeReverse(posDecoders, (int)(rep0 - slot - 1), numDirectBits);
                            }
                            else
                            {
                                rep0 += rc.DecodeDirectBits(numDirectBits - kNumAlignBits) << kNumAlignBits;
                                rep0 += rc.BitTreeReverse(posAlign, 0, kNumAlignBits);
                            }
                        }
                        else
                        {
                            rep0 = slot;
                        }
                    }

                    if (rep0 >= (uint)dictFilled)
                        throw new InvalidDataException("Bozuk LZMA2 sözlük referansı.");

                    int copyLen = (int)Math.Min((uint)(uncompChunkLen - produced), len);
                    int src = pos - (int)rep0 - 1;
                    if (src < 0) src += windowSize;

                    for (int k = 0; k < copyLen; k++)
                    {
                        if (src >= windowSize) src = 0;
                        byte b = win[src++];
                        win[pos++] = b;
                        if (dictFilled < windowSize) dictFilled++;
                        if (pos >= windowSize)
                            FlushWindow(win, ref pos, ref streamPos, windowSize, sink);
                    }

                    prevByte = win[pos == 0 ? windowSize - 1 : pos - 1];
                    chunkTotalPos += (ulong)copyLen;
                    produced += copyLen;
                }

                if ((pos - streamPos) >= kFlushThreshold)
                {
                    FlushWindow(win, ref pos, ref streamPos, windowSize, sink);
                }

                if (shouldStop != null && shouldStop())
                {
                    FlushWindow(win, ref pos, ref streamPos, windowSize, sink);
                    return true;
                }
            }
        }

        private static void FlushWindow(byte[] win, ref int pos, ref int streamPos, int windowSize, Stream sink)
        {
            int count = pos - streamPos;
            if (count > 0)
            {
                sink.Write(win, streamPos, count);
            }
            if (pos >= windowSize)
                pos = 0;
            streamPos = pos;
        }

        private static uint DecodeLzma2DictSize(byte prop)
        {
            if (prop > 40)
                throw new InvalidDataException("Geçersiz LZMA2 sözlük özelliği.");
            if (prop == 40)
                return 0xFFFFFFFFu;
            return (2u | (prop & 1u)) << (prop / 2 + 11);
        }

        private static int GetXzCheckSize(int checkType)
        {
            switch (checkType)
            {
                case 0x00: return 0;
                case 0x01: return 4;  // CRC32
                case 0x04: return 8;  // CRC64
                case 0x0A: return 32; // SHA-256
                default:
                    throw new NotSupportedException("Bilinmeyen XZ doğrulama türü: " + checkType);
            }
        }

        private static ulong ReadVli(byte[] buf, ref int idx)
        {
            ulong result = 0;
            int shift = 0;
            while (true)
            {
                byte b = buf[idx++];
                result |= ((ulong)(b & 0x7F)) << shift;
                if ((b & 0x80) == 0)
                    return result;
                shift += 7;
                if (shift > 63)
                    throw new InvalidDataException("Geçersiz XZ VLI alanı.");
            }
        }

        private static int ReadByteChecked(Stream s)
        {
            int b = s.ReadByte();
            if (b < 0) throw new EndOfStreamException("Beklenmeyen XZ veri sonu.");
            return b;
        }

        private static byte[] ReadExact(Stream s, int count)
        {
            byte[] buf = new byte[count];
            ReadExactInto(s, buf, 0, count);
            return buf;
        }

        private static void ReadExactInto(Stream s, byte[] buf, int offset, int count)
        {
            int total = 0;
            while (total < count)
            {
                int r = s.Read(buf, offset + total, count - total);
                if (r <= 0)
                    throw new EndOfStreamException("XZ verisi eksik okundu.");
                total += r;
            }
        }
    }
}
