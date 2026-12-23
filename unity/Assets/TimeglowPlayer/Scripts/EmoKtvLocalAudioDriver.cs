using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.SDK3.Components.Video;
using Yamadev.YamaStream;

[DefaultExecutionOrder(20)]
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvLocalAudioDriver : UdonSharpBehaviour
{
    public Controller core;
    public EmoKtvVideoPlayer player;
    public EmoKtvUrlPoolClient transport;
    public EmoKtvPitchProcessor pitch;
    public EmoKtvDecoderRelay[] slots;
    public AudioSource[] firstSources, secondSources;
    public Animator[] slotAnimators;
    public string Status = "";
    public int LoadCount;
    [System.NonSerialized] public int StreamRevision;
    public float PresentationTime => pitch != null && pitch.Eligible ? pitch.PresentationTime :
        Mathf.Max(0f, MediaTime - core.KtvPresentationDelay);
    public void RefreshAudioPipeline()
    {
        if (active >= 0 && HasReadyAudio) SeekMedia(MediaTime);
        nextSync = 0f;
    }
    private void SeekMedia(float position)
    {
        if (active < 0) return;
        StreamRevision++; slots[active].handle.VideoTime = position;
    }
    public bool DiagnosticLogging;
    [System.NonSerialized] public string LoadStage = "idle";
    [System.NonSerialized] public float HeartbeatAt;
    private int observedPlayback = -1, dispatchRecoveryAttempts;
    private string observedStage = "";
    private float nextLoadObservation, nextStallLog, dispatchRecoveryAt;
    public bool HasReadyAudio => active >= 0 && slots[active].handle.IsReady;
    public bool IsLoading => active >= 0 && slots[active].handle.IsLoading;
    public bool IsPlaying => active >= 0 && slots[active].handle.IsReady && slots[active].handle.IsPlaying;
    public bool HasNaturalEnded => naturalEnd;
    public bool MatchesCurrentTrack => active >= 0 && core != null &&
        playback == core.KtvPlaybackId && audio == core.KtvAudioRevision && content == core.KtvContentId;
    public bool IsCurrentRankAudioPlaying => aligned && IsPlaying && HasReadyAudio &&
        playback == core.KtvPlaybackId && audio == core.KtvAudioRevision && content == core.KtvContentId;
    public float MediaTime => active >= 0 && slots[active].handle.IsReady ? slots[active].handle.VideoTime : core.KtvPublicPosition;
    public float MediaDuration => HasReadyAudio ? slots[active].handle.Duration : 0f;
    public int ActiveSlot => active;
    public AudioSource[] CurrentSources() { return active == 0 ? firstSources : active == 1 ? secondSources : emptySources; }
    private AudioSource[] emptySources = new AudioSource[0];
    private int active = -1, previous = -1, job, playback, clockRevision = -1, endSeekClock = -1;
    private string audio = "", content = "";
    private float nextTick, retryAt, nextSync, alignAt, alignUntil, reportedAt, loadedRate;
    private float lastDecodeLead;
    private int retries;
    private bool startRequested, aligned, reloadRequested, naturalEnd, waitingQuarantineForRetry;
    private int previousPhase;
    private bool forceLocalSync;
    private float nextDiagnostic;
    private float[] outputSamples = new float[256];

    private void Start()
    {
        if (DiagnosticLogging) Debug.Log("[EmoKTV Native] initialized slots=" + slots.Length);
        for (int i = 0; i < slots.Length; i++)
        {
            slots[i].driver = this; slots[i].handle.Listener = slots[i];
            slots[i].handle.ManagedLifecycle = true; slots[i].handle.PreloadBeforePlay = true;
            slots[i].handle.Loop = false;
        }
        Silence();
    }

    public void KtvStateChanged() { nextTick = nextSync = 0f; }

    private void ObserveLoading(float now)
    {
        HeartbeatAt = now;
        if (now < nextLoadObservation) return;
        nextLoadObservation = now + 1f;
        if (core == null) { LoadStage = "unbound"; return; }
        if (core.KtvPhase != 1)
        {
            LoadStage = core.KtvPhase == 2 ? "playing" : core.KtvPhase == 3 ? "paused" : "idle";
            observedPlayback = -1;
            return;
        }
        if (!core.KtvMode) LoadStage = "mode-off";
        else if (player != null && player.HallMediaSuspended) LoadStage = "suspended";
        else if (!core.KtvHasSnapshot) LoadStage = "waiting-snapshot";
        else if (VRCUrl.IsNullOrEmpty(core.KtvUrl) || core.KtvAudioRevision == "") LoadStage = "waiting-address";
        else if (transport != null && !transport.AllowsUrl(core.KtvUrl)) LoadStage = "waiting-lease";
        else if (active < 0) LoadStage = "waiting-decoder";
        else if (slots[active].handle.HasScheduledLoad) LoadStage = "waiting-dispatch";
        else if (!slots[active].handle.IsReady) LoadStage = "decoder-loading";
        else LoadStage = "waiting-clock";
        bool changed = observedPlayback != core.KtvPlaybackId || observedStage != LoadStage;
        if (!changed && (now < nextStallLog || LoadStage == "suspended" || LoadStage == "mode-off")) return;
        observedPlayback = core.KtvPlaybackId; observedStage = LoadStage; nextStallLog = now + 15f;
        string first = slots != null && slots.Length > 0 && slots[0] != null && slots[0].handle != null ? slots[0].handle.LoadState : "missing";
        string second = slots != null && slots.Length > 1 && slots[1] != null && slots[1].handle != null ? slots[1].handle.LoadState : "missing";
        string message = "[EmoKTV Load] playback=" + core.KtvPlaybackId + " stage=" + LoadStage +
            " active=" + active + " loads=" + LoadCount + " first=" + first + " second=" + second +
            " dispatchRetries=" + dispatchRecoveryAttempts;
        if (changed) Debug.Log(message);
        else Debug.LogWarning(message + " stalled=true");
    }

    private void RecoverScheduledLoad(float now)
    {
        if (active < 0 || now < dispatchRecoveryAt || dispatchRecoveryAttempts >= 2 ||
            transport == null || transport.requests == null || !slots[active].handle.HasScheduledLoad) return;
        dispatchRecoveryAttempts++; dispatchRecoveryAt = now + 12f;
        Debug.LogWarning("[EmoKTV Load] playback=" + core.KtvPlaybackId +
            " action=retry-dispatch attempt=" + dispatchRecoveryAttempts);
        transport.requests.RetryVideoDispatch(slots[active].handle);
    }
    public void ForceLocalSync() { forceLocalSync = true; nextTick = 0f; }
    public void LocalDelayChanged()
    {
        if (pitch == null || !pitch.Eligible) ForceLocalSync();
        else nextTick = 0f;
    }

    public void RealignAfterPitch()
    {
        Silence();
        aligned = false;
        alignAt = Time.realtimeSinceStartup + .1f;
        alignUntil = Time.realtimeSinceStartup + 8f;
        ForceLocalSync();
    }
    public bool NeedsPositionCorrection(float difference, bool force)
    { return Mathf.Abs(difference) >= (force ? .001f : .3f); }
    private float EndMargin(float duration) { return duration > 0f ? Mathf.Min(.5f, duration * .25f) : 0f; }
    private float EndSeekMargin(float duration) { return duration > 0f ? Mathf.Min(.25f, duration * .15f) : 0f; }
    public float MediaTarget(float elapsed, float offset, float duration, bool loop, bool live)
    {
        float target = elapsed + offset;
        if (target < 0f || live || duration <= 0f) return target;
        return loop ? Mathf.Repeat(target, duration) : Mathf.Clamp(target, 0f, duration);
    }
    public void HallMediaZoneChanged()
    {
        if (player != null && player.HallMediaSuspended) RetireActive();
        retries = 0;
        retryAt = nextTick = nextSync = 0f;
        reloadRequested = false;
        waitingQuarantineForRetry = false;
        forceLocalSync = true;
        if (core != null) previousPhase = core.KtvPhase;
    }

    public void ReloadLocal()
    {
        if (player != null && player.HallMediaSuspended) return;
        if (transport != null) transport.RetryCurrent();
        reloadRequested = true; waitingQuarantineForRetry = false; retryAt = 0; retries = 0; nextTick = 0;
    }

    private int ReusableSlotCount()
    {
        int count = 0;
        if (slots == null) return 0;
        for (int i = 0; i < slots.Length; i++)
            if (slots[i] != null && slots[i].handle != null && slots[i].handle.CanReuse) count++;
        return count;
    }

    private bool Current(EmoKtvDecoderRelay relay)
    {
        return active >= 0 && relay == slots[active] && relay.handle.DecodeJob == job &&
            playback == core.KtvPlaybackId && audio == core.KtvAudioRevision && content == core.KtvContentId;
    }

    private void Silence()
    {
        if (core != null) { core.KtvSilent = true; core.UpdateAudio(); }
        for (int i = 0; i < firstSources.Length; i++) if (firstSources[i] != null) firstSources[i].mute = true;
        for (int i = 0; i < secondSources.Length; i++) if (secondSources[i] != null) secondSources[i].mute = true;
    }

    private void RetireActive()
    {
        if (pitch != null) pitch.ResetForTrackChange();
        Silence();
        if (active >= 0) { slots[active].handle.Stop(); previous = active; }
        active = -1; endSeekClock = -1; startRequested = aligned = naturalEnd = false;
    }

    private bool BeginLoad()
    {
        if (player != null && player.HallMediaSuspended) return false;
        VRCUrl url = core.KtvUrl;
        if (VRCUrl.IsNullOrEmpty(url) || core.KtvAudioRevision == "" || transport != null && !transport.AllowsUrl(url))
        {
            string waiting = transport == null ? "" : transport.CurrentStatus();
            Status = waiting != "" ? waiting : "正在确认播放地址";
            return false;
        }
        // Keep the last clean slot reserved for track switches or explicit reloads while the other slot is quarantined.
        if (waitingQuarantineForRetry)
        { Status = "音频加载超时，可切歌或重载本机"; return false; }
        int free = -1;
        for (int i = 0; i < slots.Length; i++) if (slots[i].handle.CanReuse && i != previous) { free = i; break; }
        if (free < 0)
            for (int i = 0; i < slots.Length; i++) if (slots[i].handle.CanReuse) { free = i; break; }
        if (free < 0) { Status = "播放器正在回收，请稍候"; return false; }
        waitingQuarantineForRetry = false;
        active = free; job++; playback = core.KtvPlaybackId; audio = core.KtvAudioRevision; content = core.KtvContentId;
        clockRevision = -1; endSeekClock = -1; loadedRate = core.KtvRate; startRequested = aligned = naturalEnd = false;
        Silence(); if (pitch != null) pitch.ResetForTrackChange();
        core.KtvSelectAudio(slots[active].handle, active == 0 ? firstSources : secondSources);
        if (slotAnimators != null && active < slotAnimators.Length && slotAnimators[active] != null)
        { slotAnimators[active].SetFloat("Speed", loadedRate); slotAnimators[active].Update(0f); }
        slots[active].handle.DecodeJob = job; slots[active].handle.PlayUrl(url); LoadCount++;
        if (player != null) player.LocalLoading();
        dispatchRecoveryAttempts = 0; dispatchRecoveryAt = Time.realtimeSinceStartup + 12f;
        reportedAt = 0; Status = "正在加载音频"; return true;
    }

    private void Update()
    {
        float now = Time.realtimeSinceStartup;
        ObserveLoading(now);
        if (DiagnosticLogging && core != null && now >= nextDiagnostic)
        {
            nextDiagnostic = now + 2f;
            Debug.Log("[EmoKTV Native] playback=" + core.KtvPlaybackId + " phase=" + core.KtvPhase +
                " active=" + active + " ready=" + HasReadyAudio + " playing=" + IsPlaying +
                " public=" + core.KtvPublicPosition.ToString("F3") + " native=" + MediaTime.ToString("F3") +
                " output=" + core.KtvCanOutput + " aligned=" + aligned + " loads=" + LoadCount +
                " rms=" + OutputRms().ToString("F6") + " status=" + Status +
                " snapshot=" + core.KtvHasSnapshot + " mode=" + core.KtvMode +
                " suspended=" + (player != null && player.HallMediaSuspended) +
                " address=" + !VRCUrl.IsNullOrEmpty(core.KtvUrl) + " audioId=" + (core.KtvAudioRevision != "") +
                " allowed=" + (transport == null || transport.AllowsUrl(core.KtvUrl)) +
                " scheduled=" + (active >= 0 && slots[active].handle.HasScheduledLoad) +
                " duration=" + MediaDuration.ToString("F3"));
        }
        if (core == null || !core.KtvMode || (player != null && player.HallMediaSuspended) || now < nextTick) return;
        nextTick = now + .1f;
        if (!core.KtvHasSnapshot) { Status = "等待房间播放状态"; return; }
        if (previousPhase == 5 && core.KtvPhase == 1)
        { reloadRequested = true; if (transport != null) transport.RetryCurrent(); }
        previousPhase = core.KtvPhase;
        bool changed = playback != core.KtvPlaybackId || audio != core.KtvAudioRevision || content != core.KtvContentId;
        if (changed || reloadRequested || active >= 0 && loadedRate != core.KtvRate)
        {
            RetireActive(); playback = core.KtvPlaybackId; audio = core.KtvAudioRevision; content = core.KtvContentId;
            retries = 0; retryAt = 0; reloadRequested = false; waitingQuarantineForRetry = false;
        }
        if (core.KtvPhase == 0 || core.KtvPhase == 4 || core.KtvPhase == 5)
        { if (active >= 0) RetireActive(); waitingQuarantineForRetry = false; Status = core.KtvPhase == 5 ? "本次播放准备失败，可重试或切歌" : ""; return; }
        bool pitchEnabled = pitch != null && pitch.Eligible;
        if (naturalEnd)
        {
            if (active < 0) { naturalEnd = false; return; }
            var endedHandle = slots[active].handle;
            if (core.KtvPhase == 1)
            {
                if (endedHandle.IsReady)
                {
                    if (pitchEnabled && !pitch.ReadyAtStart()) pitch.BypassCurrentPlayback();
                    if (now - reportedAt >= 1.5f)
                    { reportedAt = now; core.KtvReportReady(playback, audio, endedHandle.Duration); }
                    Status = "音频已就绪，正在同步起播";
                }
                return;
            }
            if (!endedHandle.IsReady || !core.KtvCanOutput) return;
            if (!core.KtvLooping && clockRevision == core.KtvClockRevision) return;
            if (!core.KtvLooping && clockRevision < 0 && pitchEnabled && pitch.HasStartInBuffer)
            {
                clockRevision = core.KtvClockRevision;
                return;
            }
            float endLead = pitchEnabled ? (core.KtvPhase == 2 ? pitch.DecodeAhead : 0f) : core.VideoStandardDelay;
            float loopTarget = MediaTarget(core.KtvElapsedPosition, endLead, core.KtvDuration, core.KtvLooping, core.KtvIsLive);
            if (loopTarget < 0f) { Silence(); return; }
            float endedDuration = endedHandle.Duration;
            if (!core.KtvIsLive && endedDuration > 0f && loopTarget >= endedDuration - EndMargin(endedDuration))
            {
                if (!core.KtvLooping) clockRevision = core.KtvClockRevision;
                return;
            }
            StreamRevision++;
            endedHandle.ContinuePrepared(loopTarget);
            if (!core.KtvLooping) clockRevision = core.KtvClockRevision;
            if (!aligned) { alignAt = now + .1f; alignUntil = now + 8f; }
            naturalEnd = false; endSeekClock = -1; nextSync = 0; return;
        }
        if (active < 0)
        {
            if (waitingQuarantineForRetry)
            {
                if (slots.Length > 0 && ReusableSlotCount() >= slots.Length && retries <= 3)
                {
                    waitingQuarantineForRetry = false; retryAt = now + 5.1f;
                    if (transport != null) transport.RetryCurrent();
                    Status = "音频加载失败，正在确认播放状态";
                }
                return;
            }
            if (retries <= 3 && now >= retryAt) BeginLoad();
            return;
        }
        var handle = slots[active].handle;
        RecoverScheduledLoad(now);
        if (handle.IsReady && core.KtvPhase == 1)
        {
            if (pitchEnabled && !startRequested)
            {
                SeekMedia(0f);
                handle.StartPrepared();
                startRequested = true;
                alignAt = now + .1f; alignUntil = now + 8f;
            }
            if (pitchEnabled && !pitch.ReadyAtStart())
            {
                if (now < alignUntil)
                { Status = "正在准备音调缓冲"; return; }
                pitch.BypassCurrentPlayback();
            }
            if (now - reportedAt >= 1.5f)
            { reportedAt = now; core.KtvReportReady(playback, audio, handle.Duration); }
            Status = "音频已就绪，正在同步起播"; return;
        }
        if (!handle.IsReady || !core.KtvCanOutput) return;
        float lead = pitchEnabled ? (core.KtvPhase == 2 ? pitch.DecodeAhead : 0f) : core.VideoStandardDelay;
        if (pitchEnabled && lead != lastDecodeLead) nextSync = 0f;
        lastDecodeLead = lead;
        float target = MediaTarget(core.KtvElapsedPosition, lead, core.KtvDuration, core.KtvLooping, core.KtvIsLive);
        if (target < 0f) { Silence(); handle.Pause(); return; }
        float mediaDuration = handle.Duration;
        if (!core.KtvIsLive && mediaDuration > 0f) target = Mathf.Clamp(target, 0f, mediaDuration);
        bool atEnd = !core.KtvIsLive && !core.KtvLooping && mediaDuration > 0f && target >= mediaDuration - EndMargin(mediaDuration);
        if (!atEnd) endSeekClock = -1;
        float seekTarget = atEnd ? Mathf.Min(target, Mathf.Max(0f, mediaDuration - EndSeekMargin(mediaDuration))) : target;
        bool nearEnd = atEnd && handle.VideoTime >= Mathf.Max(0f, mediaDuration - Mathf.Min(2.5f, mediaDuration * .5f));
        bool newClock = clockRevision != core.KtvClockRevision;
        if (newClock && startRequested && !core.KtvIsLive && !nearEnd && Mathf.Abs(handle.VideoTime - target) > .4f)
        { Silence(); aligned = false; alignAt = now + .1f; alignUntil = now + 8f; }
        if (!startRequested)
        {
            SeekMedia(seekTarget);
            if (atEnd) endSeekClock = core.KtvClockRevision;
            handle.StartPrepared(); startRequested = true;
            alignAt = now + .1f; alignUntil = now + 8f; aligned = false;
        }
        if (newClock || forceLocalSync || !aligned || now >= nextSync)
        {
            if (!core.KtvIsLive && NeedsPositionCorrection(handle.VideoTime - target, forceLocalSync))
            {
                if (!atEnd) SeekMedia(target);
                else if (!nearEnd && (newClock || forceLocalSync || !aligned) && endSeekClock != core.KtvClockRevision)
                { SeekMedia(seekTarget); endSeekClock = core.KtvClockRevision; }
            }
            forceLocalSync = false;
            clockRevision = core.KtvClockRevision; nextSync = now + 5f;
            if (newClock && player != null) player.LocalStateChanged();
        }
        if (core.KtvPhase == 3) handle.Pause(); else handle.Play();
        if (!aligned && now >= alignAt)
        {
            bool endSatisfied = atEnd && (nearEnd || endSeekClock == core.KtvClockRevision);
            bool matches = core.KtvIsLive || endSatisfied || Mathf.Abs(handle.VideoTime - target) <= .4f;
            bool running = core.KtvPhase == 3 || handle.IsPlaying;
            if (matches && running)
            { aligned = true; core.KtvSilent = false; core.UpdateAudio(); Status = ""; }
            else if (now >= alignUntil) { DecoderFailed(slots[active], VideoError.PlayerError); return; }
        }
    }

    public void DecoderReady(EmoKtvDecoderRelay relay)
    {
        if (!Current(relay)) return;
        reportedAt = 0; KtvStateChanged();
        if (player != null) player.LocalReady();
    }
    public void DecoderStarted(EmoKtvDecoderRelay relay)
    { if (Current(relay) && player != null) player.LocalStarted(); }
    public void DecoderFailed(EmoKtvDecoderRelay relay, VideoError error)
    {
        if (!Current(relay)) return;
        RetireActive(); retries++; retryAt = Time.realtimeSinceStartup + 5.1f;
        if (!relay.handle.CanReuse && slots.Length > 1 && ReusableSlotCount() <= 1)
        {
            waitingQuarantineForRetry = true;
            Status = "音频加载超时，可切歌或重载本机";
        }
        else
        {
            waitingQuarantineForRetry = false;
            if (transport != null) transport.RetryCurrent();
            Status = retries <= 3 ? "音频加载失败，正在确认播放状态" : "音频加载失败，可重载本机或切歌";
        }
        if (player != null) player.LocalFailed(error);
    }
    public void DecoderEnded(EmoKtvDecoderRelay relay)
    {
        if (!Current(relay)) return;
        naturalEnd = true;
        if (!core.KtvLooping) core.KtvReportEnd(playback, audio);
    }
    public void TextureUpdated(EmoKtvDecoderRelay relay)
    { if (Current(relay)) core.OnTextureUpdated(); }

    private float OutputRms()
    {
        if (active < 0 || !aligned) return 0f;
        AudioSource[] sources = pitch != null && pitch.Eligible ? pitch.speakers : active == 0 ? firstSources : secondSources;
        for (int i = 0; i < sources.Length; i++)
        {
            AudioSource source = sources[i];
            if (source == null || !source.enabled || source.mute || source.volume <= 0f) continue;
            source.GetOutputData(outputSamples, 0);
            float sum = 0f;
            for (int j = 0; j < outputSamples.Length; j++) sum += outputSamples[j] * outputSamples[j];
            return Mathf.Sqrt(sum / outputSamples.Length);
        }
        return 0f;
    }
}
