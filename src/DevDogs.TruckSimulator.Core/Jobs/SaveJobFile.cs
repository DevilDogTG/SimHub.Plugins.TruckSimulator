using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using DevDogs.TruckSimulator.Core.GameFiles;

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
    private const int LargestSave = 256 * 1024 * 1024;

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
        // The game may be writing the next save: read shared; a half-written file fails to decrypt (tried again later).
        return Read(SharedFile.ReadAllBytes(path));
    }

    /// <inheritdoc cref="Read(string)"/>
    /// <param name="save">The save's bytes.</param>
    public static SaveJob? Read(byte[] save)
    {
        var plain = Decrypt(save ?? throw new ArgumentNullException(nameof(save)));
        if (StartsWith(plain, "BSII"))
        {
            var reader = new BsiiReader(plain);
            return PlayerJob(reader) is { } job ? Job(reader, job.Fields) : null;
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
        if (size is < 0 or > LargestSave)
        {
            throw new InvalidDataException($"The save says it inflates to {size} bytes.");
        }

        // Straight into its own size: a save is some 7 MB, and SimHub is a 32-bit process.
        var inflated = new byte[size];
        var length = 0;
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
            for (var read = -1; read != 0 && length < size; length += read)
            {
                read = deflate.Read(inflated, length, size - length);
            }

            length += deflate.ReadByte() >= 0 ? 1 : 0;
        }
        catch (CryptographicException ex)
        {
            throw new InvalidDataException("The save does not decrypt (still being written?).", ex);
        }

        return length == size
            ? inflated
            : throw new InvalidDataException($"The save inflates to {(length < size ? length + " bytes" : "more")}, not {size}.");
    }

    /// <summary>
    /// Lists a save's <c>player_job</c> fields with their BSII types, for finding out what a save holds.
    /// </summary>
    /// <param name="save">The save's bytes.</param>
    /// <returns>The field names and types; empty when the save has no job or is a text save.</returns>
    internal static IReadOnlyList<(string Name, uint Type)> PlayerJobFields(byte[] save)
    {
        var plain = Decrypt(save);
        return StartsWith(plain, "BSII") && PlayerJob(new BsiiReader(plain)) is { } job ? job.Fields : [];
    }

    /// <summary>
    /// Whether a file begins with these letters.
    /// </summary>
    /// <param name="data">The file's bytes.</param>
    /// <param name="magic">The letters.</param>
    /// <returns><see langword="true"/> when it does.</returns>
    internal static bool StartsWith(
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
    /// Reads up to the first value of the <c>player_job</c> unit.
    /// </summary>
    /// <param name="save">The save.</param>
    /// <returns>Its structure, or <see langword="null"/> when the save has no such unit.</returns>
    private static BsiiStructure? PlayerJob(BsiiReader save)
    {
        while (save.Next() is { } structure)
        {
            save.SkipId();
            if (structure.Name == "player_job")
            {
                return structure;
            }

            save.SkipValues(structure);
        }

        return null;
    }

    /// <summary>A <c>player_job</c> unit's values that tell the job and where it starts and goes.</summary>
    private static SaveJob Job(
        BsiiReader save,
        IReadOnlyList<(string Name, uint Type)> fields)
    {
        string special = "", cargo = "", company = "", sourceCompany = "";
        long km = 0;
        (double X, double Z)? target = null;
        (double X, double Z)? source = null;
        foreach (var (name, type) in fields)
        {
            switch (name)
            {
                case "special" when BsiiReader.IsId(type):
                    special = save.Id();
                    break;
                case "cargo" when BsiiReader.IsId(type):
                    cargo = save.Id();
                    break;
                case "target_company" when BsiiReader.IsId(type):
                    company = save.Id();
                    break;
                case "source_company" when BsiiReader.IsId(type):
                    sourceCompany = save.Id();
                    break;
                case "planned_distance_km":
                    km = save.Number(type);
                    break;
                case "target_placement" when type == 0x19:
                    target = Position(save.Placement());
                    break;
                case "source_placement" when type == 0x19:
                    source = Position(save.Placement());
                    break;
                default:
                    save.Skip(type);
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
}
