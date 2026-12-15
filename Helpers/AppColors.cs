using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;
using ZeroZero.Brand.Core;

namespace ChargeKeeper.Helpers;

/// <summary>
/// Shared colour constants and pre-allocated brushes. Centralises magic hex values and avoids
/// allocating new brush objects on every UI refresh.
/// </summary>
internal static class AppColors
{
    // SteelBlue is the app's primary "active/positive" accent: charging glyph, active badges,
    // selected controls, the history graph's SoC line. The gauge palette bytes live in GaugePalette,
    // shared with the GDI+ tray-icon renderer, which cannot use Windows.UI.Color.
    internal static readonly Color SteelBlue   = FromPacked(GaugePalette.SteelBlue);
    internal static readonly Color Orange      = Color.FromArgb(255, 0xFF, 0x8C, 0x00);
    internal static readonly Color Grey        = Color.FromArgb(255, 0x9E, 0x9E, 0x9E);
    internal static readonly Color Amber       = FromPacked(GaugePalette.Amber);   // brand amber
    // The full/idle status glyph. Reads its value from the studio palette; the literal that stood
    // here was #36b0e6, close enough to pass by eye and not the brand blue.
    internal static readonly Color Blue        = FromPacked(GaugePalette.FromHex(Brand.ColorBlue));

    /// <summary>A packed 0xAARRGGBB value from <see cref="GaugePalette"/> as a WinUI colour.</summary>
    internal static Color FromPacked(uint argb) => Color.FromArgb(
        (byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

    /// <summary>The reverse, for the palette maths that works in packed bytes.</summary>
    internal static uint ToPacked(Color c) =>
        ((uint)c.A << 24) | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;

    // Battery status glyph (gauge centre).
    internal static readonly SolidColorBrush StatusChargingBrush    = new(SteelBlue);  // charging  ▲
    internal static readonly SolidColorBrush StatusIdleBrush        = new(Blue);       // full/idle ●
    internal static readonly SolidColorBrush StatusDischargingBrush = new(Amber);      // draining  ▼
    internal static readonly SolidColorBrush StatusUnknownBrush     = new(Grey);       // none / —

    // Badge backgrounds (semi-transparent fills).
    internal static readonly SolidColorBrush BadgeActiveBrush =
        new(Color.FromArgb(20, SteelBlue.R, SteelBlue.G, SteelBlue.B));

    // Fully transparent: an off badge carries no tint at all. BadgeBorderBrush below draws the
    // rounded-rectangle outline that keeps its edges legible against the Mica backdrop once the
    // tint is gone.
    internal static readonly SolidColorBrush BadgeInactiveBrush = new(Microsoft.UI.Colors.Transparent);

    // Reuses the app's hairline colour (DividerStrokeColorDefaultBrush / ControlStrokeColorDefaultBrush
    // in App.xaml, both #1a2840) rather than a new brush, so the badge outline matches every other
    // stroke in the chrome. Also the dimmed preset chips' border, for the same reason.
    internal static readonly SolidColorBrush BadgeBorderBrush = new(Color.FromArgb(255, 0x1A, 0x28, 0x40));

    // A dimmed preset chip's text, while its badge's own switch is off. Matches
    // TextFillColorTertiaryBrush in App.xaml (#748ba5) rather than a new value.
    internal static readonly SolidColorBrush ChipMutedForegroundBrush = new(Color.FromArgb(255, 0x74, 0x8B, 0xA5));

    // An active badge whose state is costing battery. Same weight as BadgeActiveBrush so it reads as
    // "on", with only the hue carrying the warning.
    internal static readonly SolidColorBrush BadgeCostlyBrush =
        new(Color.FromArgb(20, Amber.R, Amber.G, Amber.B));

    // ~3x more opaque than BadgeActiveBrush: at 8 % a 34 px selected button is too faint to read.
    internal static readonly SolidColorBrush TimeScaleSelectedBrush =
        new(Color.FromArgb(60, SteelBlue.R, SteelBlue.G, SteelBlue.B));

    // The Settings preset rows' "in use" marker (PresetRows.ApplyActiveResources) — the dashboard's
    // own preset chips take TimeScaleSelectedBrush instead, matching the Lid delay chips (#207). A
    // tint will not do here: even at 24 % SteelBlue composites to a near-black grey against the
    // studio surfaces, so the marker takes the accent solid. SteelBlue is a LIGHT accent (relative
    // luminance 0.40), which makes black the legible label colour on it (~9:1) in either theme,
    // where white would reach only 2.3:1.
    internal static readonly SolidColorBrush AccentBrush   = new(SteelBlue);
    internal static readonly SolidColorBrush OnAccentBrush = new(Microsoft.UI.Colors.Black);

    // The charge-limit tone the chrome reuses. The gauge arc itself takes no brush from here: its
    // colour is continuous, so the dashboard samples GaugePalette and repaints one owned brush.
    internal static readonly Color Terracotta = FromPacked(GaugePalette.Terracotta);  // dusty terracotta

    // History graph series: one fixed accent each, not a level-based switch, which read as a
    // traffic light next to the red/green min-max markers. SoC and Limit reuse the dashboard's own
    // SteelBlue and Terracotta.
    internal static readonly SolidColorBrush HistorySocBrush   = new(SteelBlue);
    internal static readonly SolidColorBrush HistoryLimitBrush = new(Terracotta);
    internal static readonly SolidColorBrush HistoryPowerBrush = new(FromPacked(GaugePalette.Lavender));

    // Self-measurement graph series. Two tones already in the gauge palette, deliberately NOT the
    // three the battery history uses, so the two graphs cannot be mistaken for one another at a
    // glance. Sage reads as load, steel is the app accent and carries the slower memory line.
    internal static readonly SolidColorBrush PerformanceProcessorBrush =
        new(FromPacked(GaugePalette.SageGreen));
    internal static readonly SolidColorBrush PerformanceMemoryBrush = new(SteelBlue);

    // Brand orange: used by no other series on that plot, and warm against the sage and steel lines.
    internal static readonly SolidColorBrush PerformanceTemperatureBrush =
        new(FromPacked(GaugePalette.FromHex(Brand.ColorOrange)));

    // Gradient fill under the processor line, on the same terms as the SoC fill above.
    internal static readonly LinearGradientBrush PerformanceProcessorFillBrush =
        BuildFadeBrush(FromPacked(GaugePalette.SageGreen));

    // Terracotta, not the vivid Orange, so the pop-out trigger matches the dashboard's orange tint.
    internal static readonly SolidColorBrush ExpandGlyphBrush = new(Terracotta);
    internal static readonly SolidColorBrush ExpandGlyphBackgroundBrush =
        new(Color.FromArgb(34, Terracotta.R, Terracotta.G, Terracotta.B));

    // Gradient fill under the SoC line: SteelBlue fading to fully transparent.
    internal static readonly LinearGradientBrush HistorySocFillBrush = BuildFadeBrush(SteelBlue);

    private static LinearGradientBrush BuildFadeBrush(Color c) => new()
    {
        StartPoint = new Point(0, 0),
        EndPoint   = new Point(0, 1),
        GradientStops =
        {
            new GradientStop { Color = c, Offset = 0.0 },
            new GradientStop { Color = Color.FromArgb(0, c.R, c.G, c.B), Offset = 1.0 },
        },
    };
}
