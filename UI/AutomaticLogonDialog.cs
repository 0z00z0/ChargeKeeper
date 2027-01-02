using ChargeKeeper.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ChargeKeeper.UI;

// The password lives in the field from the press to the end of storing, and in nothing else.
internal static class AutomaticLogonDialog
{
    /// <summary>True once automatic logon is stored. A refused password keeps the dialog open.</summary>
    public static async Task<bool> ShowAsync(XamlRoot root, string account, ActionCause cause)
    {
        var password = new PasswordBox { Header = "Account password", Description = "The PIN cannot be used." };
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            RequestedTheme = ElementTheme.Dark,
            Title = "Automatic logon",
            Content = new StackPanel
            {
                Spacing = 12,
                Children =
                {
                    new TextBlock
                    {
                        Text = "Anyone who starts this computer gets in without a code. Windows stores the password "
                               + "encrypted, but administrators on this computer can extract it.",
                        TextWrapping = TextWrapping.Wrap,
                    },
                    new TextBlock { Text = account, TextWrapping = TextWrapping.Wrap },
                    password,
                    error,
                },
            },
            PrimaryButtonText = "Switch on",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
        };

        Task<LogonResult>? storing = null;
        dialog.PrimaryButtonClick += async (_, args) =>
        {
            var deferral = args.GetDeferral();
            try
            {
                dialog.IsPrimaryButtonEnabled = false;
                string typed = password.Password;
                storing = Task.Run(() => AutomaticLogon.Live.SwitchOn(typed, cause));
                var result = await storing;
                if (result.Kind == LogonResultKind.Done) return;

                args.Cancel = true;
                error.Text = result.Kind switch
                {
                    LogonResultKind.WrongPassword => "The password is wrong.",
                    LogonResultKind.EmptyPassword => "An account without a password cannot be used.",
                    LogonResultKind.CheckFailed   => "Windows could not check the password.",
                    LogonResultKind.StoreFailed   => $"Automatic logon could not be stored (error {result.Error}).",
                    _                             => "Automatic logon cannot be switched on.",
                };
                error.Visibility = Visibility.Visible;
            }
            catch (Exception ex)
            {
                args.Cancel = true;
                // The number alone: no exception text from this path reaches the log.
                AppLog.Info($"Automatic logon failed with error {ex.HResult}{cause.Clause}");
            }
            finally
            {
                password.Password = string.Empty;
                dialog.IsPrimaryButtonEnabled = true;
                deferral.Complete();
            }
        };

        try
        {
            await dialog.ShowAsync();
            // A check still running when the dialog closed decides the outcome.
            return storing is not null && (await storing).Kind == LogonResultKind.Done;
        }
        finally { password.Password = string.Empty; }
    }
}
