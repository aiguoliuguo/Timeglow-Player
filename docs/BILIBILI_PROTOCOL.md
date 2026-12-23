# VRChat 世界「B站统一识别 + 解析播放」完整实现方案

> 本文档面向需要从零实现 VRChat 世界内「B站内容识别、浏览、解析与播放」的开发者或 AI 助手。方案采用**零账号登录（仅匿名访客 Cookie）** + **服务端不代理音视频正文（空正文 302 直连）**，已在真实生产环境长期验证。

---

## 1. 核心架构与 VRChat 底层约束

在 VRChat（UdonSharp）中做 B站识别与播放，必须围绕以下三个硬约束设计架构：

1. **Udon 无法在运行时动态拼装 `VRCUrl`**
   所有请求地址要么是打包前预置的静态 `VRCUrl` 数组，要么来自用户在 `VRCUrlInputField` 中直接输入的 URL。
2. **VRChat 视频播放器（AVPro）无法自定义请求头，且不适合直接播音视频分离的 DASH 流**
   后端必须向 B站请求 **单文件 Progressive MP4**（点播）或 **HLS / H.264 `.m3u8`**（直播），经 CDN 节点优化与探活后，由播放接口返回 **HTTP 302 跳转**给播放器。服务端不读取、不中转音视频流，节省带宽。
3. **全程零账号依赖**
   只需通过匿名访问主页获取并维护 `buvid3` 访客 Cookie，无需维护任何 B站登录账号或高危风控会话。

### 端到端数据流

```text
[VRChat 客户端]
  1. VRCUrlInputField (固定前缀) 或 VR分片传输
        │  GET /v2/bili/unified?input=...
        ▼
[后端服务]
  2. 统一输入识别器 (分享文案 / 短链 / BV号 / 视频链接 / 直播间 / 收藏夹 / 搜索关键词)
  3. 匿名访客会话 (buvid3, 412自动刷新) 调 B站公开 API 获取资料/列表
  4. 为每条可播结果分配静态槽位 playIndex (slot)，绑定 slot -> (identity, bvid, page, cid)
  5. 若为列表/卡片页，后端并发拉取封面拼成 1 张网格 JPEG 合图 (Atlas)
        │  返回 JSON (含 rows、playIndex、atlasSlot、分页/合集信息)
        ▼
[VRChat 客户端]
  6. 用户点播 -> 轮询静态槽位 /v3/status/{slot}.json 等待准备就绪
        │
        ▼
[后端服务]
  7. 播放准备任务：调官方 playurl(html5, qn=80) -> CDN 改写(OSS/COS/深圳白名单)
     -> 有界 HEAD 探活 (<=3次, 校验200/类型/长度/签名期限) -> 失败自动降级清晰度 -> 短期缓存
        │  status 返回 PREPARED
        ▼
[VRChat VideoPlayer / AVPro]
  8. 加载静态 VRCUrl: /v3/play/{slot}.mp4
        │  后端返回 302 Found (Location: 已校验CDN地址, Content-Length: 0, Cache-Control: no-store)
        ▼
[B站稳定 CDN 节点] -> 客户端直连解码播放与 Seek
```

---

## 2. VRChat 客户端输入与播放对接

### 2.1 把任意用户输入传给后端（两种方式）

#### 方式 A（推荐，PC 一步完成）：`VRCUrlInputField` 固定前缀法

- 在场景的 `VRCUrlInputField` 中预置静态 `VRCUrl` 前缀，例如：
  ```text
  https://your-api.example.com/v2/bili/unified?input=保留前面内容，在箭头后输入或粘贴 →
  ```
- **前缀防误删保护**：
  - 在 `OnValueChanged` 检查当前值是否仍以 `prefix` 开头。
  - 若用户误删前缀，立刻用 `field.SetUrl(lastAcceptedUrl)` 恢复，避免失去可用 `VRCUrl`。
  - 若输入清空，则重置回初始前缀。
  - 界面展示层用独立的 UI `Text`/`TMP_Text`，只渲染截掉前缀之后的纯用户输入。
- **提交前基础校验**：
  - 限制总长度（如 `<= 2048` 字符）。
  - 拒绝包含 `#` 的地址（URL fragment 不会被 HTTP 请求发送到服务端）。
- **发送请求**：
  - 直接将 `field.GetUrl()` 交给 `VRCStringDownloader.LoadUrl(url, receiver)` 发起一次 GET 请求。
