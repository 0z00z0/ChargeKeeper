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
    private static readonly Lock _retryGate = new();
    private static int _turn;

    /// <summary>Raised off the UI thread when Windows reports a new display state.</summary>
    public static event Action? Changed;

    /// <summary>Raised where the screen is still off after the retry, with the attempt's number.</summary>
    public static event Action<int>? TurnOnFailed;

    /// <summary>The number of the latest off or on.</summary>
    public static int Turn { get { lock (_retryGate) return _turn; } }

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
        CancelRetry();
        NativeMethods.UnregisterPowerNotification(_registration);
        _registration = IntPtr.Zero;
    }

    private static void CancelRetry()
    {
        lock (_retryGate)
        {
            _turn++;
            _retry?.Dispose();
            _retry = null;
        }
    }

    /// <summary>Refused while Modern Standby is active: the screen going off starts it.</summary>
    public static bool TurnOff(ActionCause cause)
    {
        if (_window == IntPtr.Zero || StandbyCapability.Read() is not { ModernStandby: false })
        {
            PowerLog.Event("The screen was not turned off: Modern Standby is active or unreadable", cause);
            return false;
        }

        // A pending retry would turn the screen back on.
        CancelRetry();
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

        lock (_retryGate)
        {
            _retry?.Dispose();
            int turn = ++_turn;
            bool retried = false;
            _retry = new System.Threading.Timer(_ =>
            {
                lock (_retryGate)
                {
                    if (turn != _turn) return;
                    if (!retried)
                    {
                        if (IsOn) return;
                        retried = true;
                        NativeMethods.PostMonitorPower(_window, on: true);
                        NativeMethods.NudgeMouse();
                        PowerLog.Say($"The screen stayed off, so it was told again and the display topology applied again ({NativeMethods.ReapplyDisplayTopology()}).");
                        _retry?.Change(TimeSpan.FromSeconds(2), System.Threading.Timeout.InfiniteTimeSpan);
                        return;
                    }
                    PowerLog.Say($"The screen is {(IsOn ? "on" : "still off")} after the retry.");
                    if (IsOn) return;
                }
                // Outside the retry lock: the listener takes its own lock and then this one.
                TurnOnFailed?.Invoke(turn);
            }, null, TimeSpan.FromSeconds(2), System.Threading.Timeout.InfiniteTimeSpan);
        }
    }
}
