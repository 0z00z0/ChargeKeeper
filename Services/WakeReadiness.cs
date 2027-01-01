using System.Diagnostics;
using System.Net.NetworkInformation;
using Windows.System.Power;

namespace ChargeKeeper.Services;

// Whether a wake packet can be expected to wake the computer. Windows' own wake list is the
// evidence; an adapter's own wake property is not.
internal static class WakeReadiness
{
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(5);
    private static volatile IReadOnlyList<string>? _armed;
    private static long _readAt;
    private static int _reading;

    /// <summary>The last reading, or null where there is none. Never waits: a stale list is re-read
    /// in the background.</summary>
    public static bool? Current
    {
        get
        {
            long at = Interlocked.Read(ref _readAt);
            if ((at == 0 || Environment.TickCount64 - at > Fresh.TotalMilliseconds)
                && Interlocked.Exchange(ref _reading, 1) == 0)
                Task.Run(Refresh);

            if (_armed is not { } armed) return null;
            try
            {
                return Decide(armed, WiredAdapters(),
                    PowerManager.PowerSupplyStatus != PowerSupplyStatus.NotPresent);
            }
            catch (Exception ex)
            {
                AppLog.Error("WakeReadiness.Current", ex);
                return null;
            }
        }
    }

    internal static bool? Decide(IReadOnlyList<string>? armed, IEnumerable<string> wired, bool onMains) =>
        armed is null ? null : onMains && wired.Any(w => armed.Contains(w, StringComparer.OrdinalIgnoreCase));

    private static IEnumerable<string> WiredAdapters() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.NetworkInterfaceType == NetworkInterfaceType.Ethernet)
            .Select(n => n.Description);

    private static void Refresh()
    {
        try { _armed = ReadArmed(); }
        finally
        {
            Interlocked.Exchange(ref _readAt, Environment.TickCount64);
            Interlocked.Exchange(ref _reading, 0);
        }
    }

    private static IReadOnlyList<string>? ReadArmed()
    {
        try
        {
            using var child = Process.Start(new ProcessStartInfo(
                Path.Combine(Environment.SystemDirectory, "powercfg.exe"), "/devicequery wake_armed")
            {
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            });
            if (child is null) return null;

            string output = child.StandardOutput.ReadToEnd();
            if (!child.WaitForExit(10_000) || child.ExitCode != 0) return null;
            return output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        }
        catch (Exception ex)
        {
            AppLog.Error("WakeReadiness.ReadArmed", ex);
            return null;
        }
    }
}