- **后端解码大坑（必看）**：
  - VRChat 原生 `VRCUrlInputField` 提交时，可能只对前面的中文提示做了百分号编码，而让后面粘贴的 `https://...` 保持原样。
  - **绝对不要对整段 query 直接 `unquote()`**，否则会破坏某些签名链接里的 `%2F`、`%2B`。
  - **正确解码策略**：
    ```python
    from urllib.parse import unquote

    def media_request_input(raw: str) -> str:
        positions = [p for p in (raw.find('https://'), raw.find('http://')) if p >= 0]
        if positions:
            at = min(positions)
            return unquote(raw[:at]) + raw[at:]
        return unquote(raw)
    ```

#### 方式 B（可选，VR 虚拟键盘 / 全选粘贴兜底）：有限 URL 字母表分片传输

- VR 玩家在原生输入框中很难保留长前缀，PC 玩家也常习惯 `Ctrl+A` 全选覆盖粘贴。
- **完整做法（支持任意中英文与链接）**：
  - 在客户端预置少量静态 `VRCUrl` 通道（如 4 个通道 slot），以及固定编码字母表（例如每次传 12-bit，编码 UTF-8 或 UTF-16-LE 字节，配合 `phase` 0/1 交替防重放）。
  - 客户端把输入编码后分多次 `VRCStringDownloader` 发送，最后一帧触发服务端统一识别并返回结果 JSON。
- **轻量折中做法（只支持全选粘贴链接）**：
  - 客户端检测到用户全选覆盖了前缀且内容是 B站链接时，先在 Udon 端将长链接压缩为最小标识（如 `BVxxxxxxxxxx`、`https://www.bilibili.com/video/BVxxxxxxxxxx?p=2`、`live:房间号`），再走分片传输，大幅减少分片次数。

### 2.2 静态槽位池（URL Pool）与播放流程

1. Unity 场景预置 `N` 个固定播放槽位 `VRCUrl`：
   - 状态接口：`https://your-api.example.com/v3/status/{slot}.json`
   - 播放接口：`https://your-api.example.com/v3/play/{slot}.mp4`
2. 后端在搜索/解析阶段为每条可播视频登记并分配 `playIndex`（即 `slot` 编号），在服务端维护带租约的映射：
   - `slot -> { identity: "bili:{bvid}:{page}" | "bili-live:{room}", canonicalAudioId: "{cid}", leaseUntil }`
3. 客户端点播时：
   - 先用 `VRCStringDownloader` 有限轮询 `/v3/status/{slot}.json`（避免直接交给 VideoPlayer 反复超时）。
   - 后端异步触发 `playurl` + CDN 探活，准备完毕后状态返回 `PREPARED`。
   - 客户端将 `/v3/play/{slot}.mp4` 交给 VideoPlayer；服务端返回空正文 `302 Found` 跳转到真实 CDN URL。

---

## 3. 后端「统一输入识别」规则（核心）

统一入口（如 `GET /v2/bili/unified?input=...`）按**严格优先级**解析用户输入，同时防范 SSRF 与畸形输入：

### 3.1 域名与模式白名单

- **页面域名**：`bilibili.com`、`www.bilibili.com`、`m.bilibili.com`、`space.bilibili.com`
- **直播域名**：`live.bilibili.com`
- **官方短链域名**：`b23.tv`、`bili2233.cn`
- **BV 号正则**：`BV[0-9A-Za-z]{10}`（总长 12 字符）

### 3.2 识别步骤（按顺序执行）

1. **清理与合法性检查**
   - 去除首尾空白及已知前缀提示文字。
   - 若为空或长度 `> 2048` → 报错。
2. **从分享文案中提取链接**
   - B站 App/网页复制的通常是带标题的分享文本，例如：
     - `【标题】 https://b23.tv/abc1234`
     - 带反斜杠转义：`https:\/\/www.bilibili.com\/video\/BV1xx411c7mD`
   - 使用正则匹配 URL（允许 `https\:\/\/` 形式的转义）：
     ```python
     BILI_SHARE_URL = re.compile(
         r'(?<![A-Za-z0-9_./=?&#%])https?\\?:\\?/\\?/[^\s<>"“”‘’【】《》「」『』（）]+',
         re.IGNORECASE,
     )
     ```
   - 将匹配结果中的 `\.` `\:` `\/` 还原，剥离尾部标点 `.,;!?，。；！？、)]}`。
   - 解析 URL 后，校验 `hostname` 必须在上述 B站白名单内，且 `username is None`、`password is None`、`port is None`。若命中，则用提取出的纯链接替代原输入继续后续流程。
