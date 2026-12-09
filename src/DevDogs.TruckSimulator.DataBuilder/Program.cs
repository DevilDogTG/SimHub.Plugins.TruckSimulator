using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Text;

namespace DevDogs.TruckSimulator.DataBuilder;

/// <summary>
/// The radar data builder's command line (docs/adr/ADR-0012).
/// </summary>
internal static class Program
{
    private const string UsageText = """
        usage: DevDogs.TruckSimulator.DataBuilder radar --game-folder <ETS2 or ATS folder> [--out <store folder>]
          Builds the radar's speed camera list from the installed game (base game and DLC) into
          <store folder>\<ets2|ats>\ (default store: %LOCALAPPDATA%\DevDogs\TruckSimulator\radar).
          Output: "game <id> <version> <n> archives", "progress <0..1> <text>" lines, "done <n> cameras, <m> traps".
        exit codes: 0 done, 1 failed, 2 usage, 3 another build of that game is running.
        """;

    /// <summary>
    /// Runs the builder.
    /// </summary>
    /// <param name="args">The command line.</param>
    /// <returns>The exit code (see <see cref="RadarBuild"/>).</returns>
    public static int Main(string[] args)
    {
        // The plugin reads the output as UTF-8; without this a redirected console writes the OEM code page, and a game
        // folder or user name outside it comes out garbled.
        Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        try
        {
            var version = Version();
            Console.WriteLine($"DevDogs.TruckSimulator.DataBuilder {version}");
            var options = Options(args);
            if (options is null || !options.TryGetValue("game-folder", out var gameFolder) || gameFolder.Length == 0)
            {
                Console.Error.WriteLine(UsageText);
                return RadarBuild.Usage;
            }

            LowerPriority();
            var store = new RadarStore(options.TryGetValue("out", out var root) && root.Length > 0 ? root : RadarStore.DefaultRoot);
            return RadarBuild.Run(gameFolder, store, Console.Out, Console.Error, version, () => DateTime.UtcNow);
        }
        catch (Exception ex)
        {
            // The process's last stop: one error line the plugin can show, not .NET's stack trace.
            Console.Error.WriteLine($"error: {ex.Message}");
            return RadarBuild.Failed;
        }
    }

    /// <summary>
    /// Parses <c>radar --name value ...</c>.
    /// </summary>
    /// <param name="args">The command line.</param>
    /// <returns>The options by name, or <see langword="null"/> when the command line is not <c>radar</c> with known options.</returns>
    internal static Dictionary<string, string>? Options(IReadOnlyList<string> args)
    {
        if (args.Count == 0 || args[0] != "radar")
        {
            return null;
        }

        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 1; i < args.Count; i += 2)
        {
            if (args[i] is not ("--game-folder" or "--out") || i + 1 >= args.Count)
            {
                return null;
            }

            options[args[i].Substring(2)] = args[i + 1];
        }

        return options;
    }

    /// <summary>
    /// This builder's version: the product version with its commit.
    /// </summary>
    /// <returns>The version.</returns>
    private static string Version() =>
        typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";

    /// <summary>
    /// Runs below normal priority, so a build never takes CPU time from the game or SimHub.
    /// </summary>
    private static void LowerPriority()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            using var self = Process.GetCurrentProcess();
            self.PriorityClass = ProcessPriorityClass.BelowNormal;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
        {
            // Normal priority then; the plugin also starts it below normal.
        }
    }
}
