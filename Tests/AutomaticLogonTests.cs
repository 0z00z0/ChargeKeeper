using ChargeKeeper.Services;
using NLog;
using Xunit;

namespace ChargeKeeper.Tests;

/// <summary>Automatic logon against a fake: never the real registry, LSA or password check.</summary>
public class AutomaticLogonTests
{
    private const string Sid = "S-1-5-21-1-2-3-1001";
    private const string Password = "Correct-Horse-7261";

    private static LogonReadings Readings(LogonAccountKind kind = LogonAccountKind.Microsoft) =>
        new(new LogonAccount(Sid, "person", "person@example.com", kind), MarkedUserName: "person");

    [Fact]
    public void TheDecision()
    {
        var ms = Readings();
        var set = ms with { Mark = Sid, AutoAdminLogon = "1", DefaultUserName = "person" };

        (LogonReadings Readings, LogonStatus Status, LogonBlock Block, bool Consent)[] table =
        [
            (ms, LogonStatus.Off, LogonBlock.None, false),
            (Readings(LogonAccountKind.Local) with { HelloOnly = 2 }, LogonStatus.Off, LogonBlock.None, false),
            (Readings(LogonAccountKind.Work), LogonStatus.Off, LogonBlock.WorkAccount, false),
            (Readings(LogonAccountKind.Unknown), LogonStatus.Off, LogonBlock.Unreadable, false),
            (ms with { RunsAsAccount = false }, LogonStatus.Off, LogonBlock.OtherAccount, false),
            (ms with { HelloOnly = 2 }, LogonStatus.Off, LogonBlock.None, true),
            (ms with { HelloOnly = 2, PasswordlessPolicy = 1 }, LogonStatus.Off, LogonBlock.HelloPolicy, false),
            (ms with { Notices = ["Rules", null] }, LogonStatus.Off, LogonBlock.Notice, false),
            (ms with { Notices = [" \0\0", ""] }, LogonStatus.Off, LogonBlock.None, false),
            (ms with { SmartCardRequired = 1 }, LogonStatus.Off, LogonBlock.Policy, false),
            (ms with { DevicePasswordEnabled = 0 }, LogonStatus.Off, LogonBlock.Policy, false),
            (ms with { AutoAdminLogon = "1" }, LogonStatus.Outside, LogonBlock.None, false),
            (set, LogonStatus.On, LogonBlock.None, false),
            (set with { AutoAdminLogon = "0" }, LogonStatus.Stopped, LogonBlock.None, false),
            (set with { DefaultUserName = "another" }, LogonStatus.Stopped, LogonBlock.None, false),
            (set with { HelloOnly = 2 }, LogonStatus.Stopped, LogonBlock.None, true),
            (set with { Notices = ["Rules"] }, LogonStatus.On, LogonBlock.Notice, false),
        ];

        foreach (var (readings, status, block, consent) in table)
            Assert.True(AutomaticLogon.Decide(readings) == new LogonState(status, block, consent),
                        $"{readings}: {AutomaticLogon.Decide(readings)}");
    }

    private sealed class Computer : IAutomaticLogonSystem
    {
        private string? _mark;
        private int? _hello, _earlier;

        public Dictionary<string, string> Winlogon { get; } = [];
        public string? Secret { get; private set; }
        public List<string> Writes { get; } = [];
        public string? FailOn { get; set; }
        public int CheckError { get; set; }

        private void Wrote(string what)
        {
            if (what == FailOn) throw new System.ComponentModel.Win32Exception(5);
            Writes.Add(what);
        }

        public LogonReadings Read() => Readings() with
        {
            Mark = Mark, HelloOnly = HelloOnly,
            AutoAdminLogon = ReadWinlogon("AutoAdminLogon"), DefaultUserName = ReadWinlogon("DefaultUserName"),
        };

        public string ComputerName => "PC";
        public (int Error, string? Sid) CheckPassword(string user, string domain, string password) =>
            CheckError == 0 ? (0, AutomaticLogonTests.Sid) : (CheckError, null);
        public string? ReadWinlogon(string name) => Winlogon.GetValueOrDefault(name);

        public void WriteWinlogon(string name, string? value)
        {
            Wrote(name);
            if (value is null) Winlogon.Remove(name);
            else Winlogon[name] = value;
        }

        public void StoreSecret(string? password) { Wrote("Secret"); Secret = password; }
        public string? Mark { get => _mark; set { Wrote("Mark"); _mark = value; } }
        public int? HelloOnlyEarlier { get => _earlier; set { Wrote("Earlier"); _earlier = value; } }
        public int? HelloOnly { get => _hello; set { Wrote("HelloOnly"); _hello = value; } }
    }

    private static (Computer, AutomaticLogon) HelloOnlyComputer()
    {
        var computer = new Computer { HelloOnly = 2 };
        computer.Writes.Clear();
        return (computer, new AutomaticLogon(computer));
    }

    private static void AssertNothingStored(Computer computer)
    {
        Assert.Null(computer.Secret);
        Assert.Null(computer.Mark);
        Assert.NotEqual("1", computer.ReadWinlogon("AutoAdminLogon"));
    }

