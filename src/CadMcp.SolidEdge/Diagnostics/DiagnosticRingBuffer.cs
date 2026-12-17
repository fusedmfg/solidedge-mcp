using System.Collections.Concurrent;

namespace CadMcp.SolidEdge.Diagnostics;

public sealed record DiagnosticEntry(
    DateTimeOffset TimestampUtc,
    string Operation,
    double ElapsedMs,
    bool Success,
    string? Error = null);

/// <summary>
/// Thread-safe bounded ring buffer capturing recent Solid Edge operations and timings
/// for live in-session debugging via MCP tools.
/// </summary>
public sealed class DiagnosticRingBuffer
{
    private readonly ConcurrentQueue<DiagnosticEntry> _entries = new();
    private readonly int _capacity;

    public DiagnosticRingBuffer(int capacity = 200)
    {
        _capacity = Math.Max(10, capacity);
    }

    public void Record(string operation, double elapsedMs, bool success, string? error = null)
    {
        _entries.Enqueue(new DiagnosticEntry(DateTimeOffset.UtcNow, operation, Math.Round(elapsedMs, 2), success, error));
        while (_entries.Count > _capacity && _entries.TryDequeue(out _))
        {
        }
    }

    public IReadOnlyList<DiagnosticEntry> Snapshot(int maxEntries = 50)
    {
        var all = _entries.ToArray();
        if (all.Length <= maxEntries) return all;
        return all[^maxEntries..];
    }
}
