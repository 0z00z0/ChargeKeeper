using System.ComponentModel;
using System.Security.Principal;
using ChargeKeeper.Helpers;
using Microsoft.Win32;

namespace ChargeKeeper.Services;

internal enum LogonAccountKind { Unknown, Local, Microsoft, Work }

internal sealed record LogonAccount(string Sid, string UserName, string DisplayName, LogonAccountKind Kind);

internal sealed record LogonReadings(
    LogonAccount? Account,
    bool RunsAsAccount = true,
    string? Mark = null,
    string? MarkedUserName = null,
    string? AutoAdminLogon = null,
    string? DefaultUserName = null,
    int? HelloOnly = null,
    int? PasswordlessPolicy = null,
    IReadOnlyList<string?>? Notices = null,
    int? SmartCardRequired = null,
    int? DevicePasswordEnabled = null);

internal enum LogonStatus { Off, On, Stopped, Outside }

internal enum LogonBlock { None, Unreadable, OtherAccount, WorkAccount, Notice, Policy, HelloPolicy }

internal readonly record struct LogonState(LogonStatus Status, LogonBlock Block, bool NeedsHelloConsent);

internal enum LogonResultKind { Done, Blocked, EmptyPassword, WrongPassword, CheckFailed, StoreFailed, HelloPolicy }

internal readonly record struct LogonResult(LogonResultKind Kind, int Error = 0);

/// <summary>What automatic logon reads and writes on the computer.</summary>
internal interface IAutomaticLogonSystem
{
    LogonReadings Read();
    string ComputerName { get; }

    /// <summary>One sign-in attempt: the Windows error, 0 for success, and the token's SID.</summary>
    (int Error, string? Sid) CheckPassword(string user, string domain, string password);

    string? ReadWinlogon(string name);

    /// <summary>Null deletes the value.</summary>
    void WriteWinlogon(string name, string? value);

    /// <summary>The stored password. Null deletes it.</summary>
    void StoreSecret(string? password);

    string? Mark { get; set; }
    int? HelloOnlyEarlier { get; set; }
    int? HelloOnly { get; set; }
}

// No line, message or result here carries the password or an account name.
internal sealed class AutomaticLogon(IAutomaticLogonSystem system)
{
    private const int LogonFailure = 1326;
    private const int HelloRequired = 2;

    private const string AutoAdminLogon = "AutoAdminLogon";
    private const string UserName       = "DefaultUserName";
    private const string DomainName     = "DefaultDomainName";
    private const string PlainPassword  = "DefaultPassword";
    private const string LogonCount     = "AutoLogonCount";

    public static AutomaticLogon Live { get; } = new(new WindowsAutomaticLogonSystem());

    // One change at a time: closing the window must not cross a set-up still storing.
    private readonly Lock _gate = new();

    public static LogonState Decide(LogonReadings r)
    {
        var kind = r.Account?.Kind ?? LogonAccountKind.Unknown;
        bool microsoft   = kind == LogonAccountKind.Microsoft;
        bool helloPolicy = microsoft && r.PasswordlessPolicy == 1;
        bool helloOnly   = microsoft && r.HelloOnly == HelloRequired;

        var block =
            r.Account is not null && !r.RunsAsAccount ? LogonBlock.OtherAccount
            : kind == LogonAccountKind.Unknown ? LogonBlock.Unreadable
            : kind == LogonAccountKind.Work ? LogonBlock.WorkAccount
            : r.Notices?.Any(HasText) == true ? LogonBlock.Notice
            : r.SmartCardRequired == 1 || r.DevicePasswordEnabled == 0 ? LogonBlock.Policy
            : helloPolicy ? LogonBlock.HelloPolicy
            : LogonBlock.None;

        bool on = r.AutoAdminLogon == "1";
        var status =
            r.Mark is null ? (on ? LogonStatus.Outside : LogonStatus.Off)
            : on && !helloOnly && string.Equals(r.DefaultUserName, r.MarkedUserName, StringComparison.OrdinalIgnoreCase)
                ? LogonStatus.On
                : LogonStatus.Stopped;

        return new LogonState(status, block, helloOnly && !helloPolicy);
    }

