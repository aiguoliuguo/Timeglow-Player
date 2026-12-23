using TMPro;
using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Data;
using VRC.SDK3.Components.Video;
using VRC.SDK3.StringLoading;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;
using Yamadev.YamaStream;

[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class EmoKtv888MediaPanel : Listener
{
    private const int MaxQueuedSnapshotChars = 95000;
    private const string PlaylistQueuePrefix = "ne-playlist:";
    private const string PlaylistQueueId = "ne-playlists";
    public const float QueueContentTop = 59f, QueueRowsTop = 107f;
    public const int QueuePageSize = 5, PartsPageSize = 7;
    public const float CurrentRowHeight = 50f, WaitingRowHeight = 52f, WaitingRowPitch = 59f;
    public const float WaitingRowsTop = QueueContentTop + CurrentRowHeight + 12f;
    public const float QueueActionSize = 40f, QueueActionInset = 18f, QueueActionStep = 46f;
    public const float RequesterLeft = 70f, RequesterWidth = 104f, QueueBadgeLeft = 181f, QueueTitleLeft = 217f;
    public Controller player;
    public BoxCollider region;
    public EmoKtv888PanelLock interactionLock;
    public EmoKtvUrlCatalog catalog;
    public EmoKtvRequestCoordinator requests;
    public EmoKtvPoolReply replyTemplate;
    public GameObject canvas, songOperations, songResults;
    public GameObject directView;
    public VRC.SDK3.Components.VRCUrlInputField directField;
    public GameObject screenView;
    public Camera screenViewCamera;
    public Image screenViewButton;
    public TMP_Text screenViewButtonLabel;
    public EmoKtvLyricsScreen lyricsScreen;
    public EmoKtvBiliBrowser bili;
    public EmoKtvPlaylist netease;
    public TMP_Text statusLabel, queueHeading, queueCount, queuePageLabel, repeatLabel, shuffleLabel, emptyLabel;
    public TMP_Text playlistLoopLabel;
    public GameObject currentTrackRow;
    public TMP_Text currentTrackTitle;
    public EmoKtvLibrary queueLibrary;
    public TMP_Text currentRequester, currentSource, currentFavoriteLabel;
    public Button currentFavorite;
    public TMP_Text[] rowRequesters, rowSources, rowFavoriteLabels;
    public Button[] rowFavorites;
    public Image[] rowBackgrounds;
    public Color queueRowColor, queueNextColor, queueAccent, queueDim;
    public GameObject[] rows;
    public TMP_Text[] rowTitles, rowArtists, rowNumbers;
    public Button[] removeButtons;
    public Button queuePrevious, queueNext;
    public Button repeatButton, shuffleButton, playPlaylistButton, playlistLoopButton;
    public Image[] tabs, rightTabs;

    private const int DirectUrlCapacity = 33;
    private const string DirectPrefix = "direct:";
    [UdonSynced] private VRCUrl[] directUrls = new VRCUrl[DirectUrlCapacity];
    [UdonSynced] private string queueSnapshot = "";
    private int directSubmitFrame = -1;
    private DataList waiting, parts, playlists, playlistTracks, playedPlaylistTracks;
    private DataDictionary playlistSongs, heardPlaylistSongs;
    private bool playlistActive, stopAfterCurrent;
    private string openedPlaylist = "";
    private int page, tab, view, requestMode, currentMode;
    private string[] catalogSummaries = new string[4];
    private string queueHint = "";
    private UdonSharpBehaviour statusSource;
    private bool inside, resolving, dispatched, preparing;
    private bool prefetching;
    private float prefetchedUntil, nextPrefetchAt;
    private string lastPrefetchId = "";
    private Button[] rowActions;
    private Button[] rowPlaylistLinks;
    private TMP_Text[] rowActionCaptions;
    private TMP_Text[] marqueeLabels;
    private RectTransform[] marqueeRects, marqueeViews;
    private string[] marqueeText;
    private float[] marqueeWidths, marqueeDistances, marqueeElapsed;
    private int marqueePage = -1, marqueeView = -1;
    private DataDictionary currentRequest;
    private bool autoParts = true, autoPlaylist = true, shufflePlaylist, loopPlaylist;
    private float nextCheck, sentAt, deadline, nextRequestAt;
    private string selectedId = "", selectedTitle = "", binding = "";
    private string currentId = "", currentUrl = "", currentBinding = "";
    private string currentArtist = "", currentUser = "";
    private int selectedSlot, retries;
    private VRCUrl expected, partsRequestUrl;
    private DataList resolvedParts, previewParts;
    private EmoKtvPoolReply receiver;
    private int replyToken;

    private void Start()
    {
        EnsureQueue();
        if (rows != null)
        {
            rowActions = new Button[rows.Length];
            rowPlaylistLinks = new Button[rows.Length];
            rowActionCaptions = new TMP_Text[rows.Length];
            for (int i = 0; i < rows.Length; i++)
            {
                var link = rows[i].transform.Find("OpenPlaylist");
                if (link != null) rowPlaylistLinks[i] = link.GetComponent<Button>();
                var action = rows[i].transform.Find("播放");
                if (action == null) continue;
                rowActions[i] = action.GetComponent<Button>();
                rowActionCaptions[i] = action.GetComponentInChildren<TMP_Text>(true);
            }
        }
        if (player != null) player.AddListener(this);
        Update();
    }

    private void EnsureMarquees()
    {
        if (marqueeLabels != null || rows == null || rowTitles == null || rowRequesters == null) return;
        int count = rows.Length * 2 + 2;
        marqueeLabels = new TMP_Text[count];
        marqueeRects = new RectTransform[count];
        marqueeViews = new RectTransform[count];
        marqueeText = new string[count];
        marqueeWidths = new float[count];
        marqueeDistances = new float[count];
        marqueeElapsed = new float[count];
        for (int i = 0; i < count; i++)
        {
            TMP_Text label = i == 0 ? currentTrackTitle : i == count - 1 ? currentRequester :
                i <= rows.Length ? rowTitles[i - 1] : rowRequesters[i - rows.Length - 1];
            if (label == null) continue;
            var rect = (RectTransform)((Component)label).transform;
            if (rect.parent.name != "TitleViewport" && rect.parent.name != "RequesterViewport") continue;
            marqueeLabels[i] = label;
            marqueeRects[i] = rect;
            marqueeViews[i] = (RectTransform)rect.parent;
        }
    }

    private void LateUpdate()
    {
        if (inside) TickMarquees(Time.unscaledDeltaTime);
    }

    private void TickMarquees(float deltaTime)
    {
        EnsureMarquees();
        if (marqueeLabels == null) return;
        bool pageChanged = marqueePage != page || marqueeView != view;
        marqueePage = page;
        marqueeView = view;
        for (int i = 0; i < marqueeLabels.Length; i++)
        {
            var label = marqueeLabels[i];
            if (label == null) continue;
            if (!label.gameObject.activeInHierarchy)
            {
                marqueeText[i] = null;
                continue;
            }
            var rect = marqueeRects[i];
            float width = marqueeViews[i].rect.width;
            if (width <= 0f) continue;
            if (marqueeText[i] != label.text || Mathf.Abs(marqueeWidths[i] - width) > .01f ||
                (pageChanged && i > 0 && i < marqueeLabels.Length - 1))
            {
                marqueeText[i] = label.text;
                marqueeWidths[i] = width;
                float textWidth = Mathf.Ceil(LayoutUtility.GetPreferredWidth(rect));
                marqueeDistances[i] = Mathf.Max(0f, textWidth - width);
                rect.sizeDelta = new Vector2(Mathf.Max(width, textWidth), 0f);
                rect.anchoredPosition = Vector2.zero;
                marqueeElapsed[i] = 0f;
                continue;
            }
            float distance = marqueeDistances[i];
            if (distance > 0f) marqueeElapsed[i] = EmoKtvQueue.AdvanceMarquee(rect, marqueeElapsed[i], distance, deltaTime);
        }
    }

    private void Update()
    {
        if (directSubmitFrame >= 0 && Time.frameCount >= directSubmitFrame)
        {
            directSubmitFrame = -1;
            SubmitDirect();
        }
        if (Time.realtimeSinceStartup < nextCheck) return;
        nextCheck = Time.realtimeSinceStartup + .2f;
        bool present = InRoom();
        if (player != null && player.KtvZoneMuted == present)
        {
            player.KtvZoneMuted = !present;
            player.UpdateAudio();
        }
        if (!present && screenView != null && screenView.activeSelf) SetScreenView(false);
        if (canvas != null && canvas.activeSelf != present) canvas.SetActive(present);
        if (lyricsScreen != null && lyricsScreen.gameObject.activeSelf != present) lyricsScreen.gameObject.SetActive(present);
        if (present != inside)
        {
            inside = present;
            if (!inside && (resolving || prefetching)) EndResolve("");
            if (inside) { RenderQueue(); ShowSongs(); }
        }
        if (inside && view == 0) RefreshCurrentTrack();
        if (prefetching && !CanKeepPrefetch()) ResetResolve();
        if (!resolving)
        {
            if (inside && currentRequest != null && Networking.IsNetworkSettled && Networking.IsOwner(gameObject))
                StartResolve(currentRequest, Number(currentRequest, "mode"));
            else if (!prefetching) TryPrefetch();
            return;
        }
        if (!Networking.IsOwner(gameObject)) EndResolve("");
        else if (Time.realtimeSinceStartup >= deadline) EndResolve("播放地址准备超时，请重新点播");
        else if (dispatched && !VRCUrl.IsNullOrEmpty(partsRequestUrl) && Time.realtimeSinceStartup - sentAt >= 12f)
        {
            if (receiver != null) receiver.Retire();
            receiver = null;
            dispatched = false;
            partsRequestUrl = VRCUrl.Empty;
            ScheduleResolve();
        }
        else if (nextRequestAt > 0 && Time.realtimeSinceStartup >= nextRequestAt)
        {
            nextRequestAt = 0;
            ScheduleResolve();
        }
    }

    public bool InRoom()
    {
        var local = Networking.LocalPlayer;
        if (region == null || !Utilities.IsValid(local)) return false;
        Vector3 offset = region.transform.InverseTransformPoint(local.GetPosition()) - region.center;
        Vector3 half = region.size * .5f;
        return Mathf.Abs(offset.x) <= half.x && Mathf.Abs(offset.y) <= half.y && Mathf.Abs(offset.z) <= half.z;
    }

    private bool OwnQueue()
    {
        if (!InRoom() || player == null || player.gameObject != gameObject || !Networking.IsNetworkSettled) return false;
        if (!Networking.IsOwner(gameObject)) player.TakeOwnership();
        if (Networking.IsOwner(gameObject)) return true;
        SetStatus("正在切换 888 播放权限，请重试");
        return false;
    }

    private void EnsureQueue()
    {
        EnsureDirectUrls();
        if (waiting != null) return;
        waiting = new DataList();
        parts = new DataList();
        playlists = new DataList();
        playlistTracks = new DataList();
        playedPlaylistTracks = new DataList();
        playlistSongs = new DataDictionary();
        heardPlaylistSongs = new DataDictionary();
    }

    private string Text(DataDictionary row, string key)
    {
        DataToken token;
        return row != null && row.TryGetValue(key, TokenType.String, out token) ? token.String : "";
    }

    private int Number(DataDictionary row, string key)
    {
        DataToken token;
        return row != null && row.TryGetValue(key, TokenType.Double, out token) &&
            token.Double >= 0 && token.Double <= 65535 ? (int)token.Double : 0;
    }

    private int Find(string id)
    {
        EnsureQueue();
        for (int i = 0; i < waiting.Count; i++)
            if (Text(waiting[i].DataDictionary, "id") == id) return i;
        return -1;
    }

    public bool Contains(string id)
    {
        return id != "" && (Text(currentRequest, "id") == id ||
            (player != null && id == currentId && player.Track.GetUrl() == currentUrl &&
            (player.IsPlaying || player.Paused || player.IsLoading || player.RetryPending)) || Find(id) >= 0);
    }

    private DataDictionary Row(int slot, string id, string title, string artist)
    {
        var row = new DataDictionary();
        row.SetValue("id", id);
        row.SetValue("title", title.Length > 128 ? title.Substring(0, 128) : title);
        row.SetValue("artist", artist == null ? "" : artist.Length > 96 ? artist.Substring(0, 96) : artist);
        row.SetValue("slot", (double)Mathf.Clamp(slot, 0, 65535));
        return row;
    }

    public bool EnqueueSong(int slot, string id, string title, string artist, int partsSlot = 0)
    {
        return SubmitSong(slot, id, title, artist, false, partsSlot);
    }

    public bool RequestSong(int slot, string id, string title, string artist, int partsSlot = 0)
    {
        return SubmitSong(slot, id, title, artist, true, partsSlot);
    }

    private void EnsureDirectUrls()
    {
        if (directUrls == null || directUrls.Length != DirectUrlCapacity)
            directUrls = new VRCUrl[DirectUrlCapacity];
        for (int i = 0; i < directUrls.Length; i++)
            if (directUrls[i] == null) directUrls[i] = VRCUrl.Empty;
    }

    public override void OnPreSerialization() { EnsureDirectUrls(); }

    private int DirectSlot(string id)
    {
        int slot;
        return id != null && id.StartsWith(DirectPrefix) &&
            int.TryParse(id.Substring(DirectPrefix.Length), out slot) && slot > 0 && slot <= DirectUrlCapacity ? slot - 1 : -1;
    }

    private bool[] UsedDirectSlots()
    {
        var used = new bool[DirectUrlCapacity];
        int slot = DirectSlot(currentId);
        if (slot >= 0) used[slot] = true;
        slot = DirectSlot(Text(currentRequest, "id"));
        if (slot >= 0) used[slot] = true;
        if (waiting != null)
            for (int i = 0; i < waiting.Count; i++)
            {
                slot = DirectSlot(Text(waiting[i].DataDictionary, "id"));
                if (slot >= 0) used[slot] = true;
            }
        return used;
    }

    public void SubmitDirectInput()
    {
        if ((interactionLock == null || !interactionLock.BlocksInput()) && !IsScreenViewOpen())
            directSubmitFrame = Time.frameCount + 1;
    }

    public void ClearDirectInput()
    {
        directSubmitFrame = -1;
        if (directField != null) directField.SetUrl(VRCUrl.Empty);
    }

    public void SubmitDirect()
    {
        directSubmitFrame = -1;
        if (interactionLock != null && interactionLock.BlocksInput()) return;
        if (tab != 3 || directView == null || !directView.activeInHierarchy || directField == null) return;
        if (RequestDirect(directField.GetUrl())) ClearDirectInput();
    }

    public bool RequestDirect(VRCUrl url)
    {
        string address = VRCUrl.IsNullOrEmpty(url) ? "" : url.Get();
        string lower = address.ToLower();
        if (address.Length > 2048 || (!lower.StartsWith("http://") && !lower.StartsWith("https://")))
        { SetStatus("请输入完整 HTTP(S) 音视频直链"); return false; }
        string host = lower.Substring(lower.IndexOf("://") + 3);
        int end = host.IndexOfAny(new char[] { '/', '?', '#' });
        if (end >= 0) host = host.Substring(0, end);
        if (host == "" || host.Contains(" ") || host.Contains("@"))
        { SetStatus("链接地址无效，请检查后重试"); return false; }
        if (host == "b23.tv" || host == "bilibili.com" || host.EndsWith(".bilibili.com"))
        { SetStatus("B站页面请使用「B站」里的「链接 / 直播」"); return false; }
        if (!OwnQueue()) return false;
        EnsureQueue();
        var used = UsedDirectSlots();
        int slot = -1, free = -1;
        for (int i = 0; i < directUrls.Length; i++)
        {
            if (!used[i] && free < 0) free = i;
            if (used[i] && directUrls[i].Get() == address) { slot = i; break; }
        }
        if (slot >= 0 && Contains(DirectPrefix + (slot + 1)))
        { SetStatus("该直链已在 888 播放列表中"); return true; }
        if (!CanEnqueue()) return false;
        if (slot < 0) slot = free;
        if (slot < 0) { SetStatus("888 直链列表已满"); return false; }
        VRCUrl previous = directUrls[slot];
        directUrls[slot] = url;
        if (RequestSong(slot + 1, DirectPrefix + (slot + 1), "直链 · " + host, "")) return true;
        directUrls[slot] = previous;
        return false;
    }

    public void PlayDirectTrack()
    {
        if (!resolving || !dispatched || prefetching || DirectSlot(selectedId) < 0) return;
        if (!InRoom() || !Networking.IsOwner(gameObject)) { EndResolve(""); return; }
        PlayResolved("");
    }

    private bool SubmitSong(int slot, string id, string title, string artist, bool playIfIdle, int partsSlot)
    {
        if (!OwnQueue()) return false;
        if (string.IsNullOrEmpty(id) || id.Length > 128 || string.IsNullOrWhiteSpace(title)) return false;
        bool added = !Contains(id);
        if (added)
        {
            if (!CanEnqueue()) return false;
            var entry = Row(slot, id, title, artist);
            var local = Networking.LocalPlayer;
            if (Utilities.IsValid(local)) entry.SetValue("user", local.displayName);
            if (partsSlot > 0 && id.StartsWith("bili:")) entry.SetValue("partsSlot", (double)partsSlot);
            waiting.Add(entry);
        }
        if (playIfIdle && StartQueueIfIdle()) return true;
        if (added)
        {
            CommitQueue();
            SetStatus("已加入 888 待播 · " + title);
        }
        return true;
    }

    private void CommitQueue()
    {
        EnsureDirectUrls();
        var used = UsedDirectSlots();
        for (int i = 0; i < directUrls.Length; i++)
            if (!used[i]) directUrls[i] = VRCUrl.Empty;
        DataToken json;
        if (TrySerializeQueue(out json))
        {
            queueSnapshot = json.String;
            RequestSerialization();
        }
        RenderQueue();
    }

    private bool TrySerializeQueue(out DataToken json)
    {
        var state = new DataDictionary();
        state.SetValue("waiting", waiting);
        state.SetValue("parts", parts);
        state.SetValue("playlists", playlists);
        state.SetValue("playlistActive", playlistActive);
        state.SetValue("stopAfterCurrent", stopAfterCurrent);
        state.SetValue("heard", playedPlaylistTracks);
        state.SetValue("autoParts", autoParts);
        state.SetValue("autoPlaylist", autoPlaylist);
        state.SetValue("shufflePlaylist", shufflePlaylist);
        state.SetValue("loopPlaylist", loopPlaylist);
        state.SetValue("mode", (double)currentMode);
        state.SetValue("currentId", currentId);
        state.SetValue("currentUrl", currentUrl);
        state.SetValue("currentBinding", currentBinding);
        state.SetValue("currentArtist", currentArtist);
        state.SetValue("currentUser", currentUser);
        if (currentRequest != null) state.SetValue("currentRequest", currentRequest);
        return VRCJson.TrySerializeToJson(state, JsonExportType.Minify, out json);
    }

    public override void OnDeserialization()
    {
        DataToken json;
        if (string.IsNullOrEmpty(queueSnapshot) || !VRCJson.TryDeserializeFromJson(queueSnapshot, out json) ||
            json.TokenType != TokenType.DataDictionary) return;
        var state = json.DataDictionary;
        var incomingWaiting = SnapshotList(state, "waiting", 32, TokenType.DataDictionary);
        var incomingParts = SnapshotList(state, "parts", 200, TokenType.DataDictionary);
        var incomingPlaylists = SnapshotList(state, "playlists", 1000, TokenType.DataDictionary);
        var legacyTracks = incomingPlaylists == null ? SnapshotList(state, "playlist", int.MaxValue, TokenType.DataDictionary) : null;
        var incomingHeard = SnapshotList(state, "heard", int.MaxValue, TokenType.String);
        if (incomingWaiting == null || incomingParts == null || incomingHeard == null ||
            (incomingPlaylists == null && legacyTracks == null)) return;
        if (incomingPlaylists != null)
            for (int i = 0; i < incomingPlaylists.Count; i++)
                if (SnapshotList(incomingPlaylists[i].DataDictionary, "tracks", int.MaxValue, TokenType.DataDictionary) == null) return;
        waiting = incomingWaiting;
        parts = incomingParts;
        playlists = incomingPlaylists ?? new DataList();
        playedPlaylistTracks = incomingHeard;
        heardPlaylistSongs = new DataDictionary();
        for (int i = 0; i < incomingHeard.Count; i++) heardPlaylistSongs.SetValue(incomingHeard[i], true);
        currentMode = Number(state, "mode");
        string incomingId = Text(state, "currentId");
        if (currentId != incomingId) previewParts = null;
        currentId = incomingId;
        currentUrl = Text(state, "currentUrl");
        currentBinding = Text(state, "currentBinding");
        currentArtist = Text(state, "currentArtist");
        currentUser = Text(state, "currentUser");
        DataToken pending;
        currentRequest = state.TryGetValue("currentRequest", TokenType.DataDictionary, out pending) &&
            Text(pending.DataDictionary, "id") != "" && Text(pending.DataDictionary, "title") != "" &&
            Number(pending.DataDictionary, "mode") <= 2 ? pending.DataDictionary : null;
        DataToken flag;
        playlistActive = state.TryGetValue("playlistActive", TokenType.Boolean, out flag) && flag.Boolean;
        stopAfterCurrent = state.TryGetValue("stopAfterCurrent", TokenType.Boolean, out flag) && flag.Boolean;
        if (legacyTracks != null) RestoreLegacyPlaylists(legacyTracks, Text(state, "playlistUser"));
        RebuildPlaylistTracks();
        autoParts = state.TryGetValue("autoParts", TokenType.Boolean, out flag) && flag.Boolean;
        autoPlaylist = state.TryGetValue("autoPlaylist", TokenType.Boolean, out flag) && flag.Boolean;
        shufflePlaylist = state.TryGetValue("shufflePlaylist", TokenType.Boolean, out flag) && flag.Boolean;
        loopPlaylist = autoPlaylist && state.TryGetValue("loopPlaylist", TokenType.Boolean, out flag) && flag.Boolean;
        RenderQueue();
        RefreshMediaQueues();
    }

    private DataList SnapshotList(DataDictionary state, string key, int limit, TokenType type)
    {
        DataToken value;
        if (!state.TryGetValue(key, TokenType.DataList, out value) || value.DataList.Count > limit) return null;
        var rowsInSnapshot = value.DataList;
        for (int i = 0; i < rowsInSnapshot.Count; i++) if (rowsInSnapshot[i].TokenType != type) return null;
        return rowsInSnapshot;
    }

    public void SetStatus(string message)
    {
        statusSource = null;
        if (statusLabel != null) SetQueueText(statusLabel, message);
    }

    public void SetStatusFrom(UdonSharpBehaviour source, string message)
    {
        if (statusLabel == null || (string.IsNullOrEmpty(message) && statusSource != source)) return;
        statusSource = string.IsNullOrEmpty(message) ? null : source;
        SetQueueText(statusLabel, message ?? "");
    }

    public void SetCatalogSummary(int sourceTab, string summary)
    {
        if (sourceTab < 0 || sourceTab >= catalogSummaries.Length) return;
        if (catalogSummaries[sourceTab] == summary) return;
        catalogSummaries[sourceTab] = summary;
        if (sourceTab == tab) RefreshHeaderSummary();
    }

    public void ShowSongs() { SetTab(0); }
    public void ShowBili() { SetTab(1); }
    public void ShowNetease() { SetTab(2); }
    public void ShowDirect() { SetTab(3); }
    public void ToggleScreenView()
    {
        if (!InRoom() || screenView == null || screenViewCamera == null) return;
        SetScreenView(!screenView.activeSelf);
    }

    public bool IsScreenViewOpen()
    {
        return screenView != null && screenView.activeSelf;
    }

    private void SetScreenView(bool visible)
    {
        if (screenView == null || screenViewCamera == null) return;
        screenView.SetActive(visible);
        screenViewCamera.enabled = visible;

        // Keep request handlers and their state alive while their interfaces are hidden.
        if (netease != null) netease.ApplySidebarPose();
        if (bili != null) bili.ApplyPanelTransition();
        songOperations.SetActive(!visible && tab == 0);
        songResults.SetActive(!visible && tab == 0);
        if (directView != null) directView.SetActive(!visible && tab == 3);
        var queue = canvas.transform.Find("888 Queue");
        if (queue != null) queue.gameObject.SetActive(!visible);
        var pinyin = canvas.transform.Find("Lobby Pinyin Search");
        if (pinyin != null) pinyin.gameObject.SetActive(!visible);

        if (screenViewButtonLabel != null)
            SetQueueText(screenViewButtonLabel, visible ? "返回点播" : "看大屏");
        PaintTab(screenViewButton, visible);
    }

    public void ShowQueue() { SetView(0); }
    public void ShowParts() { SetView(1); }
    public void ShowContinuation() { SetView(2); }

    public void RefreshParts()
    {
        if (view != 1) return;
        page = 0;
        RenderQueue();
    }

    private void SetView(int next)
    {
        if (!InRoom()) return;
        view = next;
        openedPlaylist = "";
        page = 0;
        RenderQueue();
    }

    public void ToggleAuto()
    {
        if (view == 0 || !OwnQueue()) return;
        if (view == 1) autoParts = !autoParts;
        else
        {
            autoPlaylist = !autoPlaylist;
            if (!autoPlaylist) loopPlaylist = false;
        }
        CommitQueue();
    }

    public void ToggleShuffle()
    {
        if (view != 2 || !OwnQueue()) return;
        shufflePlaylist = !shufflePlaylist;
        CommitQueue();
    }

    public void TogglePlaylistLoop()
    {
        if (view != 2 || !OwnQueue()) return;
        loopPlaylist = !loopPlaylist;
        if (loopPlaylist) autoPlaylist = true;
        CommitQueue();
    }

    public void PlayPlaylist()
    {
        if (!InRoom() || view != 2) return;
        if (openedPlaylist != "")
        {
            openedPlaylist = "";
            page = 0;
            RenderQueue();
            return;
        }
        if (!OwnQueue() || playlists.Count == 0 || PlaylistScheduled() || !CanEnqueue()) return;
        waiting.Add(PlaylistQueueRow());
        if (!StartQueueIfIdle()) CommitQueue();
        SetView(0);
    }

    private DataList ConvertTracks(DataList source, bool video)
    {
        var converted = new DataList();
        if (source == null) return converted;
        for (int i = 0; i < source.Count; i++)
        {
            var token = source[i];
            if (token.TokenType != TokenType.DataDictionary) continue;
            var raw = token.DataDictionary;
            string id = Text(raw, "id"), title = Text(raw, "title");
            if (!video && (!id.StartsWith("ne:") || Text(raw, "availability") == "DENY")) continue;
            if (video && !id.StartsWith("bili:")) continue;
            if (title == "") continue;
            string partTitle = Text(raw, "partTitle");
            if (video && partTitle != "") title = "P" + Number(raw, "part") + "  " + partTitle;
            converted.Add(Row(Number(raw, "playIndex"), id, title, Text(raw, "singer")));
        }
        return converted;
    }

    public void LoadContinuation()
    {
        if (!OwnQueue() || netease == null) return;
        string id = netease.RoomPlaylistId();
        var source = netease.RoomPlaylistTracks();
        if (id == "" || source == null) { SetStatus("请先解析一份网易云歌单"); return; }
        id = PlaylistQueuePrefix + id;
        if (FindPlaylist(id) >= 0) { SetStatus("这张歌单已添加"); return; }
        bool scheduled = PlaylistScheduled();
        if (!scheduled && !CanEnqueue()) return;
        var imported = ConvertTracks(source, false);
        if (imported.Count == 0) { SetStatus("歌单没有可播放的歌曲"); return; }
        string name = netease.nameLabel == null ? "" : netease.nameLabel.text;
        var entry = Row(0, id, string.IsNullOrWhiteSpace(name) ? "网易云歌单" : name, imported.Count + " 首");
        entry.SetValue("tracks", imported);
        var local = Networking.LocalPlayer;
        if (Utilities.IsValid(local)) entry.SetValue("user", local.displayName);
        if (!AddPlaylist(entry, !scheduled)) return;
        if (!scheduled || view == 0) { view = 0; page = 0; }
        netease.ClearRoomPlaylistSelection();
        if (StartQueueIfIdle()) return;
        CommitQueue();
        SetStatus("已添加网易云歌单 · " + Text(entry, "title") + " · " + imported.Count + " 首");
    }

    private bool AddPlaylist(DataDictionary entry, bool enqueue)
    {
        playlists.Add(entry);
        if (enqueue) waiting.Add(PlaylistQueueRow());
        DataToken json;
        // Reserve space in the manual-sync snapshot for song history, Bilibili parts and queue changes.
        if (TrySerializeQueue(out json) && json.String.Length <= MaxQueuedSnapshotChars)
        {
            RebuildPlaylistTracks();
            return true;
        }
        if (enqueue) waiting.RemoveAt(waiting.Count - 1);
        playlists.RemoveAt(playlists.Count - 1);
        SetStatus("歌单数据过多，请移除部分歌单后再添加");
        return false;
    }

    private DataDictionary PlaylistQueueRow() { return Row(0, PlaylistQueueId, "网易云歌单", ""); }

    private int FindPlaylist(string id)
    {
        EnsureQueue();
        for (int i = 0; i < playlists.Count; i++)
            if (Text(playlists[i].DataDictionary, "id") == id) return i;
        return -1;
    }

    private void RebuildPlaylistTracks()
    {
        playlistTracks = new DataList();
        playlistSongs = new DataDictionary();
        for (int i = 0; i < playlists.Count; i++)
        {
            var source = playlists[i].DataDictionary;
            var tracks = PlaylistSourceTracks(source);
            for (int j = 0; j < tracks.Count; j++)
            {
                var track = tracks[j];
                string id = Text(track.DataDictionary, "id");
                if (playlistSongs.ContainsKey(id)) continue;
                playlistSongs.SetValue(id, source);
                playlistTracks.Add(track);
            }
        }
    }

    private DataList PlaylistSourceTracks(DataDictionary source) { return source["tracks"].DataList; }

    private bool StartsPlaylist(DataDictionary request)
    {
        DataToken flag;
        return request != null && request.TryGetValue("startsPlaylist", TokenType.Boolean, out flag) && flag.Boolean;
    }

    private bool PlaylistScheduled() { return playlistActive || StartsPlaylist(currentRequest) || Find(PlaylistQueueId) >= 0; }

    private void RestoreLegacyPlaylists(DataList tracks, string user)
    {
        if (tracks.Count > 0)
        {
            var source = Row(0, PlaylistQueuePrefix + "legacy", "网易云歌单", tracks.Count + " 首");
            source.SetValue("tracks", tracks);
            source.SetValue("user", user);
            playlists.Add(source);
            playlistActive = currentMode == 2;
        }
        DataToken pending;
        if (currentRequest != null && currentRequest.TryGetValue("queuedPlaylist", TokenType.DataDictionary, out pending))
        {
            RestoreLegacyPlaylist(pending.DataDictionary);
            currentRequest.Remove("queuedPlaylist");
            currentRequest.SetValue("startsPlaylist", true);
        }
        bool scheduled = playlistActive || StartsPlaylist(currentRequest);
        for (int i = 0; i < waiting.Count; i++)
        {
            var entry = waiting[i].DataDictionary;
            if (!Text(entry, "id").StartsWith(PlaylistQueuePrefix)) continue;
            RestoreLegacyPlaylist(entry);
            if (scheduled) waiting.RemoveAt(i--);
            else { waiting[i] = PlaylistQueueRow(); scheduled = true; }
        }
    }

    private void RestoreLegacyPlaylist(DataDictionary entry)
    {
        if (SnapshotList(entry, "tracks", int.MaxValue, TokenType.DataDictionary) != null && FindPlaylist(Text(entry, "id")) < 0)
            playlists.Add(entry);
    }

    private bool CanEnqueue()
    {
        int reserved = currentRequest != null && (Number(currentRequest, "mode") == 0 || StartsPlaylist(currentRequest)) ? 1 : 0;
        if (waiting.Count + reserved < 32) return true;
        SetStatus("888 待播列表已满");
        return false;
    }

    private bool StartQueueIfIdle()
    {
        return currentRequest == null && HasQueuedNext() && player.Stopped && !player.IsLoading &&
            !player.Paused && !player.RetryPending && StartQueueEntry(waiting[0].DataDictionary, false);
    }

    private bool IsPlaylistEntry(DataDictionary row) { return Text(row, "id") == PlaylistQueueId; }

    private bool StartQueueEntry(DataDictionary entry, bool stopCurrent)
    {
        if (!IsPlaylistEntry(entry)) return StartResolve(entry, 0, null, stopCurrent);
        if (playlistTracks.Count == 0) return false;
        int index = shufflePlaylist ? Random.Range(0, playlistTracks.Count) : 0;
        return StartPlaylistTrack(playlistTracks[index].DataDictionary, true, stopCurrent);
    }

    private bool StartPlaylistTrack(DataDictionary track, bool startsPlaylist, bool stopCurrent)
    {
        var request = track.ShallowClone();
        DataToken source;
        if (playlistSongs.TryGetValue(Text(track, "id"), out source))
            request.SetValue("user", Text(source.DataDictionary, "user"));
        if (startsPlaylist) request.SetValue("startsPlaylist", true);
        return StartResolve(request, 2, null, stopCurrent);
    }

    private DataList ViewRows()
    {
        if (view == 2)
        {
            int selected = openedPlaylist == "" ? -1 : FindPlaylist(openedPlaylist);
            if (selected >= 0) return PlaylistSourceTracks(playlists[selected].DataDictionary);
            openedPlaylist = "";
            return playlists;
        }
        if (view == 1)
        {
            var browse = bili == null ? null : bili.RoomParts();
            if (tab == 1 && browse != null && browse.Count > 1) return ConvertTracks(browse, true);
            return previewParts == null ? parts : previewParts;
        }
        return waiting;
    }

    private void SetTab(int next)
    {
        if (!InRoom()) return;
        if (screenView != null && screenView.activeSelf)
        {
            SetScreenView(false);
            if (tab == next) return;
        }
        if (tab != next)
        {
            if (bili != null) bili.DismissBiliPinyin();
            SetStatus("");
        }
        tab = next;
        if (tab != 3) directSubmitFrame = -1;
        if (directView != null) directView.SetActive(tab == 3);
        songOperations.SetActive(tab == 0);
        songResults.SetActive(tab == 0);
        RefreshHeaderSummary();
        if (bili != null)
        {
            bili.InitializeInputMode();
            if (tab == 1) { if (!bili.overlay.activeSelf) bili.OpenBili(); }
            else if (bili.overlay.activeSelf) bili.Close();
        }
        if (netease != null)
        {
            if (tab == 2) { if (!netease.IsOpen) netease.Open(); }
            else if (netease.IsOpen) netease.Close();
        }
        if (tabs == null) return;
        for (int i = 0; i < tabs.Length; i++)
            PaintTab(tabs[i], i == tab);
        RenderQueue();
    }

    private void RefreshHeaderSummary()
    {
        if (statusLabel == null || queueLibrary == null || queueLibrary.panel == null) return;
        var summary = queueLibrary.panel.songCountLabel;
        if (summary == null) return;
        var statusRect = (RectTransform)((Component)statusLabel).transform;
        if (((Component)summary).transform.parent != statusRect.parent) return;
        string text = catalogSummaries[tab] ?? "";
        if (queueHint != "") text = text == "" ? queueHint : text + "  ·  " + queueHint;
        bool showSummary = text != "";
        SetQueueText(summary, text);
        if (summary.gameObject.activeSelf != showSummary) summary.gameObject.SetActive(showSummary);
        statusRect.anchoredPosition = new Vector2(statusRect.anchoredPosition.x, showSummary ? -3f : 0f);
        statusRect.sizeDelta = new Vector2(statusRect.sizeDelta.x, showSummary ? 28f : 62f);
    }

    public void PaintTab(Image image, bool selected)
    {
        if (image == null) return;
        image.color = selected ? new Color32(45, 72, 96, 255) : new Color32(43, 52, 64, 255);
        var label = image.GetComponentInChildren<TMP_Text>();
        if (label != null) label.color = selected ? new Color32(165, 211, 255, 255) : new Color32(239, 245, 251, 255);
    }

    private void RefreshCurrentTrack()
    {
        if (currentTrackTitle == null) return;
        string title = "暂无播放";
        string id = "", artist = "", user = "";
        if (currentRequest != null)
        {
            title = Text(currentRequest, "title");
            id = Text(currentRequest, "id");
            artist = Text(currentRequest, "artist");
            user = Text(currentRequest, "user");
        }
        else if (player != null && (!player.Stopped || player.IsLoading || player.RetryPending))
        {
            title = player.Track.GetTitle();
            if (string.IsNullOrEmpty(title)) title = "当前媒体";
            if (player.Track.GetUrl() == currentUrl)
            {
                id = currentId;
                artist = currentArtist;
                user = currentUser;
            }
        }
        if (currentRequester != null)
        {
            SetQueueText(currentRequester, user == "" ? "" : "[" + user + "]");
            UpdateQueueSource(currentSource, id);
            var rect = QueueTitleViewport(currentTrackTitle);
            rect.anchoredPosition = new Vector2(QueueTitleLeft, 0f);
            rect.sizeDelta = new Vector2(((RectTransform)currentTrackRow.transform).rect.width - QueueTitleLeft -
                QueueActionInset - QueueActionSize - 12f, rect.sizeDelta.y);
        }
        RefreshQueueFavorite(currentFavorite, currentFavoriteLabel, id, title, artist);
        if (currentRequester != null && artist != "") title += " — " + artist;
        if (currentTrackTitle.text != title) currentTrackTitle.text = title;
    }

    private void RefreshQueueNumbers()
    {
        if (view != 0 || waiting == null || rowNumbers == null) return;
        int pageSize = RowsPerPage();
        int first = page * pageSize;
        for (int i = 0; i < pageSize && i < rowNumbers.Length && first + i < waiting.Count; i++)
        {
            if (rowNumbers[i] != null)
                rowNumbers[i].text = first + i == 0
                    ? (IsPlaylistEntry(waiting[0].DataDictionary) ? "下一项" : "下一首")
                    : (first + i).ToString();
        }
    }

    public void RenderQueue()
    {
        if (rows == null || rows.Length == 0) return;
        EnsureQueue();
        var visible = ViewRows();
        bool queueView = view == 0;
        bool playlistList = view == 2 && openedPlaylist == "";
        int pageSize = RowsPerPage();
        int pages = Mathf.Max(1, (visible.Count + pageSize - 1) / pageSize);
        page = Mathf.Clamp(page, 0, pages - 1);
        if (queueCount != null && queueCount.gameObject.activeSelf) queueCount.gameObject.SetActive(false);
        if (currentTrackTitle != null)
        {
            if (currentTrackRow != null) currentTrackRow.SetActive(view == 0);
            if (view == 0) RefreshCurrentTrack();
        }
        repeatButton.gameObject.SetActive(view != 0);
        shuffleButton.gameObject.SetActive(view == 2);
        if (playlistLoopButton != null) playlistLoopButton.gameObject.SetActive(view == 2);
        bool showPlaylistFooter = view == 2 && (!playlistList || playlists.Count > 0 && !PlaylistScheduled());
        playPlaylistButton.gameObject.SetActive(showPlaylistFooter);
        if (showPlaylistFooter)
            SetQueueText(playPlaylistButton.GetComponentInChildren<TMP_Text>(true), playlistList ? "加入待播" : "‹ 返回歌单");
        emptyLabel.gameObject.SetActive(false);
        queueHint = view == 2 && !playlistList
                ? Text(playlists[FindPlaylist(openedPlaylist)].DataDictionary, "title") + " · " + visible.Count + " 首"
                : visible.Count > 0 || view == 0 ? "" : view == 1
                ? (IsPreparingPlayback() && !VRCUrl.IsNullOrEmpty(partsRequestUrl) ? "正在加载 B 站选集…" : "点播或解析多 P 视频后可选集")
                : "请先将网易云歌单加入待播";
        RefreshHeaderSummary();
        repeatLabel.text = view == 1 ? (autoParts ? "自动下一 P · 开" : "自动下一 P · 关") :
            (autoPlaylist ? "自动续播 · 开" : "自动续播 · 关");
        shuffleLabel.text = shufflePlaylist ? "随机播放 · 开" : "随机播放 · 关";
        if (playlistLoopLabel != null) playlistLoopLabel.text = loopPlaylist ? "循环歌单 · 开" : "循环歌单 · 关";
        for (int i = 0; i < rightTabs.Length; i++)
        {
            PaintTab(rightTabs[i], i == view);
            var label = rightTabs[i].GetComponentInChildren<TMP_Text>();
            if (label == null) continue;
            string title = i == 0 ? "播放列表" : i == 1 ? "选集" : "网易云歌单";
            if (i == 2 && playlists.Count > 0) title += " · " + playlists.Count + " 张";
            else if (i == view && visible.Count > 0) title += " · " + visible.Count + (i == 0 ? " 项" : " P");
            SetQueueText(label, title);
        }
        float listTop = queueView ? (currentTrackTitle == null ? QueueContentTop : WaitingRowsTop) : QueueRowsTop;
        float rowHeight = queueView ? WaitingRowHeight : 60f;
        float rowPitch = queueView ? WaitingRowPitch : 65f;
        bool showPages = pages > 1;
        queuePageLabel.gameObject.SetActive(showPages);
        queuePrevious.gameObject.SetActive(showPages);
        queueNext.gameObject.SetActive(showPages);
        queuePageLabel.text = (page + 1) + " / " + pages;
        queuePrevious.interactable = page > 0;
        queueNext.interactable = page + 1 < pages;
        for (int i = 0; i < rows.Length; i++)
        {
            int index = page * pageSize + i;
            bool show = i < pageSize && index < visible.Count;
            rows[i].SetActive(show);
            if (!show) continue;
            var row = visible[index].DataDictionary;
            string id = Text(row, "id"), title = Text(row, "title"), artist = Text(row, "artist"), user = Text(row, "user");
            bool playlistEntry = IsPlaylistEntry(row);
            if (playlistEntry) artist = playlists.Count + " 张";
            var rowRect = (RectTransform)rows[i].transform;
            rowRect.anchoredPosition = new Vector2(rowRect.anchoredPosition.x, -listTop - i * rowPitch);
            rowRect.sizeDelta = new Vector2(rowRect.sizeDelta.x, rowHeight);
            bool queueStyle = rowRequesters != null && i < rowRequesters.Length;
            float rightAction = rowRect.rect.width - QueueActionInset - QueueActionSize;
            float firstAction = queueView && !playlistEntry ? rightAction - 2f * QueueActionStep
                : playlistList || playlistEntry && index > 0 ? rightAction - QueueActionStep : rightAction;
            removeButtons[i].gameObject.SetActive(queueView || playlistList);
            var removeRect = (RectTransform)removeButtons[i].transform;
            if (queueStyle)
                removeRect.anchoredPosition = new Vector2(rightAction, (QueueActionSize - rowHeight) * .5f);
            if (rowActions != null && rowActions[i] != null)
            {
                if (queueStyle)
                {
                    var actionRect = (RectTransform)rowActions[i].transform;
                    actionRect.anchoredPosition = new Vector2(queueView || playlistList ? rightAction - QueueActionStep : rightAction,
                        (QueueActionSize - rowHeight) * .5f);
                }
                rowActions[i].gameObject.SetActive(view != 0 || index > 0);
                rowActions[i].interactable = view == 0 ? index > 0 : playlistList || currentRequest == null;
            }
            if (rowActionCaptions != null && rowActionCaptions[i] != null)
                rowActionCaptions[i].text = view == 0 ? "↑" : playlistList ? "›" : "▶";
            if (rowBackgrounds != null && i < rowBackgrounds.Length)
                rowBackgrounds[i].color = view == 0 && index == 0 ? queueNextColor : queueRowColor;
            if (rowNumbers != null && i < rowNumbers.Length && rowNumbers[i] != null)
            {
                rowNumbers[i].gameObject.SetActive(view == 0);
                var titleRect = QueueTitleViewport(rowTitles[i]);
                var artistRect = (RectTransform)((Component)rowArtists[i]).transform;
                float left = queueStyle ? (queueView ? QueueTitleLeft : 14f) : queueView ? 92f : 10f;
                float width = queueStyle ? firstAction - left - 12f : view == 0 ? 162f : 244f;
                titleRect.anchoredPosition = new Vector2(left, 0f);
                artistRect.anchoredPosition = new Vector2(left, -34f);
                titleRect.sizeDelta = new Vector2(width, queueStyle && queueView ? rowHeight : 34f);
                artistRect.sizeDelta = new Vector2(width, 26f);
                rowArtists[i].gameObject.SetActive(!queueStyle || view != 0);
            }
            if (queueStyle)
            {
                var requester = rowRequesters[i];
                requester.gameObject.SetActive(view == 0);
                SetQueueText(requester, user == "" ? "" : "[" + user + "]");
                UpdateQueueSource(rowSources[i], queueView ? id : "");
                if (view == 0)
                {
                    var favoriteRect = (RectTransform)rowFavorites[i].transform;
                    favoriteRect.anchoredPosition = new Vector2(firstAction, favoriteRect.anchoredPosition.y);
                }
                RefreshQueueFavorite(rowFavorites[i], rowFavoriteLabels[i], queueView && !playlistEntry ? id : "", title, artist);
                if (queueView && artist != "") title += (playlistEntry ? " · " : " — ") + artist;
            }
            if (rowPlaylistLinks != null && rowPlaylistLinks[i] != null)
            {
                var link = rowPlaylistLinks[i];
                link.gameObject.SetActive(playlistEntry || playlistList);
                if (link.gameObject.activeSelf)
                {
                    var rect = (RectTransform)link.transform;
                    float left = queueView ? QueueTitleLeft : 14f;
                    rect.anchoredPosition = new Vector2(left, 0f);
                    rect.sizeDelta = new Vector2(firstAction - left, rowHeight);
                }
            }
            rowTitles[i].text = title;
            rowArtists[i].text = artist;
        }
        RefreshQueueNumbers();
    }

    public void PreviousQueue() { page--; RenderQueue(); }
    public void NextQueue() { page++; RenderQueue(); }

    private int RowsPerPage() { return Mathf.Min(rows.Length, view == 0 ? QueuePageSize : PartsPageSize); }

    private void SetQueueText(TMP_Text label, string value)
    {
        if (label.text != value) label.text = value;
    }

    private void UpdateQueueSource(TMP_Text source, string id)
    {
        if (source == null || queueLibrary == null) return;
        if (DirectSlot(id) >= 0)
        {
            SetQueueText(source, "链");
            source.color = queueAccent;
            source.gameObject.SetActive(true);
            if (((Component)source).transform.parent.name == "SourceBadge") ((Component)source).transform.parent.gameObject.SetActive(true);
            return;
        }
        queueLibrary.SetSourceBadge(source, id, id == PlaylistQueueId);
    }

    private RectTransform QueueTitleViewport(TMP_Text label)
    {
        var rect = (RectTransform)((Component)label).transform;
        return rect.parent.name == "TitleViewport" ? (RectTransform)rect.parent : rect;
    }

    private void RefreshQueueFavorite(Button button, TMP_Text label, string id, string title, string artist)
    {
        if (button == null || label == null || queueLibrary == null) return;
        bool visible = id != "";
        if (button.gameObject.activeSelf != visible) button.gameObject.SetActive(visible);
        if (!visible) return;
        bool favorite = queueLibrary.IsFavorite(id);
        SetQueueText(label, favorite ? "★" : "☆");
        label.color = favorite ? queueAccent : queueDim;
        button.interactable = queueLibrary.CanFavoriteSong(id, title, artist);
    }

    public void RefreshQueueFavorites()
    {
        if (view != 0 || queueLibrary == null || rowFavorites == null) return;
        EnsureQueue();
        RefreshCurrentTrack();
        int pageSize = RowsPerPage();
        int first = page * pageSize;
        for (int i = 0; i < pageSize && i < rowFavorites.Length && first + i < waiting.Count; i++)
        {
            var row = waiting[first + i].DataDictionary;
            RefreshQueueFavorite(rowFavorites[i], rowFavoriteLabels[i], IsPlaylistEntry(row) ? "" : Text(row, "id"),
                Text(row, "title"), Text(row, "artist"));
        }
    }

    public void FavoriteCurrent()
    {
        if (queueLibrary == null || !InRoom() || view != 0) return;
        if (currentRequest != null)
            queueLibrary.ToggleSongFavorite(Text(currentRequest, "id"), Text(currentRequest, "title"), Text(currentRequest, "artist"));
        else if (player != null && (!player.Stopped || player.IsLoading || player.RetryPending) && player.Track.GetUrl() == currentUrl)
            queueLibrary.ToggleSongFavorite(currentId, player.Track.GetTitle(), currentArtist);
    }

    private void FavoriteRow(int row)
    {
        if (queueLibrary == null || !InRoom() || view != 0) return;
        int pageSize = RowsPerPage();
        if (row < 0 || row >= pageSize) return;
        int index = page * pageSize + row;
        if (index >= waiting.Count) return;
        var entry = waiting[index].DataDictionary;
        if (IsPlaylistEntry(entry)) return;
        queueLibrary.ToggleSongFavorite(Text(entry, "id"), Text(entry, "title"), Text(entry, "artist"));
    }

    public void Favorite0() { FavoriteRow(0); }
    public void Favorite1() { FavoriteRow(1); }
    public void Favorite2() { FavoriteRow(2); }
    public void Favorite3() { FavoriteRow(3); }
    public void Favorite4() { FavoriteRow(4); }
    public void Favorite5() { FavoriteRow(5); }
    public void Favorite6() { FavoriteRow(6); }

    private void Remove(int row)
    {
        int pageSize = RowsPerPage();
        if (row < 0 || row >= pageSize || !OwnQueue()) return;
        int index = page * pageSize + row;
        if (view == 2 && openedPlaylist == "" && index < playlists.Count) RemovePlaylist(index);
        else if (view == 0 && index < waiting.Count) waiting.RemoveAt(index);
        else return;
        CommitQueue();
        RefreshMediaQueues();
    }

    private void RemovePlaylist(int index)
    {
        playlists.RemoveAt(index);
        RebuildPlaylistTracks();
        if (playlists.Count == 0)
        {
            int queued = Find(PlaylistQueueId);
            if (queued >= 0) waiting.RemoveAt(queued);
            playlistActive = false;
            ClearPlaylistHistory();
        }
        if (currentRequest == null || Number(currentRequest, "mode") != 2 ||
            playlistSongs.ContainsKey(Text(currentRequest, "id"))) return;
        bool starting = StartsPlaylist(currentRequest);
        ResetResolve();
        currentRequest = null;
        if (starting && playlistTracks.Count > 0 && StartQueueEntry(PlaylistQueueRow(), false)) return;
        else if (playlistActive && autoPlaylist)
        {
            var next = NextPlaylistTrack();
            if (next != null && StartPlaylistTrack(next, false, false)) return;
            playlistActive = false;
        }
        StartQueueIfIdle();
    }

    private void OpenPlaylistRow(int row)
    {
        if (!InRoom() || row < 0 || row >= RowsPerPage()) return;
        int index = page * RowsPerPage() + row;
        if (view == 0 && index < waiting.Count && IsPlaylistEntry(waiting[index].DataDictionary))
            SetView(2);
        else if (view == 2 && openedPlaylist == "" && index < playlists.Count)
        {
            openedPlaylist = Text(playlists[index].DataDictionary, "id");
            page = 0;
            RenderQueue();
        }
    }

    private void PlayRow(int row)
    {
        int pageSize = RowsPerPage();
        if (row < 0 || row >= pageSize) return;
        if (view == 2 && openedPlaylist == "") { OpenPlaylistRow(row); return; }
        if (!OwnQueue()) return;
        var visible = ViewRows();
        int index = page * pageSize + row;
        if (index < 0 || index >= visible.Count) return;
        if (view == 0)
        {
            if (index == 0) return;
            var entry = waiting[index];
            for (int i = index; i > 0; i--) waiting[i] = waiting[i - 1];
            waiting[0] = entry;
            CommitQueue();
            SetStatus("已移至待播队首 · " + Text(entry.DataDictionary, "title"));
            return;
        }
        if (currentRequest != null) return;
        if (view == 1) StartResolve(visible[index].DataDictionary, 1, visible, true);
        else StartPlaylistTrack(visible[index].DataDictionary, !playlistActive, true);
    }

    private bool StartResolve(DataDictionary entry, int mode, DataList selection = null, bool stopCurrent = false)
    {
        if ((DirectSlot(Text(entry, "id")) >= 0 ? player == null : !CanResolve()) || resolving && !prefetching) return false;
        bool reuse = prefetching && mode == 0 && selectedId == Text(entry, "id") &&
            (resolving || Time.realtimeSinceStartup < prefetchedUntil);
        if (prefetching && !reuse) ResetResolve();
        if (currentRequest == null) PromoteToCurrent(entry, mode, selection);
        else if (entry != currentRequest) return false;
        bool ready = reuse && !resolving;
        if (mode != 2 && stopCurrent) playlistActive = false;
        prefetching = false;
        if (!reuse) BeginResolve(currentRequest, mode, selection);
        else if (resolvedParts != null) PublishPlaybackParts();
        if (resolvedParts != null && resolvedParts.Count > 1) currentRequest.SetValue("multipart", true);
        resolving = true;
        deadline = Time.realtimeSinceStartup + 90f;
        if (stopCurrent) StopPreviousTrack();
        SetStatus("正在确认播放地址 · " + selectedTitle);
        CommitQueue();
        RefreshMediaQueues();
        // Let the decoder finish its old OnVideoEnd/Stop before loading the new URL.
        if (ready) SendCustomEventDelayedFrames(nameof(PlayPrefetchedTrack), 1);
        else ScheduleResolve();
        return true;
    }

    public void PlayPrefetchedTrack()
    {
        if (!resolving || prefetching || currentRequest == null || prefetchedUntil <= 0f) return;
        bool valid = Time.realtimeSinceStartup < prefetchedUntil;
        prefetchedUntil = 0f;
        if (!InRoom() || !Networking.IsOwner(gameObject)) { EndResolve(""); return; }
        if (valid) PlayResolved(binding);
        else ScheduleResolve();
    }

    private bool CanResolve() { return catalog != null && requests != null && replyTemplate != null && player != null; }

    private void BeginResolve(DataDictionary entry, int mode, DataList selection)
    {
        requestMode = mode;
        selectedId = Text(entry, "id");
        selectedTitle = Text(entry, "title");
        selectedSlot = Number(entry, "slot");
        resolvedParts = selection ?? SnapshotList(entry, "parts", 200, TokenType.DataDictionary);
        partsRequestUrl = VRCUrl.Empty;
        if (mode == 0 && bili != null && selectedId.StartsWith("bili:"))
        {
            partsRequestUrl = bili.RoomPartsUrl(Number(entry, "partsSlot"));
            if (!VRCUrl.IsNullOrEmpty(partsRequestUrl)) { if (!prefetching) previewParts = null; }
            else
            {
                var browsed = bili.RoomParts();
                if (browsed != null && browsed.Count > 1)
                {
                    for (int i = 0; i < browsed.Count; i++)
                    {
                        if (Text(browsed[i].DataDictionary, "id") != selectedId) continue;
                        resolvedParts = ConvertTracks(browsed, true);
                        break;
                    }
                }
            }
        }
        binding = "";
        preparing = DirectSlot(selectedId) < 0 && catalog != null && catalog.ValidSlot(selectedSlot);
        resolving = true;
        retries = 0;
    }

    private void StopPreviousTrack()
    {
        string oldUrl = player.Track.GetUrl();
        if (oldUrl == "" && !player.IsLoading && !player.RetryPending) return;
        player.Stopped = true;
        // An errored decoder may already be stopped and omit its stop callback.
        if (oldUrl != "" && player.Track.GetUrl() == oldUrl) player.OnVideoStop();
    }

    private bool CanKeepPrefetch()
    {
        return inside && Networking.IsOwner(gameObject) && currentRequest == null && waiting.Count > 0 &&
            Text(waiting[0].DataDictionary, "id") == selectedId &&
            (resolving || Time.realtimeSinceStartup < prefetchedUntil);
    }

    private void TryPrefetch()
    {
        if (!inside || currentRequest != null || !CanResolve() || !Networking.IsNetworkSettled ||
            !Networking.IsOwner(gameObject) || !player.IsPlaying || waiting.Count == 0) return;
        var entry = waiting[0].DataDictionary;
        if (IsPlaylistEntry(entry)) return;
        string id = Text(entry, "id");
        if (DirectSlot(id) >= 0) return;
        float now = Time.realtimeSinceStartup;
        if (id == lastPrefetchId && now < nextPrefetchAt) return;
        lastPrefetchId = id;
        nextPrefetchAt = now + 60f;
        prefetching = true;
        BeginResolve(entry, 0, null);
        deadline = now + 45f;
        ScheduleResolve();
    }

    private void PromoteToCurrent(DataDictionary entry, int mode, DataList selection)
    {
        currentRequest = entry.ShallowClone();
        currentRequest.SetValue("mode", (double)mode);
        if (selection != null) currentRequest.SetValue("parts", selection);
        bool starting = StartsPlaylist(entry);
        if (mode != 0 && !starting) return;
        int index = Find(starting ? PlaylistQueueId : Text(entry, "id"));
        if (index >= 0) waiting.RemoveAt(index);
    }

    private void RefreshMediaQueues()
    {
        if (netease != null) netease.QueueChanged();
        if (bili != null) bili.Render();
    }

    public void ScheduleResolve()
    {
        if (!resolving || dispatched || nextRequestAt > 0 || prefetchedUntil > 0f) return;
        if (!InRoom() || !Networking.IsOwner(gameObject)) { EndResolve(""); return; }
        if (DirectSlot(selectedId) >= 0)
        {
            dispatched = true;
            SendCustomEventDelayedFrames(nameof(PlayDirectTrack), 1);
            return;
        }
        if (!requests.QueueString(this, nameof(DispatchResolve), prefetching ? 3 : -100))
            SendCustomEventDelayedSeconds(nameof(ScheduleResolve), .25f);
    }

    public void DispatchResolve()
    {
        if (!resolving || dispatched || nextRequestAt > 0 || prefetchedUntil > 0f || !InRoom() || !Networking.IsOwner(gameObject)) return;
        if (prefetching && !CanKeepPrefetch()) { ResetResolve(); return; }
        expected = !VRCUrl.IsNullOrEmpty(partsRequestUrl) ? partsRequestUrl :
            preparing ? catalog.State(selectedSlot) : catalog.Lookup(selectedId);
        if (VRCUrl.IsNullOrEmpty(expected)) { EndResolve("找不到媒体地址，请重新搜索或解析"); return; }
        dispatched = true;
        sentAt = Time.realtimeSinceStartup;
        var clone = VRCInstantiate(replyTemplate.gameObject);
        clone.transform.SetParent(transform, false);
        receiver = clone.GetComponent<EmoKtvPoolReply>();
        receiver.room888 = this;
        receiver.token = ++replyToken;
        clone.SetActive(true);
        VRCStringDownloader.LoadUrl(expected, (IUdonEventReceiver)receiver);
    }

    private string Binding(DataDictionary row)
    {
        string epoch = Text(row, "epoch"), generation = Text(row, "generation"), revision = Text(row, "sourceRevision");
        return epoch == "" || generation == "" || revision == "" ? "" : epoch + "|" + generation + "|" + revision;
    }

    private bool IsVideo(string id)
    {
        return id.StartsWith("bili:") || id.StartsWith("bili-live:") || DirectSlot(id) >= 0;
    }

    public string CurrentAudioAddress()
    {
        if (player == null || currentId == "" || IsVideo(currentId) || player.Track.GetUrl() != currentUrl ||
            (player.Stopped && !player.IsLoading && !player.Paused)) return "";
        return currentUrl;
    }

    public string CurrentLyricsKey()
    {
        return currentUrl + "|" + currentId + "|" + currentBinding;
    }

    public bool LyricsMetadataMatches(DataDictionary data)
    {
        return Text(data, "contentId") == currentId && (currentBinding == "" || Binding(data) == currentBinding);
    }

    private void ReadPlaybackParts(string body)
    {
        DataToken root, ok, all, rowsToken;
        if (string.IsNullOrEmpty(body) || body.Length > 131072 || !VRCJson.TryDeserializeFromJson(body, out root) ||
            root.TokenType != TokenType.DataDictionary) return;
        var data = root.DataDictionary;
        string videoId = Text(data, "videoId");
        string prefix = "bili:" + videoId + ":";
        if (videoId.Length != 12 || !selectedId.StartsWith(prefix) || Number(data, "schema") != 1 ||
            Text(data, "kind") != "link" || Number(data, "slot") != 0 ||
            !data.TryGetValue("ok", TokenType.Boolean, out ok) || !ok.Boolean ||
            !data.TryGetValue("allParts", TokenType.Boolean, out all) || !all.Boolean ||
            !data.TryGetValue("rows", TokenType.DataList, out rowsToken)) return;
        var entries = rowsToken.DataList;
        if (entries.Count < 1 || entries.Count > 200 || entries.Count != Number(data, "total")) return;
        int matchingPart = -1;
        for (int i = 0; i < entries.Count; i++)
        {
            var token = entries[i];
            if (token.TokenType != TokenType.DataDictionary) return;
            var row = token.DataDictionary;
            string id = Text(row, "id");
            if (id != prefix + (i + 1) || Number(row, "part") != i + 1 || Text(row, "title") == "") return;
            if (id == selectedId) matchingPart = i;
        }
        if (matchingPart < 0) return;
        selectedSlot = Number(entries[matchingPart].DataDictionary, "playIndex");
        preparing = DirectSlot(selectedId) < 0 && catalog != null && catalog.ValidSlot(selectedSlot);
        if (entries.Count < 2) return;
        resolvedParts = ConvertTracks(entries, true);
        selectedTitle = Text(resolvedParts[matchingPart].DataDictionary, "title");
        if (!prefetching) PublishPlaybackParts();
    }

    private void PublishPlaybackParts()
    {
        previewParts = resolvedParts;
        if (currentRequest != null)
        {
            currentRequest.SetValue("title", selectedTitle);
            currentRequest.SetValue("multipart", true);
            CommitQueue();
        }
        RefreshParts();
    }

    public void ReceivePlaybackReply(VRCUrl url, string body, int error, int token)
    {
        if (!resolving || !dispatched || token != replyToken || VRCUrl.IsNullOrEmpty(expected) || url.Get() != expected.Get()) return;
        dispatched = false;
        receiver = null;
        if (!InRoom() || !Networking.IsOwner(gameObject)) { EndResolve(""); return; }
        if (prefetching && !CanKeepPrefetch()) { ResetResolve(); return; }
        if (!VRCUrl.IsNullOrEmpty(partsRequestUrl))
        {
            partsRequestUrl = VRCUrl.Empty;
            if (error == 0) ReadPlaybackParts(body);
            ScheduleResolve();
            return;
        }
        if (error != 0)
        {
            if (preparing && (error == 404 || error == 410)) LookupAgain();
            else RetryResolve("播放地址暂时不可用，正在重试");
            return;
        }
        DataToken json, ok;
        if (body == null || body.Length > 131072 || !VRCJson.TryDeserializeFromJson(body, out json) ||
            json.TokenType != TokenType.DataDictionary || !json.DataDictionary.TryGetValue("ok", TokenType.Boolean, out ok) || !ok.Boolean)
        { RetryResolve("媒体地址响应无效，正在重试"); return; }
        DataDictionary data = json.DataDictionary;
        if (!preparing)
        {
            DataToken records;
            if (data.TryGetValue("rows", TokenType.DataList, out records) && records.DataList.Count <= 512)
            {
                for (int i = 0; i < records.DataList.Count; i++)
                {
                    var record = records.DataList[i];
                    if (record.TokenType != TokenType.DataDictionary || Text(record.DataDictionary, "contentId") != selectedId) continue;
                    selectedSlot = Number(record.DataDictionary, "slot");
                    binding = Binding(record.DataDictionary);
                    if (!catalog.ValidSlot(selectedSlot) || binding == "") break;
                    preparing = true;
                    ScheduleResolve();
                    return;
                }
            }
            EndResolve("媒体地址已失效，请重新搜索或解析");
            return;
        }
        string actual = Binding(data);
        if (Text(data, "contentId") != selectedId || Number(data, "slot") != selectedSlot || actual == "" ||
            (binding != "" && actual != binding))
        {
            LookupAgain();
            return;
        }
        if (Number(data, "statusProtocol") != 2) { EndResolve("媒体播放协议版本不匹配"); return; }
        string state = Text(data, "preparationState");
        string errorCode = Text(data, "errorCode");
        if (errorCode == "SOURCE_REBIND_REQUIRED") { LookupAgain(); return; }
        if (state == "PREPARING" || state == "RETRY_WAIT" || errorCode == "UPSTREAM_ERROR" || errorCode == "UPSTREAM_REJECTED")
        {
            binding = actual;
            int delay = Number(data, "retryAfter");
            nextRequestAt = Time.realtimeSinceStartup + (delay > 0 && delay <= 300 ? Mathf.Max(5.1f, delay) : 10f);
            return;
        }
        int lease = Number(data, "leaseSeconds");
        float validUntil = sentAt + lease - 60f;
        if (state != "PREPARED" || lease <= 60 || lease > 901 || Time.realtimeSinceStartup >= validUntil ||
            Text(data, "preparationGeneration") == "" || Text(data, "audioRevision") == "")
        { EndResolve(errorCode == "" ? "媒体暂不可播放，请重新点播" : "媒体暂不可播放 · " + errorCode); return; }
        if (prefetching)
        {
            binding = actual;
            prefetchedUntil = validUntil;
            resolving = false;
            return;
        }
        PlayResolved(actual);
    }

    private bool PlayResolved(string actual)
    {
        int directSlot = DirectSlot(selectedId);
        VRCUrl playbackUrl = directSlot >= 0 ? directUrls[directSlot] :
            IsVideo(selectedId) ? catalog.Video(selectedSlot) : catalog.Audio(selectedSlot);
        if (Text(currentRequest, "id") != selectedId || VRCUrl.IsNullOrEmpty(playbackUrl))
        { EndResolve("播放条目已变更，请重试"); return false; }
        if (requestMode == 2 && !playlistSongs.ContainsKey(selectedId))
        { EndResolve("这首歌已从网易云歌单移除"); return false; }
        currentId = selectedId;
        currentMode = requestMode;
        stopAfterCurrent = false;
        if (StartsPlaylist(currentRequest))
        {
            playlistActive = true;
            ClearPlaylistHistory();
            if (autoPlaylist && player.Loop) player.Loop = false;
        }
        if (resolvedParts != null)
        {
            parts = resolvedParts;
            currentMode = 1;
            previewParts = null;
        }
        else if (requestMode == 0 && IsVideo(selectedId))
        {
            parts = new DataList();
            previewParts = null;
        }
        currentUrl = playbackUrl.Get();
        currentBinding = actual;
        currentArtist = Text(currentRequest, "artist");
        currentUser = Text(currentRequest, "user");
        currentRequest = null;
        EndResolve("正在加载 · " + selectedTitle);
        player.PlayTrack(Track.New(VideoPlayerType.AVProVideoPlayer, selectedTitle, playbackUrl));
        CommitQueue();
        RefreshMediaQueues();
        return true;
    }

    private void LookupAgain()
    {
        if (++retries > 2) { RetryResolve("播放地址繁忙"); return; }
        preparing = false;
        binding = "";
        selectedSlot = 0;
        if (!prefetching) SetStatus("播放地址已更新，正在重新获取 · " + selectedTitle);
        ScheduleResolve();
    }

    private void RetryResolve(string message)
    {
        if (++retries > 3) { EndResolve(message + "，可重新点播"); return; }
        if (!prefetching) SetStatus(message);
        nextRequestAt = Time.realtimeSinceStartup + 10f;
    }

    public bool HasQueuedNext()
    {
        EnsureQueue();
        return waiting.Count > 0;
    }

    public bool IsPreparingPlayback() { return currentRequest != null; }

    public bool IsStoppingAfterCurrent() { return stopAfterCurrent && IsCurrentTrackCallback(); }

    public bool CanExitPlayback()
    {
        return !stopAfterCurrent && currentRequest == null && IsCurrentTrackCallback() && ManualNextMode(true) != 0;
    }

    public bool HasManualWaiting() { return FirstManualWaiting() >= 0; }

    private int FirstManualWaiting()
    {
        EnsureQueue();
        for (int i = 0; i < waiting.Count; i++)
            if (!IsPlaylistEntry(waiting[i].DataDictionary)) return i;
        return -1;
    }

    public void ExitPlayback()
    {
        if (!CanExitPlayback() || !OwnQueue()) return;
        int index = FirstManualWaiting();
        if (index >= 0)
        {
            if (StartQueueEntry(waiting[index].DataDictionary, true) && player.Loop) player.Loop = false;
            return;
        }
        StopAfterCurrent();
        if (player.Loop) player.Loop = false;
        CommitQueue();
        SetStatus("当前播放结束后停止");
    }

    private void StopAfterCurrent()
    {
        stopAfterCurrent = true;
        currentMode = 0;
        playlistActive = false;
    }

    public bool HasPlaybackNext(bool playerHasNext)
    {
        return CanAdvanceManually(ManualNextMode(IsCurrentTrackCallback()), playerHasNext);
    }

    private bool CanAdvanceManually(int mode, bool playerHasNext)
    {
        if (mode == 1) return currentRequest == null && NextPart() != null;
        if (mode == 2) return currentRequest == null && (loopPlaylist || UnplayedPlaylistTrack(currentId, true) != null);
        return HasQueuedNext() || currentRequest == null && playerHasNext;
    }

    public bool TryPlayNext()
    {
        int mode = ManualNextMode(IsCurrentTrackCallback());
        if (mode == 0 && !HasQueuedNext()) return currentRequest != null;
        if (!CanAdvanceManually(mode, false) || !CanResolve() || !OwnQueue()) return true;
        if (mode == 1)
        {
            StartResolve(NextPart(), 1, null, true);
            return true;
        }
        if (mode == 2)
        {
            if (playlistSongs.ContainsKey(currentId)) MarkPlaylistTrackPlayed(currentId);
            var next = NextPlaylistTrack(currentId);
            if (next != null) StartPlaylistTrack(next, false, true);
            return true;
        }
        AdvanceQueuedTrack();
        return true;
    }

    private int ManualNextMode(bool matchesCurrent)
    {
        if (currentRequest != null)
        {
            int pendingMode = Number(currentRequest, "mode");
            if (pendingMode != 0) return pendingMode;
            DataToken multipart;
            if (currentRequest.TryGetValue("multipart", TokenType.Boolean, out multipart) && multipart.Boolean) return 1;
            return 0;
        }
        if (!matchesCurrent) return 0;
        if (currentMode == 1 && parts.Count > 1) return 1;
        return currentMode == 2 && playlistActive && playlistTracks.Count > 0 ? 2 : 0;
    }

    private void AdvanceQueuedTrack()
    {
        if (currentRequest != null)
        {
            ResetResolve();
            currentRequest = null;
            previewParts = null;
        }
        playlistActive = false;
        StartQueueEntry(waiting[0].DataDictionary, true);
    }

    public override void OnVideoEnd()
    {
        if (!InRoom() || !Networking.IsOwner(gameObject) || currentRequest != null) return;
        EnsureQueue();
        int mode;
        bool matchesCurrent = currentId != "" && currentUrl == player.Track.GetUrl();
        if (stopAfterCurrent && matchesCurrent)
        {
            stopAfterCurrent = false;
            CommitQueue();
            SetStatus("已停止续播");
            return;
        }
        var next = NextAfterEnd(matchesCurrent, out mode);
        bool finishedPlaylist = matchesCurrent && playlistActive && currentMode == 2 && mode != 2;
        if (finishedPlaylist) playlistActive = false;
        if (next != null)
        {
            if (mode == 0 && StartQueueEntry(next, false)) return;
            if (mode == 1 && StartResolve(next, 1)) return;
            if (mode == 2 && StartPlaylistTrack(next, false, false)) return;
        }
        if (finishedPlaylist) CommitQueue();
    }

    private DataDictionary NextAfterEnd(bool matchesCurrent, out int mode)
    {
        DataDictionary next = null;
        if (matchesCurrent)
        {
            if (currentMode == 1 && autoParts) next = NextPart();
            else if (currentMode == 2 && autoPlaylist && playlistActive) next = NextPlaylistTrack();
        }
        if (next != null)
        {
            mode = currentMode;
            return next;
        }
        mode = 0;
        return waiting.Count > 0 ? waiting[0].DataDictionary : null;
    }

    private DataDictionary NextPlaylistTrack(string excludedId = "")
    {
        var next = UnplayedPlaylistTrack(excludedId);
        if (next != null || !loopPlaylist || playlistTracks.Count == 0) return next;
        ClearPlaylistHistory();
        if (!shufflePlaylist) return playlistTracks[0].DataDictionary;
        // Avoid replaying the previous round's last song at the start of the new round.
        var first = UnplayedPlaylistTrack(currentId);
        return first ?? playlistTracks[0].DataDictionary;
    }

    private DataDictionary NextPart()
    {
        for (int i = 0; i + 1 < parts.Count; i++)
            if (Text(parts[i].DataDictionary, "id") == currentId) return parts[i + 1].DataDictionary;
        return null;
    }

    private DataDictionary UnplayedPlaylistTrack(string excludedId = "", bool firstEligible = false)
    {
        DataDictionary next = null;
        int eligible = 0;
        for (int i = 0; i < playlistTracks.Count; i++)
        {
            var track = playlistTracks[i].DataDictionary;
            string id = Text(track, "id");
            if (id == excludedId || heardPlaylistSongs.ContainsKey(id)) continue;
            if (!shufflePlaylist || firstEligible) return track;
            if (Random.Range(0, ++eligible) == 0) next = track;
        }
        return next;
    }

    private void ClearPlaylistHistory()
    {
        playedPlaylistTracks.Clear();
        heardPlaylistSongs.Clear();
    }

    private bool MarkPlaylistTrackPlayed(string id)
    {
        if (heardPlaylistSongs.ContainsKey(id)) return false;
        heardPlaylistSongs.SetValue(id, true);
        playedPlaylistTracks.Add(id);
        return true;
    }

    public override void OnVideoStart()
    {
        if (!IsCurrentTrackCallback()) return;
        SetStatus("正在播放 · " + player.Track.GetTitle());
        if (playlistActive && currentMode == 2 && Networking.IsOwner(gameObject) &&
            MarkPlaylistTrackPlayed(currentId)) CommitQueue();
    }

    public override void OnVideoError(VideoError error)
    {
        if (!IsCurrentTrackCallback()) return;
        SetStatus(player.RetryPending ? "加载出错，正在重试" : "加载失败，可重新点播或切歌");
    }

    public override void OnVideoStop()
    {
        if (playlistActive && Networking.IsOwner(gameObject))
            SendCustomEventDelayedFrames(nameof(CheckPlaylistStopped), 1);
    }

    public void CheckPlaylistStopped()
    {
        if (!playlistActive || currentRequest != null || !Networking.IsOwner(gameObject) ||
            !player.Stopped || player.IsLoading || player.RetryPending || player.Track.GetUrl() != "") return;
        playlistActive = false;
        CommitQueue();
    }

    private bool IsCurrentTrackCallback()
    {
        return player != null && currentRequest == null && currentId != "" && currentUrl == player.Track.GetUrl();
    }

    private void ReturnCurrentRequest()
    {
        DataDictionary entry = null;
        if (StartsPlaylist(currentRequest) && playlists.Count > 0) entry = PlaylistQueueRow();
        else if (Number(currentRequest, "mode") == 0)
        {
            entry = currentRequest;
            entry.Remove("mode");
        }
        if (entry != null && Find(Text(entry, "id")) < 0)
        {
            waiting.Add(entry);
            for (int i = waiting.Count - 1; i > 0; i--) waiting[i] = waiting[i - 1];
            waiting[0] = entry;
        }
        currentRequest = null;
    }

    private void EndResolve(string message)
    {
        bool wasPrefetch = prefetching;
        ResetResolve();
        if (wasPrefetch) return;
        if (currentRequest != null && Networking.IsOwner(gameObject))
        {
            if (Number(currentRequest, "mode") == 2 && !StartsPlaylist(currentRequest)) playlistActive = false;
            ReturnCurrentRequest();
            CommitQueue();
            RefreshMediaQueues();
        }
        if (message != "") SetStatus(message);
    }

    private void ResetResolve()
    {
        if (receiver != null) receiver.Retire();
        receiver = null;
        prefetching = resolving = dispatched = false;
        prefetchedUntil = 0;
        nextRequestAt = 0;
        if (requests != null) requests.CancelString(this);
        expected = partsRequestUrl = VRCUrl.Empty;
        resolvedParts = null;
    }

    public void Play0() { PlayRow(0); } public void Remove0() { Remove(0); }
    public void Play1() { PlayRow(1); } public void Remove1() { Remove(1); }
    public void Play2() { PlayRow(2); } public void Remove2() { Remove(2); }
    public void Play3() { PlayRow(3); } public void Remove3() { Remove(3); }
    public void Play4() { PlayRow(4); } public void Remove4() { Remove(4); }
    public void Play5() { PlayRow(5); } public void Remove5() { Remove(5); }
    public void Play6() { PlayRow(6); } public void Remove6() { Remove(6); }
    public void Play7() { PlayRow(7); } public void Remove7() { Remove(7); }
    public void OpenPlaylist0() { OpenPlaylistRow(0); }
    public void OpenPlaylist1() { OpenPlaylistRow(1); }
    public void OpenPlaylist2() { OpenPlaylistRow(2); }
    public void OpenPlaylist3() { OpenPlaylistRow(3); }
    public void OpenPlaylist4() { OpenPlaylistRow(4); }
    public void OpenPlaylist5() { OpenPlaylistRow(5); }
    public void OpenPlaylist6() { OpenPlaylistRow(6); }
    public void OpenPlaylist7() { OpenPlaylistRow(7); }
}
