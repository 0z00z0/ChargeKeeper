using System.Diagnostics;
using ChargeKeeper.Helpers;
using Windows.System.Power;

namespace ChargeKeeper.Services;

/// <summary>What the dashboard's camera button reports.</summary>
internal enum CameraControlStatus { Off, On, RestartPending, PausedBattery, PausedLid, PausedKeepAwake, Failed, AccessOff }

// The one path the dashboard, Settings and MQTT share; the decisions are ScreenCameraPolicy's.
internal static class ScreenCameraService
{
    private static readonly TimeSpan TickEvery = TimeSpan.FromMilliseconds(500);

    public const string BatteryWarning = "On battery, this drains faster and the computer no longer sleeps by itself.";

    public static ModernStandbySwitch Standby { get; } = new(
        new RegistryStandbyOverrideStore(),
        StandbyCapability.Read,
        () => DateTime.UtcNow,
        () => DateTime.UtcNow - TimeSpan.FromMilliseconds(Environment.TickCount64));

    private static readonly ExecutionStateHolder _holder = new("ScreenCamera", "camera screen control",
        flags => (flags & NativeMethods.ES_DISPLAY_REQUIRED) != 0
            ? "OS keep-awake hold taken for the computer and the screen"
            : "OS keep-awake hold taken for the computer",
        "ScreenCameraService.Hold");

    // Guards everything below; camera events and the timer arrive on their own threads. Settings are
    // read while it is held, so nothing that holds the settings lock may take it.
    private static readonly Lock _gate = new();
    private static ScreenCameraPolicy _policy = new(DateTime.UtcNow);
    private static System.Threading.Timer? _timer;
    private static CameraSource? _source;
    private static CameraMotion? _camera;
    private static bool _opening, _accessOff, _offByUs, _running;
    private static DateTime _offAt, _ignoreInputUntil;
    private static uint? _lastInput;
    private static uint _held = NativeMethods.ES_CONTINUOUS;
    private static volatile Reading _reading = new(CameraControlStatus.Off, null);
    private static double _threshold = 1;

    private sealed record Reading(CameraControlStatus Status, bool? Presence);

    /// <summary>Raised off the UI thread when a switch, the status, presence or the screen moves.</summary>
    public static event Action? Changed;

    public static bool HasCamera => _source is not null;

    public static bool IsEnabled => SettingsService.Read(s => s.ScreenCameraEnabled);

    // Read without the gate: the MQTT surface reads these while holding the settings lock.
    public static CameraControlStatus Status => _reading.Status;

    public static bool? Presence => _reading.Presence;

    public static bool OnBattery => PowerManager.PowerSupplyStatus == PowerSupplyStatus.NotPresent;

    /// <summary>Whether switching camera control on has to be confirmed first.</summary>
    public static bool NeedsBatteryConsent => OnBattery && !SettingsService.Read(s => s.ScreenCameraBatteryAccepted);

    public static async void Start(IntPtr window)
    {
        try
        {
            ScreenPower.Start(window);
            ScreenPower.Changed += Raise;
            _running = true;
            // A run that ended with the screen off must not leave it there.
            if (IsEnabled) ScreenPower.TurnOn(ActionCause.Startup());

            _source = CameraMotion.Choose(await CameraMotion.FindAsync());
            AppLog.Info(_source is null
                ? "Camera screen control: no camera found."
                : $"Camera screen control: the {(_source.Infrared ? "infrared" : "ordinary")} camera \"{_source.Name}\" is the one used.");
        }
        catch (Exception ex) { AppLog.Error("ScreenCameraService.Start", ex); }

        lock (_gate)
        {
            if (!_running) return;
            _policy = new ScreenCameraPolicy(DateTime.UtcNow);
            _lastInput = NativeMethods.LastInputTick();
            _timer = new System.Threading.Timer(_ => Tick(), null, TickEvery, TickEvery);
        }
        Raise();
    }