3. **控制字符检查**
   - 拒绝包含任意 `ord(c) < 32` 控制字符的输入。
4. **显式收藏夹指令**
   - 匹配 `^收藏夹(?:\s+|[:：]\s*)([1-9][0-9]{0,15})$` → 路由到 **公开收藏夹**（ID = 捕获组 1）。
5. **纯 BV 号**
   - 若长度等于 12，前两位忽略大小写为 `bv`，且规范化后满足 `BV[0-9A-Za-z]{10}` → 路由到 **视频详情/分P/合集解析**（`p=1`）。
6. **简写直播间**
   - 匹配 `^live:([1-9][0-9]{0,11})$` → 路由到 **直播间解析**。
7. **无协议头的裸域名 vs 普通关键词分流**
   - 若不以 `http://` 或 `https://` 开头：
     - 若匹配 `^(?:(?:www\.|m\.|live\.|space\.)?bilibili\.com|b23\.tv|bili2233\.cn)/`（忽略大小写），则自动补全 `https://` 进入 URL 解析；
     - 否则 → 路由到 **B站视频关键词搜索**。
8. **官方短链展开（`b23.tv` / `bili2233.cn`）**
   - 校验 `port is None` 且路径严格匹配 `^/[0-9A-Za-z]+/?$`（防 SSRF）。
   - 向 `https://{host}{path}` 发起 `GET` 请求，**必须设置 `allow_redirects=False`**，超时 `(2s, 4s)`。
   - 仅接受状态码 `301/302/303/307/308` 且存在 `Location` 响应头，将 `Location` 解析为新 URL，继续走下方白名单校验。
9. **完整 URL 分类**
   - 再次严格校验：`scheme in ('http', 'https')`、`username is None`、`password is None`、`port is None`。
   - **视频链接**：`host in ('bilibili.com', 'www.bilibili.com', 'm.bilibili.com')` 且 `path` 匹配 `^/video/(BV[0-9A-Za-z]{10})/?$`：
     - 提取 `bvid` 及 query 参数 `p`（默认 `1`，校验整数 `1 <= p <= 10000`）→ **视频详情/分P/合集解析**。
   - **公开收藏夹链接**：`host` 在页面白名单内，且满足以下任一条件：
     - `path` 匹配 `^/list/ml([1-9][0-9]{0,15})/?$`（提取 `ml` 后数字）
     - `path` 包含 `/favlist` 或 query 含 `fid` / `business_id`（提取单个纯数字 ID，`[1-9][0-9]{0,15}`）
     - → **公开收藏夹解析**。
   - **直播间链接**：`host == 'live.bilibili.com'` 且 `path` 匹配 `^/(?:h5/)?([1-9][0-9]{0,11})/?$` → **直播间解析**。
   - **其余链接**：拒绝并提示输入完整 B站视频、直播间或收藏夹链接。

> 若需要额外支持用户直接播外部 `.mp4`/`.m3u8` 直链，建议放在独立入口，不混入 B站域名改写与服务端探测流程。

---

## 4. 匿名访客会话与 B站公开 API 清单

### 4.1 匿名访客 Cookie（零账号、抗 HTTP 412）

- **获取方式**：
  - 使用常规桌面 Chrome `User-Agent` + `Referer: https://www.bilibili.com/`，请求 `GET https://www.bilibili.com/`（`trust_env = False`，超时 12 秒）。
  - 校验响应 Cookie 中必须存在 `buvid3`。
- **并发与缓存设计**：
  - 进程内只缓存一份只读 Cookie 快照，有效期约 **3600 秒**，带递增代际号 `generation`。
  - 每次实际调用 B站 API 时新建独立 Session 并复制该 Cookie（绝不跨线程共享可变 Session）。
  - 刷新失败设置 **30 秒冷却期**，避免频繁触发风控。
  - 当业务 API 返回 **HTTP 412** 时：传入当前 `generation` 加锁集中刷新一次匿名 Cookie（同一批被 412 拒绝的并发请求共享同一轮刷新），然后仅重试 1 次。

### 4.2 常用 B站公开接口与参数

