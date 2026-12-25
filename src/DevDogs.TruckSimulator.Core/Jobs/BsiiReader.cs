using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace DevDogs.TruckSimulator.Core.Jobs;

/// <summary>
/// Reads binary SII (<c>BSII</c>), the inside of a game save: structure definitions (block type 0) and units (block type = a
/// structure's id). A reader asks for the next unit, then takes or skips its id and every one of its values, in their order.
/// </summary>
/// <param name="data">The save's plain bytes.</param>
internal sealed class BsiiReader(byte[] data)
{
    private readonly Dictionary<uint, BsiiStructure> _structures = [];
    private int _p = 8; // after "BSII" and the version

    /// <summary>
    /// Goes back to the first block.
    /// </summary>
    public void Restart() => _p = 8;

    /// <summary>
    /// Reads up to the next unit's id.
    /// </summary>
    /// <returns>The unit's structure, or <see langword="null"/> at the end of the save.</returns>
    /// <exception cref="InvalidDataException">The save is cut short or damaged.</exception>
    public BsiiStructure? Next()
    {
        while (_p < data.Length)
        {
            var block = U32();
            if (block != 0)
            {
                return _structures.TryGetValue(block, out var structure)
                    ? structure
                    : throw new InvalidDataException($"BSII unit of unknown structure {block} at {_p - 4}.");
            }

            if (U8() == 0)
            {
                continue; // the end of the definitions' list
            }

            var id = U32();
            var name = Str();
            var fields = new List<(string, uint)>();
            while (true)
            {
                var type = U32();
                if (type == 0)
                {
                    break;
                }

                var fieldName = Str();
                if (type == 0x37)
                {
                    // ordinal: its string table
                    var n = U32();
                    for (var i = 0; i < n; i++)
                    {
                        U32();
                        Str();
                    }
                }

                fields.Add((fieldName, type));
            }

            _structures[id] = new BsiiStructure(name, fields);
        }

        return null;
    }

    /// <summary>
    /// Reads past the values of a unit whose id was read.
    /// </summary>
    /// <param name="structure">The unit's structure.</param>
    public void SkipValues(BsiiStructure structure)
    {
        foreach (var (_, type) in structure.Fields)
        {
            Skip(type);
        }
    }

    /// <summary>Reads a placement (type 0x19).</summary>
    /// <returns>Its eight floats.</returns>
    public float[] Placement()
    {
        var placement = new float[8];
        for (var i = 0; i < 8; i++)
        {
            placement[i] = F32();
        }

        return placement;
    }

    /// <summary>Whether a value type is one unit id.</summary>
    /// <param name="type">The type.</param>
    /// <returns><see langword="true"/> when <see cref="Id"/> reads it.</returns>
    public static bool IsId(uint type) => type is 0x39 or 0x3B or 0x3D;

    private static bool IsScalar(uint type) => type is 0x01 or 0x03 or 0x05 or 0x07 or 0x09 or 0x11 or 0x17 or 0x19
        or 0x25 or 0x27 or 0x29 or 0x2B or 0x2F or 0x31 or 0x33 or 0x35 or 0x37 or 0x39 or 0x3B or 0x3D;

    private static string Token(ulong v)
    {
        const string chars = "0123456789abcdefghijklmnopqrstuvwxyz_";
        var s = new StringBuilder();
        while (v != 0)
        {
            var r = (int)(v % 38);
            if (r != 0)
            {
                s.Append(chars[r - 1]);
            }

            v /= 38;
        }

        return s.ToString();
    }

    /// <summary>Reads a whole number of any type.</summary>
    /// <param name="type">The value's type.</param>
    /// <returns>The number; 0 for another type, which is read past.</returns>
    public long Number(uint type) => type switch
    {
        0x25 => I32(),
        0x27 or 0x2F or 0x37 => U32(),
        0x29 => (short)U16(),
        0x2B => U16(),
        0x31 or 0x33 => (long)U64(),
        0x35 => U8(),
        _ => SkipAndZero(type),
    };