    public static void Stop()
    {
        lock (_gate)
        {
            _running = false;
            _timer?.Dispose();
            _timer = null;
            CloseCamera();
            if (_offByUs) TurnScreenOn(ActionCause.ApplicationClosing());
            Hold(NativeMethods.ES_CONTINUOUS);
        }
        ScreenPower.Changed -= Raise;
        ScreenPower.Stop();
    }

    // ── Commands ────────────────────────────────────────────────────────────────────────────────

    /// <summary>Why camera control cannot be switched to this, or null where it can.</summary>
    public static string? CameraRefusal(bool on) =>
        !on ? null
        : !HasCamera ? "No camera found on this computer."
        : OnBattery ? "Camera screen control is not switched on while on battery."
        : null;

    /// <summary>Why the screen cannot be switched to this, or null where it can.</summary>
    public static string? ScreenRefusal(bool on) =>
        on ? null
        : StandbyCapability.Read() is not { ModernStandby: false } ? "Modern Standby is active."
        : KeepAwakeHoldsScreen() ? "Keep Awake holds the screen on."
        : null;

    /// <summary>Switches camera control, and Run with screen off with it.</summary>
    public static bool SetEnabled(bool on, bool acceptBattery, ActionCause cause)
    {
        if (on && (!HasCamera || (NeedsBatteryConsent && !acceptBattery))) return false;

        try
        {
            if (!on || Standby.State is not (RunScreenOffState.NoModernStandby or RunScreenOffState.Unreadable))
                Standby.FollowCamera(on);
        }
        catch (Exception ex)
        {
            AppLog.Error("ScreenCameraService.SetEnabled", ex);
            return false;
        }

        SettingsService.Update(s =>
        {
            s.ScreenCameraEnabled = on;
            s.ScreenCameraBatteryAccepted = on && (s.ScreenCameraBatteryAccepted || acceptBattery);
        });
        PowerLog.Event($"Camera screen control switched {(on ? "on" : "off")}", cause);
        AppStatus.Set($"Camera screen control switched {(on ? "on" : "off")}");

        lock (_gate)
        {
            _policy.Activity(DateTime.UtcNow);
            if (!on)
            {
                _accessOff = false;
                CloseCamera();
                if (_offByUs) TurnScreenOn(cause);
            }
        }
        ReportPendingRestart();
        Raise();
        return true;
    }

    /// <summary>Switching it off also switches camera control off.</summary>
    public static bool SetRunWithScreenOff(bool on, ActionCause cause)
    {
        if (!on && IsEnabled) SetEnabled(false, false, cause);
        try { Standby.Set(on); }
        catch (Exception ex)
        {
            AppLog.Error("ScreenCameraService.SetRunWithScreenOff", ex);
            return false;
        }
        PowerLog.Event($"Run with screen off switched {(on ? "on" : "off")}", cause);
        ReportPendingRestart();
        Raise();
        return true;
    }

    public static void SetScreen(bool on, ActionCause cause)
    {
        lock (_gate)
        {
            if (on)
            {
                _policy.Activity(DateTime.UtcNow);
                TurnScreenOn(cause);
            }
            else if (ScreenRefusal(false) is null) TurnScreenOff(cause);
        }
        Raise();
    }

