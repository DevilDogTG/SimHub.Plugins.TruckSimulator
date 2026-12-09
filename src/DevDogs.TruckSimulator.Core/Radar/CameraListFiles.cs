namespace DevDogs.TruckSimulator.Core.Radar;

/// <summary>
/// The text of a camera list's two files, as read.
/// </summary>
/// <param name="Meta">The <c>camera_db.meta.json</c> text.</param>
/// <param name="Csv">The <c>camera_db.csv</c> text.</param>
public sealed record CameraListFiles(
    string Meta,
    string Csv);
