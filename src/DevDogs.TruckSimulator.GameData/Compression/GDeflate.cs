using System;
using System.IO;

namespace DevDogs.TruckSimulator.GameData.Compression;

/// <summary>
/// GDeflate decompression, as HashFS v2 stores texture data. Written from the GDeflate bitstream specification
/// (IETF draft-uralsky-gdeflate-00) and the behaviour of the reference decoder (NVIDIA's libdeflate fork, MIT /
/// Apache-2.0; Microsoft DirectStorage, Apache-2.0); no code copied. Credited in build/THIRD-PARTY-NOTICES.txt. Moved
/// from Navigation Dash's <c>GameFiles</c> (b3dac79, docs/adr/ADR-0012): the radar's files are stored or zlib today, this
/// keeps a game update that moves them to GDeflate readable.
/// <para>
/// GDeflate is DEFLATE spread over 32 lanes: each lane has its own bit buffer and takes the next 32-bit word of the
/// stream whenever it holds fewer than 32 bits; the lanes take turns, one symbol each. A match reserves its output
/// in one turn and is copied in the lane's next turn. Data is split into independent 64 KiB pages ("tiles").
/// </para>
/// </summary>
internal static class GDeflate
{
    private const int Lanes = 32;
    private const int PageSize = 65536;
    private const byte GDeflateId = 4;

    /// <summary>Decompresses a DirectStorage tile stream (8-byte header, tile offsets, independent 64 KiB pages).</summary>
    public static byte[] DecompressTileStream(byte[] source, int offset, int length)
    {
        if (source is null) throw new ArgumentNullException(nameof(source));
        if (length < 8) throw new InvalidDataException("GDeflate stream too short.");
        var id = source[offset];
        var magic = source[offset + 1];
        if (id != GDeflateId || magic != (byte)(id ^ 0xff)) throw new InvalidDataException($"Not a GDeflate tile stream (id {id}, magic {magic}).");
        int tiles = BitConverter.ToUInt16(source, offset + 2);
        var bits = BitConverter.ToUInt32(source, offset + 4);
        var lastTileSize = (int)((bits >> 2) & 0x3ffff);
        var total = tiles * PageSize - (lastTileSize == 0 ? 0 : PageSize - lastTileSize);
        var output = new byte[total];

        var table = offset + 8;
        var data = table + 4 * tiles;
        if (data > offset + length) throw new InvalidDataException("GDeflate tile table past the end of the stream.");
        var decoder = new PageDecoder();
        for (var i = 0; i < tiles; i++)
        {
            // The first table entry is the last tile's compressed size; tile 0 starts at the data, tile i at entry i.
            var start = i == 0 ? 0 : (int)BitConverter.ToUInt32(source, table + 4 * i);
            var end = i < tiles - 1 ? (int)BitConverter.ToUInt32(source, table + 4 * (i + 1)) : start + (int)BitConverter.ToUInt32(source, table);
            if (data + end > offset + length || end < start) throw new InvalidDataException($"GDeflate tile {i} past the end of the stream.");
            var outStart = i * PageSize;
            var outSize = Math.Min(PageSize, total - outStart);
            decoder.Decode(source, data + start, end - start, output, outStart, outSize);
        }
        return output;
    }

    private static readonly int[] LengthBase =
    {
        3, 4, 5, 6, 7, 8, 9, 10, 11, 13, 15, 17, 19, 23, 27, 31, 35, 43, 51, 59, 67, 83, 99, 115, 131, 163, 195, 227, 3, 3, 3,
    };

    private static readonly int[] LengthExtra =
    {
        0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4, 5, 5, 5, 5, 16, 16, 16,
    };

    private static readonly int[] DistanceBase =
    {
        1, 2, 3, 4, 5, 7, 9, 13, 17, 25, 33, 49, 65, 97, 129, 193, 257, 385, 513, 769, 1025, 1537, 2049, 3073, 4097, 6145,
        8193, 12289, 16385, 24577, 32769, 49153,
    };

    private static readonly int[] DistanceExtra =
    {
        0, 0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 8, 9, 9, 10, 10, 11, 11, 12, 12, 13, 13, 14, 14,
    };

    private static readonly byte[] PrecodeOrder = { 16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15 };

