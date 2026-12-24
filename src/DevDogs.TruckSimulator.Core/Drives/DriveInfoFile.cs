using System;
using System.Globalization;
using System.IO;
using System.Text;
using DevDogs.TruckSimulator.Core.Air;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace DevDogs.TruckSimulator.Core.Drives;

/// <summary>
/// Reads and writes a drive's information file. The recorder and the plugin's page both write it: one lock keeps them from
/// undoing each other's change, and a file is always replaced whole.
/// </summary>
public static class DriveInfoFile
{
    private static readonly object Gate = new();

    // Create, not CreateDefault: another plugin can change the defaults for the whole of SimHub.
    private static readonly JsonSerializer Serializer = JsonSerializer.Create(new JsonSerializerSettings
    {
        Formatting = Formatting.Indented,
        DateFormatString = "yyyy-MM-dd'T'HH:mm:ss'Z'",
        DateTimeZoneHandling = DateTimeZoneHandling.Utc,
    });

    /// <summary>
    /// Reads an information file.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <returns>The information, or <see langword="null"/> when the file is not one of this format.</returns>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public static DriveDetails? Read(string path) => Parse(ReadText(path));

    /// <summary>
    /// Reads an information file's text.
    /// </summary>
    /// <param name="json">The text.</param>
    /// <returns>The information, or <see langword="null"/> when it is not one of this format.</returns>
    public static DriveDetails? Parse(string json)
    {
        try
        {
            using var reader = new JsonTextReader(new StringReader(json));
            var info = Serializer.Deserialize<DriveDetails>(reader);
            return info is { Format: DriveDetails.FormatName, Version: >= 1 } ? info : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Writes a drive's information, keeping the note and the lock the player set on the page in the meantime.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="info">The information; its note and lock are brought up to date.</param>
    public static void Write(
        string path,
        DriveDetails info)
    {
        lock (Gate)
        {
            if (File.Exists(path) && Read(path) is { } present)
            {
                info.Note = present.Note;
                info.Locked = present.Locked;
            }

            using var text = new StringWriter(CultureInfo.InvariantCulture);
            Serializer.Serialize(text, info);
            AirTankSaver.WriteFile(path, text.ToString());
        }
    }

    /// <summary>
    /// Sets the player's note.
    /// </summary>
    /// <param name="path">The information file.</param>
    /// <param name="note">The note; empty takes it away.</param>
    /// <returns><see langword="false"/> when the file is not one of this format.</returns>
    public static bool SetNote(
        string path,
        string? note) => Change(path, "note", string.IsNullOrWhiteSpace(note) ? JValue.CreateNull() : new JValue(note!.Trim()));

    /// <summary>
    /// Locks a drive against deleting, or unlocks it.
    /// </summary>
    /// <param name="path">The information file.</param>
    /// <param name="locked">Whether it is locked.</param>
    /// <returns><see langword="false"/> when the file is not one of this format.</returns>
    public static bool SetLocked(
        string path,
        bool locked) => Change(path, "locked", new JValue(locked));

    // On the document itself, not through DriveDetails: a field a newer version added must stay as it is.
    private static bool Change(
        string path,
        string name,
        JToken value)
    {
        lock (Gate)
        {
            var text = ReadText(path);
            if (Parse(text) is null)
            {
                return false;
            }

            using var reader = new JsonTextReader(new StringReader(text)) { DateParseHandling = DateParseHandling.None };
            var document = JObject.Load(reader);
            document[name] = value;
            AirTankSaver.WriteFile(path, document.ToString(Formatting.Indented));
            return true;
        }
    }

    // Open to every other program: a tool may have the file open, and the recorder may replace it.
    private static string ReadText(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