| 功能 | 接口地址 | 关键参数与要点 |
|---|---|---|
| 视频资料 / 分P / 合集 | `GET https://api.bilibili.com/x/web-interface/view` | `bvid={bvid}`。读取 `aid`、`title`、`owner.name`、`pic`、`duration`、`pages[]`（`page`/`cid`/`part`/`duration`）及 `ugc_season`（合集 `sections[].episodes[].bvid`）。 |
| 点播单文件 MP4 | `GET https://api.bilibili.com/x/player/playurl` | `bvid={bvid}&cid={cid}&platform=html5&high_quality=1&qn=80`。**不要传 `fnval` 要 DASH**。要求 `len(durl) == 1` 且 `format` 为 `hdmp4` 或以 `mp4` 开头。 |
| 直播间初始化 | `GET https://api.live.bilibili.com/room/v1/Room/room_init` | `id={room}`。校验 `live_status == 1`（开播中），取真实 `room_id`。 |
| 直播间资料 | `GET https://api.live.bilibili.com/room/v1/Room/get_info` | `room_id={rid}`。可选调 `/live_user/v1/Master/info?uid={uid}` 补充主播昵称和头像（失败不阻塞播放）。 |
| 直播 HLS 流 | `GET https://api.live.bilibili.com/xlive/web-room/v2/index/getRoomPlayInfo` | `room_id={rid}&protocol=0,1&format=0,1,2&codec=0&qn=10000&platform=web`。筛选 `protocol_name == 'http_hls'` 且 `codec_name == 'avc'`（H.264），拼接 `cdn.host + codec.base_url + cdn.extra`，要求 `.m3u8` 结尾，优先 `fmp4` 次选 `ts`。 |
| 视频 / UP主搜索（主） | `GET https://api.bilibili.com/x/web-interface/search/type` | `search_type=video`（或 `bili_user`）、`keyword={q}`、`page={p}`。若搜纯数字 UID 可直接调 `/x/web-interface/card?mid={uid}`。 |
| 视频搜索（防风控回退） | `GET https://api.bilibili.com/x/web-interface/search/all/v2` | `keyword={q}&page={p}`。当主搜索返回 `HTTP 412`、业务码 `-412/-352` 或含 `v_voucher` 时无缝切到此接口，从 `result` 中取 `result_type == 'video'` 的 `data`。同一轮翻页需锁定同一搜索源，防页序错乱。 |
| 公开收藏夹 | `GET https://api.bilibili.com/x/v3/fav/resource/list` | `media_id={fid}&pn={page}&ps={size}&platform=web`。校验 `info.id == fid`，以 `attr & 1` 判定失效稿件。 |
| UP主投稿 / 站内搜 | `GET https://api.bilibili.com/x/series/recArchivesByKeywords` | `mid={uid}&keywords={term}&ps=30&pn={page}`。Header 需设 `Referer: https://space.bilibili.com/{uid}/video`；遇 412 可延迟 1.5s 重试一次。可配合 `/x/space/navnum?mid={uid}` 校对总数。 |
| 全站热门榜 | `GET https://api.bilibili.com/x/web-interface/ranking/v2` | `rid=0&type=all`。Header 设 `Referer: https://www.bilibili.com/v/popular/rank/all`，建议服务端定时缓存。 |
| 弹幕（可选） | `GET https://comment.bilibili.com/{cid}.xml` | 限制响应体 `<= 2MB`，拒绝含 `<!DOCTYPE`（防 XXE），解析 `<d p="秒,模式,字号,颜色,...,权重">文本</d>`。 |
| 字幕（可选） | `GET https://api.bilibili.com/x/v2/dm/view` | `aid={aid}&oid={cid}&type=1`。从 `subtitle.subtitles` 优先选人工简体（`zh-hans`/`zh-cn`）再选 AI 简体（`ai-zh`），校验域名为 `aisubtitle.hdslb.com` 或 `i0~i2.hdslb.com` 且路径 `/bfs/subtitle/` 或 `/bfs/ai_subtitle/`，解析 JSON 的 `body[].{from, to, content}`。 |

> **关键解耦原则**：搜索/录入/展示阶段**只查资料**（`/x/web-interface/view` 等），将 `(bvid, page) -> cid` 写入权威绑定；**真正播放时**才调用 `playurl` 并核对 `cid` 是否变更，若 `cid` 变化则拒绝静默切流并返回重绑错误（如 `410 SOURCE_REBIND_REQUIRED`）。

