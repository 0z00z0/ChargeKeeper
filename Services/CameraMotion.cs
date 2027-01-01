using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Devices.Enumeration;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;

namespace ChargeKeeper.Services;

internal sealed record CameraSource(string GroupId, string SourceId, string Name, bool Infrared, bool Front);

// Frames are compared in memory and dropped; nothing is stored or sent.
internal sealed class CameraMotion : IDisposable
{
    // At most five frames a second are compared.
    private static readonly TimeSpan MinSpacing = TimeSpan.FromMilliseconds(200);
    private const int PixelDelta = 12;
    private const int PixelStep = 4;

    private readonly MediaCapture _capture;
    private readonly MediaFrameReader _reader;
    private readonly bool _infrared;
    private readonly Lock _gate = new();
    private byte[]? _previous;
    private long _lastProcessed;
    private bool _disposed;

    /// <summary>A frame arrived, whether or not it was compared.</summary>
    public event Action? Frame;

    /// <summary>Percentage of compared pixels that changed since the previous frame.</summary>
    public event Action<double>? Changed;

    public event Action<string>? Failed;

    private CameraMotion(MediaCapture capture, MediaFrameReader reader, bool infrared)
    {
        _capture = capture;
        _reader = reader;
        _infrared = infrared;
        _capture.Failed += (_, e) => Failed?.Invoke(e.Message);
        _reader.FrameArrived += OnFrame;
    }

    /// <summary>The colour and infrared video sources the machine offers.</summary>
    public static async Task<IReadOnlyList<CameraSource>> FindAsync()
    {
        var found = new List<CameraSource>();
        foreach (var group in await MediaFrameSourceGroup.FindAllAsync())
        {
            foreach (var info in group.SourceInfos)
            {
                if (info.SourceKind is not (MediaFrameSourceKind.Color or MediaFrameSourceKind.Infrared)) continue;
                found.Add(new CameraSource(group.Id, info.Id, group.DisplayName,
                    info.SourceKind == MediaFrameSourceKind.Infrared,
                    info.DeviceInformation?.EnclosureLocation?.Panel == Panel.Front));
            }
        }
        return found;
    }

    /// <summary>The first infrared source, else a front colour one, else any colour one.</summary>
    public static CameraSource? Choose(IReadOnlyList<CameraSource> sources) =>
        sources.FirstOrDefault(s => s.Infrared)
        ?? sources.FirstOrDefault(s => s.Front)
        ?? sources.FirstOrDefault();

    /// <exception cref="UnauthorizedAccessException">Camera access is off in Windows.</exception>
    public static async Task<CameraMotion> OpenAsync(CameraSource source)
    {
        var groups = await MediaFrameSourceGroup.FindAllAsync();
        var group = groups.FirstOrDefault(g => g.Id == source.GroupId)
                    ?? throw new InvalidOperationException("The camera is gone.");

        var capture = new MediaCapture();
        try
        {
            await capture.InitializeAsync(new MediaCaptureInitializationSettings
            {
                SourceGroup = group,
                SharingMode = MediaCaptureSharingMode.SharedReadOnly,
                MemoryPreference = MediaCaptureMemoryPreference.Cpu,
                StreamingCaptureMode = StreamingCaptureMode.Video,
            });

            var reader = await capture.CreateFrameReaderAsync(capture.FrameSources[source.SourceId]);
            var motion = new CameraMotion(capture, reader, source.Infrared);
            var status = await reader.StartAsync();
            if (status != MediaFrameReaderStartStatus.Success)
            {
                motion.Dispose();
                throw new InvalidOperationException($"The camera would not start ({status}).");
            }
            return motion;
        }
        catch
        {
            capture.Dispose();
            throw;
        }
    }

    private void OnFrame(MediaFrameReader sender, MediaFrameArrivedEventArgs args)
    {
        double? percent = null;
        try
        {
            lock (_gate)
            {
                if (_disposed) return;
                using var frame = sender.TryAcquireLatestFrame();
                var video = frame?.VideoMediaFrame;
                if (video is null) return;

                // An unlit infrared frame is nearly black and must not take the comparison slot.
                bool compare = !(_infrared && video.InfraredMediaFrame is { IsIlluminated: false })
                               && (_lastProcessed == 0 || Environment.TickCount64 - _lastProcessed >= MinSpacing.TotalMilliseconds);
                if (compare && video.SoftwareBitmap is { } bitmap)
                {
                    _lastProcessed = Environment.TickCount64;
                    var bytes = Gray(bitmap);
                    if (_previous is { } before && before.Length == bytes.Length) percent = Share(before, bytes);
                    _previous = bytes;
                }
            }

            Frame?.Invoke();
            if (percent is { } p) Changed?.Invoke(p);
        }
        catch (Exception ex) { Failed?.Invoke(ex.Message); }
    }

    private static byte[] Gray(SoftwareBitmap bitmap)
    {
        SoftwareBitmap? converted = null;
        try
        {
            if (bitmap.BitmapPixelFormat != BitmapPixelFormat.Gray8)
                bitmap = converted = SoftwareBitmap.Convert(bitmap, BitmapPixelFormat.Gray8);

            var buffer = new Windows.Storage.Streams.Buffer((uint)(bitmap.PixelWidth * bitmap.PixelHeight));
            bitmap.CopyToBuffer(buffer);
            return buffer.ToArray();
        }
        finally { converted?.Dispose(); }
    }

    private static double Share(byte[] a, byte[] b)
    {
        int compared = 0, moved = 0;
        for (int i = 0; i < a.Length; i += PixelStep)
        {
            compared++;
            if (Math.Abs(a[i] - b[i]) > PixelDelta) moved++;
        }
        return compared == 0 ? 0 : 100.0 * moved / compared;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _previous = null;
        }
        _reader.FrameArrived -= OnFrame;
        try { _reader.Dispose(); } catch { /* a removed camera throws on the way out */ }
        try { _capture.Dispose(); } catch { /* likewise */ }
    }
}
