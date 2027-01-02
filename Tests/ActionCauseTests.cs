using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace ChargeKeeper.Tests;

/// <summary>
/// One guard on the convention: an action that changes the machine or the stored settings names
/// what caused it. The defect it exists to catch is a line reading "preset 'Travel' applied" with
/// nothing saying that a network rule matched — accurate, and no use to the person reading it.
/// </summary>
public class ActionCauseTests
{
    /// <summary>
    /// The actions that change the machine's state or the stored settings, by the file that declares
    /// each and the method's own name. A hand-kept list, because "changes the machine" is not
    /// something a regular expression can recognise — a reader needs no cause, and telling the two
    /// apart is a judgement.
    /// </summary>
    private static readonly (string File, string Method)[] _actions =
    [
        ("Services/ChargeControlService.cs",   "SetSmartChargeEnabled"),
        ("Services/ChargeControlService.cs",   "SetExplicitThresholds"),
        ("Services/ChargeControlService.cs",   "ApplyPreset"),
        ("Services/ChargeThresholdService.cs", "SetThresholds"),
        ("Services/TravelOverrideService.cs",  "Activate"),
        ("Services/TravelOverrideService.cs",  "Cancel"),
        ("Services/TravelOverrideService.cs",  "Lift"),
        ("Services/TravelOverrideService.cs",  "SwitchOff"),
        ("Services/ChargeByTimeService.cs",    "Arm"),
        ("Services/TravelOverrideService.cs",  "ApplyExplicitThresholds"),
        ("Services/KeepAwakeService.cs",       "Activate"),
        ("Services/KeepAwakeService.cs",       "Deactivate"),
        ("Services/LidDelayService.cs",        "SetEnabled"),
        ("Services/LidDelayService.cs",        "SetTimeEnabled"),
        ("Services/LidDelayService.cs",        "SetDischargeEnabled"),
        ("Services/LidDelayService.cs",        "SetDelayMinutes"),
        ("Services/LidDelayService.cs",        "SetDischargePercent"),
        ("Services/BatterySleepPark.cs",       "Park"),
        ("Services/BatterySleepPark.cs",       "Restore"),
        ("Services/ScreenBrightnessService.cs", "Set"),
        ("Services/ScreenBrightnessService.cs", "Restore"),
        ("Services/ScriptRunner.cs",           "Start"),
        ("Services/ChargeControlService.cs",   "SetMode"),
        ("Services/NetworkProfiles.cs",        "SetEnabled"),
        ("Services/AutomaticLogon.cs",         "SwitchOn"),
        ("Services/AutomaticLogon.cs",         "SwitchOff"),
        ("Services/ScreenCameraService.cs",    "Restart"),
        ("Services/AppUpdates.cs",             "UpdateNowAsync"),
    ];

    /// <summary>
    /// Every one of them declares the cause. A parameter rather than something ambient, so a call
    /// site that has not decided cannot compile, and so the omission is visible by reading the code
    /// instead of by reading a log that turned out to be missing the answer.
    /// </summary>
    [Fact]
    public void EveryActionThatChangesTheMachine_TakesItsCause()
    {
        List<string> missing = [];

        foreach (var (file, method) in _actions)
        {
            string source = File.ReadAllText(RepoFiles.Find(file));

            // Declarations, not calls. Three things make the difference: the four-space indent, which
            // is the file's own type rather than a nested helper; the access modifier on the same
            // line as the name; and no opening bracket between the two, without which a call in an
            // expression body — `StartInWindowsPowerShell(…) => WindowsPowerShell.Start(…)` — reads
            // as a second declaration of Start. The parameter list alone may wrap.
            var declarations = Regex.Matches(
                source,
                @"(?m)^    (?:public|internal|private|protected)[^;(\r\n]*?\b"
                    + Regex.Escape(method) + @"\s*\(([^)]*)\)");

            if (declarations.Count == 0)
            {
                missing.Add($"{file}:{method} — no declaration found");
                continue;
            }

            // Every overload, not merely the first: one that still takes no cause is a route round
            // the convention, and it is the one a call site under pressure reaches for.
            foreach (Match declaration in declarations)
                if (!declaration.Groups[1].Value.Contains("ActionCause", StringComparison.Ordinal))
                    missing.Add($"{file}:{method}");
        }

        Assert.Empty(missing);
    }
}
