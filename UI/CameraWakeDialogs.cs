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
            // Read after the switch, which sets the override that decides how 0 and no value count.
            else if (WindowsLockSetting.Live.Read() == WindowsLock.Locks) await ConfirmLockOffAsync(root, cause);

            if (!ModernStandbySwitch.IsPending(standby.State)) return;
            if (await AskAsync(root, "Restart to finish?", "The change takes effect after a restart.", "Restart now", "Later"))
                ScreenCameraService.Restart(cause);
        }
        // Also reached when another dialog is already open in the window.
        catch (Exception ex) { AppLog.Error("CameraWakeDialogs.AfterSwitchAsync", ex); }
    }

    /// <summary>The warning line and its button, on both camera surfaces.</summary>
    public static void ShowLockWarning(TextBlock text, Button button, bool wake)
    {
        var state = wake ? WindowsLockSetting.Live.Read() : WindowsLock.None;
        text.Text = state switch
        {
            WindowsLock.Locks   => "Windows asks for a code after the screen goes off.",
            WindowsLock.Managed => "A policy locks this computer after the screen goes off.",
            _                   => string.Empty,
        };
        text.Visibility   = state == WindowsLock.None ? Visibility.Collapsed : Visibility.Visible;
        button.Visibility = state == WindowsLock.Locks ? Visibility.Visible : Visibility.Collapsed;
    }

    public static async Task SwitchOffLockAsync(XamlRoot root, ActionCause cause)
    {
        try { await ConfirmLockOffAsync(root, cause); }
        catch (Exception ex) { AppLog.Error("CameraWakeDialogs.SwitchOffLockAsync", ex); }
    }

    private static async Task ConfirmLockOffAsync(XamlRoot root, ActionCause cause)
    {
        if (!await AskAsync(root, "Switch off the lock?", "Anyone with access to the computer then gets in without a code.",
                            "Switch off", "Cancel")) return;
        WindowsLockSetting.Live.SwitchOff(cause);
        ScreenCameraService.Refresh();
    }

    internal static async Task<bool> AskAsync(XamlRoot root, string title, string text, string yes, string no) =>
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
