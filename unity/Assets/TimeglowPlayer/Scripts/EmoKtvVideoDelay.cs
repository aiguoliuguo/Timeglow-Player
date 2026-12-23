using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using Yamadev.YamaStream;

[DefaultExecutionOrder(90)]
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvVideoDelay : UdonSharpBehaviour
{
    public EmoKtvAccompaniment accompaniment;
    public EmoKtvMusicVideo musicVideo;
    [System.NonSerialized] public int LiveOwned, Captures;
    [System.NonSerialized] public float DisplayAge;
    private RenderTexture[] frames;
    private double[] times;
    private Texture source;
    private int next, count, clock, playback, stream;
    private int sourceWidth, sourceHeight, frameWidth, frameHeight;
    private float bufferDelay, captureInterval;
    private double captureAt;

    private void RestorePresentation()
    {
        if (accompaniment != null && accompaniment.core != null)
        {
            var core = accompaniment.core;
            bool wasDelayed = core.KtvPresentationTexture != null;
            core.KtvPresentationTexture = null;
            if (!wasDelayed) return;
            // The controller ignores a null live texture. Explicitly bind the MV,
            // main video, or black before retiring the displayed delay surface.
            Texture live = musicVideo != null ? musicVideo.PresentationSource() : null;
            if (live == null && core.VideoPlayerHandle != null) live = core.VideoPlayerHandle.Texture;
            core.KtvPresentationTexture = live != null ? live : Texture2D.blackTexture;
            core.OnTextureUpdated();
            core.KtvPresentationTexture = null;
        }
    }

    public void Clear()
    {
        RestorePresentation();
        if (frames != null) for (int i = 0; i < frames.Length; i++) if (frames[i] != null)
        { frames[i].Release(); Destroy(frames[i]); }
        frames = null; times = null; source = null; next = count = LiveOwned = 0; DisplayAge = 0; captureAt = 0;
    }

    private void LateUpdate()
    {
        if (accompaniment == null || accompaniment.core == null || accompaniment.driver == null) return;
        var core = accompaniment.core; var driver = accompaniment.driver;
        bool pitched = driver.pitch != null && core.KtvPitchRoutesAudio;
        Texture independentVideo = musicVideo != null ? musicVideo.PresentationSource() : null;
        if (driver.ActiveSlot < 0 || (pitched ? (core.KtvPhase != 1 && core.KtvPhase != 2) || independentVideo != null :
            (accompaniment.State != 1 && accompaniment.State != 2) || core.KtvPhase != 2))
        { if (frames != null) Clear(); return; }
        Texture input = independentVideo != null ? independentVideo : driver.slots[driver.ActiveSlot].handle.Texture;
        float expected = accompaniment.ActiveDelay;
        if (pitched)
        {
            float history = Mathf.Max(.3f, -Mathf.Min(driver.pitch.RequestedOffset, driver.pitch.AppliedOffset));
            expected = Mathf.Ceil((driver.pitch.DecodeAhead + .3f + history) * 4f) * .25f;
            if (source == input && playback == core.KtvPlaybackId) expected = Mathf.Max(bufferDelay, expected);
            if (stream != driver.StreamRevision) { Clear(); stream = driver.StreamRevision; }
        }
        float actual = pitched ? Mathf.Clamp(driver.MediaTime - driver.PresentationTime, 0f, expected) : core.KtvPresentationDelay;
        BufferFrame(input, AudioSettings.dspTime, expected, actual);
    }

    private void BufferFrame(Texture input, double now, float expectedDelay, float displayDelay)
    {
        var core = accompaniment.core;
        if (input == null || input.width < 16 || input.height < 16) { if (frames != null) Clear(); return; }
        if (source != input || sourceWidth != input.width || sourceHeight != input.height ||
            playback != core.KtvPlaybackId || clock != core.KtvClockRevision || bufferDelay != expectedDelay)
        {
            Clear(); source = input; playback = core.KtvPlaybackId; clock = core.KtvClockRevision;
            sourceWidth = input.width; sourceHeight = input.height; bufferDelay = expectedDelay;
            // Preserve the short AI cadence. Long spectral buffering needs more
            // frames, not a slower capture cadence (eight frames produced only 5 FPS).
            captureInterval = bufferDelay <= .25f ? Mathf.Max(.02f, bufferDelay / 6f) : 1f / 30f;
            int capacity = bufferDelay <= .25f ? 8 : Mathf.CeilToInt(bufferDelay / captureInterval) + 4;
            frames = new RenderTexture[capacity]; times = new double[capacity];
            frameWidth = sourceWidth; frameHeight = sourceHeight;
            if (bufferDelay > .25f)
            {
                // Bound the entire long-delay history to 96 MiB and 1280 pixels
                // on its longest edge, preserving the source aspect ratio.
                float scale = Mathf.Min(1f, 1280f / Mathf.Max(sourceWidth, sourceHeight));
                scale = Mathf.Min(scale, Mathf.Sqrt(100663296f / (capacity * 4f * sourceWidth * sourceHeight)));
                frameWidth = Mathf.Max(1, Mathf.FloorToInt(sourceWidth * scale));
                frameHeight = Mathf.Max(1, Mathf.FloorToInt(sourceHeight * scale));
            }
            captureAt = now;
        }
        if (now + .0001 >= captureAt)
        {
            // Allocate one frame per capture instead of allocating the whole
            // full-resolution history on the frame the button is pressed.
            if (frames[next] == null)
            {
                frames[next] = new RenderTexture(frameWidth, frameHeight, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default);
                frames[next].name = "EmoAiVideoDelay" + next; frames[next].filterMode = FilterMode.Bilinear; frames[next].Create();
                if (!frames[next].IsCreated()) { Clear(); return; }
                LiveOwned++;
            }
            VRCGraphics.Blit(input, frames[next]); times[next] = now; next = (next + 1) % frames.Length;
            count = Mathf.Min(count + 1, frames.Length); captureAt += captureInterval; Captures++;
            // Preserve cadence at 60/90 Hz without catching up with bursts after a stall.
            if (captureAt <= now) captureAt = now + captureInterval;
        }
        if (displayDelay <= 0)
        {
            RestorePresentation();
            DisplayAge = 0; return;
        }
        double target = now - displayDelay, best = double.MinValue; int selected = -1;
        for (int i = 0; i < count; i++) if (times[i] <= target && times[i] > best) { best = times[i]; selected = i; }
        if (selected < 0)
        {
            RestorePresentation();
            DisplayAge = 0; return;
        }
        DisplayAge = (float)(now - best);
        Texture presentation = frames[selected];
        if (core.KtvPresentationTexture == presentation) return;
        core.KtvPresentationTexture = presentation;
        core.OnTextureUpdated();
    }
    private void OnDisable() { Clear(); }
    private void OnDestroy() { Clear(); }
}
