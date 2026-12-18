using System;
using DevDogs.TruckSimulator.Core.Jobs;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Sections;

/// <summary>
/// Tracks a job, whatever its kind, through taken, loading, ongoing and completed or abandoned (docs/adr/ADR-0014).
/// A job is taken when it appears. A freight job (special transport included) is loading once the route to its pickup
/// has ended, and ongoing once its cargo is on the truck (loaded, its trailer attached); a SimHub that does not tell
/// whether a trailer is attached falls back to the route: ongoing once there is one. A car job or bus line is ongoing
/// once it has a route. Every job is completed or abandoned when the job tracker says it ended, from the game's end
/// flags, and is shown so for <see cref="JobTracker.EndHold"/>.
/// </summary>
/// <param name="jobs">Returns the job worked out for this update.</param>
public sealed class JobStatusSection(Func<ActiveJob> jobs) : ITelemetrySection
{
    /// <summary>Property: the job status name (None, Taken, Loading, Ongoing, Completed, Abandoned).</summary>
    public const string Status = "Job.Status";

    /// <summary>Property: the game reports that a job is active.</summary>
    public const string InProgress = "Job.InProgress";

    /// <summary>Action: forgets the tracked job so the status is worked out again.</summary>
    public const string JobStatusReset = "JobStatusReset";

    /// <summary>Event: a new job was taken.</summary>
    public const string JobTaken = "JobTaken";

    /// <summary>Event: the route to the cargo ended, so the cargo is being loaded.</summary>
    public const string JobLoading = "JobLoading";

    /// <summary>Event: the cargo is on the truck (a car job or bus line: its route started).</summary>
    public const string JobOngoing = "JobOngoing";

    /// <summary>Event: the job was delivered.</summary>
    public const string JobCompleted = "JobCompleted";

    /// <summary>Event: the job ended without being delivered.</summary>
    public const string JobAbandoned = "JobAbandoned";

    /// <summary>Event: the tracked status was reset by the action.</summary>
    public const string JobReset = "JobReset";

    /// <summary>How long the route distance must stay at 0 before the route counts as ended.</summary>
    private static readonly TimeSpan _routeEndGrace = TimeSpan.FromSeconds(2);

    private enum JobStatus
    {
        None,
        Taken,
        Loading,
        Ongoing,
        Completed,
        Abandoned,
    }

    private JobStatus _status;
    private string _job = "";
    private bool _routeSeen;
    private bool _routeAtZero;
    private DateTime _routeEndsAt;

    /// <inheritdoc />
    public void Register(ISectionHost host)
    {
        host.AddProperty(Status, nameof(JobStatus.None));
        host.AddProperty(InProgress, false);
        host.AddAction(JobStatusReset, Reset);
        host.AddEvent(JobTaken);
        host.AddEvent(JobLoading);
        host.AddEvent(JobOngoing);
        host.AddEvent(JobCompleted);
        host.AddEvent(JobAbandoned);
        host.AddEvent(JobReset);
    }

    /// <inheritdoc />
    public void Update(
        TruckTelemetry telemetry,
        DateTime now,
        ISectionOutput output)
    {
        var job = jobs();
        Advance(job, telemetry.Navigation.Distance, now, output);

        output.SetProperty(Status, _status.ToString());
        output.SetProperty(InProgress, job.InProgress);
    }

    /// <summary>
    /// Moves the status at most one step per update. A job that ended is completed or abandoned if it was seen under
    /// way, else it ends without events; no job is None, without events, and the same job back after a moment
    /// carries on where it was, without events.
    /// </summary>
    /// <param name="job">The current job.</param>
    /// <param name="distance">The route distance left.</param>
    /// <param name="now">The current time.</param>
    /// <param name="output">Receives events.</param>
    private void Advance(
        ActiveJob job,
        float distance,
        DateTime now,
        ISectionOutput output)
    {
        if (job.Kind == JobKind.None)
        {
            if (_status is JobStatus.Completed or JobStatus.Abandoned)
            {
                // Its end was shown: the same job seen again later (a save loaded back into it) is taken again.
                _job = "";
                _routeSeen = false;
            }

            _status = JobStatus.None;
            return;
        }

        if (job.Ended != JobOutcome.None)
        {
            if (job.Key == _job && _status is JobStatus.Taken or JobStatus.Loading or JobStatus.Ongoing)
            {
                var abandoned = job.Ended == JobOutcome.Abandoned;
                MoveTo(abandoned ? JobStatus.Abandoned : JobStatus.Completed, abandoned ? JobAbandoned : JobCompleted, output);
            }
            else if (job.Key != _job)
            {
                _status = JobStatus.None;
            }

            return;
        }

        if (!job.InProgress)
        {
            // Gone a moment ago, its end not known yet: as it was.
            return;
        }

        var routeEnded = UpdateRoute(job.Key, distance, now);
        if (job.Key != _job || _status is JobStatus.Completed or JobStatus.Abandoned)
        {
            // A new job, or the same one under way again after its end was shown (a save loaded back into it).
            _job = job.Key;
            _routeSeen = distance > 0;
            MoveTo(JobStatus.Taken, JobTaken, output);
            return;
        }

        var underWay = job.CargoOnTruck ?? distance > 0;
        if (_status == JobStatus.None)
        {
            _status = underWay ? JobStatus.Ongoing : JobStatus.Taken;
            return;
        }

        if (_status is JobStatus.Taken or JobStatus.Loading && underWay)
        {
            MoveTo(JobStatus.Ongoing, JobOngoing, output);
            return;
        }

        // Loading: at the pickup, the route there ended, before the cargo is on. Without trailer values, as the original
        // plugin did: a route at 0 past the grace.
        var atPickup = job.CargoOnTruck is null ? routeEnded : routeEnded && _routeSeen;
        if (_status == JobStatus.Taken && atPickup && job.Kind is JobKind.Freight or JobKind.Special)
        {
            MoveTo(JobStatus.Loading, JobLoading, output);
        }
    }

    /// <summary>
    /// Follows the route: whether it has been above 0 for this job, and whether it has ended (stayed at 0 for the
    /// grace period).
    /// </summary>
    /// <param name="job">The job's key.</param>
    /// <param name="distance">The route distance left.</param>
    /// <param name="now">The current time.</param>
    /// <returns><see langword="true"/> when the route has ended.</returns>
    private bool UpdateRoute(
        string job,
        float distance,
        DateTime now)
    {
        if (job == _job)
        {
            _routeSeen |= distance > 0;
        }

        if (distance == 0 && !_routeAtZero)
        {
            _routeAtZero = true;
            _routeEndsAt = now + _routeEndGrace;
        }
        else if (distance > 0)
        {
            _routeAtZero = false;
        }

        return _routeAtZero && now > _routeEndsAt;
    }

    /// <summary>
    /// Forgets the tracked job; the next update detects the current job as newly taken.
    /// </summary>
    /// <param name="output">Receives the reset event and status.</param>
    private void Reset(ISectionOutput output)
    {
        _status = JobStatus.None;
        _job = "";
        _routeSeen = false;
        _routeAtZero = false;

        output.SetProperty(Status, _status.ToString());
        output.TriggerEvent(JobReset);
    }

    /// <summary>
    /// Changes status and triggers the matching event.
    /// </summary>
    /// <param name="status">The new status.</param>
    /// <param name="eventName">The event to trigger.</param>
    /// <param name="output">Receives the event.</param>
    private void MoveTo(
        JobStatus status,
        string eventName,
        ISectionOutput output)
    {
        _status = status;
        output.TriggerEvent(eventName);
    }
}
