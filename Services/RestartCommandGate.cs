namespace ChargeKeeper.Services;

/// <summary>Keeps a restart press that was buffered around sleep from restarting the computer at
/// resume. Ticks are <see cref="Environment.TickCount64"/>.</summary>
internal static class RestartCommandGate
{
    private const long WindowMs = 30_000;
    private const long Never = long.MinValue;

    private static long _resumedAt = Never;

    /// <summary>The tick of the latest resume, or null before the first.</summary>
    public static long? ResumedAt => Interlocked.Read(ref _resumedAt) is var at && at != Never ? at : null;

    public static void Resumed() => Interlocked.Exchange(ref _resumedAt, Environment.TickCount64);

    /// <summary>True when a resume came after the press, or within 30 seconds before it.</summary>
    public static bool IsStale(long receivedAt, long? resumedAt) => resumedAt >= receivedAt - WindowMs;
}
