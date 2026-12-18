using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json;

namespace DevDogs.TruckSimulator.Core.Companies;

/// <summary>
/// What one mod changes about the game's companies (docs/adr/ADR-0015): the companies it renames or adds and the
/// logos it brings, built from the mod over the game alone. Stored as <c>company-set.json</c> beside <c>logos.bin</c>
/// (<see cref="CompanyLogos"/>) in the store's <c>&lt;game&gt;\&lt;package&gt;</c> folder.
/// </summary>
public sealed class CompanySet
{
    /// <summary>The format this plugin writes; an older one is built again.</summary>
    public const int CurrentFormat = 1;

    /// <summary>Gets or sets the format.</summary>
    [JsonProperty("format")]
    public int Format { get; set; } = CurrentFormat;

    /// <summary>Gets or sets the game: <c>ets2</c> or <c>ats</c>.</summary>
    [JsonProperty("game")]
    public string Game { get; set; } = "";

    /// <summary>Gets or sets the game's version the set was built against (<c>1.62.4.2</c>), or <see langword="null"/>.</summary>
    [JsonProperty("gameVersion")]
    public string? GameVersion { get; set; }

    /// <summary>Gets or sets when it was built (<c>yyyy-MM-ddTHH:mm:ssZ</c>).</summary>
    [JsonProperty("builtAt")]
    public string BuiltAt { get; set; } = "";

    /// <summary>Gets or sets what built it (<c>DevDogs.TruckSimulator 1.16.0</c>).</summary>
    [JsonProperty("builtWith")]
    public string? BuiltWith { get; set; }

    /// <summary>Gets or sets the mod.</summary>
    [JsonProperty("mod")]
    public CompanySetMod Mod { get; set; } = new();

    /// <summary>Gets or sets the companies the mod changes, by token.</summary>
    [JsonProperty("companies")]
    public List<CompanySetCompany> Companies { get; set; } = [];

