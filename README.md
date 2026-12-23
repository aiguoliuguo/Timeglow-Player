# Timeglow Player (拾光播放器)

[中文文档 (Chinese)](README.zh-CN.md) · [Architecture](docs/ARCHITECTURE.md) · [Bilibili & Transport Protocol](docs/BILIBILI_PROTOCOL.md) · [Reference Backend](backend/README.md)

An original, full-stack VRChat media & KTV player built from scratch for **Timeglow KTV (拾光 KTV)** — featuring **90 UdonSharp C# scripts (~29,700+ lines)**, **10 custom HLSL shaders**, **on-client real-time GPU vocal separation (`StemgenRT`) & pitch shifting**, a **custom batched danmaku engine**, **12-bit UTF-16 finite-alphabet transport**, and a **65,535-slot leased URL pool reference backend**.

---

## Core Capabilities

- **On-Client Real-Time GPU AI Vocal Separation & Pitch Shifting**
  - Fragment-shader neural vocal separation (`EmoKtvLightVocal.shader`, MIT `StemgenRT 0.7.0` weights) + spectral center suppression (`EmoKtvSpectralTransport.shader`) + real-time GPU pitch shifter (`EmoKtvPitchGpu.shader`).
  - Runs directly inside the VRChat client with zero server audio transcoding.
- **Custom Batched Danmaku Renderer (`EmoKtvDanmaku.cs`, `EmoKtv888Danmaku.cs`)**
  - Sealed batch buckets (preventing mid-flight UI mesh rebuild spikes), 40 collision lanes, 10 speed/type groups, opacity/density/speed/font-size controls, and dual spatial 3D / screen-view modes.
- **12-Bit UTF-16 / UTF-8 Finite-Alphabet Input Transport (`EmoKtvKeywordTransport.cs`, `backend/keyword_transport.py`)**
  - Transmits arbitrary Unicode search terms and links from VR/PC clients over static `VRCUrl` slots with alternating phase replay protection, plus a fast-path `VRCUrlInputField` prefix mode.
- **65,535-Slot Dynamic Lease URL Pool (`EmoKtvUrlCatalog.cs`, `EmoKtvUrlPoolClient.cs`, `backend/url_pool.py`)**
  - FNV-1a 16-bit bucket lookup matching client and server bit-for-bit, SQLite single-writer / multi-reader pool, pre-playback status polling, and empty-body HTTP `302 Found` redirection.
- **KTV Lyrics, Dual-Language Translation & Multiplayer Chorus**
  - Word-by-word sweeping lyrics (`HudLyricSweep.shader`, `EmoKtvLyricSweep.cs`), Apple-Music-style lyrics (`EmoKtvAppleLyricsView.cs`), original + translation + romanization/pinyin lines (`EmoKtvDualLyrics.cs`), and latency-calibrated multiplayer chorus sync (`EmoKtvChorus.cs`).
- **Multi-Client Resilient Sync (`EmoKtvSessionController.cs`)**
  - Any-ready-client playback start, late-join timeline catch-up, retry deduplication, and queue synchronization on top of `Yamadev.YamaStream`.

---

## Repository Structure

```text
Timeglow-Player/
├── unity/Assets/TimeglowPlayer/
│   ├── Scripts/          # 90 original UdonSharp C# scripts (~29,700+ lines)
│   ├── Shaders/          # 10 original HLSL shaders (GPU AI vocal, pitch, spectral, lyrics, UI)
│   ├── AI/               # MIT StemgenRT 0.7.0 GPU weights & graph assets
│   ├── Prefabs/          # Sanitized player panel prefab
│   └── UI/               # Original player UI materials, sprites & render textures
├── backend/              # Pure Python stdlib reference gateway + URL pool + transport + unit tests
├── docs/                 # Architecture overview & VRChat input/playback protocol spec
├── LICENSE               # GNU AGPL-3.0 + Section 7 Attribution Terms (source code)
├── LICENSE-ASSETS        # CC BY-NC-SA 4.0 (UI assets & prefabs)
└── THIRD_PARTY_NOTICES.md
```

---

## Quick Start

### 1. Run & Verify Reference Backend (Python 3.10+, zero external dependencies)

```bash
cd backend
python -m unittest -v test_backend.py
python reference_server.py
```

The reference server intentionally ships with a safe `DemoProvider`. Connect your own lawful media catalog or API adapter in compliance with upstream platform terms and copyright law.

### 2. Import Unity Frontend into VRChat Creator Companion (VCC)

1. Create or open a VRChat Worlds SDK3 project (`com.vrchat.worlds` + UdonSharp).
2. Install peer dependency [YamaStream](https://github.com/yamadev-jp/YamaStream) (MIT).
3. Copy `unity/Assets/TimeglowPlayer` into your Unity project's `Assets/` folder.
4. Set your backend base URL in `EmoKtvUrlCatalog` (`baseUrl` / `mediaBaseUrl`, defaulting to `https://api.example.com`).

---

## Dual Licensing & Attribution

This repository uses a strict dual license to keep the community open while preventing closed-source resale or paywall abuse:

| Scope | License | Key Requirements |
| --- | --- | --- |
| **All Source Code** (`Scripts/`, `Shaders/`, `backend/`, `docs/`) | **GNU AGPL-3.0** + **Section 7 Attribution Terms** ([LICENSE](LICENSE)) | Must visibly credit **Timeglow KTV (拾光 KTV)** and link to this repo. Any modified version—including publicly deployed VRChat worlds or network backends—**must open-source its full modified source code under AGPL-3.0**. |
| **UI Assets & Prefabs** (`UI/`, `Prefabs/`) | **CC BY-NC-SA 4.0** ([LICENSE-ASSETS](LICENSE-ASSETS)) | **Attribution required · Non-Commercial only** (no selling prefabs, no paywalling player features, no commercial commissions without written permission) · ShareAlike. |
| **Third-Party Components** | See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) | `StemgenRT 0.7.0` weights (MIT); external peer dependency `YamaStream` (MIT). |

> **Why we open-sourced this:** Timeglow KTV provides 100% of playback, search, danmaku, lyrics, chorus, and GPU AI vocal-separation features free to all players. Publishing the full original codebase lets anyone inspect, audit, learn from, and build upon it openly.
