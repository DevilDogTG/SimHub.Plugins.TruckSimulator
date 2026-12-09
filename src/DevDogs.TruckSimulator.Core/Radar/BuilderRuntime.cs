using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DevDogs.TruckSimulator.Core.Radar;

/// <summary>
/// The .NET runtime the radar data builder needs (docs/adr/ADR-0012): it is a framework-dependent .NET 10 x64 program
/// with <c>RollForward</c> Major, so any released x64 <c>Microsoft.NETCore.App</c> from 10 on runs it. Looked for in the
/// one folder the builder's app host uses (<see cref="HostRoot"/>): <c>DOTNET_ROOT_X64</c> or <c>DOTNET_ROOT</c> when
/// set, else the install location .NET registers, else Program Files (the 64-bit one: SimHub is a 32-bit process).
/// </summary>
public static class BuilderRuntime
{
    /// <summary>The lowest .NET major version that runs the builder.</summary>
    public const int MinimumMajor = 10;

    /// <summary>Where players get the runtime.</summary>
    public const string DownloadUrl = "https://dotnet.microsoft.com/download/dotnet/10.0";

    /// <summary>
    /// The one .NET folder the builder's app host uses, in its order: <c>DOTNET_ROOT_X64</c>, else <c>DOTNET_ROOT</c>,
    /// when set; else the install location .NET registers, when there is one; else the default folder. The host does
    /// not look further when the folder it picked has no runtime for the builder.
    /// </summary>
    /// <param name="dotnetRootX64">The <c>DOTNET_ROOT_X64</c> variable.</param>
    /// <param name="dotnetRoot">The <c>DOTNET_ROOT</c> variable.</param>
    /// <param name="registered">The registered install location.</param>
    /// <param name="defaultRoot">The default folder (<c>Program Files\dotnet</c>, the 64-bit one).</param>
    /// <returns>The folder.</returns>
    public static string? HostRoot(
        string? dotnetRootX64,
        string? dotnetRoot,
        string? registered,
        string? defaultRoot) =>
        new[] { dotnetRootX64, dotnetRoot, registered }.FirstOrDefault(root => !string.IsNullOrWhiteSpace(root)) ?? defaultRoot;

    /// <summary>
    /// The runtime the builder would run on, from all the .NET folders together.
    /// </summary>
    /// <param name="dotnetRoots">The .NET folders to look in (null, empty and missing ones are skipped).</param>
    /// <returns>The runtime version, or <see langword="null"/> when none runs the builder.</returns>
    public static Version? Find(IEnumerable<string?> dotnetRoots)
    {
        var names = new List<string>();
        foreach (var root in dotnetRoots)
        {
            if (string.IsNullOrWhiteSpace(root))
            {
                continue;
            }

            try
            {
                var shared = Path.Combine(root, "shared", "Microsoft.NETCore.App");
                if (Directory.Exists(shared))
                {
                    names.AddRange(Directory.GetDirectories(shared).Select(Path.GetFileName));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                // an unreadable folder counts as none
            }
        }

        return Pick(names);
    }

    /// <summary>
    /// The runtime folder the .NET host would pick for the builder: the lowest released major.minor from
    /// <see cref="MinimumMajor"/> on, its newest patch. Pre-releases (<c>11.0.0-preview.1</c>) are not counted: the host
    /// does not roll forward onto them from a released version.
    /// </summary>
    /// <param name="folderNames">The <c>shared\Microsoft.NETCore.App</c> folder names.</param>
    /// <returns>The version, or <see langword="null"/>.</returns>
    public static Version? Pick(IEnumerable<string?> folderNames)
    {
        var released = new List<Version>();
        foreach (var name in folderNames)
        {
            if (name is not null && name.IndexOf('-') < 0 && Version.TryParse(name, out var version) && version.Major >= MinimumMajor)
            {
                released.Add(version);
            }
        }

        if (released.Count == 0)
        {
            return null;
        }

        var lowest = released.OrderBy(v => v.Major).ThenBy(v => v.Minor).First();
        return released.Where(v => v.Major == lowest.Major && v.Minor == lowest.Minor).Max();
    }
}
