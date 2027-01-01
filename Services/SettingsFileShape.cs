using System.Text.Json;
using System.Text.Json.Serialization;
using ChargeKeeper.Helpers;
using ZeroZero.Mqtt;

namespace ChargeKeeper.Services;

/// <summary>
/// The on-disk shape of <c>settings.json</c>: one object per Settings page, in the order the pages
/// run in the navigation pane, and within each object the order the rows appear on that page.
/// Finding a setting in the file means looking where it sits on screen.
/// </summary>
/// <remarks>
/// A serialisation shape rather than the in-memory model: <see cref="AppSettings"/> stays flat, so
/// no call site changes and the grouping cannot drift into behaviour. Group keys are PascalCase,
/// the shape System.Text.Json produces with no naming policy applied, and are the file's own
/// vocabulary: nothing outside reads them, so they borrow nothing from the MQTT group names.
/// <c>LidClose</c> keeps its spelling although the page reads "Lid delay" — a key on disk is an
/// identifier, and renaming one loses the value behind it.
/// Property order is pinned with <see cref="JsonPropertyOrderAttribute"/> on every member:
/// System.Text.Json orders unattributed members by reflection order, which is not a guarantee.
/// </remarks>
internal sealed class SettingsFile
{
    /// <summary>The grouped shape. Absent from a file means the flat shape that preceded it, which
    /// is why the number starts at 1 rather than 0.</summary>
    public const int CurrentVersion = 1;

    public const string VersionKey      = "Version";
    public const string GeneralKey      = "General";
    public const string GraphKey        = "Graph";
    public const string SmartChargeKey  = "SmartCharge";
    public const string NetworkKey      = "Network";
    public const string KeepAwakeKey    = "KeepAwake";
    public const string LidCloseKey     = "LidClose";
    public const string ScreenKey       = "Screen";
    public const string NotificationsKey = "Notifications";
    public const string ScriptsKey      = "Scripts";
    public const string MqttKey         = "Mqtt";
    public const string DiagnosticsKey  = "Diagnostics";
    public const string AppearanceKey   = "Appearance";
    public const string WindowKey       = "Window";

    /// <summary>The section names, in the order the document carries them. Copied out of a real
    /// document rather than derived from the type names: the store binds a section by its exact
    /// spelling, and one spelled in another case binds nothing and hands back defaults.</summary>
    public static readonly string[] SectionNames =
    [
        GeneralKey, GraphKey, SmartChargeKey, NetworkKey, KeepAwakeKey, LidCloseKey, ScreenKey,
        NotificationsKey, ScriptsKey, MqttKey, DiagnosticsKey, AppearanceKey, WindowKey,
    ];

    /// <summary>First key in the file, so the shape is read rather than inferred.</summary>
    [JsonPropertyName(VersionKey), JsonPropertyOrder(0)]
    public int Version { get; set; } = CurrentVersion;

    [JsonPropertyName(GeneralKey), JsonPropertyOrder(1)]
    public GeneralGroup General { get; set; } = new();

    [JsonPropertyName(GraphKey), JsonPropertyOrder(2)]
    public GraphGroup Graph { get; set; } = new();

    [JsonPropertyName(SmartChargeKey), JsonPropertyOrder(3)]
    public SmartChargeGroup SmartCharge { get; set; } = new();

    // Network profiles have no navigation item: the rows sit on the Smart Charge page below the
    // presets, so the group follows it here too.
    [JsonPropertyName(NetworkKey), JsonPropertyOrder(4)]
    public NetworkGroup Network { get; set; } = new();

    [JsonPropertyName(KeepAwakeKey), JsonPropertyOrder(5)]
    public KeepAwakeGroup KeepAwake { get; set; } = new();

    [JsonPropertyName(LidCloseKey), JsonPropertyOrder(6)]
    public LidCloseGroup LidClose { get; set; } = new();

    [JsonPropertyName(ScreenKey), JsonPropertyOrder(7)]
    public ScreenGroup Screen { get; set; } = new();

    [JsonPropertyName(NotificationsKey), JsonPropertyOrder(8)]
    public NotificationsGroup Notifications { get; set; } = new();

    [JsonPropertyName(ScriptsKey), JsonPropertyOrder(9)]
    public ScriptsGroup Scripts { get; set; } = new();

