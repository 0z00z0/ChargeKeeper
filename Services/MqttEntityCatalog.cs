using System.Globalization;
using ZeroZero.Mqtt;
using ZeroZero.Mqtt.Discovery;

namespace ChargeKeeper.Services;

/// <summary>Everything the entity table reads and writes, in one object initialiser. Supplied by the
/// publisher at runtime and by a spy in a test, so the whole table composes with no broker, no vendor
/// hardware and no settings file.</summary>
internal sealed record MqttEntitySources
{
    /// <summary>The live battery and charge-control snapshot, or null before the first reading.</summary>
    public required Func<LiveState?> Live { get; init; }

    /// <summary>The settings, network and diagnostic snapshot, or null when it cannot be taken.</summary>
    public required Func<SurfaceState?> Surface { get; init; }

    /// <summary>The vendor gates the announcement is filtered through. <b>Throws rather than
    /// answering</b> when a vendor read fails: the announcement layer reads a throw as "could not be
    /// read" and keeps the disposition already recorded, while a false says the capability is absent
    /// and withholds every entity behind it.</summary>
    public required Func<PublishCapabilities> Capabilities { get; init; }

    public required IChargeControlActions Charge { get; init; }

    public required ISettingsActions Settings { get; init; }

    /// <summary>The system temperature in Celsius, already passed through the plausibility gate — see
    /// <see cref="ThermalStatusService"/> — or null while it is withheld: no thermal zone on this
    /// machine, an implausible reading, or one not yet shown to vary.</summary>
    public required Func<double?> SystemTemperature { get; init; }

    /// <summary>The firmware's own recommended ceiling in Celsius, or null when it cannot be read, or
    /// when <see cref="SystemTemperature"/> itself is currently withheld.</summary>
    public required Func<double?> SystemTemperatureMaximum { get; init; }
}

/// <summary>
/// ChargeKeeper's published surface: sixty-three entities, their groups, their capability gates and
/// the domain seam each inbound command lands on. Pure — nothing here touches a broker or a settings
/// singleton, so the same table composes in a test.
/// </summary>
/// <remarks>An entity id is the <c>unique_id</c> stem after the device id, so it carries the entity
/// across every rename, regrouping and topic move the receiver ever sees. Change one and the user
/// loses the name, the entity id, the area, the labels and the automations attached to it. They do
/// not change.</remarks>
internal static class MqttEntityCatalog
{
    // Entity ids. Shared so the table, the tests and the migration name each entity identically.

    public const string BatteryLevel        = "battery_level";
    public const string BatteryState        = "battery_state";
    public const string BatteryPower        = "battery_power";
    public const string BatteryHealth       = "battery_health";
    public const string IsCharging          = "is_charging";
    public const string OnAc                = "on_ac";
    public const string PowerState          = "power_state";
    public const string RemainingChargeTime = "remaining_charge_time";
    public const string AdapterWatts        = "adapter_watts";
    public const string CapacityFull        = "capacity_full";
    public const string CapacityDesign      = "capacity_design";
    public const string LowPowerMode        = "low_power_mode";
    public const string SystemTemperature        = "system_temperature";
    public const string SystemTemperatureMaximum = "system_temperature_maximum";

    public const string SmartCharge     = "smart_charge";
    public const string ChargeStart     = "charge_start";
    public const string ChargeStop      = "charge_stop";
    public const string ChargeToFull    = "charge_to_full";
    public const string Preset          = "preset";
    public const string TravelOverride  = "travel_override";

    public const string KeepAwake          = "keep_awake";
    public const string KeepAwakeFor       = "keep_awake_for";
    public const string KeepAwakeExpires   = "keep_awake_expires";
    public const string KeepAwakeDisplayOn = "keep_awake_display_on";

    public const string LidDelay                = "lid_delay";
    public const string LidDelayTime            = "lid_delay_time";
    public const string LidDelayMinutes         = "lid_delay_minutes";
    public const string LidDelayLock            = "lid_delay_lock";
    public const string LidDelayOffAfterSleep   = "lid_delay_off_after_sleep";
    public const string LidDischarge            = "lid_discharge";
    public const string LidDischargePercent     = "lid_discharge_percent";
    public const string SmartStandby            = "smart_standby";

    public const string ScreenBrightness        = "screen_brightness";
    public const string ScreenBrightnessRestore = "screen_brightness_restore";
    public const string ScreenPowerSwitch       = "screen_power";
    public const string ScreenCameraControl     = "screen_camera_control";
    public const string ScreenPresence          = "screen_presence";
    public const string AppStatusMessage        = "app_status";
    public const string UpdateNow               = "update_now";
    public const string ComputerRestart         = "computer_restart";

    public const string LowBatteryWarning  = "low_battery_warning";
    public const string LowBatteryLevel    = "low_battery_level";
    public const string HighBatteryWarning = "high_battery_warning";
    public const string HighBatteryLevel   = "high_battery_level";
    public const string DrainWarning       = "drain_warning";
    public const string DrainRate          = "drain_rate";

    public const string NetworkProfiles       = "network_profiles";
    public const string UnknownNetworkPreset  = "unknown_network_preset";
    public const string NetworkAdapterAlias   = "network_adapter_alias";
    public const string NetworkIpAddress      = "network_ip_address";
    public const string NetworkAdapterName    = "network_adapter_name";
    public const string NetworkProfileMatched = "network_profile";
    public const string NetworkWakeReady      = "network_wake_ready";

    public const string AppVersion   = "app_version";
    public const string StartupDelay = "startup_delay";
    public const string IconMode     = "icon_mode";
    public const string DowntimeGap  = "downtime_gap";

    public const string LastChange             = "last_change";
    public const string LastChangeTime         = "last_change_time";
    public const string LastLidEvent           = "last_lid_event";
    public const string LastLidEventTime       = "last_lid_event_time";
    public const string LidWait                = "lid_wait";
    public const string LidWaitRemaining       = "lid_wait_remaining";
    public const string KeepAwakeHoldRemaining = "keep_awake_hold_remaining";

