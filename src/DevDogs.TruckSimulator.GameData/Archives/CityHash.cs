using System;
using System.Text;

namespace DevDogs.TruckSimulator.GameData.Archives;

/// <summary>
/// CityHash64 as the game hashes archive paths: Google's CityHash v1.0.3 (MIT, build/THIRD-PARTY-NOTICES.txt). Up to 64
/// bytes it differs from later CityHash versions; over 64 bytes v1.0.3 and v1.1 agree. Moved from Navigation Dash's
/// <c>GameFiles</c> (b3dac79, docs/adr/ADR-0012).
/// </summary>
internal static class CityHash
{
    private const ulong K0 = 0xc3a5c85c97cb3127UL;
    private const ulong K1 = 0xb492b66fbe98f273UL;
    private const ulong K2 = 0x9ae16a3b2f90404fUL;
    private const ulong K3 = 0xc949d7c7509e6557UL;
    private const ulong KMul = 0x9ddfea08eb382d69UL;

    /// <summary>The hash of a path as written in the archive (UTF-8, no leading slash).</summary>
    public static ulong Hash64(string text) => Hash64(Encoding.UTF8.GetBytes(text));

    /// <summary>The hash of bytes.</summary>
    public static ulong Hash64(byte[] s) => Hash64(s, 0, s.Length);

    /// <summary>The hash of <paramref name="length"/> bytes of <paramref name="s"/> from <paramref name="start"/>.</summary>
    public static ulong Hash64(byte[] s, int start, int length)
    {
        if (s is null) throw new ArgumentNullException(nameof(s));
        if (length <= 16) return Len0To16(s, start, length);
        if (length <= 32) return Len17To32(s, start, length);
        if (length <= 64) return Len33To64(s, start, length);

        var x = Fetch64(s, start + length - 40);
        var y = Fetch64(s, start + length - 16) + Fetch64(s, start + length - 56);
        var z = Hash16(Fetch64(s, start + length - 48) + (ulong)length, Fetch64(s, start + length - 24), KMul);
        var v = WeakHash32Seeds(s, start + length - 64, (ulong)length, z);
        var w = WeakHash32Seeds(s, start + length - 32, y + K1, x);
        x = x * K1 + Fetch64(s, start);

        var left = (length - 1) & ~63;
        var p = start;
        do
        {
            x = Rotate(x + y + v.First + Fetch64(s, p + 8), 37) * K1;
            y = Rotate(y + v.Second + Fetch64(s, p + 48), 42) * K1;
            x ^= w.Second;
            y += v.First + Fetch64(s, p + 40);
            z = Rotate(z + w.First, 33) * K1;
            v = WeakHash32Seeds(s, p, v.Second * K1, x + w.First);
            w = WeakHash32Seeds(s, p + 32, z + w.Second, y + Fetch64(s, p + 16));
            (z, x) = (x, z);
            p += 64;
            left -= 64;
        }
        while (left != 0);

        return Hash16(Hash16(v.First, w.First, KMul) + ShiftMix(y) * K1 + z, Hash16(v.Second, w.Second, KMul) + x, KMul);
    }

    private static ulong Len0To16(byte[] s, int start, int len)
    {
        if (len > 8)
        {
            var a = Fetch64(s, start);
            var b = Fetch64(s, start + len - 8);
            return Hash16(a, Rotate(b + (ulong)len, len), KMul) ^ b;
        }
        if (len >= 4)
        {
            ulong a = Fetch32(s, start);
            return Hash16((ulong)len + (a << 3), Fetch32(s, start + len - 4), KMul);
        }
        if (len > 0)
        {
            uint a = s[start];
            uint b = s[start + (len >> 1)];
            uint c = s[start + len - 1];
            var y = a + (b << 8);
            var z = (uint)len + (c << 2);
            return ShiftMix(y * K2 ^ z * K3) * K2;
        }
        return K2;
    }

    private static ulong Len17To32(byte[] s, int start, int len)
    {
        var a = Fetch64(s, start) * K1;
        var b = Fetch64(s, start + 8);
        var c = Fetch64(s, start + len - 8) * K2;
        var d = Fetch64(s, start + len - 16) * K0;
        return Hash16(Rotate(a - b, 43) + Rotate(c, 30) + d, a + Rotate(b ^ K3, 20) - c + (ulong)len, KMul);
    }

    private static ulong Len33To64(byte[] s, int start, int len)
    {
        var z = Fetch64(s, start + 24);
        var a = Fetch64(s, start) + ((ulong)len + Fetch64(s, start + len - 16)) * K0;
        var b = Rotate(a + z, 52);
        var c = Rotate(a, 37);
        a += Fetch64(s, start + 8);
        c += Rotate(a, 7);
        a += Fetch64(s, start + 16);
        var vf = a + z;
        var vs = b + Rotate(a, 31) + c;
        a = Fetch64(s, start + 16) + Fetch64(s, start + len - 32);
        z = Fetch64(s, start + len - 8);
        b = Rotate(a + z, 52);
        c = Rotate(a, 37);
        a += Fetch64(s, start + len - 24);
        c += Rotate(a, 7);
        a += Fetch64(s, start + len - 16);
        var wf = a + z;
        var ws = b + Rotate(a, 31) + c;
        var r = ShiftMix((vf + ws) * K2 + (wf + vs) * K0);
        return ShiftMix(r * K0 + vs) * K2;
    }

    private readonly struct Pair
    {
        public Pair(ulong first, ulong second)
        {
            First = first;
            Second = second;
        }

        public ulong First { get; }
        public ulong Second { get; }
    }

    private static Pair WeakHash32Seeds(byte[] s, int p, ulong a, ulong b)
    {
        var w = Fetch64(s, p);
        var x = Fetch64(s, p + 8);
        var y = Fetch64(s, p + 16);
        var z = Fetch64(s, p + 24);
        a += w;
        b = Rotate(b + a + z, 21);
        var c = a;
        a += x;
        a += y;
        b += Rotate(a, 44);
        return new Pair(a + z, b + c);
    }

    private static ulong Hash16(ulong u, ulong v, ulong mul)
    {
        var a = (u ^ v) * mul;
        a ^= a >> 47;
        var b = (v ^ a) * mul;
        b ^= b >> 47;
        return b * mul;
    }

    private static ulong ShiftMix(ulong v) => v ^ (v >> 47);

    private static ulong Rotate(ulong v, int shift) => shift == 0 ? v : (v >> shift) | (v << (64 - shift));

    private static ulong Fetch64(byte[] s, int i) => BitConverter.ToUInt64(s, i);

    private static uint Fetch32(byte[] s, int i) => BitConverter.ToUInt32(s, i);
}