    [Fact]
    public void AWrongPasswordWritesNothing()
    {
        var computer = new Computer { CheckError = 1326 };

        var result = new AutomaticLogon(computer).SwitchOn(Password, "a test");

        Assert.Equal(LogonResultKind.WrongPassword, result.Kind);
        Assert.Empty(computer.Writes);
    }

    [Fact]
    public void StoringWritesTheMarkFirstAndTheSwitchLast_AndSwitchingOffDeletesTheSecret()
    {
        var computer = new Computer();
        var logon = new AutomaticLogon(computer);

        Assert.Equal(LogonResultKind.Done, logon.SwitchOn(Password, "a test").Kind);
        Assert.Equal(
            ["Mark", "Secret", "DefaultUserName", "DefaultDomainName", "DefaultPassword", "AutoLogonCount",
             "AutoAdminLogon", "Earlier"],
            computer.Writes);
        Assert.Equal(Password, computer.Secret);
        Assert.DoesNotContain(Password, computer.Winlogon.Values);

        Assert.Equal(LogonResultKind.Done, logon.SwitchOff("a test").Kind);
        AssertNothingStored(computer);
        Assert.Equal("0", computer.ReadWinlogon("AutoAdminLogon"));
    }

    [Theory]
    [InlineData("Secret")]
    [InlineData("DefaultDomainName")]
    [InlineData("AutoAdminLogon")]
    public void AFailureHalfWayUndoesEverything(string failing)
    {
        var computer = new Computer { FailOn = failing };
        computer.Winlogon["DefaultUserName"] = "earlier";

        var result = new AutomaticLogon(computer).SwitchOn(Password, "a test");

        Assert.Equal(LogonResultKind.StoreFailed, result.Kind);
        Assert.Null(computer.Secret);
        Assert.NotEqual("1", computer.ReadWinlogon("AutoAdminLogon"));
        Assert.Equal("earlier", computer.ReadWinlogon("DefaultUserName"));
    }

    [Fact]
    public void TheHelloRequirementIsRecordedFirst_AndPutBackAfterACancelledSetUp()
    {
        var (computer, logon) = HelloOnlyComputer();

        Assert.Equal(LogonResultKind.Done, logon.AllowPasswordSignIn("a test").Kind);
        Assert.Equal(["Earlier", "HelloOnly"], computer.Writes);
        Assert.Equal(0, computer.HelloOnly);

        logon.Abandon("a test");
        Assert.Equal(2, computer.HelloOnly);
        Assert.Null(computer.HelloOnlyEarlier);
    }

    [Fact]
    public void TheHelloRequirementIsPutBackAfterAFailedSetUp()
    {
        var (computer, logon) = HelloOnlyComputer();
        logon.AllowPasswordSignIn("a test");
        computer.FailOn = "Secret";

        Assert.Equal(LogonResultKind.StoreFailed, logon.SwitchOn(Password, "a test").Kind);
        logon.Abandon("a test");

        Assert.Equal(2, computer.HelloOnly);
    }

    [Fact]
    public void AHalfFinishedSetUpIsUndoneAtStartUp()
    {
        var (computer, logon) = HelloOnlyComputer();
        logon.AllowPasswordSignIn("a test");
        computer.Mark = Sid;
        computer.StoreSecret(Password);

        logon.UndoUnfinished("a test");

        AssertNothingStored(computer);
        Assert.Equal(2, computer.HelloOnly);
        Assert.Null(computer.HelloOnlyEarlier);
    }

    [Fact]
    public void AfterACompletedSetUpTheRequirementStaysOff_AlsoAfterSwitchingOff()
    {
        var (computer, logon) = HelloOnlyComputer();
        logon.AllowPasswordSignIn("a test");
        Assert.Equal(LogonResultKind.Done, logon.SwitchOn(Password, "a test").Kind);
        Assert.Null(computer.HelloOnlyEarlier);

        logon.Abandon("a test");
        logon.UndoUnfinished("a test");
        logon.SwitchOff("a test");

        Assert.Equal(0, computer.HelloOnly);
    }

    [Fact]
    public void ThePasswordReachesNoLogLineAndNoExceptionText()
    {
        var computer = new Computer();
        var logon = new AutomaticLogon(computer);

        logon.SwitchOn(Password, "the password test");
        computer.FailOn = "AutoAdminLogon";
        logon.SwitchOn(Password, "the password test");
        computer.FailOn = null;
        computer.CheckError = 1326;
        logon.SwitchOn(Password, "the password test");
        LogManager.Flush();

        string log = string.Concat(Directory.EnumerateFiles(TestLogRedirect.Directory).Select(file =>
        {
            using var reader = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
            return reader.ReadToEnd();
        }));
        Assert.Contains("Automatic logon switched on — cause: the password test", log, StringComparison.Ordinal);
        Assert.Contains("Automatic logon failed with error 5 — cause: the password test", log, StringComparison.Ordinal);
        Assert.DoesNotContain(Password, log, StringComparison.Ordinal);
    }
}
