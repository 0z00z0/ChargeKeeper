using ChargeKeeper.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ChargeKeeper.UI;

// Asked from the application only; a command over MQTT opens nothing.
internal static class CameraWakeDialogs
{
    /// <summary>What follows switching Camera wake from a window.</summary>
    public static async Task AfterSwitchAsync(XamlRoot root, bool on, ActionCause cause)
    {
        try
        {
            var standby = ScreenCameraService.Standby;
            if (!on)
            {
                if (!standby.IsChosen || standby.State is RunScreenOffState.NoModernStandby or RunScreenOffState.Unreadable)
                    return;
                if (!await AskAsync(root, "Go back to Sleep?", "Keep running is still selected.", "Yes", "No")) return;
                ScreenCameraService.SetRunWithScreenOff(false, cause);
            }

            if (!ModernStandbySwitch.IsPending(standby.State)) return;
            if (await AskAsync(root, "Restart to finish?", "The change takes effect after a restart.", "Restart now", "Later"))
                ScreenCameraService.Restart(cause);
        }
        // Also reached when another dialog is already open in the window.
        catch (Exception ex) { AppLog.Error("CameraWakeDialogs.AfterSwitchAsync", ex); }
    }

    private static async Task<bool> AskAsync(XamlRoot root, string title, string text, string yes, string no) =>
        await new ContentDialog
        {
            XamlRoot = root,
            RequestedTheme = ElementTheme.Dark,
            Title = title,
            Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = yes,
            CloseButtonText = no,
        }.ShowAsync() == ContentDialogResult.Primary;
}
