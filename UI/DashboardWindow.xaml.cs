using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Devices.Power;
using Windows.Foundation;
using Windows.System.Power;
using ChargeKeeper.Helpers;
using ChargeKeeper.Services;
using ZeroZero.Win32;

namespace ChargeKeeper.UI;

/// <summary>
/// Borderless popup above the tray showing battery status and the vendor power features. It
/// auto-dismisses on focus loss and refreshes every 5 seconds while active.
/// </summary>
public sealed partial class DashboardWindow : Window
{
    // Wide enough for the badges' description lines, which at 340 ran out of room beside the
    // switch; widened again from 380 for general breathing room and so the badge stack's own
    // bottom padding (see RootGrid in the XAML) could grow without the chip rows wrapping.
    private const int WindowWidth = 400;

    // What PresetButtonPanel is allowed before its first arrange: WindowWidth less RootGrid's 20 px
    // padding either side and the Smart Charge badge's 10 px either side. The same width the
    // travel-override button occupies, which is what the preset rows have to line up with.
    private const double PresetPanelWidth = WindowWidth - 40 - 20;

    /// <summary>Narrowest lid chip that still reads: five glyphs at FontSize 11 plus its padding.</summary>
    private const double LidChipWidth = 44;

    // Arc gauge geometry: 100×100 px canvas, clock-face 135° start — 4:30, not 7 o'clock — and a
    // 270° clockwise sweep ending at 1:30, so the 90° gap sits on the right-hand side.
    private const double GaugeCx         = 50;
    private const double GaugeCy         = 50;
    // The largest radius that keeps the tick tips inside the canvas: they add 6 beyond it.
    private const double GaugeRadius     = 42;
    private const double GaugeStartAngle = RingGeometry.StartAngle;
    private const double GaugeSweep      = RingGeometry.Sweep;

    // The border toggled onto an off badge once BadgeInactiveBrush lost its tint, and the absence of
    // one on an active/costly badge — kept pixel-identical to before that change.
    private static readonly Thickness NoBorder    = new(0);
    private static readonly Thickness BadgeBorder = new(1);

    // The badge padding in the markup, and the one-line row's: no frame and no vertical padding, and
    // the switch gives up the 10 px its template reserves above and below its 20 px track.
    private static readonly Thickness BadgePadding        = new(10, 5, 10, 5);
    private static readonly Thickness OneLineBadgePadding = new(10, 0, 10, 0);
    private static readonly Thickness OneLineToggleMargin = new(0, -10, 0, -10);

    // Preset-chip "shrink and dim": the shrunk, dimmed off-state metrics only. The on state carries
    // none of its own — it clears back to TimeScaleButtonStyle, so a chip at rest reads exactly as
    // the graph's range buttons do.
    private const double              ChipDimmedFontSize = 10;
    private static readonly Thickness ChipDimmedPadding  = new(5, 1, 5, 1);

    /// <summary>The chrome every row of quick buttons in the app shares, declared in App.xaml. The
    /// chip rows are built in code, so it is fetched rather than named in markup.</summary>
    private static Style QuickButtonStyle => (Style)Application.Current.Resources["TimeScaleButtonStyle"];

    // Margin between window edge and work-area boundary (DIPs, scaled per monitor).
    private const int EdgeMargin = 12;

    private readonly DispatcherTimer _refreshTimer;
    private readonly App             _app;

    // When the popup was last hidden — lets the tray click that auto-dismissed it avoid re-showing.
    private DateTime _hiddenAtUtc = DateTime.MinValue;

    // Guards OnThresholdRangeChanged against its own writes: the device sync and the min-gap
    // enforcement both set RangeStart/RangeEnd, which would re-enter it.
    private bool _updatingSliders = false;

    // Same for the badge switches and chips: a programmatic write raises the click's own event.
    private bool _updatingBadges = false;

    // "One line until it matters" (Settings > Appearance): whether each badge's off-state row is
    // expanded in place, overriding the collapsed dense row the setting would otherwise show. Reset
    // to collapsed every time the popup opens — see ShowNearTray — rather than persisted.
    private bool _smartChargeExpanded;
    private bool _smartStandbyExpanded;
    private bool _runScreenOffExpanded;
    private bool _lidDelayExpanded;
    private bool _keepAwakeExpanded;

    // The last span the user ran, so the switch resumes that one; the service keeps no history.
    private KeepAwakeRequest? _lastKeepAwake;

    // What KeepAwakePresetPanel is built from; rebuilding only on a change keeps the reconcile cheap.
    private IReadOnlyList<KeepAwakeRequest> _keepAwakeChips = [];

    // Cached from the battery read that precedes every badge pass, so the Keep Awake badge can warn
    // about a screen hold on battery without a second read. Starts on AC: nothing warns until a real
    // reading says otherwise.
    private bool _onAC = true;

    // Same purpose for the two lid chip groups: the sets only change when a preset is added, removed
    // or edited, so the 5 s reconcile must not rebuild a row underneath a pointer.
    private IReadOnlyList<int> _lidDelayChips = [];
    private IReadOnlyList<int> _lidLevelChips = [];

    // Whether the two lid groups are currently laid out beside each other; re-laying out on every
    // tick would move a chip under the pointer.
    private bool _lidGroupsSideBySide;

    // Same for PresetButtonPanel: rebuilding on every 5 s tick would drop the button under the pointer.
    private IReadOnlyList<string> _presetButtonLabels = [];

    // The column/row shape PresetButtonPanel is currently arranged in, so a SizeChanged that does not
    // change it re-places nothing. Reset whenever the buttons are rebuilt: the new ones carry no
    // Grid.Row/Column and would otherwise all pile into the first cell.
    private (int Columns, int Rows) _presetGridShape;

    // Set from the first slider move until the debounced apply lands; freezes Refresh's slider sync.
    private bool _thresholdEditPending = false;

    // Bumped per slider change, so an apply completing after a newer edit knows not to clear the freeze.
    private int _thresholdEditGeneration;

    // Debounces auto-apply: each slider move restarts it; it fires once the user pauses.
    private readonly DispatcherTimer _thresholdApplyTimer;

    // Destroys the window once it has sat hidden long enough; never armed with _refreshTimer.
    private readonly DispatcherTimer _idleCloseTimer;

    // The charge-threshold/standby shape the last successful vendor read produced, kept for the
    // running app's life so the next open can draw and show the window before a fresh read even
    // starts (see ShowNearTray/BeginVendorRead). Static: App recreates the window itself after an
    // idle close, but the read that produced this state did not become any less true for that.
    // Null/false/false — nothing read yet — is also the right first-run default: every
    // capability-gated section it drives starts collapsed until a real read says otherwise.
    private static ChargeThresholdState? _cachedChargeState;
    private static bool _cachedStandbySupported;
    private static bool _cachedStandbyOn;

    public TimeSpan SinceHidden => DateTime.UtcNow - _hiddenAtUtc;

    public DashboardWindow(App app)
    {
        _app = app;
        InitializeComponent();
        ConfigureThresholdRange();
        ConfigureWindowChrome();

        // The header mark is drawn at its own frame size rather than resampled from one asset.
        BrandMarkImage.Attach(BrandMark);

        // Track arc never changes — build it once here instead of every refresh tick.
        GaugeTrack.Data = RingGeometry.Arc(GaugeCx, GaugeCy, GaugeRadius, GaugeStartAngle, GaugeSweep);

        // From the shared palette, so "charge limit" is the same brush here and in the history graph.
        GaugeStartTick.Stroke = AppColors.HistoryLimitBrush;
        GaugeStopTick.Stroke  = AppColors.HistoryLimitBrush;

        _refreshTimer      = new() { Interval = TimeSpan.FromSeconds(5) };
        _refreshTimer.Tick += (_, _) => Refresh();

        _thresholdApplyTimer          = new() { Interval = TimeSpan.FromMilliseconds(700) };
        _thresholdApplyTimer.Tick    += (_, _) => CommitThresholds();

        _idleCloseTimer       = new() { Interval = DashboardIdlePolicy.IdleCloseAfter };
        _idleCloseTimer.Tick += (_, _) => CloseIfIdle();

        // A charge-control change made anywhere else must reach an open dashboard at once: the 5 s
        // poll cannot see state that isn't in the EC. Both fire off-thread, hence RunOnUi.
        ChargeControlService.StateChanged  += OnExternalStateChanged;
        TravelOverrideService.StateChanged += OnExternalStateChanged;

        // Keep Awake and Lid delay each have their own RPC-free reconcile; neither event above covers
        // them. The lid event carries the feature standing itself down after a lid close reached sleep.
        KeepAwakeService.StateChanged += OnKeepAwakeStateChanged;
        LidDelayService.StateChanged  += OnLidDelayStateChanged;
        ScreenCameraService.Changed   += OnScreenCameraChanged;
        // The checked look comes from the panel's resources, set before the button's template resolves them.
        ApplyCheckedChipResources(HeaderButtons);

        // The hold reading lands every few minutes rather than on the poll, so it pushes itself in.
        AwakeHoldWatch.Updated += OnAwakeHoldsUpdated;

        // The panel's width is unknown when the buttons are built, and changes with the monitor's
        // DPI; the column count is recomputed from whatever it turns out to be.
        PresetButtonPanel.SizeChanged += (_, _) => LayoutPresetButtons();

        // A row expanded, collapsed or switched changes the badges' height in the layout pass that
        // follows; the window is refitted then, rather than on the next refresh tick.
        BadgeStack.SizeChanged += (_, _) => { if (AppWindow.IsVisible) PlaceWindow(); };

        Activated += OnActivated;
        Closed    += (_, _) =>
        {
            _closed = true;   // gates RunOnUi: in-flight background reads must not touch a dead window
            _refreshTimer.Stop();
            _thresholdApplyTimer.Stop();
            // Also covers a destroy from below (a compositor reset), which can leave this armed.
            _idleCloseTimer.Stop();
            // Static events outlive this window, and App rebuilds a fresh one after every close.
            ChargeControlService.StateChanged  -= OnExternalStateChanged;
            TravelOverrideService.StateChanged -= OnExternalStateChanged;
            KeepAwakeService.StateChanged      -= OnKeepAwakeStateChanged;
            LidDelayService.StateChanged       -= OnLidDelayStateChanged;
            ScreenCameraService.Changed        -= OnScreenCameraChanged;
            AwakeHoldWatch.Updated             -= OnAwakeHoldsUpdated;
        };
    }

