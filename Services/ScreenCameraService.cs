using System.Diagnostics;
using ChargeKeeper.Helpers;
using Windows.System.Power;

namespace ChargeKeeper.Services;

/// <summary>What the dashboard's camera button reports.</summary>
internal enum CameraControlStatus { Off, On, RestartPending, NotAccepted, PausedBattery, PausedLid, PausedKeepAwake, Failed, AccessOff }

// The one path the dashboard, Settings and MQTT share; the decisions are ScreenCameraPolicy's.
internal static class ScreenCameraService
{
    private static readonly TimeSpan TickEvery = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan SearchEvery = TimeSpan.FromSeconds(30);

    public const string BatteryWarning = "On battery, this drains faster and the computer no longer sleeps by itself.";

    public static ModernStandbySwitch Standby { get; } = new(
        new RegistryStandbyOverrideStore(),
        StandbyCapability.Read,
        () => DateTime.UtcNow,
        () => DateTime.UtcNow - TimeSpan.FromMilliseconds(Environment.TickCount64));

    private static readonly ExecutionStateHolder _holder = new("ScreenCamera", "Camera wake",
        flags => (flags & NativeMethods.ES_DISPLAY_REQUIRED) != 0
            ? "OS keep-awake hold taken for the computer and the screen"
            : "OS keep-awake hold taken for the computer",
        "ScreenCameraService.Hold");

    // Guards everything below; camera events and the timer arrive on their own threads. Settings are
    // read while it is held, so nothing that holds the settings lock may take it.
    private static readonly Lock _gate = new();
    private static ScreenCameraPolicy _policy = new(DateTime.UtcNow);
    private static System.Threading.Timer? _timer;
    private static volatile CameraSource? _source;
    private static CameraMotion? _camera;
    private static volatile bool _searching;
    private static bool _searchFailed;
    private static DateTime _searchAt;
    private static bool _opening, _accessOff, _offByUs, _running;
    private static DateTime _offAt, _ignoreInputUntil;
    private static uint? _lastInput;
    private static uint _held = NativeMethods.ES_CONTINUOUS;
    private static volatile Reading _reading = new(CameraControlStatus.Off, null);
    private static double _threshold = ScreenCameraPolicy.DefaultSensitivity;
    private static int _attempt;
    // The attempt a failure may put back: one that came from movement or a command.
    private static int _wakeTurn;
    private static bool _waitLogged;
    private static DateTime _openedUtc, _watchRetryAt;
    private static double _lastPercent, _peakWhileOff;
    private static volatile bool _watching;
    private static double _live = double.NaN;

    private sealed record Reading(CameraControlStatus Status, bool? Presence);

    /// <summary>Raised off the UI thread when a switch, the status, presence or the screen moves.</summary>
    public static event Action? Changed;

    /// <summary>Raised off the gate when a camera is found where there was none.</summary>
    public static event Action? CameraFound;

    public static bool HasCamera => _source is not null;

    public static bool IsEnabled => SettingsService.Read(s => s.ScreenCameraEnabled);

    // Read without the gate: the MQTT surface reads these while holding the settings lock.
    public static CameraControlStatus Status => _reading.Status;

    public static bool? Presence => _reading.Presence;

    /// <summary>The latest share of changed pixels in percent, or null with no open camera.</summary>
    public static double? LiveChange => Volatile.Read(ref _live) is var v && double.IsNaN(v) ? null : v;

    /// <summary>Holds the camera open for the live reading. Takes no lock; the next tick acts on it.</summary>
    public static void Watch(bool on) => _watching = on;

    public static bool OnBattery => PowerManager.PowerSupplyStatus == PowerSupplyStatus.NotPresent;

    /// <summary>Whether switching camera control on has to be confirmed first.</summary>
    public static bool NeedsBatteryConsent => OnBattery && !SettingsService.Read(s => s.ScreenCameraBatteryAccepted);

    public static async void Start(IntPtr window)
    {
        try
        {
            ScreenPower.Start(window);
            ScreenPower.Changed += Raise;
            ScreenPower.TurnOnFailed += OnTurnOnFailed;
            _running = true;
            // A run that ended with the screen off must not leave it there.
            if (IsEnabled) ScreenPower.TurnOn(ActionCause.Startup());

            _source = CameraMotion.Choose(await CameraMotion.FindAsync());
            if (_source is { } found) LogChosen(found);
            else AppLog.Info("Camera wake: no camera found.");
        }
        catch (Exception ex) { AppLog.Error("ScreenCameraService.Start", ex); }

        lock (_gate)
        {
            if (!_running) return;
            _policy = new ScreenCameraPolicy(DateTime.UtcNow);
            _lastInput = NativeMethods.LastInputTick();
            _searchAt = DateTime.UtcNow + SearchEvery;
            _timer = new System.Threading.Timer(_ => Tick(), null, TickEvery, TickEvery);
        }
        Raise();
        if (HasCamera) RaiseCameraFound();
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
        ScreenPower.TurnOnFailed -= OnTurnOnFailed;
        ScreenPower.Stop();
    }

