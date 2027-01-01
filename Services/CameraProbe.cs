namespace ChargeKeeper.Services;

/// <summary><c>/debug camera</c>: logs what the cameras offer and what the chosen one sees. Changes
/// nothing and stores no image.</summary>
internal static class CameraProbe
{
    public static async Task RunAsync(int seconds)
    {
        try
        {
            var sources = await CameraMotion.FindAsync();
            foreach (var s in sources)
                AppLog.Info($"Camera probe: found \"{s.Name}\" ({(s.Infrared ? "infrared" : "colour")}{(s.Front ? ", front" : "")}).");
            if (CameraMotion.Choose(sources) is not { } chosen)
            {
                AppLog.Info("Camera probe: no camera found.");
                return;
            }
            AppLog.Info($"Camera probe: using \"{chosen.Name}\" ({(chosen.Infrared ? "infrared" : "colour")}) for {seconds} s.");

            var gate = new Lock();
            int frames = 0;
            var changes = new List<double>();
            using var camera = await CameraMotion.OpenAsync(chosen);
            camera.Frame   += () => { lock (gate) frames++; };
            camera.Changed += p => { lock (gate) changes.Add(p); };
            camera.Failed  += why => AppLog.Info($"Camera probe: the camera failed: {why}");

            for (int second = 1; second <= seconds; second++)
            {
                await Task.Delay(1000);
                lock (gate)
                {
                    AppLog.Info($"Camera probe: second {second}: {frames} frames, {changes.Count} compared, " +
                                (changes.Count == 0 ? "no change reading." : $"changed up to {changes.Max():0.##} %."));
                    frames = 0;
                    changes.Clear();
                }
            }
        }
        catch (Exception ex) { AppLog.Error("CameraProbe", ex); }
    }
}
