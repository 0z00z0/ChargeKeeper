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

    private static long _suspendedAwakeMs = Never;

    /// <summary>Windows is about to suspend. Kept as awake time, which stands still during sleep.</summary>
    public static void Suspending() => Interlocked.Exchange(ref _suspendedAwakeMs,
        Helpers.NativeMethods.UnbiasedAwakeTime() is { } awake ? (long)awake.TotalMilliseconds : Never);

    /// <summary>True until the computer has been awake 35 seconds after a suspend: the window and the
    /// command's own wait. An unattended wake-up raises no resume, and a user's can raise it late.</summary>
    public static bool JustSlept =>
        Interlocked.Read(ref _suspendedAwakeMs) is var at && at != Never
        && Helpers.NativeMethods.UnbiasedAwakeTime() is { } awake && awake.TotalMilliseconds - at < WindowMs + 5_000;

    /// <summary>True when a resume came after the press, or within 30 seconds before it.</summary>
    public static bool IsStale(long receivedAt, long? resumedAt) => resumedAt >= receivedAt - WindowMs;
}