    // An ordinary computer carries a notice value holding only spaces or null characters.
    private static bool HasText(string? notice) =>
        notice is not null && notice.Any(c => c != '\0' && !char.IsWhiteSpace(c));

    public (LogonReadings Readings, LogonState State) Look()
    {
        try
        {
            var readings = system.Read();
            return (readings, Decide(readings));
        }
        catch (Exception ex)
        {
            AppLog.Info($"Automatic logon could not be read: error {Number(ex)}");
            return (new LogonReadings(null), new LogonState(LogonStatus.Off, LogonBlock.Unreadable, false));
        }
    }

    /// <summary>Allows password sign-in where Windows allows only Windows Hello.</summary>
    public LogonResult AllowPasswordSignIn(ActionCause cause)
    {
        lock (_gate)
        {
            var (_, state) = Look();
            if (state.Block != LogonBlock.None || !state.NeedsHelloConsent) return new(LogonResultKind.Blocked);

            try
            {
                // The record first: a change with nothing recorded could not be undone.
                system.HelloOnlyEarlier = system.HelloOnly ?? HelloRequired;
                system.HelloOnly = 0;
                if (system.HelloOnly != 0)
                {
                    PutHelloBack(cause);
                    return new(LogonResultKind.HelloPolicy);
                }
            }
            catch (Exception ex)
            {
                AppLog.Info($"Automatic logon failed with error {Number(ex)}{cause.Clause}");
                PutHelloBack(cause);
                return new(LogonResultKind.StoreFailed, Number(ex));
            }

            AppLog.Info($"The Windows Hello requirement was switched off{cause.Clause}");
            return new(LogonResultKind.Done);
        }
    }

    /// <summary>A set-up that was cancelled or failed: the Windows Hello requirement goes back.</summary>
    public void Abandon(ActionCause cause)
    {
        lock (_gate) PutHelloBack(cause);
    }

    public LogonResult SwitchOn(string password, ActionCause cause)
    {
        lock (_gate)
        {
            var (readings, state) = Look();
            if (readings.Account is not { } account || state.Block != LogonBlock.None
                || state.Status == LogonStatus.Outside || state.NeedsHelloConsent)
                return new(LogonResultKind.Blocked);
            if (password.Length == 0) return new(LogonResultKind.EmptyPassword);

            string computer = system.ComputerName;
            int error;
            string? sid;
            try { (error, sid) = system.CheckPassword(account.UserName, computer, password); }
            catch (Exception ex) { (error, sid) = (Number(ex), null); }

            if (error == LogonFailure) return new(LogonResultKind.WrongPassword, error);
            if (error != 0 || sid != account.Sid)
            {
                AppLog.Info($"Automatic logon failed with error {error}{cause.Clause}");
                return new(LogonResultKind.CheckFailed, error);
            }

            string? earlierUser = null, earlierDomain = null;
            try
            {
                earlierUser   = system.ReadWinlogon(UserName);
                earlierDomain = system.ReadWinlogon(DomainName);

                system.Mark = account.Sid;
                system.StoreSecret(password);
                system.WriteWinlogon(UserName, account.UserName);
                system.WriteWinlogon(DomainName, computer);
                system.WriteWinlogon(PlainPassword, null);
                system.WriteWinlogon(LogonCount, null);
                // Last, so Windows never finds it set beside a half-written account.
                system.WriteWinlogon(AutoAdminLogon, "1");

                if (system.ReadWinlogon(AutoAdminLogon) != "1" || system.ReadWinlogon(UserName) != account.UserName
                    || system.ReadWinlogon(DomainName) != computer)
                    throw new InvalidOperationException("The values did not read back.");

                system.HelloOnlyEarlier = null;
            }
            catch (Exception ex)
            {
                AppLog.Info($"Automatic logon failed with error {Number(ex)}{cause.Clause}");
                Remove();
                Try(() =>
                {
                    if (earlierUser is not null) system.WriteWinlogon(UserName, earlierUser);
                    if (earlierDomain is not null) system.WriteWinlogon(DomainName, earlierDomain);
                });
                return new(LogonResultKind.StoreFailed, Number(ex));
            }

            AppLog.Info($"Automatic logon switched on{cause.Clause}");
            return new(LogonResultKind.Done);
        }
    }