---

## 5. CDN 节点改写、清晰度降级与 HEAD 探活（决定实际播放成功率）

直接把 B站接口返回的原始地址 302 给 VRChat，常因 PCDN 或冷门边缘节点导致跨网超时、403 或卡顿。必须做 CDN 选择与服务端探活。

### 5.1 点播 MP4 CDN 候选构建

1. **安全准入**：合并 `durl[0].url` 与 `durl[0].backup_url`（最多处理 32 条）。只接收满足全部条件的候选：
   - `scheme in ('http', 'https')`，无 `username`/`password`/`fragment`，端口为默认 `80/443`；
   - `hostname` 匹配 `^(?:cn-[a-z0-9-]+|upos-[a-z0-9-]+)\.bilivideo\.com$`；
   - `path` 以 `/upgcxcode/` 开头、不含 `..`、以 `.mp4` 结尾。
2. **仅替换 Host 改写**：
   - **只替换 `netloc/hostname`，`path` 和签名 `query` 必须逐字保留，绝不重新编码**。
   - 推荐默认策略（`oss_first`，可通过配置切换 `cos_first` / `native_first` / `strict`）：
     1. 改写 host 为 `upos-sz-estgoss.bilivideo.com`（OSS）
     2. 改写 host 为 `upos-sz-mirrorcos.bilivideo.com`（COS）
     3. 原始返回且命中**深圳稳定 UPOS 白名单**的候选（如 `upos-sz-mirrorcos*.bilivideo.com`、`upos-sz-mirrorhw*.bilivideo.com`、`upos-sz-mirrorali*.bilivideo.com`、`upos-sz-estgoss.bilivideo.com`、`upos-sz-estgcos.bilivideo.com`、`upos-sz-estghw.bilivideo.com`、`upos-sz-mirrorbd*.bilivideo.com` 等）。
   - 对构造好的候选列表按 URL 去重后按优先级顺序探测。

### 5.2 有界 HEAD 探活与签名期限检查

- 每次探活使用独立线程槽与超时控制：**单次 HEAD 超时 ≤ 2 秒，单个清晰度最多探 3 次，禁止跟随重定向（`allow_redirects=False`）**，携带浏览器 `User-Agent` 和 `Referer: https://www.bilibili.com/`。
- **全部通过才放行**：
  - 状态码为 `200`；
  - `Content-Type`（去参数后）为 `video/mp4` 或 `application/octet-stream`；
  - `Content-Length > 0`；若 `playurl` 返回了整数 `size > 0`，校验 `Content-Length == size`；
  - 校验 query 中的 `deadline` 签名时间戳：剩余可用 TTL = `min(120, deadline - now - 60)` 必须 `> 0`（若无 `deadline` 参数，仅给最多 20 秒缓存）。
- **重试与清晰度自动降级**：
  - 若遇到 HTTP `403`/`410` 或签名已临期，允许重新请求 1 次 `playurl` 刷新签名。
  - 若当前清晰度（初始 `qn=80`，1080P 为上限）未返回单文件 MP4 或全部 CDN 候选耗尽，则根据 `accept_quality` 与 `support_formats`（仅保留 `mp4`/`hdmp4` 且 `<= 80` 的档位）由高到低依次降级重试。
  - 每次解析全流程设置总预算：**最多 9 次 API 调用、最多 9 次 HEAD 探测、最多 1 次刷新签名、总截止时间 20 秒**。

### 5.3 直播 CDN 策略（切勿套用点播改写）

- 直播资源为 `.m3u8` 清单和流分片，**严禁改写为点播的 COS/OSS 域名**。
- 优先选择上游返回且在直播白名单内的域名（含 `d1--cn-gotcha104*.bilivideo.com`、`d1--cn-gotcha204*.bilivideo.com`、`d1--cn-gotcha207*.bilivideo.com`、`d1--cn-gotcha208*.bilivideo.com`、`d1--cn-gotcha209*.bilivideo.com` 等）。
- 若上游未返回白名单节点但域名符合 `^[a-z0-9-]+\.bilivideo\.com$`，仅按格式做受限 host 回退：
  - `fmp4` → `d1--cn-gotcha207.bilivideo.com`
  - `ts` → `d1--cn-gotcha104.bilivideo.com`
  - 同样原样保留 path 和 query。

