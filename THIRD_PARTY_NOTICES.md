# Third-Party Notices

This repository contains original code licensed under **GNU AGPL-3.0 (with Section 7 Attribution Terms)** and original UI/prefab assets licensed under **CC BY-NC-SA 4.0**. It incorporates or interfaces with the following open-source third-party projects:

---

## 1. StemgenRT 0.7.0 (Trained Vocal Branch Weights)

- **Files**: `unity/Assets/TimeglowPlayer/AI/Weights.bytes`, `Bands.bytes`, `Resample.bytes`, `ModelConfig.json`
- **Upstream Source**: https://github.com/sweetspotsoundsystem/stemgen-rt
- **Usage**: Timeglow Player includes an original HLSL fragment-shader port (`EmoKtvLightVocal.shader`) of the trained vocal branch graph for on-client real-time vocal separation in VRChat.
- **Model Source SHA-256**: `0a49388dd2a47986ab9a161c8764c22853b4d601c188ac052eb530f076d513c7`
- **License**: MIT License

```text
MIT License

Copyright (c) 2025 Phil Wang
Copyright (c) 2026 Axel Delafosse

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

---

## 2. YamaStream (External Peer Dependency — Not Bundled)

- **Upstream Source**: https://github.com/yamadev-jp/YamaStream
- **License**: MIT License
- **Usage**: Selected UdonSharp scripts (`EmoKtvVideoPlayer.cs`, `EmoKtvSessionController.cs`, `EmoKtvAccompaniment.cs`, `EmoKtvLocalAudioDriver.cs`, `EmoKtvChorus.cs`, etc.) interface with the `Yamadev.YamaStream` playback controller namespace. Install YamaStream separately in your VRChat Creator Companion (VCC) project before compiling.

---

## 3. VRChat SDK3 & UdonSharp (External Peer Dependency — Not Bundled)

- Required via VRChat Creator Companion (VCC): `com.vrchat.worlds` (SDK3 Worlds + UdonSharp).