    private sealed class PageDecoder
    {
        private readonly ulong[] _bits = new ulong[Lanes];
        private readonly int[] _count = new int[Lanes];
        private readonly int[] _copyLength = new int[Lanes];
        private readonly int[] _copyAt = new int[Lanes];
        private readonly byte[] _lengths = new byte[288 + 32];
        private readonly byte[] _precode = new byte[19];
        private readonly Huffman _litLen = new(15);
        private readonly Huffman _distance = new(15);
        private readonly Huffman _pre = new(7);
        private byte[] _in = Array.Empty<byte>();
        private int _inPos;
        private int _inEnd;
        private int _lane;

        public void Decode(byte[] input, int start, int length, byte[] output, int outStart, int outSize)
        {
            _in = input;
            _inPos = start;
            _inEnd = start + length;
            _lane = 0;
            for (var n = 0; n < Lanes; n++)
            {
                _bits[n] = 0;
                _count[n] = 0;
                _copyLength[n] = 0;
                Advance();
            }

            var outPos = outStart;
            var outEnd = outStart + outSize;
            bool final;
            do
            {
                _lane = 0;
                final = Pop(1) == 1;
                var type = Pop(2);
                Ensure();
                if (type == 0)
                {
                    var stored = (int)Pop(16);
                    if (stored > outEnd - outPos) throw new InvalidDataException("GDeflate stored block past the page end.");
                    for (var i = 0; i < stored; i++)
                    {
                        output[outPos++] = (byte)Pop(8);
                        Advance();
                    }
                }
                else
                {
                    if (type == 1) FixedTables();
                    else if (type == 2) DynamicTables();
                    else throw new InvalidDataException("GDeflate block type 3.");

                    while (true)
                    {
                        if (_copyLength[_lane] > 0)
                        {
                            Copy(output, outStart);
                            Advance();
                            continue;
                        }
                        var symbol = _litLen.Decode(ref _bits[_lane], ref _count[_lane]);
                        if (symbol < 256)
                        {
                            if (outPos >= outEnd) throw new InvalidDataException("GDeflate output past the page end.");
                            output[outPos++] = (byte)symbol;
                            Advance();
                            continue;
                        }
                        if (symbol == 256) break;
                        var code = symbol - 257;
                        if (code >= LengthBase.Length) throw new InvalidDataException($"GDeflate length symbol {symbol}.");
                        var matchLength = LengthBase[code] + (int)Pop(LengthExtra[code]);
                        if (matchLength > outEnd - outPos) throw new InvalidDataException("GDeflate match past the page end.");
                        _copyLength[_lane] = matchLength;
                        _copyAt[_lane] = outPos;
                        outPos += matchLength;
                        Advance();
                    }
                }

                // End of block: every lane finishes its reserved match, and the turn comes back to the ending lane.
                for (var n = 0; n < Lanes; n++)
                {
                    if (_copyLength[_lane] > 0) Copy(output, outStart);
                    Advance();
                }
            }
            while (!final);

            if (outPos != outEnd) throw new InvalidDataException($"GDeflate page gave {outPos - outStart} bytes, expected {outSize}.");
        }

        private void Copy(byte[] output, int pageStart)
        {
            var code = _distance.Decode(ref _bits[_lane], ref _count[_lane]);
            if (code >= DistanceBase.Length) throw new InvalidDataException($"GDeflate distance symbol {code}.");
            var distance = DistanceBase[code] + (int)Pop(DistanceExtra[code]);
            var at = _copyAt[_lane];
            if (distance > at - pageStart) throw new InvalidDataException("GDeflate match before the page start.");
            var length = _copyLength[_lane];
            for (var i = 0; i < length; i++) output[at + i] = output[at + i - distance];
            _copyLength[_lane] = 0;
        }

        private void FixedTables()
        {
            int i;
            for (i = 0; i < 144; i++) _lengths[i] = 8;
            for (; i < 256; i++) _lengths[i] = 9;
            for (; i < 280; i++) _lengths[i] = 7;
            for (; i < 288; i++) _lengths[i] = 8;
            _litLen.Build(_lengths, 0, 288);
            for (i = 0; i < 32; i++) _lengths[288 + i] = 5;
            _distance.Build(_lengths, 288, 32);
        }

