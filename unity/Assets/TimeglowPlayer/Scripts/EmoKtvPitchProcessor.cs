using UdonSharp;
using UnityEngine;
using Yamadev.YamaStream;

[DefaultExecutionOrder(-60)]
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvPitchProcessor : UdonSharpBehaviour
{
    public const int HopFrames = 1536;
    private const int OverlapFrames = 384;
    private const int CorrelationStride = 32;
    private const int SearchFrames = 320;
    public const int FilterPhases = 32;
    public const int FilterTaps = 4;
    public const int MaxSemitones = 12;
    public const int CoefficientCount = (2 * MaxSemitones + 1) * FilterPhases * FilterTaps;
    // One octave up can read twice as many source frames as one output grain.
    private const int CaptureFrames = 2 * (HopFrames + OverlapFrames) + 2 * (SearchFrames + FilterTaps);
    private const int CaptureHistoryFrames = 65536;
    private const int ClipFrames = HopFrames * 128;
    private const float StartAhead = .035f;
    private const float OutputReserve = .07f;
    private const float UnderrunExtraReserve = .06f;
    private const float UnderrunRestartCooldown = .08f;
    private const float UnscheduledRecoverSeconds = 2f;
    private const float SilentTapBypassSeconds = 6f;
    private const float AutomaticLead = .62f;
    private const float DecodeReserve = .58f;
    private const float MinimumTrackDuration = 2.5f;
    public const float MaxChorusOffset = 1.5f;

    public EmoKtvSessionController session;
    public EmoKtvLocalAudioDriver driver;
    public EmoKtvAccompaniment accompaniment;
    public EmoKtvAiPcmBuffer input, output;
    public EmoKtvPitchGpu gpu;
    public AudioSource[] taps, speakers;
    public float decoderLead = .86f;
    public float[] resampleCoefficients;
    public bool diagnostics;

    [System.NonSerialized] public int Generation, Underruns;
    [System.NonSerialized] public bool Audible;
    [System.NonSerialized] public int AudibleSemitones;
    [System.NonSerialized] public float AudibleTime;
    [System.NonSerialized] public float BufferLead;
    [System.NonSerialized] public float MaxProcessingMs;
    [System.NonSerialized] public int OffsetRevision;

    private Controller core;
    private AudioClip clip;
    private float[] left = new float[CaptureFrames], right = new float[CaptureFrames];
    private float[] grain = new float[(HopFrames + OverlapFrames) * 2];
    private float[] overlap = new float[OverlapFrames * 2];
    private int[] correlationOffsets = new int[OverlapFrames / CorrelationStride];
    private float[] block = new float[HopFrames * 2];
    private int slot = -1, playback = -1, stream = -1, rate;
    private int bypassPlayback = -1, recoveryCount, scheduleClock;
    private int captureOrigin, queuedFrame;
    private bool reprimePending, signalSeen;
    private float recoveryWindow, reprimeDeadline, gpuProgressAt, restartAfter, unscheduledSince, silentSince;
    private int[] tones = new int[ClipFrames / HopFrames];
    private int lastRenderedTone;
    private float nextLog;
    private bool scheduled;
    private double scheduledAt;
    private double offsetFadeAt;
    private float outputOffset, presentedOffset, retainedDecodeLead;
    private int leadPlayback = -1;

    public bool SupportsTrack => driver != null && driver.core != null && driver.core.KtvMode &&
        (session == null || session.LobbyMode == 0) &&
        !driver.core.KtvIsLive && !driver.core.KtvLooping && Mathf.Abs(driver.core.KtvRate - 1f) < .001f &&
        (driver.MediaDuration <= 0f || driver.MediaDuration >= MinimumTrackDuration) &&
        (driver.core.KtvDuration <= 0f || driver.core.KtvDuration >= MinimumTrackDuration);
    public bool Eligible
    {
        get
        {
#if UNITY_ANDROID
            return false;
#else
            return SupportsTrack && driver.core.KtvPlaybackId != bypassPlayback &&
                resampleCoefficients != null && resampleCoefficients.Length == CoefficientCount &&
                (AudioSettings.outputSampleRate == 44100 || AudioSettings.outputSampleRate == 48000);
#endif
        }
    }
    public bool Primed => output != null && output.Primed && output.Frames > HopFrames;
    public bool HasStartInBuffer => Primed && FrameAt(0f) >= Mathf.Max(0, output.Frames - ClipFrames);
    public float SongTime => core == null ? 0f : core.KtvPublicPosition;
    private float ElapsedSongTime => core == null ? 0f : core.KtvElapsedPosition;
    public float PresentationTime
    {
        get
        {
            if (Audible) return AudibleTime;
            float position = Mathf.Max(0f, ElapsedSongTime + outputOffset);
            return core != null && core.KtvDuration > 0f ? Mathf.Min(position, core.KtvDuration) : position;
        }
    }
    public float RequestedOffset => core == null ? 0f : Mathf.Clamp(core.VideoStandardDelay, -MaxChorusOffset, MaxChorusOffset);
    public float AppliedOffset => presentedOffset;
    public float MaximumDecodeAhead => Mathf.Max(decoderLead, MaxChorusOffset + DecodeReserve);
    public float DecodeAhead => Mathf.Max(Mathf.Max(decoderLead, retainedDecodeLead), Mathf.Max(AutomaticLead, RequestedOffset) + DecodeReserve);
    public float OffsetGain => offsetFadeAt == 0 ? 1f : Mathf.Clamp01((float)(AudioSettings.dspTime - offsetFadeAt) / .025f);

    public bool ReadyAtStart()
    {
        if (!Primed || driver == null || driver.core == null || !driver.MatchesCurrentTrack ||
            slot < 0 || slot != driver.ActiveSlot || playback != driver.core.KtvPlaybackId ||
            stream != driver.StreamRevision) return false;
        float preRoll = Mathf.Max(AutomaticLead, RequestedOffset) + .12f;
        if (driver.MediaDuration > 0f) preRoll = Mathf.Min(preRoll, driver.MediaDuration * .75f);
        return FrameAt(0f) >= 0 && FrameAt(preRoll) < output.Frames;
    }

    private int FrameAt(float position)
    { return Mathf.RoundToInt((position - output.FirstMediaTime) * rate); }

    private void StopSpeakers()
    {
        if (speakers != null) for (int i = 0; i < speakers.Length; i++)
        {
            if (speakers[i] == null) continue;
            speakers[i].Stop();
            speakers[i].mute = true;
            speakers[i].volume = 0f;
        }
        scheduled = Audible = false;
    }

    private void ResetStream()
    {
        StopSpeakers();
        if (taps != null) for (int i = 0; i < taps.Length; i++)
        {
            if (taps[i] == null) continue;
            taps[i].volume = 0f;
            taps[i].mute = true;
        }
        if (input != null) input.End();
        if (output != null) output.End();
        slot = -1;
        reprimePending = false;
        signalSeen = false;
        AudibleTime = 0f;
        BufferLead = 0f;
        restartAfter = 0f;
        unscheduledSince = 0f;
        silentSince = 0f;
        if (clip != null)
        {
            if (speakers != null) for (int i = 0; i < speakers.Length; i++) if (speakers[i] != null) speakers[i].clip = null;
            Destroy(clip);
            clip = null;
        }
    }

    public void ResetForTrackChange()
    {
        ResetStream();
        playback = -1;
        stream = -1;
    }

    public void BypassCurrentPlayback()
    {
        bypassPlayback = driver.core.KtvPlaybackId;
        driver.RealignAfterPitch();
        ResetStream();
        Debug.Log("[EmoKTV Pitch] Restored native audio for playback " + bypassPlayback);
    }

    private void RecoverBuffer()
    {
        Underruns++;
        float now = Time.realtimeSinceStartup;
        if (now - recoveryWindow >= 10f) { recoveryWindow = now; recoveryCount = 0; }
        if (++recoveryCount >= 3) BypassCurrentPlayback();
        else if (driver != null && driver.IsPlaying && driver.HasReadyAudio && driver.MatchesCurrentTrack) BeginStream();
        else ResetStream();
    }

    private void BeginStream()
    {
        ResetStream();
        if (driver == null || core == null || taps == null || speakers == null) return;
        int nextSlot = driver.ActiveSlot;
        if (nextSlot < 0 || nextSlot >= taps.Length || taps[nextSlot] == null) return;
        if (playback != core.KtvPlaybackId)
        {
            recoveryWindow = Time.realtimeSinceStartup; recoveryCount = 0;
            outputOffset = RequestedOffset; presentedOffset = 0f; offsetFadeAt = 0;
        }
        slot = nextSlot;
        playback = core.KtvPlaybackId;
        stream = driver.StreamRevision;
        rate = AudioSettings.outputSampleRate;
        Generation++;
        AudibleSemitones = 0;
        lastRenderedTone = captureOrigin = queuedFrame = 0;
        if (gpu != null) gpu.BeginStream(Generation);
        reprimePending = false;
        System.Array.Clear(tones, 0, tones.Length);
        taps[slot].volume = EmoKtvAccompaniment.CaptureGain;
        taps[slot].mute = false;
        taps[slot].enabled = true;
        if (!taps[slot].isPlaying) taps[slot].Play();
        input.Begin(taps[slot], rate, CaptureHistoryFrames);
        clip = AudioClip.Create("KTV Pitch", ClipFrames, 2, rate, false);
        for (int i = 0; i < speakers.Length; i++) if (speakers[i] != null) speakers[i].clip = clip;
    }

    private float Match(int start)
    {
        float dot = 0f, norm = 1e-16f;
        for (int i = 0; i < correlationOffsets.Length; i++)
        {
            int at = start + correlationOffsets[i];
            int reference = i * (2 * CorrelationStride);
            float a = left[at], b = right[at];
            dot += a * overlap[reference] + b * overlap[reference + 1];
            norm += a * a + b * b;
        }
        return dot / Mathf.Sqrt(norm);
    }

    private int FindOverlap(int center, float ratio)
    {
        for (int i = 0; i < correlationOffsets.Length; i++)
            correlationOffsets[i] = Mathf.RoundToInt(i * CorrelationStride * ratio);
        int best = center;
        float bestScore = Match(center);
        for (int d = -SearchFrames; d <= SearchFrames; d += 64)
        {
            float score = Match(center + d) * (1f - Mathf.Abs(d) * .0004f);
            if (score > bestScore) { bestScore = score; best = center + d; }
        }
        int coarse = best;
        for (int d = -48; d <= 48; d += 8)
        {
            int candidate = coarse + d;
            if (Mathf.Abs(candidate - center) > SearchFrames) continue;
            float score = Match(candidate) * (1f - Mathf.Abs(candidate - center) * .0004f);
            if (score > bestScore) { bestScore = score; best = candidate; }
        }
        return best;
    }

    private bool Render(bool endOfInput, bool retainPcm)
    {
        int start = queuedFrame;
        int semitones = Mathf.Clamp(session.PitchAt(playback, output.FirstMediaTime + start / (float)rate),
            -MaxSemitones, MaxSemitones);
        bool useGpu = semitones != 0 && gpu != null && gpu.processingMaterial != null && !gpu.Failed;
        if (useGpu ? start - output.Frames >= EmoKtvPitchGpu.QueueDepth * HopFrames : start != output.Frames)
            return false;
        float ratio = Mathf.Pow(2f, semitones / 12f);
        int total = HopFrames + OverlapFrames;
        int nominalOffset = Mathf.RoundToInt((1f - ratio) * total * .5f);
        int captureStart = start - captureOrigin;
        int readAt = captureStart + nominalOffset - SearchFrames - FilterTaps;
        int center = SearchFrames + FilterTaps;
        int limit = captureStart + nominalOffset + SearchFrames + Mathf.CeilToInt(total * ratio) + FilterTaps;
        if (semitones == 0) limit = captureStart + total;
        if (!endOfInput && input.Frames < limit) return false;
        if (captureStart > input.Frames + HopFrames || !input.CopyStereo(readAt, limit - readAt, left, right)) return false;
        if (useGpu)
        {
            if (gpu.Submit(start / HopFrames, semitones, ratio, left, right, limit - readAt, overlap, resampleCoefficients))
            {
                if (start == output.Frames) gpuProgressAt = Time.realtimeSinceStartup;
                queuedFrame += HopFrames;
                return true;
            }
            if (!gpu.Failed || start != output.Frames) return false;
        }
        int source = semitones != 0 && start > 0 ? FindOverlap(center, ratio) : center;
        int table = (semitones + MaxSemitones) * FilterPhases * FilterTaps;
        if (semitones == 0)
        {
            float gain = 1f / EmoKtvAccompaniment.CaptureGain;
            for (int i = 0, at = source; i < grain.Length; i += 2, at++)
            {
                grain[i] = left[at] * gain;
                grain[i + 1] = right[at] * gain;
            }
        }
        else
        {
            float position = 0f;
            for (int i = 0; i < grain.Length; i += 2, position += ratio)
            {
                int whole = (int)position;
                int at = source + whole - 1;
                int coefficients = table + (int)((position - whole) * FilterPhases) * FilterTaps;
                float w0 = resampleCoefficients[coefficients], w1 = resampleCoefficients[coefficients + 1];
                float w2 = resampleCoefficients[coefficients + 2], w3 = resampleCoefficients[coefficients + 3];
                grain[i] = left[at] * w0 + left[at + 1] * w1 + left[at + 2] * w2 + left[at + 3] * w3;
                grain[i + 1] = right[at] * w0 + right[at + 1] * w1 + right[at + 2] * w2 + right[at + 3] * w3;
            }
        }
        if (start > 0 && (semitones != 0 || lastRenderedTone != semitones))
        {
            for (int i = 0; i < OverlapFrames; i++)
            {
                int at = i * 2;
                float blend = i / (float)OverlapFrames;
                grain[at] = Mathf.LerpUnclamped(overlap[at], grain[at], blend);
                grain[at + 1] = Mathf.LerpUnclamped(overlap[at + 1], grain[at + 1], blend);
            }
        }
        System.Array.Copy(grain, HopFrames * 2, overlap, 0, overlap.Length);
        System.Array.Copy(grain, 0, block, 0, block.Length);
        if (!WriteBlock(semitones, retainPcm)) return false;
        queuedFrame = output.Frames;
        return true;
    }

    private bool WriteBlock(int semitones, bool retainPcm)
    {
        int start = output.Frames;
        if (!clip.SetData(block, start % ClipFrames)) return false;
        if (retainPcm) output.AppendProcessed(block);
        else output.AdvanceProcessed(HopFrames);
        tones[(start % ClipFrames) / HopFrames] = semitones;
        lastRenderedTone = semitones;
        return true;
    }

    private bool DeliverGpuBlocks(bool retainPcm)
    {
        if (gpu == null || queuedFrame == output.Frames) return true;
        while (queuedFrame > output.Frames && gpu.TryTake(output.Frames / HopFrames, block, overlap))
        {
            if (!WriteBlock(gpu.DeliveredTone, retainPcm)) return false;
            gpuProgressAt = Time.realtimeSinceStartup;
        }
        if (gpu.Failed || queuedFrame > output.Frames && Time.realtimeSinceStartup - gpuProgressAt > .18f)
        {
            gpu.DisableGpu();
            queuedFrame = output.Frames;
            if (diagnostics) Debug.Log("[EmoKTV Pitch] GPU readback stopped; using CPU pitch");
        }
        return true;
    }

    private bool CanReadFrame(int frame)
    {
        return CanReadFrameWithReserve(frame, OutputReserve);
    }

    private bool CanReadFrameWithReserve(int frame, float reserve)
    {
        return frame >= Mathf.Max(0, output.Frames - ClipFrames) && frame + rate * reserve < output.Frames;
    }

    private void UpdatePresentedOffset()
    {
        if (Mathf.Abs(outputOffset - presentedOffset) < .001f) return;
        presentedOffset = outputOffset;
        OffsetRevision++;
        if (accompaniment != null) accompaniment.PitchOutputRepositioned(AudibleTime);
        if (diagnostics) Debug.Log("[EmoKTV Pitch Offset] applied=" + presentedOffset + " room=" + SongTime +
            " output=" + AudibleTime + " stream=" + driver.StreamRevision);
    }

    private void PlayAtRoomPosition()
    {
        // The public clock is capped at the song duration. Delayed listeners' audio still advances after that point.
        float room = ElapsedSongTime;
        float requested = RequestedOffset;
        float target = room + outputOffset;
        float duration = core.KtvDuration;
        int expected = FrameAt(target);
        BufferLead = (output.Frames - expected) / (float)rate;
        if (scheduled && AudioSettings.dspTime >= scheduledAt)
        {
            float corrected = room + requested;
            int correctedFrame = FrameAt(corrected);
            if (Mathf.Abs(requested - outputOffset) >= .001f && corrected >= 0f &&
                (duration <= 0f || corrected < duration) && CanReadFrame(correctedFrame))
            {
                int sample = correctedFrame % ClipFrames;
                offsetFadeAt = AudioSettings.dspTime;
                for (int i = 0; i < speakers.Length; i++) speakers[i].timeSamples = sample;
                outputOffset = requested;
                Audible = true;
                AudibleTime = corrected;
                AudibleSemitones = tones[sample / HopFrames];
                BufferLead = (output.Frames - correctedFrame) / (float)rate;
                UpdatePresentedOffset();
                return;
            }
            if (duration > 0f && target >= duration) { StopSpeakers(); return; }
            int position = speakers[0].timeSamples;
            int wrap = Mathf.RoundToInt((expected - position) / (float)ClipFrames);
            int frame = position + wrap * ClipFrames;
            if (frame >= output.Frames - 128 || Mathf.Abs(frame - expected) > rate * .12f)
            {
                Underruns++;
                StopSpeakers();
                restartAfter = Time.realtimeSinceStartup + UnderrunRestartCooldown;
                return;
            }
            else
            {
                Audible = true;
                AudibleTime = Mathf.Max(0f, output.FirstMediaTime + frame / (float)rate);
                AudibleSemitones = tones[(position % ClipFrames) / HopFrames];
                UpdatePresentedOffset();
            }
        }
        if (scheduled) return;
        if (restartAfter > 0f && Time.realtimeSinceStartup < restartAfter) return;
        float reserve = restartAfter > 0f ? OutputReserve + UnderrunExtraReserve : OutputReserve;
        float requestedTarget = room + requested;
        if (requestedTarget < 0f || duration > 0f && requestedTarget >= duration) return;
        int start = FrameAt(requestedTarget + StartAhead);
        if (CanReadFrameWithReserve(start, reserve)) outputOffset = requested;
        else
        {
            start = FrameAt(target + StartAhead);
            if (target < 0f || duration > 0f && target >= duration || !CanReadFrameWithReserve(start, reserve)) return;
        }
        restartAfter = 0f;
        BufferLead = (output.Frames - FrameAt(room + outputOffset)) / (float)rate;
        ScheduleSpeakers(start, AudioSettings.dspTime + StartAhead);
    }

    private void ScheduleSpeakers(int frame, double dspTime)
    {
        scheduledAt = dspTime;
        scheduleClock = core.KtvClockRevision;
        for (int i = 0; i < speakers.Length; i++)
        {
            speakers[i].timeSamples = frame % ClipFrames;
            speakers[i].PlayScheduled(scheduledAt);
        }
        scheduled = true;
    }

    private void ScheduleRoomStart()
    {
        if (scheduled || !core.KtvClockPublished) return;
        float lead = (core.KtvClockAnchor - VRC.SDKBase.Networking.GetServerTimeInMilliseconds()) / 1000f;
        if (lead < .015f || lead > .55f) return;
        float position = core.KtvAnchorPosition + RequestedOffset;
        if (position < 0f || core.KtvDuration > 0f && position >= core.KtvDuration) return;
        int start = FrameAt(position);
        if (!CanReadFrame(start)) return;
        outputOffset = RequestedOffset;
        ScheduleSpeakers(start, AudioSettings.dspTime + lead);
    }

    private void Update()
    {
        if (driver == null || session == null) return;
        core = driver.core;
        bool route = Eligible && !(driver.player != null && driver.player.HallMediaSuspended) &&
            core.KtvPhase >= 1 && core.KtvPhase <= 3;
        if (core.KtvPitchRoutesAudio != route)
        {
            core.KtvPitchRoutesAudio = route;
            core.UpdateAudio();
        }
        if (!route || driver.ActiveSlot < 0 || !driver.MatchesCurrentTrack)
        {
            if (slot >= 0 || scheduled) ResetStream();
            return;
        }
        if (leadPlayback != core.KtvPlaybackId) { leadPlayback = core.KtvPlaybackId; retainedDecodeLead = 0f; }
        retainedDecodeLead = DecodeAhead;
        if (core.KtvPhase == 3)
        {
            if (slot >= 0 || scheduled) ResetStream();
            return;
        }
        bool playing = driver.IsPlaying && driver.HasReadyAudio;
        if (slot >= 0 && (slot != driver.ActiveSlot || playback != core.KtvPlaybackId || stream != driver.StreamRevision))
            ResetStream();
        if (playing && slot < 0) BeginStream();
        if (slot < 0) return;
        if (playing && slot < taps.Length && taps[slot] != null && !taps[slot].isPlaying) taps[slot].Play();
        if (playing && !input.Tick(driver.MediaTime))
        {
            if (output.Primed && !reprimePending && output.Frames - FrameAt(SongTime + outputOffset) > rate * .25f)
            {
                // The active AVPro tap still has a recent PCM window. Recover
                // from that window while the already rendered audio plays out.
                input.Reprime();
                reprimePending = true;
                reprimeDeadline = Time.realtimeSinceStartup + .15f;
            }
            else RecoverBuffer();
            return;
        }
        if (input.SignalPeak > 1e-8f) { signalSeen = true; silentSince = 0f; }
        if (reprimePending)
        {
            if (scheduled)
            {
                if (core.KtvPhase != 2 || scheduleClock != core.KtvClockRevision) StopSpeakers();
                else if (output.Primed && AudioSettings.dspTime >= scheduledAt && speakers != null && speakers.Length > 0 && speakers[0] != null)
                {
                    int expected = FrameAt(ElapsedSongTime + outputOffset);
                    int position = speakers[0].timeSamples;
                    int wrap = Mathf.RoundToInt((expected - position) / (float)ClipFrames);
                    int frame = position + wrap * ClipFrames;
                    if (frame >= output.Frames - 128 || Mathf.Abs(frame - expected) > rate * .12f)
                    {
                        Underruns++;
                        StopSpeakers();
                        restartAfter = Time.realtimeSinceStartup + UnderrunRestartCooldown;
                    }
                }
            }
            if (!input.Primed)
            {
                if (Time.realtimeSinceStartup >= reprimeDeadline) RecoverBuffer();
                return;
            }
            int origin = Mathf.RoundToInt((input.FirstMediaTime - output.FirstMediaTime) * rate);
            if (output.Frames - origin < -rate * .02f) { RecoverBuffer(); return; }
            captureOrigin = origin;
            reprimePending = false;
        }
        if (input.Primed && !output.Primed)
        {
            float first = input.FirstMediaTime;
            if (core.KtvPhase == 1 && Mathf.Abs(first) < .16f) first = 0f;
            output.BeginProcessed(rate, first);
        }
        if (!output.Primed)
        {
            CheckOutputWatchdogs(playing);
            return;
        }
        bool retainPcm = accompaniment != null && (accompaniment.Requested || accompaniment.State != 0);
        bool endOfInput = (!playing || driver.HasNaturalEnded) && driver.MediaDuration > 0f && SongTime > driver.MediaDuration - DecodeAhead;
        float began = Time.realtimeSinceStartup;
        if (!DeliverGpuBlocks(retainPcm)) { RecoverBuffer(); return; }
        for (int i = 0; i < 8; i++)
        {
            if (!Render(endOfInput, retainPcm)) break;
            if (Time.realtimeSinceStartup - began >= Mathf.Max(.008f, Time.unscaledDeltaTime * .65f)) break;
        }
        MaxProcessingMs = Mathf.Max(MaxProcessingMs, (Time.realtimeSinceStartup - began) * 1000f);
        if (scheduled && scheduleClock != core.KtvClockRevision) StopSpeakers();
        if (core.KtvPhase == 2)
        {
            if (core.KtvCanOutput)
            {
                PlayAtRoomPosition();
                if (playing && !driver.HasNaturalEnded && BufferLead < -.25f &&
                    (core.KtvDuration <= 0f || ElapsedSongTime + outputOffset < core.KtvDuration - .5f))
                { RecoverBuffer(); return; }
                if (CheckOutputWatchdogs(playing)) return;
            }
            else
            {
                unscheduledSince = silentSince = 0f;
                ScheduleRoomStart();
            }
        }
        else unscheduledSince = silentSince = 0f;
        if (diagnostics && Time.realtimeSinceStartup >= nextLog)
        {
            nextLog = Time.realtimeSinceStartup + 1f;
            Debug.Log("[EmoKTV Pitch] playback=" + playback + " clock=" + core.KtvClockRevision +
                " generation=" + Generation + " tone=" + AudibleSemitones + " media=" + SongTime +
                " output=" + AudibleTime + " lead=" + BufferLead + " underruns=" + Underruns +
                " processingMs=" + MaxProcessingMs + " loads=" + driver.LoadCount +
                " gpuSubmitted=" + (gpu != null ? gpu.Submitted : 0) +
                " gpuReadbacks=" + (gpu != null ? gpu.Readbacks : 0));
        }
    }

    private bool CheckOutputWatchdogs(bool playing)
    {
        float expectedPosition = ElapsedSongTime + outputOffset;
        bool shouldEmit = core != null && core.KtvPhase == 2 && core.KtvCanOutput && playing &&
            expectedPosition >= 0f && (core.KtvDuration <= 0f || expectedPosition < core.KtvDuration - .5f);
        if (!shouldEmit)
        {
            unscheduledSince = silentSince = 0f;
            return false;
        }
        float now = Time.realtimeSinceStartup;
        if (!scheduled)
        {
            silentSince = 0f;
            if (unscheduledSince <= 0f) unscheduledSince = now;
            else if (now - unscheduledSince >= UnscheduledRecoverSeconds)
            {
                unscheduledSince = 0f;
                RecoverBuffer();
                return true;
            }
            return false;
        }
        unscheduledSince = 0f;
        if (!signalSeen && ElapsedSongTime >= 1.5f)
        {
            if (silentSince <= 0f) silentSince = now;
            else if (now - silentSince >= SilentTapBypassSeconds)
            {
                silentSince = 0f;
                BypassCurrentPlayback();
                return true;
            }
        }
        else silentSince = 0f;
        return false;
    }

    private void LateUpdate()
    {
        if (core == null || speakers == null) return;
        float wet = accompaniment != null ? accompaniment.PitchWetMix : 0f;
        AudioSource presentation = !core.KtvPitchRoutesAudio ? null :
            wet >= .5f ? accompaniment.outputs[0] : speakers[0];
        if (core.KtvPresentationAudioSource != presentation)
        {
            core.KtvPresentationAudioSource = presentation;
            core.UpdateAudioLink();
        }
        bool muted = (!Audible && !scheduled) || core.Mute || core.KtvZoneMuted ||
            core.KtvPhase != 2 || !core.KtvClockPublished;
        for (int i = 0; i < speakers.Length; i++)
        {
            if (speakers[i] == null) continue;
            speakers[i].mute = muted;
            speakers[i].volume = muted ? 0f : core.Volume * (1f - wet) * OffsetGain;
        }
    }

    private void OnDestroy() { ResetStream(); }
}
