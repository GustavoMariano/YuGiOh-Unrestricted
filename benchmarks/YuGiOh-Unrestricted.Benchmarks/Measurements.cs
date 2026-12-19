using System.Diagnostics;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace YuGiOh.Benchmarks;

internal sealed class Measurements : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>, IDisposable
{
    private readonly List<IDisposable> _listeners = [];
    private readonly IDisposable _registry;
    private long _sql, _writes, _elapsed;
    public Measurements() => _registry = DiagnosticListener.AllListeners.Subscribe(this);

    public void OnNext(DiagnosticListener value)
    {
        if (value.Name == "Microsoft.EntityFrameworkCore")
            lock (_listeners) _listeners.Add(value.Subscribe(this, name => name == RelationalEventId.CommandExecuted.Name));
    }

    public void OnNext(KeyValuePair<string, object?> value)
    {
        if (value.Value is not CommandExecutedEventData command) return;
        Interlocked.Increment(ref _sql);
        Interlocked.Add(ref _elapsed, command.Duration.Ticks);
        var statement = command.Command.CommandText.AsSpan().TrimStart();
        if (statement.StartsWith("INSERT", StringComparison.OrdinalIgnoreCase) || statement.StartsWith("UPDATE", StringComparison.OrdinalIgnoreCase) ||
            statement.StartsWith("DELETE", StringComparison.OrdinalIgnoreCase)) Interlocked.Increment(ref _writes);
    }

    public void OnCompleted() { }
    public void OnError(Exception error) => throw error;

    public async Task<object> Measure(Func<Task<object?>> run)
    {
        var before = Capture();
        var start = Stopwatch.GetTimestamp();
        var result = await run();
        var ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        var after = Capture();
        return new
        {
            elapsedMs = ms, cpuMs = after.Cpu - before.Cpu, allocatedBytes = after.Allocated - before.Allocated,
            workingSetBytes = after.WorkingSet, managedBytes = after.Managed, gen0 = after.Gen0 - before.Gen0,
            gen1 = after.Gen1 - before.Gen1, gen2 = after.Gen2 - before.Gen2,
            sqlStatements = after.Sql - before.Sql, sqlWrites = after.Writes - before.Writes,
            sqlMs = TimeSpan.FromTicks(after.SqlTicks - before.SqlTicks).TotalMilliseconds, result
        };
    }

    private (double Cpu, long Allocated, long WorkingSet, long Managed, int Gen0, int Gen1, int Gen2, long Sql, long Writes, long SqlTicks) Capture()
    {
        using var process = Process.GetCurrentProcess();
        return (process.TotalProcessorTime.TotalMilliseconds, GC.GetTotalAllocatedBytes(true), process.WorkingSet64,
            GC.GetTotalMemory(false), GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2),
            Interlocked.Read(ref _sql), Interlocked.Read(ref _writes), Interlocked.Read(ref _elapsed));
    }

    public static object Summarize(IEnumerable<double> values)
    {
        var sorted = values.Order().ToArray();
        if (sorted.Length == 0) return new { samples = 0 };
        double? Percentile(double p) => sorted.Length >= (p == .99 ? 100 : 20) ? sorted[(int)Math.Ceiling(sorted.Length * p) - 1] : null;
        return new { samples = sorted.Length, min = sorted[0], max = sorted[^1], mean = sorted.Average(),
            median = (sorted[(sorted.Length - 1) / 2] + sorted[sorted.Length / 2]) / 2, p95 = Percentile(.95), p99 = Percentile(.99) };
    }

    public void Dispose()
    {
        _registry.Dispose();
        lock (_listeners) foreach (var listener in _listeners) listener.Dispose();
    }
}