    [JsonPropertyName(MqttKey), JsonPropertyOrder(10)]
    public MqttGroup Mqtt { get; set; } = new();

    [JsonPropertyName(DiagnosticsKey), JsonPropertyOrder(11)]
    public DiagnosticsGroup Diagnostics { get; set; } = new();

    [JsonPropertyName(AppearanceKey), JsonPropertyOrder(12)]
    public AppearanceGroup Appearance { get; set; } = new();

    // Window placement is state rather than a page: nothing on screen edits it, so it sits last.
    [JsonPropertyName(WindowKey), JsonPropertyOrder(13)]
    public WindowGroup Window { get; set; } = new();

    internal sealed class GeneralGroup
    {
        [JsonPropertyOrder(1)] public int StartupDelaySeconds { get; set; }
        // Nullable so a document written before the two update rows existed reads the cadence every
        // installation already runs, and installing without asking as off. A plain enum would read
        // as its first member — hourly — and a plain bool would be off by luck rather than by
        // decision.
        [JsonPropertyOrder(2)] public UpdateCheckCadence? UpdateCheckCadence { get; set; }
        [JsonPropertyOrder(3)] public bool? InstallUpdatesAutomatically { get; set; }
        [JsonPropertyOrder(4)] public TrayIconMode IconMode            { get; set; }
        [JsonPropertyOrder(5)] public bool         PromoteTrayIcons    { get; set; }
        [JsonPropertyOrder(6)] public List<TrayPromotionMemory> TrayPromotionRestore { get; set; } = [];
        [JsonPropertyOrder(7)] public string       LastSeenVersion     { get; set; } = "";
    }

    internal sealed class GraphGroup
    {
        [JsonPropertyOrder(1)] public GraphTimeScale     GraphTimeScale      { get; set; }
        [JsonPropertyOrder(2)] public GraphLineColouring GraphLineColouring  { get; set; }
        [JsonPropertyOrder(3)] public bool               GraphShadingEnabled { get; set; }
        [JsonPropertyOrder(4)] public int                DowntimeGapMinutes  { get; set; }
        [JsonPropertyOrder(5)] public GraphDisplay       GraphDisplay        { get; set; }
    }

    internal sealed class SmartChargeGroup
    {
        // Nullable: absent means the built-in presets, empty means a list the user emptied.
        [JsonPropertyOrder(1)] public List<ThresholdPreset>? Presets                    { get; set; }
        [JsonPropertyOrder(2)] public bool                  TravelOverrideActive        { get; set; }
        [JsonPropertyOrder(3)] public int?                  TravelOverrideRevertStart   { get; set; }
        [JsonPropertyOrder(4)] public int?                  TravelOverrideRevertStop    { get; set; }
        [JsonPropertyOrder(5)] public bool                  TravelOverrideChargeStarted { get; set; }
        [JsonPropertyOrder(6)] public DateTimeOffset?       ChargeByTimeTarget          { get; set; }
        [JsonPropertyOrder(7)] public bool                  ChargeByTimeTesting         { get; set; }
        [JsonPropertyOrder(8)] public DateTimeOffset?       ChargeByTimeStartAt         { get; set; }
        [JsonPropertyOrder(9)] public int?                  ChargeByTimeExpectedPct     { get; set; }
        [JsonPropertyOrder(10)] public bool                 ChargeByTimeRateUnknown     { get; set; }
    }

    internal sealed class NetworkGroup
    {
        [JsonPropertyOrder(1)] public bool                      NetworkProfilesEnabled   { get; set; }
        [JsonPropertyOrder(2)] public List<NetworkLocationRule> NetworkLocationRules     { get; set; } = [];
        // Still declared so a write overwrites an older document's value with null; the store keeps
        // a member no type declares, and the stale name would then be converted at every read.
        [JsonPropertyOrder(3)] public string?                   UnknownNetworkPresetName { get; set; }
        [JsonPropertyOrder(4)] public string?                   UnknownNetworkPresetId   { get; set; }
    }

    internal sealed class KeepAwakeGroup
    {
        [JsonPropertyOrder(1)] public bool                   KeepAwakeDisplayOn { get; set; }
        [JsonPropertyOrder(2)] public List<KeepAwakeRequest> KeepAwakePresets   { get; set; } = [];
    }

