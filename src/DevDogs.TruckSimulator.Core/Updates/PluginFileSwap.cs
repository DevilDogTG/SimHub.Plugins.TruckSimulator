using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace DevDogs.TruckSimulator.Core.Updates;

/// <summary>
/// Puts new plugin files in place while SimHub runs (docs/adr/ADR-0009). Windows does not let a loaded DLL be
/// overwritten or deleted, but does let it be renamed: the current files become <c>&lt;name&gt;.&lt;stamp&gt;.update-old</c>
/// and the new ones take their names. SimHub keeps running the old code until it restarts. The renamed files never end
/// in <c>.dll</c>, so SimHub does not load them; <see cref="RemoveLeftovers"/> deletes them after the restart.
/// </summary>
public static class PluginFileSwap
{
    /// <summary>The ending of a replaced file, kept until it is no longer loaded.</summary>
    public const string OldSuffix = ".update-old";

    /// <summary>The ending of a new file while the update writes it.</summary>
    public const string NewSuffix = ".update-new";

    private static readonly Regex Leftover = new(
        "^(?<name>.+)\\.\\d+\\.update-(old|new)$",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>
    /// Replaces the plugin's files in a folder. Either every file is replaced or, when anything fails, the folder is put
    /// back as it was.
    /// </summary>
    /// <param name="folder">The folder that holds the plugin DLL (SimHub's folder).</param>
    /// <param name="files">The new files.</param>
    /// <param name="stamp">A number that makes this update's temporary names unique, for example the time in ticks.</param>
    /// <exception cref="UpdateException">The files could not be replaced; the folder is as it was, unless the message says otherwise.</exception>
    public static void Install(string folder, IReadOnlyList<PackageFile> files, long stamp)
    {
        if (!File.Exists(Path.Combine(folder, UpdatePackage.PluginDll)))
        {
            throw new UpdateException($"the plugin's files are not in {folder}");
        }

        var tag = "." + stamp.ToString(CultureInfo.InvariantCulture);
        var steps = files
            .Select(f => new Step(f, Path.Combine(folder, f.Name), Path.Combine(folder, f.Name + tag + NewSuffix), Path.Combine(folder, f.Name + tag + OldSuffix)))
            .ToList();

        try
        {
            // Write everything first: a full disk or a folder without write access fails before any file is touched.
            foreach (var step in steps)
            {
                File.WriteAllBytes(step.NewPath, step.File.Content);
                step.Written = true;
            }

            foreach (var step in steps)
            {
                if (File.Exists(step.Target))
                {
                    File.Move(step.Target, step.OldPath);
                    step.MovedAway = true;
                }

                File.Move(step.NewPath, step.Target);
                step.Placed = true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            var problems = RollBack(steps);
            throw new UpdateException(
                problems.Count == 0
                    ? $"could not write to {folder} ({ex.Message})"
                    : $"could not write to {folder} ({ex.Message}), and could not undo it: {string.Join("; ", problems)}. Install the release by hand.",
                ex);
        }
    }

    /// <summary>
    /// Deletes what earlier updates left in a folder: <c>&lt;plugin file&gt;.&lt;stamp&gt;.update-old</c> and
    /// <c>.update-new</c>. A file SimHub still has loaded (an update installed but SimHub not yet restarted) cannot be
    /// deleted and stays for the next start.
    /// </summary>
    /// <param name="folder">The folder that holds the plugin DLL.</param>
    /// <returns>How many files were deleted.</returns>
    public static int RemoveLeftovers(string folder)
    {
        var removed = 0;
        foreach (var path in Directory.EnumerateFiles(folder, "DevDogs.TruckSimulator*.update-*"))
        {
            var match = Leftover.Match(Path.GetFileName(path));
            if (!match.Success || !UpdatePackage.AllowedFiles.Contains(match.Groups["name"].Value, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                File.Delete(path);
                removed++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Still loaded: SimHub has not restarted since the update.
            }
        }

        return removed;
    }

    /// <summary>Undoes the steps done so far, newest first; returns what could not be undone.</summary>
    private static List<string> RollBack(List<Step> steps)
    {
        var problems = new List<string>();
        foreach (var step in Enumerable.Reverse(steps))
        {
            try
            {
                if (step.Placed)
                {
                    File.Delete(step.Target);
                }

                if (step.MovedAway)
                {
                    File.Move(step.OldPath, step.Target);
                }

                if (step.Written && File.Exists(step.NewPath))
                {
                    File.Delete(step.NewPath);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                problems.Add($"{step.File.Name}: {ex.Message}");
            }
        }

        return problems;
    }

    /// <summary>One file of an update and how far it got.</summary>
    private sealed class Step(PackageFile file, string target, string newPath, string oldPath)
    {
        public PackageFile File { get; } = file;

        public string Target { get; } = target;

        public string NewPath { get; } = newPath;

        public string OldPath { get; } = oldPath;

        public bool Written { get; set; }

        public bool MovedAway { get; set; }

        public bool Placed { get; set; }
    }
}
