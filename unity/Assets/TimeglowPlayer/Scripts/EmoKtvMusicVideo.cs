using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.SDK3.Components.Video;
using Yamadev.YamaStream;

// This local, silent decoder follows the networked audio master on every client.
// It has no speakers and never drives the queue, AudioLink, lyrics or network time.
[DefaultExecutionOrder(50)]
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvMusicVideo : Listener
{
    public EmoKtvVideoPlayer player;
    public EmoKtvUrlAccessGuide urlAccessGuide;
    public VideoPlayerHandle video;
    public Renderer screen;
    public EmoKtvRequestCoordinator requests;
    public string audioPrefix;
    public EmoKtvUrlPoolClient urlPool;
    private string songBinding = "", metadataBinding = "";
    [HideInInspector] public VRCUrl[] videoUrls;
    [Tooltip("MV time minus song time. This does not alter the audio or lyrics.")]
    public float videoOffset;
    private string songAddress = "";
    private int songSlot, attempts;
    private bool songAudio, hasVideo, pending, ready, registered;
    private float nextTick, nextLoad;
    private MaterialPropertyBlock properties;
    private bool metadataKnown, waitingForAudio;
    private float metadataDeadline, retryDeadline;
    private string metadataAddress = "";
    private int metadataSlot;
    private bool knownSongAudio, knownHasVideo;

    private void Start()
    {
        properties = new MaterialPropertyBlock();
        if (video != null) { video.Listener = this; video.Loop = true; }
        if (player != null) { player.RegisterCallbackReceiver(this); registered = true; }
    }

    private void OnEnable()
    {
        if (properties != null && player != null && !registered)
        { player.RegisterCallbackReceiver(this); registered = true; }
    }

    private void OnDisable()
    {
        ClearSong();
        if (registered && player != null) player.UnregisterCallbackReceiver(this);
        registered = false;
    }

    private string Address()
    {
        return player == null || player.GetCurrentURL() == null ? "" : player.GetCurrentURL().Get();
    }

    public void ClearSong()
    {
        songAddress = "";
        songSlot = 0;
        songAudio = hasVideo = pending = ready = false;
        metadataKnown = waitingForAudio = false;
        attempts = 0;
        if (video != null) video.Stop();
        if (urlAccessGuide != null) urlAccessGuide.VideoRecovered();
    }

    public void SetSong(int slot, bool isSongAudio, bool hasMv)
    {
        if (player != null && player.HallMediaSuspended) return;
        string address = Address();
        if (address == "") return;
        if (songAddress != address) BeginAudioLoad();
        metadataAddress = address; metadataBinding = urlPool != null ? urlPool.CurrentKey() : "";
        metadataSlot = slot;
        knownSongAudio = isSongAudio;
        knownHasVideo = hasMv;
        metadataKnown = true;
        songSlot = slot;
        songAudio = isSongAudio;
        hasVideo = isSongAudio && hasMv && (urlPool != null ? urlPool.catalog.ValidSlot(slot) : videoUrls != null && slot > 0 && slot < videoUrls.Length);
        pending = hasVideo && !ready && video != null && !video.IsLoading;
        nextLoad = Time.realtimeSinceStartup;
        if (!hasVideo && video != null) { video.Stop(); ready = false; }
    }

    public void BeginAudioLoad()
    {
        if (player != null && player.HallMediaSuspended) return;
        string address = Address();
        if (address == "") { ClearSong(); return; }
        if (songAddress == address && (urlPool == null || songBinding == urlPool.CurrentKey()) && player.controller.VideoPlayerHandle != null && !player.controller.VideoPlayerHandle.IsLoading) return;
        if (songAddress == address && (urlPool == null || songBinding == urlPool.CurrentKey()) && waitingForAudio) return;
        bool sameSong = songAddress == address && (urlPool == null || songBinding == urlPool.CurrentKey());
        if (!sameSong) ClearSong();
        else if (video != null) video.Pause();
        songAddress = address; songBinding = urlPool != null ? urlPool.CurrentKey() : "";
        waitingForAudio = true;
        metadataDeadline = Time.realtimeSinceStartup + 20f;
        retryDeadline = Time.realtimeSinceStartup + 60f;
        if (!address.StartsWith(audioPrefix)) { metadataKnown = true; hasVideo = false; }
        else if (metadataAddress == address && metadataBinding == songBinding)
        {
            metadataKnown = true;
            songSlot = metadataSlot;
            songAudio = knownSongAudio;
            hasVideo = knownSongAudio && knownHasVideo && songSlot > 0;
            pending = hasVideo && !ready && video != null && !video.IsLoading;
        }
    }

    public void MetadataUnavailable()
    {
        if (Address() != songAddress) return;
        metadataKnown = true;
        if (!ready) { pending = hasVideo = false; if (video != null) video.Stop(); }
    }

    public bool NeedsLyrics()
    {
        // Keep the cover visible while metadata/video loads or if the MV fails.
        if (songAddress == "") return Address().StartsWith(audioPrefix);
        return songAudio && (!ready || video == null || video.Texture == null);
    }

    private void Update()
    {
        if ((player != null && player.HallMediaSuspended) || Time.realtimeSinceStartup < nextTick) return;
        nextTick = Time.realtimeSinceStartup + .1f;
        if (songAddress == "") return;
        if (Address() != songAddress || (urlPool != null && songBinding != urlPool.CurrentKey())) { ClearSong(); return; }
        if (player == null || video == null) return;
        if (player.IsStopped() && !player.IsLoading() && !waitingForAudio)
        {
            // Audio may be waiting for a retry; retain the already loaded MV.
            video.Pause();
            return;
        }
        if (!metadataKnown && Time.realtimeSinceStartup >= metadataDeadline) MetadataUnavailable();
        if (pending && video.CanReuse && Time.realtimeSinceStartup >= nextLoad)
        {
            pending = false;
            ready = false;
            attempts++;
            video.PlayUrl(urlPool != null ? urlPool.catalog.Video(songSlot) : videoUrls[songSlot]);
        }
        waitingForAudio = player.IsLoading();
        if (hasVideo && video.IsReady && !ready && (player.IsPlaying() || player.IsPaused())) video.StartPrepared();
        Synchronize(false);
    }

    private int pitchOffsetRevision;

    private float AudioPosition()
    {
        var driver = player.audioDriver;
        if (driver == null || player.controller.KtvPitchRoutesAudio) return player.GetTime();
        return driver.MediaTime;
    }

    private bool AudioEnded()
    {
        if (player == null || player.controller == null || !player.controller.KtvMode) return false;
        var core = player.controller;
        if (core.KtvLooping || core.KtvIsLive) return false;
        var driver = player.audioDriver;
        if (driver != null && !core.KtvPitchRoutesAudio && driver.HasNaturalEnded) return true;
        return core.KtvDuration > 0f && AudioPosition() >= Mathf.Max(0f, core.KtvDuration - Mathf.Min(.05f, core.KtvDuration * .25f));
    }

    private float SafeSeekTarget(float target, float duration)
    {
        return duration > .1f && !float.IsInfinity(duration) && target >= duration - Mathf.Min(.25f, duration * .25f) ? 0f : target;
    }

    private void Synchronize(bool force)
    {
        if (!ready || video == null || player == null) return;
        if (AudioEnded())
        {
            video.Pause();
            return;
        }
        var driver = player.audioDriver;
        if (driver != null && driver.pitch != null && player.controller.KtvPitchRoutesAudio && driver.pitch.Audible &&
            pitchOffsetRevision != driver.pitch.OffsetRevision)
        {
            pitchOffsetRevision = driver.pitch.OffsetRevision;
            force = true;
        }
        float duration = video.Duration;
        float target = LoopPosition(AudioPosition(), duration);
        float difference = Mathf.Abs(video.VideoTime - target);
        if (duration > .1f && !float.IsInfinity(duration)) difference = Mathf.Min(difference, Mathf.Abs(duration - difference));
        if (force || difference > .6f)
        {
            float seekTarget = SafeSeekTarget(target, duration);
            if (!(seekTarget == 0f && video.VideoTime < .5f && difference <= .6f))
                video.VideoTime = seekTarget;
        }
        if (waitingForAudio || player.IsPaused() || player.IsLoading() || player.IsStopped() || player.GetTime() + videoOffset < 0)
            video.Pause();
        else video.Play();
    }

    public bool PairCanStart(bool audioReady, bool metadataReady, bool needsVideo, bool videoReady)
    { return audioReady; }

    public float LoopPosition(float audioTime, float duration)
    {
        float target = Mathf.Max(0, audioTime + videoOffset);
        return duration > .1f && !float.IsInfinity(duration) ? Mathf.Repeat(target, duration) : target;
    }

public Texture PresentationSource() { return ready && video != null ? video.Texture : null; }

    private void LateUpdate()
    {
        if (!ready || video == null || screen == null || properties == null || video.Texture == null) return;
        if (Address() != songAddress) return;
        // Preserve Yama's brightness/mirror settings; replace only the displayed texture.
        screen.GetPropertyBlock(properties, 0);
        var core = player != null ? player.controller : null;
        var texture = core != null && core.KtvPresentationTexture != null ? core.KtvPresentationTexture : video.Texture;
        if (properties.GetTexture("_MainTex") == texture) return;
        properties.SetTexture("_MainTex", texture);
        screen.SetPropertyBlock(properties, 0);
    }

    public override void OnVideoStart()
    {
        if (songAddress == "" || Address() != songAddress || !hasVideo) { video.Stop(); return; }
        ready = true;
        Synchronize(true);
        if (urlAccessGuide != null) urlAccessGuide.VideoRecovered();
    }

    public override void OnVideoReady() { nextTick = 0; }
    public override void OnVideoLoop() { Synchronize(false); }
    public override void OnVideoEnd()
    {
        if (AudioEnded())
        {
            if (video != null) video.Pause();
            return;
        }
        if (video != null && video.ManagedLifecycle && hasVideo && Address() == songAddress && player != null && !player.IsStopped())
        {
            float duration = video.Duration;
            video.ContinuePrepared(SafeSeekTarget(LoopPosition(AudioPosition(), duration), duration));
            ready = true;
            Synchronize(false);
            return;
        }
        ready = false; pending = false; hasVideo = false;
    }
    public override void OnVideoError(VideoError error)
    {
        // Ignore callbacks from an MV belonging to an earlier pool lease.
        if (songAddress == "" || Address() != songAddress || (urlPool != null && songBinding != urlPool.CurrentKey())) return;
        ready = false;
        if (urlAccessGuide != null)
        {
            if (error == VideoError.AccessDenied) urlAccessGuide.ReportVideoDenied();
            else urlAccessGuide.VideoRecovered();
        }
        if (error == VideoError.AccessDenied || error == VideoError.InvalidURL)
        { pending = hasVideo = false; return; }
        if (error == VideoError.RateLimited) attempts = Mathf.Max(0, attempts - 1);
        RetryVideo();
    }
    private void RetryVideo()
    {
        pending = hasVideo && attempts < 3 && Address() == songAddress && Time.realtimeSinceStartup < retryDeadline;
        if (!pending) hasVideo = false;
        nextLoad = Time.realtimeSinceStartup + 6f;
    }

    public bool RetryLocalVideo()
    {
        if (player != null && player.HallMediaSuspended) return false;
        string address = Address();
        if (video == null || address == "" || address != songAddress || metadataAddress != address ||
            (urlPool != null && (songBinding != urlPool.CurrentKey() || metadataBinding != songBinding)) ||
            !knownSongAudio || !knownHasVideo || metadataSlot <= 0) return false;
        video.Stop();
        songSlot = metadataSlot;
        songAudio = true;
        hasVideo = pending = true;
        ready = false;
        attempts = 0;
        retryDeadline = Time.realtimeSinceStartup + 60f;
        nextLoad = Time.realtimeSinceStartup;
        nextTick = 0;
        waitingForAudio = player.IsLoading();
        return true;
    }

    public void OnEmoVideoSeek() { Synchronize(true); }
    public void OnEmoVideoPause() { Synchronize(true); }
    public void OnEmoVideoUnpause() { Synchronize(true); }
    public void OnEmoVideoReload()
    {
        BeginAudioLoad();
        if (urlAccessGuide != null && urlAccessGuide.VideoDenied) RetryLocalVideo();
    }
    public void OnEmoVideoLoadStart() { BeginAudioLoad(); }
    public void OnEmoVideoStop()
    {
        if (player == null || player.controller.Stopped || Address() == "") ClearSong();
        else if (video != null) video.Pause();
    }
    public void OnEmoVideoError()
    {
        waitingForAudio = false;
        if (video != null) video.Pause();
    }
}