    public LogonResult SwitchOff(ActionCause cause)
    {
        lock (_gate)
        {
            if (Remove() is { } error)
            {
                AppLog.Info($"Automatic logon failed with error {error}{cause.Clause}");
                return new(LogonResultKind.StoreFailed, error);
            }
            AppLog.Info($"Automatic logon switched off{cause.Clause}");
            return new(LogonResultKind.Done);
        }
    }

    /// <summary>For the uninstaller: a logon ChargeKeeper did not set up is left alone.</summary>
    public void RemoveForUninstall(ActionCause cause)
    {
        // The uninstaller deletes the record next, so an unfinished set-up is undone now or never.
        UndoUnfinished(cause);
        try { if (system.Mark is not null) SwitchOff(cause); }
        catch (Exception ex) { AppLog.Info($"Automatic logon failed with error {Number(ex)}{cause.Clause}"); }
    }

    /// <summary>A record still standing at start-up means a set-up ended half-way.</summary>
    public void UndoUnfinished(ActionCause cause)
    {
        lock (_gate)
        {
            try
            {
                if (system.HelloOnlyEarlier is null) return;
                if (system.Mark is not null) Remove();
                PutHelloBack(cause);
            }
            catch (Exception ex) { AppLog.Info($"Automatic logon failed with error {Number(ex)}{cause.Clause}"); }
        }
    }

    private void PutHelloBack(ActionCause cause)
    {
        try
        {
            if (system.HelloOnlyEarlier is not { } earlier) return;
            system.HelloOnly = earlier;
            system.HelloOnlyEarlier = null;
            AppLog.Info($"The Windows Hello requirement was put back{cause.Clause}");
        }
        catch (Exception ex) { AppLog.Info($"The Windows Hello requirement could not be put back: error {Number(ex)}{cause.Clause}"); }
    }

    // The mark goes last, and stays where anything failed, so removal can be tried again.
    private int? Remove()
    {
        int? error = Try(() => system.WriteWinlogon(AutoAdminLogon, "0"));
        error = Try(() => system.StoreSecret(null)) ?? error;
        error = Try(() => system.WriteWinlogon(PlainPassword, null)) ?? error;
        error = Try(() => system.WriteWinlogon(LogonCount, null)) ?? error;
        return error ?? Try(() => system.Mark = null);
    }

    private static int? Try(Action action)
    {
        try { action(); return null; }
        catch (Exception ex) { return Number(ex); }
    }

    private static int Number(Exception ex) => (ex as Win32Exception)?.NativeErrorCode ?? ex.HResult;
}

internal sealed class WindowsAutomaticLogonSystem : IAutomaticLogonSystem
{
    private const string WinlogonKey    = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon";
    private const string PasswordLess   = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\PasswordLess\Device";
    private const string PoliciesKey    = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System";
    private const string DevicePolicies = @"SOFTWARE\Microsoft\PolicyManager\current\device\";
    private const string HelloValue     = "DevicePasswordLessBuildVersion";
    // The mark is read by the uninstaller (ChargeKeeper.iss); the names are a contract with it.
    private const string RecordKey      = @"SOFTWARE\ChargeKeeper";
    private const string MarkValue      = "AutomaticLogonSid";
    private const string EarlierValue   = "HelloOnlyEarlier";

    public string ComputerName => Environment.MachineName;