    internal sealed class LidCloseGroup
    {
        [JsonPropertyOrder(1)] public bool                      LidDelayEnabled           { get; set; }
        [JsonPropertyOrder(2)] public bool                      LidDelayOffAfterSleep     { get; set; }
        [JsonPropertyOrder(3)] public bool                      LidDelayLockOnClose       { get; set; }
        // Nullable so a file written before the clock became one condition of two reads as "on",
        // which is the only thing it can have meant; a plain bool would read as off and silently
        // drop the delay such a file was relying on.
        [JsonPropertyOrder(4)] public bool?                     LidDelayTimeEnabled       { get; set; }
        [JsonPropertyOrder(5)] public int                       LidDelayMinutes           { get; set; }
        // Nullable for the same reason: absent means the built-in delays, empty means a list the
        // user emptied.
        [JsonPropertyOrder(6)] public List<LidDelayPreset>?     LidDelayPresets           { get; set; }
        [JsonPropertyOrder(7)] public bool                      LidDischargeEnabled       { get; set; }
        [JsonPropertyOrder(8)] public int                       LidDischargeTargetPercent { get; set; }
        [JsonPropertyOrder(9)] public List<LidDischargeTarget>  LidDischargePresets       { get; set; } = [];
        [JsonPropertyOrder(10)] public bool  LidThermalCeilingEnabled { get; set; }
        // Nullable: a document without the key would otherwise read 0 °C, clamped to the lowest ceiling.
        [JsonPropertyOrder(11)] public int?  LidThermalCeilingCelsius { get; set; }
        // The early sleep waiting to be reported at the next wake. State rather than a setting, so
        // it trails the visible rows with the saved power-scheme values.
        [JsonPropertyOrder(12)] public double?         LidThermalSleptAtCelsius { get; set; }
        [JsonPropertyOrder(13)] public DateTimeOffset? LidThermalSleptAtUtc     { get; set; }
        // Saved power-scheme state, edited by nothing on the page, so it trails the visible rows.
        [JsonPropertyOrder(14)] public int?    LidDelaySavedAcAction { get; set; }
        [JsonPropertyOrder(15)] public int?    LidDelaySavedDcAction { get; set; }
        [JsonPropertyOrder(16)] public string? LidDelaySavedScheme   { get; set; }
        // The battery sleep timeout displaced while a lid-close wait runs, with its own scheme: it is
        // captured per wait, not with the lid action, and the active plan can change in between.
        [JsonPropertyOrder(17)] public uint?   LidDelaySavedBatterySleepSeconds { get; set; }
        [JsonPropertyOrder(18)] public string? LidDelaySavedBatterySleepScheme  { get; set; }
    }

    internal sealed class ScreenGroup
    {
        // The brightness displaced by a dim, waiting to be put back. State rather than a setting:
        // nothing on the page edits it, and null means the display carries its own level.
        [JsonPropertyOrder(1)] public int? ScreenSavedBrightness { get; set; }
        [JsonPropertyOrder(2)] public bool ScreenCameraEnabled { get; set; }
        // Nullable: a document without the keys would otherwise read no delay and the lowest sensitivity.
        [JsonPropertyOrder(3)] public int?                     ScreenCameraDelaySeconds { get; set; }
        [JsonPropertyOrder(4)] public double?                  ScreenCameraSensitivityPercent { get; set; }
        [JsonPropertyOrder(5)] public bool ScreenCameraBatteryAccepted { get; set; }
    }

