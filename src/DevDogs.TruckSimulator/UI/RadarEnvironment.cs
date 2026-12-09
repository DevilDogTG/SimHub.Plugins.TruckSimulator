using System;
using System.Collections.Generic;
using System.IO;
using System.Security;
using DevDogs.TruckSimulator.Core;
using DevDogs.TruckSimulator.Core.GameConfig;
using DevDogs.TruckSimulator.Core.Radar;
using DevDogs.TruckSimulator.Core.Telemetry;
using Microsoft.Win32;

namespace DevDogs.TruckSimulator.UI;

/// <summary>
/// What the Radar data card needs to know about this PC (docs/adr/ADR-0012): where each game is installed, the game
/// version it last ran, and whether the .NET runtime the radar data builder needs is installed.
/// </summary>
internal static class RadarEnvironment
{
    /// <summary>
    /// The game's folder: the one picked on the page when it is still a game folder, else the one Steam has.
    /// </summary>
    /// <param name="settings">The settings, with the picked folders.</param>
    /// <param name="game">The game.</param>
    /// <returns>The folder, or <see langword="null"/> when the game was not found.</returns>
    public static string? GameFolder(
        PluginSettings settings,
        TruckGame game)
    {
        var picked = game == TruckGame.Ets2 ? settings.Ets2GameFolder : settings.AtsGameFolder;
        return picked.Length > 0 && SteamGames.IsGameFolder(picked, game) ? picked : SteamGames.FindGame(SteamRoot(), game);
    }

    /// <summary>
    /// The game version the game last ran, from its <c>game.log.txt</c>.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <returns>The version, or <see langword="null"/> when unknown.</returns>
    public static string? GameVersion(TruckGame game) =>
        GameFolders.For(game, Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), null) is { } folders
            ? GameLogVersion.Read(folders.GameLog)
            : null;

    /// <summary>
    /// The .NET runtime the builder would run on.
    /// </summary>
    /// <returns>Its version, or <see langword="null"/> when it must be installed.</returns>
    public static Version? Runtime() => BuilderRuntime.Find([DotnetRoot()]);

    /// <summary>
    /// The Steam folder from the registry.
    /// </summary>
    /// <returns>The folder, or <see langword="null"/> when Steam is not installed.</returns>
    private static string? SteamRoot()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            return key?.GetValue("SteamPath") is string path && path.Length > 0
                ? Path.GetFullPath(path.Replace('/', Path.DirectorySeparatorChar))
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// The folder the builder's app host takes an x64 .NET from (<see cref="BuilderRuntime.HostRoot"/>):
    /// <c>DOTNET_ROOT_X64</c> or <c>DOTNET_ROOT</c> (the builder inherits SimHub's environment), else the install
    /// location .NET registers (in the 32-bit registry view, as the host reads it), else the 64-bit Program Files
    /// (<c>ProgramW6432</c>: SimHub is a 32-bit process, where Program Files is the x86 one).
    /// </summary>
    /// <returns>The folder.</returns>
    private static string? DotnetRoot()
    {
        var programFiles = Environment.GetEnvironmentVariable("ProgramW6432");
        if (string.IsNullOrEmpty(programFiles))
        {
            programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        }

        return BuilderRuntime.HostRoot(
            Environment.GetEnvironmentVariable("DOTNET_ROOT_X64"),
            Environment.GetEnvironmentVariable("DOTNET_ROOT"),
            Registered(),
            Path.Combine(programFiles, "dotnet"));
    }

    /// <summary>
    /// The x64 .NET install location the installer registers.
    /// </summary>
    /// <returns>The folder, or <see langword="null"/>.</returns>
    private static string? Registered()
    {
        try
        {
            using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
            using var key = machine.OpenSubKey(@"SOFTWARE\dotnet\Setup\InstalledVersions\x64");
            return key?.GetValue("InstallLocation") as string;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            return null;
        }
    }
}
