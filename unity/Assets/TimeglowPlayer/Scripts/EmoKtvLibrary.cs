using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.SDK3.Data;
using VRC.SDK3.Persistence;
using VRC.SDK3.StringLoading;

[DefaultExecutionOrder(30)]
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvLibrary : UdonSharpBehaviour
{
    public EmoKtvLanguage localization;
    private string Ui(string key) { return localization==null?key:localization.Get(key); }
    private string UiMessageFor(Component target,string text) { return localization==null?text:localization.TrackMessage(target,text); }
    private string UiContentFor(Component target,string text) { return localization==null?text:localization.Content(target,text); }

    public EmoKtvPanel panel;
    public EmoKtvLobbyFunctions lobbyFunctions;
    public InputField searchField;
    public TMPro.TMP_InputField pinyinSearchText;
    public TMPro.TMP_InputField pinyinComposition;
    public GameObject pinyinKeyboard;
    public GameObject pinyinSearchBar;
    public EmoKtvSearchInput searchAdapter;
    public EmoKtvBiliBrowser internalKeyboard;
    public EmoHome888.EmoKtvBiliBrowser sharedSongInput;
    private int songProgressView = -1;
    private bool songProgressFramed;
    private int songConfirmedSegments, songTotalSegments;
    private bool songWaitingForResult;
    private string songProgressError = "";
    public EmoKtvSearchInput kugouSearchAdapter, neteaseSearchAdapter;
    public Image[] sourceButtonImages;
    public TMPro.TMP_Text[] sourceButtonLabels, sourceLabels;
    public int searchProvider;
    public Color sourceSelectionColor = new Color(0.19f, 0.34f, 0.45f, 1f);
    public Color sourceSelectedText = new Color(0.65f, 0.83f, 0.95f, 1f);
    public Color sourceIdleText = new Color(0.58f, 0.65f, 0.71f, 1f);
    private string queuedProvider = "kugou", pendingProvider = "kugou", currentProvider = "kugou";
    public EmoKtvKeywordTransport keywordTransport;
    public EmoKtvQueue songQueue;
    public EmoKtv888MediaPanel room888;
    public VRCUrl defaultSongsUrl;
    public VRCUrl[] genreUrls;
    public VRCUrl startupCatalogUrl, neteaseHotSongsUrl;
    private string[] genreCodes = { "zh-pop", "yue-pop", "en-pop", "ja-pop", "ko-pop", "acg" };
    private string[] genreNames = { "华语流行", "粤语流行", "英语流行", "日语流行", "韩语流行", "ACG 歌曲" };
    private int requestedGenre = -1, currentGenre = -1;
    private DataDictionary genreCatalogs;
    private bool catalogQueued, catalogPending;
    private float catalogCheckAt;
    private float chartRefreshAt = float.PositiveInfinity;
    private double chartRetryBoundary;
    private bool startupCatalogActive, startupTopReady;
    private int startupCatalogAttempts;
    public Button[] favoriteButtons;
    public EmoKtvHotArtists hotArtists;
    public EmoKtvHotSongsSource hotSongs;
    public Image hotSongsButton;
    public TMPro.TMP_Text hotSongsButtonLabel, songHeading;
    public EmoKtvRecommendClient recommendClient;
    public Image recommendButton;
    public TMPro.TMP_Text recommendButtonLabel;
    public Image[] recommendModeImages;
    public TMPro.TMP_Text[] recommendModeLabels;
    public Button recommendRefreshButton;
    public TMPro.TMP_Text recommendRefreshLabel;
    public GameObject[] trendRows;
    public TMPro.TMP_Text[] trendHeatLabels, trendMoveLabels, trendTitleLabels, trendArtistLabels, hotTotalLabels;
    private bool hotSongsView, recommendView;
    private DataList observedHotSongs;
    private bool observedHotLoading, observedHotFailure;
    private int hotSongsPage, recommendPage;
    private string requestedArtistId = "", currentArtistId = "";
    public const string FavoritesKey = "emo.ktv.favorites.v1";

    public const string NeteaseFavoritesKey = "emo.ktv.favorites.ne.v1";
    private DataDictionary neteaseFavorites;
    private bool neteaseRestored, neteaseRestoreError, kugouStorageDirty, neteaseStorageDirty;
    private string neteaseLastGoodJson = "";
    private const string BilibiliFavoritesKey = "emo.ktv.favorites.bili.v1";
    private DataDictionary biliFavorites;
    private bool biliRestored, biliRestoreError, biliStorageDirty;
    private string biliLastGoodJson = "";
    private DataDictionary favorites;
    private DataList results;
    private DataList displayed;
    private DataList top500Songs, neteaseHotSongs;
    private bool initialized, restored, restoreError, favoritesView;
    private int favoriteRevision, shownFavoriteRevision = -1;
    private bool favoriteWriteRejected;
    private bool pending, queued, dispatchScheduled, usageScheduled, pendingResultApplied;
    private int page, total, viewVersion, pendingVersion;
    private string queuedKeyword = "";
    private VRCUrl queuedDirectUrl;
    private bool defaultView, queuedDefault;
    private string lastGoodJson = "";
    private string query = "";

    public void SourceKugou() { SelectSearchSource(0); }
    public void SourceNetease() { SelectSearchSource(1); }

    public void SetSongInputMode(bool useInternalKeyboard)
    {
        if (sharedSongInput == null && useInternalKeyboard && internalKeyboard != null && searchAdapter != null)
            internalKeyboard.SeedSongPinyin(searchAdapter.Keyword);
        SetAdapterInputMode(kugouSearchAdapter, useInternalKeyboard);
        SetAdapterInputMode(neteaseSearchAdapter, useInternalKeyboard);
        if (searchAdapter != kugouSearchAdapter && searchAdapter != neteaseSearchAdapter)
            SetAdapterInputMode(searchAdapter, useInternalKeyboard);
        RefreshSongSearchProgress();
    }

    private void SetAdapterInputMode(EmoKtvSearchInput adapter, bool useInternalKeyboard)
    {
        if (adapter == null) return;
        adapter.useInternalKeyboard = useInternalKeyboard;
        adapter.SetInputActive(adapter == searchAdapter);
    }

    public void FocusNativeSearch() { if(searchAdapter!=null&&!searchAdapter.useInternalKeyboard)searchAdapter.PrepareFocus(); }
    public void ResetNativeSearch()
    {
        if(kugouSearchAdapter!=null)kugouSearchAdapter.ResetInput();
        if(neteaseSearchAdapter!=null)neteaseSearchAdapter.ResetInput();
    }
    public void CancelInputSearch()
    {
        bool wasActive=queued||pending;
        CancelLobbyWork();dispatchScheduled=pendingResultApplied=false;songProgressView=-1;
        songConfirmedSegments=songTotalSegments=0;songWaitingForResult=false;songProgressError="";
        queuedDirectUrl=VRCUrl.Empty;RefreshSongSearchProgress();if(wasActive)Status("");
    }

    public void SelectSearchSource(int provider)
    {
        EnsureState();
        if (kugouSearchAdapter == null) kugouSearchAdapter = searchAdapter;
        EmoKtvSearchInput target = provider == 1 ? neteaseSearchAdapter : kugouSearchAdapter;
        if (target == null) { Status("搜索来源尚未连接"); return; }
        if (searchAdapter == target && searchProvider == provider)
        {
            RefreshSourceButtons();
            if (hotSongsView || recommendView) ResetSearch();
            return;
        }
        if (searchAdapter != null)
        {
            searchAdapter.SetInputActive(false);
            if (panel != null && searchAdapter.field != null) panel.Reveal(searchAdapter.field.gameObject, "", 0);
        }
        searchProvider = provider;
        searchAdapter = target;
        target.SetInputActive(true);
        if (panel != null && target.field != null) panel.Reveal(target.field.gameObject, "source:" + provider, 0);
        RefreshSourceButtons();
        ResetSearch();
    }

    public void RefreshSourceButtons()
    {
        if (panel == null || sourceButtonImages == null || sourceButtonLabels == null) return;
        for (int i = 0; i < sourceButtonImages.Length && i < sourceButtonLabels.Length; i++)
        {
            bool selected = !hotSongsView && !recommendView && i == searchProvider;
            panel.Paint(sourceButtonImages[i], selected ? sourceSelectionColor : Color.clear);
            panel.Paint(sourceButtonLabels[i], selected ? sourceSelectedText : sourceIdleText);
        }
    }

    public bool IsNeteaseId(string id)
    {
        if (id == null || !id.StartsWith("ne:") || id.Length < 4 || id.Length > 23 || id[3] == '0') return false;
        for (int i = 3; i < id.Length; i++) if (id[i] < '0' || id[i] > '9') return false;
        return true;
    }

    public bool IsSongId(string id)
    {
        return id != null && (((id.StartsWith("kg:") || id.StartsWith("hash:")) && id.Length > 3) || IsNeteaseId(id));
    }

    public bool IsBilibiliVideoId(string id)
    {
        if (id == null || id.Length < 19 || id.Length > 23 || id.Substring(0, 7) != "bili:BV" ||
            id[17] != ':' || id[18] == '0') return false;
        for (int i = 7; i < 17; i++)
        {
            char c = id[i];
            if ((c < '0' || c > '9') && (c < 'A' || c > 'Z') && (c < 'a' || c > 'z')) return false;
        }
        for (int i = 18; i < id.Length; i++) if (id[i] < '0' || id[i] > '9') return false;
        return true;
    }

    public void SetSourceBadge(TMPro.TMP_Text label, string id, bool neteasePlaylist = false)
    {
        if (label == null) return;
        bool native = neteasePlaylist || IsNeteaseId(id);
        bool kugou = id != null && (id.StartsWith("kg:") || id.StartsWith("hash:"));
        bool bili = IsBilibiliVideoId(id);
        label.text = UiMessageFor(label, native ? "易" : kugou ? "酷" : bili ? "B" : "");
        label.color = native ? new Color(0.96f, 0.61f, 0.72f, 1f) : panel.accent;
        Transform badge = label.gameObject.transform.parent;
        if (badge.name == "SourceBadge")
        {
            Image background = badge.GetComponent<Image>();
            if (background != null) background.color = native ? new Color(.38f, .20f, .28f, 1f) : new Color(.14f, .28f, .38f, 1f);
            badge.gameObject.SetActive(native || kugou || bili);
        }
        label.gameObject.SetActive(native || kugou || bili);
    }

    public string SearchFailureMessage(DataDictionary body)
    {
        string code = Text(body, "code");
        string provider = Text(body, "provider") == "netease" ? "网易云" : "酷狗";
        if (code == "keyword_not_allowed") return "关键词不允许搜索";
        if (code == "AUTH_REQUIRED") return provider + (provider == "网易云" ? "账号需要管理员重新扫码授权" : "账号需要重新授权，请联系管理员");
        if (code == "VERIFY_REQUIRED") return provider + "账号需要管理员完成官方验证";
        if (code == "PROVIDER_DISABLED") return provider + "搜索尚未启用";
        if (code == "INVALID_QUERY") return provider + "搜索关键词无效，请重新输入";
        if (code == "SEARCH_BUSY" || code == "RATE_LIMITED") return provider + "搜索繁忙，请稍后重试";
        if (code == "LOGIN_ENVIRONMENT_BLOCKED") return provider + "登录环境被平台拦截，请联系管理员";
        return provider + "搜索失败" + (code == "" ? "，请稍后重试" : "（" + code + "）");
    }

    private DataList FavoriteRows()
    {
        if (room888 == null) return GetFavoriteRows();
        var shared = SharedChartLibrary();
        return shared == null ? new DataList() : shared.GetFavoriteRows();
    }

    public DataList GetFavoriteRows()
    {
        EnsureState();
        DataList all = new DataList();
        DataList values = favorites.GetValues();
        for (int i = 0; i < values.Count; i++) all.Add(values[i]);
        values = neteaseFavorites.GetValues();
        for (int i = 0; i < values.Count; i++) all.Add(values[i]);
        values = biliFavorites.GetValues();
        for (int i = 0; i < values.Count; i++) all.Add(values[i]);
        return all;
    }

    private void EnsureState()
    {
        if (initialized) return;
        initialized = true;
        favorites = new DataDictionary();
        neteaseFavorites = new DataDictionary();
        biliFavorites = new DataDictionary();
        results = new DataList();
        displayed = new DataList();
        top500Songs = new DataList();
        neteaseHotSongs = new DataList();
        genreCatalogs = new DataDictionary();
        catalogCheckAt = Time.realtimeSinceStartup + 7f;
    }

    private void Start()
    {
        EnsureState();
        // Run after the original panel initializes its controls and player callbacks.
        SendCustomEventDelayedFrames(nameof(InitializeView), 1);
    }

    private bool roomViewInitialized;

    private void OnEnable()
    {
        if (room888 != null && !roomViewInitialized) SendCustomEventDelayedFrames(nameof(InitializeView), 1);
        else if (initialized)
        {
            if (room888 != null) RefreshSharedFavorites(SharedChartLibrary());
            ScheduleDispatch();
        }
    }

    private void OnDisable() { CancelLocalRequests(); }

    public void CancelLobbyWork()
    {
        queued = pending = false; viewVersion++;
        if (recommendClient != null) recommendClient.CancelPending();
        if (keywordTransport != null) keywordTransport.CancelSearch();
    }

    public void CancelLocalRequests()
    {
        CancelLobbyWork();
        if (keywordTransport != null && keywordTransport.requests != null)
            keywordTransport.requests.CancelString(this);
        if (hotSongs != null) hotSongs.CancelQueued();
        catalogQueued = catalogPending = false; catalogCheckAt = 0f;
    }

    public void ShowNeteaseCatalog(DataDictionary catalog)
    {
        EnsureState();
        CloseRecommendView();
        if (searchProvider != 1) SelectSearchSource(1);
        CancelLobbyWork();
        favoritesView = defaultView = queuedDefault = false;
        requestedGenre = -1; requestedArtistId = ""; pendingProvider = "netease";
        ApplySearchBody(catalog);
    }

    private void Update()
    {
        CheckCatalog();
        if (room888 != null && hotSongsView && gameObject.activeInHierarchy && room888.InRoom())
        {
            var loader = HotSongsLoader();
            if (loader != null && (observedHotSongs != loader.Songs || observedHotLoading != loader.IsLoading || observedHotFailure != loader.Failed))
                Render();
        }
    }

    private EmoKtvLibrary SharedChartLibrary()
    {
        if (room888 == null || room888.bili == null || room888.bili.sharedUrlConfig == null) return null;
        return room888.bili.sharedUrlConfig.library;
    }

    private EmoKtvHotSongsSource HotSongsLoader()
    {
        var shared = SharedChartLibrary();
        return shared != null && shared.hotSongs != null ? shared.hotSongs : hotSongs;
    }

    private void ReadSharedCharts(EmoKtvLibrary shared)
    {
        var previous = CachedChart(currentProvider);
        var top = shared.GetChartSongs(false);
        var netease = shared.GetChartSongs(true);
        if (top != null && top.Count > 0) top500Songs = top;
        if (netease != null && netease.Count > 0) neteaseHotSongs = netease;
        startupCatalogActive = shared.IsStartupCatalogLoading();
        var chart = CachedChart(currentProvider);
        if (!defaultView || favoritesView || chart.Count == 0 || chart == results ||
            (results.Count != 0 && results != previous)) return;
        results = chart;
        total = chart.Count;
        query = ChartName(currentProvider);
        if (!hotSongsView) Render();
    }

    public DataList GetChartSongs(bool netease) { return netease ? neteaseHotSongs : top500Songs; }

    public DataDictionary GetGenreCatalog(string code)
    {
        DataToken catalog;
        return genreCatalogs != null && genreCatalogs.TryGetValue(code, TokenType.DataDictionary, out catalog)
            ? catalog.DataDictionary : null;
    }

    private void CheckCatalog()
    {
        if (!CanRequestHere()) return;
        CheckOwnCatalog();
    }

    private void CheckOwnCatalog()
    {
        float now = Time.realtimeSinceStartup;
        if (!CanRequestHere() || !initialized || now < catalogCheckAt || catalogQueued || VRCUrl.IsNullOrEmpty(startupCatalogUrl)) return;
        if (catalogPending)
        {
            catalogPending = false;
            if (startupCatalogActive) RetryStartupCatalog(false);
            return;
        }
        if (ReadLocalStartupCache()) { catalogCheckAt = now + 2f; return; }
        if (!startupCatalogActive && now < chartRefreshAt) return;
        if (keywordTransport != null && keywordTransport.requests != null)
            catalogQueued = keywordTransport.requests.QueueString(this, nameof(DispatchCatalogSnapshot), startupCatalogActive ? 3 : 8);
        catalogCheckAt = now + 2f;
    }

    public bool IsStartupCatalogLoading() { return startupCatalogActive; }

    public EmoHome888.EmoKtvSharedContentCache sharedContentCache;
    private string observedStartupBody = "";
    private DataDictionary sharedStartupCatalog;
    public DataDictionary GetStartupCatalogSnapshot() { return sharedStartupCatalog; }
    public void EnsureSharedStartupCatalog()
    {
        EnsureState();
        if (sharedStartupCatalog == null && !startupCatalogActive && startupCatalogAttempts == 0)
        { startupCatalogActive = true; catalogCheckAt = Time.realtimeSinceStartup; }
        CheckOwnCatalog();
    }

    public bool CanRequestHere()
    {
        return gameObject.activeInHierarchy && (room888 == null || room888.InRoom()) &&
            (lobbyFunctions == null || lobbyFunctions.CanRequestHere());
    }

    private bool ReadLocalStartupCache()
    {
        if (sharedContentCache == null || VRCUrl.IsNullOrEmpty(startupCatalogUrl)) return false;
        string json = sharedContentCache.Get("startup-catalog:" + startupCatalogUrl.Get());
        if (json == "") return false;
        if (json != observedStartupBody)
        {
            var body = ReadCatalogResponse(json);
            if (body == null) return false;
            observedStartupBody = json; ApplyGenreSnapshot(body); ApplyStartupCatalog(body);
        }
        bool ready = startupTopReady && genreCatalogs.Count == genreCodes.Length && (hotArtists == null || hotArtists.HasSnapshot());
        if (ready && startupCatalogActive) FinishStartupCatalog();
        return ready;
    }

    private void StoreLocalStartupCache(string json)
    {
        observedStartupBody = json;
        if (sharedContentCache != null && !VRCUrl.IsNullOrEmpty(startupCatalogUrl))
            sharedContentCache.Put("startup-catalog:" + startupCatalogUrl.Get(), json, 300f, this);
    }

    public void DispatchCatalogSnapshot()
    {
        catalogQueued = false;
        float now = Time.realtimeSinceStartup;
        if (!CanRequestHere() || catalogPending || VRCUrl.IsNullOrEmpty(startupCatalogUrl) ||
            (!startupCatalogActive && now < chartRefreshAt)) return;
        catalogPending = true;
        if (startupCatalogActive) startupCatalogAttempts++;
        else chartRefreshAt = now + 300f;
        catalogCheckAt = now + 45f;
        VRCStringDownloader.LoadUrl(startupCatalogUrl, (VRC.Udon.Common.Interfaces.IUdonEventReceiver)this);
    }

    public override void OnStringLoadSuccess(IVRCStringDownload download)
    {
        if (!catalogPending || download.Url.Get() != startupCatalogUrl.Get()) return;
        catalogPending = false;
        DataDictionary body = ReadCatalogResponse(download.Result);
        if (body != null)
        {
            StoreLocalStartupCache(download.Result);
            ApplyGenreSnapshot(body);
            ApplyStartupCatalog(body);
        }
        if (!startupCatalogActive) return;
        if (startupTopReady && genreCatalogs.Count == genreCodes.Length && (hotArtists == null || hotArtists.HasSnapshot()))
            FinishStartupCatalog();
        else RetryStartupCatalog(false);
    }

    public override void OnStringLoadError(IVRCStringDownload download)
    {
        if (!catalogPending || download.Url.Get() != startupCatalogUrl.Get()) return;
        catalogPending = false;
        if (startupCatalogActive) RetryStartupCatalog(download.ErrorCode == 404);
    }

    private void RetryStartupCatalog(bool unavailable)
    {
        if (unavailable || startupCatalogAttempts >= 3) FinishStartupCatalog();
        else catalogCheckAt = Time.realtimeSinceStartup + 5.1f;
    }

    private void FinishStartupCatalog()
    {
        startupCatalogActive = false;
        if (hotArtists != null) hotArtists.MarkUnavailable();
        if (float.IsPositiveInfinity(chartRefreshAt)) chartRefreshAt = Time.realtimeSinceStartup + 86400f;
        if (defaultView && !favoritesView && results.Count == 0)
            ShowDefaultSongs(currentProvider, true);
    }

    private DataDictionary ReadCatalogResponse(string json)
    {
        DataToken root, ok, schema;
        if (json == null || !VRCJson.TryDeserializeFromJson(json, out root) || root.TokenType != TokenType.DataDictionary ||
            !root.DataDictionary.TryGetValue("schema", TokenType.Double, out schema) || schema.Double != 1 ||
            !root.DataDictionary.TryGetValue("ok", TokenType.Boolean, out ok) || !ok.Boolean)
            return null;
        return root.DataDictionary;
    }

    private void ApplyStartupCatalog(DataDictionary body)
    {
        sharedStartupCatalog = body;
        DataToken artist, top, netease, bili, nextRefresh;
        DataList previous = CachedChart(currentProvider);
        bool biliReady = body.TryGetValue("bilibiliRanking", TokenType.DataDictionary, out bili);
        if (biliReady)
        {
            if (sharedSongInput != null) sharedSongInput.ApplyRankingCatalog(bili.DataDictionary);
            else if (room888 != null && room888.bili != null) room888.bili.ApplyRankingCatalog(bili.DataDictionary);
            else if (songQueue != null && songQueue.biliBrowser != null) songQueue.biliBrowser.ApplyRankingCatalog(bili.DataDictionary);
        }
        if (body.TryGetValue("nextChartRefreshAt", TokenType.Double, out nextRefresh) && nextRefresh.Double > 0)
        {
            double utcMs = (System.DateTime.UtcNow.Ticks - 621355968000000000L) / 10000d;
            float delay = Mathf.Clamp((float)((nextRefresh.Double - utcMs) / 1000d) + 120f, 120f, 86520f);
            DataToken stale;
            bool biliOld = !biliReady ||
                (bili.DataDictionary.TryGetValue("stale", TokenType.Boolean, out stale) && stale.Boolean);
            if (biliOld && chartRetryBoundary != nextRefresh.Double)
            {
                chartRetryBoundary = nextRefresh.Double;
                delay = 120f;
            }
            chartRefreshAt = Time.realtimeSinceStartup + delay;
        }
        if (hotArtists != null && body.TryGetValue("artistSnapshot", TokenType.DataDictionary, out artist))
            hotArtists.ApplySnapshot(artist.DataDictionary);
        if (body.TryGetValue("top500", TokenType.DataDictionary, out top))
        {
            DataList songs = ReadDefaultCatalog(top.DataDictionary, false);
            if (songs != null) { top500Songs = songs; startupTopReady = true; }
        }
        if (body.TryGetValue("neteaseHot", TokenType.DataDictionary, out netease))
        {
            DataList songs = ReadDefaultCatalog(netease.DataDictionary, true);
            if (songs != null)
            {
                neteaseHotSongs = songs;
                if (lobbyFunctions != null) lobbyFunctions.StoreChartSnapshot(3, netease.DataDictionary);
            }
        }
        if (!defaultView || favoritesView || (results.Count != 0 && results != previous)) return;
        DataList chart = CachedChart(currentProvider);
        if (chart.Count == 0 || chart == results) return;
        results = chart; total = chart.Count;
        query = ChartName(currentProvider);
        Render();
        if (room888 == null) Status(query);
    }

    private DataList ReadDefaultCatalog(DataDictionary chart, bool netease)
    {
        DataToken schema, ok, rows, count;
        if (!chart.TryGetValue("schema", TokenType.Double, out schema) || schema.Double != 1 ||
            !chart.TryGetValue("ok", TokenType.Boolean, out ok) || !ok.Boolean ||
            !chart.TryGetValue("songs", TokenType.DataList, out rows) || rows.DataList.Count > (netease ? 200 : 500) ||
            !chart.TryGetValue("total", TokenType.Double, out count) || count.Double < 0)
            return null;
        if (netease && (Text(chart, "provider") != "netease" || Text(chart, "playlistId") != "3778678" ||
            count.Double != rows.DataList.Count)) return null;
        DataList clean = CleanSongRows(rows.DataList, netease ? "netease" : "kugou");
        return clean != null && clean.Count > 0 && (!netease || clean.Count == rows.DataList.Count) ? clean : null;
    }

    private void ApplyGenreSnapshot(DataDictionary response)
    {
        DataToken catalogs, schema, ok;
        if (!response.TryGetValue("genres", TokenType.DataList, out catalogs) || catalogs.DataList.Count > genreCodes.Length)
            return;
        DataDictionary accepted = new DataDictionary();
        for (int i = 0; i < catalogs.DataList.Count; i++)
        {
            DataToken catalog = catalogs.DataList[i];
            if (catalog.TokenType != TokenType.DataDictionary) continue;
            DataDictionary body = catalog.DataDictionary;
            string code = Text(body, "genreCode");
            bool known = false;
            for (int j = 0; j < genreCodes.Length; j++)
                if (code == genreCodes[j]) { known = true; break; }
            DataToken songs, count;
            if (!known || accepted.ContainsKey(code) || Text(body, "query") == "" ||
                !body.TryGetValue("schema", TokenType.Double, out schema) || schema.Double != 1 ||
                !body.TryGetValue("ok", TokenType.Boolean, out ok) || !ok.Boolean ||
                !body.TryGetValue("total", TokenType.Double, out count) || count.Double < 0 ||
                !body.TryGetValue("songs", TokenType.DataList, out songs) || songs.DataList.Count > 300)
                continue;
            bool valid = true;
            for (int j = 0; j < songs.DataList.Count; j++)
            {
                DataToken row = songs.DataList[j];
                if (!ValidSong(row) || IsNeteaseId(Text(row.DataDictionary, "id"))) { valid = false; break; }
            }
            if (!valid) continue;
            accepted.SetValue(code, true);
            genreCatalogs.SetValue(code, catalog);
        }
    }

    public void InitializeView()
    {
        if (room888 != null)
        {
            if (roomViewInitialized || !room888.InRoom()) return;
            roomViewInitialized = true;
        }
        EnsureState();
        if (kugouSearchAdapter == null) kugouSearchAdapter = searchAdapter;
        searchAdapter = kugouSearchAdapter;
        searchProvider = 0;
        if (searchField != null) searchField.text = "";
        if (sharedSongInput != null) sharedSongInput.InitializeInputMode();
        else if (internalKeyboard != null) internalKeyboard.InitializeInputMode();
        searchAdapter.SetInputActive(true);
        searchAdapter.ResetInput();
        if (sharedSongInput != null) sharedSongInput.ResetSongKeyboard();
        else if (internalKeyboard != null) internalKeyboard.ResetSongPinyin();
        if (neteaseSearchAdapter != null)
        {
            neteaseSearchAdapter.ResetInput();
            neteaseSearchAdapter.inputActive = false;
            if (neteaseSearchAdapter.field != null) neteaseSearchAdapter.field.gameObject.SetActive(false);
        }
        RefreshSourceButtons();
        var shared = SharedChartLibrary();
        if (shared != null)
        {
            currentProvider = "kugou";
            defaultView = true;
            catalogCheckAt = Time.realtimeSinceStartup;
            ReadSharedCharts(shared);
            ShowDefaultSongs(currentProvider, true);
            return;
        }
        if (VRCUrl.IsNullOrEmpty(startupCatalogUrl) || keywordTransport == null || keywordTransport.requests == null)
        { LoadDefaultSongs(); return; }
        startupCatalogActive = true;
        currentProvider = "kugou";
        defaultView = true;
        catalogCheckAt = Time.realtimeSinceStartup;
        CheckCatalog();
        Render();
    }

    public void LoadDefaultSongs() { ShowDefaultSongs("kugou", false); }

    private string SelectedSearchProvider() { return searchProvider == 1 ? "netease" : "kugou"; }
    private string ChartName(string provider) { return provider == "netease" ? "热歌榜" : "TOP500"; }
    private DataList CachedChart(string provider) { return provider == "netease" ? neteaseHotSongs : top500Songs; }

    private void ShowDefaultSongs(string provider, bool reuseCached)
    {
        EnsureState();
        if (provider == "netease" && lobbyFunctions != null)
        {
            CancelInputSearch();
            CloseHotSongs();
            favoritesView = false; defaultView = true; queuedDefault = false;
            requestedGenre = currentGenre = -1; requestedArtistId = currentArtistId = "";
            currentProvider = provider; query = "网易云榜单";
            results = new DataList(); total = page = 0;
            lobbyFunctions.NeteaseHomeOpened();
            Render(); lobbyFunctions.ui.SearchResults(); Status("");
            return;
        }
        var shared = SharedChartLibrary();
        if (shared != null)
        {
            ReadSharedCharts(shared);
            reuseCached = true;
        }
        DataList cached = CachedChart(provider);
        bool hasCached = reuseCached && cached.Count > 0;
        if (reuseCached && !hasCached && defaultView && !favoritesView && currentProvider == provider &&
            ((queued && queuedDefault && queuedProvider == provider) ||
             (pending && pendingVersion == viewVersion && pendingProvider == provider))) return;

        requestedArtistId = currentArtistId = "";
        requestedGenre = currentGenre = -1;
        if (hotArtists != null) hotArtists.Highlight("");
        favoritesView = false;
        defaultView = queuedDefault = true;
        page = 0;
        viewVersion++;
        queuedProvider = currentProvider = provider;
        queuedKeyword = ChartName(provider);
        queuedDirectUrl = provider == "netease" ? neteaseHotSongsUrl : defaultSongsUrl;
        queued = !hasCached && !startupCatalogActive && !VRCUrl.IsNullOrEmpty(queuedDirectUrl);
        results = hasCached ? cached : new DataList();
        total = results.Count;
        query = queuedKeyword;
        if (pending) keywordTransport.CancelSearch();
        Render();
        if (hasCached) { if (room888 == null) Status(query); }
        else if (!queued && !startupCatalogActive) Status("榜单暂不可用");
        ScheduleDispatch();
    }

    public void TogglePinyinKeyboard()
    {
        if (pinyinKeyboard == null || pinyinSearchBar == null) return;
        bool visible = !pinyinKeyboard.activeSelf;
        pinyinKeyboard.SetActive(visible);
        pinyinSearchBar.SetActive(visible);
    }

    public void ClearPinyinSearch()
    {
        if (pinyinSearchText != null) pinyinSearchText.text = "";
        if (pinyinComposition != null) pinyinComposition.text = "";
    }

    public void SubmitSearch()
    {
        if (searchAdapter == null) return;
        QueueSearch(searchAdapter.Keyword, searchAdapter.CurrentUrl);
    }

    public void SubmitInternalSearch(string value)
    {
        QueueSearch(value, VRCUrl.Empty);
    }

    public void RetrySongSearch()
    {
        if (songProgressView == viewVersion && songProgressError != "")
            QueueSearch(queuedKeyword, queuedDirectUrl);
    }

    private void QueueSearch(string value, VRCUrl directUrl)
    {
        EnsureState();
        if (CloseHotSongs()) Render();
        string provider = SelectedSearchProvider();
        string keyword = value.Trim();
        if (provider == "netease" && lobbyFunctions != null && (keyword.Contains("music.163.com") || keyword.StartsWith("album:") || keyword.StartsWith("playlist:") || keyword.StartsWith("song:")))
        { lobbyFunctions.OpenCollectionInput(keyword, directUrl); return; }
        if (keyword == "")
        {
            if (searchProvider == 1) Status("请输入网易云歌曲或歌手关键词");
            else LoadDefaultSongs();
            return;
        }
        if ((queued || pending && !pendingResultApplied) && !queuedDefault &&
            queuedKeyword == keyword && queuedProvider == provider)
        { return; }
        if (keyword.Length > 160) { Status("关键词过长，请缩短后重试"); return; }
        for (int i = 0; i < keyword.Length; i++)
            if (keyword[i] < 32) { Status("关键词不能包含换行或控制字符"); return; }
        if (lobbyFunctions != null) lobbyFunctions.BeginSongSearch();
        favoritesView = false;
        requestedArtistId = currentArtistId = "";
        requestedGenre = currentGenre = -1;
        if (hotArtists != null) hotArtists.Highlight("");
        defaultView = queuedDefault = false;
        page = 0;
        viewVersion++;
        songProgressFramed = VRCUrl.IsNullOrEmpty(directUrl);
        songProgressView = sharedSongInput != null || internalKeyboard != null && (room888 == null || internalKeyboard.centerRoomSearchProgress || songProgressFramed)
            ? viewVersion : -1;
        if (sharedSongInput == null && room888 == null && internalKeyboard != null && internalKeyboard.overlay.activeSelf)
            internalKeyboard.Close();
        songConfirmedSegments = songTotalSegments = 0;
        songWaitingForResult = false;
        songProgressError = "";
        queuedKeyword = keyword;
        queuedProvider = provider;
        queuedDirectUrl = directUrl;
        queued = true;
        results = new DataList();
        total = 0;
        query = "";
        Render();
        if (lobbyFunctions != null) lobbyFunctions.ui.SearchResults();
        if (pending) keywordTransport.CancelSearch();
        ScheduleDispatch();
    }

    public void SelectArtistSnapshot(DataDictionary catalog)
    { ApplyLocalCatalog(catalog, -1, Text(catalog, "artistId")); }

    private void ApplyLocalCatalog(DataDictionary catalog, int genre, string artistId)
    {
        EnsureState();
        CloseHotSongs();
        favoritesView = false;
        requestedGenre = genre;
        defaultView = false;
        queuedDefault = false;
        viewVersion++;
        requestedArtistId = artistId;
        queued = false;
        searchAdapter.ResetInput();
        // Cancel the previous query before applying this already validated snapshot.
        if (pending) keywordTransport.CancelSearch();
        pending = false;
        pendingProvider = "kugou";
        ApplySearchBody(catalog);
    }

    private void SelectGenre(int index)
    {
        EnsureState();
        bool closedHotSongs = CloseHotSongs();
        if (!closedHotSongs && !favoritesView && requestedGenre == index)
        { ShowDefaultSongs(SelectedSearchProvider(), true); return; }
        var shared = SharedChartLibrary();
        var catalog = shared == null ? null : shared.GetGenreCatalog(genreCodes[index]);
        if (catalog == null) catalog = GetGenreCatalog(genreCodes[index]);
        if (catalog != null) { ApplyLocalCatalog(catalog, index, ""); return; }
        if (genreUrls == null || index >= genreUrls.Length || genreUrls[index] == null)
        { if (closedHotSongs) Render(); Status("曲风分类尚未连接"); return; }
        favoritesView = false;
        defaultView = false;
        queuedDefault = true;
        queuedProvider = "kugou";
        requestedArtistId = "";
        requestedGenre = index;
        viewVersion++;
        queuedKeyword = genreNames[index] + "精选";
        queuedDirectUrl = genreUrls[index];
        queued = true;
        searchAdapter.ResetInput();
        if (pending) keywordTransport.CancelSearch();
        Render();
        if (hotArtists != null) hotArtists.Highlight("");
        ScheduleDispatch();
    }

    public void Genre0() { SelectGenre(0); }
    public void Genre1() { SelectGenre(1); }
    public void Genre2() { SelectGenre(2); }
    public void Genre3() { SelectGenre(3); }
    public void Genre4() { SelectGenre(4); }
    public void Genre5() { SelectGenre(5); }

    private void RestoreSelection()
    {
        requestedGenre = currentGenre;
        requestedArtistId = currentArtistId;
        if (hotArtists != null) hotArtists.Highlight(currentArtistId);
        Render();
    }

    private void ScheduleDispatch()
    {
        if (!queued || pending || dispatchScheduled) return;
        dispatchScheduled = true;
        SendCustomEventDelayedSeconds(nameof(DispatchSearch), 0.05f);
    }

    public void DispatchSearch()
    {
        dispatchScheduled = false;
        if (!gameObject.activeInHierarchy || !queued || pending) return;
        queued = false;
        pending = true;
        pendingResultApplied = false;
        pendingVersion = viewVersion;
        pendingProvider = queuedProvider;
        keywordTransport.SearchNetease = pendingProvider == "netease";
        keywordTransport.Keyword = queuedKeyword;
        keywordTransport.DirectUrl = queuedDirectUrl;
        keywordTransport.UseDirect = queuedDefault ||
            (!VRCUrl.IsNullOrEmpty(queuedDirectUrl) && !queuedKeyword.Contains("#") && !queuedKeyword.Contains("%"));
        keywordTransport.BeginSearch();
    }

    public void TransportSucceeded()
    {
        bool useResult = pending && pendingVersion == viewVersion && !favoritesView;
        pending = false;
        if (useResult && !pendingResultApplied) ApplySearchResponse(keywordTransport.Response);
        ScheduleDispatch();
    }

    public void UpdateSongSearchProgress(int confirmed, int total, bool waitingForResult)
    {
        if (!pending || pendingResultApplied || pendingVersion != viewVersion || pendingVersion != songProgressView) return;
        songConfirmedSegments = confirmed;
        songTotalSegments = total;
        songWaitingForResult = waitingForResult;
        RefreshSongSearchProgress();
    }

    public void ClearSongSearchProgressError()
    {
        if (songProgressError == "") return;
        songProgressError = "";
        Render();
    }

    private void RefreshSongSearchProgress()
    {
        if (internalKeyboard == null && sharedSongInput == null) return;
        bool show = songProgressView == viewVersion && !defaultView && !favoritesView && !hotSongsView && !recommendView;
        bool active = show && (queued || pending && pendingVersion == viewVersion && !pendingResultApplied);
        if(sharedSongInput!=null)sharedSongInput.ShowSongSearchProgress(active,songProgressFramed,songConfirmedSegments,songTotalSegments,
            songWaitingForResult,show?songProgressError:"");
        else internalKeyboard.ShowSongSearchProgress(active, songProgressFramed, songConfirmedSegments, songTotalSegments,
            songWaitingForResult, show ? songProgressError : "");
    }

    private void RejectSearchResult(string message)
    {
        if (songProgressView == viewVersion)
            songProgressError = string.IsNullOrEmpty(message) ? "搜索失败，请重试" : message;
        RestoreSelection();
        Status(message);
    }

    public void TransportResultReady()
    {
        if (!pending || pendingResultApplied || pendingVersion != viewVersion || favoritesView) return;
        pendingResultApplied = true;
        ApplySearchResponse(keywordTransport.Response);
    }

    private bool inputEditHintActive;
    public void InputEditHint() { inputEditHintActive=true;Status("已恢复关键词输入，可继续编辑"); }
    public void InputLengthHint() { inputEditHintActive=true;Status("输入内容超过长度限制"); }
    public void ClearInputEditHint() { if(!inputEditHintActive)return;inputEditHintActive=false;Status(""); }

    public void TransportProgress(string message)
    {
        if (panel != null && pending && !pendingResultApplied && pendingVersion == viewVersion && !favoritesView && !hotSongsView && !recommendView)
        {
            if (room888 != null) room888.SetCatalogSummary(0, message);
            else panel.emptyLabel.text = UiMessageFor(panel.emptyLabel, message);
        }
    }

    public void TransportFailed()
    {
        bool useResult = pending && pendingVersion == viewVersion && !favoritesView;
        pending = false;
        if (useResult) RejectSearchResult(keywordTransport.Error);
        ScheduleDispatch();
    }

    public void TransportCancelled()
    {
        if (pending)
        {
            pending = false;
            Render();
        }
        ScheduleDispatch();
    }

    private void ApplySearchResponse(string json)
    {
        DataToken root;
        if (!VRCJson.TryDeserializeFromJson(json, out root) || root.TokenType != TokenType.DataDictionary)
        { RejectSearchResult("搜索响应格式无效"); return; }
        ApplySearchBody(root.DataDictionary);
    }

    private void ApplySearchBody(DataDictionary body)
    {
        DataToken ok, rows, count, version;
        if (body.TryGetValue("ok", TokenType.Boolean, out ok) && !ok.Boolean)
        {
            RejectSearchResult(defaultView && pendingProvider == "netease" ? "网易云热歌榜暂未就绪，请稍后点击重置" : SearchFailureMessage(body));
            return;
        }
        string provider = Text(body, "provider");
        if ((pendingProvider == "netease" && provider != "netease") || (provider != "" && provider != pendingProvider))
        { RejectSearchResult("搜索来源响应不匹配，请重新搜索"); return; }
        if (requestedGenre >= 0 && Text(body, "genreCode") != genreCodes[requestedGenre])
        { RejectSearchResult("曲风分类响应不匹配，请重新选择"); return; }
        if (requestedArtistId != "" && Text(body, "artistId") != requestedArtistId)
        {
            RejectSearchResult("歌手歌曲数据不匹配，请稍后重试");
            return;
        }
        if (!body.TryGetValue("schema", TokenType.Double, out version) || version.Double != 1 ||
            !body.TryGetValue("ok", TokenType.Boolean, out ok) || !ok.Boolean ||
            !body.TryGetValue("songs", TokenType.DataList, out rows) ||
            !body.TryGetValue("total", TokenType.Double, out count))
        { RejectSearchResult("搜索服务返回异常，请重试"); return; }
        bool hotChart = defaultView && pendingProvider == "netease";
        DataList clean = hotChart ? ReadDefaultCatalog(body, true) : CleanSongRows(rows.DataList, pendingProvider);
        if (clean == null)
        { RejectSearchResult("歌曲来源与搜索平台不匹配，请重新搜索"); return; }
        results = clean;
        currentProvider = pendingProvider;
        currentGenre = requestedGenre;
        if (currentGenre >= 0) genreCatalogs.SetValue(genreCodes[currentGenre], body);
        currentArtistId = Text(body, "artistId");
        if (hotArtists != null) hotArtists.Highlight(hotSongsView ? "" : currentArtistId);
        if (hotChart) neteaseHotSongs = clean;
        else if (defaultView) top500Songs = clean;
        total = Mathf.Max(results.Count, (int)count.Double);
        query = Text(body, "query");
        page = 0;
        Render();
        if (room888 != null && defaultView && results.Count > 0) return;
        Status(hotChart ? ChartName(currentProvider) : results.Count == 0 ? "没有找到歌曲，试试其他关键词" :
            (currentProvider == "netease" ? "网易云曲库 · " : "酷狗曲库 · ") + query + " · 已载入 " + results.Count + " / " + total + " 首");
    }

    private DataList CleanSongRows(DataList rows, string provider)
    {
        DataList clean = new DataList();
        DataDictionary seen = new DataDictionary();
        for (int i = 0; i < rows.Count; i++)
        {
            DataToken row = rows[i];
            if (!ValidSong(row)) continue;
            string id = Text(row.DataDictionary, "id");
            if (IsNeteaseId(id) != (provider == "netease")) return null;
            if (seen.ContainsKey(id)) continue;
            seen.SetValue(id, true);
            clean.Add(row);
        }
        return clean;
    }

    public void ResetSearch()
    {
        EnsureState();
        bool closedExtra = CloseHotSongs() | CloseRecommendView();
        if (closedExtra)
        {
            Render();
            if (lobbyFunctions != null && lobbyFunctions.ui != null) lobbyFunctions.ui.SearchResults();
        }
        if (searchField != null) searchField.text = "";
        searchAdapter.ResetInput();
        if (sharedSongInput != null) sharedSongInput.ResetSongKeyboard();
        else if (internalKeyboard != null) internalKeyboard.ResetSongPinyin();
        ShowDefaultSongs(SelectedSearchProvider(), true);
    }

    public void ReturnToTop500()
    {
        if (searchProvider == 0) ResetSearch();
        else SelectSearchSource(0);
    }

    public bool IsFavoritesView() { return favoritesView && !hotSongsView && !recommendView; }
    public bool IsHotSongsView() { return hotSongsView; }
    public bool IsRecommendView() { return recommendView; }
    public bool CanNavigateContentBack() { return initialized&&(hotSongsView||recommendView||(lobbyFunctions!=null&&lobbyFunctions.ShowingSleepAll())||!favoritesView&&!defaultView); }
    public bool NeteaseChartHome() { return searchProvider == 1 && defaultView && !favoritesView && !hotSongsView && !recommendView; }
    public void BeginNeteaseContent(string title)
    {
        EnsureState(); CancelInputSearch();
        CloseRecommendView();
        if (sharedSongInput != null) sharedSongInput.DismissInternalKeyboard();
        defaultView = favoritesView = queuedDefault = false;
        currentProvider = pendingProvider = "netease";
        requestedGenre = currentGenre = -1; requestedArtistId = currentArtistId = "";
        results = new DataList(); total = page = 0; query = title;
        Render(); lobbyFunctions.ui.SearchResults();
    }
    public void NavigateContentBack()
    {
        if (!CanNavigateContentBack()) return;
        if (sharedSongInput != null) sharedSongInput.DismissInternalKeyboard();
        if (lobbyFunctions != null && lobbyFunctions.ShowingSleepAll())
        {
            lobbyFunctions.CloseSleepAll();
            if (lobbyFunctions.ui != null) lobbyFunctions.ui.SearchResults();
            return;
        }
        if (CloseHotSongs() | CloseRecommendView())
        {
            Render();
            if (lobbyFunctions != null) lobbyFunctions.ui.SearchResults();
            return;
        }
        CancelInputSearch();
        ShowDefaultSongs(SelectedSearchProvider(), true);
    }
    public string NavigationPageTitle() { return recommendView?"推荐":hotSongsView?"拾光热播榜":query==""?queuedKeyword:query; }
    public void ResetCurrentPage()
    {
        if(!favoritesView||hotSongsView||recommendView){ResetSearch();return;}
        CancelInputSearch();page=0;Render();Status("");
    }

    public void ToggleFavorites()
    {
        EnsureState();
        if (lobbyFunctions != null && favoritesView && !hotSongsView && !recommendView) { Render(); return; }
        bool closedHotSongs = CloseHotSongs() | CloseRecommendView();
        viewVersion++;
        queued = false;
        favoritesView = closedHotSongs || !favoritesView;
        requestedGenre = currentGenre;
        requestedArtistId = currentArtistId;
        if (hotArtists != null) hotArtists.Highlight(favoritesView ? "" : currentArtistId);
        if (pending) keywordTransport.CancelSearch();
        page = 0;
        Render();
        if (favoritesView)
        {
            if (HasFavoriteRestoreError()) Status("部分收藏存档无法读取，已保留原数据");
            else if (FavoritesReady()) Status("我的收藏 · " + displayed.Count + " 首");
        }
        else if (defaultView && results.Count == 0) ShowDefaultSongs(currentProvider, true);
        else Status(defaultView ? ChartName(currentProvider) : "已返回 · " + query);
    }

    public void ToggleHotSongs()
    {
        var loader = HotSongsLoader();
        if (loader == null) return;
        EnsureState();
        CloseRecommendView();
        if (!CloseHotSongs())
        {
            hotSongsView = true;
            hotSongsPage = 0;
            RefreshSourceButtons();
            if (hotArtists != null) hotArtists.Highlight("");
            loader.RequestIfExpired();
        }
        Render();
        if (lobbyFunctions != null && lobbyFunctions.ui != null) lobbyFunctions.ui.SearchResults();
    }

    private bool CloseHotSongs()
    {
        if (!hotSongsView) return false;
        hotSongsView = false;
        if (hotSongs != null && HotSongsLoader() == hotSongs) hotSongs.CancelQueued();
        RefreshSourceButtons();
        if (hotArtists != null) hotArtists.Highlight(favoritesView ? "" : currentArtistId);
        return true;
    }

    public void ToggleRecommendations()
    {
        if (recommendClient == null) return;
        EnsureState();
        if (sharedSongInput != null) sharedSongInput.DismissInternalKeyboard();
        CloseHotSongs();
        favoritesView = false;
        if (!CloseRecommendView())
        {
            CancelInputSearch();
            recommendView = true;
            recommendPage = 0;
            RefreshSourceButtons();
            if (hotArtists != null) hotArtists.Highlight("");
            recommendClient.EnsureLoaded(false);
        }
        Render();
        if (lobbyFunctions != null && lobbyFunctions.ui != null) lobbyFunctions.ui.SearchResults();
    }

    private bool CloseRecommendView()
    {
        if (!recommendView) return false;
        recommendView = false;
        if (recommendClient != null) recommendClient.CancelPending();
        RefreshSourceButtons();
        if (hotArtists != null) hotArtists.Highlight(favoritesView ? "" : currentArtistId);
        return true;
    }

    public void RecommendPersonal()
    {
        if (recommendClient == null) return;
        EnsureState();
        if (!recommendView)
        {
            CloseHotSongs();
            favoritesView = false;
            CancelInputSearch();
            recommendView = true;
            RefreshSourceButtons();
        }
        recommendPage = 0;
        recommendClient.SetMode(EmoKtvRecommendClient.ModePersonal);
        Render();
        if (lobbyFunctions != null && lobbyFunctions.ui != null) lobbyFunctions.ui.SearchResults();
    }

    public void RecommendRoom()
    {
        if (recommendClient == null) return;
        EnsureState();
        if (!recommendView)
        {
            CloseHotSongs();
            favoritesView = false;
            CancelInputSearch();
            recommendView = true;
            RefreshSourceButtons();
        }
        recommendPage = 0;
        recommendClient.SetMode(EmoKtvRecommendClient.ModeRoom);
        Render();
        if (lobbyFunctions != null && lobbyFunctions.ui != null) lobbyFunctions.ui.SearchResults();
    }

    public void RefreshRecommendations()
    {
        if (recommendClient == null || !recommendView) return;
        EnsureState();
        recommendPage = 0;
        recommendClient.RefreshCurrent();
        Render();
    }

    public void RefreshRecommendationsView()
    {
        if (recommendView) Render();
    }

    public void RefreshHotSongs() { if (hotSongsView) Render(); }
    public void RefreshLanguage() { if (initialized) Render(); }

    private int VisiblePage() { return recommendView ? recommendPage : hotSongsView ? hotSongsPage : page; }

    public void PreviousPage()
    {
        if (VisiblePage() == 0) return;
        if (recommendView) recommendPage--;
        else if (hotSongsView) hotSongsPage--;
        else page--;
        Render();
    }

    public void NextPage()
    {
        if ((VisiblePage() + 1) * panel.songRows.Length >= displayed.Count) return;
        if (recommendView) recommendPage++;
        else if (hotSongsView) hotSongsPage++;
        else page++;
        Render();
    }

    private string Text(DataDictionary value, string key)
    {
        DataToken token;
        return value.TryGetValue(key, TokenType.String, out token) ? token.String : "";
    }

    public bool ValidSong(DataToken token)
    {
        if (token.TokenType != TokenType.DataDictionary) return false;
        DataDictionary song = token.DataDictionary;
        string id = Text(song, "id");
        return IsSongId(id) &&
            Text(song, "title").Length > 0 && Text(song, "singer").Length > 0;
    }

    private void Render()
    {
        if (panel == null) return;
        RefreshSongSearchProgress();
        var loader = hotSongsView ? HotSongsLoader() : null;
        DataList hotRows = loader == null ? null : loader.Songs;
        if (hotSongsView)
        {
            observedHotSongs = hotRows;
            observedHotLoading = loader != null && loader.IsLoading;
            observedHotFailure = loader != null && loader.Failed;
        }
        bool legacyHotRows = hotRows != null && hotRows.Count > 0 && !hotRows[0].DataDictionary.ContainsKey("heat");
        DataList recommendRows = recommendView && recommendClient != null ? recommendClient.FilteredSongs() : null;
        displayed = recommendView ? (recommendRows == null ? new DataList() : recommendRows)
            : hotSongsView ? (hotRows == null ? new DataList() : hotRows)
            : favoritesView ? FavoriteRows() : results;
        int rows = panel.songRows.Length;
        int pages = Mathf.Max(1, (displayed.Count + rows - 1) / rows);
        int currentPage = Mathf.Clamp(VisiblePage(), 0, pages - 1);
        if (recommendView) recommendPage = currentPage;
        else if (hotSongsView) hotSongsPage = currentPage;
        else page = currentPage;
        string source = currentProvider == "netease" ? "网易云 · " : "酷狗 · ";
        string chart = ChartName(currentProvider);
        if (songHeading != null) songHeading.text = UiMessageFor(songHeading, recommendView ? "推荐" : hotSongsView ? "拾光热播榜" : "歌曲列表");
        string summary = recommendView ? displayed.Count + " 首"
            : hotSongsView ? (legacyHotRows ? "全服累计 · TOP 100" : "近 24 小时 · TOP 100") : favoritesView ? "收藏 " + displayed.Count + " 首" :
            (defaultView ? source + chart + " · " + displayed.Count + " 首" :
                source +
                (total > displayed.Count ? "载入 " + displayed.Count + " / " + total : "共 " + displayed.Count + " 首"));
        panel.songPageLabel.text = UiMessageFor(panel.songPageLabel, (currentPage + 1) + " / " + pages);
        bool recLoading = recommendView && recommendClient != null && recommendClient.IsLoading;
        bool recFailed = recommendView && recommendClient != null && recommendClient.Failed;
        bool loading = recommendView ? recLoading
            : hotSongsView ? hotRows == null && observedHotLoading :
            favoritesView ? displayed.Count == 0 && !FavoritesReady() :
            queued || pending && !pendingResultApplied && pendingVersion == viewVersion ||
            defaultView && startupCatalogActive && displayed.Count == 0;
        if (room888 != null)
        {
            bool showPages = pages > 1;
            panel.songPrevious.gameObject.SetActive(showPages);
            panel.songPageLabel.gameObject.SetActive(showPages);
            panel.songNext.gameObject.SetActive(showPages);
        }
        panel.songPrevious.interactable = !loading && currentPage > 0;
        panel.songNext.interactable = !loading && currentPage + 1 < pages;
        bool showHint = loading || displayed.Count == 0;
        string recLoadText = recommendClient != null && recommendClient.ProgressTotal > 0
            ? "加载中 " + recommendClient.ProgressConfirmed + "/" + recommendClient.ProgressTotal
            : "加载中…";
        string hint = !showHint ? "" : recommendView
            ? loading ? recLoadText : recFailed ? (recommendClient != null && recommendClient.ErrorMessage != "" ? recommendClient.ErrorMessage : "加载失败") : "暂无推荐"
            : hotSongsView
            ? loading ? "正在加载拾光热播榜…" : observedHotFailure ? "热播榜加载失败，请重新打开" : "暂时没有有效播放记录"
            : loading
            ? favoritesView ? "正在恢复收藏…" : defaultView ? "正在加载 " + chart + "…" :
                requestedGenre >= 0 ? "加载中…" : "正在搜索歌曲…"
            : favoritesView ? "还没有收藏歌曲\n搜索后点击 ☆ 收藏" :
                defaultView ? "榜单加载失败\n点击重置重试" : "搜索歌曲或歌手\n输入后按回车";
        bool centeredProgress = sharedSongInput != null
            ? sharedSongInput.keyboardSongProgressRow != null && sharedSongInput.keyboardSongProgressRow.activeSelf
            : internalKeyboard != null && internalKeyboard.pinyinSongProgressRow != null && internalKeyboard.pinyinSongProgressRow.activeSelf;
        if (room888 == null) { if (panel.songCountLabel != null) panel.songCountLabel.text = UiMessageFor(panel.songCountLabel, summary); }
        else
        {
            bool centeredSearch = centeredProgress && internalKeyboard.centerRoomSearchProgress && loading;
            room888.SetCatalogSummary(0, centeredSearch ? "" : showHint ? hint.Replace("\n", " · ") : summary);
        }
        panel.emptyLabel.gameObject.SetActive(room888 == null && showHint && !centeredProgress);
        string view = (recommendView ? "rec|" + (recommendClient != null ? recommendClient.Mode : 0) : hotSongsView ? "hot" : favoritesView ? "saved" : currentProvider + "|" + currentGenre + "|" + currentArtistId + "|" + query)
            + "|" + currentPage;
        panel.Reveal(panel.emptyLabel.gameObject, panel.emptyLabel.gameObject.activeSelf ? view + (loading ? "|loading" : "|empty") : "", 0);
        if (panel.emptyLabel.gameObject.activeSelf)
        {
            var empty = (RectTransform)((Component)panel.emptyLabel).transform;
            var firstRow = (RectTransform)panel.songRows[0].transform;
            var pager = (RectTransform)panel.songPrevious.transform;
            empty.anchoredPosition = firstRow.anchoredPosition;
            float emptyHeight = Mathf.Max(0f, firstRow.anchoredPosition.y - pager.anchoredPosition.y - 12f);
            empty.sizeDelta = new Vector2(firstRow.rect.width, emptyHeight);
            panel.emptyLabel.text = UiMessageFor(panel.emptyLabel, hint);
        }
        bool favoritesSelected = favoritesView && !hotSongsView && !recommendView;
        if (panel.filterImages.Length > 6 && panel.filterImages[6] != null) panel.Paint(panel.filterImages[6], favoritesSelected ? panel.accent : panel.panelColor);
        if (panel.filterLabels.Length > 6 && panel.filterLabels[6] != null) panel.Paint(panel.filterLabels[6], favoritesSelected ? panel.accentInk : panel.dimColor);
        if (hotSongsButton != null && hotSongsButtonLabel != null)
        {
            panel.Paint(hotSongsButton, hotSongsView ? panel.accent : panel.panelColor);
            panel.Paint(hotSongsButtonLabel, hotSongsView ? panel.accentInk : panel.dimColor);
            hotSongsButtonLabel.text = UiMessageFor(hotSongsButtonLabel, "拾光热播榜");
        }
        if (recommendButton != null && recommendButtonLabel != null)
        {
            panel.Paint(recommendButton, recommendView ? panel.accent : panel.panelColor);
            panel.Paint(recommendButtonLabel, recommendView ? panel.accentInk : panel.dimColor);
            recommendButtonLabel.text = UiMessageFor(recommendButtonLabel, "推荐");
        }
        if (recommendModeImages != null && recommendModeLabels != null && recommendClient != null)
        {
            for (int i = 0; i < recommendModeImages.Length && i < recommendModeLabels.Length; i++)
            {
                bool activeMode = recommendClient.Mode == i;
                panel.Paint(recommendModeImages[i], activeMode ? sourceSelectionColor : Color.clear);
                panel.Paint(recommendModeLabels[i], activeMode ? sourceSelectedText : sourceIdleText);
            }
        }
        if (recommendRefreshButton != null) recommendRefreshButton.interactable = !recLoading;
        for (int i = 0; i < 6; i++)
        {
            bool selected = !hotSongsView && !recommendView && !favoritesView && requestedGenre == i;
            if (i < panel.filterImages.Length && panel.filterImages[i] != null)
                panel.Paint(panel.filterImages[i], selected ? panel.accent : panel.panelColor);
            if (i < panel.filterLabels.Length && panel.filterLabels[i] != null)
                panel.Paint(panel.filterLabels[i], selected ? panel.accentInk : panel.dimColor);
        }
        for (int row = 0; row < rows; row++)
        {
            int index = currentPage * rows + row;
            bool active = !loading && index < displayed.Count;
            panel.songRows[row].SetActive(active);
            if (!active) { panel.Reveal(panel.songRows[row], "", row); continue; }
            DataDictionary song = displayed[index].DataDictionary;
            string id = Text(song, "id");
            panel.Reveal(panel.songRows[row], view + "|" + id + "|" + Text(song, "title"), row);
            bool favorite = IsFavorite(id);
            if (sourceLabels != null && row < sourceLabels.Length) SetSourceBadge(sourceLabels[row], id);
            panel.songNumbers[row].text = UiMessageFor(panel.songNumbers[row], (index + 1).ToString("00"));
            RenderSongLabels(row, song);
            panel.favoriteLabels[row].text = UiMessageFor(panel.favoriteLabels[row], favorite ? "★" : "☆");
            panel.Paint(panel.favoriteLabels[row], favorite ? panel.accent : panel.dimColor);
            favoriteButtons[row].interactable = CanFavoriteSong(id, Text(song, "title"), Text(song, "singer"));
        }
        if (songQueue != null)
        {
            songQueue.RefreshFavoriteViews();
            if (sharedSongInput != null) sharedSongInput.RefreshFavoriteViews();
            else if (songQueue.biliBrowser != null) songQueue.biliBrowser.RefreshFavoriteViews();
        }
        if (room888 != null)
        {
            room888.RefreshQueueFavorites();
            if (room888.bili != null) room888.bili.RefreshFavoriteViews();
        }
    }

    private void RenderSongLabels(int row, DataDictionary song)
    {
        bool hasTrendLayout = trendRows != null && hotTotalLabels != null && row < trendRows.Length;
        bool showTrend = hotSongsView && hasTrendLayout && song.ContainsKey("heat");
        if (trendRows != null && row < trendRows.Length) trendRows[row].SetActive(showTrend);
        panel.songTitles[row].gameObject.SetActive(!showTrend);
        panel.songArtists[row].gameObject.SetActive(!showTrend);
        var titleLabel = showTrend ? trendTitleLabels[row] : panel.songTitles[row];
        string title = Text(song, "title");
        titleLabel.text = Text(song, "availabilityReason") == "METADATA_UNAVAILABLE"
            ? UiMessageFor(titleLabel, title) : UiContentFor(titleLabel, title);
        string artist = Text(song, "singer");
        if (showTrend)
        {
            var heat = trendHeatLabels[row];
            var move = trendMoveLabels[row];
            var singer = trendArtistLabels[row];
            int tier = (int)song["heatTier"].Double;
            heat.text = SongMetric("热度 {0}", (int)song["heat"].Double);
            heat.color = tier == 2 ? (Color)new Color32(255, 212, 112, 255) :
                tier == 1 ? (Color)new Color32(231, 184, 126, 255) : panel.dimColor;
            hotTotalLabels[row].text = SongMetric("累计 {0}", (int)song["count"].Double);
            singer.text = UiContentFor(singer, artist);
            DataToken change;
            int delta = song.TryGetValue("rankDelta", TokenType.Double, out change) ? (int)change.Double : 0;
            bool fresh = song["newEntry"].Boolean;
            move.text = UiMessageFor(move, fresh ? "新上榜" : delta > 0 ? "↑" + delta : delta < 0 ? "↓" + -delta : "—");
            move.color = fresh ? panel.accent : delta > 0 ? (Color)new Color32(255, 126, 144, 255) :
                delta < 0 ? (Color)new Color32(116, 222, 162, 255) : panel.dimColor;
            return;
        }
        if (hotSongsView) artist = SongMetric("{0} 次", (int)song["count"].Double) + "\n" + artist;
        panel.songArtists[row].text = UiContentFor(panel.songArtists[row], artist);
    }

    private string SongMetric(string label, int number)
    {
        string count = number.ToString();
        return localization == null ? string.Format(label, count) : localization.Format(label, count, "", "", "");
    }

    public override void OnPlayerRestored(VRCPlayerApi player)
    {
        if (room888 != null || !Utilities.IsValid(player) || !player.isLocal) return;
        EnsureState();
        string json = "";
        restoreError = false;
        neteaseRestoreError = false;
        if (!PlayerData.HasKey(player, FavoritesKey)) { favorites = new DataDictionary(); lastGoodJson = ""; }
        else if (!PlayerData.TryGetString(player, FavoritesKey, out json) || !LoadFavorites(json)) restoreError = true;
        else lastGoodJson = json;
        restored = true;
        json = "";
        if (!PlayerData.HasKey(player, NeteaseFavoritesKey)) { neteaseFavorites = new DataDictionary(); neteaseLastGoodJson = ""; }
        else if (!PlayerData.TryGetString(player, NeteaseFavoritesKey, out json) || !LoadFavoritesFor(json, true)) neteaseRestoreError = true;
        else neteaseLastGoodJson = json;
        neteaseRestored = true;
        json = "";
        biliRestoreError = false;
        if (!PlayerData.HasKey(player, BilibiliFavoritesKey)) { biliFavorites = new DataDictionary(); biliLastGoodJson = ""; }
        else if (!PlayerData.TryGetString(player, BilibiliFavoritesKey, out json) || !LoadFavoritesFrom(json, BilibiliFavoritesKey)) biliRestoreError = true;
        else biliLastGoodJson = json;
        biliRestored = true;
        kugouStorageDirty = neteaseStorageDirty = biliStorageDirty = false;
        favoriteWriteRejected = false;
        favoriteRevision++;
        Render();
        if (restoreError || neteaseRestoreError || biliRestoreError)
            Status("部分收藏存档无法读取，已保留原数据");
    }

    private bool LoadFavorites(string json) { return LoadFavoritesFor(json, false); }

    private bool LoadFavoritesFor(string json, bool native)
    {
        return LoadFavoritesFrom(json, native ? NeteaseFavoritesKey : FavoritesKey);
    }

    private bool LoadFavoritesFrom(string json, string key)
    {
        DataDictionary values = new DataDictionary();
        if (json != "")
        {
            DataToken root, schema, songs;
            if (!VRCJson.TryDeserializeFromJson(json, out root) || root.TokenType != TokenType.DataDictionary ||
                !root.DataDictionary.TryGetValue("schema", TokenType.Double, out schema) || schema.Double != 1 ||
                !root.DataDictionary.TryGetValue("songs", TokenType.DataDictionary, out songs)) return false;
            values = songs.DataDictionary;
            DataList keys = values.GetKeys();
            for (int i = 0; i < keys.Count; i++)
            {
                DataToken song = values[keys[i]];
                if (keys[i].TokenType != TokenType.String || song.TokenType != TokenType.DataDictionary) return false;
                string id = keys[i].String;
                DataDictionary entry = song.DataDictionary;
                if (Text(entry, "id") != id || FavoriteKeyFor(id) != key ||
                    Text(entry, "title").Length == 0 || (key != BilibiliFavoritesKey && Text(entry, "singer").Length == 0))
                    return false;
                values[keys[i]] = FavoriteIdentity(song.DataDictionary);
            }
        }
        if (key == BilibiliFavoritesKey) biliFavorites = values;
        else if (key == NeteaseFavoritesKey) neteaseFavorites = values;
        else favorites = values;
        return true;
    }

    private void ToggleFavorite(int row)
    {
        EnsureState();
        int index = VisiblePage() * panel.songRows.Length + row;
        if (index < 0 || index >= displayed.Count) return;
        SaveFavorite(displayed[index].DataDictionary);
    }

    private string FavoriteKeyFor(string id)
    {
        if (IsBilibiliVideoId(id)) return BilibiliFavoritesKey;
        if (IsNeteaseId(id)) return NeteaseFavoritesKey;
        return IsSongId(id) ? FavoritesKey : "";
    }

    public bool FavoritesReady()
    {
        if (room888 == null) return restored && neteaseRestored && biliRestored;
        var shared = SharedChartLibrary();
        return shared != null && shared.restored && shared.neteaseRestored && shared.biliRestored;
    }

    public bool HasFavoriteRestoreError()
    {
        if (room888 == null) return restoreError || neteaseRestoreError || biliRestoreError;
        var shared = SharedChartLibrary();
        return shared != null && (shared.restoreError || shared.neteaseRestoreError || shared.biliRestoreError);
    }

    private void RefreshSharedFavorites(EmoKtvLibrary shared)
    {
        if (shared == null || shownFavoriteRevision == shared.favoriteRevision) return;
        shownFavoriteRevision = shared.favoriteRevision;
        Render();
        if (shared.favoriteWriteRejected)
            Status("原生存档容量不足，本次修改未保存，已恢复之前的收藏");
    }

    public int SavedFavoritesRevision => favoriteRevision;
    public bool SavedFavoritesWriteRejected => favoriteWriteRejected;

    private DataDictionary FavoritesFor(string key)
    {
        return key == BilibiliFavoritesKey ? biliFavorites : key == NeteaseFavoritesKey ? neteaseFavorites : favorites;
    }

    public bool IsFavorite(string id)
    {
        if (room888 == null) return HasSavedFavorite(id);
        var shared = SharedChartLibrary();
        return shared != null && shared.HasSavedFavorite(id);
    }

    public bool HasSavedFavorite(string id)
    {
        EnsureState();
        string key = FavoriteKeyFor(id);
        return key != "" && FavoritesFor(key).ContainsKey(id);
    }

    public bool CanFavoriteSong(string id, string title, string singer)
    {
        if (room888 == null) return CanSaveFavorite(id, title, singer);
        var shared = SharedChartLibrary();
        return shared != null && shared.CanSaveFavorite(id, title, singer);
    }

    public bool CanSaveFavorite(string id, string title, string singer)
    {
        string key = FavoriteKeyFor(id);
        if (key == "" || title == null || title.Length == 0) return false;
        if (key == BilibiliFavoritesKey) return biliRestored && !biliRestoreError && !string.IsNullOrWhiteSpace(title);
        return singer != null && singer.Length > 0 &&
            (key == NeteaseFavoritesKey ? neteaseRestored && !neteaseRestoreError : restored && !restoreError);
    }

    public void ToggleSongFavorite(string id, string title, string singer)
    {
        EnsureState();
        DataDictionary song = new DataDictionary();
        song.SetValue("id", id); song.SetValue("title", title); song.SetValue("singer", singer);
        SaveFavorite(song);
    }

    private void SaveFavorite(DataDictionary song)
    {
        if (room888 == null) { Status(CommitFavorite(song)); return; }
        var shared = SharedChartLibrary();
        if (shared == null) { Status("收藏存档未连接"); return; }
        string message = shared.CommitFavorite(song);
        RefreshSharedFavorites(shared);
        Status(message);
    }

    // Only the lobby library owns PlayerData and the pending storage rollback.
    public string CommitFavorite(DataDictionary song)
    {
        if (room888 != null) return "收藏存档未连接";
        string id = Text(song, "id");
        string key = FavoriteKeyFor(id);
        if (key == "" || (key != BilibiliFavoritesKey && !ValidSong(song)))
            return "这首歌暂不支持收藏";
        if (!CanSaveFavorite(id, Text(song, "title"), Text(song, "singer")))
            return "该平台收藏尚未恢复完成或存档无法读取，原数据保留";
        DataDictionary changed = FavoritesFor(key).ShallowClone();
        bool removing = changed.ContainsKey(id);
        if (removing) changed.Remove(id);
        else changed.SetValue(id, FavoriteIdentity(song));
        DataDictionary envelope = new DataDictionary();
        envelope.SetValue("schema", 1);
        envelope.SetValue("songs", changed);
        DataToken json;
        if (!VRCJson.TrySerializeToJson(envelope, JsonExportType.Minify, out json))
            return "收藏保存失败，原收藏保留";
        PlayerData.SetString(key, json.String);
        if (key == BilibiliFavoritesKey) { biliFavorites = changed; biliStorageDirty = true; }
        else if (key == NeteaseFavoritesKey) { neteaseFavorites = changed; neteaseStorageDirty = true; }
        else { favorites = changed; kugouStorageDirty = true; }
        favoriteWriteRejected = false;
        favoriteRevision++;
        Render();
        if (!usageScheduled)
        {
            usageScheduled = true;
            SendCustomEventDelayedSeconds(nameof(CheckStorage), 0.5f);
        }
        return removing ? "已取消收藏" : "已加入收藏";
    }

    public void CheckStorage()
    {
        usageScheduled = false;
        Networking.RequestStorageUsageUpdate();
    }

    public override void OnPersistenceUsageUpdated()
    {
        if (!kugouStorageDirty && !neteaseStorageDirty && !biliStorageDirty) return;
        if (Networking.GetPlayerDataStorageUsage(Networking.LocalPlayer) > Networking.GetPlayerDataStorageLimit())
            RestoreLastGood();
        else
        {
            string json;
            if (kugouStorageDirty && PlayerData.TryGetString(Networking.LocalPlayer, FavoritesKey, out json))
            { lastGoodJson = json; kugouStorageDirty = false; }
            if (neteaseStorageDirty && PlayerData.TryGetString(Networking.LocalPlayer, NeteaseFavoritesKey, out json))
            { neteaseLastGoodJson = json; neteaseStorageDirty = false; }
            if (biliStorageDirty && PlayerData.TryGetString(Networking.LocalPlayer, BilibiliFavoritesKey, out json))
            { biliLastGoodJson = json; biliStorageDirty = false; }
        }
    }

    public override void OnPlayerDataStorageExceeded(VRCPlayerApi player)
    {
        if (Utilities.IsValid(player) && player.isLocal) RestoreLastGood();
    }

    private void RestoreLastGood()
    {
        if (!kugouStorageDirty && !neteaseStorageDirty && !biliStorageDirty) return;
        if (kugouStorageDirty && !restoreError)
        {
            LoadFavorites(lastGoodJson);
            PlayerData.SetString(FavoritesKey, lastGoodJson);
            kugouStorageDirty = false;
        }
        if (neteaseStorageDirty && !neteaseRestoreError)
        {
            LoadFavoritesFor(neteaseLastGoodJson, true);
            PlayerData.SetString(NeteaseFavoritesKey, neteaseLastGoodJson);
            neteaseStorageDirty = false;
        }
        if (biliStorageDirty && !biliRestoreError)
        {
            LoadFavoritesFrom(biliLastGoodJson, BilibiliFavoritesKey);
            PlayerData.SetString(BilibiliFavoritesKey, biliLastGoodJson);
            biliStorageDirty = false;
        }
        favoriteWriteRejected = true;
        favoriteRevision++;
        Render();
        Status("原生存档容量不足，本次修改未保存，已恢复之前的收藏");
    }

    private void Status(string message) { if (panel != null) panel.ShowStatusFrom(this, message); }
    private DataDictionary FavoriteIdentity(DataDictionary song)
    {
        DataDictionary saved = new DataDictionary();
        string id = Text(song, "id");
        string singer = Text(song, "singer");
        saved.SetValue("id", id); saved.SetValue("title", Text(song, "title"));
        saved.SetValue("singer", IsBilibiliVideoId(id) && string.IsNullOrWhiteSpace(singer) ? "B站视频" : singer);
        saved.SetValue("album", Text(song, "album"));
        return saved;
    }
    private void AddSong(int row)
    {
        EnsureState();
        int index = VisiblePage() * panel.songRows.Length + row;
        if (index < 0 || index >= displayed.Count) return;
        QueueSong(displayed[index].DataDictionary);
    }

    public void RandomSong()
    {
        EnsureState();
        if (top500Songs.Count == 0)
        { Status("TOP500 尚未加载，请稍候或点击重置重试"); return; }
        // Keep the complete chart available when browsing search results or favorites.
        QueueSong(top500Songs[Random.Range(0, top500Songs.Count)].DataDictionary);
    }

    private void QueueSong(DataDictionary song)
    {
        if (Text(song, "availability") == "DENY")
        { Status("歌曲暂不可用"); return; }
        DataToken slot;
        int hint = song.TryGetValue("playIndex", TokenType.Double, out slot) ? (int)slot.Double : 0;
        if (hint < 0 || hint > 65535) hint = 0;
        if (room888 != null)
        {
            room888.RequestSong(hint, Text(song, "id"), Text(song, "title"), Text(song, "singer"));
            return;
        }
        if (songQueue == null) { Status("点歌队列未连接"); return; }
        if (hint == 0 && songQueue.session != null && songQueue.session.urlPool != null)
            hint = songQueue.session.urlPool.HintFor(Text(song, "id"));
        songQueue.RequestSong(hint, Text(song, "id"), Text(song, "title"), Text(song, "singer"));
    }
    public void Add0() { AddSong(0); } public void Add1() { AddSong(1); }
    public void Add2() { AddSong(2); } public void Add3() { AddSong(3); }
    public void Add4() { AddSong(4); } public void Add5() { AddSong(5); }
    public void Add6() { AddSong(6); } public void Add7() { AddSong(7); }
    public void Add8() { AddSong(8); } public void Add9() { AddSong(9); }
    public void Favorite0() { ToggleFavorite(0); }
    public void Favorite1() { ToggleFavorite(1); }
    public void Favorite2() { ToggleFavorite(2); }
    public void Favorite3() { ToggleFavorite(3); }
    public void Favorite4() { ToggleFavorite(4); }
    public void Favorite5() { ToggleFavorite(5); }
    public void Favorite6() { ToggleFavorite(6); }
    public void Favorite7() { ToggleFavorite(7); }
    public void Favorite8() { ToggleFavorite(8); }
    public void Favorite9() { ToggleFavorite(9); }
}