    internal sealed class NotificationsGroup
    {
        // The Sound box sits above the rows. Nullable so an absent key reads as the application's
        // default rather than the enum's first member.
        [JsonPropertyOrder(1)] public NotificationSound? NotificationSound { get; set; }
        [JsonPropertyOrder(2)] public int  LowBatteryWarningPct        { get; set; }
        [JsonPropertyOrder(3)] public bool LowBatteryWarningEnabled    { get; set; }
        [JsonPropertyOrder(4)] public int  HighBatteryWarningPct       { get; set; }
        [JsonPropertyOrder(5)] public bool HighBatteryWarningEnabled   { get; set; }
        [JsonPropertyOrder(6)] public int  DrainAnomalyPercentPerHour  { get; set; }
        [JsonPropertyOrder(7)] public bool DrainAnomalyWarningEnabled  { get; set; }
        // Nullable so a document written before these switches existed reads them as on, which is
        // how those notifications behaved; a plain bool would read as off and switch them all off.
        [JsonPropertyOrder(8)]  public bool? ChargeCompleteNoticeEnabled    { get; set; }
        [JsonPropertyOrder(9)]  public bool? ChargingStartedNoticeEnabled   { get; set; }
        [JsonPropertyOrder(10)] public bool? SettingsNotSavedWarningEnabled { get; set; }
        [JsonPropertyOrder(11)] public bool? ScriptFailedWarningEnabled     { get; set; }
        [JsonPropertyOrder(12)] public bool? LidDelayOnNoticeEnabled        { get; set; }
    }

    internal sealed class ScriptsGroup
    {
        [JsonPropertyOrder(1)] public List<ScriptDefinition> Scripts { get; set; } = [];

        // Nullable: an installed document lacks the key, and a plain int would read as zero, which
        // is the real choice meaning no settling at all.
        [JsonPropertyOrder(2)] public int? ScriptSettleSeconds { get; set; }
    }

    internal sealed class MqttGroup
    {
        [JsonPropertyOrder(1)] public MqttEndpointMemory? MqttLastGoodEndpoint { get; set; }
    }

    internal sealed class DiagnosticsGroup
    {
        [JsonPropertyOrder(1)] public bool                  PerformanceGraphEnabled { get; set; }
        // Nullable: a document without the key would otherwise read the first member, the fastest rate.
        [JsonPropertyOrder(2)] public PerformanceSampleRate? PerformanceSampleRate  { get; set; }
    }

    internal sealed class AppearanceGroup
    {
        [JsonPropertyOrder(1)] public bool OneLineUntilItMatters { get; set; }
        // Moved from GeneralGroup: the control sits on the Appearance page and is not MQTT-published,
        // so the move carries no unique_id risk.
        [JsonPropertyOrder(2)] public bool ShowPercentageIcon    { get; set; }
        // Nullable: a document without the key would otherwise read false and hide the graph.
        [JsonPropertyOrder(3)] public bool? ShowGraphInDashboard { get; set; }
        // Beside the second icon's switch: it is the other tray setting the Appearance page carries,
        // and this one governs the digits both it and the Numeric % style draw.
        [JsonPropertyOrder(4)] public TrayDigitStyle PercentageDigitStyle { get; set; }
        [JsonPropertyOrder(5)] public bool ShowPowerActivityInDashboard { get; set; }
    }

    internal sealed class WindowGroup
    {
        [JsonPropertyOrder(1)] public int? SettingsWindowX      { get; set; }
        [JsonPropertyOrder(2)] public int? SettingsWindowY      { get; set; }
        [JsonPropertyOrder(3)] public int? SettingsWindowWidth  { get; set; }
        [JsonPropertyOrder(4)] public int? SettingsWindowHeight { get; set; }
    }

