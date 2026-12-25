using Windows.Media.Control;

namespace HabitTrainer;

/// <summary>
/// Pauses whatever is playing (Spotify, YouTube/Netflix in a browser, media players: anything that
/// shows up in Windows' media controls) when a study session starts, and resumes it afterwards.
/// </summary>
public static class Media
{
    public static async Task<List<string>> PauseAll()
    {
        var paused = new List<string>();
        try
        {
            var mgr = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            foreach (var s in mgr.GetSessions())
            {
                if (s.GetPlaybackInfo()?.PlaybackStatus != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing) continue;
                if (await s.TryPauseAsync()) paused.Add(s.SourceAppUserModelId);
            }
            if (paused.Count > 0) Log.Info("paused media: " + string.Join(", ", paused));
        }
        catch (Exception e)
        {
            Log.Info("media pause failed: " + e.Message);
        }
        return paused;
    }

    public static async Task Resume(List<string> apps)
    {
        if (apps.Count == 0) return;
        try
        {
            var mgr = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            foreach (var s in mgr.GetSessions())
            {
                if (!apps.Contains(s.SourceAppUserModelId)) continue;
                if (s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused)
                    await s.TryPlayAsync();
            }
            Log.Info("resumed media: " + string.Join(", ", apps));
        }
        catch (Exception e)
        {
            Log.Info("media resume failed: " + e.Message);
        }
    }
}
