using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using DevDogs.TruckSimulator.Core.Jobs;

namespace DevDogs.TruckSimulator.Core.Tests.Jobs;

/// <summary>
/// The save's <c>player_job</c>, ported with Navigation Dash's save reader tests (its <c>SaveFileTests</c>).
/// </summary>
public class SaveJobFileTests
{
    private static readonly byte[] Key =
    [
        0x2a, 0x5f, 0xcb, 0x17, 0x91, 0xd2, 0x2f, 0xb6, 0x02, 0x45, 0xb3, 0xd8, 0x36, 0x9e, 0xd0, 0xb2,
        0xc2, 0x73, 0x71, 0x56, 0x3f, 0xbf, 0x1f, 0x3c, 0x9e, 0xdf, 0x6b, 0x11, 0x82, 0x5a, 0x5d, 0x0a,
    ];

    /// <summary>The target of the ATS special transport Omak - Yakima (2026-12-16): Sunshine Crops' yard in Yakima.</summary>
    internal static readonly float[] YakimaTarget = [137.609375f, 46f, 124.73828125f, 7939908f, 0.46329594f, 0f, 0.8862037f, 0f];

    private static readonly float[] Unset = [0f, 1e20f, 0f, 8390656f, 1f, 0f, 0f, 0f];

    /// <summary>A token as the game packs it: base 38, the first character lowest.</summary>
    private static ulong Token(string s)
    {
        const string chars = "0123456789abcdefghijklmnopqrstuvwxyz_";
        ulong v = 0;
        for (var i = s.Length - 1; i >= 0; i--)
        {
            v = (v * 38) + (ulong)(chars.IndexOf(s[i]) + 1);
        }

        return v;
    }

    /// <summary>
    /// A BSII save: a <c>garage</c> structure (an id array, a status), a garage, then a <c>player_job</c> (fields in the
    /// game's order, types as the game writes them) and a garage after it; <paramref name="special"/> null: no special
    /// offer (a null id).
    /// </summary>
    internal static byte[] BsiiWithJob(
        string? special,
        float[] target,
        string cargo = "mystery_box",
        int plannedKm = 358,
        string sourceCompany = "")
    {
        var m = new MemoryStream();
        var w = new BinaryWriter(m);
        void Str(string s)
        {
            var b = Encoding.UTF8.GetBytes(s);
            w.Write((uint)b.Length);
            w.Write(b);
        }

        void Named(params string[] parts)
        {
            w.Write((byte)parts.Length);
            foreach (var p in parts)
            {
                w.Write(Token(p));
            }
        }

        w.Write(Encoding.ASCII.GetBytes("BSII"));
        w.Write(3u);
        w.Write(0u);
        w.Write((byte)1);
        w.Write(2u);
        Str("garage");
        w.Write(0x3Au);
        Str("vehicles");
        w.Write(0x25u);
        Str("status");
        w.Write(0u);
        w.Write(0u);
        w.Write((byte)1);
        w.Write(1u);
        Str("player_job");
        w.Write(0x39u);
        Str("company_trailer");
        w.Write(0x19u);
        Str("target_placement");
        w.Write(0x19u);
        Str("source_placement");
        w.Write(0x05u);
        Str("job_distance");
        w.Write(0x37u);
        Str("urgency_mode");
        w.Write(2u);
        w.Write(0u);
        Str("low");
        w.Write(1u);
        Str("high");
        w.Write(0x39u);
        Str("cargo");
        w.Write(0x39u);
        Str("source_company");
        w.Write(0x39u);
        Str("target_company");
        w.Write(0x2Bu);
        Str("planned_distance_km");
        w.Write(0x3Bu);
        Str("special");
        w.Write(0u);

        // a garage before the job
        w.Write(2u);
        Named("garage", "omak");
        w.Write(1u);
        w.Write((byte)0xFF);
        w.Write(7UL);
        w.Write(1);

        // the job
        w.Write(1u);
        w.Write((byte)0xFF);
        w.Write(0x1fbbf436608UL);
        w.Write((byte)0xFF);
        w.Write(0x201f8c8f4e8UL);
        foreach (var f in target)
        {
            w.Write(f);
        }

        foreach (var f in Unset)
        {
            w.Write(f);
        }

        w.Write(24f);
        w.Write(1u);
        Named("cargo", cargo);
        if (sourceCompany.Length == 0)
        {
            w.Write((byte)0);
        }
        else
        {
            Named(["company", "volatile", .. sourceCompany.Split('.')]);
        }

        w.Write((byte)0);
        w.Write((ushort)plannedKm);
        if (special is null)
        {
            w.Write((byte)0);
        }
        else
        {
            w.Write((byte)0xFF);
            w.Write(0x201d0012fe8UL);
        }

        // a garage after it
        w.Write(2u);
        Named("garage", "yakima");
        w.Write(0u);
        w.Write(0);
        w.Write(0u);
        w.Write((byte)0);
        return m.ToArray();
    }