    public static SettingsFile From(AppSettings s) => new()
    {
        General = new GeneralGroup
        {
            StartupDelaySeconds = s.StartupDelaySeconds,
            UpdateCheckCadence  = s.UpdateCheckCadence,
            InstallUpdatesAutomatically = s.InstallUpdatesAutomatically,
            IconMode            = s.IconMode,
            PromoteTrayIcons    = s.PromoteTrayIcons,
            TrayPromotionRestore = s.TrayPromotionRestore,
            LastSeenVersion     = s.LastSeenVersion,
        },
        Graph = new GraphGroup
        {
            GraphTimeScale      = s.GraphTimeScale,
            GraphLineColouring  = s.GraphLineColouring,
            GraphShadingEnabled = s.GraphShadingEnabled,
            DowntimeGapMinutes  = s.DowntimeGapMinutes,
            GraphDisplay        = s.GraphDisplay,
        },
        SmartCharge = new SmartChargeGroup
        {
            Presets                     = s.Presets,
            TravelOverrideActive        = s.TravelOverrideActive,
            TravelOverrideRevertStart   = s.TravelOverrideRevertStart,
            TravelOverrideRevertStop    = s.TravelOverrideRevertStop,
            TravelOverrideChargeStarted = s.TravelOverrideChargeStarted,
            ChargeByTimeTarget          = s.ChargeByTimeTarget,
            ChargeByTimeTesting         = s.ChargeByTimeTesting,
            ChargeByTimeStartAt         = s.ChargeByTimeStartAt,
            ChargeByTimeExpectedPct     = s.ChargeByTimeExpectedPct,
            ChargeByTimeRateUnknown     = s.ChargeByTimeRateUnknown,
        },
        Network = new NetworkGroup
        {
            NetworkProfilesEnabled   = s.NetworkProfilesEnabled,
            NetworkLocationRules     = s.NetworkLocationRules,
            UnknownNetworkPresetName = s.UnknownNetworkPresetName,
            UnknownNetworkPresetId   = s.UnknownNetworkPresetId,
        },
        KeepAwake = new KeepAwakeGroup
        {
            KeepAwakeDisplayOn = s.KeepAwakeDisplayOn,
            KeepAwakePresets   = s.KeepAwakePresets,
        },
        LidClose = new LidCloseGroup
        {
            LidDelayEnabled           = s.LidDelayEnabled,
            LidDelayOffAfterSleep     = s.LidDelayOffAfterSleep,
            LidDelayLockOnClose       = s.LidDelayLockOnClose,
            LidDelayTimeEnabled       = s.LidDelayTimeEnabled,
            LidDelayMinutes           = s.LidDelayMinutes,
            LidDelayPresets           = s.LidDelayPresets,
            LidDischargeEnabled       = s.LidDischargeEnabled,
            LidDischargeTargetPercent = s.LidDischargeTargetPercent,
            LidDischargePresets       = s.LidDischargePresets,
            LidThermalCeilingEnabled  = s.LidThermalCeilingEnabled,
            LidThermalCeilingCelsius  = s.LidThermalCeilingCelsius,
            LidThermalSleptAtCelsius  = s.LidThermalSleptAtCelsius,
            LidThermalSleptAtUtc      = s.LidThermalSleptAtUtc,
            LidDelaySavedAcAction     = s.LidDelaySavedAcAction,
            LidDelaySavedDcAction     = s.LidDelaySavedDcAction,
            LidDelaySavedScheme       = s.LidDelaySavedScheme,
            LidDelaySavedBatterySleepSeconds = s.LidDelaySavedBatterySleepSeconds,
            LidDelaySavedBatterySleepScheme  = s.LidDelaySavedBatterySleepScheme,
        },
        Screen = new ScreenGroup
        {
            ScreenSavedBrightness       = s.ScreenSavedBrightness,
            ScreenCameraEnabled         = s.ScreenCameraEnabled,
            ScreenCameraDelaySeconds    = s.ScreenCameraDelaySeconds,
            ScreenCameraSensitivityPercent = s.ScreenCameraSensitivityPercent,
            ScreenCameraBatteryAccepted = s.ScreenCameraBatteryAccepted,
        },
        Notifications = new NotificationsGroup
        {
            NotificationSound          = s.NotificationSound,
            LowBatteryWarningPct       = s.LowBatteryWarningPct,
            LowBatteryWarningEnabled   = s.LowBatteryWarningEnabled,
            HighBatteryWarningPct      = s.HighBatteryWarningPct,
            HighBatteryWarningEnabled  = s.HighBatteryWarningEnabled,
            DrainAnomalyPercentPerHour = s.DrainAnomalyPercentPerHour,
            DrainAnomalyWarningEnabled = s.DrainAnomalyWarningEnabled,
            ChargeCompleteNoticeEnabled    = s.ChargeCompleteNoticeEnabled,
            ChargingStartedNoticeEnabled   = s.ChargingStartedNoticeEnabled,
            SettingsNotSavedWarningEnabled = s.SettingsNotSavedWarningEnabled,
            ScriptFailedWarningEnabled     = s.ScriptFailedWarningEnabled,
            LidDelayOnNoticeEnabled        = s.LidDelayOnNoticeEnabled,
        },
        Scripts     = new ScriptsGroup { Scripts = s.Scripts, ScriptSettleSeconds = s.ScriptSettleSeconds },
        Mqtt        = new MqttGroup { MqttLastGoodEndpoint = s.MqttLastGoodEndpoint },
        Diagnostics = new DiagnosticsGroup
        {
            PerformanceGraphEnabled = s.PerformanceGraphEnabled,
            PerformanceSampleRate   = s.PerformanceSampleRate,
        },
        Appearance = new AppearanceGroup
        {
            OneLineUntilItMatters = s.OneLineUntilItMatters,
            ShowPercentageIcon    = s.ShowPercentageIcon,
            ShowGraphInDashboard  = s.ShowGraphInDashboard,
            PercentageDigitStyle  = s.PercentageDigitStyle,
            ShowPowerActivityInDashboard = s.ShowPowerActivityInDashboard,
        },
        Window = new WindowGroup
        {
            SettingsWindowX      = s.SettingsWindowX,
            SettingsWindowY      = s.SettingsWindowY,
            SettingsWindowWidth  = s.SettingsWindowWidth,
            SettingsWindowHeight = s.SettingsWindowHeight,
        },
    };