    public LogonReadings Read()
    {
        var account = SignedInAccount();
        using var me = WindowsIdentity.GetCurrent();
        string? mark = Mark;

        return new LogonReadings(
            account,
            RunsAsAccount: account is not null && me.User?.Value == account.Sid,
            Mark: mark,
            MarkedUserName: UserNameOf(mark),
            AutoAdminLogon: ReadWinlogon("AutoAdminLogon"),
            DefaultUserName: ReadWinlogon("DefaultUserName"),
            HelloOnly: HelloOnly,
            PasswordlessPolicy: Value(DevicePolicies + "Authentication", "EnablePasswordlessExperience") as int?,
            Notices: (string?[])
            [
                Notice(PoliciesKey, "legalnoticecaption"), Notice(PoliciesKey, "legalnoticetext"),
                Notice(WinlogonKey, "legalnoticecaption"), Notice(WinlogonKey, "legalnoticetext"),
            ],
            SmartCardRequired: Value(PoliciesKey, "scforceoption") as int?,
            DevicePasswordEnabled: Value(DevicePolicies + "DeviceLock", "DevicePasswordEnabled") as int?);
    }

    public (int Error, string? Sid) CheckPassword(string user, string domain, string password) =>
        NativeMethods.CheckPassword(user, domain, password);

    public string? ReadWinlogon(string name) => Value(WinlogonKey, name) as string;

    public void WriteWinlogon(string name, string? value) => Write(WinlogonKey, name, value, RegistryValueKind.String);

    public void StoreSecret(string? password) => NativeMethods.StorePrivateData("DefaultPassword", password);

    public string? Mark
    {
        get => Value(RecordKey, MarkValue) as string;
        set => Write(RecordKey, MarkValue, value, RegistryValueKind.String);
    }

    public int? HelloOnlyEarlier
    {
        get => Value(RecordKey, EarlierValue) as int?;
        set => Write(RecordKey, EarlierValue, value, RegistryValueKind.DWord);
    }

    public int? HelloOnly
    {
        get => Value(PasswordLess, HelloValue) as int?;
        set => Write(PasswordLess, HelloValue, value, RegistryValueKind.DWord);
    }

    private static RegistryKey Machine() => RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);

    private static object? Value(string path, string name)
    {
        using var root = Machine();
        using var key = root.OpenSubKey(path);
        return key?.GetValue(name);
    }

    private static string? Notice(string path, string name) => Value(path, name) switch
    {
        string text    => text,
        string[] lines => string.Concat(lines),
        _              => null,
    };

    private static void Write(string path, string name, object? value, RegistryValueKind kind)
    {
        using var root = Machine();
        using var key = root.CreateSubKey(path, writable: true);
        if (value is null) key.DeleteValue(name, throwOnMissingValue: false);
        else key.SetValue(name, value, kind);
    }

    // The person at this session, who need not be the account the process runs as.
    private static LogonAccount? SignedInAccount()
    {
        if (NativeMethods.SessionUser() is not var (domain, user) || user.Length == 0) return null;

        string sid = ((SecurityIdentifier)new NTAccount(domain, user).Translate(typeof(SecurityIdentifier))).Value;
        if (sid.StartsWith("S-1-12-1-", StringComparison.Ordinal)
            || !string.Equals(domain, Environment.MachineName, StringComparison.OrdinalIgnoreCase))
            return new LogonAccount(sid, user, user, LogonAccountKind.Work);

        var (kind, principal) = NativeMethods.InternetIdentity(user) switch
        {
            null                   => (LogonAccountKind.Unknown, null),
            { Internet: true } id  => (LogonAccountKind.Microsoft, id.Principal),
            _                      => (LogonAccountKind.Local, (string?)null),
        };
        return new LogonAccount(sid, user, principal is { Length: > 0 } ? principal : user, kind);
    }

    private static string? UserNameOf(string? sid)
    {
        if (sid is null) return null;
        try
        {
            string name = new SecurityIdentifier(sid).Translate(typeof(NTAccount)).Value;
            return name[(name.LastIndexOf('\\') + 1)..];
        }
        catch { return null; }
    }
}
