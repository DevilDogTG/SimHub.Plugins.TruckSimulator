using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace DevDogs.TruckSimulator.Core.Steering;

/// <summary>
/// Writes the few CBOR (RFC 8949) items the PitHouse UDP control's packets use: maps, arrays, text and integers, in
/// the order they are written, so a packet's bytes are exactly the ones its caller lays out.
/// </summary>
internal sealed class CborWriter
{
    private readonly MemoryStream _buffer = new();

    /// <summary>Starts a map of <paramref name="count"/> key/value pairs; write each key, then its value.</summary>
    /// <param name="count">The number of pairs.</param>
    /// <returns>This writer.</returns>
    public CborWriter Map(int count)
    {
        Head(5, (ulong)count);
        return this;
    }

    /// <summary>Starts an array of <paramref name="count"/> items.</summary>
    /// <param name="count">The number of items.</param>
    /// <returns>This writer.</returns>
    public CborWriter Array(int count)
    {
        Head(4, (ulong)count);
        return this;
    }

    /// <summary>Writes a UTF-8 text string.</summary>
    /// <param name="value">The text.</param>
    /// <returns>This writer.</returns>
    public CborWriter Text(string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        Head(3, (ulong)bytes.Length);
        _buffer.Write(bytes, 0, bytes.Length);
        return this;
    }

    /// <summary>Writes an integer in its shortest form.</summary>
    /// <param name="value">The integer.</param>
    /// <returns>This writer.</returns>
    public CborWriter Int(long value)
    {
        if (value >= 0)
        {
            Head(0, (ulong)value);
        }
        else
        {
            Head(1, (ulong)(-1 - value));
        }

        return this;
    }

    /// <summary>Gets the bytes written so far.</summary>
    /// <returns>The encoded items.</returns>
    public byte[] ToArray() => _buffer.ToArray();

    private void Head(
        int major,
        ulong argument)
    {
        var type = (byte)(major << 5);
        if (argument < 24)
        {
            _buffer.WriteByte((byte)(type | (int)argument));
        }
        else if (argument <= byte.MaxValue)
        {
            _buffer.WriteByte((byte)(type | 24));
            _buffer.WriteByte((byte)argument);
        }
        else if (argument <= ushort.MaxValue)
        {
            _buffer.WriteByte((byte)(type | 25));
            WriteBigEndian(argument, 2);
        }
        else if (argument <= uint.MaxValue)
        {
            _buffer.WriteByte((byte)(type | 26));
            WriteBigEndian(argument, 4);
        }
        else
        {
            _buffer.WriteByte((byte)(type | 27));
            WriteBigEndian(argument, 8);
        }
    }

    private void WriteBigEndian(
        ulong value,
        int size)
    {
        for (var shift = (size - 1) * 8; shift >= 0; shift -= 8)
        {
            _buffer.WriteByte((byte)(value >> shift));
        }
    }
}

/// <summary>
/// Reads one CBOR (RFC 8949) item into plain values: a map becomes a <see cref="Dictionary{TKey,TValue}"/> keyed by
/// text, an array a <see cref="List{T}"/>, an integer a <see cref="long"/> (an unsigned one beyond it a
/// <see cref="ulong"/>), a float a <see cref="double"/>, a byte string a <see cref="byte"/> array; tags are skipped.
/// Indefinite lengths are read too. Anything malformed or truncated throws <see cref="FormatException"/>.
/// </summary>
internal static class CborReader
{
    private const int MaxDepth = 32;

    /// <summary>Reads the first item of <paramref name="data"/>.</summary>
    /// <param name="data">The buffer.</param>
    /// <param name="length">How many bytes of the buffer hold the item.</param>
    /// <returns>The item.</returns>
    /// <exception cref="FormatException">The data is not a well-formed item.</exception>
    public static object? Read(
        byte[] data,
        int length)
    {
        var position = 0;
        return ReadItem(data, Math.Min(length, data.Length), ref position, 0);
    }

    /// <summary>Reads the first item of <paramref name="data"/>.</summary>
    /// <param name="data">The item's bytes.</param>
    /// <returns>The item.</returns>
    /// <exception cref="FormatException">The data is not a well-formed item.</exception>
    public static object? Read(byte[] data) => Read(data, data.Length);