    /// <summary>
    /// A charge-control change settled elsewhere. Refreshes only while on screen (it costs a blocking
    /// vendor RPC) and never during a slider edit, which <see cref="CommitThresholds"/> refreshes.
    /// </summary>
    private void OnExternalStateChanged() => RunOnUi(() =>
    {
        if (AppWindow.IsVisible && !_thresholdEditPending) Refresh();
    });

    private void OnScreenCameraChanged() => RunOnUi(() => { if (AppWindow.IsVisible) ApplyCameraControls(); });

    // ── Camera screen control ───────────────────────────────────────────────────────────────────

    /// <summary>The header button and the Run with screen off row. Neither reaches the vendor.</summary>
    private void ApplyCameraControls()
    {
        CameraButton.Visibility = ScreenCameraService.HasCamera ? Visibility.Visible : Visibility.Collapsed;
        CameraButton.IsChecked  = ScreenCameraService.IsEnabled;
        ToolTipService.SetToolTip(CameraButton, ScreenCameraService.Describe(ScreenCameraService.Status));

        var standby = ScreenCameraService.Standby;
        var state   = standby.State;
        bool chosen = standby.IsChosen;
        bool pending = ModernStandbySwitch.IsPending(state);

        bool updating = _updatingBadges;
        _updatingBadges = true;
        try { SetFeatureBadge(RunScreenOffBadge, RunScreenOffToggle, ModernStandbySwitch.ShowsOn(state, chosen)); }
        finally { _updatingBadges = updating; }
        RunScreenOffToggle.IsEnabled = ModernStandbySwitch.CanChange(state);
        RunScreenOffDetailText.Text  = ModernStandbySwitch.Describe(state, chosen);
        RestartButton.Visibility     = pending ? Visibility.Visible : Visibility.Collapsed;

        // Never collapsed while a restart is pending: the button lives in the row.
        ApplyOneLineCollapse(RunScreenOffBadge, RunScreenOffToggle, _runScreenOffExpanded,
            SettingsService.Current.OneLineUntilItMatters && !pending,
            RunScreenOffExpandedHeader, RunScreenOffCollapsedHeader, RunScreenOffChevronHost, RunScreenOffChevronGlyph);
    }

    private void OnCameraButton(object sender, RoutedEventArgs e)
    {
        bool on = CameraButton.IsChecked == true;
        if (on && ScreenCameraService.NeedsBatteryConsent)
        {
            CameraButton.IsChecked = false;
            FlyoutBase.ShowAttachedFlyout(CameraButton);
            return;
        }
        SwitchCamera(on, acceptBattery: false);
    }

    private void OnCameraBatteryAccept(object sender, RoutedEventArgs e)
    {
        CameraBatteryFlyout.Hide();
        SwitchCamera(true, acceptBattery: true);
    }

    private void OnCameraBatteryCancel(object sender, RoutedEventArgs e) => CameraBatteryFlyout.Hide();

    private void SwitchCamera(bool on, bool acceptBattery) => Task.Run(() =>
    {
        try { ScreenCameraService.SetEnabled(on, acceptBattery, ActionCause.Dashboard("camera button")); }
        catch (Exception ex) { AppLog.Error("DashboardWindow.SwitchCamera", ex); }
        finally { RunOnUi(ApplyCameraControls); }
    });

    private void OnRunScreenOffToggled(object sender, RoutedEventArgs e)
    {
        if (_updatingBadges) return;

        bool on = RunScreenOffToggle.IsOn;
        Task.Run(() =>
        {
            try { ScreenCameraService.SetRunWithScreenOff(on, ActionCause.Dashboard("Run with screen off toggle")); }
            catch (Exception ex) { AppLog.Error("DashboardWindow.OnRunScreenOffToggled", ex); }
            finally { RunOnUi(ApplyCameraControls); }
        });
    }

    private void OnRunScreenOffCollapsedRowTapped(object sender, TappedRoutedEventArgs e)
    {
        _runScreenOffExpanded = !_runScreenOffExpanded;
        ApplyCameraControls();
    }

    private void OnRestartConfirmed(object sender, RoutedEventArgs e)
    {
        RestartButton.Flyout.Hide();
        ScreenCameraService.Restart(ActionCause.Dashboard("Restart now button"));
    }

    private void OnRestartCancelled(object sender, RoutedEventArgs e) => RestartButton.Flyout.Hide();

    /// <summary>A keep-awake session started, ended or expired. Reconciles unconditionally — no vendor RPC.</summary>
    private void OnKeepAwakeStateChanged() => RunOnUi(ApplyKeepAwakeBadge);

    /// <summary>The lid-close delay was switched on or off, here or anywhere else. Reconciles
    /// unconditionally — no vendor RPC.</summary>
    private void OnLidDelayStateChanged() => RunOnUi(ApplyLidBadge);

    /// <summary>
    /// Destroys the window after a long idle spell rather than holding its XAML tree and composition
    /// surface. App nulls its reference on Closed, so the next tray click rebuilds it.
    /// </summary>
    private void CloseIfIdle()
    {
        // One-shot: stop first, so nothing re-enters here whichever branch we take below.
        _idleCloseTimer.Stop();

        // Reclaiming idle memory must never be able to take the tray app down with it.
        try
        {
            if (_closed) return;   // destroyed from below already — Close() would throw on a dead window

            if (!DashboardIdlePolicy.ShouldClose(AppWindow.IsVisible, SinceHidden))
            {
                // Re-arm: DispatcherTimer promises no lower bound, so a tick can land early.
                if (!AppWindow.IsVisible) _idleCloseTimer.Start();
                return;
            }

            AppLog.Info($"Dashboard idle for {DashboardIdlePolicy.IdleCloseAfter:g} — closing to release its UI resources.");
            Close();
        }
        catch (Exception ex)
        {
            AppLog.Error("DashboardWindow.CloseIfIdle", ex);
        }
    }

    // Set when the window closes (user action, or the framework destroying windows on a compositor
    // reset). Background reads marshalling back afterwards would throw, so RunOnUi drops them.
    private bool _closed;

    /// <summary>
    /// Sets the RangeSelector's bounds from code: assigning them in XAML throws a XamlParseException
    /// at LoadComponent on this Windows App SDK build. Guarded against a bogus apply on init.
    /// </summary>
    private void ConfigureThresholdRange() => WithSlidersSuppressed(() =>
    {
        ThresholdRange.Maximum       = 100;   // set Maximum first so Minimum never transiently exceeds it
        ThresholdRange.Minimum       = 5;
        ThresholdRange.StepFrequency = 5;
    });

    /// <summary>Raises <see cref="_updatingSliders"/> around a batch of programmatic RangeSelector
    /// writes, lowering it in a <c>finally</c> — the same shape <see cref="ApplyStatusBadges"/> uses,
    /// and for the same reason: a throw part-way through a hand-written pair latches the guard for
    /// the window's life, after which <see cref="OnThresholdRangeChanged"/> returns at its first line
    /// and no drag ever reaches the device.</summary>
    private void WithSlidersSuppressed(Action apply)
    {
        _updatingSliders = true;
        try { apply(); }
        finally { _updatingSliders = false; }
    }

    /// <summary>Immediate full refresh on a battery event, rather than waiting for the 5 s tick. UI thread only.</summary>
    internal void RefreshFromEvent() => Refresh();

    /// <summary>
    /// Marshals <paramref name="action"/> onto the UI thread with a guaranteed catch: a throw inside a
    /// raw TryEnqueue callback tears the process down as an opaque stowed exception.
    /// </summary>
    private void RunOnUi(Action action) => DispatcherQueue.TryEnqueue(() =>
    {
        if (_closed) return;   // window already destroyed — a stale callback has nothing to update
        try { action(); }
        catch (Exception ex) { AppLog.Error("DashboardWindow.RunOnUi", ex); }
    });

    public void ShowNearTray()
    {
        // A tick already queued can still arrive — CloseIfIdle's visibility check covers that.
        _idleCloseTimer.Stop();

        // Every badge starts collapsed again on a fresh open — see the fields' own comment.
        _smartChargeExpanded  = false;
        _smartStandbyExpanded = false;
        _lidDelayExpanded     = false;
        _keepAwakeExpanded    = false;
        _runScreenOffExpanded = false;

        // Before anything is drawn or measured: the window must open at the size it keeps, with the
        // graph neither built nor drawn while the setting hides it.
        ApplyGraphVisibility();
        ApplyPowerActivityVisibility();

        // Draw and reveal the window at once, from sources that never leave the process (battery,
        // Keep Awake, Lid) plus whatever the last successful vendor read produced for Smart
        // Charge/Standby — or the collapsed first-run default where nothing has been read yet. The
        // window must never wait on the vendor RPC below to appear; BeginVendorRead updates the same
        // badges in place, resizing rather than hiding and re-showing, once its answer lands.
        RefreshBatteryInfo();
        ApplyKeepAwakeBadge();
        ApplyLidBadge();
        ApplyCameraControls();
        ApplyStatusBadges(_cachedChargeState, _cachedStandbySupported, _cachedStandbyOn);
        PlaceWindow();
        AppWindow.Show();
        Activate();

        BeginVendorRead();
    }

