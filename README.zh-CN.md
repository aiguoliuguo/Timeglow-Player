# Timeglow Player（拾光播放器）

[English README](README.md) · [系统架构说明](docs/ARCHITECTURE.md) · [B站识别与传输协议规范](docs/BILIBILI_PROTOCOL.md) · [参考后端说明](backend/README.md)

**拾光 KTV（Timeglow KTV）** 原创自研的 VRChat 多源媒体与 KTV 播放器完整源码——包含 **90 个原创 UdonSharp C# 脚本（约 29,700+ 行）**、**10 个自研 HLSL Shader**、**纯端侧 GPU 实时 AI 人声伴奏分离（StemgenRT）与实时升降调**、**独立分桶合批弹幕渲染器**、**12-bit UTF-16/UTF-8 有限 URL 字母表分片传输协议**以及**零第三方依赖的 Python 动态槽位池参考后端**。

---

## 开源背景与公开澄清

本仓库公开发布，系直接回应近期 X（Twitter）上由 `@Miro_355` 发起并被外网转述为「用 AI 偷走所有东西」的抄袭与逐利指控。与其对着断章取义的群聊截图反复争辩，我们选择直接将**拾光播放器完整原创代码与参考后端公开**，接受全网公开技术审计：

1. **先坦诚认领不当行为**：在对方跨图挑衅后，我在自己 QQ 群里查看其公开世界包体体积并出言嘲讽，做法确实不体面、欠妥，这点我公开认错，以后也不会再做。
2. **查看包体不等于抄袭偷窃**：拾光 KTV **没有复用对方地图的任何一行 Udon 代码、Shader、UI、预制件或后端接口**。B站视频、网易云搜索、滚动弹幕属于公开平台的通用能力，并非个人专利；而拾光 KTV 真正的核心架构——**端侧 GPU 实时 AI 人声分离（`StemgenRT`）、GPU 实时升降调、逐字双语/读音扫词、多人合唱延迟同步、独立分桶合批弹幕渲染器、12-bit UTF-16 分片传输与 65,535 动态槽位池**——全部独立开发，且在对方地图中根本不存在。**若任何人认为本仓库有哪怕一行代码或一个资源抄自他人，欢迎直接提交 GitHub Issue 指明具体文件与行号，随时公开对质。**
3. **被刻意隐去的完整时间线**：对方在 X 上晒出的 `11/12 13:55` 群聊截图，发生在 **`11/11` 对方先连夜更新其名下全部 4 张公开地图**（`孤` / `Let me decay` / `悚` / `[CN] 简-BiliPlayer`）并在地图公告板挂出「**欢迎拾光KTV作者前来观摩抄袭**」、同时在 VRChat 个人简介连续刷屏辱骂的**一天之后**。
4. **到底谁在逐利——全功能免费 vs 播放器付费墙**：拾光 KTV 的所有搜歌、点播、B站播放、弹幕、歌词、合唱与端侧 AI 消音功能**全部 100% 免费、无每小时限流**，自愿赞助仅用于分摊服务器成本，只对应鸣谢名单、头衔、脚下光环、房间场景等纯外观权益；而对方地图对非付费用户按小时限制播放器使用，并将全时段播放、历史记录、房内共享播放权限及搜索预制件锁定在 **¥5–¥40/月（¥50–¥400/年）** 的付费档位中。

<details>
<summary><b>展开查看实锤对比图（11/11→11/12 时间线 &amp; 播放器付费墙 vs 全功能免费）</b></summary>

<br/>

**1. 完整时间线：11/11 对方先连更 4 图挂牌挑衅 → 11/12 群聊截图**

![时间线对比](docs/assets/timeline.png)

**2. 盈利模式对比：对方播放器付费墙（¥5–¥40/月）vs 拾光 KTV 全功能免费**

![付费墙与全免费对比](docs/assets/paywall_vs_free.png)

</details>

---

## 核心特性

- **纯端侧 GPU 实时 AI 人声分离与升降调**
  - 通过自定义 Fragment Shader（`EmoKtvLightVocal.shader`）在 VRChat 客户端内实时推理 MIT 协议的 `StemgenRT 0.7.0` 人声分离网络，同时提供频谱中央抑制（`EmoKtvSpectralTransport.shader`）与 GPU 实时变调（`EmoKtvPitchGpu.shader`），无需服务端音频转码。
- **独立 UdonSharp 分桶合批弹幕引擎（`EmoKtvDanmaku.cs` / `EmoKtv888Danmaku.cs`）**
  - 封口批次桶避免飞行途中反复重建 Outline Mesh、40 条轨道防重叠调度、10 组速度/类型分层，支持不透明度/密度/字号/速度调节以及 3D 空间与平面双模式。
- **12-bit UTF-16 / UTF-8 有限 URL 字母表传输（`EmoKtvKeywordTransport.cs` + `backend/keyword_transport.py`）**
  - 突破 VRChat 无法动态拼接 `VRCUrl` 的限制，支持 PC/VR 任意中英文关键词与链接提交，具备 `phase` 0/1 交替防重放与超时回收机制，并兼容 PC `VRCUrlInputField` 固定前缀一步直达。
