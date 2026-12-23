using VRC.Udon;
using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using VRC.SDKBase;

[DefaultExecutionOrder(20)]
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvPanel : UdonSharpBehaviour
{
    public EmoKtvLanguage localization;
    public EmoKtvPanelMotion motion;
    public GameObject screenView;
    public Camera screenViewCamera;
    public UdonBehaviour screenViewStarfield;
    public Image screenViewButtonFace;
    public TMP_Text screenViewButtonLabel;
    public Color screenViewIdleColor, screenViewActiveColor;
    public Color screenViewIdleInk, screenViewActiveInk;
    private bool showingScreenView;

    public void RefreshLanguage()
    {
        RefreshClockDisplay();
        RefreshPlaybackHost();
        RefreshScreenViewButton();
    }

    public void ToggleScreenView()
    {
        if (screenView == null || screenViewCamera == null) return;

        showingScreenView = !showingScreenView;
        if (motion == null || !motion.Layer(1, showingScreenView, false)) screenView.SetActive(showingScreenView);
        SetScreenViewCamera(showingScreenView);
        RefreshScreenViewButton();
    }

    private void RefreshScreenViewButton()
    {
        if (screenViewButtonLabel == null || screenViewButtonFace == null) return;

        int language = localization == null ? 0 : localization.language;
        string caption;
        switch (language)
        {
            case 1: caption = showingScreenView ? "Back to songs" : "View screen"; break;
            case 2: caption = showingScreenView ? "選曲に戻る" : "スクリーン表示"; break;
            case 3: caption = showingScreenView ? "선곡으로 돌아가기" : "화면 보기"; break;
            case 4: caption = showingScreenView ? "返回點歌" : "看大螢幕"; break;
            default: caption = showingScreenView ? "返回点歌" : "看大屏"; break;
        }
        screenViewButtonLabel.text = caption;
        Paint(screenViewButtonLabel, showingScreenView ? screenViewActiveInk : screenViewIdleInk);
        Paint(screenViewButtonFace, showingScreenView ? screenViewActiveColor : screenViewIdleColor);
    }

    public void Paint(Graphic graphic, Color color)
    {
        if (motion != null) motion.Tint(graphic, color);
        else if (graphic != null) graphic.color = color;
    }

    public void Reveal(GameObject target, string key, int row)
    {
        if (motion != null) motion.Content(target, key, Mathf.Min(row, 6) * .012f);
    }
    private string Ui(string key) { return localization==null?key:localization.Get(key); }
    private string UiMessageFor(Component target,string text) { return localization==null?text:localization.TrackMessage(target,text); }
    private string UiContentFor(Component target,string text) { return localization==null?text:localization.Content(target,text); }

    public EmoKtvVideoPlayer targetVideoPlayer;
    public EmoKtv888MediaPanel room888;
    public EmoKtvQueue onlineQueue;
    public InputField searchInput;
    public InputField urlInput;
    public TMP_Text dateLabel, timeLabel, weekLabel, statusLabel;
    public TMP_Text hostLabel;
    public TMP_Text songCountLabel, songPageLabel, queueCountLabel, queuePageLabel;
    public TMP_Text nowTitle, nowArtist, volumeLabel, emptyLabel;
    public Slider volumeSlider;
    public GameObject[] songRows, queueRows;
    public TMP_Text[] songNumbers, songTitles, songArtists, favoriteLabels;
    public TMP_Text[] queueNumbers, queueUsers, queueTitles;
    public Image[] favoriteImages, queueImages, filterImages;
    public TMP_Text[] filterLabels;
    public Button songPrevious, songNext, queuePrevious, queueNext;
    public Button[] queueUpButtons;
    public Color accent = new Color(144f / 255f, 200f / 255f, 1f);
    public Color accentInk = new Color(0.039f, 0.082f, 0.149f);
    public Color panelColor = new Color(69f / 255f, 76f / 255f, 85f / 255f);
    public Color dimColor = new Color(214f / 255f, 223f / 255f, 235f / 255f);
    public Color nextRowColor = new Color(56f / 255f, 86f / 255f, 117f / 255f);

    public string[] titles = {
        "风的来信(原神六周年主题曲)", "Luma | ルマ", "心之火", "心似烟火", "爱情专属权",
        "特别的爱给特别的你", "雨下一整晚", "You", "纯白 | 真っ白", "50% [原唱]",
        "晴天", "消愁", "恋愛サーキュレーション", "起风了", "孤勇者", "光年之外",
        "大鱼", "平淡日子里的刺", "安河桥", "后来", "稻香", "江南", "十年", "海阔天空",
        "Love Story", "Dynamite", "红豆", "小幸运", "富士山下", "晴天 [伴唱]"
    };
    public string[] artists = {
        "HOYO-MiX", "洛天依&言和", "邓紫棋", "陈壹千", "龙梅子&老猫", "伍思凯", "周杰伦",
        "藤井風", "藤井風", "徐佳莹", "周杰伦", "毛不易", "桃井はるこ", "买辣椒也用券",
        "陈奕迅", "邓紫棋", "周深", "宋冬野", "宋冬野", "刘若英", "周杰伦", "林俊杰",
        "陈奕迅", "Beyond", "Taylor Swift", "BTS", "王菲", "田馥甄", "陈奕迅", "周杰伦"
    };
    // Genre: Mandarin, Cantonese, English, Japanese, Korean, ACG. Language uses the first five indices.
    public int[] genres = {5,5,0,0,0,0,0,3,3,0,0,0,5,0,0,0,0,0,0,0,0,0,0,1,2,4,0,0,1,0};
    private string[] genreNames = {"MANDO-POP", "CANTO-POP", "POP", "J-POP", "K-POP", "ACG"};
    private string[] singerFilters = {"周杰伦", "林俊杰", "邓紫棋", "陈奕迅", "周深"};
    private bool[] favorites;
    private int[] filtered;
    private int[] queue;
    private string[] requestedBy;
    private int filteredCount, queueCount, songPage, queuePage;
    private int genreFilter = -1, singerFilter = -1;
    private bool favoritesOnly, accompanimentOnly, ready;
    private int currentSong = -1;
    private string currentUser = "";
    private bool runtimeStarted, updatingVolumeFromPlayer, callbackRegistered;
    private UdonSharpBehaviour statusSource;

    private void Start()
    {
        if (room888 != null) return;
        runtimeStarted = true;
        if (onlineQueue == null) InitializePreview();
        else
        {
            if (searchInput != null) searchInput.text = "";
            if (urlInput != null) urlInput.text = "";
            if (volumeSlider != null) volumeSlider.value = 0.9f;
            ready = true;
            ControlsChanged();
            RefreshClockDisplay();
        }
        ConnectVideoPlayer();
        TickClock();
    }

    private void SetScreenViewCamera(bool visible)
    {
        if (screenViewCamera != null) screenViewCamera.enabled = visible;
        if (screenViewStarfield != null) screenViewStarfield.SendCustomEvent("RefreshPanelPreview");
    }

    private void OnEnable()
    {
        if (runtimeStarted) ConnectVideoPlayer();
        SetScreenViewCamera(showingScreenView);
    }

    private void OnDisable()
    {
        SetScreenViewCamera(false);
        if (callbackRegistered && targetVideoPlayer != null) targetVideoPlayer.UnregisterCallbackReceiver(this);
        callbackRegistered = false;
    }

    private void ConnectVideoPlayer()
    {
        // Prefab assets cannot store a reference to a separate scene object.
        if (targetVideoPlayer == null)
        {
            GameObject playerObject = GameObject.Find("拾光KTV_Player");
            if (playerObject != null) targetVideoPlayer = playerObject.GetComponent<EmoKtvVideoPlayer>();
        }
        RefreshPlaybackHost();
        if (targetVideoPlayer == null) { SetStatus("未连接播放器"); return; }
        targetVideoPlayer.RegisterCallbackReceiver(this);
        callbackRegistered = true;
        RefreshPlayerVolume();
        RefreshPlayerNow();
        SetStatus("播放器已连接 · 曲库为示例");
    }

    public void VolumeChanged()
    {
        if (!ready || updatingVolumeFromPlayer) return;
        ControlsChanged();
        if (!runtimeStarted) return;
        if (targetVideoPlayer == null) { SetStatus("未连接播放器"); return; }
        targetVideoPlayer.SetVolume(Mathf.Clamp01(volumeSlider.value));
        if (targetVideoPlayer.IsMuted()) SetStatus("播放器已静音，可在播放器面板取消静音");
    }

    private void RefreshPlayerVolume()
    {
        if (!runtimeStarted || targetVideoPlayer == null) return;
        float volume = targetVideoPlayer.GetVolume();
        if (Mathf.Abs(volumeSlider.value - volume) > 0.0001f)
        {
            updatingVolumeFromPlayer = true;
            volumeSlider.value = volume;
            updatingVolumeFromPlayer = false;
        }
        if (volumeLabel != null) volumeLabel.text = UiMessageFor(volumeLabel, Mathf.RoundToInt(volume * 100f) + "%");
    }

    private void RefreshPlayerNow()
    {
        if (!runtimeStarted || targetVideoPlayer == null) return;
        if (onlineQueue != null) { onlineQueue.RefreshNowView(); return; }
        VRCUrl url = targetVideoPlayer.GetCurrentURL();
        string address = url == null ? "" : url.Get();
        bool playing = targetVideoPlayer.IsPlaying();
        nowTitle.text = playing ? UiMessageFor(nowTitle, "当前视频") : UiMessageFor(nowTitle, (targetVideoPlayer.IsPaused() ? "已暂停" : "暂无播放"));
        nowArtist.text = UiContentFor(nowArtist, "");
    }

    public void OnEmoVideoPlay() { RefreshPlayerNow(); }
    public void OnEmoVideoPause() { RefreshPlayerNow(); }
    public void OnEmoVideoUnpause() { RefreshPlayerNow(); }
    public void OnEmoVideoStop() { RefreshPlayerNow(); }
    public void OnEmoVideoEnd() { RefreshPlayerNow(); }
    public void OnEmoVideoDeserialization() { RefreshPlayerNow(); }
    public void OnEmoVideoLoadStart()
    {
        if (!runtimeStarted || targetVideoPlayer == null) return;
        if (onlineQueue != null) { onlineQueue.RefreshNowView(); return; }
        nowTitle.text = UiMessageFor(nowTitle, "正在加载");
        nowArtist.text = UiContentFor(nowArtist, "");
    }
    public void OnEmoVideoReload() { SetStatus("正在重新同步本地播放"); }
    public void OnEmoVideoError()
    {
        if (targetVideoPlayer != null && targetVideoPlayer.session != null)
        { SetStatus(targetVideoPlayer.session.StatusMessage); return; }
        SetStatus("视频加载失败，请检查播放器提示");
    }

    public void InitializePreview()
    {
        ready = false;
        favorites = new bool[titles.Length];
        favorites[6] = true;
        filtered = new int[titles.Length];
        queue = new int[128];
        requestedBy = new string[128];
        queueCount = 0;
        currentSong = -1; currentUser = "";
        genreFilter = -1; singerFilter = -1;
        favoritesOnly = false; accompanimentOnly = false; songPage = 0; queuePage = 0;
        if (searchInput != null) searchInput.text = "";
        if (urlInput != null) urlInput.text = "";
        volumeSlider.value = 0.9f;
        ready = true;
        SetStatus("本地预览 · 示例曲库");
        SearchChanged(); RefreshQueue(); RefreshNow(); ControlsChanged(); RefreshClockDisplay();
        if (runtimeStarted) { RefreshPlayerVolume(); RefreshPlayerNow(); }
    }

    public void TickClock()
    {
        RefreshClockDisplay();
        RefreshPlaybackHost();
        RefreshPlayerVolume();
        SendCustomEventDelayedSeconds(nameof(TickClock), 1f);
    }

    public void RefreshPlaybackHost()
    {
        if (hostLabel == null)
        {
            Transform label = transform.Find("PlaybackHost");
            if (label != null) hostLabel = label.GetComponent<TMP_Text>();
        }
        if (hostLabel == null) return;
        VRCPlayerApi owner = targetVideoPlayer != null && targetVideoPlayer.controller != null
            ? Networking.GetOwner(targetVideoPlayer.controller.gameObject) : null;
        string text = Ui("播放主机：") + (Utilities.IsValid(owner) ? owner.displayName : Ui("等待连接"));
        if (hostLabel.text != text) hostLabel.text = UiContentFor(hostLabel, text);
    }

    // Shared by the Udon clock and the editor-only preview. Reads the viewer's local system time.
    public void RefreshClockDisplay()
    {
        System.DateTime now = System.DateTime.Now;
        string date = now.ToString("yyyy/MM/dd");
        string time = now.ToString("HH:mm");
        string week = now.DayOfWeek.ToString();
        if (dateLabel != null && dateLabel.text != date) dateLabel.text = UiMessageFor(dateLabel, date);
        if (timeLabel != null && timeLabel.text != time) timeLabel.text = UiMessageFor(timeLabel, time);
        if (weekLabel != null && weekLabel.text != week) weekLabel.text = UiMessageFor(weekLabel, week);
    }

    public void SearchChanged()
    {
        if (!ready) return;
        songPage = 0;
        FilterSongs();
    }

    private void FilterSongs()
    {
        string query = searchInput == null ? "" : searchInput.text.Trim().ToLower();
        filteredCount = 0;
        for (int i = 0; i < titles.Length; i++)
        {
            if (genreFilter >= 0 && genres[i] != genreFilter) continue;
            if (singerFilter >= 0 && artists[i] != singerFilters[singerFilter]) continue;
            if (favoritesOnly && !favorites[i]) continue;
            if (accompanimentOnly && i != 29) continue;
            if (query.Length > 0 && !titles[i].ToLower().Contains(query) && !artists[i].ToLower().Contains(query)) continue;
            filtered[filteredCount++] = i;
        }
        songPage = Mathf.Clamp(songPage, 0, Mathf.Max(0, (filteredCount - 1) / 10));
        RefreshSongs(); RefreshFilters();
    }

    private void RefreshSongs()
    {
        if (songCountLabel != null) songCountLabel.text = UiMessageFor(songCountLabel, "共 " + filteredCount + " 首");
        songPageLabel.text = UiMessageFor(songPageLabel, (songPage + 1) + " / " + Mathf.Max(1, (filteredCount + 9) / 10));
        songPrevious.interactable = songPage > 0;
        songNext.interactable = (songPage + 1) * 10 < filteredCount;
        emptyLabel.gameObject.SetActive(filteredCount == 0);
        Reveal(emptyLabel.gameObject, filteredCount == 0 ? "preview-empty" : "", 0);
        for (int row = 0; row < songRows.Length; row++)
        {
            int slot = songPage * 10 + row;
            bool active = slot < filteredCount;
            songRows[row].SetActive(active);
            if (!active) { Reveal(songRows[row], "", row); continue; }
            int song = filtered[slot];
            Reveal(songRows[row], "preview:" + song, row);
            songNumbers[row].text = UiMessageFor(songNumbers[row], (slot + 1).ToString("00"));
            songTitles[row].text = UiContentFor(songTitles[row], titles[song]);
            songArtists[row].text = UiContentFor(songArtists[row], artists[song] + " · " + genreNames[genres[song]]);
            favoriteLabels[row].text = UiMessageFor(favoriteLabels[row], favorites[song] ? "★" : "☆");
            Paint(favoriteLabels[row], favorites[song] ? accent : dimColor);
        }
    }

    private void RefreshFilters()
    {
        for (int i = 0; i < filterImages.Length; i++)
        {
            if (filterImages[i] == null || filterLabels[i] == null) continue;
            bool selected = false;
            if (i < 6) selected = genreFilter == i;
            else if (i == 6) selected = favoritesOnly;
            else if (i == 12) selected = accompanimentOnly;
            else if (i >= 13) selected = singerFilter == i - 13;
            Paint(filterImages[i], selected ? accent : panelColor);
            Paint(filterLabels[i], selected ? accentInk : dimColor);
        }
    }

    private void SelectFilter(int index)
    {
        if (!ready) return;
        if (index < 6)
        {
            genreFilter = genreFilter == index ? -1 : index;
            singerFilter = -1; accompanimentOnly = false;
        }
        else if (index == 6) favoritesOnly = !favoritesOnly;
        else if (index == 12) { accompanimentOnly = !accompanimentOnly; genreFilter = -1; singerFilter = -1; }
        else if (index >= 13)
        {
            singerFilter = singerFilter == index - 13 ? -1 : index - 13;
            genreFilter = -1; accompanimentOnly = false;
        }
        songPage = 0; FilterSongs();
    }

    public void ResetSearch()
    {
        if (!ready) return;
        genreFilter = -1; singerFilter = -1;
        favoritesOnly = false; accompanimentOnly = false;
        ready = false; if (searchInput != null) searchInput.text = ""; ready = true; SearchChanged();
        SetStatus("已重置筛选");
    }

    public void PreviousSongs() { if (ready && songPage > 0) { songPage--; RefreshSongs(); } }
    public void NextSongs() { if (ready && (songPage + 1) * 10 < filteredCount) { songPage++; RefreshSongs(); } }
    public void PreviousQueue() { if (ready && queuePage > 0) { queuePage--; RefreshQueue(); } }
    public void NextQueue() { if (ready && (queuePage + 1) * queueRows.Length < queueCount) { queuePage++; RefreshQueue(); } }

    private void AddRow(int row)
    {
        if (!ready || songPage * 10 + row >= filteredCount) return;
        AddSong(filtered[songPage * 10 + row]);
    }
    private void FavoriteRow(int row)
    {
        if (!ready || songPage * 10 + row >= filteredCount) return;
        int song = filtered[songPage * 10 + row];
        favorites[song] = !favorites[song];
        SetStatus(favorites[song] ? "已加入收藏" : "已取消收藏");
        FilterSongs();
    }
    private void AddSong(int song)
    {
        if (queueCount >= queue.Length) { SetStatus("队列已满，请先移除歌曲"); return; }
        queue[queueCount] = song;
        requestedBy[queueCount] = Utilities.IsValid(Networking.LocalPlayer) ? Networking.LocalPlayer.displayName : "我";
        queueCount++;
        RefreshQueue(); SetStatus("已点歌 · " + titles[song]);
    }
    public void RandomSong()
    {
        if (!ready) return;
        if (filteredCount == 0) { SetStatus("当前筛选没有歌曲"); return; }
        AddSong(filtered[Random.Range(0, filteredCount)]);
    }

    private void RefreshQueue()
    {
        int rows = queueRows.Length;
        queuePage = Mathf.Clamp(queuePage, 0, Mathf.Max(0, (queueCount - 1) / rows));
        queueCountLabel.text = UiMessageFor(queueCountLabel, "共 " + (queueCount + (currentSong >= 0 ? 1 : 0)) + " 首");
        queuePageLabel.text = UiMessageFor(queuePageLabel, (queuePage + 1) + " / " + Mathf.Max(1, (queueCount + rows - 1) / rows));
        queuePrevious.interactable = queuePage > 0;
        queueNext.interactable = (queuePage + 1) * rows < queueCount;
        for (int row = 0; row < rows; row++)
        {
            int slot = queuePage * rows + row;
            bool active = slot < queueCount;
            queueRows[row].SetActive(active);
            if (!active) { Reveal(queueRows[row], "", row); continue; }
            int song = queue[slot];
            Reveal(queueRows[row], "preview:" + song + "|" + requestedBy[slot], row);
            queueNumbers[row].text = UiMessageFor(queueNumbers[row], slot == 0 ? "下一首" : slot.ToString());
            queueUsers[row].text = UiContentFor(queueUsers[row], "[" + requestedBy[slot] + "]");
            queueTitles[row].text = UiContentFor(queueTitles[row], titles[song] + " — " + artists[song]);
            Paint(queueImages[row], slot == 0 ? nextRowColor : panelColor);
            queueUpButtons[row].interactable = slot > 0;
        }
    }

    private void MoveRow(int row, int step)
    {
        if (!ready) return;
        int slot = queuePage * queueRows.Length + row;
        int other = slot + step;
        if (slot < 0 || slot >= queueCount || other < 0 || other >= queueCount) return;
        int song = queue[slot]; string user = requestedBy[slot];
        queue[slot] = queue[other]; requestedBy[slot] = requestedBy[other];
        queue[other] = song; requestedBy[other] = user;
        RefreshQueue();
    }
    private void RemoveRow(int row)
    {
        if (!ready) return;
        int slot = queuePage * queueRows.Length + row;
        if (slot >= queueCount) return;
        RemoveAt(slot); RefreshQueue(); SetStatus("已从队列移除");
    }
    private void RemoveAt(int slot)
    {
        for (int i = slot; i < queueCount - 1; i++) { queue[i] = queue[i + 1]; requestedBy[i] = requestedBy[i + 1]; }
        queueCount--;
        queue[queueCount] = 0; requestedBy[queueCount] = "";
    }
    public void SkipSong()
    {
        if (!ready) return;
        if (runtimeStarted && onlineQueue != null) { onlineQueue.SkipSong(); return; }
        if (runtimeStarted) { SkipPlayerVideo(); return; }
        if (queueCount == 0) { currentSong = -1; currentUser = ""; }
        else { currentSong = queue[0]; currentUser = requestedBy[0]; RemoveAt(0); }
        RefreshNow(); RefreshQueue(); SetStatus("已切换预览曲目");
    }

    private void SkipPlayerVideo()
    {
        if (onlineQueue != null) { onlineQueue.SkipSong(); return; }
        if (targetVideoPlayer == null) { SetStatus("未连接播放器"); return; }
        if (!targetVideoPlayer.AcquireControl()) { SetStatus("播放器暂时不可控制，请稍后重试"); return; }
        targetVideoPlayer.StopVideo();
        SetStatus("已结束当前播放 · 暂无下一首");
    }
    private void RefreshNow()
    {
        Reveal(nowTitle.gameObject, "preview:" + currentSong, 0);
        Reveal(nowArtist.gameObject, "preview:" + currentSong + "|" + currentUser, 1);
        nowTitle.text = currentSong < 0 ? UiMessageFor(nowTitle, "暂无歌曲") : UiContentFor(nowTitle, titles[currentSong] + " — " + artists[currentSong]);
        nowArtist.text = currentSong < 0 ? UiContentFor(nowArtist, "") : UiContentFor(nowArtist, "[" + currentUser + "]");
    }
    public void ControlsChanged()
    {
        if (!ready) return;
        if (volumeLabel != null) volumeLabel.text = UiMessageFor(volumeLabel, Mathf.RoundToInt(volumeSlider.value * 100f) + "%");
    }
    public void ResyncPreview()
    {
        if (!ready) return;
        if (!runtimeStarted) { SetStatus("预览模式，无需重新同步"); return; }
        if (targetVideoPlayer == null) { SetStatus("未连接播放器"); return; }
        VRCUrl url = targetVideoPlayer.GetCurrentURL();
        if (url == null || string.IsNullOrEmpty(url.Get())) { SetStatus("暂无可同步的视频"); return; }
        // Reload only this client's media through YamaPlayer.
        targetVideoPlayer.Reload();
    }
    public void UrlSubmitted()
    {
        if (!ready) return;
        if (urlInput == null) return;
        string value = urlInput.text.Trim();
        if (value.Length == 0) return;
        bool valid = value.StartsWith("https://") || value.StartsWith("http://") || (value.StartsWith("BV") && value.Length == 12);
        SetStatus(valid ? "已输入 · 播放服务暂未接入" : "请输入 http(s) URL 或 12 位 BV 号");
    }
    public void SetStatus(string message) { ShowStatusFrom(this, message); }

    public void ShowStatusFrom(UdonSharpBehaviour source, string message)
    {
        if (room888 != null) { room888.SetStatusFrom(source, message); return; }
        if (statusLabel == null || (message == "" && statusSource != source)) return;
        statusSource = message == "" ? null : source;
        statusLabel.text = UiMessageFor(statusLabel, message);
        Reveal(statusLabel.gameObject, message, 0);
    }
    public void Add0() { AddRow(0); }
    public void Favorite0() { FavoriteRow(0); }
    public void Add1() { AddRow(1); }
    public void Favorite1() { FavoriteRow(1); }
    public void Add2() { AddRow(2); }
    public void Favorite2() { FavoriteRow(2); }
    public void Add3() { AddRow(3); }
    public void Favorite3() { FavoriteRow(3); }
    public void Add4() { AddRow(4); }
    public void Favorite4() { FavoriteRow(4); }
    public void Add5() { AddRow(5); }
    public void Favorite5() { FavoriteRow(5); }
    public void Add6() { AddRow(6); }
    public void Favorite6() { FavoriteRow(6); }
    public void Add7() { AddRow(7); }
    public void Favorite7() { FavoriteRow(7); }
    public void Add8() { AddRow(8); }
    public void Favorite8() { FavoriteRow(8); }
    public void Add9() { AddRow(9); }
    public void Favorite9() { FavoriteRow(9); }
    public void Up0() { MoveRow(0, -1); }
    public void Remove0() { RemoveRow(0); }
    public void Up1() { MoveRow(1, -1); }
    public void Remove1() { RemoveRow(1); }
    public void Up2() { MoveRow(2, -1); }
    public void Remove2() { RemoveRow(2); }
    public void Up3() { MoveRow(3, -1); }
    public void Remove3() { RemoveRow(3); }
    public void Up4() { MoveRow(4, -1); }
    public void Remove4() { RemoveRow(4); }
    public void Up5() { MoveRow(5, -1); }
    public void Remove5() { RemoveRow(5); }
    public void Up6() { MoveRow(6, -1); }
    public void Remove6() { RemoveRow(6); }
    public void Up7() { MoveRow(7, -1); }
    public void Remove7() { RemoveRow(7); }
    public void Up8() { MoveRow(8, -1); }
    public void Remove8() { RemoveRow(8); }
    public void Up9() { MoveRow(9, -1); }
    public void Remove9() { RemoveRow(9); }
    public void Up10() { MoveRow(10, -1); }
    public void Remove10() { RemoveRow(10); }
    public void Filter0() { SelectFilter(0); }
    public void Filter1() { SelectFilter(1); }
    public void Filter2() { SelectFilter(2); }
    public void Filter3() { SelectFilter(3); }
    public void Filter4() { SelectFilter(4); }
    public void Filter5() { SelectFilter(5); }
    public void Filter6() { SelectFilter(6); }
    public void Filter12() { SelectFilter(12); }
    public void Filter13() { SelectFilter(13); }
    public void Filter14() { SelectFilter(14); }
    public void Filter15() { SelectFilter(15); }
    public void Filter16() { SelectFilter(16); }
    public void Filter17() { SelectFilter(17); }
}