    // ── Commands ────────────────────────────────────────────────────────────────────────────────

    /// <summary>Why camera control cannot be switched to this, or null where it can.</summary>
    public static string? CameraRefusal(bool on) =>
        !on ? null
        : !HasCamera ? "No camera found on this computer."
        : OnBattery ? "Camera wake is not switched on while on battery."
        : null;

    /// <summary>Why the screen cannot be switched to this, or null where it can.</summary>
    public static string? ScreenRefusal(bool on) =>
        on ? null
        : StandbyCapability.Read() is not { ModernStandby: false } ? "Modern Standby is active."
        : KeepAwakeHoldsScreen() ? "Keep Awake holds the screen on."
        : null;

    /// <summary>Switches Camera wake; switching it on chooses Keep running.</summary>
    public static bool SetEnabled(bool on, bool acceptBattery, ActionCause cause)
    {
        if (on && (!HasCamera || (NeedsBatteryConsent && !acceptBattery))) return false;

        try
        {
            if (on && Standby.State is not (RunScreenOffState.NoModernStandby or RunScreenOffState.Unreadable))
                Standby.Set(true);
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
        PowerLog.Event($"Camera wake switched {(on ? "on" : "off")}", cause);
        AppStatus.Set($"Camera wake switched {(on ? "on" : "off")}");

        lock (_gate)
        {
            _policy.Activity(DateTime.UtcNow);
            if (!on)
            {
                _accessOff = false;
                if (!_watching) CloseCamera();
                if (_offByUs) TurnScreenOn(cause);
            }
        }
        ReportPendingRestart();
        Raise();
        return true;
    }

    /// <summary>Switching it off also switches Camera wake off.</summary>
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
                TurnScreenOn(cause, retryable: true);
            }
            else if (ScreenRefusal(false) is null) TurnScreenOff(cause);
        }
        Raise();
    }

    /// <summary>Raises <see cref="Changed"/> after a setting the camera surfaces show was written.</summary>
    public static void Refresh() => Raise();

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
            // Whether or not Camera wake is on: its switch is unavailable without a camera.
            if (_source is null && !_searching && now >= _searchAt)
            {
                _searchAt = now + SearchEvery;
                _ = SearchAsync();
            }
            var (enabled, delay, sensitivity) = SettingsService.Read(s =>
                (s.ScreenCameraEnabled, s.ScreenCameraDelaySeconds, s.ScreenCameraSensitivityPercent));
            _threshold = sensitivity;
            bool watching = _watching && HasCamera;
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
            if (ScreenPower.IsOn) _policy.ScreenReportedOn();

            // Windows turned it on by itself.
            if (_offByUs && ScreenPower.IsOn && now - _offAt > ScreenCameraPolicy.IgnoreAfterOff)
            {
                _offByUs = false;
                _policy.ScreenTurnedOn();
                _policy.Activity(now);
            }

            // A camera that never answers counts as failed; one that opens later is dropped.
            if (_opening && _policy.OpenOverdue(now))
            {
                _attempt++;
                _opening = false;
                _policy.CameraFailed(now);
                _watchRetryAt = now + ScreenCameraPolicy.Retry;
                ReportFailure("the camera did not open within 20 seconds");
                if (_offByUs) TurnScreenOn("the camera failing");
            }

            var inputs = new ScreenCameraInputs(active, pause, _offByUs, TimeSpan.FromSeconds(delay));
            bool failedBefore = _policy.Failed;
            var step = _policy.Tick(now, inputs);
            if (_policy.Failed && !failedBefore) ReportFailure("no frame arrived for 15 seconds");

            if (step.TurnOn) TurnScreenOn(pause == CameraPause.None ? "the camera failing" : "Camera wake pausing");
            if (step.TurnOff) TurnScreenOff("no movement or input");

            // A failed camera is released even while watched, so that it is opened anew.
            if (!step.CameraWanted && (!watching || _policy.Failed)) CloseCamera();
            else if (_camera is null && !_opening && (step.CameraWanted || now >= _watchRetryAt))
                _ = OpenCameraAsync();

            Hold(HoldFlags(active && pause == CameraPause.None));

            var status = !enabled ? CameraControlStatus.Off
                : pause switch
                {
                    CameraPause.RestartPending => Standby.State == RunScreenOffState.NotAccepted
                        ? CameraControlStatus.NotAccepted : CameraControlStatus.RestartPending,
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
    public static string StatusLine(CameraControlStatus status)
    {
        var text = Describe(status)["Camera wake: ".Length..];
        return char.ToUpperInvariant(text[0]) + text[1..];
    }

    public static string Describe(CameraControlStatus status) => "Camera wake" + status switch
    {
        CameraControlStatus.Off             => ": off",
        CameraControlStatus.On              => ": on",
        CameraControlStatus.RestartPending  => ": starts after a restart",
        CameraControlStatus.NotAccepted     => ": this computer did not accept the change",
        CameraControlStatus.PausedBattery   => ": paused on battery",
        CameraControlStatus.PausedLid       => ": paused while the lid is shut",
        CameraControlStatus.PausedKeepAwake => ": paused by Keep Awake",
        CameraControlStatus.AccessOff       => ": camera access is off in Windows",
        _                                   => ": camera not available, screen stays on",
    };

    private static uint HoldFlags(bool active) =>
        active ? NativeMethods.ES_CONTINUOUS | NativeMethods.ES_SYSTEM_REQUIRED
                 | (_offByUs ? 0 : NativeMethods.ES_DISPLAY_REQUIRED)
        : _offByUs ? NativeMethods.ES_CONTINUOUS | NativeMethods.ES_SYSTEM_REQUIRED
        : NativeMethods.ES_CONTINUOUS;

    private static void TurnScreenOff(ActionCause cause)
    {
        // The display hold is released before the screen is told to go off.
        var held = _held;
        if ((held & NativeMethods.ES_DISPLAY_REQUIRED) != 0)
            Hold((held & ~NativeMethods.ES_DISPLAY_REQUIRED) | NativeMethods.ES_SYSTEM_REQUIRED);
        if (!ScreenPower.TurnOff(cause)) { Hold(held); return; }
        _offByUs = true;
        _offAt = DateTime.UtcNow;
        _peakWhileOff = 0;
        _policy.ScreenTurnedOff(_offAt);
        AppStatus.Set("Screen turned off");
    }

    private static void TurnScreenOn(ActionCause cause, bool retryable = false)
    {
        if (_offByUs)
            PowerLog.Say(FormattableString.CurrentCulture(
                $"Camera wake turning the screen on after {(DateTime.UtcNow - _offAt).TotalSeconds:0} s off: last change {_lastPercent:0.##} %, highest {_peakWhileOff:0.##} %, threshold {_threshold:0.##} %."));
        _offByUs = false;
        _policy.ScreenTurnedOn();
        // The mouse movement that follows is not somebody at the computer.
        _ignoreInputUntil = DateTime.UtcNow + TimeSpan.FromSeconds(1);
        // The display hold is taken before the screen is told to come on.
        if (_running && IsEnabled) Hold(HoldFlags(true));
        ScreenPower.TurnOn(cause);
        _wakeTurn = retryable ? ScreenPower.Turn : 0;
        _lastInput = NativeMethods.LastInputTick();
        AppStatus.Set("Screen turned on");
    }

    // The screen counts as off by us again, so that later movement tries again.
    private static void OnTurnOnFailed(int turn)
    {
        lock (_gate)
        {
            if (!_running || turn != _wakeTurn || turn != ScreenPower.Turn || ScreenPower.IsOn || _offByUs) return;
            // Marked while paused or with a failed camera, every tick would turn it on again.
            if (!HasCamera || !IsEnabled || ReadPause() != CameraPause.None || _policy.Failed) return;

            var now = DateTime.UtcNow;
            _offByUs = true;
            _offAt = now;
            _peakWhileOff = 0;
            _waitLogged = false;
            _policy.ScreenTurnedOff(now);
            _policy.WakeFailed(now);
            Hold(HoldFlags(true));
            // The retry's own mouse movement is not a person.
            _lastInput = NativeMethods.LastInputTick();
        }
    }

    private static bool MovementMayWake(DateTime now)
    {
        bool locked = _policy.HasWakeFailed && NativeMethods.IsSessionLocked() == true;
        if (locked && !_waitLogged)
        {
            _waitLogged = true;
            PowerLog.Say("Camera wake: movement waits for the computer to be unlocked.");
        }
        return _policy.MayWake(now, locked);
    }

    private static async Task SearchAsync()
    {
        // Called with the gate held, so the rest always resumes off it.
        _searching = true;
        try
        {
            var source = await Task.Run(async () => CameraMotion.Choose(await CameraMotion.FindAsync()))
                .ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
            if (source is null) return;
            lock (_gate)
            {
                if (!_running) return;
                _source = source;
            }
            LogChosen(source);
            Raise();
            RaiseCameraFound();
        }
        catch (Exception ex)
        {
            if (!_searchFailed) AppLog.Error("ScreenCameraService.SearchAsync", ex);
            _searchFailed = true;
        }
        finally { _searching = false; }
    }

    private static void LogChosen(CameraSource source) =>
        AppLog.Info($"Camera wake: the {(source.Infrared ? "infrared" : "ordinary")} camera \"{source.Name}\" is the one used.");

    private static async Task OpenCameraAsync()
    {
        // Called with the gate held.
        _opening = true;
        int attempt = ++_attempt;
        _policy.CameraOpening(DateTime.UtcNow);
        try
        {
            // Looked for at every open: a reconnected camera can have a new identifier.
            var (camera, source) = await Task.Run(async () =>
            {
                var found = CameraMotion.Choose(await CameraMotion.FindAsync())
                            ?? throw new InvalidOperationException("The camera is gone.");
                return (await CameraMotion.OpenAsync(found), found);
            }).ConfigureAwait(false);
            lock (_gate)
            {
                if (attempt != _attempt || !_running || !(IsEnabled || _watching)) { camera.Dispose(); return; }
                if (source.SourceId != _source?.SourceId || source.GroupId != _source?.GroupId) LogChosen(source);
                _source = source;
                camera.Frame   += () => { lock (_gate) if (_camera == camera) _policy.Frame(DateTime.UtcNow); };
                camera.Changed += percent => OnChanged(camera, percent);
                camera.Failed  += message => OnFailed(camera, message);
                _camera = camera;
                _accessOff = false;
                _openedUtc = DateTime.UtcNow;
                _policy.CameraOpened(_openedUtc);
                AppLog.Info("Camera wake: camera opened.");
            }
        }
        catch (Exception ex)
        {
            lock (_gate)
            {
                if (attempt != _attempt) return;
                bool first = !_policy.Failed;
                _accessOff = ex is UnauthorizedAccessException;
                _policy.CameraFailed(DateTime.UtcNow);
                _watchRetryAt = DateTime.UtcNow + ScreenCameraPolicy.Retry;
                if (first) ReportFailure(ex.Message);
                if (_offByUs) TurnScreenOn("the camera failing");
            }
        }
        finally { lock (_gate) if (attempt == _attempt) _opening = false; }
    }

    private static void OnChanged(CameraMotion camera, double percent)
    {
        lock (_gate)
        {
            if (_camera != camera) return;
            var now = DateTime.UtcNow;
            // The first seconds after opening change by themselves.
            if (now - _openedUtc >= ScreenCameraPolicy.IgnoreAfterOpen) Volatile.Write(ref _live, percent);
            if (!IsEnabled) return;
            _lastPercent = percent;
            if (_offByUs && now - _offAt >= ScreenCameraPolicy.IgnoreAfterOff) _peakWhileOff = Math.Max(_peakWhileOff, percent);
            if (!_policy.Motion(now, percent, _threshold)) return;
            if (_offByUs)
            {
                if (MovementMayWake(now))
                    TurnScreenOn($"movement in front of the camera ({percent:0.##} % changed)", retryable: true);
            }
            else if (!_watching) CloseCamera();
        }
    }

    private static void OnFailed(CameraMotion camera, string message)
    {
        lock (_gate)
        {
            if (_camera != camera) return;
            _camera = null;
            Volatile.Write(ref _live, double.NaN);
            _watchRetryAt = DateTime.UtcNow + ScreenCameraPolicy.Retry;
            _policy.CameraFailed(DateTime.UtcNow);
            ReportFailure(message);
            if (_offByUs) TurnScreenOn("the camera failing");
        }
        // Outside the gate: disposing waits for a frame handler that may be waiting on it.
        camera.Dispose();
    }

    private static void ReportFailure(string why)
    {
        AppLog.Info($"Camera wake: the camera failed, so the screen stays on: {why}");
        AppStatus.Set("Camera failed, the screen stays on");
    }

    private static void CloseCamera()
    {
        _policy.CameraClosed();
        if (_camera is not { } camera) return;
        _camera = null;
        Volatile.Write(ref _live, double.NaN);
        // Off this thread, which holds the gate the frame handler takes.
        Task.Run(camera.Dispose);
        AppLog.Info("Camera wake: camera closed.");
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

    private static void RaiseCameraFound()
    {
        try { CameraFound?.Invoke(); }
        catch (Exception ex) { AppLog.Error("ScreenCameraService.CameraFound", ex); }
    }
}