    /// <summary>The tray icon styles, spelled as the enum so a round trip needs no lookup table.</summary>
    public static readonly string[] IconModeOptions =
        [nameof(TrayIconMode.Arc), nameof(TrayIconMode.Numeric), nameof(TrayIconMode.BrandMark)];

    // Deliberately absent, because the value means nothing outside this process: the Settings window's
    // saved placement, the last-selected graph scale, the travel override's revert pair (the override
    // itself is published) and the lid-action values captured for crash recovery. The broker block is absent for a different reason — it describes
    // the transport rather than the machine, and its credentials are a secret. The saved lists —
    // presets, keep-awake presets, network rules — reach the surface as the two selects' options and
    // the matched-profile sensor rather than as entities of their own.

    /// <summary>The whole table, bound to one set of sources.</summary>
    /// <exception cref="ArgumentException">Two entities share an id, or an id is not topic-safe.</exception>
    public static MqttEntitySet Build(MqttEntitySources s)
    {
        ArgumentNullException.ThrowIfNull(s);

        var live = s.Live;
        var surface = s.Surface;
        var charge = s.Charge;
        var set = s.Settings;
        var temperature = s.SystemTemperature;
        var temperatureMax = s.SystemTemperatureMaximum;

        return new MqttEntitySet(
        [
            // ── Battery status ───────────────────────────────────────────────────────────────────
            // The five a dashboard would show stay uncategorised; the derived readings and the raw
            // capacities are diagnostics — health is the answer, the capacities are its workings.
            new MqttSensor
            {
                EntityId = BatteryLevel, Name = "Battery level", Group = MqttPublishGroups.BatteryStatus,
                Description = "Charge left in the battery, as a percentage of its full capacity.",
                DeviceClass = "battery", Unit = "%", StateClass = MqttStateClass.Measurement,
                Read = () => MqttPayload.Number((long?)live()?.Soc),
            },
            MqttEnumSensor.Of(
                BatteryState, "Battery state",
                "Whether the battery is charging, not charging or full.",
                MqttPublishGroups.BatteryStatus,
                MqttEntityCategory.Primary, "mdi:battery-charging",
                LiveStateBuilder.BatteryStateWords,
                () => live()?.BatteryState),
            new MqttSensor
            {
                EntityId = BatteryPower, Name = "Battery power", Group = MqttPublishGroups.BatteryStatus,
                Description = "Power into or out of the battery: above zero while charging, below zero while draining.",
                DeviceClass = "power", Unit = "W", StateClass = MqttStateClass.Measurement,
                // Positive = charging/input, negative = draining, as the firmware reports it.
                Read = () => MqttPayload.Number(LiveStateBuilder.Watts(live()?.PowerMw)),
            },
            new MqttBinarySensor
            {
                // Carries the group word: Sensors now also holds the two App countdowns, so a
                // Battery reading needs the prefix to cluster with its own group there.
                EntityId = IsCharging, Name = "Battery is charging", Group = MqttPublishGroups.BatteryStatus,
                Description = "On while the battery takes charge; off on battery and while held at the charge limit on mains.",
                DeviceClass = "battery_charging",
                Read = () => live()?.IsCharging,
            },
            new MqttBinarySensor
            {
                EntityId = OnAc, Name = "Battery on AC", Group = MqttPublishGroups.BatteryStatus,
                Description = "On while the charger is connected, whether or not the battery is taking charge.",
                DeviceClass = "plug",
                Read = () => live()?.OnAc,
            },
            // The two mains states told apart, which neither is_charging nor on_ac says on its own: a
            // pack held at a charge limit reads off and on. Read-only — the state is what the
            // firmware is doing, and no command changes it. Derived like health is, so it is a
            // diagnostic rather than a sixth uncategorised reading.
            MqttEnumSensor.Of(
                PowerState, "Battery power state",
                "Discharging, charging, or idle on mains while the charger is connected but the battery takes no charge.",
                MqttPublishGroups.BatteryStatus,
                MqttEntityCategory.Diagnostic, "mdi:power-plug-battery",
                Helpers.PowerStates.Words,
                () => live() is { } v
                    ? Helpers.PowerStates.Label(Helpers.PowerStates.From(v.IsCharging, v.OnAc))
                    : null),
            MqttEnumSensor.Of(
                BatteryHealth, "Battery health",
                "Full-charge capacity against design capacity: good at 80 % or more, degraded from 60 %, poor below that.",
                MqttPublishGroups.BatteryStatus,
                MqttEntityCategory.Diagnostic, "mdi:heart-pulse",
                LiveStateBuilder.HealthWords,
                () => live()?.Health),
            new MqttSensor
            {
                EntityId = RemainingChargeTime, Name = "Battery remaining charge time",
                Description = "Estimated time until the battery is full at the current rate, with no value while it is not charging.",
                Group = MqttPublishGroups.BatteryStatus, Category = MqttEntityCategory.Diagnostic,
                DeviceClass = "duration", Unit = "min", Icon = "mdi:timer-sand",
                Read = () => MqttPayload.Number((long?)live()?.RemainingMinutes),
            },
            new MqttSensor
            {
                EntityId = AdapterWatts, Name = "Adapter rating", Group = MqttPublishGroups.BatteryStatus,
                Description = "The power the connected charger is rated to supply.",
                Category = MqttEntityCategory.Diagnostic, DeviceClass = "power", Unit = "W",
                Read = () => MqttPayload.Number((long?)live()?.AdapterWatts),
            },
            new MqttSensor
            {
                EntityId = CapacityFull, Name = "Battery full-charge capacity", Group = MqttPublishGroups.BatteryStatus,
                Description = "Energy the battery holds when full today, which falls as the battery wears.",
                Category = MqttEntityCategory.Diagnostic, DeviceClass = "energy_storage", Unit = "Wh",
                Read = () => MqttPayload.Number(LiveStateBuilder.WattHours(live()?.FullMwh)),
            },
            new MqttSensor
            {
                EntityId = CapacityDesign, Name = "Battery design capacity", Group = MqttPublishGroups.BatteryStatus,
                Description = "Energy the battery was built to hold when new, which battery health measures the full charge against.",
                Category = MqttEntityCategory.Diagnostic, DeviceClass = "energy_storage", Unit = "Wh",
                Read = () => MqttPayload.Number(LiveStateBuilder.WattHours(live()?.DesignMwh)),
            },
            new MqttBinarySensor
            {
                // Windows Energy Saver, read-only: the OS owns the switch. No device class fits it,
                // so the icon carries the meaning.
                EntityId = LowPowerMode, Name = "Low power mode", Group = MqttPublishGroups.BatteryStatus,
                Description = "On while Windows Energy Saver is active, which only Windows itself switches.",
                Category = MqttEntityCategory.Diagnostic, Icon = "mdi:leaf",
                Read = () => live()?.LowPowerMode,
            },
            new MqttSensor
            {
                // Not literally the battery, like Adapter rating and Low power mode above — issue
                // #157's own reading. Gated on ThermalStatusService rather than announced with a
                // possibly-null value: a machine with no thermal zone, an implausible one, or one
                // that has not yet been shown to vary gets no entity at all, not one reading unknown.
                EntityId = SystemTemperature, Name = "System temperature", Group = MqttPublishGroups.BatteryStatus,
                Description = "Temperature from the machine's own thermal sensor, published only while it lies between -10 and 125 °C.",
                Category = MqttEntityCategory.Diagnostic, DeviceClass = "temperature", Unit = "°C",
                StateClass = MqttStateClass.Measurement, Icon = "mdi:thermometer",
                Include = () => temperature() is not null,
                Read = () => MqttPayload.Number(temperature() is { } c ? Math.Round(c, 1) : null),
            },
            new MqttSensor
            {
                // The firmware's own declared ceiling, read once per session over WMI — see
                // ThermalZoneReader. Gated separately from the reading above: an unreadable trip
                // point (unelevated, or the class absent) must never withhold the temperature, so
                // this entity alone goes missing rather than one of them publishing a null.
                EntityId = SystemTemperatureMaximum, Name = "System temperature maximum",
                Description = "The highest temperature the firmware recommends for this machine, read once when the application starts.",
                Group = MqttPublishGroups.BatteryStatus,
                Category = MqttEntityCategory.Diagnostic, DeviceClass = "temperature", Unit = "°C",
                Icon = "mdi:thermometer-alert",
                Include = () => temperatureMax() is not null,
                Read = () => MqttPayload.Number(temperatureMax() is { } c ? Math.Round(c, 1) : null),
            },

            // ── Smart Charge ─────────────────────────────────────────────────────────────────────
            new MqttSwitch
            {
                EntityId = SmartCharge, Name = "Smart Charge", Group = MqttPublishGroups.SmartCharge,
                Description = "Stops charging below full to slow battery wear; on a machine with fixed charge modes it is the only charge control.",
                Icon = "mdi:battery-heart-variant", Debounce = MqttConnection.ReflectDebounce,
                Include = () => SmartChargeGate(s, SmartCharge),
                Read = () => live()?.SmartChargeEnabled,
                Apply = on => MqttCommandVerdict.Accept(() => charge.SetSmartChargeEnabled(on, SmartCharge)),
            },
            new MqttNumber
            {
                EntityId = ChargeStart, Name = "Charge threshold start", Group = MqttPublishGroups.SmartCharge,
                Description = "Charging resumes once the battery falls to this level.",
                Category = MqttEntityCategory.Config, Unit = "%", Icon = "mdi:battery-arrow-up",
                Min = PresetEditValidator.MinThreshold, Max = PresetEditValidator.MaxThreshold,
                Mode = MqttNumberMode.Slider, Debounce = MqttConnection.ReflectDebounce,
                Include = () => SmartChargeGate(s, ChargeStart),
                Read = () => live()?.ChargeStart,
                Apply = value => MqttCommandVerdict.Accept(() =>
                {
                    var (_, stop) = charge.CurrentThresholds();
                    var pair = ChargeThresholdCommands.WithStart(Whole(value), stop);
                    charge.ApplyThresholds(pair.Start, pair.Stop, ChargeStart);
                }),
            },
            new MqttNumber
            {
                EntityId = ChargeStop, Name = "Charge threshold end", Group = MqttPublishGroups.SmartCharge,
                Description = "Charging stops once the battery reaches this level.",
                Category = MqttEntityCategory.Config, Unit = "%", Icon = "mdi:battery-arrow-down",
                Min = PresetEditValidator.MinThreshold, Max = PresetEditValidator.MaxThreshold,
                Mode = MqttNumberMode.Slider, Debounce = MqttConnection.ReflectDebounce,
                Include = () => SmartChargeGate(s, ChargeStop),
                Read = () => live()?.ChargeStop,
                Apply = value => MqttCommandVerdict.Accept(() =>
                {
                    var (start, _) = charge.CurrentThresholds();
                    var pair = ChargeThresholdCommands.WithStop(Whole(value), start);
                    charge.ApplyThresholds(pair.Start, pair.Stop, ChargeStop);
                }),
            },
            new MqttButton
            {
                EntityId = ChargeToFull, Name = "Charge to 100 % once", Group = MqttPublishGroups.SmartCharge,
                Description = "Lifts the charge limit for one charge, and puts it back once the battery is full or the charger is removed.",
                Icon = "mdi:battery-charging-100",
                Include = () => SmartChargeGate(s, ChargeToFull),
                Press = () => MqttCommandVerdict.Accept(() => charge.ChargeToFullOnce(ChargeToFull)),
            },
            new MqttSelect
            {
                EntityId = Preset, Name = "Charge preset", Group = MqttPublishGroups.SmartCharge,
                Description = "Applies one of the saved presets, each a named pair of start and end thresholds.",
                Icon = "mdi:playlist-check", Debounce = MqttConnection.ReflectDebounce,
                // Withheld rather than announced empty when nothing is configured: an empty option
                // list is not a schema the receiver accepts, and the state is reversible the moment a
                // preset is saved.
                Include = () => SmartChargeGate(s, Preset) && set.PresetNames().Count > 0,
                Options = set.PresetNames,
                Read = () => live()?.ActivePreset,
                Apply = name => MqttCommandVerdict.Accept(() => charge.ApplyPreset(name, Preset)),
            },
            new MqttBinarySensor
            {
                EntityId = TravelOverride, Name = "Charge to full in progress", Group = MqttPublishGroups.SmartCharge,
                Description = "On while the charge limit is lifted for a single charge; the thresholds shown meanwhile are the ones owed back.",
                Category = MqttEntityCategory.Diagnostic, Icon = "mdi:airplane",
                Include = () => SmartChargeGate(s, TravelOverride),
                Read = () => surface()?.TravelOverrideActive,
            },

            // ── Keep Awake ───────────────────────────────────────────────────────────────────────
            // The expiry is published as an instant rather than a countdown, so a running session does
            // not re-publish once a minute.
            new MqttSwitch
            {
                EntityId = KeepAwake, Name = "Keep awake", Group = MqttPublishGroups.KeepAwake,
                Description = "Stops Windows sleeping while a session runs, and holds off any lid-close sleep until it ends.",
                Icon = "mdi:coffee", Debounce = MqttConnection.ReflectDebounce,
                Read = () => surface()?.KeepAwakeActive,
                Apply = on => MqttCommandVerdict.Accept(() => set.SetKeepAwake(on, KeepAwake)),
            },
            new MqttText
            {
                EntityId = KeepAwakeFor, Name = "Keep awake for", Group = MqttPublishGroups.KeepAwake,
                Description = "Starts a session for a duration such as 3h, 90m or 1h30, or until a clock time such as 17:00.",
                Category = MqttEntityCategory.Config, Icon = "mdi:timer-cog-outline", MaxLength = 16,
                Debounce = MqttConnection.ReflectDebounce,
                Read = () => surface()?.KeepAwakeFor,
                // The same parser the Settings box uses, so "1h30", "17:00" and "45" mean here exactly
                // what they mean there, and everything else is refused rather than guessed at.
                Apply = text => KeepAwakeInputParser.TryParse(text, out var request)
                    ? MqttCommandVerdict.Accept(() => set.StartKeepAwake(request, KeepAwakeFor))
                    : MqttCommandVerdict.Malformed("Expected a duration like '90', '1h30' or a clock time like '17:00'."),
            },
            new MqttSensor
            {
                EntityId = KeepAwakeExpires, Name = "Keep awake until", Group = MqttPublishGroups.KeepAwake,
                Description = "When the running keep-awake session ends, with no value while none runs or it has no end time.",
                Category = MqttEntityCategory.Diagnostic, DeviceClass = "timestamp",
                // A timestamp sensor wants a full ISO 8601 instant with an offset; no session with a
                // clock expiry means no value at all.
                Read = () => surface()?.KeepAwakeExpires?.ToString("o", CultureInfo.InvariantCulture),
            },
            new MqttSwitch
            {
                // Named to sort as one block under the other Keep entries. The entity id stays put:
                // moving it discards an installation's entity ids, areas, labels and automations.
                EntityId = KeepAwakeDisplayOn, Name = "Keep awake with the screen on", Group = MqttPublishGroups.KeepAwake,
                Description = "Also holds the display on while a keep-awake session runs.",
                Category = MqttEntityCategory.Config, Icon = "mdi:monitor-shimmer",
                Debounce = MqttConnection.ReflectDebounce,
                Read = () => surface()?.KeepAwakeDisplayOn,
                Apply = on => MqttCommandVerdict.Accept(() => set.SetKeepAwakeDisplayOn(on)),
            },

            // ── Lid delay, and the standby scheduling the dashboard pairs with it ────────────────
            // The master switch keeps its entity id: it is what "lid handling is on" has always meant
            // to an installation, and moving it would discard every entity registration built on it.
            // The clock it used to imply is now a condition of its own, on a new id.
            new MqttSwitch
            {
                EntityId = LidDelay, Name = "Lid-delay active", Group = MqttPublishGroups.LidClose,
                Description = "ChargeKeeper decides when the computer sleeps after the lid closes, instead of Windows.",
                Category = MqttEntityCategory.Config, Icon = "mdi:laptop",
                Debounce = MqttConnection.ReflectDebounce,
                Include = () => s.Capabilities().LidClose,
                Read = () => surface()?.LidDelayEnabled,
                Apply = on => MqttCommandVerdict.Accept(() => set.SetLidDelay(on, LidDelay)),
            },
            new MqttSwitch
            {
                // Disambiguated from the master switch's own "Lid-delay active": this is the time
                // condition specifically, one of the two the master switch can wait on.
                EntityId = LidDelayTime, Name = "Lid-delay timer", Group = MqttPublishGroups.LidClose,
                Description = "Sleeps once the timer length has passed with the lid shut, unless the battery target is reached first.",
                Category = MqttEntityCategory.Config, Icon = "mdi:timer-outline",
                Debounce = MqttConnection.ReflectDebounce,
                Include = () => s.Capabilities().LidClose,
                Read = () => surface()?.LidDelayTimeEnabled,
                Apply = on => MqttCommandVerdict.Accept(() => set.SetLidDelayTime(on, LidDelayTime)),
            },
            new MqttNumber
            {
                EntityId = LidDelayMinutes, Name = "Lid-delay timer length", Group = MqttPublishGroups.LidClose,
                Description = "Minutes to wait after the lid closes before the computer sleeps.",
                Category = MqttEntityCategory.Config, Unit = "min", Icon = "mdi:timer-outline",
                Min = LidDelayPolicy.MinMinutes, Max = LidDelayPolicy.MaxMinutes,
                Mode = MqttNumberMode.Box, Debounce = MqttConnection.ReflectDebounce,
                Include = () => s.Capabilities().LidClose,
                Read = () => surface()?.LidDelayMinutes,
                Apply = value => MqttCommandVerdict.Accept(
                    () => set.SetLidDelayMinutes(Whole(value), LidDelayMinutes)),
            },
            new MqttSwitch
            {
                EntityId = LidDischarge, Name = "Lid-delay battery target", Group = MqttPublishGroups.LidClose,
                Description = "Sleeps once the battery drains to the target level, unless the timer runs out first; charging pauses the wait.",
                Category = MqttEntityCategory.Config, Icon = "mdi:battery-arrow-down",
                Debounce = MqttConnection.ReflectDebounce,
                Include = () => s.Capabilities().LidClose,
                Read = () => surface()?.LidDischargeEnabled,
                Apply = on => MqttCommandVerdict.Accept(() => set.SetLidDischarge(on, LidDischarge)),
            },
            new MqttNumber
            {
                EntityId = LidDischargePercent, Name = "Lid-delay battery target level",
                Description = "The charge level at which a wait with the lid shut ends in sleep.",
                Group = MqttPublishGroups.LidClose,
                Category = MqttEntityCategory.Config, Unit = "%", Icon = "mdi:battery-arrow-down",
                Min = LidDischargeWatch.MinPercent, Max = LidDischargeWatch.MaxPercent,
                Mode = MqttNumberMode.Slider, Debounce = MqttConnection.ReflectDebounce,
                Include = () => s.Capabilities().LidClose,
                Read = () => surface()?.LidDischargeTargetPercent,
                Apply = value => MqttCommandVerdict.Accept(() => set.SetLidDischargePercent(Whole(value))),
            },
            new MqttSwitch
            {
                EntityId = LidDelayLock, Name = "Lid-delay lock", Group = MqttPublishGroups.LidClose,
                Description = "Locks the computer as soon as the lid closes.",
                Category = MqttEntityCategory.Config, Icon = "mdi:lock",
                Debounce = MqttConnection.ReflectDebounce,
                Include = () => s.Capabilities().LidClose,
                Read = () => surface()?.LidDelayLockOnClose,
                Apply = on => MqttCommandVerdict.Accept(() => set.SetLidDelayLock(on)),
            },
            new MqttSwitch
            {
                EntityId = LidDelayOffAfterSleep, Name = "Lid-delay off after sleeping",
                Description = "Turns lid handling off again after one lid close ends in sleep.",
                Group = MqttPublishGroups.LidClose,
                Category = MqttEntityCategory.Config, Icon = "mdi:numeric-1-box-outline",
                Debounce = MqttConnection.ReflectDebounce,
                Include = () => s.Capabilities().LidClose,
                Read = () => surface()?.LidDelayOffAfterSleep,
                Apply = on => MqttCommandVerdict.Accept(() => set.SetLidDelayOffAfterSleep(on)),
            },
            new MqttSwitch
            {
                EntityId = SmartStandby, Name = "Smart Standby", Group = MqttPublishGroups.LidClose,
                Description = "Hibernates once the learned active hours are over; off leaves the Windows settings in charge.",
                Icon = "mdi:sleep", Debounce = MqttConnection.ReflectDebounce,
                Include = () => s.Capabilities().SmartStandby,
                Read = () => surface()?.SmartStandbyRunning,
                Apply = on => MqttCommandVerdict.Accept(() => set.SetSmartStandby(on, SmartStandby)),
            },

            // ── Screen ───────────────────────────────────────────────────────────────────────────
            // Both uncategorised, so the slider and the button sort together in the receiver's
            // Controls section with the shorter name immediately above the longer one. Withheld
            // together on a machine with no display the brightness interface reaches.
            new MqttNumber
            {
                // The state is the level the display reports now, which a function key or Windows
                // itself can move without this application being told.
                EntityId = ScreenBrightness, Name = "Screen brightness", Group = MqttPublishGroups.Screen,
                Description = "Level of the built-in screen, which a function key or Windows can also move; external monitors are not reached.",
                Unit = "%", Icon = "mdi:brightness-6",
                Min = ScreenBrightnessPark.Minimum, Max = ScreenBrightnessPark.Maximum,
                Mode = MqttNumberMode.Slider, Debounce = MqttConnection.ReflectDebounce,
                Include = () => s.Capabilities().ScreenBrightness,
                Read = () => surface()?.ScreenBrightness,
                Apply = value => MqttCommandVerdict.Accept(
                    () => set.SetScreenBrightness(Whole(value), ScreenBrightness)),
            },
            new MqttButton
            {
                EntityId = ScreenBrightnessRestore, Name = "Screen brightness restore",
                Description = "Puts back the level the screen was on before the first change.",
                Group = MqttPublishGroups.Screen, Icon = "mdi:brightness-auto",
                Include = () => s.Capabilities().ScreenBrightness,
                Press = () => MqttCommandVerdict.Accept(
                    () => set.RestoreScreenBrightness(ScreenBrightnessRestore)),
            },

            new MqttSwitch
            {
                EntityId = ScreenPowerSwitch, Name = "Screen power", Group = MqttPublishGroups.Screen,
                Description = "Whether the screen is on; switching it off is refused while Modern Standby is active or Keep Awake holds it.",
                Icon = "mdi:monitor", Debounce = MqttConnection.ReflectDebounce,
                Read = () => surface()?.ScreenOn,
                Apply = on => set.ScreenPowerRefusal(on) is { } why
                    ? MqttCommandVerdict.Refuse(why)
                    : MqttCommandVerdict.Accept(() => set.SetScreenPower(on, ScreenPowerSwitch)),
            },
            new MqttSwitch
            {
                EntityId = ScreenCameraControl, Name = "Screen camera wake", Group = MqttPublishGroups.Screen,
                Description = "The camera turns the screen on at movement and off when nobody is there; no image is stored or sent.",
                Icon = "mdi:camera", Debounce = MqttConnection.ReflectDebounce,
                Include = () => s.Capabilities().Camera,
                Read = () => surface()?.ScreenCameraEnabled,
                Apply = on => set.ScreenCameraRefusal(on) is { } why
                    ? MqttCommandVerdict.Refuse(why)
                    : MqttCommandVerdict.Accept(() => set.SetScreenCamera(on, ScreenCameraControl)),
            },
            new MqttBinarySensor
            {
                EntityId = ScreenPresence, Name = "Screen presence", Group = MqttPublishGroups.Screen,
                Description = "On from movement or input until the delay ends, with no value while Camera wake is off or paused.",
                DeviceClass = "occupancy",
                Include = () => s.Capabilities().Camera,
                Read = () => surface()?.ScreenPresence,
            },

            // ── Notifications ────────────────────────────────────────────────────────────────────
            new MqttSwitch
            {
                EntityId = LowBatteryWarning, Name = "Notify low battery", Group = MqttPublishGroups.Notifications,
                Description = "Shows a notification on the computer when the battery drops to the low battery level while discharging.",
                Category = MqttEntityCategory.Config, Icon = "mdi:battery-alert",
                Debounce = MqttConnection.ReflectDebounce,
                Read = () => surface()?.LowBatteryWarning,
                Apply = on => MqttCommandVerdict.Accept(() => set.SetLowBatteryWarning(on)),
            },
            new MqttNumber
            {
                EntityId = LowBatteryLevel, Name = "Notify low battery level", Group = MqttPublishGroups.Notifications,
                Description = "The charge level that triggers the low battery notification.",
                Category = MqttEntityCategory.Config, Unit = "%", Icon = "mdi:battery-low",
                Min = SettingRanges.LowBatteryMin, Max = SettingRanges.LowBatteryMax,
                Mode = MqttNumberMode.Box, Debounce = MqttConnection.ReflectDebounce,
                Read = () => surface()?.LowBatteryLevel,
                Apply = value => MqttCommandVerdict.Accept(() => set.SetLowBatteryLevel(Whole(value))),
            },
            new MqttSwitch
            {
                EntityId = HighBatteryWarning, Name = "Notify high battery", Group = MqttPublishGroups.Notifications,
                Description = "Shows a notification once when the battery rises to the high battery level, and again only after it drops back below.",
                Category = MqttEntityCategory.Config, Icon = "mdi:battery-alert-variant",
                Debounce = MqttConnection.ReflectDebounce,
                Read = () => surface()?.HighBatteryWarning,
                Apply = on => MqttCommandVerdict.Accept(() => set.SetHighBatteryWarning(on)),
            },
            new MqttNumber
            {
                EntityId = HighBatteryLevel, Name = "Notify high battery level", Group = MqttPublishGroups.Notifications,
                Description = "The charge level that triggers the high battery notification.",
                Category = MqttEntityCategory.Config, Unit = "%", Icon = "mdi:battery-high",
                Min = SettingRanges.HighBatteryMin, Max = SettingRanges.HighBatteryMax,
                Mode = MqttNumberMode.Box, Debounce = MqttConnection.ReflectDebounce,
                Read = () => surface()?.HighBatteryLevel,
                Apply = value => MqttCommandVerdict.Accept(() => set.SetHighBatteryLevel(Whole(value))),
            },
            new MqttSwitch
            {
                EntityId = DrainWarning, Name = "Notify standby drain", Group = MqttPublishGroups.Notifications,
                Description = "Shows a notification when the battery drains faster than the set rate while the computer is off.",
                Category = MqttEntityCategory.Config, Icon = "mdi:battery-clock",
                Debounce = MqttConnection.ReflectDebounce,
                Read = () => surface()?.DrainWarning,
                Apply = on => MqttCommandVerdict.Accept(() => set.SetDrainWarning(on)),
            },
            new MqttNumber
            {
                EntityId = DrainRate, Name = "Notify standby drain rate", Group = MqttPublishGroups.Notifications,
                Description = "Percentage points of charge lost per hour while the computer is off that trigger the drain notification.",
                Category = MqttEntityCategory.Config, Unit = "%/h", Icon = "mdi:speedometer-slow",
                Min = SettingRanges.DrainRateMin, Max = SettingRanges.DrainRateMax,
                Mode = MqttNumberMode.Box, Debounce = MqttConnection.ReflectDebounce,
                Read = () => surface()?.DrainRate,
                Apply = value => MqttCommandVerdict.Accept(() => set.SetDrainRate(Whole(value))),
            },

            // ── Network ──────────────────────────────────────────────────────────────────────────
            // The three adapter readings describe the physical NIC the detection resolved to, never
            // the tunnel or virtual switch above it.
            new MqttSwitch
            {
                EntityId = NetworkProfiles, Name = "Network profiles", Group = MqttPublishGroups.Network,
                Description = "Applies a preset automatically when the detected network location changes.",
                Category = MqttEntityCategory.Config, Icon = "mdi:map-marker-radius",
                Debounce = MqttConnection.ReflectDebounce,
                Read = () => surface()?.NetworkProfilesEnabled,
                Apply = on => MqttCommandVerdict.Accept(() => set.SetNetworkProfiles(on, NetworkProfiles)),
            },
            new MqttSelect
            {
                EntityId = UnknownNetworkPreset, Name = "Network fallback preset",
                Description = "Preset applied when the current network matches no profile; Do nothing leaves the thresholds as they are.",
                Group = MqttPublishGroups.Network, Category = MqttEntityCategory.Config,
                Icon = "mdi:map-marker-question", Debounce = MqttConnection.ReflectDebounce,
                // The sentinel leads, so the picker always has at least one option and "stay put"
                // is a choice rather than an absence.
                Options = () => [PresetEditValidator.UnknownNetworkSentinel, .. set.PresetNames()],
                Read = () => surface()?.UnknownNetworkPreset,
                Apply = name => MqttCommandVerdict.Accept(() => set.SetUnknownNetworkPreset(
                    string.Equals(name, PresetEditValidator.UnknownNetworkSentinel, StringComparison.Ordinal)
                        ? null
                        : name)),
            },
            new MqttSensor
            {
                EntityId = NetworkAdapterAlias, Name = "Network adapter alias", Group = MqttPublishGroups.Network,
                Description = "Windows' own name for the adapter the network location was detected on, such as Ethernet or Wi-Fi.",
                Category = MqttEntityCategory.Diagnostic, Icon = "mdi:lan-connect",
                Read = () => Known(surface()?.NetworkAlias),
            },
            new MqttSensor
            {
                EntityId = NetworkIpAddress, Name = "Network IP address", Group = MqttPublishGroups.Network,
                Description = "The address the computer holds on the adapter the network location was detected on.",
                Category = MqttEntityCategory.Diagnostic, Icon = "mdi:ip-network",
                Read = () => Known(surface()?.NetworkIpAddress),
            },
            new MqttSensor
            {
                EntityId = NetworkAdapterName, Name = "Network adapter", Group = MqttPublishGroups.Network,
                Description = "Hardware name of the physical adapter the network location was detected on, never a tunnel or virtual switch above it.",
                Category = MqttEntityCategory.Diagnostic, Icon = "mdi:expansion-card",
                Read = () => Known(surface()?.NetworkAdapterName),
            },
            new MqttSensor
            {
                EntityId = NetworkProfileMatched, Name = "Network profile", Group = MqttPublishGroups.Network,
                Description = "The profile the current network matches, or No profile matched when it matches none.",
                Category = MqttEntityCategory.Diagnostic, Icon = "mdi:map-marker-check",
                // Matched nothing is a reading, not an absence, so it publishes the literal rather
                // than falling through to the reset one.
                Read = () => surface() is { } v ? v.MatchedNetworkProfile ?? SurfaceReader.NoProfile : null,
            },
            new MqttBinarySensor
            {
                EntityId = NetworkWakeReady, Name = "Network wake ready", Group = MqttPublishGroups.Network,
                Description = "On when Windows lists a wired adapter that can wake the computer and it is on mains power.",
                Icon = "mdi:lan-pending",
                Read = () => surface()?.NetworkWakeReady,
            },

            // ── App diagnostics ──────────────────────────────────────────────────────────────────
            // The startup delay is a real setting, not internal bookkeeping, so it is writable; the
            // downtime gap is the borderline one, published because it changes what the app records
            // rather than only how a window looks.
            new MqttSensor
            {
                EntityId = AppVersion, Name = "App version", Group = MqttPublishGroups.AppDiagnostics,
                Description = "The ChargeKeeper version running on this computer.",
                Category = MqttEntityCategory.Diagnostic, Icon = "mdi:tag-outline",
                Read = () => surface()?.AppVersion,
            },
            new MqttNumber
            {
                EntityId = StartupDelay, Name = "App startup delay", Group = MqttPublishGroups.AppDiagnostics,
                Description = "Seconds to wait after sign-in before ChargeKeeper initialises; 0 means no delay.",
                Category = MqttEntityCategory.Config, Unit = "s", Icon = "mdi:clock-start",
                Min = SettingRanges.StartupDelayMin, Max = SettingRanges.StartupDelayMax,
                Mode = MqttNumberMode.Box, Debounce = MqttConnection.ReflectDebounce,
                Read = () => surface()?.StartupDelaySeconds,
                Apply = value => MqttCommandVerdict.Accept(() => set.SetStartupDelay(Whole(value))),
            },
            new MqttSelect
            {
                EntityId = IconMode, Name = "App tray icon style", Group = MqttPublishGroups.AppDiagnostics,
                Description = "How the battery level is drawn in the system tray: a ring, a number or the brand mark.",
                Category = MqttEntityCategory.Config, Icon = "mdi:image-outline",
                Debounce = MqttConnection.ReflectDebounce,
                Options = () => IconModeOptions,
                Read = () => surface()?.IconMode.ToString(),
                // The option list is the enum's own member names, so a value that reached Accept
                // parses; the guard is against a member removed from the enum but left in the list.
                Apply = name => Enum.TryParse<TrayIconMode>(name, ignoreCase: true, out var mode)
                                && Enum.IsDefined(mode)
                    ? MqttCommandVerdict.Accept(() => set.SetIconMode(mode))
                    : MqttCommandVerdict.NotAnOption($"'{name}' is not a tray icon style."),
            },
            new MqttNumber
            {
                EntityId = DowntimeGap, Name = "App downtime gap threshold", Group = MqttPublishGroups.AppDiagnostics,
                Description = "How long a gap in the samples must be before the history graph shows it as a break; 0 means none.",
                Category = MqttEntityCategory.Config, Unit = "min", Icon = "mdi:chart-timeline-variant",
                Min = SettingRanges.DowntimeGapMin, Max = SettingRanges.DowntimeGapMax,
                Mode = MqttNumberMode.Box, Debounce = MqttConnection.ReflectDebounce,
                Read = () => surface()?.DowntimeGapMinutes,
                Apply = value => MqttCommandVerdict.Accept(() => set.SetDowntimeGap(Whole(value))),
            },

            new MqttSensor
            {
                EntityId = AppStatusMessage, Name = "App status", Group = MqttPublishGroups.AppDiagnostics,
                Description = "The latest thing ChargeKeeper reports, with no value after one minute.",
                Category = MqttEntityCategory.Diagnostic, Icon = "mdi:message-text-outline",
                Read = () => surface()?.AppStatus,
            },
            new MqttButton
            {
                EntityId = UpdateNow, Name = "App update now", Group = MqttPublishGroups.AppDiagnostics,
                Description = "Installs a newer ChargeKeeper release if there is one; App status shows the outcome.",
                Icon = "mdi:update",
                Press = () => MqttCommandVerdict.Accept(() => set.UpdateNow(UpdateNow)),
            },
            new MqttButton
            {
                EntityId = ComputerRestart, Name = "Screen computer restart", Group = MqttPublishGroups.Screen,
                Description = "Restarts the computer; an application with unsaved work can stop it.",
                Icon = "mdi:restart",
                Press = () =>
                {
                    // Taken at receipt, not when the command worker gets to it.
                    long receivedAt = Environment.TickCount64;
                    return MqttCommandVerdict.Accept(ct => set.RestartComputer(ComputerRestart, receivedAt, ct));
                },
            },

            // What the application itself is doing, and what the platform told it. Seven readings,
            // no commands: a receiver watches them, and every one of them moves on its own.
            MqttEnumSensor.Of(
                LastChange, "App last change",
                "The latest lid or keep-awake change ChargeKeeper recorded, such as a wait ending on the battery target.",
                MqttPublishGroups.AppDiagnostics,
                MqttEntityCategory.Diagnostic, "mdi:history",
                AppChangeLog.Words,
                () => surface()?.LastChange is { } change ? AppChangeLog.Label(change) : null),
            new MqttSensor
            {
                // Sorts immediately below the change it timestamps, whose name it extends.
                EntityId = LastChangeTime, Name = "App last change time",
                Description = "When the latest lid or keep-awake change was recorded, with no value until one happens after start.",
                Group = MqttPublishGroups.AppDiagnostics,
                Category = MqttEntityCategory.Diagnostic, DeviceClass = "timestamp",
                // A timestamp sensor wants a full ISO 8601 instant with an offset; nothing recorded
                // this session means no value at all.
                Read = () => surface()?.LastChangeAt?.ToString("o", CultureInfo.InvariantCulture),
            },

            // The lid event as an observation, as against the change it produced. A receiver keeps
            // history at a resolution the log has to be trawled for, and correlates it against a
            // dock, a monitor or a person at a keyboard on its own. Only what the switch reported
            // reaches the broker; the idle reading beside it is a per-event fact, not a live state.
            MqttEnumSensor.Of(
                LastLidEvent, "App last lid event",
                "What the lid switch last reported, including repeats and the state Windows delivers when ChargeKeeper starts listening.",
                MqttPublishGroups.AppDiagnostics,
                MqttEntityCategory.Diagnostic, "mdi:laptop-off",
                LidEventLog.Words,
                () => surface()?.LastLidEvent is { } kind ? LidEventLog.Label(kind) : null,
                () => s.Capabilities().LidClose),
            new MqttSensor
            {
                // Sorts immediately below the event it timestamps, whose name it extends.
                EntityId = LastLidEventTime, Name = "App last lid event time",
                Description = "When the lid switch last reported anything.",
                Group = MqttPublishGroups.AppDiagnostics,
                Category = MqttEntityCategory.Diagnostic, DeviceClass = "timestamp",
                Include = () => s.Capabilities().LidClose,
                Read = () => surface()?.LastLidEventAt?.ToString("o", CultureInfo.InvariantCulture),
            },
            MqttEnumSensor.Of(
                LidWait, "App lid-close wait",
                "What a wait with the lid shut is waiting for: idle while the lid is open, off while lid handling is switched off.",
                MqttPublishGroups.AppDiagnostics,
                MqttEntityCategory.Diagnostic, "mdi:laptop",
                LidWaitStates.Words,
                () => surface() is { } v ? LidWaitStates.Label(v.LidWait) : null,
                () => s.Capabilities().LidClose),
            new MqttSensor
            {
                // The wait's own clock, not the setting: absent whenever no timer is running, so a
                // machine sitting at rest reports nothing rather than a countdown of zero. A
                // countdown, not the state it belongs to: it sorts in Sensors, apart from the
                // Diagnostic "App lid-close wait" above, so its name carries "lid-close wait" in
                // full rather than trailing off with a bare "remaining".
                EntityId = LidWaitRemaining, Name = "App lid-close wait countdown",
                Description = "Minutes left before the computer sleeps with the lid shut, with no value while no timer is running.",
                Group = MqttPublishGroups.AppDiagnostics,
                Category = MqttEntityCategory.Primary, DeviceClass = "duration", Unit = "min",
                Icon = "mdi:timer-sand",
                Include = () => s.Capabilities().LidClose,
                Read = () => MqttPayload.Number((long?)surface()?.LidWaitRemainingMinutes),
            },
            new MqttSensor
            {
                // Kept apart from the lid countdown above: releasing the hold is not the same event
                // as sleeping the machine, and a session with no clock expiry counts down to
                // nothing at all. Sorts in Sensors rather than Diagnostic, so the name spells out
                // "keep-awake hold" itself instead of relying on a neighbouring entity for context.
                EntityId = KeepAwakeHoldRemaining, Name = "App keep-awake hold countdown",
                Description = "Minutes left in the running keep-awake session, with no value while none runs or it has no end time.",
                Group = MqttPublishGroups.AppDiagnostics,
                Category = MqttEntityCategory.Primary, DeviceClass = "duration", Unit = "min",
                Icon = "mdi:coffee-outline",
                Read = () => MqttPayload.Number((long?)surface()?.KeepAwakeRemainingMinutes),
            },
        ]);
    }

