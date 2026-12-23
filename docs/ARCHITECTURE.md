# Architecture Overview

Timeglow Player separates VRChat client UI/DSP rendering from dynamic media resolution through a deterministic static-URL protocol.

## End-to-End Pipeline

```mermaid
flowchart LR
    U["VRChat Client (UdonSharp)"] -->|"1. Prefix Input or 12-bit UTF-16 Frames"| T["KeywordTransport / SingleConnection"]
    T -->|"2. Provider Search & Register"| P["UrlPool (65,535 SQLite Lease Slots)"]
    P -->|"3. Return playIndex & metadata"| U
    U -->|"4. Poll /v3/status/{slot}.json"| P
    U -->|"5. Load /v3/play/{slot}.mp4"| R["HTTP 302 Redirect (no-store)"]
    R -->|"6. Direct Stream"| V["YamaStream / VRCVideoPlayer"]
    V -->|"Audio Tap"| DSP["On-Client GPU DSP (StemgenRT Vocal Sep + Pitch)"]
    V -->|"Playback Clock"| L["Lyrics Sweep + Batched Danmaku + Chorus Sync"]
```

## Module Map

### 1. Transport & Dynamic URL Pool
- `EmoKtvUrlCatalog.cs`: Holds pre-baked static `VRCUrl` tables (`audioUrls`, `videoUrls`, `metadataUrls`, `coverUrls`, `stateUrls`, `lookupUrls`, `transportFrames`, `utf16SearchOpenUrls`) and deterministic FNV-1a 16-bit bucket hashing (`Bucket(string)`).
- `EmoKtvKeywordTransport.cs` & `backend/keyword_transport.py`: Encodes arbitrary Unicode text into 12-bit chunks across 4 transport channels with alternating `phase` (0/1) replay guards.
- `EmoKtvUrlPoolClient.cs` & `backend/url_pool.py`: Manages slot lease validation, clock-jump invalidation, and readiness polling prior to handing `/v3/play/{slot}.mp4` to the video player.

### 2. Synchronized Playback & Queue
- `EmoKtvSessionController*.cs`: Authoritative room state, queue ordering, sequence playback, retry deduplication, and late-join recovery.
- `EmoKtvVideoPlayer.cs`, `EmoKtvLocalAudioDriver.cs`, `EmoKtvVideoDelay.cs`, `EmoKtvMusicVideo.cs`: Wraps `Yamadev.YamaStream.Controller` for audio/video sync and delay compensation when GPU accompaniment DSP is active.

### 3. On-Client GPU Audio Processing
- `EmoKtvAccompaniment.cs`: Orchestrates live PCM capture (`EmoKtvAiPcmBuffer.cs`), mode switching between spectral center suppression (`EmoKtvSpectralSeparator.cs` + `EmoKtvSpectralTransport.shader`) and neural vocal separation (`EmoKtvLightSeparator.cs` + `EmoKtvLightVocal.shader` + `StemgenRT` MIT weights).
- `EmoKtvPitchProcessor.cs` + `EmoKtvPitchGpu.cs` + `EmoKtvPitchGpu.shader`: Real-time GPU-assisted semitone pitch shifting.

### 4. Lyrics, Subtitles, Chorus & Danmaku
- `EmoKtvLyricsScreen.cs`, `EmoKtvLyricSweep.cs`, `EmoKtvDualLyrics.cs`, `EmoKtvAppleLyricsView.cs` + `HudLyricSweep.shader`: Word-level sweeping karaoke lyrics, translation/romanization toggling, and floating HUD lyrics.
- `EmoKtvDanmaku.cs` / `EmoKtv888Danmaku.cs`: High-throughput danmaku renderer using sealed batch buckets (max 32 items / 640 chars per bucket), 40 lanes, and 10 speed/type buckets to avoid frame drops from repeated outline mesh rebuilds.
- `EmoKtvChorus.cs`, `EmoKtvChorusMember.cs`, `EmoKtvChorusFacingBar.cs`: Multi-singer synchronized voice/microphone offset calibration.
