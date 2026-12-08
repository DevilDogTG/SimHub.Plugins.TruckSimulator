using System;
using System.IO;
using System.Text.RegularExpressions;

namespace DevDogs.TruckSimulator.Core.GameConfig;

/// <summary>
/// The game version in the game's <c>game.log.txt</c>, which starts over on each game run: the pack set it loaded
/// (<c>[ufs] Loaded pack set version 1.62.3.3 ...</c>, the version the radar data builder reads from <c>version.scs</c>),
/// or the init line (<c>Euro Truck Simulator 2 init ver.1.62.3.3s ...</c>). So it is the version of the last run,
/// which is the one the radar runs against.
/// </summary>
public static class GameLogVersion
{
    /// <summary>How many lines are read at most: both lines come within the first few hundred.</summary>
    internal const int MaxLines = 2000;

    private static readonly Regex PackSet = new(
        @"\[ufs\] Loaded pack set version (\d+(?:\.\d+){1,3})\b",
        RegexOptions.CultureInvariant);

    private static readonly Regex Init = new(
        @"(?:Euro Truck Simulator 2|American Truck Simulator) init ver\.(\d+(?:\.\d+){1,3})",
        RegexOptions.CultureInvariant);

    /// <summary>
    /// The game version a log line names.
    /// </summary>
    /// <param name="line">The line.</param>
    /// <returns>The version, for example <c>1.62.3.3</c>, or <see langword="null"/>.</returns>
    public static string? FromLine(string line)
    {
        var match = PackSet.Match(line);
        if (!match.Success)
        {
            match = Init.Match(line);
        }

        return match.Success ? match.Groups[1].Value : null;
    }

    /// <summary>
    /// Reads the game version from a game log, without blocking the game writing it.
    /// </summary>
    /// <param name="gameLog">The <c>game.log.txt</c> path.</param>
    /// <returns>The version, or <see langword="null"/> when the log is missing, unreadable or does not say.</returns>
    public static string? Read(string gameLog)
    {
        try
        {
            if (!File.Exists(gameLog))
            {
                return null;
            }

            using var stream = new FileStream(gameLog, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            for (var i = 0; i < MaxLines && reader.ReadLine() is { } line; i++)
            {
                if (FromLine(line) is { } version)
                {
                    return version;
                }
            }

            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
