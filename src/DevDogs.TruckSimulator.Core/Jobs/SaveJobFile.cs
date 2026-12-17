using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace DevDogs.TruckSimulator.Core.Jobs;

/// <summary>
/// The player's job as a save keeps it (<c>player_job</c>). Telemetry names no company for a special transport, only
/// the cities; the save holds where the game sends it.
/// </summary>
/// <param name="Special">A special transport job (its <c>special</c> offer is set).</param>
/// <param name="Cargo">The cargo token without <c>cargo.</c> (<c>mystery_box</c>), as telemetry's cargo id.</param>
/// <param name="PlannedKm">The job's planned distance (km), as telemetry's.</param>
/// <param name="TargetCompany">The target company unit; empty for special transport.</param>
/// <param name="TargetX">The game X of where the job ends (<c>target_placement</c>), or <see langword="null"/>.</param>
/// <param name="TargetZ">The game Z of where the job ends, or <see langword="null"/>.</param>
/// <param name="SourceX">The game X of where the job starts (<c>source_placement</c>), or <see langword="null"/>.</param>
/// <param name="SourceZ">The game Z of where the job starts, or <see langword="null"/>.</param>
/// <param name="SourceCompany">The source company unit (<c>company.volatile.&lt;company&gt;.&lt;city&gt;</c>), or empty.</param>
public sealed record SaveJob(
    bool Special,
    string Cargo,
    int PlannedKm,
    string TargetCompany,
    double? TargetX,
    double? TargetZ,
    double? SourceX = null,
    double? SourceZ = null,
    string SourceCompany = "")
{
    /// <summary>
    /// Whether this is the special transport job telemetry reports (same cargo and planned distance): a save older
    /// than the job holds another job, or none.
    /// </summary>
    /// <param name="cargoId">Telemetry's cargo id.</param>
    /// <param name="plannedKm">Telemetry's planned distance.</param>
    /// <returns><see langword="true"/> when it is the same job.</returns>
    public bool IsSpecialJob(
        string? cargoId,
        double plannedKm) =>
        Special && !string.IsNullOrEmpty(cargoId)
        && string.Equals(Cargo, cargoId, StringComparison.Ordinal) && Math.Abs(PlannedKm - plannedKm) < 0.5;
}

/// <summary>
/// Reads the player's job from a game save (<c>game.sii</c>). A save is encrypted (<c>ScsC</c>: AES-256-CBC with the
/// game's fixed key, then zlib) and binary SII (<c>BSII</c>); a text save (<c>g_save_format 2</c>) is not read.
/// Read-only: nothing is ever written to a profile. Ported from Navigation Dash's <c>SaveFile</c> (its job part
/// only; docs/adr/ADR-0014).
/// </summary>
public static class SaveJobFile
{
    /// <summary>The fixed key of the game's save encryption.</summary>
    private static readonly byte[] Key =
    [
        0x2a, 0x5f, 0xcb, 0x17, 0x91, 0xd2, 0x2f, 0xb6, 0x02, 0x45, 0xb3, 0xd8, 0x36, 0x9e, 0xd0, 0xb2,
        0xc2, 0x73, 0x71, 0x56, 0x3f, 0xbf, 0x1f, 0x3c, 0x9e, 0xdf, 0x6b, 0x11, 0x82, 0x5a, 0x5d, 0x0a,
    ];

    /// <summary>
    /// Reads a save's job.
    /// </summary>
    /// <param name="path">The save's <c>game.sii</c>.</param>
    /// <returns>The job; <see langword="null"/> when the save has none or is a text save.</returns>
    /// <exception cref="InvalidDataException">The file is not a save, or is being written.</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public static SaveJob? Read(string path)
    {
        byte[] data;

        // The game may be writing the next save: read shared; a half-written file fails to decrypt (tried again later).
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var memory = new MemoryStream())
        {
            stream.CopyTo(memory);
            data = memory.ToArray();
        }