    private static object? ReadItem(
        byte[] data,
        int length,
        ref int position,
        int depth)
    {
        if (depth > MaxDepth)
        {
            throw new FormatException("CBOR nested too deep");
        }

        var initial = Next(data, length, ref position);
        var major = initial >> 5;
        var info = initial & 0x1f;

        if (major == 7)
        {
            return ReadSimple(data, length, ref position, info);
        }

        if (info == 31)
        {
            return ReadIndefinite(data, length, ref position, depth, major);
        }

        var argument = Argument(data, length, ref position, info);
        switch (major)
        {
            case 0:
                return argument <= long.MaxValue ? (long)argument : argument;
            case 1:
                if (argument > long.MaxValue)
                {
                    throw new FormatException("CBOR negative integer out of range");
                }

                return -1 - (long)argument;
            case 2:
                return Bytes(data, length, ref position, argument);
            case 3:
                return Encoding.UTF8.GetString(Bytes(data, length, ref position, argument));
            case 4:
            {
                var items = new List<object?>();
                for (ulong i = 0; i < argument; i++)
                {
                    items.Add(ReadItem(data, length, ref position, depth + 1));
                }

                return items;
            }

            case 5:
            {
                var map = new Dictionary<string, object?>(StringComparer.Ordinal);
                for (ulong i = 0; i < argument; i++)
                {
                    var key = KeyText(ReadItem(data, length, ref position, depth + 1));
                    map[key] = ReadItem(data, length, ref position, depth + 1);
                }

                return map;
            }

            default: // 6: a tag, which only says how to read the item that follows
                return ReadItem(data, length, ref position, depth + 1);
        }
    }

    private static object? ReadIndefinite(
        byte[] data,
        int length,
        ref int position,
        int depth,
        int major)
    {
        switch (major)
        {
            case 2:
            case 3:
            {
                var chunks = new MemoryStream();
                while (!AtBreak(data, length, ref position))
                {
                    var chunk = ReadItem(data, length, ref position, depth + 1);
                    var bytes = chunk switch
                    {
                        byte[] raw when major == 2 => raw,
                        string text when major == 3 => Encoding.UTF8.GetBytes(text),
                        _ => throw new FormatException("CBOR string chunk of the wrong type"),
                    };
                    chunks.Write(bytes, 0, bytes.Length);
                }

                return major == 2 ? chunks.ToArray() : Encoding.UTF8.GetString(chunks.ToArray());
            }

            case 4:
            {
                var items = new List<object?>();
                while (!AtBreak(data, length, ref position))
                {
                    items.Add(ReadItem(data, length, ref position, depth + 1));
                }

                return items;
            }

            case 5:
            {
                var map = new Dictionary<string, object?>(StringComparer.Ordinal);
                while (!AtBreak(data, length, ref position))
                {
                    var key = KeyText(ReadItem(data, length, ref position, depth + 1));
                    map[key] = ReadItem(data, length, ref position, depth + 1);
                }

                return map;
            }

            default:
                throw new FormatException($"CBOR major type {major} cannot have an indefinite length");
        }
    }

    private static bool AtBreak(
        byte[] data,
        int length,
        ref int position)
    {
        if (position >= length)
        {
            throw new FormatException("CBOR data ends inside an item");
        }

        if (data[position] != 0xff)
        {
            return false;
        }

        position++;
        return true;
    }

    private static object? ReadSimple(
        byte[] data,
        int length,
        ref int position,
        int info)
    {
        switch (info)
        {
            case 20:
                return false;
            case 21:
                return true;
            case 22:
            case 23:
                return null;
            case 24:
                Next(data, length, ref position);
                return null;
            case 25:
                return Half((ushort)Argument(data, length, ref position, 25));
            case 26:
            {
                var bits = (int)(uint)Argument(data, length, ref position, 26);
                return (double)BitConverter.ToSingle(BitConverter.GetBytes(bits), 0);
            }

            case 27:
                return BitConverter.Int64BitsToDouble((long)Argument(data, length, ref position, 27));
            default:
                if (info < 20)
                {
                    return null; // an unassigned simple value
                }

                throw new FormatException("CBOR break or reserved value out of place");
        }
    }

    private static ulong Argument(
        byte[] data,
        int length,
        ref int position,
        int info)
    {
        if (info < 24)
        {
            return (ulong)info;
        }

        var size = info switch
        {
            24 => 1,
            25 => 2,
            26 => 4,
            27 => 8,
            _ => throw new FormatException("CBOR reserved length"),
        };

        ulong value = 0;
        for (var i = 0; i < size; i++)
        {
            value = (value << 8) | Next(data, length, ref position);
        }

        return value;
    }

    private static byte[] Bytes(
        byte[] data,
        int length,
        ref int position,
        ulong count)
    {
        if (count > (ulong)(length - position))
        {
            throw new FormatException("CBOR data ends inside a string");
        }

        var bytes = new byte[count];
        System.Array.Copy(data, position, bytes, 0, (int)count);
        position += (int)count;
        return bytes;
    }

    private static byte Next(
        byte[] data,
        int length,
        ref int position)
    {
        if (position >= length)
        {
            throw new FormatException("CBOR data ends inside an item");
        }

        return data[position++];
    }

    private static string KeyText(object? key) => key switch
    {
        string text => text,
        null => "",
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => key.ToString() ?? "",
    };

    private static double Half(ushort bits)
    {
        var exponent = (bits >> 10) & 0x1f;
        var mantissa = bits & 0x3ff;
        double value = exponent switch
        {
            0 => mantissa * Math.Pow(2, -24),
            31 => mantissa == 0 ? double.PositiveInfinity : double.NaN,
            _ => (mantissa + 1024) * Math.Pow(2, exponent - 25),
        };
        return (bits & 0x8000) != 0 ? -value : value;
    }
}
