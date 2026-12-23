# Timeglow Player (拾光播放器)

[中文文档 (Chinese)](README.zh-CN.md) · [Architecture](docs/ARCHITECTURE.md) · [Bilibili & Transport Protocol](docs/BILIBILI_PROTOCOL.md) · [Reference Backend](backend/README.md)

An original, full-stack VRChat media & KTV player built from scratch for **Timeglow KTV (拾光 KTV)** — featuring **90 UdonSharp C# scripts (~29,700+ lines)**, **10 custom HLSL shaders**, **on-client real-time GPU vocal separation (`StemgenRT`) & pitch shifting**, a **custom batched danmaku engine**, **12-bit UTF-16 finite-alphabet transport**, and a **65,535-slot leased URL pool reference backend**.

---

## Public Statement & Why We Open-Sourced This

We are publishing this repository in direct response to recent accusations on X/Twitter (from `@Miro_355` and quote-tweets framing this as *"stealing everything with AI"*) claiming that Timeglow KTV copied another creator's world features and was motivated by profit. Rather than arguing with cropped screenshots, we are putting our **entire original player codebase** in the open for anyone to inspect:

1. **Owning our mistake cleanly:** Inspecting a competitor's public world bundle size and mocking it in a private QQ group was immature and inappropriate. We take responsibility for that behavior and will not repeat it.
2. **Inspecting is not stealing:** Zero lines of Udon code, zero shaders, zero UI assets, zero prefabs, and zero backend code from `@Miro_355`'s worlds exist in Timeglow KTV. Bilibili playback, NetEase search, and scrolling danmaku are public web platforms—not one creator's exclusive IP. Meanwhile, Timeglow KTV's core features (on-client GPU shader vocal separation via `StemgenRT`, real-time GPU pitch shifting, word-by-word sweeping dual-language lyrics, multiplayer chorus sync, batched UdonSharp danmaku, 12-bit UTF-16 transport, and 65,535-slot URL pool) are built from scratch and do not exist in the accuser's worlds. **If anyone believes a single line or asset was copied, please open an Issue citing the exact file and line for public verification.**
3. **Timeline omitted from the X thread:** The `Nov 12` QQ chat screenshot posted on X took place **one day after** `@Miro_355` updated all 4 of his public worlds on **Nov 11** (`孤`, `Let me decay`, `悚`, `[CN] 简-BiliPlayer`) to display an in-world banner reading `"欢迎拾光KTV作者前来观摩抄袭"` (*"Welcome Timeglow KTV author to come copy us"*) alongside repeated accusations in his VRChat profile bio.
4. **100% Free Core vs. Video Player Paywall:** Every search, playback, danmaku, lyrics, chorus, and GPU AI vocal-separation feature in Timeglow KTV is **100% free with zero hourly limits**; voluntary donations cover server costs and grant cosmetics only (credits wall, name tags, floor halos, room themes). By contrast, the accuser's worlds enforce hourly limits on non-paying users and lock full-time video player usage, playback history, instance sharing, and a search prefab behind **¥5–¥40/month (¥50–¥400/year)** paid tiers.

<details>
<summary><b>View Visual Receipts (Nov 11 → Nov 12 Timeline &amp; Paywall vs. 100% Free Comparison)</b></summary>

<br/>

**1. Timeline: Nov 11 callout across 4 public worlds → Nov 12 cropped QQ chat**

![Timeline comparison](docs/assets/timeline.png)

**2. Monetization: Video Player Paywall (¥5–¥40/mo) vs. Timeglow KTV 100% Free Core**

![Paywall vs Free comparison](docs/assets/paywall_vs_free.png)

</details>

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
