using System.Diagnostics;

namespace TextToSpeech.Core.Diagnostics;

/// <summary>
/// Timeline of one click on a word, written to the app log so a slow click can be pinned to a step: the click, the jump,
/// the speak request, the audio being ready, the device taking it, the first sample played. Each line has the milliseconds
/// since the click, the step name and the thread; never any text. Inactive (a single volatile read) unless a click started it,
/// and stops by itself after <see cref="WindowMs"/>.
/// </summary>
public static class ClickTrace
{
    public const long WindowMs = 20_000;

    private static long startedAt;   // Stopwatch timestamp of the click; 0 = no trace running
    private static int id;

    public static void Start(string step)
    {
        Volatile.Write(ref startedAt, Math.Max(1, Stopwatch.GetTimestamp()));
        Interlocked.Increment(ref id);
        Write(step);
    }

    public static void Mark(string step)
    {
        if (Volatile.Read(ref startedAt) != 0) Write(step);
    }

    /// <summary>Marks a step once per trace (for things that repeat, such as reading audio).</summary>
    public static bool MarkOnce(string step, ref int doneForId)
    {
        int current = Volatile.Read(ref id);
        if (Volatile.Read(ref startedAt) == 0 || Interlocked.Exchange(ref doneForId, current) == current) return false;
        Write(step);
        return true;
    }

    private static void Write(string step)
    {
        long start = Volatile.Read(ref startedAt);
        if (start == 0) return;
        long ms = (long)((Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency);
        if (ms > WindowMs)
        {
            Volatile.Write(ref startedAt, 0);
            return;
        }
        AppLog.Info($"click-trace #{Volatile.Read(ref id)} +{ms} ms: {step} (thread {Environment.CurrentManagedThreadId})");
    }
}
