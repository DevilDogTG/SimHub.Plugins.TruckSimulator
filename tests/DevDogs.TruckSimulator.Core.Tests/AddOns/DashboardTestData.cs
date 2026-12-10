using System.Diagnostics;
using System.Text;
using DevDogs.TruckSimulator.Core.AddOns;
using DevDogs.TruckSimulator.Core.Tests.Updates;
using Newtonsoft.Json.Linq;
using static DevDogs.TruckSimulator.Core.Tests.Updates.UpdateTestData;

namespace DevDogs.TruckSimulator.Core.Tests.AddOns;

/// <summary>Packages, channels and SimHub folders for the dashboard install tests.</summary>
internal static class DashboardTestData
{
    public static DashboardProduct Product => DashboardProduct.TruckerInformation;

    public const string Root = "Trucker Information/";

    public static Uri ChannelUrl => PackageChannel.Url("truckerinformation");

    public static string Url(string version) =>
        $"https://github.com/DevilDogTG/Packages.DevDogs.TruckSimulator/releases/download/truckerinformation-v{version}/Trucker.Information.v{version}.simhubdash";

    public static byte[] Metadata(string version) =>
        Encoding.UTF8.GetBytes(new JObject { ["Title"] = "Trucker Information", ["DashboardVersion"] = version }.ToString());

    /// <summary>A package as the dashboard repo builds it: the dashboard's folder with its files, fonts and scripts.</summary>
    public static byte[] Package(string version, params (string Name, byte[] Content)[] extra) =>
        Zip(
        [
            (Root, []),
            (Root + "Trucker Information.djson", Encoding.UTF8.GetBytes("djson " + version)),
            (Root + "Trucker Information.djson.metadata", Metadata(version)),
            (Root + "Trucker Information.djson.png", Encoding.UTF8.GetBytes("png")),
            (Root + "_SHFonts/Orbitron-Bold.ttf", Encoding.UTF8.GetBytes("font orbitron")),
            (Root + "_SHFonts/DS-DIGI.TTF", Encoding.UTF8.GetBytes("font digi")),
            (Root + "JavascriptExtensions/sample.js", Encoding.UTF8.GetBytes("js")),
            .. extra,
        ]);

    public static JObject DashEntry(string version, byte[]? package = null, string? url = null)
    {
        package ??= Package(version);
        return new JObject
        {
            ["version"] = version,
            ["tag"] = "truckerinformation-v" + version,
            ["url"] = url ?? Url(version),
            ["sha256"] = Sha256(package),
            ["size"] = package.Length,
            ["notes"] = $"https://github.com/DevilDogTG/Packages.DevDogs.TruckSimulator/releases/tag/truckerinformation-v{version}",
        };
    }

    public static string Channel(JObject? stable, JObject? beta = null) =>
        new JObject
        {
            ["schema"] = 1,
            ["product"] = "truckerinformation",
            ["stable"] = stable ?? (JToken)JValue.CreateNull(),
            ["beta"] = beta ?? (JToken)JValue.CreateNull(),
        }.ToString();

    /// <summary>A SimHub folder with an empty <c>DashTemplates</c>.</summary>
    public static TempFolder SimHub()
    {
        var folder = new TempFolder();
        Directory.CreateDirectory(Path.Combine(folder.Path, "DashTemplates"));
        return folder;
    }

    public static string Templates(TempFolder simHub) => Path.Combine(simHub.Path, "DashTemplates");

    public static string Fonts(TempFolder simHub) => Path.Combine(simHub.Path, "DashFonts");

    public static string Installed(TempFolder simHub) => Path.Combine(Templates(simHub), "Trucker Information");

    /// <summary>Puts an installed dashboard of a version into the SimHub folder, with a file the new package lacks.</summary>
    public static void Install(TempFolder simHub, string? version, string extraFile = "old-only.txt")
    {
        var folder = Installed(simHub);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "Trucker Information.djson"), "djson old");
        File.WriteAllText(Path.Combine(folder, extraFile), "old");
        if (version is not null)
        {
            File.WriteAllBytes(Path.Combine(folder, "Trucker Information.djson.metadata"), Metadata(version));
        }
    }

    /// <summary>Makes <paramref name="link"/> a junction to <paramref name="target"/> (no admin rights needed).</summary>
    public static void Junction(string link, string target)
    {
        using var process = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
        })!;
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException("mklink /J failed");
        }
    }
}
