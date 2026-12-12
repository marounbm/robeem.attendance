using robeem.Agent.Storage;
using robeem.Contracts.Attendance.Agent;

namespace robeem.Tests.OfficeAgent;

/// <summary>What the agent keeps on disk: the queue of unsent punches and its memory of each machine.</summary>
public sealed class OutboxAndStateTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "robeem-agent-test-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Fact]
    public void TheQueueIsFirstInFirstOut_AndSurvivesBeingOpenedAgain()
    {
        var outbox = new Outbox(_folder);
        outbox.Enqueue(Batch(1, "a"));
        outbox.Enqueue(Batch(2, "b", "c"));

        var reopened = new Outbox(_folder);
        var first = reopened.Peek()!;
        Assert.Equal(["a"], first.Batch.Punches.Select(p => p.TransactionId));
        Assert.Equal(2, reopened.Count);
        Assert.Equal((1, 2), (reopened.PunchesWaiting(1), reopened.PunchesWaiting(2)));

        reopened.Complete(first);
        Assert.Equal(["b", "c"], reopened.Peek()!.Batch.Punches.Select(p => p.TransactionId));
        Assert.Equal(1, reopened.Count);
    }

    [Fact]
    public void TheWaitingPunches_ArePagedInTheOrderTheyWillBeSent_AcrossBatches_AndFilterByMachine()
    {
        var outbox = new Outbox(_folder);
        outbox.Enqueue(Batch(1, "a1", "a2", "a3"));
        outbox.Enqueue(Batch(2, "b1", "b2"));
        outbox.Enqueue(Batch(1, "a4", "a5"));

        var pages = new[] { 1, 2, 3 }.Select(page => outbox.Waiting(null, page, 3)).ToList();

        Assert.Equal(["a1", "a2", "a3"], pages[0].Items.Select(i => i.Punch.TransactionId));
        Assert.Equal(["b1", "b2", "a4"], pages[1].Items.Select(i => i.Punch.TransactionId));
        Assert.Equal(["a5"], pages[2].Items.Select(i => i.Punch.TransactionId));
        Assert.All(pages, p => Assert.Equal((7, 3), (p.Total, p.PageCount)));

        var first = outbox.Waiting(1, 1, 4);
        var second = outbox.Waiting(1, 2, 4);
        Assert.Equal(["a1", "a2", "a3", "a4"], first.Items.Select(i => i.Punch.TransactionId));
        Assert.Equal(["a5"], second.Items.Select(i => i.Punch.TransactionId));
        Assert.Equal(5, second.Total);
        Assert.Equal(0, outbox.Waiting(3, 1, 20).Total);
    }

    [Fact]
    public void AWaitingPagePastTheEnd_IsTheLast_ThePageSizeIsClamped_AndNothingIsChanged()
    {
        var outbox = new Outbox(_folder);
        outbox.Enqueue(Batch(1, "a", "b", "c"));

        var past = outbox.Waiting(null, 99, 2);
        var huge = outbox.Waiting(null, 1, 10_000);

        Assert.Equal(2, past.Page);
        Assert.Equal(["c"], past.Items.Select(i => i.Punch.TransactionId));
        Assert.Equal(Outbox.WaitingPage.MaxPageSize, huge.PageSize);
        Assert.Equal(1, outbox.Count);
        Assert.Equal(3, outbox.PunchesWaiting(1));
    }

    [Fact]
    public void ABatchTheServerWillNotTake_IsSetAsideAndDoesNotBlockTheNext()
    {
        var outbox = new Outbox(_folder);
        outbox.Enqueue(Batch(1, "bad"));
        outbox.Enqueue(Batch(1, "good"));

        outbox.Reject(outbox.Peek()!);

        Assert.Equal(["good"], outbox.Peek()!.Batch.Punches.Select(p => p.TransactionId));
        Assert.Single(Directory.GetFiles(Path.Combine(_folder, "rejected")));
    }

    [Fact]
    public void AFileThatCannotBeRead_IsSetAsideSoItCannotBlockTheQueue()
    {
        var outbox = new Outbox(_folder);
        File.WriteAllText(Path.Combine(_folder, "outbox", "0000000000000000001-000001.json"), "{ not json");
        outbox.Enqueue(Batch(1, "fine"));

        Assert.Equal(["fine"], outbox.Peek()!.Batch.Punches.Select(p => p.TransactionId));
        Assert.Single(Directory.GetFiles(Path.Combine(_folder, "rejected")));
    }

    [Fact]
    public void TheStateOfEachMachine_IsKeptAcrossARestart_AndOnlyTheAssignedOnesStay()
    {
        var store = new AgentStateStore(_folder);
        store.Update(1, s => (s.Name, s.TotalExtracted, s.HighWater) = ("Front door", 12, new DateTime(2026, 12, 7, 8, 0, 0)));
        store.Update(1, s => s.Sent["x"] = new DateTime(2026, 12, 7, 8, 0, 0));
        store.Update(2, s => s.Name = "Dock");

        var reopened = new AgentStateStore(_folder);
        var front = reopened.Get(1);
        Assert.Equal(("Front door", 12L, new DateTime(2026, 12, 7, 8, 0, 0)), (front.Name, front.TotalExtracted, front.HighWater!.Value));
        Assert.Contains("x", front.Sent.Keys);
        Assert.Equal(["Dock", "Front door"], reopened.Snapshot().Select(d => d.Name));

        reopened.Keep([2]);
        Assert.Equal(["Dock"], new AgentStateStore(_folder).Snapshot().Select(d => d.Name));
    }

    [Fact]
    public void AnUnreadableStateFile_StartsAgain_InsteadOfStoppingTheAgent()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "state.json"), "garbage");

        Assert.Empty(new AgentStateStore(_folder).Snapshot());
    }

    [Fact]
    public void ASnapshotIsACopy_SoReadingItNeverChangesTheState()
    {
        var store = new AgentStateStore(_folder);
        store.Update(1, s => s.Name = "A");

        store.Get(1).Name = "changed";
        store.Snapshot()[0].Name = "changed";

        Assert.Equal("A", store.Get(1).Name);
    }

    private static AgentPunchBatch Batch(int deviceId, params string[] ids) => new()
    {
        DeviceId = deviceId,
        ExtractedAt = DateTimeOffset.UtcNow,
        Punches = ids.Select(id => new AgentPunch { TransactionId = id, EmployeeId = "7", Timestamp = "2026-12-07T08:00:00" }).ToList(),
    };
}