    private long SkipAndZero(uint type)
    {
        Skip(type);
        return 0;
    }

    /// <summary>Reads past a value.</summary>
    /// <param name="type">The value's type.</param>
    /// <exception cref="InvalidDataException">The type is not known, or the save is cut short.</exception>
    public void Skip(uint type)
    {
        switch (type)
        {
            case 0x01:
                Advance((int)U32()); // string
                return;
            case 0x03:
                Advance(8); // token
                return;
            case 0x05:
                Advance(4); // float
                return;
            case 0x07:
                Advance(8); // float x2
                return;
            case 0x09:
            case 0x11:
                Advance(12); // float x3, int x3
                return;
            case 0x17:
                Advance(16); // float x4
                return;
            case 0x19:
                Advance(32); // float x8 (placement)
                return;
            case 0x25:
            case 0x27:
            case 0x2F:
            case 0x37:
                Advance(4);
                return;
            case 0x29:
            case 0x2B:
                Advance(2);
                return;
            case 0x31:
            case 0x33:
                Advance(8);
                return;
            case 0x35:
                Advance(1);
                return;
            case 0x39:
            case 0x3B:
            case 0x3D:
                SkipId();
                return;
        }

        // arrays: the scalar type + 1
        if (type % 2 == 0 && IsScalar(type - 1))
        {
            var n = U32();
            for (var i = 0; i < n; i++)
            {
                Skip(type - 1);
            }

            return;
        }

        throw new InvalidDataException($"BSII value type 0x{type:x} at {_p} is not known.");
    }

    /// <summary>
    /// Reads past a unit id, without making its text.
    /// </summary>
    public void SkipId()
    {
        var n = U8();
        Advance(n == 0xFF ? 8 : 8 * n);
    }

    /// <summary>
    /// Reads a unit id.
    /// </summary>
    /// <returns><c>_nameless.&lt;hex&gt;</c>, or its tokens joined by dots; empty for no unit.</returns>
    public string Id()
    {
        var n = U8();
        if (n == 0xFF)
        {
            return "_nameless." + U64().ToString("x", CultureInfo.InvariantCulture);
        }

        var parts = new string[n];
        for (var i = 0; i < n; i++)
        {
            parts[i] = Token(U64());
        }

        return string.Join(".", parts);
    }

    private void Advance(int n)
    {
        if (n < 0 || _p + n > data.Length)
        {
            throw new InvalidDataException("The BSII save is cut short.");
        }

        _p += n;
    }

    private float F32()
    {
        Advance(4);
        return BitConverter.ToSingle(data, _p - 4);
    }

    private byte U8()
    {
        Advance(1);
        return data[_p - 1];
    }

    private ushort U16()
    {
        Advance(2);
        return BitConverter.ToUInt16(data, _p - 2);
    }

    private int I32()
    {
        Advance(4);
        return BitConverter.ToInt32(data, _p - 4);
    }

    /// <summary>Reads a number of 32 bits, as the length of an array.</summary>
    /// <returns>The number.</returns>
    public uint U32()
    {
        Advance(4);
        return BitConverter.ToUInt32(data, _p - 4);
    }

    private ulong U64()
    {
        Advance(8);
        return BitConverter.ToUInt64(data, _p - 8);
    }

    /// <summary>Reads a text (type 0x01).</summary>
    /// <returns>The text.</returns>
    public string Str()
    {
        var n = (int)U32();
        Advance(n);
        return Encoding.UTF8.GetString(data, _p - n, n);
    }
}

/// <summary>
/// A structure of binary SII: what a kind of unit is called and which values it has.
/// </summary>
/// <param name="Name">The kind, for example <c>player_job</c>.</param>
/// <param name="Fields">The values' names and types, in the order they are written.</param>
internal sealed record BsiiStructure(
    string Name,
    IReadOnlyList<(string Name, uint Type)> Fields);
