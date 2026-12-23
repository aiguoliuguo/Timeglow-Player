using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.SDK3.Data;
using VRC.SDK3.Image;
using VRC.SDK3.Persistence;
using VRC.SDK3.StringLoading;
using VRC.Udon.Common.Interfaces;
using Yamadev.YamaStream;

[DefaultExecutionOrder(60)]
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvLyricsScreen : UdonSharpBehaviour
{
    private const string BilingualPreferenceKey = "emo.ktv.lyrics.bilingual.v1";
    private const string ReadingPreferenceKey = "emo.ktv.lyrics.reading.v1";

    public EmoKtvLanguage localization;
    private string Ui(string key) { return localization==null?key:localization.Get(key); }
    private string UiMessageFor(Component target,string text) { return localization==null?text:localization.TrackMessage(target,text); }
    private string UiContentFor(Component target,string text) { return localization==null?text:localization.Content(target,text); }

    public EmoKtvVideoPlayer player;
    public EmoKtv888MediaPanel room888;
    public Camera roomLyricsCapture;
    public Material roomBacklightMaterial;
    private float nextRoomCapture;
    private bool roomBacklightActive;
    public EmoKtvQueue queue;
    public EmoKtvMusicVideo musicVideo;
    public EmoKtvDanmaku danmaku;
    public EmoKtvRequestCoordinator requests;
    public GameObject overlay, defaultCover;
    public GameObject standbyLogo;
    public RawImage cover;
    public Text songTitle, artist, status, formatLabel;
    public Text[] lyricLabels;
    [Header("Lyrics beside the controls")]
    public GameObject nearbyLyrics;
    public Text nearbyCurrent, nearbyNext, nearbyTitle;
    public EmoKtvLyricSweep mainSweep, nearbySweep;
    public EmoKtvDualLyrics dualLyrics;
    [Header("Local starfield lyrics")]
    public EmoKtvDualLyrics starLyrics;
    [Header("Local head-following lyrics")]
    public EmoKtvDualLyrics hudLyrics;
    public EmoKtvAppleLyricsView appleLyricsView;
    [Header("Local lyric language switches")]
    public EmoKtvLyricSwitch translationControl, readingControl;
    private bool translationRequested, readingRequested, hasTranslation, hasReading;
    private bool lyricPreferencesRestored, translationChangedBeforeRestore, readingChangedBeforeRestore;
    private DataList originalLines, translatedLines, readingLines;
    private int hudStreamRevision = -1;
    private float sweepPosition;
    private bool sweepActive;
    public Image autoBackground, lyricsBackground;
    public Image themeBackground, themeGlow, coverFrame, themeDivider;
    public Text brandLabel, placeholderLabel;
    public Color selectedColor = new Color(.35f, .27f, .43f, 1f);
    public Color normalColor = new Color(.19f, .17f, .20f, 1f);
    public string playPrefix;
    [Header("Lyrics animation")]
    public bool animateLyrics = true;
    [Range(.05f, .6f)] public float lineTransitionDuration = .24f;
    [Range(0f, 40f)] public float lineTransitionDistance = 18f;
    [HideInInspector] public VRCUrl[] metadataUrls, coverUrls;
    public EmoKtvUrlPoolClient urlPool;
    public EmoKtvLyricsReply replyTemplate;
    private EmoKtvLyricsReply metadataReceiver, coverReceiver;
    private IVRCImageDownload pendingImage;
    private int metadataToken, coverToken;
    private string observedBinding = "", imageRequestBinding = "";
    private bool lyricsOnly, initialized, registered, metadataPending, imagePending;
    private bool wantMetadata, wantCover, audioMode;
    private int slot, generation, metadataGeneration, imageGeneration, attempts;
    private string observedUrl = "";
    private float nextRefresh, nextRequest;
    private DataList lines;
    private VRCImageDownloader imageDownloader;
    private IVRCImageDownload loadedImage;
    private int lastLine = -2, lastPrefix = -2;
    private int lastWordEnd = -2, lastBlendStep = -2;
    private float lastLyricsTime = -1f, lineTransitionStart = -1f;
    private RectTransform activeLineRect;
    private Vector2 activeLineOrigin;
    private Color highlightColor = new Color(.843f, .710f, .961f);
    private Color lyricRestColor = new Color(.52f, .48f, .56f);
    private Color lyricUpcomingColor = new Color(.65f, .60f, .70f);
    private Color lyricLineColor = new Color(.76f, .70f, .82f);
    private Color currentTheme = new Color(.65f, .43f, .82f);
    private Color themeFrom, themeTarget;
    private float themeStarted;
    private bool themeAnimating;
    private string highlightHex = "D7B5F5";
    private float[] hueWeights = new float[12];
    private Color[] hueColors = new Color[12];
    private bool metadataQueued, imageQueued, observed, retryingDanmaku;
    private string metadataRequestUrl = "", imageRequestUrl = "", lastMetadata = "";
    private float metadataSentAt, imageSentAt;
    private string[] metadataCacheUrls = new string[4], metadataCacheJson = new string[4];
    private float[] metadataCacheTimes = new float[4];
    private string[] imageCacheUrls = new string[4];
    private IVRCImageDownload[] imageCache = new IVRCImageDownload[4];
    private int metadataCacheNext, imageCacheNext;
    private int coverAttempts;
    private float nextCoverRequest;

    private VRCUrl MetadataUrl(int value)
    { return room888 != null ? room888.catalog.Metadata(value) : urlPool != null ? urlPool.catalog.Metadata(value) : metadataUrls[value]; }
    private VRCUrl CoverUrl(int value)
    { return room888 != null ? room888.catalog.Cover(value) : urlPool != null ? urlPool.catalog.Cover(value) : coverUrls[value]; }
    private bool ValidSlot(int value)
    { return room888 != null ? room888.catalog.ValidSlot(value) : urlPool != null ? urlPool.catalog.ValidSlot(value) : metadataUrls != null && value > 0 && value < metadataUrls.Length; }
    private string ContentKey()
    { return room888 != null ? room888.CurrentLyricsKey() : urlPool != null ? urlPool.CurrentKey() : observedUrl; }
    private bool Authorized()
    {
        if (room888 != null)
            return room888.InRoom() && observedUrl != "" && observedUrl == room888.CurrentAudioAddress() && observedBinding == ContentKey();
        return (player == null || !player.HallMediaSuspended) &&
            (urlPool == null || (urlPool.session != null && urlPool.HasLease(urlPool.session.Current)));
    }

    public void HallMediaZoneChanged()
    {
        nextRefresh = 0f;
        if (player == null || !player.HallMediaSuspended) return;
        CancelReceivers();
        if (requests != null) { requests.CancelString(this); requests.CancelImage(this); }
        metadataQueued = imageQueued = wantMetadata = wantCover = observed = retryingDanmaku = false;
        generation++;
        slot = 0;
        lastMetadata = "";
        lines = null;
        if (danmaku != null) danmaku.ClearSource();
        ReleaseCover();
        ClearLyrics();
    }

    private EmoKtvLyricsReply NewReply(int token)
    {
        if (replyTemplate == null) return null;
        GameObject go = VRCInstantiate(replyTemplate.gameObject);
        go.transform.SetParent(transform, false);
        go.SetActive(true);
        var value = go.GetComponent<EmoKtvLyricsReply>();
        value.owner = this; value.bindingKey = ContentKey(); value.token = token;
        return value;
    }

    private void CancelReceivers()
    {
        metadataPending = imagePending = false; metadataToken++; coverToken++;
        if (metadataReceiver != null) metadataReceiver.Retire();
        if (coverReceiver != null) coverReceiver.Retire();
        metadataReceiver = coverReceiver = null;
        if (pendingImage != null) pendingImage.Dispose();
        pendingImage = null;
    }

    public void ReceiveMetadata(IVRCStringDownload result, int token, string key, bool success)
    {
        if (token != metadataToken || key != ContentKey() || !Authorized()) return;
        metadataReceiver = null;
        if (success) OnStringLoadSuccess(result); else OnStringLoadError(result);
    }

    public void ReceiveCover(IVRCImageDownload result, int token, string key, bool success)
    {
        if (token != coverToken || key != ContentKey() || !Authorized()) { result.Dispose(); return; }
        coverReceiver = null; pendingImage = null;
        if (success) OnImageLoadSuccess(result); else OnImageLoadError(result);
    }

    private void Start()
    {
        initialized = true;
        if (queue == null && room888 == null)
        {
            GameObject queueObject = GameObject.Find("拾光KTV_Panel/OnlineQueue");
            if (queueObject != null) queue = queueObject.GetComponent<EmoKtvQueue>();
        }
        imageDownloader = new VRCImageDownloader();
        ConfigurePresentation();
        Connect();
        Observe(true);
    }

    public void ConfigurePresentation()
    {
        if (appleLyricsView == null || appleLyricsView.viewport == null || status == null) return;
        // Loading and empty states occupy the same focus area as the rolling lyrics.
        RectTransform rect = status.rectTransform;
        rect.SetParent(appleLyricsView.viewport, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = new Vector2(0f, appleLyricsView.focusTop);
        rect.sizeDelta = new Vector2(appleLyricsView.viewport.rect.width, 160f);
        rect.localScale = Vector3.one;
        rect.localRotation = Quaternion.identity;
        if (appleLyricsView.labels != null && appleLyricsView.labels.Length > 0 && appleLyricsView.labels[0] != null)
        {
            status.font = appleLyricsView.labels[0].font;
            status.fontStyle = appleLyricsView.labels[0].fontStyle;
        }
        status.fontSize = 32;
        status.resizeTextForBestFit = false;
        status.alignment = TextAnchor.UpperLeft;
        status.horizontalOverflow = HorizontalWrapMode.Wrap;
        status.verticalOverflow = VerticalWrapMode.Truncate;
        status.supportRichText = false;
        status.raycastTarget = false;
        status.color = new Color(1f, 1f, 1f, .5f);
    }

    private void ShowLyricState(string message)
    {
        if (status == null) return;
        status.text = UiMessageFor(status, message);
        status.gameObject.SetActive(message != "");
    }

    private void BeginSongPresentation(string address)
    {
        string title = room888 != null && address != "" ? room888.player.Track.GetTitle() : queue == null ? "" : queue.CurrentSongTitle();
        string singer = queue == null ? "" : queue.CurrentSongArtist();
        bool hasSong = title != "" || (player != null && player.session != null && player.session.HasCurrent);
        if (songTitle != null) songTitle.text = title != "" ? UiContentFor(songTitle, title) : address == "" ? UiMessageFor(songTitle, "拾光 KTV") : UiMessageFor(songTitle, "当前媒体");
        if (artist != null) artist.text = UiContentFor(artist, singer);
        if (formatLabel != null) formatLabel.text = UiMessageFor(formatLabel, "音乐与歌词");
        ShowLyricState(slot > 0 || (address == "" && hasSong) ? "歌词加载中…" :
            address == "" ? "点一首歌，慢慢听" : "暂无匹配歌词");
    }

    private void Connect()
    {
        if (registered || player == null) return;
        player.RegisterCallbackReceiver(this);
        registered = true;
    }

    private void OnEnable()
    {
        if (!initialized) return;
        Connect(); Observe(true);
        if (slot > 0)
        {
            if (lastMetadata == "") wantMetadata = true;
            if (loadedImage == null) wantCover = true;
        }
    }
    private void OnDisable()
    {
        StopRoomBacklight();
        CancelReceivers();
        if (requests != null) { requests.CancelString(this); requests.CancelImage(this); }
        metadataQueued = imageQueued = false;
        if (registered && player != null) player.UnregisterCallbackReceiver(this);
        registered = false;
        generation++;
        ResetLineTransition();
        ReleaseCover();
    }
    private void OnDestroy()
    {
        CancelReceivers();
        ReleaseCover();
        for (int i = 0; i < imageCache.Length; i++) if (imageCache[i] != null) imageCache[i].Dispose();
        if (imageDownloader != null) imageDownloader.Dispose();
    }

    public void SelectAuto() { lyricsOnly = false; RefreshVisibility(); }
    public void SelectLyrics() { lyricsOnly = true; RefreshVisibility(); }
    public bool IsLyricsOnly() { return lyricsOnly; }

    private void Update()
    {
        if (player != null && player.HallMediaSuspended) return;
        // Network bookkeeping stays throttled; visual transitions follow every frame.
        if (Time.realtimeSinceStartup >= nextRefresh)
        {
            nextRefresh = Time.realtimeSinceStartup + .05f;
            Observe(false);
            if (metadataPending && Time.realtimeSinceStartup - metadataSentAt > 45f)
            {
                metadataPending = false; metadataToken++;
                if (metadataReceiver != null) metadataReceiver.Retire(); metadataReceiver = null;
                if (metadataGeneration == generation) MetadataFailed();
            }
            if (imagePending && Time.realtimeSinceStartup - imageSentAt > 45f)
            {
                imagePending = false; coverToken++;
                if (coverReceiver != null) coverReceiver.Retire(); coverReceiver = null;
                if (pendingImage != null) pendingImage.Dispose(); pendingImage = null;
                if (imageGeneration == generation) RetryCover();
            }
            Dispatch();
            RefreshVideoVisibility();
        }
        UpdateTheme();
        if ((overlay != null && overlay.activeSelf) || (nearbyLyrics != null && nearbyLyrics.activeInHierarchy) || (starLyrics != null && starLyrics.gameObject.activeInHierarchy) || (hudLyrics != null && hudLyrics.gameObject.activeInHierarchy)) RenderLyrics();
        RefreshNearbyLyrics();
    }

    private void LateUpdate()
    {
        if (roomLyricsCapture == null || roomBacklightMaterial == null) return;
        if (overlay == null || !overlay.activeInHierarchy)
        {
            StopRoomBacklight();
            return;
        }
        float now = Time.unscaledTime;
        if (now < nextRoomCapture) return;
        nextRoomCapture = now + 1f / 15f;
        roomLyricsCapture.Render();
        if (!roomBacklightActive)
        {
            roomBacklightMaterial.SetFloat("_RoomLyricsActive", 1f);
            roomBacklightActive = true;
        }
    }

    private void StopRoomBacklight()
    {
        if (roomBacklightMaterial != null) roomBacklightMaterial.SetFloat("_RoomLyricsActive", 0f);
        roomBacklightActive = false;
        nextRoomCapture = 0f;
    }

    private void Observe(bool force)
    {
        if (player != null && player.HallMediaSuspended) return;
        string address = room888 != null ? room888.CurrentAudioAddress() : player == null || player.GetCurrentURL() == null ? "" : player.GetCurrentURL().Get();
        string currentBinding = ContentKey();
        if (observed && address == observedUrl && currentBinding == observedBinding)
        {
            if (force && slot > 0)
            {
                if (lastMetadata != "") ApplyMetadata(lastMetadata);
                RestoreCachedCover();
            }
            return;
        }
        CancelReceivers();
        observed = true; observedBinding = currentBinding;
        if (requests != null) { requests.CancelString(this); requests.CancelImage(this); }
        metadataQueued = imageQueued = false;
        observedUrl = address;
        lastMetadata = "";
        retryingDanmaku = false;
        if (danmaku != null) danmaku.ClearSource();
        generation++;
        slot = 0;
        if (address.StartsWith(playPrefix) && address.EndsWith(".mp4"))
        {
            string number = address.Substring(playPrefix.Length, address.Length - playPrefix.Length - 4);
            int parsed;
            if (int.TryParse(number, out parsed) && ValidSlot(parsed)) slot = parsed;
        }
        lines = null;
        if (musicVideo != null) musicVideo.BeginAudioLoad();
        audioMode = false;
        attempts = 0;
        coverAttempts = 0; nextCoverRequest = 0f;
        nextRequest = 0;
        lastLine = lastPrefix = -2;
        wantMetadata = slot > 0;
        wantCover = slot > 0 && !IsMovieMedia();
        ReleaseCover();
        BeginSongPresentation(address);
        ClearLyrics();
        RefreshVisibility();
        if (slot > 0)
        {
            string addressKey = ContentKey();
            for (int i = 0; i < metadataCacheUrls.Length; i++)
                if (metadataCacheUrls[i] == addressKey && Time.realtimeSinceStartup - metadataCacheTimes[i] < 300f)
                { wantMetadata = false; ApplyMetadata(metadataCacheJson[i]); break; }
            RestoreCachedCover();
        }
    }

    private void Dispatch()
    {
        if (slot <= 0 || !Authorized()) return;
        if (wantMetadata && !metadataPending && !metadataQueued && Time.realtimeSinceStartup >= nextRequest)
        {
            if (requests != null) metadataQueued = requests.QueueString(this, nameof(DispatchMetadata), 0);
        }
        if (wantCover && !imagePending && !imageQueued && Time.realtimeSinceStartup >= nextCoverRequest && imageDownloader != null &&
            ValidSlot(slot) && (room888 == null || lastMetadata != ""))
        {
            if (requests != null) imageQueued = requests.QueueImage(this, nameof(DispatchCover));
        }
    }

    public void DispatchMetadata()
    {
        metadataQueued = false;
        if (!wantMetadata || metadataPending || slot <= 0 || !gameObject.activeInHierarchy || !Authorized()) return;
        wantMetadata = false; metadataPending = true; metadataGeneration = generation; attempts++;
        metadataRequestUrl = MetadataUrl(slot).Get(); metadataSentAt = Time.realtimeSinceStartup;
        metadataReceiver = NewReply(++metadataToken);
        if ((urlPool != null || room888 != null) && metadataReceiver == null) { metadataPending = false; MetadataFailed(); return; }
        VRCStringDownloader.LoadUrl(MetadataUrl(slot), metadataReceiver != null ? (IUdonEventReceiver)metadataReceiver : (IUdonEventReceiver)this);
    }

    public bool RetryDanmaku()
    {
        if (slot <= 0 || metadataPending || metadataQueued || wantMetadata || !Authorized()) return false;
        retryingDanmaku = true;
        wantMetadata = true;
        nextRequest = 0f;
        return true;
    }

    public void DispatchCover()
    {
        imageQueued = false;
        if (!wantCover || imagePending || slot <= 0 || IsMovieMedia() || !gameObject.activeInHierarchy || !Authorized()) return;
        wantCover = false; imagePending = true; imageGeneration = generation;
        coverAttempts++;
        imageRequestUrl = CoverUrl(slot).Get(); imageSentAt = Time.realtimeSinceStartup;
        imageRequestBinding = ContentKey();
        coverReceiver = NewReply(++coverToken);
        if ((urlPool != null || room888 != null) && coverReceiver == null) { imagePending = false; RetryCover(); return; }
        pendingImage = imageDownloader.DownloadImage(CoverUrl(slot), null,
            coverReceiver != null ? (IUdonEventReceiver)coverReceiver : (IUdonEventReceiver)this, new TextureInfo());
    }

    public override void OnStringLoadSuccess(IVRCStringDownload result)
    {
        if (!metadataPending || result.Url.Get() != metadataRequestUrl) return;
        metadataPending = false;
        if (metadataGeneration != generation || slot <= 0 || result.Url.Get() != MetadataUrl(slot).Get()) return;
        ApplyMetadata(result.Result);
    }

    private void ApplyMetadata(string json)
    {
        DataToken root;
        if (json == null || json.Length > 12000000 || !VRCJson.TryDeserializeFromJson(json, out root) || root.TokenType != TokenType.DataDictionary)
        { MetadataFailed(); return; }
        DataDictionary data = root.DataDictionary;
        if (Number(data, "slot") != slot || (urlPool != null && !urlPool.MetadataMatches(data)) ||
            (room888 != null && !room888.LyricsMetadataMatches(data))) { MetadataFailed(); return; }
        lastMetadata = json;
        string cacheKey = ContentKey();
        int cacheAt = -1;
        for (int i = 0; i < metadataCacheUrls.Length; i++) if (metadataCacheUrls[i] == cacheKey) { cacheAt = i; break; }
        if (cacheAt < 0) { cacheAt = metadataCacheNext; metadataCacheNext = (metadataCacheNext + 1) % metadataCacheUrls.Length; }
        metadataCacheUrls[cacheAt] = cacheKey; metadataCacheJson[cacheAt] = json; metadataCacheTimes[cacheAt] = Time.realtimeSinceStartup;
        if (danmaku != null) danmaku.SetSource(data);
        if (TextValue(data, "subtitleStatus") == "error" && attempts < 3)
        { wantMetadata = true; nextRequest = Time.realtimeSinceStartup + 10f; }
        if (retryingDanmaku) { retryingDanmaku = false; return; }
        audioMode = TextValue(data, "mode") == "audio";
        if (musicVideo != null)
            musicVideo.SetSong(slot, TextValue(data, "audioMode") == "song", !audioMode);
        string title = TextValue(data, "title"), singer = TextValue(data, "singer");
        if (title != "" && songTitle != null) songTitle.text = UiContentFor(songTitle, title);
        if (artist != null) artist.text = UiContentFor(artist, singer);
        DataToken items;
        if (data.TryGetValue("lines", TokenType.DataList, out items) && items.DataList.Count <= 1500) lines = items.DataList;
        CleanLyricRows(lines);
        BuildLanguageRows();
        ApplyLanguageChoice();
        ShowLyricState(lines != null && lines.Count > 0 ? "" : "暂无歌词，安心听歌");
        if (formatLabel != null) formatLabel.text = UiMessageFor(formatLabel, TextValue(data, "format") == "krc" ? "逐字歌词" : TextValue(data, "format") == "lrc" ? "同步歌词" : "音乐与歌词");
        lastLine = lastPrefix = -2;
        RefreshVisibility();
    }

    public override void OnStringLoadError(IVRCStringDownload result)
    {
        if (!metadataPending || result.Url.Get() != metadataRequestUrl) return;
        metadataPending = false;
        if (metadataGeneration != generation || slot <= 0) return;
        if (result.ErrorCode == 400 || result.ErrorCode == 401 || result.ErrorCode == 403 || result.ErrorCode == 404) attempts = 3;
        MetadataFailed();
    }

    private void MetadataFailed()
    {
        if (retryingDanmaku)
        {
            retryingDanmaku = false;
            wantMetadata = false;
            if (danmaku != null) danmaku.RetryFailed();
            return;
        }
        ShowLyricState(attempts < 3 ? "歌词加载中，正在重试…" : "歌词暂时不可用");
        wantMetadata = attempts < 3;
        nextRequest = Time.realtimeSinceStartup + 6f;
        if (attempts >= 3 && musicVideo != null) musicVideo.MetadataUnavailable();
    }

    public override void OnImageLoadSuccess(IVRCImageDownload result)
    {
        if (!imagePending || result.Url.Get() != imageRequestUrl) { result.Dispose(); return; }
        imagePending = false;
        if (imageGeneration != generation || slot <= 0 || result.Url.Get() != CoverUrl(slot).Get())
        { result.Dispose(); return; }
        int cacheAt = imageCacheNext;
        imageCacheNext = (imageCacheNext + 1) % imageCache.Length;
        if (imageCache[cacheAt] != null) imageCache[cacheAt].Dispose();
        imageCache[cacheAt] = result; imageCacheUrls[cacheAt] = imageRequestBinding;
        loadedImage = result;
        if (cover != null) { cover.texture = result.Result; cover.gameObject.SetActive(true); }
        if (defaultCover != null) defaultCover.SetActive(false);
        ApplyCoverTheme(result.Result);
    }

    public override void OnImageLoadError(IVRCImageDownload result)
    {
        if (imagePending && result.Url.Get() == imageRequestUrl)
        {
            imagePending = false;
            if (imageGeneration == generation && (result.Error == VRCImageDownloadError.DownloadError || result.Error == VRCImageDownloadError.Unknown)) RetryCover();
        }
        result.Dispose();
    }

    private void RetryCover()
    {
        wantCover = slot > 0 && !IsMovieMedia() && coverAttempts < 3;
        nextCoverRequest = Time.realtimeSinceStartup + 6f;
    }

    private void RestoreCachedCover()
    {
        if (slot <= 0 || !ValidSlot(slot) || !Authorized()) return;
        string key = ContentKey();
        for (int i = 0; i < imageCache.Length; i++)
        {
            if (imageCacheUrls[i] != key || imageCache[i] == null) continue;
            loadedImage = imageCache[i]; wantCover = false;
            if (cover != null) { cover.texture = loadedImage.Result; cover.gameObject.SetActive(true); }
            if (defaultCover != null) defaultCover.SetActive(false);
            ApplyCoverTheme(loadedImage.Result);
            return;
        }
    }

    private void ReleaseCover()
    {
        if (appleLyricsView != null) appleLyricsView.SetArtwork(null);
        if (cover != null) { cover.texture = null; cover.gameObject.SetActive(false); }
        if (defaultCover != null) defaultCover.SetActive(true);
        loadedImage = null;
        currentTheme = new Color(.65f, .43f, .82f);
        SetTheme(currentTheme);
        UpdateTheme();
    }

    public void ApplyCoverTheme(Texture2D texture)
    {
        if (appleLyricsView != null) appleLyricsView.SetArtwork(texture);
        if (texture == null || !texture.isReadable)
        {
            SetTheme(new Color(.65f, .43f, .82f));
            return;
        }
        for (int i = 0; i < 12; i++) { hueWeights[i] = 0; hueColors[i] = Color.clear; }
        float cropX = Mathf.Min(texture.width, texture.height) / (float)texture.width;
        float cropY = Mathf.Min(texture.width, texture.height) / (float)texture.height;
        // Fixed-size sampling reads the already downloaded texture; no extra image request.
        for (int i = 0; i < 144; i++)
        {
            float u = ((i % 12) + .5f) / 12f, v = ((i / 12) + .5f) / 12f;
            Color sample = texture.GetPixelBilinear((u - .5f) * cropX + .5f, (v - .5f) * cropY + .5f);
            float h, s, b;
            Color.RGBToHSV(sample, out h, out s, out b);
            if (b < .12f || s < .12f || sample.a < .5f) continue;
            int bin = Mathf.Min(11, (int)(h * 12f));
            float weight = s * s * b * (1f - b * .5f);
            hueWeights[bin] += weight;
            hueColors[bin] += sample * weight;
        }
        int best = 0;
        for (int i = 1; i < 12; i++) if (hueWeights[i] > hueWeights[best]) best = i;
        Color dominant = hueWeights[best] > .001f ? hueColors[best] / hueWeights[best] : new Color(.6f, .6f, .6f);
        dominant.a = 1;
        SetTheme(dominant);
    }

    private void SetTheme(Color color)
    {
        themeFrom = currentTheme;
        themeTarget = color;
        themeStarted = Time.realtimeSinceStartup;
        themeAnimating = true;
    }

    private void UpdateTheme()
    {
        if (appleLyricsView != null && overlay != null && overlay.activeInHierarchy) appleLyricsView.ApplyTheme(currentTheme);
        if (!themeAnimating) return;
        float progress = Mathf.Clamp01((Time.realtimeSinceStartup - themeStarted) / .8f);
        currentTheme = Color.Lerp(themeFrom, themeTarget, progress * progress * (3f - 2f * progress));
        float h, s, b;
        Color.RGBToHSV(currentTheme, out h, out s, out b);
        if (themeBackground != null) themeBackground.color = Color.HSVToRGB(h, s * .50f, .075f);
        if (themeGlow != null) themeGlow.color = appleLyricsView != null ? Color.white : Color.HSVToRGB(h, s * .70f, .34f);
        if (coverFrame != null) coverFrame.color = Color.HSVToRGB(h, s * .45f, .18f);
        if (themeDivider != null) themeDivider.color = Color.HSVToRGB(h, s * .32f, .25f);
        if (songTitle != null) songTitle.color = Color.HSVToRGB(h, s * .12f, .96f);
        if (artist != null) artist.color = Color.HSVToRGB(h, s * .22f, .72f);
        if (brandLabel != null) brandLabel.color = Color.HSVToRGB(h, s * .24f, .86f);
        if (placeholderLabel != null) placeholderLabel.color = Color.HSVToRGB(h, s * .28f, .70f);
        if (formatLabel != null) formatLabel.color = Color.HSVToRGB(h, s * .22f, .63f);
        if (status != null) status.color = appleLyricsView != null ? new Color(1f, 1f, 1f, .5f) : Color.HSVToRGB(h, s * .22f, .76f);
        lyricRestColor = Color.HSVToRGB(h, s * .23f, .56f);
        lyricUpcomingColor = Color.HSVToRGB(h, s * .23f, .70f);
        lyricLineColor = Color.HSVToRGB(h, s * .23f, .82f);
        if (lyricLabels != null)
        {
            for (int i = 0; i < lyricLabels.Length; i++)
                if (lyricLabels[i] != null) lyricLabels[i].color = i == 2 ? lyricRestColor : i == 1 || i == 3 ? lyricUpcomingColor : Color.HSVToRGB(h, s * .23f, .53f);
        }
        highlightColor = Color.HSVToRGB(h, Mathf.Min(.48f, s * .55f), 1f);
        string nextHex = ColorHex(highlightColor);
        if (nextHex != highlightHex) { highlightHex = nextHex; lastPrefix = -2; }
        if (progress >= 1f) themeAnimating = false;
    }

    private void RefreshVisibility()
    {
        ResetLineTransition();
        RefreshVideoVisibility();
        if (autoBackground != null) autoBackground.color = lyricsOnly ? normalColor : selectedColor;
        if (lyricsBackground != null) lyricsBackground.color = lyricsOnly ? selectedColor : normalColor;
        RenderLyrics();
    }

    private void RefreshVideoVisibility()
    {
        if (room888 != null)
        {
            SetLyricsVisible(room888.CurrentAudioAddress() != "");
            return;
        }
        // A queued identity can still be resolving its URL while the decoder is stopped.
        // Never infer standby from video pixels or hide paused/loading content.
        bool idle = player != null && player.IsStopped() && !player.IsLoading()
            && !player.IsPaused() && (player.session == null || !player.session.HasCurrent);
        bool standby = standbyLogo != null && idle;
        if (standbyLogo != null && standbyLogo.activeSelf != standby) standbyLogo.SetActive(standby);
        if (IsMovieMedia()) { SetLyricsVisible(false); return; }
        bool isBilibiliVideo = danmaku != null && player != null && player.controller != null &&
            player.controller.KtvContentId != null && player.controller.KtvContentId.StartsWith("bili:");
        bool loadingSong = slot > 0 && lastMetadata == "" && !isBilibiliVideo;
        if (player != null && player.session != null && player.session.HasCurrent && observedUrl == "") loadingSong = true;
        SetLyricsVisible(!standby && (lyricsOnly || audioMode || loadingSong || (musicVideo != null && musicVideo.NeedsLyrics())));
    }

    private bool IsMovieMedia()
    {
        return player != null && player.controller != null && player.controller.KtvContentId != null
            && player.controller.KtvContentId.StartsWith("movie:");
    }

    private void SetLyricsVisible(bool show)
    {
        if (overlay != null && overlay.activeSelf != show)
        {
            ResetLineTransition();
            if (!show && appleLyricsView != null) appleLyricsView.SuspendPresentation();
            overlay.SetActive(show);
            if (show && appleLyricsView != null) appleLyricsView.ResumePresentation();
        }
    }

    private string TextValue(DataDictionary data, string key)
    {
        DataToken value;
        return data.TryGetValue(key, TokenType.String, out value) ? value.String : "";
    }

    private int Number(DataDictionary data, string key)
    {
        DataToken value;
        if (!data.TryGetValue(key, out value)) return 0;
        return value.TokenType == TokenType.Double ? (int)value.Double : value.TokenType == TokenType.Int ? value.Int : 0;
    }

    private int ListNumber(DataList list, int index)
    {
        DataToken value = list[index];
        return value.TokenType == TokenType.Double ? (int)value.Double : value.TokenType == TokenType.Int ? value.Int : 0;
    }

    private void ClearLyrics()
    {
        lines = originalLines = translatedLines = readingLines = null;
        hasTranslation = hasReading = false;
        RefreshLanguageControls();
        if (appleLyricsView != null)
        {
            appleLyricsView.SetReading(null, false);
            appleLyricsView.SetTranslation(null, false);
        }
        if (appleLyricsView != null) appleLyricsView.ResetDisplay();
        if (dualLyrics != null) dualLyrics.ResetDisplay("", songTitle == null ? "" : songTitle.text);
        if (starLyrics != null) starLyrics.ResetDisplay("", songTitle == null ? "" : songTitle.text);
        if (hudLyrics != null) hudLyrics.ResetDisplay("", "");
        sweepPosition = 0f; sweepActive = false;
        ApplySweeps();
        ResetLineTransition();
        lastLyricsTime = -1f;
        lastLine = lastPrefix = lastWordEnd = lastBlendStep = -2;
        if (lyricLabels == null) return;
        for (int i = 0; i < lyricLabels.Length; i++) if (lyricLabels[i] != null) lyricLabels[i].text = UiContentFor(lyricLabels[i], "");
        RefreshNearbyLyrics();
    }

    public void CleanLyricRows(DataList data)
    {
        if (data == null || data.Count > 1500) return;
        for (int i = 0; i < data.Count; i++)
        {
            if (data[i].TokenType != TokenType.DataDictionary) continue;
            DataDictionary row = data[i].DataDictionary;
            CleanTimedText(row, "text", "words");
            CleanTimedText(row, "reading", "readingWords");
            CleanTimedText(row, "translation", "");
        }
    }

    private int LyricTimestampEnd(string text, int start)
    {
        if (text[start] != '[') return start;
        int at = start + 1, minutes = 0;
        while (at < text.Length && text[at] >= '0' && text[at] <= '9' && minutes < 3)
        { at++; minutes++; }
        if (minutes == 0 || at + 3 >= text.Length || text[at] != ':') return start;
        at++;
        if (text[at] < '0' || text[at] > '5' || text[at + 1] < '0' || text[at + 1] > '9') return start;
        at += 2;
        if (text[at] == '.' || text[at] == ':')
        {
            at++;
            int digits = 0;
            while (at < text.Length && text[at] >= '0' && text[at] <= '9' && digits < 3)
            { at++; digits++; }
            if (digits == 0) return start;
        }
        return at < text.Length && text[at] == ']' ? at + 1 : start;
    }

    private void CleanTimedText(DataDictionary row, string key, string track)
    {
        string text = TextValue(row, key);
        if (text.Length == 0 || text.Length > 512 || !text.Contains("[")) return;
        int first = -1;
        for (int i = 0; i < text.Length; i++)
            if (LyricTimestampEnd(text, i) > i) { first = i; break; }
        if (first < 0) return;
        // Prefix offsets are UTF-16, matching Unity strings and the lyric contract.
        // Even a tag spanning several timed tokens is removed as one range.
        int[] offsets = new int[text.Length + 1];
        char[] clean = text.ToCharArray();
        int read = 0, written = 0;
        while (read < text.Length)
        {
            int end = LyricTimestampEnd(text, read);
            if (end > read)
            {
                for (int i = read; i < end; i++) offsets[i + 1] = written;
                read = end;
            }
            else
            {
                clean[written++] = text[read++];
                offsets[read] = written;
            }
        }
        row.SetValue(key, new string(clean, 0, written));
        DataToken words;
        if (track == "" || !row.TryGetValue(track, TokenType.DataList, out words) || words.DataList.Count > 512) return;
        for (int i = 0; i < words.DataList.Count; i++)
        {
            DataToken word = words.DataList[i];
            if (word.TokenType != TokenType.DataList || word.DataList.Count < 3) continue;
            int end = Mathf.Clamp(ListNumber(word.DataList, 2), 0, text.Length);
            word.DataList[2] = offsets[end];
        }
    }

    private void BuildLanguageRows()
    {
        originalLines = lines;
        translatedLines = new DataList(); readingLines = new DataList();
        hasTranslation = hasReading = false;
        if (originalLines == null) return;
        for (int i = 0; i < originalLines.Count; i++)
        {
            DataDictionary row = originalLines[i].TokenType == TokenType.DataDictionary ? originalLines[i].DataDictionary : new DataDictionary();
            string translation = TextValue(row, "translation"), reading = TextValue(row, "reading");
            if (translation.Length > 512) translation = "";
            if (reading.Length > 512) reading = "";
            if (translation != "") hasTranslation = true;
            if (reading != "") hasReading = true;
            DataDictionary translated = new DataDictionary();
            translated.SetValue("time", Number(row, "time"));
            translated.SetValue("end", Number(row, "end"));
            translated.SetValue("text", translation);
            DataToken words;
            translated.SetValue("words", new DataList());
            translatedLines.Add(translated);
            DataDictionary phonetic = new DataDictionary();
            phonetic.SetValue("time", Number(row, "time"));
            phonetic.SetValue("end", Number(row, "end"));
            phonetic.SetValue("text", reading);
            phonetic.SetValue("words", row.TryGetValue("readingWords", TokenType.DataList, out words) && words.DataList.Count <= 512 ? words.DataList : new DataList());
            readingLines.Add(phonetic);
        }
    }

    public bool TranslationAvailable() { return hasTranslation; }
    public bool ReadingAvailable()
    {
        return hasReading && (appleLyricsView != null || (hudLyrics != null && hudLyrics.hudReading != null));
    }
    public bool TranslationSelected() { return translationRequested && hasTranslation; }
    public bool ReadingSelected() { return readingRequested && ReadingAvailable(); }

    public override void OnPlayerRestored(VRCPlayerApi player)
    {
        if (!Utilities.IsValid(player) || !player.isLocal || lyricPreferencesRestored) return;
        lyricPreferencesRestored = true;
        bool stored;
        if (translationChangedBeforeRestore) PlayerData.SetBool(BilingualPreferenceKey, translationRequested);
        else if (PlayerData.TryGetBool(player, BilingualPreferenceKey, out stored)) translationRequested = stored;
        if (readingChangedBeforeRestore) PlayerData.SetBool(ReadingPreferenceKey, readingRequested);
        else if (PlayerData.TryGetBool(player, ReadingPreferenceKey, out stored)) readingRequested = stored;
        if (initialized) ApplyLanguageChoice();
    }

    public void SetTranslation(bool value)
    {
        if (!lyricPreferencesRestored) translationChangedBeforeRestore = true;
        if (translationRequested == value) return;
        translationRequested = value;
        if (lyricPreferencesRestored) PlayerData.SetBool(BilingualPreferenceKey, value);
        ApplyLanguageChoice();
    }

    public void SetReading(bool value)
    {
        if (!lyricPreferencesRestored) readingChangedBeforeRestore = true;
        if (readingRequested == value) return;
        readingRequested = value;
        if (lyricPreferencesRestored) PlayerData.SetBool(ReadingPreferenceKey, value);
        ApplyLanguageChoice();
    }

    public void RefreshLanguageControls()
    {
        if (translationControl != null) translationControl.Refresh(TranslationSelected(), TranslationAvailable());
        if (readingControl != null) readingControl.Refresh(ReadingSelected(), ReadingAvailable());
    }

    private void ApplyLanguageChoice()
    {
        // Original lyrics own every timeline; bilingual text is a large-screen annotation.
        lines = originalLines;
        if (appleLyricsView != null)
        {
            appleLyricsView.SetReading(readingLines, ReadingSelected());
            appleLyricsView.SetTranslation(translatedLines, TranslationSelected());
        }
        lastLine = lastPrefix = lastWordEnd = lastBlendStep = -2;
        lastLyricsTime = -1f;
        sweepPosition = 0f; sweepActive = false;
        ResetLineTransition();
        RefreshLanguageControls();
        RenderLyrics();
    }

    // Shares the active lyric data and media clock with the optional local headset display.
    public string PanelCurrentLyric()
    {
        if (player == null || lines == null || lines.Count == 0) return "";
        int time = Mathf.RoundToInt(player.GetTime() * 1000f);
        int lo = 0, hi = lines.Count - 1, current = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (lines[mid].TokenType != TokenType.DataDictionary) return "";
            if (Number(lines[mid].DataDictionary, "time") <= time) { current = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        return current >= 0 ? TextValue(lines[current].DataDictionary, "text") : "";
    }

    private void RenderLyrics()
    {
        if (lines == null || lines.Count == 0) return;
        if (room888 != null) RenderAtTime(room888.player.VideoTime);
        else if (player != null) RenderAtTime(player.GetTime());
    }

    public void RenderAtTime(float seconds)
    {
        if (float.IsNaN(seconds) || float.IsInfinity(seconds)) return;
        bool mainVisible = overlay != null && overlay.activeInHierarchy;
        // The nearby duet view owns its timeline; hidden main-screen text needs no update.
        if (mainVisible || dualLyrics == null) RenderTimelineAtTime(seconds);
        if (appleLyricsView != null && mainVisible)
            appleLyricsView.Render(lines, lastLine, seconds, sweepPosition, sweepActive, animateLyrics);
        RefreshNearbyLyrics();
        if (dualLyrics != null)
        {
            // Share the interpolated cover colors for upcoming lines and timed sweeps.
            dualLyrics.restColor = lyricRestColor;
            dualLyrics.upcomingColor = lyricUpcomingColor;
            dualLyrics.sungColor = highlightColor;
            dualLyrics.Render(lines, seconds, animateLyrics, songTitle == null ? "" : songTitle.text);
        }
        if (starLyrics != null && starLyrics.gameObject.activeInHierarchy)
            starLyrics.Render(lines, seconds, animateLyrics, songTitle == null ? "" : songTitle.text);
        if (hudLyrics != null && hudLyrics.gameObject.activeInHierarchy)
        {
            hudLyrics.restColor = lyricRestColor;
            hudLyrics.upcomingColor = lyricUpcomingColor;
            hudLyrics.sungColor = highlightColor;
            if (player != null && player.audioDriver != null && hudStreamRevision != player.audioDriver.StreamRevision)
            {
                hudStreamRevision = player.audioDriver.StreamRevision;
                hudLyrics.SnapHudMotion();
            }
            hudLyrics.SetHudReading(ReadingSelected());
            hudLyrics.Render(lines, seconds, animateLyrics, "");
        }
        ApplySweeps();
    }

    private void ApplySweeps()
    {
        if (mainSweep != null && overlay != null && overlay.activeInHierarchy) mainSweep.ApplySweep(sweepPosition, highlightColor, sweepActive);
        if (dualLyrics == null && nearbySweep != null) nearbySweep.ApplySweep(sweepPosition, highlightColor, sweepActive);
    }

    private void RefreshNearbyLyrics()
    {
        if (hudLyrics != null && (lines == null || lines.Count == 0)) hudLyrics.ResetDisplay("", "");
        if (starLyrics != null && starLyrics.gameObject.activeInHierarchy && (lines == null || lines.Count == 0))
            starLyrics.ResetDisplay(status == null ? "" : status.text, songTitle == null ? "" : songTitle.text);
        if (dualLyrics != null)
        {
            if (lines == null || lines.Count == 0)
                dualLyrics.ResetDisplay(status == null ? "" : status.text, songTitle == null ? "" : songTitle.text);
            return;
        }
        if (nearbyCurrent == null || nearbyNext == null) return;
        // Share the same plain lyric text and media-time sweep position. This view
        // has no downloader, URL table, network state or independent clock.
        bool hasLines = lines != null && lines.Count > 0 && lyricLabels != null && lyricLabels.Length >= 4;
        nearbyCurrent.text = hasLines && lyricLabels[2] != null ? UiContentFor(nearbyCurrent, lyricLabels[2].text) : status == null ? UiContentFor(nearbyCurrent, "") : UiContentFor(nearbyCurrent, status.text);
        nearbyNext.text = hasLines && lyricLabels[3] != null ? UiContentFor(nearbyNext, lyricLabels[3].text) : UiContentFor(nearbyNext, "");
        nearbyCurrent.color = hasLines && lyricLabels[2] != null ? lyricLabels[2].color : lyricLineColor;
        nearbyNext.color = hasLines && lyricLabels[3] != null ? lyricLabels[3].color : lyricUpcomingColor;
        if (nearbyTitle != null && songTitle != null)
        {
            nearbyTitle.text = UiContentFor(nearbyTitle, songTitle.text);
            nearbyTitle.color = songTitle.color;
        }
    }

    private void RenderTimelineAtTime(float seconds)
    {
        if (lines == null || lines.Count == 0 || lyricLabels == null || lyricLabels.Length < 5)
        { sweepActive = false; return; }
        if (lyricLabels[2] == null || float.IsNaN(seconds) || float.IsInfinity(seconds)) return;
        sweepActive = false;
        float delta = seconds - lastLyricsTime;
        bool discontinuity = lastLyricsTime < 0f || delta < -.001f || delta > .5f;
        lastLyricsTime = seconds;
        if (discontinuity || !animateLyrics) ResetLineTransition();
        int time = Mathf.RoundToInt(seconds * 1000f);
        int lo = 0, hi = lines.Count - 1, current = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (lines[mid].TokenType != TokenType.DataDictionary) return;
            if (Number(lines[mid].DataDictionary, "time") <= time) { current = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        if (lastLine != current)
        {
            ResetLineTransition();
            // Only animate adjacent playback lines. Seeking/loading must land immediately.
            if (animateLyrics && !discontinuity && current >= 0 && current == lastLine + 1
                && time - Number(lines[current].DataDictionary, "time") < lineTransitionDuration * 1000f)
                lineTransitionStart = seconds;
            for (int i = 0; i < 5; i++)
            {
                int index = current + i - 2;
                if (lyricLabels[i] != null) lyricLabels[i].text = index >= 0 && index < lines.Count && lines[index].TokenType == TokenType.DataDictionary ? UiContentFor(lyricLabels[i], TextValue(lines[index].DataDictionary, "text")) : UiContentFor(lyricLabels[i], "");
            }
            lastLine = current;
            lastPrefix = -2;
        }
        UpdateLineTransition(seconds);
        if (current < 0) return;
        DataDictionary row = lines[current].DataDictionary;
        DataToken token;
        if (!row.TryGetValue("words", TokenType.DataList, out token) || token.DataList.Count == 0)
        {
            lyricLabels[2].color = lyricLineColor;
            return;
        }
        lyricLabels[2].color = lyricRestColor;
        DataList words = token.DataList;
        lo = 0; hi = words.Count - 1;
        int activeWord = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (words[mid].TokenType != TokenType.DataList || words[mid].DataList.Count < 3) return;
            DataList word = words[mid].DataList;
            if (ListNumber(word, 0) <= time) { activeWord = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        string text = TextValue(row, "text");
        int prefix = 0, wordEnd = 0;
        float progress = 0f;
        if (activeWord >= 0)
        {
            DataList word = words[activeWord].DataList;
            wordEnd = Mathf.Clamp(ListNumber(word, 2), 0, text.Length);
            if (activeWord > 0)
            {
                DataToken previous = words[activeWord - 1];
                if (previous.TokenType != TokenType.DataList || previous.DataList.Count < 3) return;
                prefix = Mathf.Clamp(ListNumber(previous.DataList, 2), 0, wordEnd);
            }
            int start = ListNumber(word, 0), duration = ListNumber(word, 1);
            if (activeWord + 1 < words.Count)
            {
                DataToken next = words[activeWord + 1];
                if (next.TokenType == TokenType.DataList && next.DataList.Count >= 3)
                    duration = Mathf.Min(duration, Mathf.Max(0, ListNumber(next.DataList, 0) - start));
            }
            progress = !animateLyrics || duration <= 0 ? 1f : Mathf.Clamp01((time - start) / (float)duration);
        }
        sweepPosition = prefix + (wordEnd - prefix) * progress;
        sweepActive = true;
        lastPrefix = prefix; lastWordEnd = wordEnd; lastBlendStep = -2;
        // Geometry is stable throughout the line; only two shader uniforms advance.
        lyricLabels[2].text = UiContentFor(lyricLabels[2], text);
    }

    private string ColorHex(Color color)
    {
        return Mathf.RoundToInt(color.r * 255f).ToString("X2") + Mathf.RoundToInt(color.g * 255f).ToString("X2") + Mathf.RoundToInt(color.b * 255f).ToString("X2");
    }

    private void ResetLineTransition()
    {
        lineTransitionStart = -1f;
        if (activeLineRect == null && lyricLabels != null && lyricLabels.Length > 2 && lyricLabels[2] != null)
        {
            activeLineRect = lyricLabels[2].rectTransform;
            activeLineOrigin = activeLineRect.anchoredPosition;
        }
        if (activeLineRect == null) return;
        activeLineRect.anchoredPosition = activeLineOrigin;
        lyricLabels[2].canvasRenderer.SetAlpha(1f);
    }

    private void UpdateLineTransition(float seconds)
    {
        if (lineTransitionStart < 0f || activeLineRect == null) return;
        float progress = Mathf.Clamp01((seconds - lineTransitionStart) / Mathf.Max(.01f, lineTransitionDuration));
        float eased = 1f - Mathf.Pow(1f - progress, 3f);
        activeLineRect.anchoredPosition = activeLineOrigin + new Vector2(0f, -lineTransitionDistance * (1f - eased));
        lyricLabels[2].canvasRenderer.SetAlpha(Mathf.Lerp(.45f, 1f, eased));
        if (progress >= 1f) ResetLineTransition();
    }

    public void OnEmoVideoLoadStart() { if (initialized) Observe(true); }
    public void OnEmoVideoReload() { if (initialized) Observe(true); }
    public void OnEmoVideoPlay() { Observe(false); }
    public void OnEmoVideoSeek()
    {
        if (danmaku != null) danmaku.ResetTimeline();
        if (hudLyrics != null) hudLyrics.SnapHudMotion();
        RenderLyrics();
    }
    public void OnEmoVideoPause() { RenderLyrics(); }
    public void OnEmoVideoUnpause() { RenderLyrics(); }
    public void OnEmoVideoDeserialization() { Observe(false); }
    public void OnEmoVideoStop() { Observe(true); }
}