        return Read(data);
    }

    /// <inheritdoc cref="Read(string)"/>
    /// <param name="save">The save's bytes.</param>
    public static SaveJob? Read(byte[] save)
    {
        var plain = Decrypt(save ?? throw new ArgumentNullException(nameof(save)));
        if (StartsWith(plain, "BSII"))
        {
            return new BsiiReader(plain).PlayerJob();
        }

        return StartsWith(plain, "SiiNunit")
            ? null
            : throw new InvalidDataException("Not a game save (no ScsC, BSII or SiiNunit header).");
    }

    /// <summary>
    /// The game point (x, z) of a save's placement (BSII type 0x19: x, y, z, a block code, then the rotation), or
    /// <see langword="null"/> when it is unset (y 1e20). Positions are kept within a 512 m block: the code holds the
    /// blocks, x in its low 12 bits and z in the next 12, each biased by 0x800 (Navigation Dash, measured on an ATS
    /// special transport target, 2026-12-16).
    /// </summary>
    /// <param name="placement">The placement's eight floats.</param>
    /// <returns>The point, or <see langword="null"/>.</returns>
    public static (double X, double Z)? Position(IReadOnlyList<float> placement)
    {
        if (placement is null || placement.Count < 4 || placement[1] > 1e19f)
        {
            return null;
        }

        var code = (int)placement[3];
        var blockX = (code & 0xFFF) - 0x800;
        var blockZ = ((code >> 12) & 0xFFF) - 0x800;
        return ((blockX * 512.0) + placement[0], (blockZ * 512.0) + placement[2]);
    }

    /// <summary>
    /// A save's plain bytes (BSII or text): decrypted and inflated when it is <c>ScsC</c>, as it is otherwise.
    /// </summary>
    /// <param name="data">The file's bytes.</param>
    /// <returns>The plain bytes.</returns>
    /// <exception cref="InvalidDataException">The save is cut short or does not decrypt.</exception>
    public static byte[] Decrypt(byte[] data)
    {
        if (data is null)
        {
            throw new ArgumentNullException(nameof(data));
        }

        if (!StartsWith(data, "ScsC"))
        {
            return data;
        }

        // 4 magic, 32 HMAC (not checked), 16 IV, 4 plain size, then the AES-256-CBC (PKCS7) zlib stream.
        if (data.Length < 56 + 16)
        {
            throw new InvalidDataException("The save is cut short.");
        }

        var iv = new byte[16];
        Buffer.BlockCopy(data, 36, iv, 0, 16);
        var size = BitConverter.ToInt32(data, 52);
        byte[] inflated;
        try
        {
            using var aes = Aes.Create();
            aes.Key = Key;
            aes.IV = iv;
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.PKCS7;
            using var decryptor = aes.CreateDecryptor();
            var zlib = decryptor.TransformFinalBlock(data, 56, data.Length - 56);

            // zlib: a 2-byte header, then deflate (the trailing Adler-32 is not checked).
            using var deflate = new DeflateStream(new MemoryStream(zlib, 2, zlib.Length - 2), CompressionMode.Decompress);
            using var output = new MemoryStream(size > 0 ? size : 0);
            deflate.CopyTo(output);
            inflated = output.ToArray();
        }
        catch (CryptographicException ex)
        {
            throw new InvalidDataException("The save does not decrypt (still being written?).", ex);
        }

        return inflated.Length == size
            ? inflated
            : throw new InvalidDataException($"The save inflates to {inflated.Length} bytes, not {size}.");
    }

    /// <summary>
    /// Lists a save's <c>player_job</c> fields with their BSII types, for finding out what a save holds.
    /// </summary>
    /// <param name="save">The save's bytes.</param>
    /// <returns>The field names and types; empty when the save has no job or is a text save.</returns>
    internal static IReadOnlyList<(string Name, uint Type)> PlayerJobFields(byte[] save)
    {
        var plain = Decrypt(save);
        return StartsWith(plain, "BSII") ? new BsiiReader(plain).PlayerJobFields() : [];
    }

    private static bool StartsWith(
        byte[] data,
        string magic)
    {
        if (data.Length < magic.Length)
        {
            return false;
        }

        for (var i = 0; i < magic.Length; i++)
        {
            if (data[i] != magic[i])
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Binary SII: structure definitions (block type 0) and units (block type = a structure's id). Every value is
    /// read past by its type until the <c>player_job</c> unit.
    /// </summary>
    private sealed class BsiiReader(byte[] data)
    {
        private const string PlayerJobStructure = "player_job";

        private readonly Dictionary<uint, (string Name, List<(string Name, uint Type)> Fields)> _structures = [];
        private int _p;

        /// <summary>The save's <c>player_job</c> unit, or <see langword="null"/> when it has none.</summary>
        public SaveJob? PlayerJob() => Walk() is { } fields ? Job(fields) : null;

        /// <summary>The <c>player_job</c> structure's fields, or none.</summary>
        public IReadOnlyList<(string Name, uint Type)> PlayerJobFields() => Walk() ?? [];

        /// <summary>
        /// Walks the blocks to the <c>player_job</c> unit and stops at its first value.
        /// </summary>
        /// <returns>Its structure's fields, or <see langword="null"/> when the save has no such unit.</returns>
        private List<(string Name, uint Type)>? Walk()
        {
            _p = 8; // "BSII", version
            while (_p < data.Length)
            {
                var block = U32();
                if (block == 0)
                {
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

                    _structures[id] = (name, fields);
                    continue;
                }

                if (!_structures.TryGetValue(block, out var structure))
                {
                    throw new InvalidDataException($"BSII unit of unknown structure {block} at {_p - 4}.");
                }

                Id();
                if (structure.Name == PlayerJobStructure)
                {
                    return structure.Fields;
                }

                foreach (var (_, type) in structure.Fields)
                {
                    Skip(type);
                }
            }

            return null;
        }

        /// <summary>A <c>player_job</c> unit's values that tell the job and where it starts and goes.</summary>
        private SaveJob Job(List<(string Name, uint Type)> fields)
        {
            string special = "", cargo = "", company = "", sourceCompany = "";
            long km = 0;
            (double X, double Z)? target = null;
            (double X, double Z)? source = null;
            foreach (var (name, type) in fields)
            {
                switch (name)
                {
                    case "special" when IsId(type):
                        special = Id();
                        break;
                    case "cargo" when IsId(type):
                        cargo = Id();
                        break;
                    case "target_company" when IsId(type):
                        company = Id();
                        break;
                    case "source_company" when IsId(type):
                        sourceCompany = Id();
                        break;
                    case "planned_distance_km":
                        km = Number(type);
                        break;
                    case "target_placement" when type == 0x19:
                        target = Position(Placement());
                        break;
                    case "source_placement" when type == 0x19:
                        source = Position(Placement());
                        break;
                    default:
                        Skip(type);
                        break;
                }
            }

            const string prefix = "cargo.";
            return new SaveJob(
                special.Length > 0 && special != "null",
                cargo.StartsWith(prefix, StringComparison.Ordinal) ? cargo.Substring(prefix.Length) : cargo,
                (int)km,
                company,
                target?.X,
                target?.Z,
                source?.X,
                source?.Z,
                sourceCompany);
        }

        private float[] Placement()
        {
            var placement = new float[8];
            for (var i = 0; i < 8; i++)
            {
                placement[i] = F32();
            }

            return placement;
        }

        private static bool IsId(uint type) => type is 0x39 or 0x3B or 0x3D;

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

        private long Number(uint type) => type switch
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

        private void Skip(uint type)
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
                    Id(); // unit ids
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

        /// <summary>A unit id: <c>_nameless.&lt;hex&gt;</c>, or its tokens joined by dots.</summary>
        private string Id()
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

        private uint U32()
        {
            Advance(4);
            return BitConverter.ToUInt32(data, _p - 4);
        }

        private ulong U64()
        {
            Advance(8);
            return BitConverter.ToUInt64(data, _p - 8);
        }

        private string Str()
        {
            var n = (int)U32();
            Advance(n);
            return Encoding.UTF8.GetString(data, _p - n, n);
        }
    }
}