    private void PlaceWindow()
    {
        // AppWindow works in physical pixels; the XAML content is in DIPs.
        RootGrid.Measure(new Size(WindowWidth, double.PositiveInfinity));
        int logicalHeight = Math.Clamp((int)Math.Ceiling(RootGrid.DesiredSize.Height), 200, 900);

        var (work, s) = MonitorMetrics.ForCursor();
        int w      = (int)Math.Ceiling(WindowWidth   * s);
        int h      = (int)Math.Ceiling(logicalHeight * s);
        int margin = (int)Math.Ceiling(EdgeMargin    * s);

        // One call: a resize before the move would grow the window below the work area for a frame.
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(
            work.Right  - w - margin,
            work.Bottom - h - margin,
            w, h));
    }

    /// <summary>Hides the window so a re-show is cheap; <see cref="_idleCloseTimer"/> reclaims it eventually.</summary>
    public void HideWindow()
    {
        _refreshTimer.Stop();
        _hiddenAtUtc = DateTime.UtcNow;
        // Restart, so each hide gets a full idle period measured from itself.
        _idleCloseTimer.Stop();
        _idleCloseTimer.Start();
        AppWindow.Hide();
    }

    /// <summary>Escape dismisses as clicking away does — a hide, not a close, so the tray's next
    /// click re-shows the same window and the idle timer still reclaims it.</summary>
    private void OnEscapeInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        HideWindow();
    }

    private void ConfigureWindowChrome()
    {
        WindowChrome.ApplyPopup(this, resizable: false, alwaysOnTop: true);
        // Sets the taskbar/Alt-Tab icon; title-bar colouring is a no-op on this frameless popup.
        ChargeKeeper.Helpers.AppTitleBar.Apply(this);
    }

    private void OnActivated(object sender, WindowActivatedEventArgs e)
    {
        if (e.WindowActivationState == WindowActivationState.Deactivated)
        {
            if (WindowChrome.DismissalHeld) return;
            // Auto-dismiss when the user clicks away — popup widget behaviour.
            HideWindow();
        }
        else
        {
            _refreshTimer.Start();
        }
    }

    private void Refresh()
    {
        ApplyGraphVisibility();

        // Battery info uses WinRT APIs that must stay on the UI thread.
        RefreshBatteryInfo();

        // In-process state only, and the remaining-time line needs this tick to count down.
        ApplyKeepAwakeBadge();
        ApplyCameraControls();

        // Settings plus a cached capability — no vendor RPC, so it belongs on this thread too.
        ApplyLidBadge();

        ApplyPowerActivityBadge();

        BeginVendorRead();
    }

    private void OnAwakeHoldsUpdated() => RunOnUi(ApplyPowerActivityBadge);

    /// <summary>
    /// The two readings Windows keeps about staying awake and waking up. Both are stated as
    /// unavailable when they cannot be read: an empty list would read as "nothing is holding the
    /// machine awake", which a failed read is no evidence of.
    /// </summary>
    private void ApplyPowerActivityBadge()
    {
        // Hidden: no event-log query and no text to feed.
        if (!ApplyPowerActivityVisibility()) return;

        var (holds, at) = AwakeHoldWatch.Current;

        AwakeHoldsText.Text =
            at is null    ? "Awake holds: not read yet"
            : holds is null ? "Awake holds: could not be read"
                            : DescribeHolds(holds, at.Value);

        // Read here rather than kept: a wake is rare, and the event log answers in milliseconds.
        LastWakeText.Text = WakeSourceReader.LastWake() is { } wake
            ? $"Last wake: {WakeSourceReader.Describe(wake)}, {wake.At.ToLocalTime():yyyy-MM-dd HH:mm}"
            : "Last wake: none recorded";
    }

    /// <summary>Collapsed, the section takes no space. Returns whether it is shown.</summary>
    private bool ApplyPowerActivityVisibility()
    {
        bool shown = SettingsService.Current.ShowPowerActivityInDashboard;
        PowerActivityBadge.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        return shown;
    }

    private static string DescribeHolds(IReadOnlyList<PowerRequestEntry> holds, DateTimeOffset at)
    {
        var awake = holds.Where(AwakeHoldPolicy.HoldsTheMachineAwake).ToList();
        string when = $" (read {at.ToLocalTime():HH:mm})";
        if (awake.Count == 0) return $"Awake holds: none{when}";

        // This application's own holds are named as its own: it takes them for Keep Awake and for a
        // lid-close wait, and listing them as a stranger's is what would send somebody hunting.
        var named = awake.Select(h => h.IsThisApplication
                                          ? $"ChargeKeeper ({h.Category.ToLowerInvariant()})"
                                          : $"{h.ShortHolder} ({h.Category.ToLowerInvariant()})");
        return $"Awake holds{when}: {string.Join(", ", named)}";
    }

    /// <summary>
    /// Reads the charge-threshold and standby state off-thread — both cross into vendor RPC — then
    /// applies the result on the UI thread and remembers it in <see cref="_cachedChargeState"/> and
    /// its neighbours for the next open. A failed read leaves the badges exactly as they already
    /// are: there is nothing new to show, and applying nulls would blank out a state that was
    /// showing correctly a moment ago — the window is always already visible by the time this runs
    /// (see ShowNearTray), never waiting on this call to appear in the first place.
    /// </summary>
    private void BeginVendorRead()
    {
        Task.Run(() =>
        {
            ChargeThresholdState? chargeState;
            bool standbySupported;
            bool standbyOn;
            try
            {
                chargeState      = ChargeThresholdService.Read();
                standbySupported = StandbyService.IsSupported;
                standbyOn        = StandbyService.IsRunning();
            }
            catch (Exception ex)
            {
                AppLog.Error("DashboardWindow.BeginVendorRead", ex);
                return;
            }

            _cachedChargeState      = chargeState;
            _cachedStandbySupported = standbySupported;
            _cachedStandbyOn        = standbyOn;
            RunOnUi(() => ApplyStatusBadges(chargeState, standbySupported, standbyOn));
        });
    }

    /// <summary>
    /// Shows either the graph or the single button that opens the pop-out in its place, from the
    /// Appearance setting. Both sit in the same Auto row, so the badges below keep their spacing
    /// either way.
    /// </summary>
    private void ApplyGraphVisibility()
    {
        bool hidden = !SettingsService.Current.ShowGraphInDashboard;
        var graph = hidden ? _historyGraph : EnsureHistoryGraph();
        if (graph is not null) graph.Visibility = hidden ? Visibility.Collapsed : Visibility.Visible;
        ShowGraphButton.Visibility = hidden ? Visibility.Visible : Visibility.Collapsed;
    }

    // Null until the graph is first shown; see EnsureHistoryGraph.
    private BatteryHistoryGraphControl? _historyGraph;

    /// <summary>Builds the history graph into row 2 the first time it is shown. A control declared in
    /// markup is built with the window, and drawn and shown before the setting is applied.</summary>
    private BatteryHistoryGraphControl EnsureHistoryGraph()
    {
        if (_historyGraph is not null) return _historyGraph;

        var graph = new BatteryHistoryGraphControl
        {
            Margin = new Thickness(0, 0, 0, 8),
            // Pins the canvas so this popup's measured size is fixed.
            PlotAreaHeight = new GridLength(126),
            // No room for these at this width without crowding the plot; the pop-out keeps them on.
            ShowGapMarkers    = false,
            ShowStressHeatmap = false,
            ShowCrosshair     = false,
        };
        Grid.SetRow(graph, 2);
        // The graph control has no reference to App/window-management — it only signals intent.
        graph.ExpandRequested += (_, _) => OpenHistoryWindow();
        RootGrid.Children.Add(graph);
        return _historyGraph = graph;
    }

    /// <summary>The one way this window opens the pop-out, from the graph's expand request and from
    /// the stand-in button alike.</summary>
    private void OpenHistoryWindow() => _app.ShowHistoryWindow();

    private void OnShowGraphButton(object sender, RoutedEventArgs e) => OpenHistoryWindow();

    private void RefreshBatteryInfo()
    {
        try
        {
            var report = Battery.AggregateBattery.GetReport();

            int? pct = null;
            if (report.FullChargeCapacityInMilliwattHours is > 0 and { } full &&
                report.RemainingCapacityInMilliwattHours  is { } remaining)
            {
                pct = Math.Clamp((int)Math.Round(100.0 * remaining / full), 0, 100);
            }

            BatteryPercentText.Text = pct.HasValue ? $"{pct}%" : "--";

            // The same derivations the tray icon path uses, so the two cannot disagree on colour.
            var  state = PowerStates.From(report.Status);
            bool onAC  = BatteryStatsFormatter.IsOnAC(report.Status);
            _onAC      = onAC;
            UpdateGaugeArc(pct ?? 0, state);

            // Wattage is pop-out only: "AC Power (60W charger) · +45 W" overflows the 340px card.
            PowerSourceText.Text = BatteryStatsFormatter.FormatPowerSource(
                onAC, report.ChargeRateInMilliwatts ?? 0, adapterWattage: null);

            SetStatusGlyph(report.Status);

            // No caption here (the pop-out graph window still has one); the value alone carries the
            // direction, so it is never ambiguous which way "remaining" runs.
            // While the charge rate is measured the full charge has not started, so no time to full.
            string? timeRemaining = TravelOverrideService.Schedule is { Testing: true }
                ? "Measuring charge speed"
                : BatteryStatsFormatter.FormatTimeRemaining(
                    report.ChargeRateInMilliwatts, report.RemainingCapacityInMilliwattHours, report.FullChargeCapacityInMilliwattHours);
            // No estimate (e.g. on AC, held at the charge limit): hide the line rather than showing
            // a placeholder dash next to a live rate reading below it.
            TimeRemainingText.Text       = timeRemaining ?? "";
            TimeRemainingText.Visibility = timeRemaining is null ? Visibility.Collapsed : Visibility.Visible;

            // From recorded history, not this report's instantaneous mW: a single reading is noisy
            // at the resolution SoC is stored at, so this extrapolates from a real elapsed span.
            ChargeRateText.Text = BatteryStatsFormatter.FormatChargeRate(BatteryHistoryService.CurrentRatePercentPerHour());

            // Drawing a hidden graph costs a full render per tick and shows nothing.
            if (_historyGraph is { Visibility: Visibility.Visible } graph) graph.Render();
        }
        catch
        {
            BatteryPercentText.Text = "--";
            StatusGlyph.Text        = "!";
            StatusGlyph.Foreground  = AppColors.StatusUnknownBrush;
        }
    }

    /// <summary>Gauge-centre glyph and colour for the battery state; the tooltip carries the full word.</summary>
    private void SetStatusGlyph(BatteryStatus status)
    {
        (string glyph, var brush, string tip) = status switch
        {
            BatteryStatus.Charging    => (PowerFlows.GlyphIn,   AppColors.StatusChargingBrush,    "Charging"),
            BatteryStatus.Discharging => (PowerFlows.GlyphOut,  AppColors.StatusDischargingBrush, "Discharging"),
            BatteryStatus.Idle        => (PowerFlows.GlyphRest, AppColors.StatusIdleBrush,        "Plugged in, not charging"),
            BatteryStatus.NotPresent  => ("—", AppColors.StatusUnknownBrush,     "No battery"),
            _                         => ("—", AppColors.StatusUnknownBrush,     ""),
        };
        StatusGlyph.Text       = glyph;
        StatusGlyph.Foreground = brush;
        ToolTipService.SetToolTip(StatusGlyph, tip);
    }

    /// <summary>
    /// Called on the UI thread after the background read. Guards the whole apply, since every switch
    /// write raises <c>Toggled</c>; try/finally so a throw part-way cannot latch the guard.
    /// </summary>
    private void ApplyStatusBadges(ChargeThresholdState? chargeState, bool standbySupported, bool standbyOn)
    {
        _updatingBadges = true;
        try { WriteStatusBadges(chargeState, standbySupported, standbyOn); }
        finally { _updatingBadges = false; }
    }

    private void WriteStatusBadges(ChargeThresholdState? liveState, bool standbySupported, bool standbyOn)
    {
        var display     = ChargeThresholdView.ForDisplay(liveState);
        var chargeState = display.Shown;

        // The same classifier the Settings page uses, so the two cannot drift. Hidden means no vendor
        // answered; Capable:false with a readable state keeps the badge and disables the switch.
        var surface = ThresholdCapabilityPolicy.Classify(chargeState, ChargeThresholdService.SupportsNumericThresholds);
        bool chargeVisible = surface != SmartChargeSurface.Hidden;
        SmartChargeBadge.Visibility = chargeVisible ? Visibility.Visible : Visibility.Collapsed;

        if (chargeVisible)
        {
            SetFeatureBadge(SmartChargeBadge, SmartChargeToggle, chargeState!.Enabled);
            SmartChargeToggle.IsEnabled = chargeState.Capable;
            // A lift in force is said here rather than left as a bare "Off": the cap really is off
            // at the firmware, and without this the one charge it was asked for reads as permanent.
            var timed = TravelOverrideService.Schedule;
            SmartChargeDetailText.Text = (TravelOverrideService.IsActive || timed is not null) && chargeState.Capable
                ? TravelOverridePolicy.Describe(TravelOverrideService.ChargeStarted, timed)
                : (chargeState.Capable, chargeState.Enabled) switch
            {
                // Read-only BIOS setting: readable, but every write is refused.
                (false, _) => "Not supported",
                (true, true) when chargeState.HasStartThreshold
                    => $"{PresetLabel(chargeState)} · {chargeState.Start}% → {chargeState.Stop}%",
                // A mode-based vendor reports no start threshold, so a preset label means nothing here.
                (true, true) when chargeState.Stop > 0 => $"On — capped at about {chargeState.Stop} %",
                (true, true)  => "On — reading thresholds…",
                (true, false) => "Off — charges to 100%"
            };
        }

        // Each tick is decided independently: HP has no charge-start threshold and reports Start as 0,
        // so a shared condition would hide the stop tick — the one figure it does have.
        if (chargeState is { Capable: true, Enabled: true, Start: > 0 })
        {
            double startAngle = GaugeStartAngle + GaugeSweep * chargeState.Start / 100.0;
            GaugeStartTick.Data       = BuildTickGeometry(GaugeCx, GaugeCy, startAngle);
            GaugeStartTick.Visibility = Visibility.Visible;
        }
        else
        {
            GaugeStartTick.Visibility = Visibility.Collapsed;
        }

        if (chargeState is { Capable: true, Enabled: true, Stop: > 0 })
        {
            double stopAngle = GaugeStartAngle + GaugeSweep * chargeState.Stop / 100.0;
            GaugeStopTick.Data       = BuildTickGeometry(GaugeCx, GaugeCy, stopAngle);
            GaugeStopTick.Visibility = Visibility.Visible;
        }
        else
        {
            GaugeStopTick.Visibility = Visibility.Collapsed;
        }

        // Sync to the device only when the user isn't mid-edit, and only offer the picker where the
        // vendor takes arbitrary percentages — HP's coarse BIOS modes would ignore a dragged value.
        bool limitActive = display.OffersThresholdEdit;
        bool showSliders = limitActive && ChargeThresholdService.SupportsNumericThresholds;

        if (showSliders && !_thresholdEditPending && chargeState!.Start > 0 && chargeState.Stop > 0)
        {
            WithSlidersSuppressed(() =>
            {
                ThresholdRange.RangeStart = chargeState.Start;
                ThresholdRange.RangeEnd   = chargeState.Stop;
                StartValueText.Text = $"{chargeState.Start}%";
                StopValueText.Text  = $"{chargeState.Stop}%";
            });
        }
        ThresholdSliders.Visibility = showSliders ? Visibility.Visible : Visibility.Collapsed;

        if (limitActive && !ChargeThresholdService.SupportsNumericThresholds)
        {
            // Windows keeps reporting 100 % because HP lowers the reported full-charge capacity rather
            // than stopping the charge early — the note has to explain that, not just the number.
            ThresholdFixedNote.Text =
                $"Capped at about {chargeState!.Stop} % of design capacity. Windows still shows "
                + "100 %. The limit is fixed; changes apply after a restart.";
            ThresholdFixedNote.Visibility = Visibility.Visible;
        }
        else
        {
            ThresholdFixedNote.Visibility = Visibility.Collapsed;
        }

        // Presets are start/stop percentages, so they need the same numeric surface the Settings
        // page gates on, and a vendor that refuses writes gets no activation button at all.
        bool showPresets = surface == SmartChargeSurface.Numeric && chargeState is { Capable: true };
        if (showPresets)
        {
            var presets = SettingsService.Current.Presets;
            BuildPresetButtons(presets);

            // Nothing is highlighted while the thresholds are no preset's or Smart Charge is off;
            // under a lift the parked pair decides.
            MarkActivePreset(ActivePresetPolicy.Match(presets, chargeState)?.Id);
        }
        PresetButtonPanel.Visibility = showPresets ? Visibility.Visible : Visibility.Collapsed;

        // Shown whenever Smart Charge is capable, so it stays available to cancel while active.
        if (chargeState is { Capable: true })
        {
            TravelOverrideButton.Visibility = Visibility.Visible;
            TravelOverrideButton.Content = TravelOverrideService.ActionLabel;
        }
        else
        {
            TravelOverrideButton.Visibility = Visibility.Collapsed;
        }

        // A vendor with no standby scheduling hides the control rather than offering a dead switch.
        SmartStandbyBadge.Visibility = standbySupported ? Visibility.Visible : Visibility.Collapsed;
        if (standbySupported)
        {
            SetFeatureBadge(SmartStandbyBadge, SmartStandbyToggle, standbyOn);
            // Smart Standby works through Modern Standby and has nothing to do without it.
            bool noModernStandby = StandbyCapability.Read() is { ModernStandby: false };
            SmartStandbyToggle.IsEnabled = !noModernStandby;
            SmartStandbyDetailText.Text  = noModernStandby ? "No effect while Modern Standby is off"
                : standbyOn ? "On — hibernates by learned hours"
                : "Off — hibernates by the Windows settings";
        }

        if (chargeVisible)    ApplySmartChargeCollapse();
        if (standbySupported) ApplySmartStandbyCollapse();

        // Last: measuring earlier would size the window to a row that is about to disappear.
        // ShowNearTray places and reveals the window itself before the first vendor read ever
        // starts; every call that reaches here afterwards only resizes the already-visible window
        // in place — it never hides or re-shows it.
        if (AppWindow.IsVisible) PlaceWindow();
    }

    /// <summary>Which preset the device's current thresholds are, or "Custom" when none matches.</summary>
    private static string PresetLabel(ChargeThresholdState state) =>
        SettingsService.Read(s => ActivePresetPolicy.Match(s.Presets, state))?.Name ?? "Custom";

    /// <summary>(Re)builds the preset buttons. Returns untouched when the set hasn't changed, so the
    /// 5 s reconcile only repaints the highlight.</summary>
    private void BuildPresetButtons(IReadOnlyList<ThresholdPreset> presets)
    {
        var wanted = presets.Select(p => p.Id + ThresholdPreset.FormatLabel(p.Name, p.Start, p.Stop)).ToList();
        if (wanted.SequenceEqual(_presetButtonLabels)) return;

        _presetButtonLabels = wanted;
        _presetGridShape    = default;
        PresetButtonPanel.Children.Clear();
        PresetButtonPanel.ColumnSpacing = PresetButtonLayout.Spacing;
        PresetButtonPanel.RowSpacing    = PresetButtonLayout.Spacing;

        // The preset in use is marked the way a selected Lid delay chip is (#207): a ToggleButton in
        // the Checked state, on the same TimeScaleButtonStyle chrome, rather than a plain Button
        // disabled to fake a highlight. Set before the buttons are parented, so their templates
        // resolve the resources.
        ApplyCheckedChipResources(PresetButtonPanel);

        foreach (var preset in presets)
        {
            var button = new ToggleButton
            {
                Tag                 = preset.Id,
                Style               = QuickButtonStyle,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment   = VerticalAlignment.Stretch,
                Content = new TextBlock { Text = preset.Name, TextTrimming = TextTrimming.CharacterEllipsis },
            };
            ToolTipService.SetToolTip(button, ThresholdPreset.FormatLabel(preset.Name, preset.Start, preset.Stop));
            button.Click += OnPresetButtonClick;
            PresetButtonPanel.Children.Add(button);
        }

        LayoutPresetButtons();
    }

    /// <summary>
    /// Places the buttons in equal-width columns spanning the whole panel, so every row — the last
    /// one included — ends flush with the travel-override button beneath. A last row holding fewer
    /// buttons than there are columns spreads them over the spare columns rather than leaving a gap.
    /// </summary>
    private void LayoutPresetButtons()
    {
        var buttons = PresetButtonPanel.Children.OfType<ToggleButton>().ToList();
        if (buttons.Count == 0) return;

        // ActualWidth is 0 until the first arrange, and the buttons are built before it; the fallback
        // is the same width the travel-override button gets, so the initial pass is already right.
        double available = PresetButtonPanel.ActualWidth > 0 ? PresetButtonPanel.ActualWidth : PresetPanelWidth;
        var shape = PresetButtonLayout.Choose(buttons.Count, available);
        if (shape == _presetGridShape) return;
        _presetGridShape = shape;

        PresetButtonPanel.ColumnDefinitions.Clear();
        PresetButtonPanel.RowDefinitions.Clear();
        for (int c = 0; c < shape.Columns; c++)
            PresetButtonPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int r = 0; r < shape.Rows; r++)
            PresetButtonPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        int index = 0;
        for (int row = 0; row < shape.Rows; row++)
        {
            int inRow    = Math.Min(shape.Columns, buttons.Count - index);
            int baseSpan = shape.Columns / inRow;
            int extra    = shape.Columns % inRow;
            int column   = 0;
            for (int k = 0; k < inRow; k++, index++)
            {
                int span = baseSpan + (k < extra ? 1 : 0);
                Grid.SetRow(buttons[index], row);
                Grid.SetColumn(buttons[index], column);
                Grid.SetColumnSpan(buttons[index], span);
                column += span;
            }
        }
    }

    /// <summary>Applies a preset through the shared composition the tray and MQTT paths use, so every
    /// surface reflects it. Off the UI thread — the vendor write blocks.</summary>
    private void OnPresetButtonClick(object sender, RoutedEventArgs e)
    {
        // ButtonBase, not Button: the preset chip is a ToggleButton since #207, and Click is what
        // both share.
        if (sender is not ButtonBase { Tag: string id }) return;

        // A bare ToggleButton checks itself before Click is even raised, which would leave two
        // chips reading Checked until the vendor write below completes and Refresh reads the real
        // state back. Marking the pick synchronously here, the same way Refresh's own pass does,
        // closes that window; a refused write still corrects itself once Refresh runs.
        MarkActivePreset(id);

        Task.Run(() =>
        {
            var outcome = PresetActivation.DeviceRefused;
            try { outcome = ChargeControlService.ApplyPreset(id, ActionCause.Dashboard("preset buttons")); }
            catch (Exception ex) { AppLog.Error("DashboardWindow.OnPresetButtonClick", ex); }

            RunOnUi(() =>
            {
                Refresh();
                if (outcome != PresetActivation.Applied) SmartChargeDetailText.Text = PresetActivations.Describe(outcome);
            });
        });
    }

    /// <summary>Marks which preset chip is in use, on the same TimeScaleButtonStyle chrome the Lid
    /// delay chips use (#207): the checked one takes the shared Checked-brush resources set in
    /// <see cref="BuildPresetButtons"/>, and stops accepting clicks so it cannot re-apply itself.</summary>
    private void MarkActivePreset(string? activeId)
    {
        foreach (var button in PresetButtonPanel.Children.OfType<ToggleButton>())
        {
            bool isActive = (string?)button.Tag == activeId;
            button.IsChecked        = isActive;
            button.IsHitTestVisible = !isActive;
            // Weight as well as colour: the filled chip must not be the only thing separating the
            // preset in use from the rest.
            button.FontWeight = isActive
                ? Microsoft.UI.Text.FontWeights.SemiBold
                : Microsoft.UI.Text.FontWeights.Normal;
        }
    }

    /// <summary>
    /// The chip vocabulary's own Checked look — steel-blue tint, steel-blue text — shared by every
    /// chip row in the popup (Smart Charge presets, Lid delay, Keep Awake) so a selected chip reads
    /// the same wherever it appears. Set before a row's chips are parented, so their
    /// TimeScaleButtonStyle templates resolve these resources instead of the theme default.
    /// </summary>
    private static void ApplyCheckedChipResources(Panel panel)
    {
        foreach (string state in new[] { "", "PointerOver", "Pressed" })
        {
            panel.Resources[$"ToggleButtonBackgroundChecked{state}"] = AppColors.TimeScaleSelectedBrush;
            panel.Resources[$"ToggleButtonForegroundChecked{state}"] = AppColors.StatusChargingBrush;
        }
    }

    /// <summary>
    /// Shrinks and dims a preset-chip row while its badge's own switch is off, and restores it to
    /// full strength while the switch is on. Runs on every write, independent of whether the chip
    /// set itself was rebuilt: only the size, padding and colours are ToggleButton properties that
    /// persist once a chip exists, so a switch flip with no preset change would otherwise leave a
    /// stale look. Never runs while a chip in the row is Checked — <see cref="LidDashboardPolicy"/>
    /// and the Keep Awake session both leave every chip unchecked while their own switch is off, so
    /// there is no active-preset highlight to conflict with the dimmed look.
    /// </summary>
    private static void ApplyChipRowDimming(Panel panel, bool dimmed)
    {
        foreach (var chip in panel.Children.OfType<ToggleButton>())
        {
            if (dimmed)
            {
                chip.FontSize        = ChipDimmedFontSize;
                chip.Padding         = ChipDimmedPadding;
                chip.Foreground      = AppColors.ChipMutedForegroundBrush;
                chip.Background      = AppColors.BadgeInactiveBrush;   // transparent
                chip.BorderBrush     = AppColors.BadgeBorderBrush;
                chip.BorderThickness = BadgeBorder;
            }
            else
            {
                // Every metric and brush clears rather than being written back, so the on state is
                // whatever the shared style says and cannot drift from it.
                chip.ClearValue(Control.FontSizeProperty);
                chip.ClearValue(Control.PaddingProperty);
                chip.ClearValue(Control.ForegroundProperty);
                chip.ClearValue(Control.BackgroundProperty);
                chip.ClearValue(Control.BorderBrushProperty);
                chip.ClearValue(Control.BorderThicknessProperty);
            }
        }
    }

    // Segoe Fluent Icons: chevron pointing down (collapsed, tap to expand) and up (expanded, tap to
    // collapse back).
    private const string ChevronDownGlyph = "\uE70D";
    private const string ChevronUpGlyph   = "\uE70E";

    /// <summary>
    /// Applies "One line until it matters" to one badge: the dense collapsed row while the badge's
    /// own switch is off, the setting is on, and it hasn't been expanded in place; the regular
    /// header and content otherwise. The switch itself is never touched by this — it sits in its own
    /// grid column throughout. <paramref name="extraContent"/> is whatever the badge shows beyond
    /// its header (chip rows, Smart Charge's threshold controls) — forced collapsed together with
    /// the header, left exactly as the caller already set it otherwise, since that is governed by
    /// each badge's own on/off logic and is not this method's business to decide.
    ///
    /// This hides and never shows: every caller must therefore write its own extra content visible
    /// on each pass, or that content stays collapsed for the life of the window once the setting has
    /// put the badge into the dense row even once — including after the setting is turned back off.
    /// </summary>
    private static void ApplyOneLineCollapse(Border badge, ToggleSwitch toggle, bool expanded, bool oneLineSetting,
        StackPanel expandedHeader, StackPanel collapsedHeader, Border chevronHost, FontIcon chevronGlyph,
        params UIElement[] extraContent)
    {
        bool on        = toggle.IsOn;
        bool eligible  = oneLineSetting && !on;
        bool collapsed = eligible && !expanded;

        badge.Padding             = collapsed ? OneLineBadgePadding : BadgePadding;
        badge.BorderThickness      = collapsed || on ? NoBorder : BadgeBorder;
        toggle.Margin              = collapsed ? OneLineToggleMargin : default;

        expandedHeader.Visibility  = collapsed ? Visibility.Collapsed : Visibility.Visible;
        collapsedHeader.Visibility = collapsed ? Visibility.Visible   : Visibility.Collapsed;
        chevronHost.Visibility     = eligible  ? Visibility.Visible   : Visibility.Collapsed;
        chevronGlyph.Glyph         = expanded  ? ChevronUpGlyph       : ChevronDownGlyph;

        if (collapsed)
            foreach (var content in extraContent)
                content.Visibility = Visibility.Collapsed;
    }

    // A row tap runs its badge's whole pass rather than the collapse alone: the collapse never shows
    // what it hid, so an expanded row would stay without its chips until the next refresh.
    // Smart Charge's pass draws from the last vendor read and makes no new one.
    private void OnSmartChargeCollapsedRowTapped(object sender, TappedRoutedEventArgs e)
    {
        _smartChargeExpanded = !_smartChargeExpanded;
        ApplyStatusBadges(_cachedChargeState, _cachedStandbySupported, _cachedStandbyOn);
    }

    private void ApplySmartChargeCollapse() => ApplyOneLineCollapse(
        SmartChargeBadge, SmartChargeToggle, _smartChargeExpanded, SettingsService.Current.OneLineUntilItMatters,
        SmartChargeExpandedHeader, SmartChargeCollapsedHeader, SmartChargeChevronHost, SmartChargeChevronGlyph,
        ThresholdSliders, ThresholdFixedNote, PresetButtonPanel, TravelOverrideButton);

    private void OnSmartStandbyCollapsedRowTapped(object sender, TappedRoutedEventArgs e)
    {
        _smartStandbyExpanded = !_smartStandbyExpanded;
        ApplySmartStandbyCollapse();
    }

    private void ApplySmartStandbyCollapse() => ApplyOneLineCollapse(
        SmartStandbyBadge, SmartStandbyToggle, _smartStandbyExpanded, SettingsService.Current.OneLineUntilItMatters,
        SmartStandbyExpandedHeader, SmartStandbyCollapsedHeader, SmartStandbyChevronHost, SmartStandbyChevronGlyph);

    private void OnLidDelayCollapsedRowTapped(object sender, TappedRoutedEventArgs e)
    {
        _lidDelayExpanded = !_lidDelayExpanded;
        ApplyLidBadge();
    }

    private void ApplyLidDelayCollapse() => ApplyOneLineCollapse(
        LidDelayBadge, LidDelayToggle, _lidDelayExpanded, SettingsService.Current.OneLineUntilItMatters,
        LidDelayExpandedHeader, LidDelayCollapsedHeader, LidDelayChevronHost, LidDelayChevronGlyph,
        LidPresetGroups);

    private void OnKeepAwakeCollapsedRowTapped(object sender, TappedRoutedEventArgs e)
    {
        _keepAwakeExpanded = !_keepAwakeExpanded;
        ApplyKeepAwakeBadge();
    }

    private void ApplyKeepAwakeCollapse() => ApplyOneLineCollapse(
        KeepAwakeBadge, KeepAwakeToggle, _keepAwakeExpanded, SettingsService.Current.OneLineUntilItMatters,
        KeepAwakeExpandedHeader, KeepAwakeCollapsedHeader, KeepAwakeChevronHost, KeepAwakeChevronGlyph,
        KeepAwakePresetPanel);

    /// <summary>Applies the badge colour and syncs its switch; the caller must hold <see cref="_updatingBadges"/>.</summary>
    /// <param name="activeBrush">Overrides the active fill, for a state that is on but costing
    /// something. Ignored when <paramref name="on"/> is false.</param>
    private static void SetFeatureBadge(Border badge, ToggleSwitch toggle, bool on, Brush? activeBrush = null)
    {
        badge.Background = on ? activeBrush ?? AppColors.BadgeActiveBrush : AppColors.BadgeInactiveBrush;
        // An active or costly badge keeps its tinted fill and no outline — pixel-identical to
        // before BadgeInactiveBrush went transparent. An off badge has no fill any more, so it takes
        // a hairline border instead, to stay legible against the Mica backdrop.
        badge.BorderBrush     = on ? null : AppColors.BadgeBorderBrush;
        badge.BorderThickness = on ? DashboardWindow.NoBorder : DashboardWindow.BadgeBorder;
        toggle.IsOn           = on;
    }

    /// <summary>
    /// Smart Charge on/off. Routes through the shared <see cref="ChargeControlService"/>, which fires
    /// StateChanged and so refreshes this window; only the throw path needs its own reconcile.
    /// </summary>
    private void OnSmartChargeToggled(object sender, RoutedEventArgs e)
    {
        if (_updatingBadges) return;   // our own device sync, not a user action

        bool on = SmartChargeToggle.IsOn;
        Task.Run(() =>
        {
            try { ChargeControlService.SetSmartChargeEnabled(on, ActionCause.Dashboard("Smart Charge toggle")); }
            catch (Exception ex)
            {
                AppLog.Error("DashboardWindow.OnSmartChargeToggled", ex);
                RunOnUi(Refresh);   // StateChanged never fired — put the switch back where the device is
            }
        });
    }

    /// <summary>
    /// Smart Standby on/off. There is no StateChanged for standby, so the trailing
    /// <see cref="Refresh"/> is what puts the switch back if the service control refused.
    /// </summary>
    private void OnSmartStandbyToggled(object sender, RoutedEventArgs e)
    {
        if (_updatingBadges) return;

        bool on = SmartStandbyToggle.IsOn;
        Task.Run(() =>
        {
            // The service records the outcome itself, refusal included, so nothing is written here.
            try { StandbyService.SetEnabled(on, ActionCause.Dashboard("Smart Standby toggle")); }
            catch (Exception ex) { AppLog.Error("DashboardWindow.OnSmartStandbyToggled", ex); }
            finally { RunOnUi(Refresh); }
        });
    }

    /// <summary>
    /// The screen-hold phrase inside the detail line, shown only while a session runs. Marks its tap
    /// handled on principle — nothing above it reacts to a tap any more (#206) — so a future handler
    /// added to the row cannot fire from a tap meant for this pill alone.
    /// </summary>
    private void OnKeepAwakeScreenPhraseTapped(object sender, TappedRoutedEventArgs e)
    {
        e.Handled = true;
        if (_updatingBadges) return;

        bool screenHeld = !SettingsService.Current.KeepAwakeDisplayOn;
        // The same setting the Settings card and the MQTT switch write. KeepAwakeService re-posts the
        // OS hold off ChangeCommitted, so a running session changes now, not on the next activation.
        SettingsService.Update(s => s.KeepAwakeDisplayOn = screenHeld);
        // Redraw at once rather than waiting for the marshalled StateChanged; the pass is idempotent.
        ApplyKeepAwakeBadge();
    }

    /// <summary>
    /// The pill's hover state. A Border carries no visual states of its own, so the outline is
    /// lifted to the phrase's own colour by hand. Reading the brush back off the phrase keeps the
    /// hover correct in both the normal and the costly tint without a second copy of that choice.
    /// </summary>
    private void OnKeepAwakeScreenPhrasePointerEntered(object sender, PointerRoutedEventArgs e) =>
        KeepAwakeScreenPhraseHost.BorderBrush = KeepAwakeScreenPhrase.Foreground;

    private void OnKeepAwakeScreenPhrasePointerExited(object sender, PointerRoutedEventArgs e) =>
        KeepAwakeScreenPhraseHost.BorderBrush = AppColors.BadgeBorderBrush;

    /// <summary>Reconciles the whole Keep Awake badge, guarded like <see cref="ApplyStatusBadges"/> and for the same reason.</summary>
    private void ApplyKeepAwakeBadge()
    {
        _updatingBadges = true;
        try { WriteKeepAwakeBadge(); }
        finally { _updatingBadges = false; }
    }

    private void WriteKeepAwakeBadge()
    {
        var session = KeepAwakeService.Current;
        // Remember what is running, wherever it started, so the switch can resume it after an off.
        if (session is not null) _lastKeepAwake = session.Request;

        bool screenHeld = SettingsService.Current.KeepAwakeDisplayOn;
        // The screen hold is never refused on battery, only made visible — including a session with
        // no clock expiry, which is the case it matters most for.
        bool costly = session is not null && screenHeld && !_onAC;

        SetFeatureBadge(KeepAwakeBadge, KeepAwakeToggle, session is not null,
                        costly ? AppColors.BadgeCostlyBrush : null);

        if (session is null)
        {
            KeepAwakeDetailRun.Text              = "Off — normal sleep settings";
            KeepAwakeDetailTailRun.Text          = "";
            KeepAwakeScreenPhraseHost.Visibility = Visibility.Collapsed;
        }
        else
        {
            KeepAwakeDetailRun.Text              = $"On — {KeepAwakePolicy.DescribeRemaining(DateTimeOffset.Now, session)} ·";
            KeepAwakeScreenPhrase.Text           = screenHeld ? "screen stays on" : "screen sleeps";
            KeepAwakeScreenPhrase.Foreground     =
                costly ? AppColors.StatusDischargingBrush : AppColors.AccentBrush;
            // The same tint the badge itself would carry for this state, so the phrase reads as the
            // chip/badge idiom rather than an underlined link. A non-null Background is also what
            // makes the Border hit-testable at all — see the comment on KeepAwakeScreenPhraseHost.
            KeepAwakeScreenPhraseHost.Background =
                costly ? AppColors.BadgeCostlyBrush : AppColors.BadgeActiveBrush;
            // The hairline every other chip carries at rest, so the pill reads as something to
            // press rather than as a label.
            KeepAwakeScreenPhraseHost.BorderBrush = AppColors.BadgeBorderBrush;
            KeepAwakeScreenPhraseHost.Visibility = Visibility.Visible;
            KeepAwakeDetailTailRun.Text          = costly ? ", on battery" : "";
        }

        BuildKeepAwakeChips();
        ApplyChipRowDimming(KeepAwakePresetPanel, dimmed: session is null);

        // The chip row's own visibility, written on every pass. ApplyOneLineCollapse below only ever
        // hides what it is given, so a row that does not assert itself here stays hidden for the
        // life of the window once the dense collapsed state has been shown even once.
        KeepAwakePresetPanel.Visibility = Visibility.Visible;

        // KeepAwakeRequest is a record, so this compares the span itself, not where it started.
        foreach (var chip in KeepAwakePresetPanel.Children.OfType<ToggleButton>())
            chip.IsChecked = session is not null && Equals(chip.Tag, session.Request);

        ApplyKeepAwakeCollapse();
    }

    /// <summary>
    /// (Re)builds the chip row: the first four presets in Settings order plus a fixed "Net" — four is
    /// a width limit. Returns untouched when the set hasn't changed.
    /// </summary>
    private void BuildKeepAwakeChips()
    {
        List<KeepAwakeRequest> wanted =
        [
            .. SettingsService.Current.KeepAwakePresets.Take(4),
            new(KeepAwakeKind.UntilNetworkChange, null, null),
        ];
        if (wanted.SequenceEqual(_keepAwakeChips)) return;

        _keepAwakeChips = wanted;
        KeepAwakePresetPanel.Children.Clear();
        ApplyCheckedChipResources(KeepAwakePresetPanel);

        foreach (var request in wanted)
        {
            var chip = new ToggleButton
            {
                Content = KeepAwakePolicy.ShortLabel(request),
                Tag     = request,
                Style   = QuickButtonStyle,
            };
            ToolTipService.SetToolTip(chip, KeepAwakePolicy.ChipTip(request));
            chip.Checked   += OnKeepAwakePresetChecked;
            chip.Unchecked += OnKeepAwakePresetUnchecked;
            KeepAwakePresetPanel.Children.Add(chip);
        }
    }

    /// <summary>Keep Awake on/off. Off→on resumes the last span that ran — the same ladder the tray toggle uses.</summary>
    private void OnKeepAwakeToggled(object sender, RoutedEventArgs e)
    {
        if (_updatingBadges) return;   // our own sync, not a user action

        if (KeepAwakeToggle.IsOn)
            ActivateKeepAwake(_lastKeepAwake ?? KeepAwakePolicy.DefaultRequest(SettingsService.Current.KeepAwakePresets),
                              ActionCause.Dashboard("Keep Awake toggle"));
        else
            KeepAwakeService.Deactivate(ActionCause.Dashboard("Keep Awake toggle"));
    }

    /// <summary><see cref="KeepAwakeService.Activate"/> is start-or-replace, so switching spans needs no cancel first.</summary>
    private void OnKeepAwakePresetChecked(object sender, RoutedEventArgs e)
    {
        if (_updatingBadges) return;
        if (sender is ToggleButton { Tag: KeepAwakeRequest request })
            ActivateKeepAwake(request, ActionCause.Dashboard("keep-awake chips"));
    }

    /// <summary>Clicking the active chip cancels — a ToggleButton unchecking itself is that click.</summary>
    private void OnKeepAwakePresetUnchecked(object sender, RoutedEventArgs e)
    {
        if (_updatingBadges) return;
        KeepAwakeService.Deactivate(ActionCause.Dashboard("keep-awake chips"));
    }

    /// <summary>On the UI thread, unlike the two badges above: the service arms a timer, with no blocking RPC.</summary>
    private void ActivateKeepAwake(KeepAwakeRequest request, ActionCause cause)
    {
        _lastKeepAwake = request;
        try
        {
            // Raises StateChanged, whose handler reconciles the switch, the detail line and the chips.
            KeepAwakeService.Activate(request, cause);
        }
        catch (Exception ex)
        {
            AppLog.Error("DashboardWindow.ActivateKeepAwake", ex);
            ApplyKeepAwakeBadge();   // StateChanged never fired — put the switch and chips back
        }
    }

    /// <summary>Reconciles the whole Lid delay badge, guarded like <see cref="ApplyStatusBadges"/> and for the same reason.</summary>
    private void ApplyLidBadge()
    {
        _updatingBadges = true;
        try { WriteLidBadge(); }
        finally { _updatingBadges = false; }
    }

    private void WriteLidBadge()
    {
        var s = SettingsService.Current;

        // Hidden where there is no lid — except while this app is still holding the override, which
        // has to stay switchable off. LidDashboardPolicy owns that rule.
        bool visible = LidDashboardPolicy.ShouldShow(LidDelayService.IsSupported, s.LidDelayEnabled, s.HasSavedLidAction);
        LidDelayBadge.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (!visible) return;

        SetFeatureBadge(LidDelayBadge, LidDelayToggle, s.LidDelayEnabled);
        LidDelayDetailText.Text = LidDashboardPolicy.Describe(s.LidDelayEnabled, s.LidDelayTimeEnabled,
                                                             s.LidDelayMinutes,
                                                             s.LidDischargeEnabled, s.LidDischargeTargetPercent,
                                                             s.LidDelayLockOnClose);

        var delays = LidDashboardPolicy.DelayChips(s.LidDelayPresets.Select(p => p.Minutes), s.LidDelayMinutes);
        var levels = LidDashboardPolicy.LevelChips(s.LidDischargePresets.Select(t => t.Percent),
                                                   s.LidDischargeTargetPercent);

        BuildLidChips(LidDelayPresetPanel, ref _lidDelayChips, delays,
                      LidDashboardPolicy.ShortLabel,
                      m => $"Sleep {LidDashboardPolicy.ShortLabel(m)} after the lid closes",
                      OnLidDelayChipChecked, OnLidDelayChipUnchecked);
        BuildLidChips(LidLevelPresetPanel, ref _lidLevelChips, levels,
                      LidDashboardPolicy.LevelLabel,
                      p => $"Sleep at {LidDashboardPolicy.LevelLabel(p)} battery",
                      OnLidLevelChipChecked, OnLidLevelChipUnchecked);

        LayoutLidPresetGroups(delays.Count, levels.Count);

        MarkLidChips(LidDelayPresetPanel,
                     LidDashboardPolicy.ActiveChip(s.LidDelayEnabled, s.LidDelayTimeEnabled, s.LidDelayMinutes));
        MarkLidChips(LidLevelPresetPanel,
                     LidDashboardPolicy.ActiveLevelChip(s.LidDelayEnabled, s.LidDischargeEnabled,
                                                        s.LidDischargeTargetPercent));

        ApplyChipRowDimming(LidDelayPresetPanel, dimmed: !s.LidDelayEnabled);
        ApplyChipRowDimming(LidLevelPresetPanel, dimmed: !s.LidDelayEnabled);

        // Asserted on every pass, for the reason given on the keep-awake row above.
        LidPresetGroups.Visibility = Visibility.Visible;

        ApplyLidDelayCollapse();
    }

    private static void MarkLidChips(Panel panel, int? active)
    {
        foreach (var chip in panel.Children.OfType<ToggleButton>())
            chip.IsChecked = active is { } value && Equals(chip.Tag, value);
    }

    /// <summary>
    /// Side by side while the two groups together stay within the popup's width and the preset count
    /// allows it, stacked otherwise. <see cref="LidDashboardPolicy.GroupsSideBySide"/> holds the rule.
    /// </summary>
    private void LayoutLidPresetGroups(int delayCount, int levelCount)
    {
        // ActualWidth is 0 until the first arrange; the fallback is the width a badge's content gets.
        double available = LidPresetGroups.ActualWidth > 0 ? LidPresetGroups.ActualWidth : PresetPanelWidth;
        // A group needs room for one chip plus the gap between the two groups.
        bool sideBySide = LidDashboardPolicy.GroupsSideBySide(delayCount, levelCount, available,
                                                             PresetButtonLayout.MinButtonWidth + LidPresetGroups.ColumnSpacing);
        if (sideBySide == _lidGroupsSideBySide && LidPresetGroups.ColumnDefinitions.Count > 0) return;
        _lidGroupsSideBySide = sideBySide;

        LidPresetGroups.ColumnDefinitions.Clear();
        LidPresetGroups.RowDefinitions.Clear();

        if (sideBySide)
        {
            for (int c = 0; c < 2; c++)
                LidPresetGroups.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            LidPresetGroups.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Place(LidDelayGroup, 0, 0);
            Place(LidLevelGroup, 0, 1);
        }
        else
        {
            LidPresetGroups.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (int r = 0; r < 2; r++)
                LidPresetGroups.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Place(LidDelayGroup, 0, 0);
            Place(LidLevelGroup, 1, 0);
        }

        static void Place(FrameworkElement e, int row, int column)
        {
            Grid.SetRow(e, row);
            Grid.SetColumn(e, column);
        }
    }

    /// <summary>
    /// (Re)builds one chip group into equal-width columns, so a group too wide for one row takes a
    /// second rather than overflowing. Returns untouched when the set hasn't changed.
    /// </summary>
    private void BuildLidChips(Grid panel, ref IReadOnlyList<int> built, IReadOnlyList<int> wanted,
                               Func<int, string> label, Func<int, string> tip,
                               RoutedEventHandler onChecked, RoutedEventHandler onUnchecked)
    {
        if (wanted.SequenceEqual(built)) return;
        built = wanted;

        panel.Children.Clear();
        panel.ColumnDefinitions.Clear();
        panel.RowDefinitions.Clear();
        panel.ColumnSpacing = PresetButtonLayout.Spacing;
        panel.RowSpacing    = PresetButtonLayout.Spacing;
        ApplyCheckedChipResources(panel);

        if (wanted.Count == 0) return;

        // Chips are far narrower than a preset button, so the group takes as many columns as it has
        // chips and only wraps when the row genuinely runs out.
        double available = panel.ActualWidth > 0 ? panel.ActualWidth : PresetPanelWidth / 2;
        int columns = Math.Clamp((int)((available + PresetButtonLayout.Spacing) / (LidChipWidth + PresetButtonLayout.Spacing)),
                                 1, wanted.Count);
        int rows = (wanted.Count + columns - 1) / columns;

        for (int c = 0; c < columns; c++)
            panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int r = 0; r < rows; r++)
            panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        for (int i = 0; i < wanted.Count; i++)
        {
            int value = wanted[i];
            var chip = new ToggleButton
            {
                Content             = label(value),
                Tag                 = value,
                Style               = QuickButtonStyle,
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            ToolTipService.SetToolTip(chip, tip(value));
            chip.Checked   += onChecked;
            chip.Unchecked += onUnchecked;
            Grid.SetRow(chip, i / columns);
            Grid.SetColumn(chip, i % columns);
            panel.Children.Add(chip);
        }
    }

    /// <summary>
    /// Lid-delay on/off. <see cref="LidDelayService.SetEnabled"/> owns the setting and the
    /// power-scheme write together, so this window never touches either directly; the reconcile after
    /// it is what puts the switch back when the scheme write was refused, since the setting is then
    /// left off rather than promising a delay the machine will not honour.
    /// </summary>
    private void OnLidDelayToggled(object sender, RoutedEventArgs e)
    {
        if (_updatingBadges) return;   // our own sync, not a user action

        try
        {
            bool on = LidDelayToggle.IsOn;
            ToastService.NotifyLidDelayOnIfCeilingOn(
                LidDelayService.SetEnabled(on, ActionCause.Dashboard("lid-delay toggle")) && on);
        }
        catch (Exception ex) { AppLog.Error("DashboardWindow.OnLidDelayToggled", ex); }
        ApplyLidBadge();
    }

    /// <summary>Picking a delay also turns lid handling and the clock condition on — the chip row is
    /// the quick way in, exactly as the keep-awake chips start a session.</summary>
    private void OnLidDelayChipChecked(object sender, RoutedEventArgs e)
    {
        if (_updatingBadges) return;
        if (sender is not ToggleButton { Tag: int minutes }) return;

        try
        {
            var cause = ActionCause.Dashboard("lid-delay chips");
            LidDelayService.SetDelayMinutes(minutes, cause);
            if (!SettingsService.Current.LidDelayTimeEnabled) LidDelayService.SetTimeEnabled(true, cause);
            if (!SettingsService.Current.LidDelayEnabled)
                ToastService.NotifyLidDelayOnIfCeilingOn(LidDelayService.SetEnabled(true, cause));
        }
        catch (Exception ex) { AppLog.Error("DashboardWindow.OnLidDelayChipChecked", ex); }
        ApplyLidBadge();
    }

    /// <summary>Clicking the filled chip drops the clock condition — a ToggleButton unchecking itself
    /// is that click. Lid handling itself is left on: the battery target may still be carrying it.</summary>
    private void OnLidDelayChipUnchecked(object sender, RoutedEventArgs e)
    {
        if (_updatingBadges) return;

        try { LidDelayService.SetTimeEnabled(false, ActionCause.Dashboard("lid-delay chips")); }
        catch (Exception ex) { AppLog.Error("DashboardWindow.OnLidDelayChipUnchecked", ex); }
        ApplyLidBadge();
    }

    /// <summary>Picking a battery target turns lid handling and the level condition on, mirroring the
    /// delay chips beside it.</summary>
    private void OnLidLevelChipChecked(object sender, RoutedEventArgs e)
    {
        if (_updatingBadges) return;
        if (sender is not ToggleButton { Tag: int percent }) return;

        try
        {
            var cause = ActionCause.Dashboard("battery-target chips");
            LidDelayService.SetDischargePercent(percent, cause);
            if (!SettingsService.Current.LidDischargeEnabled) LidDelayService.SetDischargeEnabled(true, cause);
            if (!SettingsService.Current.LidDelayEnabled)
                ToastService.NotifyLidDelayOnIfCeilingOn(LidDelayService.SetEnabled(true, cause));
        }
        catch (Exception ex) { AppLog.Error("DashboardWindow.OnLidLevelChipChecked", ex); }
        ApplyLidBadge();
    }

    /// <summary>Clicking the filled target drops the level condition, leaving lid handling to the
    /// delay if that is still on.</summary>
    private void OnLidLevelChipUnchecked(object sender, RoutedEventArgs e)
    {
        if (_updatingBadges) return;

        try { LidDelayService.SetDischargeEnabled(false, ActionCause.Dashboard("battery-target chips")); }
        catch (Exception ex) { AppLog.Error("DashboardWindow.OnLidLevelChipUnchecked", ex); }
        ApplyLidBadge();
    }

    /// <summary>Opens the Settings window. The popup auto-dismissing as it takes focus is deliberate.</summary>
    private void OnSettingsButton(object sender, RoutedEventArgs e) => _app.ShowSettingsWindow();

    /// <summary>
    /// RangeSelector keeps the thumbs from crossing but lets them end up equal, which
    /// <c>SetThresholds</c> rejects — so this enforces a 5-point gap by nudging the other thumb.
    /// </summary>
    private void OnThresholdRangeChanged(object sender, RangeChangedEventArgs e)
    {
        if (_updatingSliders) return;

        int start = (int)ThresholdRange.RangeStart;
        int stop  = (int)ThresholdRange.RangeEnd;

        if (stop - start < 5)
        {
            WithSlidersSuppressed(() =>
            {
                if (e.ChangedRangeProperty == RangeSelectorProperty.MinimumValue)
                {
                    // Push stop up; at the 100 ceiling, pull start back down instead.
                    stop = (int)(ThresholdRange.RangeEnd = Math.Min(start + 5, 100));
                    if (stop - start < 5) start = (int)(ThresholdRange.RangeStart = stop - 5);
                }
                else
                {
                    // Mirrored 5-point floor case for the stop thumb.
                    start = (int)(ThresholdRange.RangeStart = Math.Max(stop - 5, 5));
                    if (stop - start < 5) stop = (int)(ThresholdRange.RangeEnd = start + 5);
                }
            });
        }

        StartValueText.Text = $"{start}%";
        StopValueText.Text  = $"{stop}%";
        QueueThresholdApply();
    }

    /// <summary>Marks an edit pending and (re)starts the debounce so rapid drags apply only once.</summary>
    private void QueueThresholdApply()
    {
        _thresholdEditPending = true;   // freezes the periodic refresh from reverting the sliders
        _thresholdEditGeneration++;     // supersede any in-flight commit's claim to clear that freeze
        _thresholdApplyTimer.Stop();
        _thresholdApplyTimer.Start();
    }

    /// <summary>Auto-applies the current slider values, debounced.</summary>
    private void CommitThresholds()
    {
        _thresholdApplyTimer.Stop();
        int gen   = _thresholdEditGeneration;   // this apply's edit; a newer drag bumps it
        int start = (int)ThresholdRange.RangeStart;
        int stop  = (int)ThresholdRange.RangeEnd;
        Task.Run(() =>
        {
            // Nothing here may skip the RunOnUi below: it releases _thresholdEditPending, and a latched
            // freeze stops Refresh syncing the sliders for the window's life.
            bool ok = false;
            try
            {
                // The shared composition the tray and MQTT paths use, so the drag reflects to them at once.
                ok = ChargeControlService.SetExplicitThresholds(
                         start, stop, ActionCause.Dashboard("threshold sliders"));
            }
            catch (Exception ex) { AppLog.Error("DashboardWindow.CommitThresholds", ex); }

            RunOnUi(() =>
            {
                if (!ok)
                {
                    SmartChargeDetailText.Text = "Error — check driver";
                }
                // Only release the freeze if no newer edit started meanwhile, or Refresh snaps the
                // sliders back and the newer edit re-applies the revert.
                if (gen == _thresholdEditGeneration)
                {
                    _thresholdEditPending = false;
                    Refresh();
                }
            });
        });
    }

    private void OnTravelOverrideButton(SplitButton sender, SplitButtonClickEventArgs e)
    {
        if (TravelOverrideService.IsActive || TravelOverrideService.HasSchedule)
            TravelOverrideService.Cancel(ActionCause.Dashboard("charge-to-full button"));
        else
            TravelOverrideService.Activate(ActionCause.Dashboard("charge-to-full button"));

        // Re-read so the button label, badge, and sliders reflect the new state immediately.
        Refresh();
    }

    private IReadOnlyList<ChargeByTimeEntry.Choice> _chargeByTimeChoices = [];

    private void OnChargeByTimeFlyoutOpening(object? sender, object e)
    {
        _chargeByTimeChoices = ChargeByTimeEntry.QuarterHours(DateTime.Now);
        ChargeByTimeList.ItemsSource = _chargeByTimeChoices.Select(c => c.Label).ToList();
        ChargeByTimeBox.Text = "";
        ChargeByTimeBox.PlaceholderText = new TimeOnly(7, 30).ToString("t", System.Globalization.CultureInfo.CurrentCulture);
        ShowChargeByTimeDay();
    }

    private void OnChargeByTimeFlyoutOpened(object? sender, object e) =>
        ChargeByTimeBox.Focus(FocusState.Programmatic);

    private string? ChargeByTimeParserText() =>
        ChargeByTimeEntry.ParserText(ChargeByTimeBox.Text, _chargeByTimeChoices);

    private void OnChargeByTimeTextChanged(object sender, TextChangedEventArgs e) => ShowChargeByTimeDay();

    private void ShowChargeByTimeDay() =>
        ChargeByTimeStatus.Text = ChargeByTimeEntry.Day(ChargeByTimeParserText(), DateTimeOffset.Now) ?? "";

    private void OnChargeByTimeDropClick(object sender, RoutedEventArgs e) =>
        FlyoutBase.ShowAttachedFlyout(ChargeByTimeField);

    private void OnChargeByTimeRowClick(object sender, ItemClickEventArgs e)
    {
        ChargeByTimeBox.Text = (string)e.ClickedItem;
        ChargeByTimeListFlyout.Hide();
        ChargeByTimeBox.Focus(FocusState.Programmatic);
    }

    // Down opens the list from the keyboard; Enter in the field arms.
    private void OnChargeByTimeKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Down)
        {
            e.Handled = true;
            OnChargeByTimeDropClick(sender, e);
            return;
        }
        if (e.Key != Windows.System.VirtualKey.Enter) return;
        e.Handled = true;
        OnChargeByTimeSet(sender, e);
    }

    private async void OnChargeByTimeSet(object sender, RoutedEventArgs e)
    {
        string? refusal = await ChargeByTimeService.Arm(ChargeByTimeParserText(),
                                                        ActionCause.Dashboard("charge-to-full time box"));
        if (refusal is null)
        {
            ChargeByTimeFlyout.Hide();
            Refresh();
            return;
        }
        ChargeByTimeStatus.Text = refusal;
    }

    // Repainted rather than replaced: the arc colour is continuous, so a brush per reading would
    // allocate on every refresh.
    private readonly Microsoft.UI.Xaml.Media.SolidColorBrush _gaugeFillBrush = new();

    /// <summary>
    /// Colours the arc for <paramref name="state"/> at <paramref name="percent"/>, sampling the same
    /// <see cref="GaugePalette"/> scales the tray icon's arc does.
    /// </summary>
    private void UpdateGaugeArc(int percent, PowerState state)
    {
        // Track geometry is constant and set in the constructor — only fill changes here.
        GaugeFill.Data = percent > 0
            ? RingGeometry.Arc(GaugeCx, GaugeCy, GaugeRadius, GaugeStartAngle, GaugeSweep * percent / 100.0)
            : null;

        _gaugeFillBrush.Color = AppColors.FromPacked(GaugePalette.FillFor(percent, state));
        GaugeFill.Stroke      = _gaugeFillBrush;
    }

    /// <summary>Short radial tick mark on the gauge arc at the given clock-face angle.</summary>
    private static Geometry BuildTickGeometry(double cx, double cy, double angleDeg)
    {
        const double innerR = GaugeRadius - 6;
        const double outerR = GaugeRadius + 6;
        double rad = (angleDeg - 90) * Math.PI / 180;
        return new LineGeometry
        {
            StartPoint = new Point(cx + innerR * Math.Cos(rad), cy + innerR * Math.Sin(rad)),
            EndPoint   = new Point(cx + outerR * Math.Cos(rad), cy + outerR * Math.Sin(rad)),
        };
    }

}
