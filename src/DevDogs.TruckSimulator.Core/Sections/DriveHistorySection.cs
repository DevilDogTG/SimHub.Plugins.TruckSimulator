using DevDogs.TruckSimulator.Core.Drives;

namespace DevDogs.TruckSimulator.Core.Sections;

/// <summary>
/// The drive history's property and actions (docs/adr/ADR-0018). Not a telemetry section: a drive goes on while the game
/// sends nothing, so the property is brought up to date on every update of SimHub.
/// </summary>
/// <param name="recorder">The recorder.</param>
public sealed class DriveHistorySection(DriveRecorder recorder) : ISection
{
    /// <summary>Property: a drive is being recorded, also while the game is paused in it.</summary>
    public const string Recording = "DriveHistory.Recording";

    /// <summary>Action: ends the drive being recorded and starts a new one.</summary>
    public const string StartNewDrive = "StartNewDrive";

    /// <summary>Action: writes the time into the drive being recorded, to find that moment again.</summary>
    public const string MarkMoment = "MarkMoment";

    private bool _shown;

    /// <inheritdoc />
    public void Register(ISectionHost host)
    {
        host.AddProperty(Recording, false);
        host.AddAction(StartNewDrive, _ => recorder.StartNewDrive());
        host.AddAction(MarkMoment, _ => recorder.MarkMoment());
    }

    /// <summary>
    /// Brings the property up to date.
    /// </summary>
    /// <param name="output">Receives the value when it changed.</param>
    public void Refresh(ISectionOutput output)
    {
        var recording = recorder.IsRecording;
        if (recording != _shown)
        {
            _shown = recording;
            output.SetProperty(Recording, recording);
        }
    }
}
