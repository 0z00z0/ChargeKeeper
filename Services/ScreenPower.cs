using ChargeKeeper.Helpers;

namespace ChargeKeeper.Services;

// Through ChargeKeeper's own window, never by broadcast: a broadcast crashes a vendor service.
internal static class ScreenPower
{
    // 0 off, 1 on, 2 dimmed.
    private static volatile int _state = 1;
    private static IntPtr _window;
    private static IntPtr _registration;
    private static System.Threading.Timer? _retry;

    /// <summary>Raised off the UI thread when Windows reports a new display state.</summary>
    public static event Action? Changed;

    public static bool IsOn => _state != 0;

    public static void Start(IntPtr window)
    {
        _window = window;
        if (_registration == IntPtr.Zero)
            _registration = NativeMethods.RegisterDisplayNotification(state =>
            {
                _state = state;
                Changed?.Invoke();
            });
    }

    public static void Stop()
    {
        _retry?.Dispose();
        _retry = null;
        NativeMethods.UnregisterPowerNotification(_registration);
        _registration = IntPtr.Zero;
    }

    /// <summary>Refused while Modern Standby is active: the screen going off starts it.</summary>
    public static bool TurnOff(ActionCause cause)
    {
        if (_window == IntPtr.Zero || StandbyCapability.Read() is not { ModernStandby: false })
        {
            PowerLog.Event("The screen was not turned off: Modern Standby is active or unreadable", cause);
            return false;
        }

        bool posted = NativeMethods.PostMonitorPower(_window, on: false);
        PowerLog.Event(posted ? "The screen was turned off" : "Windows refused to turn the screen off", cause);
        return posted;
    }

    public static void TurnOn(ActionCause cause)
    {
        if (_window == IntPtr.Zero) return;

        NativeMethods.PostMonitorPower(_window, on: true);
        // The movement keeps Windows from turning the screen off again at once.
        NativeMethods.NudgeMouse();
        PowerLog.Event("The screen was turned on", cause);

        _retry?.Dispose();
        _retry = new System.Threading.Timer(_ =>
        {
            if (IsOn) return;
            PowerLog.Say($"The screen stayed off, so the display topology was applied again ({NativeMethods.ReapplyDisplayTopology()}).");
        }, null, TimeSpan.FromSeconds(2), System.Threading.Timeout.InfiniteTimeSpan);
    }
}
