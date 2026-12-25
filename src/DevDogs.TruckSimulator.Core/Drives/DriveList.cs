using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace DevDogs.TruckSimulator.Core.Drives;

/// <summary>
/// The drives of one truck of one profile in one game.
/// </summary>
/// <param name="Title">The game, profile and truck, for the page.</param>
/// <param name="Drives">The drives, newest first.</param>
public sealed record DriveGroup(
    string Title,
    IReadOnlyList<DriveEntry> Drives)
{
    /// <summary>Gets the size of all its files.</summary>
    public long SizeBytes => Drives.Sum(drive => drive.SizeBytes);
}

/// <summary>
/// How the History tab shows drives (docs/adr/ADR-0018).
/// </summary>
public static class DriveList
{
    /// <summary>
    /// Puts drives in groups by game, profile and truck.
    /// </summary>
    /// <param name="drives">The drives, newest first.</param>
    /// <param name="filter">Words that must all be found in a drive; empty for every drive.</param>
    /// <returns>The groups, the one driven last first.</returns>
    public static IReadOnlyList<DriveGroup> Groups(
        IEnumerable<DriveEntry> drives,
        string? filter) =>
        drives
            .Where(drive => Matches(drive, filter))
            .GroupBy(drive => (Game: drive.Info.Game ?? "", Profile: drive.Profile ?? "", drive.TruckId))
            .Select(group => new DriveGroup(
                Title(group.FirstOrDefault(drive => drive.Info.Truck?.Name is not null) ?? group.First()), // a rebuilt drive knows only the truck's id
                group.ToList()))
            .ToList();

    /// <summary>
    /// A group's title.
    /// </summary>
    /// <param name="drive">One of its drives.</param>
    /// <returns>For example <c>ETS2, Test Driver, Example Longhaul</c>.</returns>
    public static string Title(DriveEntry drive) => string.Join(
        ", ",
        drive.Info.Game ?? "",
        string.IsNullOrEmpty(drive.Profile) ? "unknown profile" : drive.Profile!, // not null: checked just before
        DriveText.Truck(drive.Info.Truck?.Brand, drive.Info.Truck?.Name, drive.Info.Truck?.Id));

    /// <summary>
    /// Whether a drive has every word of a filter in what the page shows of it.
    /// </summary>
    /// <param name="drive">The drive.</param>
    /// <param name="filter">The words, with spaces between them.</param>
    /// <returns><see langword="true"/> when it has, or when there is no filter.</returns>
    public static bool Matches(
        DriveEntry drive,
        string? filter)
    {
        var words = (filter ?? "").Split([' '], StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return true;
        }

        var text = string.Join(
            "\n",
            Title(drive),
            drive.TruckId,
            Date(drive),
            Load(drive.Info),
            Mods(drive.Info),
            Parts(drive.Info),
            drive.Info.Note ?? "");
        return words.All(word => text.IndexOf(word, StringComparison.CurrentCultureIgnoreCase) >= 0);
    }

    /// <summary>
    /// When a drive started, in this PC's time.
    /// </summary>
    /// <param name="drive">The drive.</param>
    /// <returns>For example <c>2026-12-24 18:30</c>.</returns>
    public static string Date(DriveEntry drive) =>
        drive.Info.StartedAt?.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "";

    /// <summary>
    /// The trailers and cargo of a drive.
    /// </summary>
    /// <param name="details">What its information file says.</param>
    /// <returns>For example <c>curtainside, Example goods 18.0 t</c>; <c>No trailer</c> without any.</returns>
    public static string Load(DriveDetails details)
    {
        var trailers = details.Trailers
            .Select(trailer => trailer.BodyType ?? trailer.Id)
            .Where(name => !string.IsNullOrEmpty(name))
            .Distinct(StringComparer.OrdinalIgnoreCase);
        var cargo = details.Cargo
            .Where(entry => !string.IsNullOrEmpty(entry.Name))
            .GroupBy(entry => entry.Name)
            .Select(group => group.Key + (group.Max(entry => entry.MassKg) is > 0 and var mass
                ? string.Format(CultureInfo.InvariantCulture, " {0:0.0} t", mass / 1000)
                : ""));
        var text = string.Join(", ", trailers.Concat(cargo));
        return text.Length > 0 ? text : "No trailer";
    }

    /// <summary>
    /// The parts of a drive's truck, by the names of their files.
    /// </summary>
    /// <param name="details">What its information file says.</param>
    /// <returns>For example <c>engine d13k540, gearbox at2612f_r, chassis 6x4, cab l2h2</c>, and how sure it is when it is not.</returns>
    public static string Parts(DriveDetails details)
    {
        if (details.Truck?.Parts is not { } parts)
        {
            return details.Truck?.PartsAtEnd is { } atEnd
                ? $"Not known. A save during or after the drive has: {Parts(atEnd)}"
                : "Not known";
        }

        var text = Parts(parts);
        if (parts.Certainty != DriveInfoParts.Sure)
        {
            text += parts.Proven.Count > 0
                ? $" (saves prove it for {DriveText.Clock(parts.Proven.Sum(range => range[1] - range[0]))} of {DriveText.Clock(details.DrivingSeconds)})"
                : parts.PlateMatches == false
                    ? " (likely: the save has another licence plate)"
                    : " (likely: no save was made while it drove)";
        }

        return details.Truck.PartsAtEnd is { } later
            ? $"{text}. Changed during or after the drive to: {Parts(later)}"
            : text;
    }