    internal static byte[] Encrypt(byte[] plain)
    {
        var zlib = new MemoryStream();
        zlib.WriteByte(0x78);
        zlib.WriteByte(0x9C);
        using (var deflate = new DeflateStream(zlib, CompressionLevel.Optimal, leaveOpen: true))
        {
            deflate.Write(plain);
        }

        zlib.Write(new byte[4]); // Adler-32, not checked
        using var aes = Aes.Create();
        aes.Key = Key;
        aes.GenerateIV();
        var body = aes.EncryptCbc(zlib.ToArray(), aes.IV, PaddingMode.PKCS7);
        var save = new MemoryStream();
        save.Write(Encoding.ASCII.GetBytes("ScsC"));
        save.Write(new byte[32]); // HMAC
        save.Write(aes.IV);
        save.Write(BitConverter.GetBytes(plain.Length));
        save.Write(body);
        return save.ToArray();
    }

    [Fact]
    public void Read_EncryptedBinarySave_ThePlayerJobAndItsTarget()
    {
        var job = SaveJobFile.Read(Encrypt(BsiiWithJob("special", YakimaTarget)))!;

        job.Special.Should().BeTrue();
        job.Cargo.Should().Be("mystery_box");
        job.PlannedKm.Should().Be(358);
        job.TargetCompany.Should().BeEmpty();
        job.TargetX!.Value.Should().BeApproximately(-96118.39, 0.01);
        job.TargetZ!.Value.Should().BeApproximately(-56195.26, 0.01);
        job.SourceX.Should().BeNull("an unset placement has y 1e20");
        job.SourceCompany.Should().BeEmpty();
    }

    [Fact]
    public void Read_DecryptedSave_ReadToo()
    {
        SaveJobFile.Read(BsiiWithJob("special", YakimaTarget))!.Special.Should().BeTrue();
    }

    [Fact]
    public void Read_FreightJob_ItsSourceCompany()
    {
        var job = SaveJobFile.Read(BsiiWithJob(null, YakimaTarget, "wood", 100, "euroacres.magdeburg"))!;

        job.Special.Should().BeFalse();
        job.SourceCompany.Should().Be("company.volatile.euroacres.magdeburg");
    }

    [Fact]
    public void IsSpecialJob_SameCargoAndDistance()
    {
        var job = SaveJobFile.Read(BsiiWithJob("special", YakimaTarget))!;

        job.IsSpecialJob("mystery_box", 358).Should().BeTrue();
        job.IsSpecialJob("mystery_box", 357).Should().BeFalse();
        job.IsSpecialJob("tank", 358).Should().BeFalse();
        job.IsSpecialJob(null, 358).Should().BeFalse();
        SaveJobFile.Read(BsiiWithJob(null, YakimaTarget))!.IsSpecialJob("mystery_box", 358).Should().BeFalse();
    }

    [Fact]
    public void Read_TextSave_NoJob()
    {
        SaveJobFile.Read(Encrypt(Encoding.UTF8.GetBytes("SiiNunit\n{\n}\n"))).Should().BeNull();
    }

    [Fact]
    public void Position_DecodedFromItsBlocks()
    {
        var (x, z) = SaveJobFile.Position(YakimaTarget)!.Value;

        x.Should().BeApproximately(-96118.39, 0.01); // block -188 * 512 + 137.6
        z.Should().BeApproximately(-56195.26, 0.01); // block -110 * 512 + 124.7
        SaveJobFile.Position(Unset).Should().BeNull();
        SaveJobFile.Position([0f, 5f, 0f, 0x800 + 1 + ((0x800 - 1) << 12), 1f, 0f, 0f, 0f]).Should().Be((512.0, -512.0));
    }

    [Fact]
    public void Read_CutShort_InvalidData()
    {
        var save = Encrypt(BsiiWithJob("special", YakimaTarget));

        FluentActions.Invoking(() => SaveJobFile.Read(save[..^20])).Should().Throw<InvalidDataException>();
        FluentActions.Invoking(() => SaveJobFile.Read(BsiiWithJob("special", YakimaTarget)[..100])).Should().Throw<InvalidDataException>();
        FluentActions.Invoking(() => SaveJobFile.Read(Encoding.ASCII.GetBytes("hello"))).Should().Throw<InvalidDataException>();
    }
}
