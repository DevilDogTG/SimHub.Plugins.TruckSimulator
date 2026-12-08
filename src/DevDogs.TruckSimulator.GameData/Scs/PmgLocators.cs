using System;
using System.Collections.Generic;
using System.Text;

namespace DevDogs.TruckSimulator.GameData.Scs;

/// <summary>
/// A position in model space.
/// </summary>
/// <param name="X">X, in metres.</param>
/// <param name="Y">Y (up), in metres.</param>
/// <param name="Z">Z, in metres.</param>
public readonly record struct ModelPoint(
    float X,
    float Y,
    float Z);

/// <summary>
/// A rotation in model space, as a quaternion.
/// </summary>
/// <param name="W">W.</param>
/// <param name="X">X.</param>
/// <param name="Y">Y.</param>
/// <param name="Z">Z.</param>
public readonly record struct ModelRotation(
    float W,
    float X,
    float Y,
    float Z);

/// <summary>
/// A model locator (attachment point).
/// </summary>
/// <param name="Name">The locator name.</param>
/// <param name="Hookup">The hookup attached to it, for example <c>speedcam.20</c>, or <see langword="null"/>.</param>
/// <param name="Position">The position in model space.</param>
/// <param name="Rotation">The rotation in model space.</param>
public sealed record PmgLocator(
    string Name,
    string? Hookup,
    ModelPoint Position,
    ModelRotation Rotation);

/// <summary>
/// Reads the locators of a PMG 0x15 model file (the format of every base-game static model).
/// Layout ported from the DriveDogs Radar tools: header with counts at 4, offsets at 72; locators of
/// 44 bytes (<c>u64 name, 3 f32 position, f32 scale, 4 f32 rotation w,x,y,z, i32 hookup string offset</c>);
/// hookup names in a NUL-terminated string pool. The locators and the string pool come before the geometry, so the
/// start of the file is enough (<see cref="TryRead"/>).
/// </summary>
public static class PmgLocators
{
    private const int HeaderSize = 112;
    private const int LocatorCountAt = 20;
    private const int LocatorsOffsetAt = 72 + 2 * 4;
    private const int StringsOffsetAt = 72 + 4 * 4;
    private const int LocatorSize = 44;
    private const int PositionAt = 8;
    private const int RotationAt = 24;
    private const int HookupAt = 40;

    /// <summary>
    /// Whether bytes start like a PMG 0x15 file.
    /// </summary>
    /// <param name="pmg">The file content, or its start.</param>
    /// <returns><see langword="true"/> for a PMG 0x15 header.</returns>
    public static bool IsPmg15(byte[] pmg) =>
        pmg.Length >= HeaderSize && pmg[0] == 0x15 && pmg[1] == (byte)'g' && pmg[2] == (byte)'m' && pmg[3] == (byte)'P';

    /// <summary>
    /// Reads all locators.
    /// </summary>
    /// <param name="pmg">The file content.</param>
    /// <returns>The locators.</returns>
    /// <exception cref="InvalidOperationException">The data is not a PMG 0x15 file.</exception>
    public static IReadOnlyList<PmgLocator> Read(byte[] pmg)
    {
        if (!IsPmg15(pmg))
        {
            throw new InvalidOperationException("Not a PMG 0x15 file.");
        }

        var count = BitConverter.ToInt32(pmg, LocatorCountAt);
        var locators = BitConverter.ToInt32(pmg, LocatorsOffsetAt);
        var strings = BitConverter.ToInt32(pmg, StringsOffsetAt);
        var result = new List<PmgLocator>(count);

        for (var i = 0; i < count; i++)
        {
            var at = locators + i * LocatorSize;
            var name = ScsToken.Decode(BitConverter.ToUInt64(pmg, at));
            var hookupAt = BitConverter.ToInt32(pmg, at + HookupAt);
            result.Add(new PmgLocator(
                name,
                hookupAt < 0 ? null : ReadString(pmg, strings + hookupAt),
                new ModelPoint(Single(pmg, at + PositionAt), Single(pmg, at + PositionAt + 4), Single(pmg, at + PositionAt + 8)),
                new ModelRotation(Single(pmg, at + RotationAt), Single(pmg, at + RotationAt + 4), Single(pmg, at + RotationAt + 8), Single(pmg, at + RotationAt + 12))));
        }

        return result;
    }

    /// <summary>
    /// Reads all locators from the start of a file, when it holds them.
    /// </summary>
    /// <param name="start">The first bytes of the file (or all of it).</param>
    /// <returns>
    /// The locators, or <see langword="null"/> when the bytes are not a PMG 0x15 header or the locators or a hookup name
    /// reach past them: then read the whole file.
    /// </returns>
    public static IReadOnlyList<PmgLocator>? TryRead(byte[] start)
    {
        if (!IsPmg15(start))
        {
            return null;
        }

        var count = BitConverter.ToInt32(start, LocatorCountAt);
        var locators = BitConverter.ToInt32(start, LocatorsOffsetAt);
        var strings = BitConverter.ToInt32(start, StringsOffsetAt);
        if (count < 0 || locators < 0 || (long)locators + ((long)count * LocatorSize) > start.Length)
        {
            return null;
        }

        for (var i = 0; i < count; i++)
        {
            var hookupAt = BitConverter.ToInt32(start, locators + i * LocatorSize + HookupAt);
            if (hookupAt < 0)
            {
                continue;
            }

            var at = (long)strings + hookupAt;
            if (strings < 0 || at >= start.Length || Array.IndexOf(start, (byte)0, (int)at) < 0)
            {
                return null;
            }
        }

        return Read(start);
    }

    /// <summary>
    /// Reads a little-endian 32-bit float.
    /// </summary>
    /// <param name="data">The bytes.</param>
    /// <param name="offset">The offset of the value.</param>
    /// <returns>The value.</returns>
    private static float Single(
        byte[] data,
        int offset) => BitConverter.ToSingle(data, offset);

    /// <summary>
    /// Reads a NUL-terminated ASCII string.
    /// </summary>
    /// <param name="data">The bytes.</param>
    /// <param name="at">Where the string starts.</param>
    /// <returns>The string.</returns>
    private static string ReadString(
        byte[] data,
        int at)
    {
        var end = Array.IndexOf(data, (byte)0, at);
        return Encoding.ASCII.GetString(data, at, (end < 0 ? data.Length : end) - at);
    }
}
