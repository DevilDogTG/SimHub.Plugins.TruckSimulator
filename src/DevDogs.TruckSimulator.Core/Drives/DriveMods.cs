using System;
using System.Collections.Generic;
using System.Linq;

namespace DevDogs.TruckSimulator.Core.Drives;

/// <summary>
/// A mod of a drive as the page shows it.
/// </summary>
/// <param name="Name">The mod's name, or its file's when it has none.</param>
/// <param name="Version">Its version; empty when it is not known.</param>
/// <param name="Change">What is different from the drive before, for example <c>was 1.2</c>; <see langword="null"/> when nothing is.</param>
public sealed record DriveModRow(
    string Name,
    string Version,
    string? Change);

/// <summary>
/// The mods of a drive against those of the truck's drive before it (docs/adr/ADR-0018): which mod changed between two drives
/// is what a player who tunes one looks for.
/// </summary>
/// <param name="Rows">The mods, the last loaded, which wins over the others, first; empty when they are not known.</param>
/// <param name="Summary">What changed and since when, or why that cannot be said.</param>
public sealed record DriveMods(
    IReadOnlyList<DriveModRow> Rows,
    string Summary)
{
    /// <summary>
    /// The drive to compare with: the truck's newest one before this whose mods are known.
    /// </summary>
    /// <param name="drives">Every drive, not only those a filter shows.</param>
    /// <param name="drive">The drive.</param>
    /// <returns>The drive before it with the same game, profile and truck, or <see langword="null"/>.</returns>
    public static DriveEntry? Before(
        IEnumerable<DriveEntry> drives,
        DriveEntry drive) =>
        drives
            .Where(other => other.Info.Mods is not null
                && other.Info.StartedAt < drive.Info.StartedAt
                && other.Info.Game == drive.Info.Game
                && other.Profile == drive.Profile
                && other.TruckId == drive.TruckId)
            .OrderByDescending(other => other.Info.StartedAt)
            .FirstOrDefault();

    /// <summary>
    /// Compares a drive's mods with those of the drive before it.
    /// </summary>
    /// <param name="details">What the drive's information file says.</param>
    /// <param name="before">The drive to compare with, from <see cref="Before"/>.</param>
    /// <returns>The mods with what changed.</returns>
    public static DriveMods Compare(
        DriveDetails details,
        DriveEntry? before)
    {
        if (details.Mods is not { } mods)
        {
            return new DriveMods([], "Not known.");
        }

        if (before?.Info.Mods is not { } old)
        {
            return new DriveMods(
                [.. Enumerable.Reverse(mods).Select(mod => Row(mod, null))],
                mods.Count == 0 ? "No mods." : "No earlier drive of this truck to compare with.");
        }

        // The same file first, so that two mods with one name are not taken for each other.
        var left = old.ToList();
        var was = new DriveInfoMod?[mods.Count];
        foreach (var same in new Func<DriveInfoMod, DriveInfoMod, bool>[] { SameFile, SameName })
        {
            for (var i = 0; i < mods.Count; i++)
            {
                if (was[i] is null && left.FirstOrDefault(other => same(other, mods[i])) is { } found)
                {
                    was[i] = found;
                    left.Remove(found);
                }
            }
        }

        var rows = mods.Select((mod, i) => Row(mod, was[i] is not { } then ? "added" : NewVersion(then, mod) ? "was " + then.Version : null)).ToList();
        var versions = rows.Count(row => row.Change is not null and not "added");
        var added = was.Count(then => then is null);
        var changes = string.Join(", ", new[]
        {
            versions == 0 ? "" : versions == 1 ? "1 version changed" : versions + " versions changed",
            added == 0 ? "" : added + " added",
            left.Count == 0 ? "" : left.Count + " removed: " + string.Join(", ", left.Select(DriveList.Mod)),
        }.Where(text => text.Length > 0));
        var date = DriveList.Date(before);
        rows.Reverse();
        return new DriveMods(
            rows,
            changes.Length > 0 ? $"Since this truck's previous drive ({date}): {changes}."
            : mods.Count == 0 ? "No mods."
            : was.SequenceEqual(old) ? $"The same as in this truck's previous drive ({date})."
            : $"The same as in this truck's previous drive ({date}), in another load order.");
    }

    private static DriveModRow Row(
        DriveInfoMod mod,
        string? change) => new(
        string.IsNullOrEmpty(mod.Name) ? mod.File ?? "" : mod.Name!, // not null: checked just before
        mod.Version ?? "",
        change);

    // A version that is not known on one side says nothing.
    private static bool NewVersion(
        DriveInfoMod then,
        DriveInfoMod now) =>
        !string.IsNullOrEmpty(then.Version)
        && !string.IsNullOrEmpty(now.Version)
        && !string.Equals(then.Version, now.Version, StringComparison.OrdinalIgnoreCase);

    private static bool SameFile(
        DriveInfoMod one,
        DriveInfoMod other) => !string.IsNullOrEmpty(one.File) && string.Equals(one.File, other.File, StringComparison.OrdinalIgnoreCase);

    private static bool SameName(
        DriveInfoMod one,
        DriveInfoMod other) => string.Equals(NameOnly(one), NameOnly(other), StringComparison.OrdinalIgnoreCase);

    // Many mods carry their version in the name of the file, some in their own name.
    private static string NameOnly(DriveInfoMod mod)
    {
        var name = Row(mod, null).Name;
        var version = mod.Version ?? "";
        var at = version.Length > 0 ? name.IndexOf(version, StringComparison.OrdinalIgnoreCase) : -1;
        return at < 0 ? name : name.Remove(at, version.Length);
    }
}