    /// <summary>The Smart Charge gate, one place. A machine with no charge-limit interface announces
    /// no Smart Charge entity at all; one with the discrete BIOS modes keeps the on/off switch but not
    /// the percentages, the preset picker or the one-shot override, none of which it can honour.</summary>
    /// <remarks>Reads the capability through the source, so a vendor read that throws propagates as a
    /// throw and the announcement keeps whatever the record already says.</remarks>
    internal static bool SmartChargeGate(MqttEntitySources sources, string entityId) =>
        sources.Capabilities().SmartCharge switch
        {
            SmartChargeSurface.Hidden  => false,
            SmartChargeSurface.Numeric => true,
            _                          => entityId == SmartCharge,
        };

    /// <summary>An inbound number as the whole one every ChargeKeeper setting is. Already inside the
    /// entity's declared bounds by the time it arrives, so this only drops a fractional part a
    /// receiver's own control could not have produced.</summary>
    private static int Whole(double value) => (int)Math.Round(value);

    /// <summary>A reading, or null when there is nothing to report. An empty string is an absent
    /// value for every one of these, not a value of its own, and a receiver ignores an empty payload
    /// on a sensor — so it has to reach the entity as null and go out as the reset literal.</summary>
    private static string? Known(string? value) => string.IsNullOrEmpty(value) ? null : value;
}