### 5.4 缓存与 302 交付

- **视频资料缓存**：5 分钟（LRU 容量有界）。
- **已验证播放地址缓存**：`TTL = min(120秒, deadline - now - 60秒)`，绝不超期复用。
- **失败负缓存**：5~30 秒，防止同一不可用视频反复打上游。
- **播放响应**：`302 Found` + `Location: <validated_url>` + `Content-Length: 0` + `Cache-Control: no-store`。

---

## 6. VRChat 实战必做的 4 项工程优化

1. **后端封面拼合图（Atlas）**
   - VRChat 的 `VRCImageDownloader` 并发和速率配额严格，不要让客户端单张拉取 20~100 张封面。
   - 后端并发拉取缩略图：对 `*.hdslb.com` 图片拼后缀 `@160w_90h_1c.jpg` 裁剪（注意：`archive.biliimg.com/bfs/archive/...` 可替换为 `i0.hdslb.com`），限制单图字节数与像素防解压炸弹，用 Pillow 拼成 **1 张网格 JPEG**（例如 5×4 搜索页或 10×10 榜单页），通过静态槽位 `/v2/bili/atlas/{slot}.jpg` 一次交付，Unity 侧用 `RawImage.uvRect` 切格渲染。
2. **大选集 JSON 未压缩传输**
   - 当视频分P较多（例如 50P~100P）时，Unity/VRChat 的 `VRCStringDownloader` 在部分网关的 gzip + `Content-Length` 组合下容易截断或解压报错。
   - 对大选集接口建议支持未压缩 JSON（`identity`）+ chunked 方式返回。
3. **同源并发合并（Singleflight）与优先级限流**
   - 对相同 `(bvid, page)`、相同搜索词、相同封面的并发请求做 in-flight 合并，只打一次 B站上游。
   - 为 B站上游设置独立并发上限（例如总并发 4），且**播放取址优先级高于浏览与封面拉取**，防止多人同时搜索把服务器 IP 刷进 412。
4. **静态槽位防错绑（Reuse Delay）**
   - 动态页面/封面槽位（如 512 个）在 TTL 过期后不要立刻复用，增加冷却期（例如页面有效 180 秒 + 延迟复用 180 秒，并将槽位占用期持久化到 SQLite），防止服务端重启后旧客户端拉到别人的新页面或错图。

---

## 7. 建议落地顺序与验收清单

### 分阶段实施

- **Phase 1（最小可播闭环）**：
  匿名 `buvid3` 获取 → 统一输入识别（BV / 完整视频链接 / `b23.tv` / 分享文案）→ `/x/web-interface/view` → `/x/player/playurl(html5, qn=80)` → OSS/COS 改写 + 有界 HEAD 校验 → 302 跳转 → Unity `VRCUrlInputField` 前缀法 + 静态槽位播放。
- **Phase 2（浏览完整化与容错）**：
  清晰度自动降级、搜索双通道防 412 回退、直播 HLS/H.264 解析、公开收藏夹/分P/合集支持、后端封面合图 Atlas。
- **Phase 3（体验进阶）**：
  VR 内置键盘分片传输、弹幕与 AI/人工中文字幕、请求合并与结构化诊断日志（日志严禁输出完整签名 URL 或 Cookie）。

### 核心验收项

- [ ] **输入识别覆盖**：纯 BV 号（大小写）、带 `?p=2` 视频链接、`b23.tv` / `bili2233.cn` 短链、带中文标题及反斜杠转义的分享文案、直播间链接（PC/H5/`live:id`）、公开收藏夹链接及 `收藏夹 123456`、普通中文/英文关键词。
- [ ] **安全边界**：非法域名/带端口/带认证信息/含 `#` 或控制字符的输入被正确拦截；短链跳转不跟随外部非 B站重定向。
- [ ] **真实播放验证**：不仅 HEAD 返回 200，必须在真实播放器（浏览器 / VRChat AVPro）中验证视频帧与音频正常解码，且 **Seek 跳到中段（约 50%）后可继续流畅播放**。
- [ ] **异常自愈验证**：模拟上游 HTTP 412 时可自动刷新一次 `buvid3` 并恢复；模拟 `qn=80` 不可用时可自动降级到更低 MP4 档位；搜索遇 412/`v_voucher` 时可切综合搜索并保持翻页一致。
