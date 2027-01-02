using H.NotifyIcon;
using Microsoft.UI.Xaml;
using Windows.Devices.Power;
using Windows.System.Power;
using ChargeKeeper.Helpers;
using ChargeKeeper.Services;
using ChargeKeeper.UI;
using ZeroZero.Diagnostics;
using ZeroZero.Lifecycle;
using ZeroZero.Update;
using ZeroZero.Update.Win32;
using ZeroZero.Win32;

namespace ChargeKeeper;

/// <summary>
/// Application entry point. Owns the tray icon lifetime and coordinates the dashboard popup and
/// context menu.
/// </summary>
public partial class App : Application
{
    // Invisible WinUI 3 host — the framework exits when every window is closed.
    private Window?              _hostWindow;

    // Completes when the display subsystem is settled enough to create windows; the tray icon is
    // deliberately not behind this gate. RunContinuationsAsynchronously stops a parked awaiter
    // resuming INLINE at the TrySetResult call site, nested inside OnLaunched.
    private readonly TaskCompletionSource _windowsReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal Task WindowsReady => _windowsReady.Task;
    private TaskbarIcon?         _trayIcon;
    // The second, display-only icon of the "Also show percentage" setting. Created and destroyed as
    // the setting moves rather than only at start-up, so it is null whenever the setting is off.
    private TaskbarIcon?         _percentageIcon;
    private System.Drawing.Icon? _currentPercentageIcon;
    private DashboardWindow?     _dashboard;
    private BatteryHistoryWindow? _historyWindow;
    private SettingsWindow?      _settings;
    private TrayMenu?            _menu;

    // Last known battery status — used to detect Charging→Idle transitions for toasts.
    private BatteryStatus _lastBatteryStatus = BatteryStatus.NotPresent;

    // Keeps the _last* battery fields coherent across the MQTT snapshot thread, the history sampler
    // and OnBatteryReportUpdated. Held only for the read-or-publish of the fields — never across a
    // vendor RPC or an MQTT publish.
    private readonly System.Threading.Lock _batteryReportLock = new();

    // Cached tray icon state; Pct = -1 means not yet read. This is the last READING, which the MQTT
    // snapshot and the tooltip also depend on — never the record of what the icon is showing.
    private (int Pct, PowerState State, PowerFlow? Flow) _lastIconState = (-1, PowerState.Discharging, null);

    // What the tray icon is actually showing. Kept apart from _lastIconState so a repaint that never
    // landed cannot be recorded as applied and dedupe every later tick at the same reading away.
    private readonly TrayIconLatch _iconLatch = new();

    // Fire-once latch, reset with 5 % hysteresis so a brief charge re-arms it.
    private bool _lowBatteryWarningFired;

    // Holds the "already warned" line to one per latch: the alternative is a line on every tick
    // from the warning level down to empty.
    private bool _lowSuppressionLogged;

    // Fire-once latch for the opposite end, re-armed the moment the level falls back below.
    private bool _highBatteryWarningFired;

    // A GPU fault during a power transition kills the compositor connection, and WinUI then tears
    // the process down as a CLEAN exit with nothing in any log. These flags let OnProcessExit tell
    // that apart from the two legitimate exits — tray-menu Exit and Windows logoff/shutdown.
    private static volatile bool _intentionalExit;
    private static volatile bool _sessionEnding;
    private static readonly DateTime _processStartUtc = DateTime.UtcNow;

    // Parsed once in Program.Main and handed in, so Main's launch decisions and OnLaunched's read
    // the same answer rather than two parses that can drift.
    private readonly StartupArgs _startup;

    // Held for the life of the process: the arms stay registered until it ends.
    private readonly CrashHandlers _crashHandlers;

    // Upper bound for the hand-editable startup delay; 60 s is the top preset Settings offers.
    private const int MaxStartupDelaySeconds = 60;

    internal App(StartupArgs startup)
    {
        _startup = startup;

        InitializeComponent();

        // A tray app's lifetime is anchored to the tray icon, not to a XAML window: a compositor
        // reset can destroy every window from below, and OnLastWindowClose would then end the
        // process. The dashboard recreates itself lazily on the next tray click.
        DispatcherShutdownMode = DispatcherShutdownMode.OnExplicitShutdown;

        // GUI crashes surface only as an opaque 0xC000027B stowed exception in Event Viewer, so log
        // the managed exception before the process dies. The shared handlers take the AppDomain and
        // unobserved-task arms; the WinUI arm is the application's and reports through them.
        // Until MarkStartupComplete, a report ends the process with no hold marker, so the watchdog
        // task starts a fresh one. Empty: whatever this process parks, the next start restores.
        _crashHandlers = CrashHandlers.Register(new CrashHandlerOptions
        {
            Sink = new AppLogSink(),
            OnStartupFailure = () => { },
        });
        UnhandledException += (_, e) =>
        {
            _crashHandlers.Report("Application.UnhandledException", e.Exception);
            // Leave e.Handled = false: crashing visibly beats running corrupt.
        };

        AppDomain.CurrentDomain.ProcessExit += OnProcessExit;
    }

    /// <summary>
    /// Fires on every CLEAN teardown, never on a hard kill such as an installer's taskkill. The
    /// watchdog task, not this process, is what brings a missing instance back.
    /// </summary>
    private void OnProcessExit(object? sender, EventArgs e)
    {
        var uptime = DateTime.UtcNow - _processStartUtc;
        AppLog.Info($"ProcessExit: clean teardown after {uptime:hh\\:mm\\:ss} " +
                    $"(intentional={_intentionalExit}, sessionEnding={_sessionEnding}).");

        // Here rather than in Shutdown or OnSessionEnding: this is the one point every clean exit
        // passes through — the tray Exit, a sign-out, and the silent compositor-loss teardown that
        // nothing else announces. A shutdown another app then vetoes never reaches it, so the line
        // cannot claim a stop that did not happen.
        if (StartupHealth.State == MonitoringState.Watching)
        {
            PowerLog.Say(HealthMessages.MonitoringStopped);
            StartupHealth.MarkStopped();
        }
    }

    private static void LogCrash(string source, Exception? ex) => AppLog.Error(source, ex);

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        // The /debug command and "should this probe resurrect the app?" are settled in Program.Main,
        // before WinUI loads — do not reintroduce either check here.
        bool watchdogStart = _startup.IsWatchdogProbe;

        // Must come before any window or tray icon is created. A watchdog probe that got this far
        // already holds the lock, and neither path may acquire twice: a Mutex is re-entrant per
        // owning thread, so a second WaitOne would bump the recursion count rather than fail.
        if (!SingleInstanceLock.IsHeld &&
            !await Program.TryAcquireSingleInstanceAsync(_startup.SingleInstanceAttempts).ConfigureAwait(true))
        {
            AppLog.Info("Another instance already holds the single-instance lock — exiting.");
            _intentionalExit = true;   // keeps the ProcessExit log line from blaming a crash
            Application.Current.Exit();
            return;
        }

        if (watchdogStart)
            AppLog.Info("Watchdog relaunch: no live instance found — restoring the tray app.");
        else
            WatchdogTask.TryClearHoldMarker();   // any deliberate start re-arms resurrection

        // Minidump-on-crash (WER LocalDumps) follows the intent /debug stores; "off" actively
        // disarms, because the registration is an HKLM key that outlives the process. Backgrounded:
        // it only has to be armed before a FUTURE crash, not before the tray icon appears.
        _ = Task.Run(() =>
        {
            string dumpDir = CrashDumps.DumpDir;
            CrashDumps.ApplyPolicy(dumpDir);
            CrashDumps.TryCleanupOldDumps(dumpDir);
            WatchdogTask.TryEnsureTasks();
        });

        // Must run before any UI is created so the tray menu's native HWND inherits the setting.
        DarkChrome.Apply(DarkChromeMode.AllowDark);

        // Battery events fire on a background thread and must marshal tray-icon updates back here.
        _dispatcher = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();

        // Its presence next to a ProcessExit line is what tells the silent-death mechanisms apart.
        _dispatcher.ShutdownStarting += (_, _) =>
            AppLog.Info("DispatcherQueue.ShutdownStarting — framework-initiated teardown.");

        // Logoff/shutdown must be told apart from a crash so the ProcessExit log line does not blame
        // one for the other.
        Microsoft.Win32.SystemEvents.SessionEnding += OnSessionEnding;

        // The icon is the only way to reach the application, so no window opens until the shell has
        // accepted it. A start without it ends here rather than hold the lock unreachable.
        var tray = await InitTrayIcon().ConfigureAwait(true);
        AppLog.Info($"Tray icon: {tray.Outcome}, {tray.Attempts} attempt(s), {tray.Elapsed.TotalSeconds:0.0} s.");
        if (!tray.IsCreated)
        {
            PowerLog.Say(HealthMessages.TrayIconMissing);
            _crashHandlers.Report("tray", tray.LastError);
            return;
        }

        // Keeps the app off the critical sign-in path; clamped because settings.json is hand-editable.
        int delay = Math.Clamp(SettingsService.Current.StartupDelaySeconds, 0, MaxStartupDelaySeconds);
        if (delay > 0)
            await Task.Delay(TimeSpan.FromSeconds(delay)).ConfigureAwait(true);

        // Exit is reachable from the moment InitTrayIcon returns, so the wait above is the one window
        // in which Shutdown() can run BEFORE the startup it is tearing down. Everything below would
        // re-subscribe, re-arm and reconnect exactly what Shutdown just released.
        if (_intentionalExit)
        {
            AppLog.Info("Exit was chosen during the startup wait — abandoning the rest of startup.");
            return;
        }

        // Opened BEFORE the first window is created, so a tray click parked on the gate may proceed.
        _windowsReady.TrySetResult();
        PowerLog.Event("Startup gate opened", "windows may now be created");

