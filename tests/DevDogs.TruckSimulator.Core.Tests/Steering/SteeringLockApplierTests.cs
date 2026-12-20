using DevDogs.TruckSimulator.Core.Steering;

namespace DevDogs.TruckSimulator.Core.Tests.Steering;

public class SteeringLockApplierTests
{
    private static readonly TimeSpan _wait = TimeSpan.FromSeconds(10);

    private readonly List<string> _log = [];

    private SteeringLockApplier NewApplier(
        FakeSteeringLockClient client,
        TimeSpan? settle = null) =>
        new(client, line => { lock (_log) { _log.Add(line); } }, settle ?? TimeSpan.Zero, TimeSpan.Zero);

    private static void Settle(SteeringLockApplier applier) => applier.WaitIdle(_wait).Should().BeTrue();

    [Fact]
    public void Request_BaseAtAnotherLock_WritesIt()
    {
        var client = new FakeSteeringLockClient(1800);
        var applier = NewApplier(client);

        applier.Request(1080, "car");
        Settle(applier);

        client.Writes.Should().Equal(1080);
        applier.Current.Should().Be(1080);
        _log.Should().Contain(line => line.Contains("wrote 1080°") && line.Contains("was at 1800°"));
    }

    [Fact]
    public void Request_BaseAtTheLockAlready_DoesNotWrite()
    {
        var client = new FakeSteeringLockClient(1080);
        var applier = NewApplier(client);

        applier.Request(1080, "car");
        Settle(applier);

        client.Writes.Should().BeEmpty();
        applier.Current.Should().Be(1080);
    }

    [Fact]
    public void Request_NothingAnswers_WritesWithoutACheck()
    {
        var client = new FakeSteeringLockClient(1800) { Answers = false };
        var applier = NewApplier(client);

        applier.Request(1080, "car");
        Settle(applier);

        client.Writes.Should().Equal(1080);
        applier.Current.Should().Be(1080);
        _log.Should().ContainSingle(line => line.Contains("nothing answered"));
    }

    [Fact]
    public void Request_AfterAWrite_ReadsTheBaseBack()
    {
        var client = new FakeSteeringLockClient(1800);
        var applier = NewApplier(client);

        applier.Request(1080, "car");
        Settle(applier);

        client.Reads.Should().Be(2); // before and after the write
    }

    [Fact]
    public void Request_ManyWithinTheSettleTime_WritesOnlyTheLast()
    {
        var client = new FakeSteeringLockClient(1800);
        var applier = NewApplier(client, TimeSpan.FromMilliseconds(300));

        applier.Request(1000, "typing");
        applier.Request(1010, "typing");
        applier.Request(1080, "typing");
        Settle(applier);

        client.Writes.Should().Equal(1080);
    }

    [Fact]
    public void Restore_NeverTouchedTheBase_DoesNothing()
    {
        var client = new FakeSteeringLockClient(900);
        var applier = NewApplier(client);

        applier.Restore(1800, "game stopped");
        Settle(applier);

        client.Reads.Should().Be(0);
        client.Writes.Should().BeEmpty();
    }

    [Fact]
    public void Restore_AfterACarLock_PutsTheTruckLockBack()
    {
        var client = new FakeSteeringLockClient(1800);
        var applier = NewApplier(client);
        applier.Request(1080, "car");
        Settle(applier);

        applier.Restore(1800, "game stopped");
        Settle(applier);

        client.Writes.Should().Equal(1080, 1800);
        applier.Current.Should().Be(1800);
    }

    [Fact]
    public void Restore_AtTheTruckLockAlready_DoesNothing()
    {
        var client = new FakeSteeringLockClient(1800);
        var applier = NewApplier(client);
        applier.Request(1800, "truck");
        Settle(applier);

        applier.Restore(1800, "game stopped");
        Settle(applier);

        client.Reads.Should().Be(1);
        client.Writes.Should().BeEmpty();
    }

    [Fact]
    public void Restore_WhileACarLockWaits_ReplacesIt()
    {
        var client = new FakeSteeringLockClient(1800);
        var applier = NewApplier(client, TimeSpan.FromMilliseconds(300));

        applier.Request(1080, "car");
        applier.Restore(1800, "game stopped");
        Settle(applier);

        client.Writes.Should().BeEmpty();
        applier.Current.Should().Be(1800);
    }

    [Fact]
    public void Close_AfterACarLock_WritesTheTruckLockAtOnce()
    {
        var client = new FakeSteeringLockClient(1800);
        var applier = NewApplier(client);
        applier.Request(1080, "car");
        Settle(applier);
        var reads = client.Reads;

        applier.Close(1800, "SimHub is closing");

        client.Writes.Should().Equal(1080, 1800);
        client.Reads.Should().Be(reads); // no read on the way out
        _log.Should().Contain("SimHub is closing: wrote 1800°");
    }

    [Fact]
    public void Close_NeverTouchedTheBase_WritesNothing()
    {
        var client = new FakeSteeringLockClient(900);
        var applier = NewApplier(client);

        applier.Close(1800, "SimHub is closing");

        client.Writes.Should().BeEmpty();
    }

    [Fact]
    public void Close_AtTheTruckLock_WritesNothing()
    {
        var client = new FakeSteeringLockClient(1800);
        var applier = NewApplier(client);
        applier.Request(1800, "truck");
        Settle(applier);

        applier.Close(1800, "SimHub is closing");

        client.Writes.Should().BeEmpty();
    }

    [Fact]
    public void Close_WhileACarLockWaits_DropsIt()
    {
        var client = new FakeSteeringLockClient(1800);
        var applier = NewApplier(client, TimeSpan.FromSeconds(30));
        applier.Request(1080, "car");

        applier.Close(1800, "SimHub is closing");
        Settle(applier);

        client.Writes.Should().BeEmpty();
        client.Reads.Should().Be(0);
    }

    [Fact]
    public void Request_AfterClose_IsIgnored()
    {
        var client = new FakeSteeringLockClient(1800);
        var applier = NewApplier(client);
        applier.Close(1800, "SimHub is closing");

        applier.Request(1080, "car");
        Settle(applier);

        client.Writes.Should().BeEmpty();
    }

    [Fact]
    public void Request_ClientFails_LogsAndKeepsWorking()
    {
        var client = new ThrowingOnceClient();
        var applier = new SteeringLockApplier(client, line => { lock (_log) { _log.Add(line); } }, TimeSpan.Zero, TimeSpan.Zero);

        applier.Request(1080, "car");
        Settle(applier);
        applier.Request(1800, "truck");
        Settle(applier);

        _log.Should().Contain(line => line.Contains("could not set 1080°"));
        client.Written.Should().Be(1800);
    }

    private sealed class ThrowingOnceClient : ISteeringLockClient
    {
        private bool _thrown;

        public int Written { get; private set; }

        public void Write(int degrees)
        {
            if (!_thrown)
            {
                _thrown = true;
                throw new InvalidOperationException("socket gone");
            }

            Written = degrees;
        }

        public SteeringLockReading? Read(TimeSpan timeout) => null;
    }
}
