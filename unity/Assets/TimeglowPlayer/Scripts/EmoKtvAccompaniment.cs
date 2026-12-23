using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.SDK3.Components.Video;
using Yamadev.YamaStream;

[DefaultExecutionOrder(40)]
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvAccompaniment : UdonSharpBehaviour
{
    public Controller core;
    public AudioSource[] currentTaps;
    public float outputDelay = .10f;
    public EmoKtvVideoDelay videoDelay;
    public EmoKtvLocalAudioDriver driver;
    public EmoKtvLightSeparator separator;
    public EmoKtvSpectralSeparator spectral;
    public int Algorithm = 1; // 0: spectral center suppression, 1: StemgenRT
    private int activeAlgorithm = 1, spectralOffset, spectralWrittenFrames;
    private bool spectralPrimed;
    public float spectralOutputDelay = .18f;
    public EmoKtvAiPcmBuffer pcm;
    public EmoKtvPitchProcessor pitch;
    private bool usePitchInput;
    private int pitchGeneration, pcmStart;

    public float PitchWetMix => usePitchInput && (State == 2 || State == 3) ? mix : 0f;
    private int InputFrames => pcm.Frames - pcmStart;
    private float InputGain => usePitchInput ? 1f : 1f / CaptureGain;
    private float InputTime => pcm.FirstMediaTime + pcmStart / (float)pcm.Rate;

    private void BeginInput()
    {
        if (!usePitchInput) { pcm.Begin(currentTaps[active], inputRate); return; }
        pcmStart = Mathf.Clamp(Mathf.RoundToInt((TimelineTime() - .2f - pcm.FirstMediaTime) * pcm.Rate),
            Mathf.Max(pcm.FirstRetainedFrame, pcm.Frames - EmoKtvAiPcmBuffer.Capacity + 2048), pcm.Frames);
    }

    private bool TickInput()
    {
        return usePitchInput ? pcm.Primed && pitch.Generation == pitchGeneration : pcm.Tick(driver.MediaTime);
    }
    public EmoKtvAiDecoderRelay[] decoders;
    public AudioSource[] taps, outputs;
    public AudioSource dryProbe;
    public float decodeLeadSeconds = 1f;
    public int maxHopsPerFrame = 0; // zero: no fixed per-frame step cap
    public float submitBudgetMs = 5f;
    public bool diagnosticLogging;
    public UdonSharpBehaviour diagnosticReceiver;
    [System.NonSerialized] public bool Requested;
    [System.NonSerialized] public int State, Generation, Missing, ReadbackWrites, Underflows;
    [System.NonSerialized] public string Status = "";
    [System.NonSerialized] public string StopReason = "";
    [System.NonSerialized] public float AlignmentError, ActiveDelay;
    public const float CaptureGain = .0005f;
    private const int OutputFrames = 176400;
    private const int WarmupHops = 8;
    private AudioClip wetClip, dryClip;
    private float[] planar, wetWrite, dryWrite, wetWrite4, wetWrite8;
    private int active = -1, previous = -1, mainPlayback, mainClock, nextHop, lastWritten = 1;
    private int mainStreamRevision, recoveries;
    private float recoveryWindow;
    private string mainAudio = "";
    private bool auxStarted, captureStarted, outputStarted, releaseQueued, gpuWarmed, warmRequested, inputSignalSeen;
    private int inputRate;
    private float began, settleAt, playAt, alignAt, mix, previousMainTime, previousTick, lastDiagnostic;
    private int alignAttempts, stableAlign, loopBase, previousSample;
    private float modelStartTime;
    public bool HasLowResourceMode => spectral != null && spectral.resources != null;

    public bool CanToggle()
    {
#if UNITY_ANDROID
        return false;
#else
        if (Requested) return true;
        return core != null && driver != null && separator != null && separator.resources != null &&
            (Algorithm != 0 || HasLowResourceMode) &&
            core.KtvMode && driver.HasReadyAudio && !core.KtvIsLive && Mathf.Abs(core.KtvRate - 1f) < .001f;
#endif
    }

    public void Toggle()
    {
        if (Requested) { Requested = false; StopReason = "user-disabled"; BeginStop(false); return; }
        if (!CanToggle()) return;
        recoveries = 0; recoveryWindow = Time.realtimeSinceStartup;
        Requested = true; Status = "正在准备伴奏";
    }

    public void SelectLowResource() { SelectProcessingAlgorithm(0); }
    public void SelectHighQuality() { SelectProcessingAlgorithm(1); }
    private void SelectProcessingAlgorithm(int value)
    {
        if (value == 0 && !HasLowResourceMode) return;
        if (Algorithm == value) return;
        Algorithm = value;
        if (State != 0 && State != 3) { StopReason = "algorithm-changed"; BeginStop(false); }
    }
    private int BufferedFrames() { return activeAlgorithm == 0 ? spectralWrittenFrames : (lastWritten - 1) * 128; }

    public void Disable()
    {
        Requested = false; StopReason = "user-disabled";
        BeginStop(false);
    }

    private float TimelineTime()
    {
        return pitch != null && pitch.Eligible ? pitch.PresentationTime : driver.MediaTime - ActiveDelay;
    }

    private bool CanPlay()
    {
        return core != null && core.KtvMode && core.KtvCanOutput && core.KtvPhase == 2 && !core.Mute && core.Volume > 0f &&
            driver != null && driver.HasReadyAudio && !core.KtvIsLive &&
            Mathf.Abs(core.KtvRate - 1f) < .001f && TimelineTime() >= 0f &&
            (pitch == null || !pitch.Eligible || pitch.Audible);
    }

    private void StartSession()
    {
        active = driver.ActiveSlot;
        if (active < 0 || active >= currentTaps.Length) return;
        activeAlgorithm = Algorithm;
        usePitchInput = pitch != null && pitch.Eligible;
        pitchGeneration = usePitchInput ? pitch.Generation : 0;
        pcmStart = 0;
        // Spectral blocks need an extra frame for GPU readback jitter. Keep the
        // existing six-frame buffer on the trained AI path.
        ActiveDelay = activeAlgorithm == 0 ? Mathf.Max(Mathf.Max(.18f, spectralOutputDelay), Time.smoothDeltaTime * 7f) : Mathf.Max(outputDelay, Time.smoothDeltaTime * 6f);
        spectralOffset = spectralWrittenFrames = 0; spectralPrimed = false;
        Generation++; State = 1; releaseQueued = false; StopReason = "";
        mainPlayback = core.KtvPlaybackId; mainAudio = core.KtvAudioRevision; mainClock = core.KtvClockRevision; mainStreamRevision = driver.StreamRevision;
        began = Time.realtimeSinceStartup; auxStarted = captureStarted = outputStarted = gpuWarmed = warmRequested = false;
        mix = 0; inputSignalSeen = false; nextHop = 0; lastWritten = 1; alignAttempts = stableAlign = 0;
        previousMainTime = TimelineTime(); previousTick = began;
        if (!usePitchInput)
        {
            currentTaps[active].volume = CaptureGain; currentTaps[active].mute = false;
            currentTaps[active].enabled = true;
            currentTaps[active].gameObject.SetActive(true);
            if (!currentTaps[active].isPlaying) currentTaps[active].Play();
        }
        BeginCapture();
        Status = "正在准备伴奏";
        Log("START");
    }

    private void BeginCapture()
    {
        int rate = AudioSettings.outputSampleRate;
        if (rate != 48000 && rate != 44100) { Fail("当前音频采样率暂不支持伴奏"); return; }
        inputRate = rate;
        if (activeAlgorithm == 0)
        {
            spectral.inputGain = InputGain; spectral.CaptureDry = diagnosticReceiver != null; spectral.receiver = this;
            if (!spectral.Begin(Generation)) { Fail("伴奏资源准备失败"); return; }
        }
        else
        {
            separator.inputGain = InputGain;
            separator.CaptureDry = diagnosticReceiver != null;
            if (!separator.Begin(Generation)) { Fail("伴奏资源准备失败"); return; }
            separator.receiver = this;
        }
        planar = new float[EmoKtvAiResources.UploadSamples];
        wetWrite = new float[activeAlgorithm == 0 ? EmoKtvSpectralSeparator.ChunkFrames * 2 : 256];
        dryWrite = diagnosticReceiver != null ? new float[wetWrite.Length] : null;
        if (activeAlgorithm == 1 && diagnosticReceiver == null)
        {
            wetWrite4 = new float[1024];
            wetWrite8 = new float[2048];
        }
        else { wetWrite4 = null; wetWrite8 = null; }
        wetClip = AudioClip.Create("EmoAiWet" + Generation, OutputFrames, 2, 44100, false);
        if (diagnosticReceiver != null)
        {
            dryClip = AudioClip.Create("EmoAiDry" + Generation, OutputFrames, 2, 44100, false);
            dryProbe.clip = dryClip;
        }
        else
        {
            dryClip = null;
            dryProbe.clip = wetClip;
        }
        dryProbe.loop = true; dryProbe.volume = 0f;
        for (int i = 0; i < outputs.Length; i++) { outputs[i].clip = wetClip; outputs[i].loop = true; outputs[i].volume = 0f; }
        captureStarted = true;
        Log("CAPTURE");
    }

    private bool WriteWetBlock(float[] source, int srcFloatOffset, int startFrame, int hopCount)
    {
        int writtenHops = 0;
        while (writtenHops < hopCount)
        {
            int pos = (startFrame + writtenHops * 128) % OutputFrames;
            int remain = hopCount - writtenHops;
            int framesToEnd = OutputFrames - pos;
            if (remain >= 8 && framesToEnd >= 1024 && wetWrite8 != null)
            {
                System.Array.Copy(source, srcFloatOffset + writtenHops * 256, wetWrite8, 0, 2048);
                if (!wetClip.SetData(wetWrite8, pos)) return false;
                writtenHops += 8;
            }
            else if (remain >= 4 && framesToEnd >= 512 && wetWrite4 != null)
            {
                System.Array.Copy(source, srcFloatOffset + writtenHops * 256, wetWrite4, 0, 1024);
                if (!wetClip.SetData(wetWrite4, pos)) return false;
                writtenHops += 4;
            }
            else
            {
                System.Array.Copy(source, srcFloatOffset + writtenHops * 256, wetWrite, 0, 256);
                if (!wetClip.SetData(wetWrite, pos)) return false;
                writtenHops++;
            }
        }
        return true;
    }

    public void AiResultReady()
    {
        if (activeAlgorithm != 1 || !gpuWarmed || (State != 1 && State != 2) || !captureStarted || separator.Generation != Generation || separator.BatchWet == null) return;
        int startHop = separator.BatchHopStart;
        int count = separator.BatchHopCount;
        int skip = startHop == 0 ? 1 : 0;
        int emitCount = count - skip;
        if (emitCount <= 0) return;
        int emitStart = startHop + skip;
        if (emitStart != lastWritten)
        {
            Missing += Mathf.Abs(emitStart - lastWritten);
            Fail("伴奏处理未能跟上播放");
            return;
        }
        if (diagnosticReceiver == null)
        {
            if (!WriteWetBlock(separator.BatchWet, skip * 256, (lastWritten - 1) * 128, emitCount))
            { Fail("伴奏输出写入失败"); return; }
            lastWritten += emitCount;
            ReadbackWrites += emitCount;
        }
        else
        {
            float[] wetSrc = separator.BatchWet;
            float[] drySrc = separator.BatchDry;
            for (int i = 0; i < emitCount; i++)
            {
                int srcOff = (skip + i) * 256;
                System.Array.Copy(wetSrc, srcOff, wetWrite, 0, 256);
                if (drySrc != null) System.Array.Copy(drySrc, srcOff, dryWrite, 0, 256);
                int position = (lastWritten - 1) * 128 % OutputFrames;
                if (!wetClip.SetData(wetWrite, position) || (dryClip != null && !dryClip.SetData(dryWrite, position)))
                { Fail("伴奏输出写入失败"); return; }
                diagnosticReceiver.SendCustomEvent("CaptureAiBlock");
                lastWritten++; ReadbackWrites++;
            }
        }
    }

    public void SpectralResultReady()
    {
        if (activeAlgorithm != 0 || !gpuWarmed || (State != 1 && State != 2) || !captureStarted || spectral.Generation != Generation || spectral.BatchWet == null) return;
        if (spectral.OutputOffset != spectralWrittenFrames) { Missing++; Fail("伴奏处理未能跟上播放"); return; }
        System.Array.Copy(spectral.BatchWet, 0, wetWrite, 0, wetWrite.Length);
        if (dryWrite != null && spectral.BatchDry != null)
            System.Array.Copy(spectral.BatchDry, 0, dryWrite, 0, dryWrite.Length);
        int position = spectralWrittenFrames % OutputFrames;
        if (!wetClip.SetData(wetWrite, position) || (dryClip != null && !dryClip.SetData(dryWrite, position))) { Fail("伴奏输出写入失败"); return; }
        spectralWrittenFrames += EmoKtvSpectralSeparator.ChunkFrames; ReadbackWrites++;
    }
    private void UpdateSpectral()
    {
        spectral.Step();
        if (spectral.resources.Error != "") { Fail(spectral.resources.Error); return; }
        if (spectral.Errors > 0) { Fail("伴奏显卡回读失败"); return; }
        if (!gpuWarmed)
        {
            if (spectral.Ready) { BeginInput(); gpuWarmed = true; }
            return;
        }
        if (!TickInput()) { Recover(pcm.Error == "" ? "audio-capture-interrupted" : pcm.Error); return; }
        if (pcm.SignalPeak * spectral.inputGain > .00001f) inputSignalSeen = true;
        if (pcm.Primed && spectralOffset == 0 && !spectralPrimed) modelStartTime = InputTime;
        if (spectral.Ready && pcm.Primed && !spectralPrimed)
        {
            int primeNeeded = (int)((long)EmoKtvSpectralSeparator.TailFrames * pcm.Rate / 44100L) + 17;
            if (InputFrames >= primeNeeded)
            {
                long pNum = -(long)EmoKtvSpectralSeparator.ChunkFrames * pcm.Rate;
                int pOrigin = (int)((pNum >= 0 ? pNum : pNum - 44099L) / 44100L) - 15;
                if (!pcm.CopyWindow(pcmStart + pOrigin, planar)) { Recover("spectral-input-overrun"); return; }
                if (spectral.Prime(planar, pcm.Rate)) spectralPrimed = true;
            }
        }
        int needed = (int)((spectralOffset + (long)EmoKtvSpectralSeparator.WindowFrames) * pcm.Rate / 44100L) + 17;
        if (spectral.Ready && pcm.Primed && spectralPrimed &&
            spectral.resources.InFlight < spectral.resources.batchOutCount && InputFrames >= needed)
        {
            long numerator = (long)spectralOffset * pcm.Rate;
            int origin = (int)((numerator >= 0 ? numerator : numerator - 44099L) / 44100L) - 15;
            if (!pcm.CopyWindow(pcmStart + origin, planar)) { Recover("spectral-input-overrun"); return; }
            if (spectral.Submit(planar, spectralOffset, pcm.Rate)) spectralOffset += EmoKtvSpectralSeparator.ChunkFrames;
        }
        if (State != 1 && State != 2) return;
        if (!outputStarted) PrepareOutput(); else CheckAlignment();
        if (State == 2) mix = Mathf.MoveTowards(mix, 1, Time.deltaTime * 10f);
        if (diagnosticLogging && Time.realtimeSinceStartup - lastDiagnostic >= 2f) { lastDiagnostic = Time.realtimeSinceStartup; Log("SAMPLE"); }
    }

    private void Process()
    {
        bool steady = State == 2 && outputStarted && dryProbe != null && dryProbe.isPlaying;
        int headroom = steady ? BufferedFrames() - (loopBase + dryProbe.timeSamples) : 0;

        // Game-first 2-frame pacing: complete Block 1 + Backend started on the previous frame first.
        if (separator.HasPendingHalf)
        {
            if (!separator.FinishBatchHalf()) return;
            if (steady && headroom > 2400) return;
        }

        int available = InputFrames, rate = pcm.Rate;
        int maxInFlight = separator.resources.batchOutCount;
        if (separator.resources.InFlight >= maxInFlight) return;
        int readyHops = 0;
        int stepLimit = maxHopsPerFrame > 0 ? maxHopsPerFrame : int.MaxValue;
        int cap = Mathf.Min(stepLimit, EmoKtvLightSeparator.MaxBatch * 2);
        while (readyHops < cap)
        {
            int needed = (int)((nextHop + readyHops + 1L) * 128L * rate / 44100L) + 17;
            if (needed > available) break;
            readyHops++;
        }
        if (readyHops <= 0) return;

        // Avoid launching sub-batch dispatches on high-FPS VR headsets when output buffer has ample headroom.
        if (steady && readyHops < EmoKtvLightSeparator.MaxBatch && headroom > 2205) return;

        float budget = Mathf.Max(submitBudgetMs, Time.unscaledDeltaTime * 500f);
        float tick = Time.realtimeSinceStartup;
        long batchNumerator = (nextHop * 128L - 896L) * rate;
        int batchStart = (int)((batchNumerator >= 0 ? batchNumerator : batchNumerator - 44099L) / 44100L) - 15;
        if (!pcm.CopyWindow(pcmStart + batchStart, planar) || !separator.UploadBatch(planar, batchStart)) return;

        // In steady state with comfortable headroom (>= ~54ms), split each 8-hop batch across 2 frames
        // (Frontend+Block0 this frame, Block1+Backend next frame) to halve single-frame GPU/CPU spikes.
        if (steady && headroom > 2400)
        {
            int count = Mathf.Min(readyHops, EmoKtvLightSeparator.MaxBatch);
            long endNum = ((nextHop + (long)count) * 128L) * rate;
            int endInput = (int)((endNum + 44099L) / 44100L) + 17;
            while (count > 1 && endInput > batchStart + EmoKtvAiResources.UploadFrames)
            {
                count--;
                endNum = ((nextHop + (long)count) * 128L) * rate;
                endInput = (int)((endNum + 44099L) / 44100L) + 17;
            }
            if (endInput <= batchStart + EmoKtvAiResources.UploadFrames && separator.BeginBatchHalf(nextHop, count, rate))
            {
                nextHop += count;
                return;
            }
        }

        while (separator.Ready && separator.resources.InFlight < maxInFlight && readyHops > 0)
        {
            int count = Mathf.Min(readyHops, EmoKtvLightSeparator.MaxBatch);
            long endNum = ((nextHop + (long)count) * 128L) * rate;
            int endInput = (int)((endNum + 44099L) / 44100L) + 17;
            while (count > 1 && endInput > batchStart + EmoKtvAiResources.UploadFrames)
            {
                count--;
                endNum = ((nextHop + (long)count) * 128L) * rate;
                endInput = (int)((endNum + 44099L) / 44100L) + 17;
            }
            if (endInput > batchStart + EmoKtvAiResources.UploadFrames) break;
            if (!separator.SubmitBatch(nextHop, count, rate)) break;
            nextHop += count;
            readyHops -= count;
            if ((Time.realtimeSinceStartup - tick) * 1000f >= budget) break;
        }
    }

    private void PositionOutput(int frame)
    {
        int sample = frame % OutputFrames;
        if (sample < 0) sample += OutputFrames;
        dryProbe.timeSamples = sample;
        for (int i = 0; i < outputs.Length; i++) outputs[i].timeSamples = sample;
        loopBase = frame - sample; previousSample = sample;
    }

    public void PitchOutputRepositioned(float position)
    {
        if (!usePitchInput || State != 1 && State != 2) return;
        previousMainTime = position;
        previousTick = Time.realtimeSinceStartup;
        if (!outputStarted) return;
        int frame = Mathf.RoundToInt((position - modelStartTime) * 44100f);
        int written = BufferedFrames();
        if (frame < Mathf.Max(0, written - OutputFrames) || frame + 256 >= written)
        {
            StopReason = "chorus-position-outside-accompaniment-buffer";
            BeginStop(true);
            return;
        }
        PositionOutput(frame);
        alignAt = previousTick + .05f;
    }

    private void PrepareOutput()
    {
        int frame = Mathf.RoundToInt((TimelineTime() + .02f - modelStartTime) * 44100f);
        int written = BufferedFrames();
        if (frame < 0 || frame + 256 >= written) return;
        if (frame < written - OutputFrames) { Fail("伴奏准备超时，请重试"); return; }
        PositionOutput(frame);
        double scheduled = AudioSettings.dspTime + .02;
        dryProbe.PlayScheduled(scheduled);
        for (int i = 0; i < outputs.Length; i++) outputs[i].PlayScheduled(scheduled);
        outputStarted = true; playAt = Time.realtimeSinceStartup + .15f; alignAt = playAt;
        Log("OUTPUT");
    }

    private void CheckAlignment()
    {
        if (Time.realtimeSinceStartup < alignAt || !dryProbe.isPlaying) return;
        int sample = dryProbe.timeSamples;
        if (sample < previousSample - OutputFrames / 2) loopBase += OutputFrames;
        previousSample = sample;
        float position = modelStartTime + (loopBase + sample) / 44100f;
        AlignmentError = TimelineTime() - position;
        if (State == 1)
        {
            if (Mathf.Abs(AlignmentError) <= .045f)
            {
                stableAlign++;
                if (stableAlign >= 3 && inputSignalSeen) { State = 2; Status = ""; Log("RUNNING"); }
            }
            else
            {
                stableAlign = 0;
                if (++alignAttempts > 8) { Fail("伴奏时间尚未对齐，可重试"); return; }
                int target = Mathf.RoundToInt((TimelineTime() - modelStartTime) * 44100f);
                int written = BufferedFrames();
                if (target >= 0 && target + 256 < written && target >= written - OutputFrames) PositionOutput(target);
            }
            alignAt = Time.realtimeSinceStartup + .05f;
        }
        else if (State == 2)
        {
            int available = BufferedFrames() - loopBase - sample;
            if (available < 128) { Underflows++; Recover("伴奏缓冲不足"); return; }
            if (Mathf.Abs(AlignmentError) > .18f) { Recover("output-clock-corrected"); return; }
            alignAt = Time.realtimeSinceStartup + .25f;
        }
    }

    private void BeginStop(bool immediate)
    {
        if (State == 0 || State == 3) return;
        State = 3;
        if (immediate) mix = 0;
        Status = Requested ? "正在重新准备伴奏" : "";
        Log("STOP");
    }

    public void AuxReady(EmoKtvAiDecoderRelay relay) { }
    public void AuxError(EmoKtvAiDecoderRelay relay, VideoError error) { }

    private void Recover(string reason)
    {
        float now = Time.realtimeSinceStartup;
        if (now - recoveryWindow > 20f) { recoveryWindow = now; recoveries = 0; }
        if (++recoveries > 2) { Fail("伴奏音频暂不稳定，可点击重试"); return; }
        StopReason = reason; BeginStop(true);
    }

    private void Fail(string message)
    {
        Requested = false; StopReason = message; BeginStop(true); Status = message;
        Log("FAILED");
    }

    private void Release()
    {
        if (!releaseQueued)
        {
            if (mix > .001f) return;
            if (core != null) { core.KtvAccompanimentActive = false; if (!usePitchInput) core.KtvPresentationDelay = 0f; }
            if (core != null) core.UpdateAudio();
            dryProbe.Stop(); dryProbe.clip = null;
            for (int i = 0; i < outputs.Length; i++) { outputs[i].Stop(); outputs[i].clip = null; outputs[i].volume = 0; }
            if (wetClip != null) Destroy(wetClip);
            if (dryClip != null) Destroy(dryClip);
            wetClip = dryClip = null;
            if (!usePitchInput) pcm.End();
            if (activeAlgorithm == 0) spectral.Stop(); else separator.Stop();
            if (active >= 0 && !usePitchInput) { currentTaps[active].volume = 0; currentTaps[active].enabled = true; }
            active = -1;
            if (!usePitchInput) driver.RefreshAudioPipeline();
            planar = wetWrite = dryWrite = wetWrite4 = wetWrite8 = null;
            releaseQueued = true;
        }
        if (activeAlgorithm == 0)
        { spectral.Step(); if (spectral.resources.State != 0) return; }
        else
        { separator.Step(); if (separator.resources.State != 0) return; }
        State = 0; captureStarted = outputStarted = auxStarted = false;
        Log("RELEASED");
    }

    private void Update()
    {
        if (currentTaps == null || separator == null || pcm == null) return;
        if (State == 0 && !Requested) return;
        if (State == 3) { mix = Mathf.MoveTowards(mix, 0, Time.deltaTime * 10f); Release(); return; }
        if (core.KtvIsLive || Mathf.Abs(core.KtvRate - 1f) >= .001f) { Requested = false; StopReason = "unsupported-media"; BeginStop(true); return; }
        if (!CanPlay())
        {
            if (State != 0) { StopReason = "playback-not-ready"; BeginStop(true); }
            return;
        }
        if (State == 0)
        {
            if (Requested) StartSession();
            return;
        }
        float now = Time.realtimeSinceStartup;
        float mainTime = TimelineTime();
        bool jump = now - previousTick < .3f && Mathf.Abs(mainTime - previousMainTime - (now - previousTick)) > .45f;
        previousTick = now; previousMainTime = mainTime;
        if (core.KtvPlaybackId != mainPlayback || core.KtvAudioRevision != mainAudio || core.KtvClockRevision != mainClock || active != driver.ActiveSlot)
        {
            recoveries = 0; StopReason = "playback-change"; BeginStop(true); return;
        }
        if (driver.StreamRevision != mainStreamRevision || (usePitchInput && pitch.Generation != pitchGeneration) || jump)
        {
            Recover("decoder-position-corrected"); return;
        }
        mainClock = core.KtvClockRevision;
        if (now - began > 45f && State == 1) { Fail("伴奏准备超时，请重试"); return; }
        if (activeAlgorithm == 0) { UpdateSpectral(); return; }
        separator.Step();
        if (separator.resources.Error != "") { Fail(separator.resources.Error); return; }
        if (separator.Errors > 0) { Fail("伴奏显卡回读失败"); return; }
        if (!gpuWarmed)
        {
            if (separator.Ready && !warmRequested)
            {
                int first = separator.Submitted;
                if (first == 0)
                {
                    System.Array.Clear(planar, 0, planar.Length);
                    if (!separator.UploadBatch(planar, -911)) return;
                }
                int count = Mathf.Min(EmoKtvLightSeparator.MaxBatch, WarmupHops - first);
                if (!separator.SubmitBatch(first, count, 44100)) return;
                if (separator.Submitted >= WarmupHops) warmRequested = true;
            }
            if (warmRequested && separator.Readbacks > 0 && separator.resources.InFlight == 0)
            {
                separator.ResetGraph(); BeginInput(); gpuWarmed = true;
            }
            return;
        }
        if (!TickInput()) { Recover(pcm.Error == "" ? "audio-capture-interrupted" : pcm.Error); return; }
        if (pcm.SignalPeak * separator.inputGain > .00001f) inputSignalSeen = true;
        if (pcm.Primed && nextHop == 0) modelStartTime = InputTime;
        if (separator.resources.Error != "") { Fail(separator.resources.Error); return; }
        if (separator.Errors > 0) { Fail("伴奏显卡回读失败"); return; }
        if (separator.Ready && pcm.Primed) Process();
        if (State != 1 && State != 2) return;
        if (!outputStarted) PrepareOutput();
        else CheckAlignment();
        if (State == 2) mix = Mathf.MoveTowards(mix, 1, Time.deltaTime * 10f);
        if (diagnosticLogging && now - lastDiagnostic >= 2f) { lastDiagnostic = now; Log("SAMPLE"); }
    }

    private void LateUpdate()
    {
        if (core == null || driver == null || (State == 0 && mix == 0)) return;
        // VRChat replaces world mixer routing. Keep the native analysis source below
        // audibility and restore its amplitude on the GPU, without relying on mixers.
        if (active >= 0 && !usePitchInput) { currentTaps[active].volume = CanPlay() ? CaptureGain : 0f; currentTaps[active].mute = false; }
        if (dryProbe != null) dryProbe.volume = 0f;
        bool wet = State == 2 || State == 3 && mix > .001f;
        core.KtvAccompanimentActive = wet;
        if (!usePitchInput)
        {
            core.KtvPresentationDelay = wet ? ActiveDelay : 0f;
            AudioSource[] original = driver.CurrentSources();
            for (int i = 0; i < original.Length; i++) if (original[i] != null)
            { original[i].volume = wet ? 0f : core.Volume; original[i].mute = wet || core.Mute || core.KtvSilent || core.KtvZoneMuted; }
        }
        float outputGain = usePitchInput && pitch != null ? pitch.OffsetGain : 1f;
        for (int i = 0; i < outputs.Length; i++)
        { outputs[i].volume = wet ? core.Volume * mix * outputGain : 0f; outputs[i].mute = !wet || core.Mute || core.KtvSilent || core.KtvZoneMuted; outputs[i].pitch = 1f; }
    }

    private void OnDestroy()
    {
        if (core != null) { core.KtvAccompanimentActive = false; core.KtvPresentationDelay = 0f; }
        if (videoDelay != null) videoDelay.Clear();
        if (dryProbe != null) { dryProbe.Stop(); dryProbe.clip = null; }
        if (outputs != null) for (int i = 0; i < outputs.Length; i++) if (outputs[i] != null) { outputs[i].Stop(); outputs[i].clip = null; }
        if (wetClip != null) Destroy(wetClip);
        if (dryClip != null) Destroy(dryClip);
    }

    private void Log(string kind)
    {
        if (core == null || driver == null) return;
        if (!diagnosticLogging && kind == "SAMPLE") return;
        var resources = activeAlgorithm == 0 ? spectral.resources : separator.resources;
        Debug.Log("[EmoAI] " + kind + " utcMs=" + ((System.DateTime.UtcNow.Ticks - 621355968000000000L) / 10000.0).ToString("F3") + " gen=" + Generation + " state=" + State + " requested=" + Requested
            + " algorithm=" + activeAlgorithm + " hops=" + (activeAlgorithm == 0 ? spectral.Submitted : nextHop) + " writtenFrames=" + BufferedFrames() + " pending=" + resources.InFlight
            + " owned=" + resources.LiveOwned + " align=" + AlignmentError.ToString("F4")
            + " missing=" + Missing + " errors=" + (activeAlgorithm == 0 ? spectral.Errors : separator.Errors) + " underflows=" + Underflows
            + " reason=" + StopReason + " phase=" + core.KtvPhase + " canOutput=" + core.KtvCanOutput
            + " mainPlaying=" + driver.IsPlaying + " mainReady=" + driver.HasReadyAudio + " media=" + driver.MediaTime.ToString("F3")
            + " tapClip=" + (active >= 0 && currentTaps[active].clip != null) + " tapPlaying=" + (active >= 0 && currentTaps[active].isPlaying) + " tapVolume=" + (active >= 0 ? currentTaps[active].volume : 0f) + " outputDelay=" + ActiveDelay.ToString("F3") + " timeline=" + TimelineTime().ToString("F3") + " clock=" + core.KtvClockRevision + "/" + mainClock);
    }
}
