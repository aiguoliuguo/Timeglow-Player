using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.SDK3.Components.Video;
using Yamadev.YamaStream;

// The KTV UI depends on this facade; YamaPlayer owns playback and network time.
[DefaultExecutionOrder(10)]
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvVideoPlayer : Listener
{
    public Controller controller;
    public EmoKtvSessionController session;
    public EmoKtvLocalAudioDriver audioDriver;
    public EmoKtvLyricsScreen hallLyricsScreen;
    [System.NonSerialized] public bool HallMediaSuspended;
    public VideoError LastVideoError;
    public EmoKtvUrlAccessGuide urlAccessGuide;
    private UdonSharpBehaviour[] receivers = new UdonSharpBehaviour[8];
    private bool endPending;
    private VRCUrl endedUrl = VRCUrl.Empty;
    private int activePlaybackId;
    private string activeUrl = "";

    public void BindPlayback(int id, VRCUrl url)
    {
        if (url == null) return;
        activePlaybackId = id;
        activeUrl = url.Get();
    }

    private void Start()
    {
        if (controller != null) controller.AddListener(this);
    }

    public void RegisterCallbackReceiver(UdonSharpBehaviour receiver)
    {
        if (receiver == null) return;
        int free = -1;
        for (int i = 0; i < receivers.Length; i++)
        {
            if (receivers[i] == receiver) return;
            if (free < 0 && !Utilities.IsValid(receivers[i])) free = i;
        }
        if (free >= 0) receivers[free] = receiver;
    }

    public void UnregisterCallbackReceiver(UdonSharpBehaviour receiver)
    {
        for (int i = 0; i < receivers.Length; i++)
            if (receivers[i] == receiver) receivers[i] = null;
    }

    private void Notify(string eventName)
    {
        for (int i = 0; i < receivers.Length; i++)
            if (Utilities.IsValid(receivers[i]) && receivers[i].gameObject.activeInHierarchy)
                receivers[i].SendCustomEvent(eventName);
        if (urlAccessGuide != null && urlAccessGuide.gameObject.activeInHierarchy)
            urlAccessGuide.SendCustomEvent(eventName);
    }

    public VRCUrl GetCurrentURL()
    {
        if (controller != null && controller.KtvMode) return controller.KtvUrl;
        if (endPending) return endedUrl;
        return controller == null ? VRCUrl.Empty : controller.Track.GetVRCUrl();
    }

    public float GetTime() { return audioDriver != null ? audioDriver.PresentationTime : controller == null ? 0f : controller.VideoTime; }
    public float GetPublicTime() { return controller == null ? 0f : controller.VideoTime; }
    public float GetDuration() { return controller == null ? 0f : controller.Duration; }
    public bool IsPlaying() { return controller != null && controller.IsPlaying; }
    public bool IsPaused() { return controller != null && controller.Paused; }
    public bool IsLoading() { return controller != null && controller.IsLoading; }
    public bool IsStopped() { return controller == null || controller.Stopped; }
    public bool IsLive() { return controller != null && controller.IsLive; }
    public bool IsInVideoMode() { return !IsLive(); }
    public bool IsMuted() { return controller != null && controller.Mute; }
    public float GetVolume() { return controller == null ? 0f : controller.Volume; }
    public bool IsLooping() { return controller != null && controller.Loop; }
    public bool CanControlVideoPlayer()
    {
        return session != null && session.CanRequestControl;
    }

    public bool AcquireControl()
    {
        return session != null && controller != null && session.gameObject == controller.gameObject && session.IsReady;
    }

    public bool PlayVideo(VRCUrl url)
    {
        if (VRCUrl.IsNullOrEmpty(url) || !AcquireControl()) return false;
        endPending = false;
        if (controller.KtvMode) return false;
        controller.PlayTrack(Track.New(VideoPlayerType.AVProVideoPlayer, string.Empty, url));
        return true;
    }

    public void StopVideo()
    {
        if (!AcquireControl()) return;
        if (controller.KtvMode) { controller.KtvStop(); return; }
        endPending = false;
        controller.Stopped = true;
    }

    public void SetLooping(bool value)
    {
        if (controller != null && controller.KtvMode) { controller.KtvSetLoop(value); return; }
        if (AcquireControl()) controller.Loop = value;
    }

    public void SetVolume(float value)
    {
        if (controller != null) controller.Volume = Mathf.Clamp01(value);
    }

    public void ToggleMute()
    {
        if (controller != null) controller.Mute = !controller.Mute;
    }

    public void ToggleLoop() { if (session != null) session.RequestLoop(!session.IsLooping); }

    public void SetPaused(bool value)
    {
        if (controller != null && controller.KtvMode) { controller.KtvSetPaused(value); return; }
        if (!AcquireControl() || IsStopped() || IsLoading() || controller.Paused == value) return;
        controller.Paused = value;
    }

    public void TogglePlayback()
    {
        if (session == null) return;
        if (controller != null && controller.KtvMode)
        {
            if (controller.KtvPhase == 5) session.RequestPrepareRetry();
            else if (controller.KtvPhase == 1 && audioDriver != null) audioDriver.ReloadLocal();
            else session.RequestPause(controller.KtvPhase == 2);
            return;
        }
        if (IsStopped() && !IsLoading()) session.RequestRestart();
        else if (IsLive()) session.RequestSkip();
        else session.RequestPause(!session.IsPaused);
    }

    public void SeekTo(float time)
    {
        if (controller != null && controller.KtvMode) { controller.KtvSeek(time); return; }
        float duration = GetDuration();
        if (IsLive() || IsStopped() || IsLoading() || duration <= 0 || !AcquireControl()) return;
        controller.SetTime(Mathf.Clamp(time, 0, duration));
        Notify("OnEmoVideoSeek");
    }

    public void Reload()
    {
        if (urlAccessGuide != null && urlAccessGuide.TryRetryApi()) return;
        if (urlAccessGuide != null && urlAccessGuide.TryReloadVideoOnly()) return;
        // A denied authority may have already timed out the shared preparation.
        // Reuse the existing permission-checked retry for that failed state.
        if (urlAccessGuide != null && urlAccessGuide.AudioDenied && controller != null &&
            controller.KtvMode && controller.KtvPhase == 5 && session != null && session.CanRequestControl)
        {
            TogglePlayback();
            Notify("OnEmoVideoReload");
            return;
        }
        if (audioDriver != null) { audioDriver.ReloadLocal(); Notify("OnEmoVideoReload"); return; }
        if (controller == null || IsStopped() || IsLoading()) return;
        endPending = false;
        Notify("OnEmoVideoReload");
        controller.Reload();
    }

    public void SetHallMediaSuspended(bool suspended)
    {
        if (HallMediaSuspended == suspended) return;
        HallMediaSuspended = suspended;
        if (audioDriver != null) audioDriver.HallMediaZoneChanged();
        var pool = session != null ? session.urlPool : null;
        if (pool != null)
        {
            pool.HallMediaZoneChanged();
            if (suspended && pool.requests != null && pool.requests.musicVideo != null)
                pool.requests.musicVideo.ClearSong();
        }
        if (hallLyricsScreen != null) hallLyricsScreen.HallMediaZoneChanged();
    }

    public void StopLocalPoolPlayback()
    {
        if (controller != null && controller.KtvMode) return;
        if (controller == null) return;
        if (controller.VideoPlayerHandle != null) controller.VideoPlayerHandle.Stop();
        if (session != null && session.urlPool != null && session.urlPool.requests != null && session.urlPool.requests.musicVideo != null)
            session.urlPool.requests.musicVideo.ClearSong();
    }

    public void ReloadLocalPoolPlayback()
    {
        if (audioDriver != null) { audioDriver.ReloadLocal(); return; }
        if (controller != null && !controller.Stopped && !controller.IsLoading) controller.Reload();
    }

    public override void OnUrlChanged()
    {
        endPending = false;
        if (controller.Track.GetVRCUrl().Get() != activeUrl) activePlaybackId = 0;
        if (session != null) session.OnMediaLoad();
        Notify("OnEmoVideoLoadStart");
    }
    public override void OnVideoRetry() { Notify("OnEmoVideoLoadStart"); }
    public override void OnVideoStart() { if (session != null) session.OnMediaPlay(); Notify("OnEmoVideoPlay"); }
    public override void OnVideoPlay() { Notify("OnEmoVideoUnpause"); }
    public override void OnVideoPause() { Notify("OnEmoVideoPause"); }
    public override void OnVideoStop() { if (session != null) session.OnMediaStop(); if (!endPending) Notify("OnEmoVideoStop"); }
    public override void OnVideoError(VideoError error) { LastVideoError = error; endPending = false; if (session != null) session.OnMediaError(); Notify("OnEmoVideoError"); }
    public void LocalReady() { Notify("OnEmoVideoReady"); }
    public void LocalLoading() { if (session != null) session.OnMediaLoad(); Notify("OnEmoVideoLoadStart"); }
    public void LocalStarted() { if (session != null) session.OnMediaPlay(); Notify("OnEmoVideoPlay"); }
    public void LocalFailed(VideoError error) { LastVideoError = error; if (session != null) session.OnMediaError(); Notify("OnEmoVideoError"); }
    public void LocalStateChanged() { Notify(IsPaused() ? "OnEmoVideoPause" : "OnEmoVideoUnpause"); }
    public override void OnPlayerChanged() { Notify("OnEmoVideoModeChange"); }
    public override void OnTrackSynced(string url)
    {
        // Yama raises this before applying the received track.
        SendCustomEventDelayedFrames(nameof(RefreshSyncedState), 1);
    }
    public void RefreshSyncedState() { if (session != null) session.ObserveMedia(); Notify("OnEmoVideoDeserialization"); }

    public override void OnVideoEnd()
    {
        if (endPending) return;
        endedUrl = GetCurrentURL();
        endPending = true;
        if (session != null && endedUrl.Get() == activeUrl) session.RecordMediaEnd(activePlaybackId, endedUrl);
        // VideoPlayerHandle stops AFTER notifying listeners. Start the next track
        // on the next frame so that stop cannot cancel the new load.
        SendCustomEventDelayedFrames(nameof(FinishVideoEnd), 1);
    }

    public void FinishVideoEnd()
    {
        if (!endPending) return;
        if (IsLoading()) { endPending = false; return; }
        Notify("OnEmoVideoEnd");
        endPending = false;
        if (IsStopped() && !IsLoading()) Notify("OnEmoVideoStop");
    }
}