    /// <summary>
    /// The moments marked in a drive.
    /// </summary>
    /// <param name="details">What its information file says.</param>
    /// <returns>The first ten in the drive's own time, for example <c>0:42, 1:05:09</c>; empty without any.</returns>
    public static string Marks(DriveDetails details) =>
        string.Join(", ", details.Marks.Take(10).Select(DriveText.Clock)) + (details.Marks.Count > 10 ? ", ..." : "");

    /// <summary>
    /// The mods of a drive with their versions.
    /// </summary>
    /// <param name="details">What its information file says.</param>
    /// <returns>For example <c>Example mod 1.2, Other mod</c>; the last loaded, which wins over the others, first.</returns>
    public static string Mods(DriveDetails details) => details.Mods switch
    {
        null => "Not known",
        { Count: 0 } => "No mods",
        var mods => string.Join(", ", Enumerable.Reverse(mods).Select(Mod)),
    };

    /// <summary>
    /// The game options that were found changed when a drive ended, so some of its rows may have run with the new value.
    /// </summary>
    /// <param name="details">What its information file says.</param>
    /// <returns>For example <c>g_brake_intensity 0.80, was 1.00</c>; empty without any.</returns>
    public static string ChangedOptions(DriveDetails details) => string.Join(
        "; ",
        (details.GameOptionsAtEnd ?? []).Select(option =>
            $"{option.Key} {option.Value}, was {(details.GameOptions is { } options && options.TryGetValue(option.Key, out var before) ? before : null) ?? "not known"}"));

    /// <summary>
    /// Asks whether drives may be deleted, naming how many and how much.
    /// </summary>
    /// <param name="drives">The drives picked.</param>
    /// <param name="running">The information file of the drive being recorded, or <see langword="null"/>.</param>
    /// <returns>
    /// The drives that would be deleted, and the question; what is kept is named in it. Without any to delete the question
    /// says why.
    /// </returns>
    public static (IReadOnlyList<DriveEntry> Drives, string Question) Deletion(
        IReadOnlyList<DriveEntry> drives,
        string? running)
    {
        var recording = drives.Where(drive => IsRecording(drive, running)).ToList();
        var locked = drives.Except(recording).Where(drive => drive.Info.Locked).ToList();
        var deletable = drives.Except(recording).Except(locked).ToList();
        var kept = string.Concat(
            locked.Count > 0 ? $" {DriveText.Count(locked.Count)} kept: locked." : "",
            recording.Count > 0 ? $" {DriveText.Count(recording.Count)} kept: still being recorded." : "");
        return deletable.Count == 0
            ? (deletable, "Nothing to delete." + kept)
            : (deletable, $"Move {DriveText.Count(deletable.Count)} ({DriveText.Size(deletable.Sum(drive => drive.SizeBytes))}) to the Recycle Bin?{kept}");
    }

    /// <summary>
    /// What deleting drives did.
    /// </summary>
    /// <param name="deletion">What was deleted and what was not.</param>
    /// <returns>The line for the page.</returns>
    public static string Deleted(DriveDeletion deletion)
    {
        var text = $"{DriveText.Count(deletion.Deleted.Count)} ({DriveText.Size(deletion.Bytes)}) moved to the Recycle Bin.";
        return deletion.Kept.Count == 0
            ? text
            : $"{text} {DriveText.Count(deletion.Kept.Count)} kept: {string.Join("; ", deletion.Kept.Select(kept => kept.Reason).Distinct())}.";
    }

    /// <summary>
    /// Whether a drive is the one being recorded, or was never closed.
    /// </summary>
    /// <param name="drive">The drive.</param>
    /// <param name="running">The information file of the drive being recorded, or <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when it is still open.</returns>
    public static bool IsRecording(
        DriveEntry drive,
        string? running) =>
        !drive.Info.Complete || string.Equals(drive.InfoPath, running, StringComparison.OrdinalIgnoreCase);

    private static string Parts(DriveInfoParts parts) => string.Join(
        ", ",
        new[] { ("engine", parts.Engine), ("gearbox", parts.Transmission), ("chassis", parts.Chassis), ("cab", parts.Cab) }
            .Where(part => !string.IsNullOrEmpty(part.Item2))
            .Select(part => part.Item1 + " " + part.Item2!.Substring(part.Item2.LastIndexOf('/') + 1).Replace(".sii", ""))); // not null: filtered above

    private static string Mod(DriveInfoMod mod)
    {
        var name = string.IsNullOrEmpty(mod.Name) ? mod.File ?? "" : mod.Name!; // not null: checked just before
        return string.IsNullOrEmpty(mod.Version) || name.IndexOf(mod.Version, StringComparison.OrdinalIgnoreCase) >= 0
            ? name
            : name + " " + mod.Version;
    }
}