    /// <summary>
    /// Reads a set.
    /// </summary>
    /// <param name="json">The <c>company-set.json</c> text.</param>
    /// <returns>The set.</returns>
    /// <exception cref="InvalidDataException">The text is not a set.</exception>
    public static CompanySet Parse(string json)
    {
        try
        {
            var set = JsonConvert.DeserializeObject<CompanySet>(json, Settings) ?? throw new InvalidDataException("Empty company set.");
            set.Companies ??= [];
            set.Mod ??= new();
            return set;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"Not a company set: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// The set as <c>company-set.json</c> text.
    /// </summary>
    /// <returns>The text.</returns>
    public string ToJson() => JsonConvert.SerializeObject(this, Formatting.Indented, Settings);

    private static readonly JsonSerializerSettings Settings = new()
    {
        DateParseHandling = DateParseHandling.None,
        NullValueHandling = NullValueHandling.Ignore,
    };
}

/// <summary>
/// The mod a set was built from.
/// </summary>
public sealed class CompanySetMod
{
    /// <summary>Gets or sets the package, as <c>profile.sii</c> names it (a local mod's file name without extension, or
    /// <c>mod_workshop_package.&lt;id as 16 hex digits&gt;</c>).</summary>
    [JsonProperty("package")]
    public string Package { get; set; } = "";

    /// <summary>Gets or sets the name the game shows (the manifest's, else the profile's).</summary>
    [JsonProperty("displayName")]
    public string? DisplayName { get; set; }

    /// <summary>Gets or sets the manifest's <c>package_version</c>.</summary>
    [JsonProperty("version")]
    public string? Version { get; set; }

    /// <summary>Gets or sets the manifest's author.</summary>
    [JsonProperty("author")]
    public string? Author { get; set; }

    /// <summary>Gets or sets the Workshop item's id, or <see langword="null"/> for a local mod.</summary>
    [JsonProperty("workshopId")]
    public string? WorkshopId { get; set; }

    /// <summary>Gets or sets the file or folder it was read from.</summary>
    [JsonProperty("path")]
    public string Path { get; set; } = "";

    /// <summary>Gets or sets the file's size and time when it was read (<see cref="CompanyFiles.Stamp"/>): a change means
    /// the set is built again.</summary>
    [JsonProperty("fileStamp")]
    public string FileStamp { get; set; } = "";
}

/// <summary>
/// A company a mod changes.
/// </summary>
public sealed class CompanySetCompany
{
    /// <summary>Gets or sets the company's token (<c>tree_et</c>).</summary>
    [JsonProperty("token")]
    public string Token { get; set; } = "";

    /// <summary>Gets or sets the name the mod gives it (its own file defines it, maybe with the game's name), or
    /// <see langword="null"/> when the mod only brings its logo.</summary>
    [JsonProperty("name")]
    public string? Name { get; set; }

    /// <summary>Gets or sets a value indicating whether the name differs from the game's (or the game has no such
    /// company).</summary>
    [JsonProperty("renamed")]
    public bool Renamed { get; set; }

    /// <summary>Gets or sets a value indicating whether the game itself has no such company (the mod adds it).</summary>
    [JsonProperty("added")]
    public bool Added { get; set; }

    /// <summary>Gets or sets a value indicating whether the mod brings its logo (in <c>logos.bin</c>).</summary>
    [JsonProperty("logo")]
    public bool Logo { get; set; }
}

/// <summary>
/// <c>logos.bin</c>: a set's logos as PNG files by company token. Layout: <c>"DDCL"</c>, version u32 = 1, count u32,
/// then per logo the token's UTF-8 length u16, the token, the PNG's length u32 and the PNG.
/// </summary>
public static class CompanyLogos
{
    private const string Magic = "DDCL";

    /// <summary>
    /// Writes logos.
    /// </summary>
    /// <param name="logos">PNG by token.</param>
    /// <returns>The file's bytes.</returns>
    public static byte[] Write(IReadOnlyDictionary<string, byte[]> logos)
    {
        if (logos is null)
        {
            throw new ArgumentNullException(nameof(logos));
        }

        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(Encoding.ASCII.GetBytes(Magic));
            writer.Write(1u);
            writer.Write((uint)logos.Count);
            foreach (var logo in logos)
            {
                var token = Encoding.UTF8.GetBytes(logo.Key);
                writer.Write((ushort)token.Length);
                writer.Write(token);
                writer.Write((uint)logo.Value.Length);
                writer.Write(logo.Value);
            }
        }

        return stream.ToArray();
    }

    /// <summary>
    /// Reads logos.
    /// </summary>
    /// <param name="bytes">The file's bytes.</param>
    /// <returns>PNG by token.</returns>
    /// <exception cref="InvalidDataException">The bytes are not a logos file, or are cut short.</exception>
    public static Dictionary<string, byte[]> Read(byte[] bytes)
    {
        if (bytes is null)
        {
            throw new ArgumentNullException(nameof(bytes));
        }

        try
        {
            using var reader = new BinaryReader(new MemoryStream(bytes), Encoding.UTF8);
            if (Encoding.ASCII.GetString(reader.ReadBytes(4)) != Magic || reader.ReadUInt32() != 1)
            {
                throw new InvalidDataException("Not a company logos file.");
            }

            var count = reader.ReadUInt32();
            var logos = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            for (var i = 0; i < count; i++)
            {
                var token = Encoding.UTF8.GetString(Exactly(reader, reader.ReadUInt16()));
                logos[token] = Exactly(reader, reader.ReadUInt32());
            }

            return logos;
        }
        catch (EndOfStreamException ex)
        {
            throw new InvalidDataException("Company logos file cut short.", ex);
        }
    }

    private static byte[] Exactly(
        BinaryReader reader,
        long count)
    {
        // A length past the file's end is damage, not a request for that many bytes.
        if (count > reader.BaseStream.Length - reader.BaseStream.Position)
        {
            throw new EndOfStreamException();
        }

        return reader.ReadBytes((int)count);
    }
}
