namespace ChargeKeeper.Services;

/// <summary>The latest status text, which lapses after a minute.</summary>
internal sealed class AppStatusText(Func<DateTime> now)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(1);
    public const int MaxLength = 255;

    private readonly Lock _gate = new();
    private string? _text;
    private DateTime _at;

    public void Set(string text)
    {
        lock (_gate)
        {
            _text = text.Length > MaxLength ? text[..MaxLength] : text;
            _at = now();
        }
    }

    public string? Current
    {
        get { lock (_gate) return _text is not null && now() - _at < Lifetime ? _text : null; }
    }
}

/// <summary>The one status text the application publishes.</summary>
internal static class AppStatus
{
    private static readonly AppStatusText _text = new(() => DateTime.UtcNow);
    private static readonly System.Threading.Timer _lapse = new(_ => Raise());

    /// <summary>Raised when the text changes or lapses.</summary>
    public static event Action? Changed;

    public static string? Current => _text.Current;

    public static void Set(string text)
    {
        _text.Set(text);
        _lapse.Change(AppStatusText.Lifetime + TimeSpan.FromMilliseconds(200), System.Threading.Timeout.InfiniteTimeSpan);
        Raise();
    }

    private static void Raise()
    {
        // Reached from timer callbacks, where an escaped exception ends the process.
        try { Changed?.Invoke(); }
        catch (Exception ex) { AppLog.Error("AppStatus.Changed", ex); }
    }
}