    /// <summary>Restarts the computer. Never forced, so an application with unsaved work can stop it.</summary>
    public static void Restart(ActionCause cause)
    {
        PowerLog.Event("Restarting the computer", cause);
        try
        {
            Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), "/r /t 0")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            });
        }
        catch (Exception ex) { AppLog.Error("ScreenCameraService.Restart", ex); }
    }

    private static void ReportPendingRestart()
    {
        try
        {
            if (ModernStandbySwitch.IsPending(Standby.State)) AppStatus.Set("A restart is needed to finish the change");
        }
        catch (Exception ex) { AppLog.Error("ScreenCameraService.ReportPendingRestart", ex); }
    }

    // ── The loop ────────────────────────────────────────────────────────────────────────────────

    private static bool KeepAwakeHoldsScreen() =>
        KeepAwakeService.Current is not null && SettingsService.Read(s => s.KeepAwakeDisplayOn);

    private static CameraPause ReadPause()
    {
        if (StandbyCapability.Read() is not { ModernStandby: false }) return CameraPause.RestartPending;
        if (ScriptLidTrigger.CurrentlyClosed == true) return CameraPause.LidShut;
        if (KeepAwakeHoldsScreen()) return CameraPause.KeepAwake;
        return NeedsBatteryConsent ? CameraPause.Battery : CameraPause.None;
    }

    private static void Tick()
    {
        // A slow tick is skipped rather than queued.
        if (!_gate.TryEnter()) return;
        bool moved = false;
        try
        {
            if (!_running) return;
            var now = DateTime.UtcNow;
            var (enabled, delay, sensitivity) = SettingsService.Read(s =>
                (s.ScreenCameraEnabled, s.ScreenCameraDelaySeconds, s.ScreenCameraSensitivity));
            _threshold = ScreenCameraPolicy.Threshold(sensitivity);
            bool active = enabled && HasCamera;
            var pause = active ? ReadPause() : CameraPause.None;

            if (NativeMethods.LastInputTick() is { } tick && tick != _lastInput)
            {
                _lastInput = tick;
                if (now >= _ignoreInputUntil)
                {
                    _policy.Activity(now);
                    if (_offByUs) TurnScreenOn("keyboard, mouse or touch input");
                }
            }
            // Windows turned it on by itself.
            if (_offByUs && ScreenPower.IsOn && now - _offAt > ScreenCameraPolicy.IgnoreAfterOff)
            {
                _offByUs = false;
                _policy.ScreenTurnedOn();
                _policy.Activity(now);
            }

            var inputs = new ScreenCameraInputs(active, pause, _offByUs, TimeSpan.FromSeconds(delay));
            bool failedBefore = _policy.Failed;
            var step = _policy.Tick(now, inputs);
            if (_policy.Failed && !failedBefore) ReportFailure("no frame arrived for 15 seconds");

            if (step.TurnOn) TurnScreenOn(pause == CameraPause.None ? "the camera failing" : "camera screen control pausing");
            if (step.TurnOff) TurnScreenOff("no movement or input");

            if (!step.CameraWanted) CloseCamera();
            else if (_camera is null && !_opening) _ = OpenCameraAsync(_source!);

            Hold(active && pause == CameraPause.None
                     ? NativeMethods.ES_CONTINUOUS | NativeMethods.ES_SYSTEM_REQUIRED
                       | (_offByUs ? 0 : NativeMethods.ES_DISPLAY_REQUIRED)
                     : _offByUs ? NativeMethods.ES_CONTINUOUS | NativeMethods.ES_SYSTEM_REQUIRED
                                : NativeMethods.ES_CONTINUOUS);

            var status = !enabled ? CameraControlStatus.Off
                : pause switch
                {
                    CameraPause.RestartPending => CameraControlStatus.RestartPending,
                    CameraPause.LidShut        => CameraControlStatus.PausedLid,
                    CameraPause.KeepAwake      => CameraControlStatus.PausedKeepAwake,
                    CameraPause.Battery        => CameraControlStatus.PausedBattery,
                    _ => _accessOff ? CameraControlStatus.AccessOff
                         : _policy.Failed || !HasCamera ? CameraControlStatus.Failed
                         : CameraControlStatus.On,
                };
            var presence = _policy.Presence(now, inputs);
            if (status != _reading.Status && status is not (CameraControlStatus.Off or CameraControlStatus.On))
            {
                PowerLog.Say(Describe(status) + ".");
                AppStatus.Set(Describe(status));
            }
            var reading = new Reading(status, presence);
            moved = reading != _reading;
            _reading = reading;
        }
        catch (Exception ex) { AppLog.Error("ScreenCameraService.Tick", ex); }
        finally { _gate.Exit(); }

        if (moved) Raise();
    }

    /// <summary>The camera button's tooltip and the Settings caption.</summary>
    public static string Describe(CameraControlStatus status) => "Camera screen control" + status switch
    {
        CameraControlStatus.Off             => ": off",
        CameraControlStatus.On              => ": on",
        CameraControlStatus.RestartPending  => ": starts after a restart",
        CameraControlStatus.PausedBattery   => ": paused on battery",
        CameraControlStatus.PausedLid       => ": paused while the lid is shut",
        CameraControlStatus.PausedKeepAwake => ": paused by Keep Awake",
        CameraControlStatus.AccessOff       => ": camera access is off in Windows",
        _                                   => ": camera not available, screen stays on",
    };

    private static void TurnScreenOff(ActionCause cause)
    {
        if (!ScreenPower.TurnOff(cause)) return;
        _offByUs = true;
        _offAt = DateTime.UtcNow;
        _policy.ScreenTurnedOff(_offAt);
        AppStatus.Set("Screen turned off");
    }

    private static void TurnScreenOn(ActionCause cause)
    {
        _offByUs = false;
        _policy.ScreenTurnedOn();
        // The mouse movement that follows is not somebody at the computer.
        _ignoreInputUntil = DateTime.UtcNow + TimeSpan.FromSeconds(1);
        ScreenPower.TurnOn(cause);
        _lastInput = NativeMethods.LastInputTick();
        AppStatus.Set("Screen turned on");
    }

    private static async Task OpenCameraAsync(CameraSource source)
    {
        _opening = true;
        try
        {
            var camera = await CameraMotion.OpenAsync(source).ConfigureAwait(false);
            lock (_gate)
            {
                if (!_running || !IsEnabled) { camera.Dispose(); return; }
                camera.Frame   += () => { lock (_gate) if (_camera == camera) _policy.Frame(DateTime.UtcNow); };
                camera.Changed += percent => OnChanged(camera, percent);
                camera.Failed  += message => OnFailed(camera, message);
                _camera = camera;
                _accessOff = false;
                _policy.CameraOpened(DateTime.UtcNow);
                AppLog.Info("Camera screen control: camera opened.");
            }
        }
        catch (Exception ex)
        {
            lock (_gate)
            {
                bool first = !_policy.Failed;
                _accessOff = ex is UnauthorizedAccessException;
                _policy.CameraFailed(DateTime.UtcNow);
                if (first) ReportFailure(ex.Message);
                if (_offByUs) TurnScreenOn("the camera failing");
            }
        }
        finally { _opening = false; }
    }

    private static void OnChanged(CameraMotion camera, double percent)
    {
        lock (_gate)
        {
            if (_camera != camera || !_policy.Motion(DateTime.UtcNow, percent, _threshold)) return;
            if (_offByUs) TurnScreenOn($"movement in front of the camera ({percent:0.##} % changed)");
            else CloseCamera();
        }
    }

    private static void OnFailed(CameraMotion camera, string message)
    {
        lock (_gate)
        {
            if (_camera != camera) return;
            _camera = null;
            _policy.CameraFailed(DateTime.UtcNow);
            ReportFailure(message);
            if (_offByUs) TurnScreenOn("the camera failing");
        }
        // Outside the gate: disposing waits for a frame handler that may be waiting on it.
        camera.Dispose();
    }

    private static void ReportFailure(string why)
    {
        AppLog.Info($"Camera screen control: the camera failed, so the screen stays on: {why}");
        AppStatus.Set("Camera failed, the screen stays on");
    }

    private static void CloseCamera()
    {
        _policy.CameraClosed();
        if (_camera is not { } camera) return;
        _camera = null;
        // Off this thread, which holds the gate the frame handler takes.
        Task.Run(camera.Dispose);
        AppLog.Info("Camera screen control: camera closed.");
    }

    private static void Hold(uint flags)
    {
        if (flags == _held) return;
        _held = flags;
        _holder.EnsureStarted();
        _holder.Post(flags);
    }

    private static void Raise()
    {
        try { Changed?.Invoke(); }
        catch (Exception ex) { AppLog.Error("ScreenCameraService.Changed", ex); }
    }
}
