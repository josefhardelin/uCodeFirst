using uCodeFirst.Sync;

namespace uCodeFirst.Tests.Sync;

[TestFixture]
public class SyncProfilerTests
{
    [Test]
    public async Task Session_RecordsMeasurementsAcrossAwaits()
    {
        using var session = SyncProfiler.Start();

        await RecordAsync("op.a", "first");
        await RecordAsync("op.a", "second");
        using (SyncProfiler.Measure("op.b")) { }

        var report = session.Report();
        Assert.That(report, Does.Contain("op.a"));
        Assert.That(report, Does.Contain("op.b"));
        Assert.That(report, Does.Match(@"op\.a\s+2\s"));
    }

    [Test]
    public void Measure_WithoutSession_IsNoOp()
    {
        Assert.DoesNotThrow(() =>
        {
            using (SyncProfiler.Measure("op.a", "item")) { }
        });
        Assert.That(SyncProfiler.Measure("op.a", null, () => 42), Is.EqualTo(42));
    }

    private static Task<int> RecordAsync(string operation, string item) =>
        SyncProfiler.MeasureAsync(operation, item, async () =>
        {
            await Task.Yield();
            return 0;
        });
}