    public AppSettings ToSettings() => new()
    {
        StartupDelaySeconds = General.StartupDelaySeconds,
        UpdateCheckCadence  = General.UpdateCheckCadence ?? Services.UpdateCheckCadence.EveryDay,
        InstallUpdatesAutomatically = General.InstallUpdatesAutomatically ?? false,
        IconMode            = General.IconMode,
        PromoteTrayIcons    = General.PromoteTrayIcons,
        TrayPromotionRestore = General.TrayPromotionRestore,
        LastSeenVersion     = General.LastSeenVersion,

        GraphTimeScale      = Graph.GraphTimeScale,
        GraphLineColouring  = Graph.GraphLineColouring,
        GraphShadingEnabled = Graph.GraphShadingEnabled,
        DowntimeGapMinutes  = Graph.DowntimeGapMinutes,
        GraphDisplay        = Graph.GraphDisplay,

        Presets                     = SmartCharge.Presets ?? new AppSettings().Presets,
        TravelOverrideActive        = SmartCharge.TravelOverrideActive,
        TravelOverrideRevertStart   = SmartCharge.TravelOverrideRevertStart,
        TravelOverrideRevertStop    = SmartCharge.TravelOverrideRevertStop,
        TravelOverrideChargeStarted = SmartCharge.TravelOverrideChargeStarted,
        ChargeByTimeTarget          = SmartCharge.ChargeByTimeTarget,
        ChargeByTimeTesting         = SmartCharge.ChargeByTimeTesting,
        ChargeByTimeStartAt         = SmartCharge.ChargeByTimeStartAt,
        ChargeByTimeExpectedPct     = SmartCharge.ChargeByTimeExpectedPct,
        ChargeByTimeRateUnknown     = SmartCharge.ChargeByTimeRateUnknown,

        NetworkProfilesEnabled   = Network.NetworkProfilesEnabled,
        NetworkLocationRules     = Network.NetworkLocationRules,
        UnknownNetworkPresetName = Network.UnknownNetworkPresetName,
        UnknownNetworkPresetId   = Network.UnknownNetworkPresetId,

        KeepAwakeDisplayOn = KeepAwake.KeepAwakeDisplayOn,
        KeepAwakePresets   = KeepAwake.KeepAwakePresets,

        LidDelayEnabled           = LidClose.LidDelayEnabled,
        LidDelayOffAfterSleep     = LidClose.LidDelayOffAfterSleep,
        LidDelayLockOnClose       = LidClose.LidDelayLockOnClose,
        LidDelayTimeEnabled       = LidClose.LidDelayTimeEnabled ?? true,
        LidDelayMinutes           = LidClose.LidDelayMinutes,
        LidDelayPresets           = LidClose.LidDelayPresets ?? new AppSettings().LidDelayPresets,
        LidDischargeEnabled       = LidClose.LidDischargeEnabled,
        LidDischargeTargetPercent = LidClose.LidDischargeTargetPercent,
        LidDischargePresets       = LidClose.LidDischargePresets,
        LidThermalCeilingEnabled  = LidClose.LidThermalCeilingEnabled,
        LidThermalCeilingCelsius  = LidClose.LidThermalCeilingCelsius ?? new AppSettings().LidThermalCeilingCelsius,
        LidThermalSleptAtCelsius  = LidClose.LidThermalSleptAtCelsius,
        LidThermalSleptAtUtc      = LidClose.LidThermalSleptAtUtc,
        LidDelaySavedAcAction     = LidClose.LidDelaySavedAcAction,
        LidDelaySavedDcAction     = LidClose.LidDelaySavedDcAction,
        LidDelaySavedScheme       = LidClose.LidDelaySavedScheme,
        LidDelaySavedBatterySleepSeconds = LidClose.LidDelaySavedBatterySleepSeconds,
        LidDelaySavedBatterySleepScheme  = LidClose.LidDelaySavedBatterySleepScheme,

        ScreenSavedBrightness       = Screen.ScreenSavedBrightness,
        ScreenCameraEnabled         = Screen.ScreenCameraEnabled,
        ScreenCameraDelaySeconds    = Screen.ScreenCameraDelaySeconds ?? 60,
        ScreenCameraSensitivityPercent = Math.Clamp(
            Screen.ScreenCameraSensitivityPercent ?? ScreenCameraPolicy.DefaultSensitivity,
            ScreenCameraPolicy.MinSensitivity, ScreenCameraPolicy.MaxSensitivity),
        ScreenCameraBatteryAccepted = Screen.ScreenCameraBatteryAccepted,

        LowBatteryWarningPct       = Notifications.LowBatteryWarningPct,
        LowBatteryWarningEnabled   = Notifications.LowBatteryWarningEnabled,
        HighBatteryWarningPct      = Notifications.HighBatteryWarningPct,
        HighBatteryWarningEnabled  = Notifications.HighBatteryWarningEnabled,
        DrainAnomalyPercentPerHour = Notifications.DrainAnomalyPercentPerHour,
        DrainAnomalyWarningEnabled = Notifications.DrainAnomalyWarningEnabled,
        NotificationSound              = Notifications.NotificationSound ?? NotificationSounds.Default,
        ChargeCompleteNoticeEnabled    = Notifications.ChargeCompleteNoticeEnabled    ?? true,
        ChargingStartedNoticeEnabled   = Notifications.ChargingStartedNoticeEnabled   ?? true,
        SettingsNotSavedWarningEnabled = Notifications.SettingsNotSavedWarningEnabled ?? true,
        ScriptFailedWarningEnabled     = Notifications.ScriptFailedWarningEnabled     ?? true,
        LidDelayOnNoticeEnabled        = Notifications.LidDelayOnNoticeEnabled        ?? true,

        Scripts             = Scripts.Scripts,
        ScriptSettleSeconds = Scripts.ScriptSettleSeconds ?? ScriptSettleWindow.DefaultSeconds,

        MqttLastGoodEndpoint = Mqtt.MqttLastGoodEndpoint,

        PerformanceGraphEnabled = Diagnostics.PerformanceGraphEnabled,
        PerformanceSampleRate   = Diagnostics.PerformanceSampleRate ?? PerformanceSampleRates.Default,

        OneLineUntilItMatters = Appearance.OneLineUntilItMatters,
        ShowPercentageIcon    = Appearance.ShowPercentageIcon,
        ShowGraphInDashboard  = Appearance.ShowGraphInDashboard ?? true,
        PercentageDigitStyle  = Appearance.PercentageDigitStyle,
        ShowPowerActivityInDashboard = Appearance.ShowPowerActivityInDashboard,

        SettingsWindowX      = Window.SettingsWindowX,
        SettingsWindowY      = Window.SettingsWindowY,
        SettingsWindowWidth  = Window.SettingsWindowWidth,
        SettingsWindowHeight = Window.SettingsWindowHeight,
    };

    /// <summary>The shape of a file, read from its version key rather than inferred from which keys
    /// it happens to carry. Null means the key is absent or not a whole number, which is the flat
    /// shape written before this version existed.</summary>
    public static int? ReadVersion(JsonElement root) =>
        root.ValueKind == JsonValueKind.Object &&
        root.TryGetProperty(VersionKey, out var v) &&
        v.ValueKind == JsonValueKind.Number &&
        v.TryGetInt32(out int version)
            ? version
            : null;
}