- **65,535 动态租约 URL 槽位池（`EmoKtvUrlCatalog.cs` / `EmoKtvUrlPoolClient.cs` + `backend/url_pool.py`）**
  - 前后端逐位一致的 FNV-1a 16-bit 桶映射、SQLite 单写多读并发连接池、播放前状态轮询与空正文 `302 Found` 跳转调度。
- **KTV 逐字扫词、双语/读音歌词与多人合唱**
  - 自定义扫色歌词 Shader（`HudLyricSweep.shader`）、Apple Music 风格歌词视图（`EmoKtvAppleLyricsView.cs`）、原文/翻译/音译双语切换（`EmoKtvDualLyrics.cs`）及多人合唱延迟校准（`EmoKtvChorus.cs`）。
- **高可用多人播放同步（`EmoKtvSessionController.cs`）**
  - 基于开源 `Yamadev.YamaStream`，支持任意就绪客户端起播、迟到玩家追进度、重试去重与队列同步。

---

## 目录结构

```text
Timeglow-Player/
├── unity/Assets/TimeglowPlayer/
│   ├── Scripts/          # 90 个原创 UdonSharp C# 脚本（约 29,700+ 行，已脱敏解耦）
│   ├── Shaders/          # 10 个原创 HLSL Shader（AI 消音 / 变调 / 频谱 / 扫词 / UI）
│   ├── AI/               # StemgenRT 0.7.0（MIT）GPU 推理权重与图资源
│   ├── Prefabs/          # 脱敏版播放器面板预制件
│   └── UI/               # 纯播放器原创 UI 材质、贴图与渲染纹理（不含收款码与房间私有资源）
├── backend/              # 纯 Python 标准库参考网关、动态槽位池、12-bit 传输解码与单元测试
├── docs/                 # 架构文档与 VRChat 统一输入/解析播放协议规范
├── LICENSE               # GNU AGPL-3.0 + 第 7 条显眼署名附加条款（适用全部源码）
├── LICENSE-ASSETS        # CC BY-NC-SA 4.0（适用 UI 美术与预制件）
└── THIRD_PARTY_NOTICES.md
```

---

## 快速验证与接入

### 1. 运行参考后端与单元测试（Python 3.10+，零第三方依赖）

```bash
cd backend
python -m unittest -v test_backend.py
python reference_server.py
```

> 参考后端仅内置合规的 `DemoProvider` 示例数据，不包含任何第三方音乐/影视平台的私有登录会话或爬虫逻辑。自托管时请仅对接合法合规的媒体源。

### 2. 导入 Unity / VCC 工程

1. 使用 VRChat Creator Companion (VCC) 创建或打开 Worlds SDK3 工程（含 UdonSharp）。
2. 安装开源前置依赖 [YamaStream](https://github.com/yamadev-jp/YamaStream)（MIT）。
3. 将 `unity/Assets/TimeglowPlayer` 放入 Unity 工程的 `Assets/` 目录。
4. 在 `EmoKtvUrlCatalog` 组件中将 `baseUrl` / `mediaBaseUrl` 配置为你自己的后端地址（默认占位为 `https://api.example.com`）。

---

## 双协议授权与署名要求（使用必读）

本仓库采用**严格双协议**，欢迎免费公益地图学习与使用，严禁闭源魔改倒卖与付费墙套皮：

| 适用范围 | 协议 | 核心义务 |
| --- | --- | --- |
| **全部源代码**（`Scripts/`、`Shaders/`、`backend/`、`docs/`） | **GNU AGPL-3.0 + 第 7 条署名附加条款**（见 [LICENSE](LICENSE)） | 1. **必须显眼署名**：在世界鸣谢/面板或项目说明中清晰标注原作者「**拾光 KTV（Timeglow KTV）**」并附本仓库链接；<br>2. **强传染开源**：任何修改、衍生版本，**包括仅部署到公开 VRChat 世界或远程服务端使用**，均须按 AGPL-3.0 公开全部修改后的源代码；<br>3. 禁止移除出处声明或冒充原版。 |
| **UI 美术与预制件**（`UI/`、`Prefabs/`） | **CC BY-NC-SA 4.0**（见 [LICENSE-ASSETS](LICENSE-ASSETS)） | **必须署名（BY）· 禁止任何商业用途（NC，含售卖预制件、对播放器功能设立付费墙/会员解锁、商业商单）· 相同方式共享（SA）**。 |
| **第三方开源组件** | 见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) | `StemgenRT 0.7.0` 权重（MIT）；外部依赖 `YamaStream`（MIT）。 |

> 拾光 KTV 地图内的所有点歌、播放、弹幕、歌词、合唱与端侧 AI 消音功能始终对全部玩家 **100% 免费开放**。现将核心播放器完整代码公开，接受任何人公开技术审计与监督。