        // Everything that makes the application useful hangs off this call. Whatever fails, the log
        // and the icon say the battery is not being watched, rather than start-up stopping in
        // silence behind a tray icon that looks normal.
        try
        {
            StartMonitoring();
        }
        catch (Exception ex)
        {
            AppLog.Error("OnLaunched.StartMonitoring", ex);
            ReportStartupFailed();
        }

        // From here a failure is shown on the icon rather than ending the process.
        _crashHandlers.MarkStartupComplete();
    }

    /// <summary>
    /// The second half of start-up: the host window, the battery subscription, sampling and every
    /// background service. Split from <see cref="OnLaunched"/> so one guard covers all of it.
    /// </summary>
    private void StartMonitoring()
    {
        _hostWindow = new MainWindow();
        _hostWindow.Closed += (_, _) => AppLog.Info("Host window closed.");
        SubscribeBatteryEvents();
        // Off the UI thread: the counter's first read in a fresh process costs roughly 30 s, which
        // StartMonitoring must not block on. Sampled the moment it is warm rather than left for the
        // history timer's own tick, so the lid-close ceiling and the Settings card have a reading as
        // early as the hardware allows rather than up to a further interval late.
        Task.Run(() =>
        {
            ThermalZoneReader.WarmUp();
            SampleThermal();
        });
        StartHistorySampling();
        StartPerformanceSampling();
        StartUpdatePolicy();
        // Before the "What's new" report: an update that landed is reported by that window, and one
        // that did not must not be followed by notes for a version this is not.
        ReportTheOutcomeOfAnUnattendedUpdate();
        ReportWhatsNewIfTheVersionMoved();
        // Also here, not only on resume: a machine slept from a bag may be restarted rather than
        // resumed, and the resume notification then never arrives.
        ReportAnEarlySleepIfOneIsOwed();
        // Before the first evaluation, so a script or a profile is bound to the identifier the
        // document keeps rather than one this run invented.
        SettingsService.PersistNewIdentifiers();
        // First of every location-change subscriber, so the line naming the profile and what it
        // carries is written before any reaction logs its own.
        NetworkArrivalLog.Start();
        NetworkScriptWatcher.Instance.Start();
        NetworkLocationService.Start();
        // Once, at startup. Nothing branches on it — every later entry in the power trail simply
        // belongs to a machine whose sleep type is on the record above it.
        PowerLog.Say($"{StandbyCapability.Describe(StandbyCapability.Read())}, " +
                     "asked once at startup, from the OS power capabilities.");
        KeepAwakeService.Start();
        // Reads only while the dashboard's Power activity section is switched on.
        AwakeHoldWatch.Start();
        // The crash-recovery point for the display: puts back a brightness a previous run dimmed and
        // never restored, which Windows keeps across a restart.
        ScreenBrightnessService.Start();
        AutomaticLogon.Live.UndoUnfinished(ActionCause.StartupRestore("an unfinished automatic logon set-up"));
        // Resumes a timed charge from its record, a measurement a previous run left included.
        ChargeByTimeService.Start();
        // Also the crash-recovery point: puts the user's own Windows lid-close action back if a
        // previous run died with it still overridden.
        LidDelayService.Start();
        // Its own lid subscription, independent of Lid delay: a script bound to the lid must run
        // whether or not that feature is switched on.
        ScriptLidTrigger.Start();
        // After the lid subscription, which its pause reads. The screen messages go to the host window.
        AppChangeLog.Recorded += () => { if (AppChangeLog.Last is { } c) AppStatus.Set(AppChangeLog.Label(c.What)); };
        ScreenCameraService.Start(WinRT.Interop.WindowNative.GetWindowHandle(_hostWindow));

        // The MQTT publisher. Inert unless the module's own settings say publishing is on and a
        // broker host is set; the move of that block out of settings.json runs inside the ctor,
        // before anything reads it.
        //
        // The live snapshot is read on the MQTT threads, so the fields are taken under the battery
        // lock; the caller publishes outside this call. Null means no reading yet, which the entities
        // publish as "unknown" rather than as a fabricated zero.
        _mqtt = new MqttPublisher(AppInfo.Version, () =>
        {
            using (_batteryReportLock.EnterScope())
            {
                if (_lastIconState.Pct < 0) return null;
                return LiveStateBuilder.Build(
                    _lastIconState.Pct, _lastRateMw ?? 0, _lastIconState.State != PowerState.Discharging,
                    _lastBatteryStatus, ChargeThresholdView.Shown(_lastThresholdState),
                    ChargerInfoService.CachedWattage, _lastRemainingMwh, _lastFullMwh, _lastDesignMwh, _lastLowPowerMode,
                    SettingsService.Read(s => s.Presets.ToList()));
            }
        }, cause => _menu?.Updates.UpdateNowAsync(cause) ?? Task.CompletedTask);
        // The settings surface has no battery tick of its own, so every source that can move one of
        // its values signals it. Unchanged payloads are deduped, so a redundant signal costs nothing.
        // A broker setting is not one of these: it lives in the module's own file, whose store raises
        // its own change event straight at the connection.
        //
        // Both handlers below redo a whole surface, so both ask whether the change reached one first;
        // the broker's remembered endpoint alone is written back on every successful connect. A
        // reload raises the same event, so "reload settings from disk" needs no subscription of its
        // own even though it can move every published setting at once.
        SettingsService.ChangeCommitted     += c => { if (c.IsMaterial) _mqtt?.PublishSurfaceNow(); };
        // The tray style is one of those values, and an icon-mode command from Home Assistant has no
        // battery tick of its own. The latch carries the style, so this repaints only when it moved.
        // Every committed change, not only a material one: the icon's own dedupe is the tray's
        // filter, and a setting that reaches no MQTT entity can still redraw the icon — the digit
        // style is one. A change that draws the same icon stops at the latch.
        SettingsService.ChangeCommitted     += _ => RepaintTrayIconFromLastReading();
        // The one settings outcome nothing else shows. The store returns a refused write rather than
        // raising it, so a change that never reached disk would otherwise look saved until the next
        // start came back with the old value. Latched in the service, so an unwritable file says so
        // once rather than on every keystroke.
        SettingsService.SaveFailed          += ToastService.NotifySettingsNotSaved;
        KeepAwakeService.StateChanged       += () => _mqtt?.PublishSurfaceNow();
        // A lid close, a wait ending and a keep-awake transition all move the surface without
        // touching a setting, so the recorder is the signal for all three.
        AppChangeLog.Recorded               += () => _mqtt?.PublishSurfaceNow();
        ScreenCameraService.Changed         += () => _mqtt?.PublishSurfaceNow();
        // The camera entities are announced only where there is a camera.
        ScreenCameraService.CameraFound     += () => _mqtt?.Republish();
        AppStatus.Changed                   += () => _mqtt?.PublishSurfaceNow();
        // A lid notification the feature ignored moves neither a setting nor the recorder above, and
        // an ignored event is exactly the one a receiver correlating a false close needs to see.
        LidEventLog.Recorded                += () => _mqtt?.PublishSurfaceNow();
        NetworkLocationService.LocationChanged += _ => _mqtt?.PublishSurfaceNow();
        // A script that fails says so once and not again until one of its runs succeeds — the same
        // shape as the settings latch above, and for the same reason: a script bound to the charger
        // would otherwise warn on every plug and unplug for as long as it stayed broken.
        ScriptRunner.Instance.RunFailed     += ToastService.NotifyScriptFailed;
    }

    private MqttPublisher? _mqtt;

    private async Task<ZeroZero.Tray.WinUI.TrayStartupResult> InitTrayIcon()
    {
        var trayIcon = (TaskbarIcon)Resources["TrayIcon"];
        _trayIcon = trayIcon;

        // The identity the shell files this icon's settings under, including whether it sits in the
        // visible area or behind the overflow chevron. Left unset it is a hash of the executable's
        // full path, so moving the install folder reads to Windows as a different icon and drops
        // the position back to the chevron. Set before the icon is created, and never after
        // CustomName, which writes the library's own derived value back over it.
        //
        // Guarded on its own rather than with the creation below: an identity that cannot be
        // applied is a position that may not be remembered, which is no reason to leave the tray
        // with no icon at all.
        try
        {
            _trayIcon.Id = TrayIconIdentity.Value;
        }
        catch (Exception ex)
        {
            AppLog.Error("InitTrayIcon.Identity", ex);
        }

        // Start with the seed mark, drawn on the tray's own maximised geometry so the slot does not
        // change shape when the battery arc replaces it on the first event.
        // Guarded because nothing above this on the startup path catches: a disk fault here would
        // otherwise kill the process before the tray icon exists.
        try
        {
            var exeDir = Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;
            _trayIcon.Icon = new System.Drawing.Icon(IconGenerator.GenerateAndSaveTrayIcon(exeDir));
        }
        catch (Exception ex)
        {
            AppLog.Error("InitTrayIcon.BrandIcon", ex);
            // The in-memory renderer needs no disk at all.
            try
            {
                var s = SettingsService.Current;
                _trayIcon.Icon = IconGenerator.RenderBatteryIcon(0, PowerState.Discharging, s.IconMode,
                                                                 digits: s.PercentageDigitStyle);
            }
            catch (Exception fallbackEx) { AppLog.Error("InitTrayIcon.FallbackIcon", fallbackEx); }
        }

        // A second left-click inside the double-click window opens Settings instead.
        _menu = new TrayMenu(Shutdown, ForceIconRefresh, onOpenSettings: ShowSettingsWindow,
                             windowsReady: WindowsReady);
        // One apply for every surface that puts a network profile into effect — the tray's own, which
        // marshals its threads and its refresh; the Settings page and an MQTT command reach it here.
        NetworkProfiles.ApplyPreset = _menu.ApplyPreset;
        _trayIcon.ContextFlyout     = _menu.Flyout;
        _trayIcon.LeftClickCommand  = new RelayCommand(ToggleDashboard);
        _trayIcon.RightClickCommand = new RelayCommand(() => _menu!.RefreshState());

        // Passed explicitly: the parameter defaults to true, and H.NotifyIcon then puts the WHOLE
        // process into IDLE_PRIORITY_CLASS plus EcoQoS throttling for the rest of its life —
        // nothing reverses it. The tray icon's own left-click path hops through a threading timer,
        // so under load the menu arrives seconds late or not at all.
        //
        // After a sign-in the shell refuses the icon until the taskbar exists; the shared start
        // waits for the taskbar and retries a few times.
        var result = await ZeroZero.Tray.WinUI.TrayStartup.StartAsync(
            () => trayIcon.ForceCreate(enablesEfficiencyMode: false),
            trayIcon.Dispose).ConfigureAwait(true);

        // After creation: the shell has no record of an icon it has never seen, so there is nothing
        // to write until now. Does nothing at all unless the experimental setting is on.
        if (result.IsCreated) ApplyTrayPromotion();
        return result;
    }

    /// <summary>
    /// Records a start-up that did not finish: the readable line, the state every tray repaint
    /// consults, and the warning mark itself. Reachable from the launch handler and from the
    /// battery-subscription task, which runs after it has returned.
    /// </summary>
    private void ReportStartupFailed()
    {
        PowerLog.Say(HealthMessages.MonitoringDidNotStart);
        StartupHealth.MarkFailed();
        _degradedTrayShown = false;
        RunOnUi(ApplyDegradedTrayPresentation);
    }

    /// <summary>Records that the watch is live, with the reading it started from and the levels it
    /// will warn at — the line that separates a working instance from a dead one at a glance.</summary>
    private void ReportMonitoringStarted()
    {
        int pct; PowerState state;
        using (_batteryReportLock.EnterScope())
            (pct, state) = (_lastIconState.Pct, _lastIconState.State);

        var s = SettingsService.Current;
        PowerLog.Say(HealthMessages.MonitoringStarted(
            Math.Max(pct, 0), state,
            s.LowBatteryWarningEnabled,  s.LowBatteryWarningPct,
            s.HighBatteryWarningEnabled, s.HighBatteryWarningPct));
        StartupHealth.MarkWatching();

        // The low-battery latch is in memory only, so a restart re-arms a warning that was already
        // given. Unrecorded, a second warning at the same level reads as a defect.
        if (s.LowBatteryWarningEnabled)
            AppLog.Info(NotificationMessages.LowWarningResetByRestart(s.LowBatteryWarningPct));
    }

    // What the tray icon is showing while degraded. Kept apart from _iconLatch, which records
    // battery readings and is bypassed entirely in that state.
    private bool _degradedTrayShown;

    /// <summary>
    /// Puts the warning mark and its plain-language tooltip on the tray icon. UI thread only, for
    /// the same reason <see cref="UpdateTrayIcon"/> is.
    /// </summary>
    private void ApplyDegradedTrayPresentation()
    {
        if (_trayIcon is not { } icon) return;

        try
        {
            var warning = IconGenerator.RenderWarningIcon();
            var previous = _currentBatteryIcon;
            icon.Icon           = warning;
            _currentBatteryIcon = warning;
            previous?.Dispose();

            icon.ToolTipText   = HealthMessages.DegradedTooltip;
            _lastTooltip       = HealthMessages.DegradedTooltip;
            _degradedTrayShown = true;
        }
        catch (Exception ex)
        {
            AppLog.Error("ApplyDegradedTrayPresentation", ex);
        }
    }

    private void SubscribeBatteryEvents()
    {
        Microsoft.Win32.SystemEvents.PowerModeChanged += OnPowerModeChanged;
        // The tray slot size is DPI-dependent and the render is gated on battery ticks, so without
        // this the arc stays rescaled until the next battery event.
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        // A light/dark flip is NOT a display event — the shell broadcasts WM_SETTINGCHANGE
        // ("ImmersiveColorSet"), which SystemEvents files under UserPreferenceChanged. Without this
        // the icon keeps the old outline strength until a display change or a restart.
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        // Travel-override toggles aren't battery events, so rebuild the tooltip on the service's own
        // state change — otherwise it stays stuck on "Charging to 100 %" after a revert.
        TravelOverrideService.StateChanged += RefreshTooltip;
        // Same reason for the screen-hold line: starting, ending or re-posting a session is not a
        // battery event, so without this the line outlives the hold it describes.
        KeepAwakeService.StateChanged += RefreshTooltip;

        // Seed the baseline from a forced read, THEN subscribe — in that order, so the first real
        // event cannot overlap the seed. Off the UI thread, so the battery read and the vendor RPCs
        // stay off the cold-start path.
        _ = Task.Run(() =>
        {
            // Nothing observes this Task, so without the catch a throw is completely silent: the
            // Battery.AggregateBattery read and the += below both sit outside
            // OnBatteryReportUpdated's own try, and either faulting means no seed, no subscription,
            // no battery event ever, and the icon left on the startup mark.
            try
            {
                // Registration leads the seed: a toast raised before the notification platform is
                // registered is silently dropped.
                ToastService.Register();
                // Exit is reachable from the tray menu while this runs, and Shutdown's -= would then
                // precede the += below, seeding against a disposed tray icon and MQTT service.
                if (_intentionalExit) return;
                OnBatteryReportUpdated(Battery.AggregateBattery, null!);
                Battery.AggregateBattery.ReportUpdated += OnBatteryReportUpdated;
                ReportMonitoringStarted();
            }
            catch (Exception ex)
            {
                LogCrash("SubscribeBatteryEvents.Seed", ex);
                // The subscription IS the watch, so a fault here is the failure the tray must show,
                // even though the launch handler returned successfully some time ago.
                ReportStartupFailed();
            }
        });
    }

    private PerformanceSampler? _performanceSampler;

    /// <summary>
    /// Brings the self-measurement sampler up and keeps it in step with the settings. Off is the
    /// default and off schedules nothing, so an installation that never turns this on pays for one
    /// object and no timers.
    /// </summary>
    private void StartPerformanceSampling()
    {
        _performanceSampler = new PerformanceSampler(new SystemPerformanceProbe(), new PerformanceHistorySink());

        // Every settings write raises Changed, not only these two; Apply is a no-op when neither has
        // moved, so an unrelated save does not restart the timers or lose the processor baseline.
        SettingsService.Changed  += ApplyPerformanceSettings;
        SettingsService.Reloaded += ApplyPerformanceSettings;
        ApplyPerformanceSettings();
    }

    private void ApplyPerformanceSettings()
    {
        try
        {
            var s = SettingsService.Current;
            bool wasSampling = _performanceSampler?.IsSampling ?? false;
            _performanceSampler?.Apply(s.PerformanceGraphEnabled, s.PerformanceSampleRate);

            // Switching off drops the live window too, so switching back on starts a fresh stretch
            // rather than drawing a line across the gap. The file is untouched either way.
            if (wasSampling && !s.PerformanceGraphEnabled)
            {
                PerformanceHistoryService.Flush();
                PerformanceHistoryService.ClearWindow();
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("App.ApplyPerformanceSettings", ex);
        }
    }

    private System.Threading.Timer? _historyTimer;

    private void StartHistorySampling()
    {
        // LoadWindow scans up to 14 days of CSV — real disk I/O that must not run on the UI thread.
        // The fixed cadence afterwards is what makes downtime visible as a gap in the timeline.
        Task.Run(() =>
        {
            var span   = SettingsService.Current.GraphTimeScale.ToTimeSpan();
            var loaded = BatteryHistoryService.LoadWindow(span);
            AppLog.Info($"History sampling started: span={span}, {loaded.Count} sample(s) loaded from disk.");

            int interval = BatteryHistoryService.SampleIntervalSeconds;
            _historyTimer = new System.Threading.Timer(
                _ => SampleHistory(), null, TimeSpan.FromSeconds(interval), TimeSpan.FromSeconds(interval));
        });
    }

    /// <summary>Takes one thermal reading and feeds it to the lid-close ceiling. Called once as soon
    /// as the sensor is warm, and again on every history tick thereafter — a second cadence of its
    /// own would only sample the same gate twice.</summary>
    private static void SampleThermal()
    {
        ThermalStatusService.Sample();
        LidDelayService.OnThermalReading(ThermalStatusService.PublishableCelsius);
    }

    private void SampleHistory()
    {
        try
        {
            // Independent of the battery reading below, and taken first: the thermal zone is on the
            // machine whether or not a battery report has arrived yet.
            SampleThermal();

            // Runs on a timer pool thread, so snapshot the fields together — a row must not pair
            // this tick's SoC with the previous tick's limit and power. Record does disk I/O and
            // must stay outside the lock.
            int pct; int? limit; int rate; PowerState state;
            using (_batteryReportLock.EnterScope())
            {
                if (_lastIconState.Pct < 0) return;   // no battery reading yet — nothing to log
                pct   = _lastIconState.Pct;
                limit = _lastThresholdState is { Enabled: true, Stop: > 0 } t ? t.Stop : null;
                rate  = _lastRateMw ?? 0;
                state = _lastIconState.State;
            }

            // The reading taken at the top of this tick, so the row carries the temperature that
            // stood when the level did. Null wherever the gate is withholding it.
            var gap = BatteryHistoryService.Record(pct, limit, rate, state,
                                                   ThermalStatusService.PublishableCelsius);
            if (gap is { } g) CheckDrainAnomaly(g);
        }
        catch (Exception ex)
        {
            AppLog.Error("SampleHistory", ex);
        }
    }

    /// <summary>
    /// Raises the overnight-drain toast when a just-detected downtime gap shows a genuine
    /// over-threshold drain. The decision itself lives in <see cref="DrainAnomalyPolicy"/>.
    /// </summary>
    private static void CheckDrainAnomaly(DowntimeGapInfo gap)
    {
        var s = SettingsService.Current;
        if (DrainAnomalyPolicy.ShouldWarn(s.DrainAnomalyWarningEnabled, gap.SocDropPercent, gap.GapDuration, s.DrainAnomalyPercentPerHour))
            ToastService.NotifyDrainAnomaly(gap.SocDropPercent, gap.GapDuration);
    }

    private static System.Threading.Timer? _shutdownCancelledProbe;

    private static void OnSessionEnding(object sender, Microsoft.Win32.SessionEndingEventArgs e)
    {
        _sessionEnding = true;
        PowerLog.Event($"Session ending: {e.Reason}", "Windows sign-out, restart or shutdown");
        // A restart or sign-out does not go through Shutdown(), so the Windows lid-close action
        // would otherwise stay overridden for as long as the app is not running.
        LidDelayService.Stop();

        // Windows raises no event when another app vetoes the shutdown, so still being alive a
        // while later is the only detector — and leaving _sessionEnding set would mislead a later
        // ProcessExit log line into blaming a shutdown that was cancelled long ago.
        _shutdownCancelledProbe?.Dispose();
        // An exit from the tray menu in the meantime owns the lid-close action from then on.
        _shutdownCancelledProbe = new System.Threading.Timer(_ =>
        {
            if (_intentionalExit) return;
            try
            {
                _sessionEnding = false;
                LidDelayService.Start();
            }
            catch (Exception ex) { AppLog.Error("ShutdownCancelledProbe", ex); }
        }, null, TimeSpan.FromSeconds(30), System.Threading.Timeout.InfiniteTimeSpan);
    }

    /// <summary>The last reading the application took, or null when none has arrived yet.</summary>
    private int? LastKnownLevel()
    {
        using (_batteryReportLock.EnterScope())
            return _lastIconState.Pct < 0 ? null : _lastIconState.Pct;
    }

    /// <summary>
    /// The waking half of the sleep pair: how long the machine was away and what the battery did
    /// meanwhile. The level is read fresh rather than taken from the cache — the cached one is from
    /// before the suspend, and reporting it would state the drain as nothing.
    /// </summary>
    /// <param name="measured">The awake-versus-wall reading since the last power notification, used
    /// only where Windows sent no suspend to pair the resume with — which is what a Modern Standby
    /// machine does.</param>
    private static void ReportWake(SleepGap? measured)
    {
        var at = DateTimeOffset.Now;

        // Off the notification thread: a resume broadcast is on a deadline and the battery read is
        // a vendor call.
        _ = Task.Run(() =>
        {
            int? levelNow = null;
            try
            {
                levelNow = PercentFrom(Battery.AggregateBattery.GetReport());
            }
            catch (Exception ex)
            {
                // A missing level costs the sentence its second half, not the sentence.
                AppLog.Error("ReportWake.Read", ex);
            }

            SayWhyItWoke();

            if (SleepWatch.Wake(at, levelNow) is { } sentence)
            {
                PowerLog.Say(sentence);
                return;
            }

            // No suspend to pair with, so the events give the resume no duration. The clock still
            // holds one: the machine's awake counter stopped while it was away.
            if (measured is { MachineSlept: true } gap)
                PowerLog.Say($"{SleepWatch.WakeSentence(gap.Slept, null, levelNow)} Windows sent no " +
                             "matching suspend, so the time away was measured against the clock.");
        });
    }

    /// <summary>
    /// Writes what Windows recorded as the cause of this wake. Its own line rather than part of the
    /// sleep sentence: the two come from different places and either can be missing, and a sentence
    /// that has to cope with both halves being absent reads as neither.
    /// </summary>
    private static void SayWhyItWoke()
    {
        try
        {
            if (WakeSourceReader.LastWake() is { } wake)
                PowerLog.Say($"Windows recorded why the machine woke — {WakeSourceReader.Describe(wake)}.");
            else
                PowerLog.Say("Windows recorded nothing about why the machine woke.");
        }
        catch (Exception ex) { AppLog.Error("ReportWake.WhyItWoke", ex); }
    }

    /// <summary>State of charge from a battery report, or null when the report carries no usable
    /// capacity pair. The one place the percentage is derived, so no two readers can disagree.</summary>
    private static int? PercentFrom(BatteryReport report) =>
        report.FullChargeCapacityInMilliwattHours is > 0 and { } full &&
        report.RemainingCapacityInMilliwattHours  is { } remaining
            ? Math.Clamp((int)Math.Round(100.0 * remaining / full), 0, 100)
            : null;

    /// <summary>
    /// Logs, once, that a lid-close wait ended early because the machine got hot. Written at the
    /// next wake or start, and cleared as it is reported so it is not repeated at every later
    /// resume. No notification: by then the event is over.
    /// </summary>
    private static void ReportAnEarlySleepIfOneIsOwed()
    {
        try
        {
            var s = SettingsService.Current;
            if (s.LidThermalSleptAtCelsius is not { } celsius || s.LidThermalSleptAtUtc is null)
                return;

            SettingsService.Update(x =>
            {
                x.LidThermalSleptAtCelsius = null;
                x.LidThermalSleptAtUtc     = null;
            });

            PowerLog.Event($"The computer slept early at {celsius:0.#} °C",
                           "reporting the lid-close temperature ceiling at the first wake after it acted");
        }
        catch (Exception ex)
        {
            AppLog.Error("ReportAnEarlySleepIfOneIsOwed", ex);
        }
    }

    // Wall clock and awake time at the last power notification, so a resume can say how long the
    // machine was away even when no suspend notification preceded it.
    private static AwakeMark _lastPowerMark = AwakeClock.Mark();

    private void OnPowerModeChanged(object? sender, Microsoft.Win32.PowerModeChangedEventArgs e)
    {
        var sinceLastNotification = AwakeClock.Since(_lastPowerMark);
        _lastPowerMark = AwakeClock.Mark();

        // Every transition is logged: this timeline is what correlates a later silent teardown
        // with a power event.
        PowerLog.Event($"Windows power mode: {e.Mode}", "system power notification");

        // The sleep half of the pair. The cached reading is used rather than a fresh one: a suspend
        // notification is on a deadline, and a vendor read here would delay the machine going down.
        if (e.Mode == Microsoft.Win32.PowerModes.Suspend)
        {
            RestartCommandGate.Suspending();
            SleepWatch.RecordSleep(DateTimeOffset.Now, LastKnownLevel());
            PowerLog.Say(SleepWatch.WentToSleep);
            return;
        }

        if (e.Mode != Microsoft.Win32.PowerModes.Resume) return;

        // Without this pair, downtime and a stopped application are the same shape in the log: a
        // gap in the samples with nothing to say which it was.
        ReportWake(sinceLastNotification);
        ReportAnEarlySleepIfOneIsOwed();

        // A charger swap while asleep produces no AC→battery transition to invalidate on.
        ChargerInfoService.Invalidate();

        // The socket can survive the OS suspend while the broker already dropped us via keep-alive,
        // flipping every sensor to "unavailable" — reconnect rather than wait out the backoff.
        _mqtt?.OnPowerResume();

        // A keep-awake expiry that elapsed while suspended never fires: the timer's due time passes
        // in suspended wall-clock time.
        KeepAwakeService.OnPowerResume();

        // The shell sometimes drops the tray icon WITHOUT broadcasting TaskbarCreated, so
        // H.NotifyIcon's recovery never fires and ForceCreate() early-returns while the library
        // still believes the icon exists. Remove the stale registration first, then create.
        RunOnUi(() =>
        {
            if (_trayIcon is { } icon)
            {
                icon.TrayIcon.TryRemove();
                // With no icon registered the library only stores the text, so the recreated icon
                // starts with the current reading instead of the one from before the sleep.
                if (_lastTooltip.Length > 0) icon.ToolTipText = _lastTooltip;
                icon.TrayIcon.Create();
            }
            // The second icon is dropped by the same shell event and recovers the same way.
            if (_percentageIcon is { } percentage)
            {
                percentage.TrayIcon.TryRemove();
                percentage.TrayIcon.Create();
            }
            ForceIconRefresh();   // repaint the battery arc onto the (re)created icon
        });
    }

    private void OnBatteryReportUpdated(Battery sender, object args)
    {
        try
        {
            var report = sender.GetReport();

            int pct = PercentFrom(report) ?? 0;

            // Windows separates the two mains states itself: Charging is taking charge, Idle is
            // connected and not. The gauge is painted from all three; the on-AC flag stays for
            // everything that only asks which power source is in use.
            var  powerState = PowerStates.From(report.Status);
            bool charging   = BatteryStatsFormatter.IsOnAC(report.Status);

            // SoC history rides _historyTimer's fixed cadence instead, which is what makes downtime
            // show as a gap. Capacity history touches none of the _last* fields, so it stays outside
            // the lock.
            if (report.FullChargeCapacityInMilliwattHours is > 0 and { } fullChargeMwh)
                BatteryCapacityHistoryService.RecordIfNewDay(fullChargeMwh, report.DesignCapacityInMilliwattHours);

            // Vendor RPCs stay OUTSIDE the lock — the MQTT snapshot takes it too, and holding it
            // across a blocking EC call would stall publishing.
            var thresholdState = ChargeThresholdService.Read();
            if (charging) ChargerInfoService.GetRatedWattage();

            // Critical section: a coherent edge-detect and _last* publish, so no reader sees a torn
            // mix of two ticks. It spans no vendor RPC and never blocks — the toasts and the MQTT
            // publish are deferred to after the lock releases.
            LiveState liveSnapshot;
            bool fireLowBattery = false;
            // The low-battery decision, carried out of the lock so the log write is file I/O the
            // lock does not span. Exactly one of the three is ever set on a tick.
            bool lowRepeatSuppressed = false;
            bool lowWarningReArmed   = false;
            int  lowWarnAtPct        = 0;
            int? highBatteryWarnAtPct = null;   // the configured level, carried out of the lock
            bool fireChargingStarted = false;
            int? chargeCompleteStopPct = null;
            bool? powerSourceEdge = null;   // true = now on AC; logged outside the lock
            using (_batteryReportLock.EnterScope())
            {
                // The rate is taken here rather than with the other _last* fields further down: the
                // icon is painted from it on the next line, and a rate assigned after that would
                // paint the previous tick's flow.
                _lastRateMw = report.ChargeRateInMilliwatts;
                var flow = PowerFlows.From(_lastRateMw);

                _lastIconState = (pct, powerState, flow);
                // Still gated to avoid GDI churn on every tick, but inside UpdateTrayIcon and against
                // what was last PAINTED — a repaint that never landed leaves the gate open.
                UpdateTrayIcon(pct, powerState, flow);

                // Refresh the open dashboard at once rather than waiting for its own 5 s timer.
                if (_dashboard is not null)
                {
                    // Re-read _dashboard on the UI thread, where the Closed handler nulls it:
                    // touching a window that closed since this tick captured it throws via combase.
                    RunOnUi(() =>
                    {
                        if (_dashboard is { } dash && dash.AppWindow.IsVisible)
                            dash.RefreshFromEvent();
                    });
                }

                var s = SettingsService.Current;
                lowWarnAtPct = s.LowBatteryWarningPct;
                bool lowLevelReached = s.LowBatteryWarningEnabled &&
                                       report.Status == BatteryStatus.Discharging &&
                                       pct > 0 &&
                                       pct <= s.LowBatteryWarningPct;
                if (lowLevelReached && !_lowBatteryWarningFired)
                {
                    _lowBatteryWarningFired = true;
                    fireLowBattery = true;   // fired outside the lock (see below)
                    _lowSuppressionLogged = false;
                }
                // Below the level with the warning already given. Recorded ONCE per latch: a
                // discharge from the level to empty is dozens of ticks, and one line answers "why
                // was there no second warning" for all of them.
                else if (lowLevelReached && !_lowSuppressionLogged)
                {
                    _lowSuppressionLogged = true;
                    lowRepeatSuppressed   = true;
                }
                // Reset the guard with hysteresis so it can fire again after a partial charge.
                else if (pct > s.LowBatteryWarningPct + 5)
                {
                    // Only news when a warning was actually outstanding; a machine sitting on
                    // charge would otherwise announce a re-arm on every tick.
                    lowWarningReArmed       = _lowBatteryWarningFired;
                    _lowBatteryWarningFired = false;
                    _lowSuppressionLogged   = false;
                }

                // The threshold state decides whether a high level is news: within the cap it is
                // the cap working, above it the cap is not holding.
                if (HighBatteryWarningPolicy.ShouldWarn(s.HighBatteryWarningEnabled, pct,
                        s.HighBatteryWarningPct, _highBatteryWarningFired, thresholdState))
                {
                    _highBatteryWarningFired = true;
                    highBatteryWarnAtPct = s.HighBatteryWarningPct;   // fired outside the lock (see below)
                }
                else if (HighBatteryWarningPolicy.ClearsLatch(pct, s.HighBatteryWarningPct))
                {
                    _highBatteryWarningFired = false;
                }

                if (_lastBatteryStatus == BatteryStatus.Charging &&
                    report.Status      == BatteryStatus.Idle)
                {
                    chargeCompleteStopPct = thresholdState is { Enabled: true, Stop: > 0 } ? thresholdState.Stop : 100;
                }

                // The service owns the "revert once charging completes" decision and dispatches any
                // EC revert on its own background Task.
                TravelOverrideService.OnBatteryReport(pct, report.Status,
                    report.RemainingCapacityInMilliwattHours, report.FullChargeCapacityInMilliwattHours);

                _lastThresholdState = thresholdState;                          // hoisted read above
                _lastRemainingMwh   = report.RemainingCapacityInMilliwattHours;
                _lastFullMwh        = report.FullChargeCapacityInMilliwattHours;
                _lastDesignMwh      = report.DesignCapacityInMilliwattHours;
                _lastLowPowerMode   = PowerManager.EnergySaverStatus == EnergySaverStatus.On;
                UpdateTooltip(pct, _lastRemainingMwh, _lastFullMwh);

                // Built here for a coherent _last* view; published below, outside the lock.
                liveSnapshot = LiveStateBuilder.Build(
                    pct, _lastRateMw ?? 0, charging, report.Status,
                    ChargeThresholdView.Shown(_lastThresholdState), ChargerInfoService.CachedWattage,
                    _lastRemainingMwh, _lastFullMwh, _lastDesignMwh, _lastLowPowerMode,
                    SettingsService.Read(s => s.Presets.ToList()));

                if (_lastBatteryStatus == BatteryStatus.Discharging &&
                    report.Status      == BatteryStatus.Charging)
                {
                    fireChargingStarted = true;   // fired outside the lock (see below)
                }

                // Unplugged: the next AC session may be a different adapter.
                if (_lastBatteryStatus != BatteryStatus.Discharging &&
                    report.Status      == BatteryStatus.Discharging)
                {
                    ChargerInfoService.Invalidate();
                }

                // Only the EDGE, and only from a real previous reading — NotPresent is the
                // pre-first-report seed, and calling that "charger disconnected" would put a fiction
                // at the top of every log.
                if (_lastBatteryStatus != BatteryStatus.NotPresent &&
                    BatteryStatsFormatter.IsOnAC(_lastBatteryStatus) != charging)
                {
                    powerSourceEdge = charging;
                }

                _lastBatteryStatus = report.Status;
            }

            // Outside the lock: an outstanding lid-close discharge target can end here, and ending it
            // dispatches the suspend.
            LidDelayService.OnBatteryReport(pct, report.Status == BatteryStatus.Charging);

            // Outside the lock for the same reason the toasts are: the log write is file I/O.
            if (powerSourceEdge is { } onAc)
                PowerLog.Event($"Power source: now on {(onAc ? "AC" : "battery")}, battery {pct} %",
                               ActionCause.Charger(onAc));

            // Only the edge runs a script. A reading arrives every few seconds and reports the same
            // power source each time, so anything less than the edge would run a script continuously.
            if (ScriptTriggerPolicy.ForPowerSource(powerSourceEdge) is { } scriptTrigger)
                ScriptRunner.Instance.Fire(scriptTrigger);

            // The decision, recorded before the attempt to show it. Together with ToastService's own
            // shown/refused line this separates "never attempted" from "attempted and failed" —
            // the distinction the whole path was missing.
            if (fireLowBattery)
                AppLog.Info(NotificationMessages.LowThresholdCrossed(lowWarnAtPct, pct));
            else if (lowRepeatSuppressed)
                AppLog.Info(NotificationMessages.LowRepeatSuppressed(lowWarnAtPct, pct));
            else if (lowWarningReArmed)
                AppLog.Info(NotificationMessages.LowWarningReArmed(pct));

            // ToastService.Notify* does a synchronous WinRT/COM Show; the decisions and the latch
            // above were taken under the lock, so only the Show is deferred.
            if (fireLowBattery)                    ToastService.NotifyLowBattery(pct, lowWarnAtPct);
            if (highBatteryWarnAtPct is { } warnAt) ToastService.NotifyHighBattery(pct, warnAt);
            if (chargeCompleteStopPct is { } stop) ToastService.NotifyChargeComplete(stop, pct);
            if (fireChargingStarted)               ToastService.NotifyChargingStarted(pct);

            _mqtt?.PublishState(liveSnapshot);
        }
        catch (Exception ex)
        {
            // Non-fatal, but logged: this handler owns the icon, the toasts and the MQTT publish, so
            // a fault partway through drops all of them for that tick.
            LogCrash("OnBatteryReportUpdated", ex);
        }
    }

    private System.Drawing.Icon? _currentBatteryIcon;
    private Microsoft.UI.Dispatching.DispatcherQueue? _dispatcher;

    private string  _lastTooltip             = "";
    private string? _updateAvailableVersion;
    // Milliwatts; positive = charging, negative = draining. Nullable because an absent reading is
    // not a rate of zero: the tray's flow mark must draw nothing rather than claim "at rest".
    private int?    _lastRateMw;
    private int?    _lastRemainingMwh;   // cached so RefreshTooltip can rebuild without a battery event
    private int?    _lastFullMwh;
    private int?    _lastDesignMwh;      // design capacity — the battery-health denominator
    private bool    _lastLowPowerMode;   // Windows Energy Saver active
    private ChargeThresholdState? _lastThresholdState;

    /// <summary>Whole hours left, from the same estimate the tooltip and the dashboard show, floored
    /// rather than rounded: a reading of 3 must not appear while under three hours are left.</summary>
    private int? WholeHoursLeft() =>
        BatteryStatsFormatter.HoursRemaining(_lastRateMw, _lastRemainingMwh, _lastFullMwh) is { } estimate
            ? (int)Math.Floor(estimate.Hours)
            : null;

    private void UpdateTrayIcon(int pct, PowerState state, PowerFlow? flow)
    {
        // A start-up that failed must never paint a battery reading. The icon is the only thing
        // most people ever look at, and a normal-looking one is exactly what made an instance that
        // watched nothing indistinguishable from a working one.
        if (StartupHealth.IsDegraded)
        {
            if (!_degradedTrayShown) RunOnUi(ApplyDegradedTrayPresentation);
            return;
        }

        // Re-read on whichever thread gets here, so a repaint that waited in the queue draws the
        // style and the thresholds in force now rather than the ones set when it was posted. The
        // threshold state is already cached from this tick's ChargeThresholdService.Read.
        var settings = SettingsService.Current;
        var request  = new TrayIconRequest(pct, state, settings.IconMode, _lastThresholdState, flow,
                                           settings.PercentageIconWanted, settings.PercentageDigitStyle,
                                           WholeHoursLeft());
        if (!_iconLatch.NeedsRepaint(request)) return;

        // UI thread only — ReportUpdated fires on an MTA thread, and mutating or disposing the icon
        // off-thread faults the native tray/GDI handle, an access violation that bypasses managed
        // try/catch and kills the process.
        if (_dispatcher is { } dq && !dq.HasThreadAccess)
        {
            // A refused enqueue is a repaint that will never happen; the latch is untouched either
            // way, so the next tick tries again rather than deduping against an icon that never moved.
            if (!dq.TryEnqueue(() => UpdateTrayIcon(pct, state, flow)))
                AppLog.Error("UpdateTrayIcon.Enqueue", new InvalidOperationException(
                    "The dispatcher queue refused the tray-icon repaint; the icon still shows the previous state."));
            return;
        }

        try
        {
            var newIcon = IconGenerator.RenderBatteryIcon(request.Pct, request.State, request.Mode,
                                                          request.Threshold, request.Flow, request.DigitStyle,
                                                          request.HoursLeft);
            var oldIcon = _currentBatteryIcon;
            _trayIcon!.Icon     = newIcon;
            _currentBatteryIcon = newIcon;
            oldIcon?.Dispose();

            // Inside the same guard and before the latch commits: a second icon that failed to
            // appear must leave the latch unset, so the next tick tries again rather than deduping
            // against a tray that never got it.
            ApplyPercentageIcon(request);

            // Only here: the latch records what the tray icon is showing, not what was asked for.
            _iconLatch.MarkPainted(request);
        }
        catch (Exception ex)
        {
            // Non-fatal, but logged: a swallowed failure would leave the stale icon in place with
            // nothing anywhere to say why.
            AppLog.Error("UpdateTrayIcon", ex);
        }
    }

    /// <summary>
    /// Brings the second, display-only icon into line with <paramref name="request"/>: creates it
    /// the first time the setting asks for one, repaints it on every later tick, and removes it
    /// when the setting goes off. UI thread only, like every other tray mutation.
    /// </summary>
    private void ApplyPercentageIcon(TrayIconRequest request)
    {
        if (!request.Percentage)
        {
            if (_percentageIcon is not { } stale) return;

            // Cleared before disposal: a throw must not leave a disposed icon reachable.
            _percentageIcon = null;
            var lastFrame = _currentPercentageIcon;
            _currentPercentageIcon = null;
            stale.Dispose();
            lastFrame?.Dispose();
            return;
        }

        if (_percentageIcon is null)
        {
            var icon = new TaskbarIcon
            {
                // Its own identity, so the shell keeps this icon's position separately from the
                // main one's. Set before creation, and never a CustomName, which would write the
                // library's own path-derived value back over it.
                Id = TrayIconIdentity.PercentageValue,
            };

            // Its right-click menu holds the digit style alone; no click commands and no tooltip.
            // Everything else reachable from the tray stays on the main icon.
            if (_menu is not null) icon.ContextFlyout = _menu.PercentageIconFlyout;

            //
            // enablesEfficiencyMode: false for the same reason the main icon passes it — the flag
            // is a property of the PROCESS, so one icon created with the library's default would
            // drop the whole application into the lowest priority class for the rest of the run.
            icon.ForceCreate(enablesEfficiencyMode: false);
            _percentageIcon = icon;
        }

        var next     = IconGenerator.RenderPercentageIcon(request.Pct, request.State, request.DigitStyle,
                                                          request.HoursLeft);
        var previous = _currentPercentageIcon;
        _percentageIcon.Icon    = next;
        _currentPercentageIcon  = next;
        previous?.Dispose();
    }

    /// <summary>
    /// States the outcome of an update the previous version started for itself. That version could
    /// not report one: Setup installs unattended over the files it held, so it was gone before an
    /// outcome existed. This start is the report — the running version against the one the update
    /// was for, which is evidence the installer's exit code could not have been.
    /// </summary>
    /// <remarks>A landed update says nothing here; the "What's new" window below is its report.
    /// Only a failure is stated outright, because nothing else states it — the installer's own
    /// message is suppressed in an unattended run by design.</remarks>
    private void ReportTheOutcomeOfAnUnattendedUpdate()
    {
        try
        {
            var handover = UnattendedUpdate.Read();
            if (handover is null) return;

            string running = AppInfo.Version;
            var verdict = UnattendedUpdate.VerdictFor(handover.TargetVersion, running);

            if (verdict == UpdateVerdict.DidNotComplete)
            {
                string text = UnattendedUpdate.DidNotCompleteMessage(
                    handover.TargetVersion, running, UnattendedUpdate.ReadRefusal(),
                    UnattendedUpdate.InstallerLogPath);
                AppLog.Info($"Update: v{handover.TargetVersion} did not install; still v{running}.");
                // Off the start-up path: MessageBoxW blocks its own thread until it is dismissed.
                Task.Run(() => NativeMessageBox.Warning(IntPtr.Zero, AppInfo.Name, text));
            }
            else if (verdict == UpdateVerdict.Installed)
            {
                AppLog.Info($"Update: v{handover.TargetVersion} installed and started.");
            }

            // Once reported, never again: the record is one attempt, not a standing state.
            UnattendedUpdate.Clear();
        }
        catch (Exception ex)
        {
            // A report is not worth a failed start-up.
            AppLog.Error("ReportTheOutcomeOfAnUnattendedUpdate", ex);
        }
    }

    /// <summary>
    /// Shows what changed, once, on the first start under a version the machine has not run before.
    /// Nothing is shown on a first install: there is no version this one replaced. The version is
    /// recorded whether or not a report is shown, so a build with no notes does not queue one up for
    /// the next start.
    /// </summary>
    private void ReportWhatsNewIfTheVersionMoved()
    {
        try
        {
            string running = AppInfo.Version;
            string seen    = SettingsService.Current.LastSeenVersion;
            if (string.Equals(seen, running, StringComparison.OrdinalIgnoreCase)) return;

            SettingsService.Update(s => s.LastSeenVersion = running);

            if (seen.Length == 0) return;                       // first install
            if (ReleaseNotes.For(running) is null) return;      // a build made between releases

            // The window waits on the same gate every other window does, and the menu owns it, so
            // opening it here and from the tray gives one window rather than two.
            _ = WindowsReady.ContinueWith(_ => RunOnUi(() => _menu?.ShowWhatsNew()),
                                          TaskScheduler.Default);
        }
        catch (Exception ex)
        {
            // A report is not worth a failed start-up.
            AppLog.Error("ReportWhatsNewIfTheVersionMoved", ex);
        }
    }

    /// <summary>The identities the shell files this application's tray icons under. The second is
    /// listed only while it exists, so nothing is written for an icon that is not registered.</summary>
    private IReadOnlyList<Guid> RegisteredTrayIcons() =>
        _percentageIcon is null
            ? [TrayIconIdentity.Value]
            : [TrayIconIdentity.Value, TrayIconIdentity.PercentageValue];

    /// <summary>
    /// Brings the tray icons' overflow position into line with the "Show icons in main tray"
    /// setting. Experimental by declaration: it writes a value no interface documents, so every
    /// outcome other than success is doing nothing at all. UI thread only — it re-registers the
    /// icons when something moved.
    /// </summary>
    private void ApplyTrayPromotion()
    {
        try
        {
            bool wanted = SettingsService.Current.PromoteTrayIcons;
            var  stored = SettingsService.Current.TrayPromotionRestore;

            // Nothing to restore and nothing asked for: the ordinary state, and it must not touch
            // the registry or write the settings file on every repaint.
            if (!wanted && stored.Count == 0) return;

            // On a copy, so the registry work happens outside the settings lock and the file is
            // written only where the record actually moved.
            var memory = new List<TrayPromotionMemory>(stored);
            bool moved = TrayIconPromotion.Apply(wanted, RegisteredTrayIcons(), memory,
                                                 new RegistryTrayPromotionStore());
            if (memory.Count != stored.Count)
                SettingsService.Update(s => s.TrayPromotionRestore = memory);

            // The shell reads the flag when an icon registers, so an icon already on screen keeps
            // its old position until it is re-added. Explorer is never restarted on anyone's behalf.
            if (!moved) return;
            foreach (var icon in new[] { _trayIcon, _percentageIcon })
                if (icon is { } present)
                {
                    present.TrayIcon.TryRemove();
                    present.TrayIcon.Create();
                }
        }
        catch (Exception ex)
        {
            // A tray position is not worth a failed start-up or a killed repaint.
            AppLog.Error("ApplyTrayPromotion", ex);
        }
    }

    /// <summary>Repaints from the last reading, for the sources that change the icon without a
    /// battery event of their own. Deduped by the latch, so an unrelated change costs nothing.</summary>
    private void RepaintTrayIconFromLastReading()
    {
        var (pct, state, flow) = TrayIconLatch.ReadingOrUnknown(_lastIconState);
        UpdateTrayIcon(pct, state, flow);
    }

    /// <summary>
    /// The tray slot size is DPI-dependent, so a display topology or DPI change drops the cached
    /// slot size and repaints the icon at the new resolution. The taskbar's light/dark setting is
    /// dropped on the same event: it decides the glyph's outline strength, and this is the display
    /// notification the shell does raise.
    /// </summary>
    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        // Noted for the lid trail as well as the icon: a dock or a monitor topology change is one of
        // the things that reaches the lid callback with no lid having moved.
        LidEventLog.NoteDisplayChange();
        Helpers.IconGenerator.InvalidateSlotSizeCache();
        Helpers.IconGenerator.InvalidateThemeCache();
        ForceIconRefresh();
    }

    /// <summary>
    /// Repaints the tray icon when the shell's light/dark setting flips, which decides the glyph's
    /// outline strength and the arc's empty track. Three categories can carry it: General is where
    /// WM_SETTINGCHANGE "ImmersiveColorSet" lands (no SPI code, so it falls to the default), Color
    /// comes from WM_SYSCOLORCHANGE and VisualStyle from WM_THEMECHANGED. General is also the
    /// catch-all for every unmapped setting, so the repaint is gated on the theme value having
    /// actually moved rather than on the event arriving.
    /// </summary>
    private void OnUserPreferenceChanged(object? sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        if (!Helpers.IconGenerator.CategoryCanCarryThemeChange(e.Category)) return;
        if (!Helpers.IconGenerator.RefreshThemeCacheIfChanged()) return;

        // SystemEvents raises on its own hidden-window thread, so the repaint has to be marshalled.
        // RunOnUi and never a bare TryEnqueue: a throw inside a raw dispatcher callback does not
        // reach Application.UnhandledException and kills the process as a stowed 0xC000027B.
        RunOnUi(ForceIconRefresh);
    }

    /// <summary>Forces an immediate tray icon re-render from the last known battery state, or from
    /// the unknown state when no battery report has arrived yet — the style change, the slot-size
    /// change and the tray recreate that call this all have to show without waiting for a tick.</summary>
    internal void ForceIconRefresh()
    {
        // A degraded instance repaints the warning mark, not a reading — the slot size and the
        // taskbar theme move under it just the same.
        if (StartupHealth.IsDegraded)
        {
            _degradedTrayShown = false;
            RunOnUi(ApplyDegradedTrayPresentation);
            return;
        }

        // The pixels changed without the request changing, so the latch has to be dropped first.
        _iconLatch.Invalidate();
        RepaintTrayIconFromLastReading();

        // After the repaint, so a second icon this pass created is one of the icons considered.
        // This is the path a Settings change comes back through, and it runs on a style, DPI or
        // theme change rather than on every battery tick.
        RunOnUi(ApplyTrayPromotion);
    }

    /// <summary>
    /// Rebuilds the tray tooltip and the icon from the last cached reading, for the changes that
    /// arrive without a battery event (the travel-override activate/revert). Re-reads the charge
    /// threshold, so a just-restored Smart Charge limit shows in both immediately.
    /// </summary>
    internal void RefreshTooltip()
    {
        // The vendor RPC stays OUTSIDE the lock — never hold _batteryReportLock across an EC call.
        var threshold = ChargeThresholdService.Read();

        // Then take the lock, so this off-thread writer does not pair the new threshold with a
        // previous tick's battery fields.
        int pct; int? remaining, full;
        using (_batteryReportLock.EnterScope())
        {
            _lastThresholdState = threshold;
            pct       = _lastIconState.Pct < 0 ? 0 : _lastIconState.Pct;
            remaining = _lastRemainingMwh;
            full      = _lastFullMwh;
        }
        UpdateTooltip(pct, remaining, full);
        // The icon carries the threshold marks too, and the threshold is what just moved. Deduped by
        // the latch, so an unchanged one costs nothing.
        RepaintTrayIconFromLastReading();
    }

    /// <summary>
    /// Marshals <paramref name="action"/> onto the UI thread with a guaranteed catch: an exception
    /// inside a DispatcherQueue callback does NOT reach Application.UnhandledException, and tears the
    /// process down as an opaque 0xC000027B stowed exception instead.
    /// </summary>
    private void RunOnUi(Action action)
    {
        var dq = _dispatcher;
        if (dq is null) return;
        dq.TryEnqueue(() =>
        {
            try { action(); }
            catch (Exception ex) { LogCrash("RunOnUi", ex); }
        });
    }

    private void UpdateTooltip(int pct, int? remainingMwh, int? fullMwh)
    {
        // Same reason as UpdateTrayIcon: while start-up has failed the tooltip says so and nothing
        // else, so a hover cannot report a battery level nothing is watching.
        if (StartupHealth.IsDegraded) return;

        var lines = new System.Text.StringBuilder();

        // A tray tooltip is plain text, so a colour emoji is the only way to carry the brand teal.
        lines.Append($"💠 ChargeKeeper  v{AppInfo.Version}");

        // U+FE0E forces the bolt to its text/outline form, so it renders bright like the ⚙/⏱/⬆
        // outlines rather than as a dark colour emoji on the dark tooltip background.
        bool onAc = _lastIconState.State != PowerState.Discharging;
        string chargeIcon = onAc ? "⚡︎" : "🔋";
        // Adapter wattage rides the "AC" label — it is a property of the power source, not a new
        // stat — and only shows on AC, where the cache is warm.
        string acLabel = ChargerInfoService.CachedWattage is { } watts ? $"AC ({watts}W)" : "AC";
        lines.Append(onAc
            ? $"\n{chargeIcon} {acLabel} · {pct}%"
            : $"\n{chargeIcon} {pct}%");
        int rateMw = _lastRateMw ?? 0;
        string? rate = (onAc && rateMw > 0) || (!onAc && rateMw < 0)
            ? PowerFormat.SignedRate(rateMw)
            : null;
        if (rate is not null)
            lines.Append($"  ·  {rate}");

        string? timeText = BatteryStatsFormatter.FormatTimeRemaining(_lastRateMw, remainingMwh, fullMwh);
        if (timeText is not null)
            lines.Append($"\n⏱ {timeText}");

        // A mode-based vendor (HP, Surface) reports Start as 0 by contract, so it gets a cap rather
        // than a range.
        if (TravelOverrideService.IsActive)
            lines.Append("\n🔝 Charging to 100% once");
        else if (_lastThresholdState is { IsLimiting: true } sc)
            lines.Append(sc.HasStartThreshold ? $"\n⚙ Smart Charge: {sc.Start}–{sc.Stop}%"
                                              : $"\n⚙ Smart Charge: to {sc.Stop}%");

        // The screen hold is the one keep-awake state that costs real power, so it is the only part
        // of the session the tooltip carries. U+FE0E keeps the sun an outline, like the glyphs above.
        if (KeepAwakeService.Current is not null && SettingsService.Current.KeepAwakeDisplayOn)
            lines.Append("\n☀︎ Keep Awake: screen on");

        if (_updateAvailableVersion is { } uv)
            lines.Append($"\n⬆ Update available: v{uv}");

        var tooltip = lines.ToString();

        // NOTIFYICONDATA.szTip holds at most 127 UTF-16 chars (+ NUL); clamp so the shell doesn't
        // silently truncate, without splitting a surrogate pair.
        const int MaxTipLength = 127;
        if (tooltip.Length > MaxTipLength)
        {
            int cut = MaxTipLength - 1;                       // leave room for the ellipsis
            if (char.IsHighSurrogate(tooltip[cut - 1])) cut--;
            tooltip = string.Concat(tooltip.AsSpan(0, cut), "…");
        }

        if (tooltip == _lastTooltip) return;
        _lastTooltip = tooltip;

        RunOnUi(() =>
        {
            try
            {
                if (_trayIcon is not null)
                    _trayIcon.ToolTipText = tooltip;
            }
            catch (Exception ex)
            {
                // The shell refuses the update around a resume; forgetting the text lets the next
                // reading write it again.
                _lastTooltip = "";
                AppLog.Info($"Tray tooltip update refused by the shell ({ex.GetType().Name}); it is written again with the next reading.");
            }
        });
    }

    // The whole background update mechanism, held for the life of the process: the check on the
    // chosen cadence, the tray line and the install nobody is asked about. Rebuilt when the cadence
    // changes, because the policy takes its options once.
    private UnattendedUpdatePolicy? _updatePolicy;
    private UpdateCheckCadence _updatePolicyCadence;
    private readonly object _updatePolicyLock = new();

    private void StartUpdatePolicy()
    {
        if (_menu is { } menu)
        {
            // Held for the process's life. The lid is shut, so the machine reads as free exactly when
            // it is on its way to sleep.
            menu.Updates.Holds.Hold(() => LidWaitStates.IsWaiting(LidDelayService.WaitNow().State)
                                              ? UpdateSchedulePolicy.LidCloseWaitRunning : null);
            KeepAwakeService.StateChanged += FollowKeepAwakeSession;
            FollowKeepAwakeSession();
        }

        SettingsService.Changed  += ApplyUpdateCadence;
        SettingsService.Reloaded += ApplyUpdateCadence;
        ApplyUpdateCadence();
    }

    /// <summary>Builds the policy for the cadence in settings, replacing one built for another. Every
    /// settings write lands here, so an unchanged cadence changes nothing.</summary>
    private void ApplyUpdateCadence()
    {
        try
        {
            // The menu owns the update service; without it there is nothing to check through.
            if (_menu is not { } menu) return;

            var cadence = SettingsService.Current.UpdateCheckCadence;
            lock (_updatePolicyLock)
            {
                if (_updatePolicy is not null && cadence == _updatePolicyCadence) return;

                if (_updatePolicy is not null)
                    AppLog.Info($"Update check cadence changed to {cadence}; the background check restarts.");

                _updatePolicy?.Dispose();
                _updatePolicy        = menu.Updates.Unattended(
                    cadence, () => SettingsService.Current.InstallUpdatesAutomatically, OnUpdateTick);
                _updatePolicyCadence = cadence;
                _updatePolicy.Start();
            }
        }
        catch (Exception ex) { AppLog.Error("App.ApplyUpdateCadence", ex); }
    }

    // A Keep Awake session lives in memory only, and the installer's restart would end it.
    private IDisposable? _keepAwakeInstallHold;

    private void FollowKeepAwakeSession()
    {
        if (_menu is not { } menu) return;
        lock (_updatePolicyLock)
        {
            bool running = KeepAwakeService.Current is not null;
            if (running && _keepAwakeInstallHold is null)
                _keepAwakeInstallHold = menu.Updates.Holds.Hold(UpdateSchedulePolicy.KeepAwakeRunning);
            else if (!running && _keepAwakeInstallHold is not null)
            {
                _keepAwakeInstallHold.Dispose();
                _keepAwakeInstallHold = null;
            }
        }
    }

    /// <summary>Every tick that carries a release — found, refused, not prepared or started — puts
    /// it on the tray line and in the tooltip. Only "nothing found" carries none.</summary>
    private void OnUpdateTick(UnattendedTick tick)
    {
        if (tick.Release?.VersionText is not { Length: > 0 } version)
            return;
        if (tick.Outcome is UnattendedOutcome.Refused or UnattendedOutcome.DownloadRefused)
            AppStatus.Set($"Update {version} was refused");
        else if (version != _updateAvailableVersion)
            AppStatus.Set($"Update {version} found");
        if (version == _updateAvailableVersion) return;

        _updateAvailableVersion = version;
        // Pass the cached capacities: nulls here would drop the "remaining" line and latch the
        // shortened text into _lastTooltip.
        UpdateTooltip(_lastIconState.Pct < 0 ? 0 : _lastIconState.Pct, _lastRemainingMwh, _lastFullMwh);
        RunOnUi(() => _menu?.SetUpdateBadge(version));
    }

    // A tray click that lands while the popup is open first deactivates it, so guard against
    // immediately re-showing the popup from that same click.
    private const int ReopenGuardMs = 300;

    // True while a tray click is parked on the settle gate. UI thread only, so no locking.
    private bool _clickParkedOnGate;

    // When the previous tray left-click arrived, for TrayClickPolicy's double-click test. Null once
    // a pair has resolved, so a third rapid click starts a fresh pair. UI thread only.
    private DateTimeOffset? _lastTrayClickAt;

    // async void is safe here: this is an ICommand handler and the try/catch spans the await, which
    // is the settle gate and is normally already complete.
    private async void ToggleDashboard()
    {
        long clickedAt = System.Diagnostics.Stopwatch.GetTimestamp();
        bool parked = false, built = false;

        // Stamped BEFORE the settle gate below: a double-click is about how fast the USER clicked,
        // and the gate can park a click for as long as the user's own startup delay setting.
        var now      = DateTimeOffset.Now;
        var previous = _lastTrayClickAt;
        _lastTrayClickAt = now;

        // A failure building or showing the popup must not take down the tray app.
        try
        {
            if (!WindowsReady.IsCompleted)
            {
                // Park the FIRST click and drop the rest: replaying them all in order would read as
                // open-then-hide. ReopenGuardMs cannot absorb it — the second click would take the
                // IsVisible branch and never reach the guard.
                if (_clickParkedOnGate) return;
                _clickParkedOnGate = true;
                parked = true;
                try     { await WindowsReady.ConfigureAwait(true); }
                finally { _clickParkedOnGate = false; }
            }

            // Subscribe Closed only at creation so handlers don't accumulate on every click.
            if (_dashboard is null)
            {
                _dashboard = new DashboardWindow(this);
                built = true;
                _dashboard.Closed += (_, _) =>
                {
                    AppLog.Info("Dashboard window closed.");
                    _dashboard = null;
                };
            }

            switch (TrayClickPolicy.Decide(now, previous, NativeMethods.DoubleClickTime,
                                           _dashboard.AppWindow.IsVisible, _dashboard.SinceHidden,
                                           TimeSpan.FromMilliseconds(ReopenGuardMs)))
            {
                case TrayClickAction.HideDashboard:
                    _dashboard.HideWindow();
                    break;

                case TrayClickAction.OpenDashboard:
                    _dashboard.ShowNearTray();
                    LogDashboardOpenTime(clickedAt, built, parked);
                    break;

                case TrayClickAction.OpenSettingsAndHideDashboard:
                    // Ends the pair, so a third rapid click is a fresh first click.
                    _lastTrayClickAt = null;
                    // Hidden BEFORE Settings is activated: the dashboard is IsAlwaysOnTop and would
                    // otherwise fight the new window for z-order at the same corner of the screen.
                    if (_dashboard.AppWindow.IsVisible) _dashboard.HideWindow();
                    ShowSettingsWindow();
                    break;

                // TrayClickAction.None: the same gesture that just auto-hid the popup.
            }
        }
        catch (Exception ex)
        {
            LogCrash("ToggleDashboard", ex);
            _dashboard = null;   // drop the half-built window so the next click retries cleanly
        }
    }

    /// <summary>
    /// Logs the time from the tray click to the first frame composed after the popup was shown. The
    /// handler removes itself on that frame, so an open costs one subscription and one line.
    /// </summary>
    private static void LogDashboardOpenTime(long clickedAt, bool built, bool parked)
    {
        EventHandler<object>? onFrame = null;
        onFrame = (_, _) =>
        {
            Microsoft.UI.Xaml.Media.CompositionTarget.Rendering -= onFrame;
            long ms = (long)System.Diagnostics.Stopwatch.GetElapsedTime(clickedAt).TotalMilliseconds;
            AppLog.Info($"Dashboard opened in {ms} ms, " +
                        (built ? "newly built" : "reused") +
                        (parked ? ", after waiting for start-up to finish." : "."));
        };
        Microsoft.UI.Xaml.Media.CompositionTarget.Rendering += onFrame;
    }

    /// <summary>
    /// Opens the resizable battery-history graph window, or focuses it if already open. The window
    /// dismisses itself on focus loss, so Closed is what keeps the singleton reference honest.
    /// </summary>
    internal void ShowHistoryWindow()
    {
        // Guarded like its two siblings: BatteryHistoryWindow renders its graph in the constructor,
        // and a throw from this XAML event handler would reach Application.UnhandledException,
        // which deliberately leaves Handled = false.
        try
        {
            if (_historyWindow is not null)
            {
                _historyWindow.Activate();
                return;
            }

            // Captured BEFORE HideWindow below: the pop-out animates open from the dashboard's rect,
            // and null places the window at its final rect directly.
            Windows.Graphics.RectInt32? origin = null;
            if (_dashboard is { } dash && dash.AppWindow.IsVisible)
            {
                origin = new Windows.Graphics.RectInt32(
                    dash.AppWindow.Position.X, dash.AppWindow.Position.Y,
                    dash.AppWindow.Size.Width, dash.AppWindow.Size.Height);

                // Hidden now rather than via its own Deactivated handler: the dashboard is
                // IsAlwaysOnTop and would keep fighting the pop-out for z-order at the same rect.
                dash.HideWindow();
            }

            _historyWindow = new BatteryHistoryWindow(origin);
            _historyWindow.Closed += (_, _) => _historyWindow = null;
            _historyWindow.Activate();
        }
        catch (Exception ex)
        {
            LogCrash("ShowHistoryWindow", ex);
            _historyWindow = null;   // drop the half-built window so the next click retries cleanly
        }
    }

    /// <summary>
    /// Opens the Settings window, or focuses it if already open. Unlike the dashboard and the
    /// history pop-out this is a normal titled window that stays open until the user closes it.
    /// </summary>
    internal async void ShowSettingsWindow()
    {
        try
        {
            await WindowsReady.ConfigureAwait(true);   // see ToggleDashboard for why this is async void

            if (_settings is not null)
            {
                _settings.RefreshAllSections();   // pick up any change made while it sat in the background
                _settings.Activate();
                _settings.CheckForUpdatesAutomatically();
                return;
            }

            _settings = new SettingsWindow(_menu!, _mqtt);
            _settings.Closed += (_, _) => _settings = null;
            _settings.Activate();
            _settings.CheckForUpdatesAutomatically();
        }
        catch (Exception ex)
        {
            LogCrash("ShowSettingsWindow", ex);
            _settings = null;   // drop the half-built window so the next click retries cleanly
        }
    }

    private void Shutdown()
    {
        _intentionalExit = true;          // tells OnProcessExit this teardown is legitimate
        WatchdogTask.WriteHoldMarker();   // and tells the watchdog task to stay down
        AppLog.Info("User exit via tray menu.");

        Battery.AggregateBattery.ReportUpdated -= OnBatteryReportUpdated;
        ChargeByTimeService.Stop();
        Microsoft.Win32.SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        // SystemEvents holds its handlers in a static list, so an app that forgets this one stays
        // rooted for the life of the process.
        Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        Microsoft.Win32.SystemEvents.SessionEnding -= OnSessionEnding;
        TravelOverrideService.StateChanged -= RefreshTooltip;
        KeepAwakeService.StateChanged -= RefreshTooltip;
        SettingsService.Changed  -= ApplyPerformanceSettings;
        SettingsService.Reloaded -= ApplyPerformanceSettings;
        SettingsService.Changed  -= ApplyUpdateCadence;
        SettingsService.Reloaded -= ApplyUpdateCadence;
        lock (_updatePolicyLock) _updatePolicy?.Dispose();
        // Stops both timers and writes out whatever the last second collected.
        _performanceSampler?.Dispose();
        PerformanceHistoryService.Flush();
        NetworkLocationService.Stop();
        _shutdownCancelledProbe?.Dispose();
        LidDelayService.Stop();   // hands the Windows lid-close action back before we go
        ScreenCameraService.Stop();   // turns the screen on before the process goes
        ScriptLidTrigger.Stop();
        _mqtt?.Dispose();         // publishes offline, and leaves the document standing
        _currentBatteryIcon?.Dispose();
        _currentPercentageIcon?.Dispose();
        ToastService.Cleanup();
        _trayIcon?.Dispose();
        _trayIcon = null;
        // Both icons go, or the one left behind is a ghost in the tray until the shell is poked.
        _percentageIcon?.Dispose();
        _percentageIcon = null;
        // Nulled, not only disposed: every null-check guard elsewhere in this file assumes a null
        // field means "not available", and a disposed-but-non-null field left a late callback free
        // to touch it and throw ObjectDisposedException instead of being turned away.
        Application.Current.Exit();
    }
}
