namespace ChargeKeeper.Helpers;

/// <summary>
/// What this process's command line says it is here for. Argv-only, so <see cref="Program.Main"/>
/// can branch on it before any of the machinery those branches exist to avoid has loaded. Every
/// field is a fact about the LAUNCH, never about state.
/// </summary>
internal sealed record StartupArgs(
    bool IsDebugCommand, bool IsWatchdogProbe, int? CameraProbeSeconds = null, bool IsRemoveAutomaticLogon = false)
{
    /// <summary>Run by the uninstaller (ChargeKeeper.iss).</summary>
    internal const string RemoveAutomaticLogonArg = "/remove-automatic-logon";

    internal static StartupArgs Parse(string[] args) => new(
        IsDebugCommand:  CrashDumps.ParseDebugCommand(args) != CrashDumps.DebugCommand.None,
        IsWatchdogProbe: args.Contains(TaskDefinitions.WatchdogArg),
        CameraProbeSeconds: ParseCameraProbe(args),
        IsRemoveAutomaticLogon: args.Contains(RemoveAutomaticLogonArg, StringComparer.OrdinalIgnoreCase));

    /// <summary>The length of a <c>/debug camera [seconds]</c> run, or null.</summary>
    private static int? ParseCameraProbe(string[] args)
    {
        int i = Array.FindIndex(args, a => string.Equals(a, "/debug", StringComparison.OrdinalIgnoreCase));
        if (i < 0 || i + 1 >= args.Length || !string.Equals(args[i + 1], "camera", StringComparison.OrdinalIgnoreCase))
            return null;
        return i + 2 < args.Length && int.TryParse(args[i + 2], out int s) ? Math.Clamp(s, 1, 600) : 30;
    }

    /// <summary>How many times <see cref="Program.TryAcquireSingleInstanceAsync"/> should retry, ~200 ms
    /// apart.</summary>
    internal int SingleInstanceAttempts =>
        IsWatchdogProbe ? 1
        : 3;   // ~400 ms — covers exit-then-relaunch by hand
}
