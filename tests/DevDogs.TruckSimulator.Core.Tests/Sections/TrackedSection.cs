using DevDogs.TruckSimulator.Core.Jobs;
using DevDogs.TruckSimulator.Core.Sections;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Tests.Sections;

/// <summary>
/// Runs a job section the way the plugin does: the job tracker works out the job from each update's
/// telemetry first, then the section reads it.
/// </summary>
internal sealed class TrackedSection : ITelemetrySection
{
    private readonly JobTracker _jobs;

    public TrackedSection(
        Func<Func<ActiveJob>, ITelemetrySection> create,
        ISpecialJobCompanies? specials = null)
    {
        _jobs = new JobTracker(specials);
        Section = create(() => _jobs.Current);
    }

    public ITelemetrySection Section { get; }

    public ActiveJob Job => _jobs.Current;

    public static TrackedSection Status() => new(jobs => new JobStatusSection(jobs));

    public static TrackedSection Model(ISpecialJobCompanies? specials = null) => new(jobs => new JobModelSection(jobs), specials);

    public void Register(ISectionHost host) => Section.Register(host);

    public void Update(
        TruckTelemetry telemetry,
        DateTime now,
        ISectionOutput output)
    {
        _jobs.Update(telemetry, now);
        Section.Update(telemetry, now, output);
    }
}
