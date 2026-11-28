using System;
using System.Collections.Generic;
using System.Linq;
using Serilog.Events;

namespace Oathbound.Plugin.Diagnostics;

public sealed record DiagnosticsEntry(DateTime Utc, LogEventLevel Level, string Message);

/// This session's plugin log lines at Information and above, for the Diagnostics tab. Memory only.
public static class DiagnosticsLog
{
    public const int Capacity = 300;

    private static readonly Queue<DiagnosticsEntry> entries = new();
    // Logging happens from the thread pool as well as the framework thread.
    private static readonly object gate = new();

    public static void Add(LogEventLevel level, string message)
    {
        lock (gate)
        {
            entries.Enqueue(new DiagnosticsEntry(DateTime.UtcNow, level, message));
            while (entries.Count > Capacity)
                entries.Dequeue();
        }
    }

    /// Newest first.
    public static IReadOnlyList<DiagnosticsEntry> Snapshot()
    {
        lock (gate)
            return entries.Reverse().ToList();
    }
}