        private void DynamicTables()
        {
            var litLenCount = (int)Pop(5) + 257;
            var distanceCount = (int)Pop(5) + 1;
            var precodeCount = (int)Pop(4) + 4;
            Ensure();
            Array.Clear(_precode, 0, _precode.Length);
            for (var i = 0; i < precodeCount; i++)
            {
                _precode[PrecodeOrder[i]] = (byte)Pop(3);
                Advance();
            }
            _pre.Build(_precode, 0, 19);

            _lane = 0;
            var total = litLenCount + distanceCount;
            Array.Clear(_lengths, 0, _lengths.Length);
            var n = 0;
            while (n < total)
            {
                var symbol = _pre.Decode(ref _bits[_lane], ref _count[_lane]);
                if (symbol < 16)
                {
                    _lengths[n++] = (byte)symbol;
                }
                else
                {
                    int repeat;
                    byte value = 0;
                    if (symbol == 16)
                    {
                        if (n == 0) throw new InvalidDataException("GDeflate repeat with no previous length.");
                        value = _lengths[n - 1];
                        repeat = 3 + (int)Pop(2);
                    }
                    else if (symbol == 17) repeat = 3 + (int)Pop(3);
                    else repeat = 11 + (int)Pop(7);
                    if (n + repeat > total) throw new InvalidDataException("GDeflate code lengths overrun.");
                    for (var r = 0; r < repeat; r++) _lengths[n++] = value;
                }
                Advance();
            }

            _litLen.Build(_lengths, 0, litLenCount);
            Array.Copy(_lengths, litLenCount, _lengths, 288, distanceCount);
            Array.Clear(_lengths, 288 + distanceCount, 32 - distanceCount);
            _distance.Build(_lengths, 288, 32);
            _lane = 0;
        }

        private uint Pop(int n)
        {
            if (n == 0) return 0;
            var value = (uint)(_bits[_lane] & ((1UL << n) - 1));
            _bits[_lane] >>= n;
            _count[_lane] -= n;
            if (_count[_lane] < 0) throw new InvalidDataException("GDeflate lane ran out of bits.");
            return value;
        }

        /// <summary>Refills the current lane when it holds fewer than 32 bits.</summary>
        private void Ensure()
        {
            if (_count[_lane] >= 32) return;
            uint word = 0;
            if (_inPos + 4 <= _inEnd) word = BitConverter.ToUInt32(_in, _inPos);
            else for (var i = 0; _inPos + i < _inEnd; i++) word |= (uint)_in[_inPos + i] << (8 * i);
            _inPos += 4;
            _bits[_lane] |= (ulong)word << _count[_lane];
            _count[_lane] += 32;
        }

        /// <summary>Refills the current lane if needed and passes the turn to the next lane.</summary>
        private void Advance()
        {
            Ensure();
            _lane = (_lane + 1) & (Lanes - 1);
        }
    }

    /// <summary>A canonical Huffman code read least-significant bit first, decoded with one lookup table.</summary>
    private sealed class Huffman
    {
        private readonly int _maxBits;
        private readonly int[] _table;
        private readonly int[] _countPerLength = new int[16];
        private readonly int[] _next = new int[16];

        public Huffman(int maxBits)
        {
            _maxBits = maxBits;
            _table = new int[1 << maxBits];
        }

        public void Build(byte[] lengths, int start, int count)
        {
            Array.Clear(_countPerLength, 0, 16);
            for (var i = 0; i < count; i++) _countPerLength[lengths[start + i]]++;
            _countPerLength[0] = 0;
            var code = 0;
            for (var bits = 1; bits <= 15; bits++)
            {
                code = (code + _countPerLength[bits - 1]) << 1;
                _next[bits] = code;
            }
            Array.Clear(_table, 0, _table.Length);
            for (var symbol = 0; symbol < count; symbol++)
            {
                int len = lengths[start + symbol];
                if (len == 0) continue;
                if (len > _maxBits) throw new InvalidDataException($"GDeflate code length {len} over {_maxBits}.");
                var reversed = Reverse(_next[len]++, len);
                var entry = (symbol << 4) | len;
                for (var i = reversed; i < _table.Length; i += 1 << len) _table[i] = entry;
            }
        }

        public int Decode(ref ulong bits, ref int count)
        {
            var entry = _table[(int)(bits & (ulong)(_table.Length - 1))];
            var len = entry & 15;
            if (len == 0) throw new InvalidDataException("GDeflate invalid Huffman code.");
            bits >>= len;
            count -= len;
            if (count < 0) throw new InvalidDataException("GDeflate lane ran out of bits.");
            return entry >> 4;
        }

        private static int Reverse(int code, int len)
        {
            var r = 0;
            for (var i = 0; i < len; i++)
            {
                r = (r << 1) | (code & 1);
                code >>= 1;
            }
            return r;
        }
    }
}
