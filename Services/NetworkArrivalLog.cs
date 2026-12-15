namespace ChargeKeeper.Services;

/// <summary>
/// One log line on arriving at a network a profile matches, naming the profile and what it carries,
/// ahead of the lines each reaction writes for itself. Subscribes before every other reaction to a
/// location change, so the line lands above theirs.
/// </summary>
internal static class NetworkArrivalLog
{
    private static int _started;

    /// <summary>Called once at startup, before any other <see cref="NetworkLocationService.LocationChanged"/>
    /// subscriber: an event's handlers run in the order they subscribed.</summary>
    public static void Start()
    {
        if (Interlocked.Exchange(ref _started, 1) == 1) return;
        NetworkLocationService.LocationChanged += OnLocationChanged;
    }

    private static void OnLocationChanged(NetworkLocation location)
    {
        string? line = SettingsService.Read(s => s.FindNetworkRule(location) is { } rule ? Describe(s, rule) : null);
        if (line is not null) AppLog.Info(line);
    }

    /// <summary>Writes the line for a settled reading that matches no profile, and nothing for one that
    /// does. Never throws: a log line must not cost the reading it describes.</summary>
    internal static void LogUnmatched(NetworkLocation location, NetworkAdapterInfo adapter, bool changed)
    {
        try
        {
            string? line = SettingsService.Read(s =>
                s.FindNetworkRule(location) is null ? DescribeUnmatched(s, location, adapter, changed) : null);
            if (line is not null) AppLog.Info(line);
        }
        catch { }
    }

    /// <summary>The line for a reading no profile matches: what the matcher saw, then what follows
    /// from it. The key reads as the Settings "Matches" line does.</summary>
    internal static string DescribeUnmatched(
        AppSettings settings, NetworkLocation location, NetworkAdapterInfo adapter, bool changed)
    {
        string outcome;
        if (location.IsEmpty)
            outcome = "no network was detected, so nothing changes";
        else if (!changed)
            outcome = "nothing changes";
        else if (!settings.NetworkProfilesEnabled)
            outcome = "network profiles are switched off, so nothing changes";
        else if (settings.PresetById(settings.UnknownNetworkPresetId) is { } fallback)
            outcome = $"the fallback Smart Charge preset '{fallback.Name}' ({fallback.Start}/{fallback.Stop}) applies";
        else
            outcome = "no fallback preset is set, so nothing changes";

        var seen = new List<string>();
        if (adapter.Alias is { } alias) seen.Add($"adapter '{alias}'");
        if (!location.IsEmpty)
            seen.Add(NetworkLocationService.DescribeMatchKey(location.AdapterMac, location.IpCidr, location.IsMobile));
        if (adapter.IpAddress is { } address) seen.Add($"address {address}");
        if (adapter.Gateway is { } gateway) seen.Add($"gateway {gateway}");

        string saw = seen.Count > 0 ? string.Join(" · ", seen) : "nothing resolved";
        return $"No network profile matched ({saw}): {outcome}";
    }

    /// <summary>The line for arriving where <paramref name="rule"/> matches. Lists what will actually
    /// happen: the preset and the hold only while network profiles are switched on, and only the
    /// scripts the runner would start.</summary>
    internal static string Describe(AppSettings settings, NetworkLocationRule rule)
    {
        var parts = new List<string>();
        bool presetOrHold = rule.PresetId.Length > 0 || rule.KeepAwakeHere;

        if (presetOrHold && !settings.NetworkProfilesEnabled)
            parts.Add("network profiles are switched off, so no preset or keep-awake applies");
        else
        {
            if (rule.PresetId.Length > 0)
                parts.Add(settings.PresetById(rule.PresetId) is { } preset
                    ? $"Smart Charge preset '{preset.Name}' ({preset.Start}/{preset.Stop})"
                    : "a Smart Charge preset that does not exist, so none is applied");
            if (rule.KeepAwakeHere)
                parts.Add("keep-awake until the network changes");
        }

        var known = settings.NetworkLocationRules.Select(r => r.Id).ToList();
        foreach (var script in ScriptTriggerPolicy.Matching(settings.Scripts, ScriptTrigger.NetworkJoined, rule.Id, known))
            parts.Add($"script '{script.DisplayName}' on joining");

        string carries = parts.Count > 0 ? string.Join("; ", parts) : "nothing is configured for it";
        return $"Network profile '{NetworkProfiles.NameOf(rule)}' matched: {carries}";
    }
}
