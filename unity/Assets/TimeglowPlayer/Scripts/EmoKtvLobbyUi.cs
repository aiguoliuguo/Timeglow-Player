using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using VRC.SDK3.Data;

// Shared presentation; mode and playback commands go through the existing authoritative session.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvLobbyUi : UdonSharpBehaviour
{
    public const int SongsPerPage = 8;
    public const float SongRowPitch = 70f;
    public EmoKtvPanel panel;
    public EmoKtvLibrary library;
    public EmoKtvSessionController session;
    public EmoKtvVideoPlayer player;
    public EmoKtvPlaylist playlist;
    public EmoKtvLobbyFunctions functions;
    public EmoHome888.EmoKtvKeyboard sharedKeyboard;
    public TMP_InputField movieKeyboardDraft;
    public TMP_Text movieKeyboardLabel, moviePcLabel;
    public RectTransform movieKeyboardAnchor;
    private bool editingMovieKeyboard;
    private int movieKeyboardMode;
    public GameObject songView, movieView, directView, chartGallery, searchTools, providerTools, recommendTools;
    public GameObject movieNavigation, playlistTab, partsTab, queueBody, currentView, partsView, playlistView;
    public GameObject playlistOverlay;
    public Image[] navigationImages, modeImages, rightTabImages;
    public TMP_Text[] navigationLabels, modeLabels, rightTabLabels;
    public TMP_Text pageTitle, currentArtist, currentStatus, waitingCount;
    public TMP_Text[] queueArtists, nextHints;
    public Text elapsedText, durationText, volumeText;
    public Color idle = new Color32(34, 42, 50, 255);
    public Color navigationIdle = new Color32(34, 42, 50, 255);
    public Color selected = new Color32(45, 72, 96, 255);
    public Color ink = new Color32(242, 244, 248, 255);
    public Color accent = new Color32(144, 200, 255, 255);
    private int source, rightTab;
    private bool comprehensive;
    private float refreshAt;
    private bool running;
    private bool currentTitleLayoutReady, currentTitleHasCurrent, localizationSynced;
    private void Start() { running = true; ApplyPage(); RefreshPresentation(); }

    private Button[] modeButtons;

    private void RefreshModePermissions()
    {
        if (modeImages == null) return;
        if (modeButtons == null || modeButtons.Length != modeImages.Length)
            modeButtons = new Button[modeImages.Length];
        bool allowed = !running || (session != null && session.HasSnapshot && session.CanRequestLobbyMode);
        for (int i = 0; i < modeImages.Length; i++)
        {
            if (modeButtons[i] == null && modeImages[i] != null)
                modeButtons[i] = modeImages[i].GetComponent<Button>();
            if (modeButtons[i] != null) modeButtons[i].interactable = allowed;
        }
    }
    private void OnEnable() { refreshAt = 0f; }

    private void LateUpdate()
    {
        if (Time.unscaledTime < refreshAt) return;
        refreshAt = Time.unscaledTime + .12f;
        if (session != null && session.HasSnapshot && comprehensive != (session.LobbyMode == 1)) ModeChanged();
        RefreshPresentation();
    }

    public void Ktv() { if (running) { if (session != null) session.RequestLobbyMode(0); return; } comprehensive = false; if (source == 3) source = 0; rightTab = 0; ApplyPage(); }
    public void Comprehensive() { if (running) { if (session != null) session.RequestLobbyMode(1); return; } comprehensive = true; ApplyPage(); }

    public void ModeChanged()
    {
        comprehensive = session != null && session.LobbyMode == 1;
        if (!comprehensive && source == 3) source = 0;
        rightTab = 0;
        if (library != null) library.CancelLobbyWork();
        if (playlist != null) playlist.CancelLobbyWork();
        if (functions != null) functions.CancelLobbyWork();
        ApplyPage();
        if (running) RefreshPresentation();
    }
    public void Songs() { source = 0; ApplyPage(); }
    public void Bilibili() { source = 1; ApplyPage(); }
    public void Direct() { source = 2; ApplyPage(); }
    public void Movies() { if (!comprehensive) return; source = 3; ApplyPage(); }
    public void Favorites() { source = 4; ApplyPage(); }
    public void Kugou() { source = 0; if (library != null && library.searchProvider != 0) library.SourceKugou(); ApplyPage(); }
    public void Netease() { source = 0; if (library != null && library.searchProvider != 1) library.SourceNetease(); ApplyPage(); }
    public void SearchResults() { ApplyPage(); }
    public int NavigationSource() { return source==2?3:source==3?4:source==4?0:source; }
    public bool IsFavoritesPage() { return source==4; }
    public bool ShowingNeteaseHome() { return source == 0 && library != null && library.NeteaseChartHome() && (functions == null || !functions.ShowingSleepAll()); }
    public bool ShowingNeteaseSleepAll() { return source == 0 && functions != null && functions.ShowingSleepAll(); }

    public void OpenMovieKeyboard()
    {
        if (source != 3 || sharedKeyboard == null || movieKeyboardDraft == null) return;
        if (functions != null && functions.nativeBili != null) functions.nativeBili.DismissInternalKeyboard();
        editingMovieKeyboard = true;
        sharedKeyboard.OpenForInput(movieKeyboardDraft, this, movieKeyboardMode, "", 3);
        sharedKeyboard.DockTo(movieKeyboardAnchor);
    }

    public void RefreshKeyboardComposition()
    {
        if (!editingMovieKeyboard || sharedKeyboard == null || sharedKeyboard.targetInput != movieKeyboardDraft) return;
        movieKeyboardMode = sharedKeyboard.GetInputMode();
        string text = movieKeyboardDraft.text + sharedKeyboard.GetDisplay();
        if (movieKeyboardLabel != null) movieKeyboardLabel.text = text == "" ? "影片名称或关键词" : text;
        if (moviePcLabel != null) moviePcLabel.text = text == "" ? "影片名称或关键词" : text;
    }

    public void SubmitInternalKeyboard()
    {
        if (!editingMovieKeyboard || sharedKeyboard == null || sharedKeyboard.GetComposition() != "") return;
        DismissInternalKeyboard();
    }

    public void DismissInternalKeyboard()
    {
        if (!editingMovieKeyboard) return;
        if (sharedKeyboard != null && sharedKeyboard.targetInput == movieKeyboardDraft)
        {
            movieKeyboardMode = sharedKeyboard.GetInputMode();
            sharedKeyboard.ClearContext(3);
            sharedKeyboard.Close();
        }
        editingMovieKeyboard = false;
        string text = movieKeyboardDraft == null ? "" : movieKeyboardDraft.text;
        if (movieKeyboardLabel != null) movieKeyboardLabel.text = text == "" ? "影片名称或关键词" : text;
        if (moviePcLabel != null) moviePcLabel.text = text == "" ? "影片名称或关键词" : text;
    }

    public void ResetMovieKeyboard()
    {
        if (movieKeyboardDraft != null) movieKeyboardDraft.SetTextWithoutNotify("");
        if (sharedKeyboard != null && sharedKeyboard.targetInput == movieKeyboardDraft) sharedKeyboard.ClearContext(3);
        RefreshKeyboardComposition();
        if (!editingMovieKeyboard)
        {
            if (movieKeyboardLabel != null) movieKeyboardLabel.text = "影片名称或关键词";
            if (moviePcLabel != null) moviePcLabel.text = "影片名称或关键词";
        }
    }
    public void Waiting() { rightTab = 0; ApplyRightTab(); if (running) RefreshPresentation(); }
    public void Parts()
    {
        if (!comprehensive) return;
        rightTab = 1;
        ApplyRightTab();
        if (functions != null) functions.RefreshParts();
    }
    public void Playlists() { if (comprehensive) { rightTab = 2; ApplyRightTab(); } }

    private void ApplyPage()
    {
        if (source != 3 && editingMovieKeyboard) DismissInternalKeyboard();
        if (source != 0 && source != 1 && functions != null && functions.nativeBili != null) functions.nativeBili.DismissInternalKeyboard();
        bool songs = source == 0 || source == 4;
        bool showCharts = ShowingNeteaseHome();
        bool showSleepAll = ShowingNeteaseSleepAll();
        bool hideSongList = showCharts || showSleepAll;
        if (functions != null && library != null) functions.SongPageChanged();
        if (songView != null) songView.SetActive(songs);
        if (movieView != null) movieView.SetActive(source == 3 && comprehensive);
        if (directView != null) directView.SetActive(source == 2);
        if (functions != null)
        {
            if (source == 3 && comprehensive) functions.OpenMoviePage(); else functions.CloseMoviePage();
            if (source == 1) functions.OpenBiliPage(); else functions.CloseBiliPage();
            if (functions.sleepAllPage != null) functions.sleepAllPage.SetActive(showSleepAll);
        }
        bool showRecommend = source == 0 && library != null && library.IsRecommendView();
        if (chartGallery != null) chartGallery.SetActive(source == 0 && showCharts);
        if (providerTools != null) providerTools.SetActive(source == 0 && !showSleepAll);
        if (searchTools != null) searchTools.SetActive(source == 0 && !showSleepAll && !showRecommend);
        if (recommendTools != null) recommendTools.SetActive(showRecommend && !showSleepAll);
        if (panel != null)
        {
            for (int i = 0; i < panel.songRows.Length; i++)
            {
                RectTransform row = (RectTransform)panel.songRows[i].transform;
                row.anchoredPosition = new Vector2(24, -(source == 4 ? 15 + i * SongRowPitch : 152 + i * SongRowPitch));
                if (hideSongList && source == 0) panel.songRows[i].SetActive(false);
            }
            if (panel.songPrevious != null) panel.songPrevious.gameObject.SetActive(songs && !hideSongList);
            if (panel.songNext != null) panel.songNext.gameObject.SetActive(songs && !hideSongList);
            if (panel.songPageLabel != null) panel.songPageLabel.gameObject.SetActive(songs && !hideSongList);
        }
        if (movieNavigation != null) movieNavigation.SetActive(comprehensive);
        if (playlistTab != null) playlistTab.SetActive(comprehensive);
        if (partsTab != null) partsTab.SetActive(comprehensive);
        int visibleNavigation = 0;
        for (int i = 0; navigationImages != null && i < navigationImages.Length; i++)
        {
            if (i == 3 && !comprehensive || navigationImages[i] == null) continue;
            ((RectTransform)((Component)navigationImages[i]).transform).anchoredPosition = new Vector2(10, -(24 + visibleNavigation * 112));
            visibleNavigation++;
        }
        if (rightTabImages != null && rightTabImages.Length > 0 && rightTabImages[0] != null)
            ((RectTransform)((Component)rightTabImages[0]).transform).sizeDelta = new Vector2(comprehensive ? 158 : 492, 42);
        if (rightTabLabels != null && rightTabLabels.Length > 0 && rightTabLabels[0] != null)
            ((RectTransform)((Component)rightTabLabels[0]).transform).sizeDelta = new Vector2(comprehensive ? 142 : 476, 42);
        if (pageTitle != null) pageTitle.gameObject.SetActive(functions == null || functions.nativeBili == null);
        if (pageTitle != null) pageTitle.text = source == 1 ? "B站" : source == 2 ? "直链" : source == 3 ? "影视" : source == 4 ? "收藏" : "歌曲";
        for (int i = 0; navigationImages != null && i < navigationImages.Length; i++)
        {
            if (navigationImages[i] != null) navigationImages[i].color = source == i ? selected : navigationIdle;
            if (navigationLabels != null && i < navigationLabels.Length && navigationLabels[i] != null)
                navigationLabels[i].color = source == i ? accent : ink;
        }
        for (int i = 0; modeImages != null && i < modeImages.Length; i++)
        {
            bool picked = comprehensive ? i == 1 : i == 0;
            if (modeImages[i] != null) modeImages[i].color = picked ? selected : idle;
            if (modeLabels != null && i < modeLabels.Length && modeLabels[i] != null) modeLabels[i].color = picked ? accent : ink;
        }
        ApplyRightTab();
        if(functions!=null&&functions.nativeBili!=null)functions.nativeBili.RefreshBreadcrumb();
    }

    private void ApplyRightTab()
    {
        if (!comprehensive) rightTab = 0;
        if (rightTab != 0 && panel != null)
            for (int i = 0; i < panel.queueRows.Length; i++) panel.queueRows[i].SetActive(false);
        if (queueBody != null) queueBody.SetActive(rightTab == 0);
        if (currentView != null) currentView.SetActive(rightTab == 0);
        if (panel != null)
        {
            if (panel.queuePrevious != null) panel.queuePrevious.gameObject.SetActive(rightTab == 0);
            if (panel.queueNext != null) panel.queueNext.gameObject.SetActive(rightTab == 0);
            if (panel.queuePageLabel != null) panel.queuePageLabel.gameObject.SetActive(rightTab == 0);
        }
        if (partsView != null) partsView.SetActive(rightTab == 1);
        if (playlistView != null) playlistView.SetActive(rightTab == 2 && comprehensive);
        if (playlist != null && playlist.embedded) { if (rightTab == 2 && comprehensive) playlist.Open(); else playlist.Close(); }
        for (int i = 0; rightTabImages != null && i < rightTabImages.Length; i++)
        {
            if (rightTabImages[i] != null) rightTabImages[i].color = i == rightTab ? selected : idle;
            if (rightTabLabels != null && i < rightTabLabels.Length && rightTabLabels[i] != null) rightTabLabels[i].color = i == rightTab ? accent : ink;
        }
    }

    private string Value(DataDictionary data, string key)
    {
        DataToken token;
        return data != null && data.TryGetValue(key, TokenType.String, out token) ? token.String : "";
    }

    private int Number(DataDictionary data, string key)
    {
        DataToken token;
        if (data == null || !data.TryGetValue(key, out token)) return 0;
        return token.TokenType == TokenType.Int ? token.Int : token.TokenType == TokenType.Double ? (int)token.Double : 0;
    }

    private void SetText(TMP_Text label, string text)
    {
        if (label != null && label.text != text) label.text = text;
    }

    private void ReleaseQueueLocalization()
    {
        if (localizationSynced || !running || panel == null || panel.localization == null) return;
        localizationSynced = true;
        EmoKtvLanguage loc = panel.localization;
        if (panel.nowTitle != null) loc.Content(panel.nowTitle, panel.nowTitle.text);
        if (panel.nowArtist != null) loc.Content(panel.nowArtist, panel.nowArtist.text);
        if (waitingCount != null) loc.Content(waitingCount, waitingCount.text);
        if (panel.queuePageLabel != null) loc.Content(panel.queuePageLabel, panel.queuePageLabel.text);
        if (panel.onlineQueue != null && panel.onlineQueue.currentSourceLabel != null)
            loc.Content(panel.onlineQueue.currentSourceLabel, panel.onlineQueue.currentSourceLabel.text);
        if (panel.queueNumbers != null)
            for (int i = 0; i < panel.queueNumbers.Length; i++) if (panel.queueNumbers[i] != null) loc.Content(panel.queueNumbers[i], panel.queueNumbers[i].text);
        if (panel.queueUsers != null)
            for (int i = 0; i < panel.queueUsers.Length; i++) if (panel.queueUsers[i] != null) loc.Content(panel.queueUsers[i], panel.queueUsers[i].text);
        if (panel.queueTitles != null)
            for (int i = 0; i < panel.queueTitles.Length; i++) if (panel.queueTitles[i] != null) loc.Content(panel.queueTitles[i], panel.queueTitles[i].text);
        if (panel.onlineQueue != null && panel.onlineQueue.sourceLabels != null)
            for (int i = 0; i < panel.onlineQueue.sourceLabels.Length; i++) if (panel.onlineQueue.sourceLabels[i] != null) loc.Content(panel.onlineQueue.sourceLabels[i], panel.onlineQueue.sourceLabels[i].text);
    }

    private void PaintSource(TMP_Text label, string id)
    {
        if (label == null) return;
        bool present = id != "", netease = id.StartsWith("ne:");
        SetText(label, !present ? "" : netease ? "易" : id.StartsWith("kg:") || id.StartsWith("hash:") ? "酷" : id.StartsWith("bili") ? "B" : id.StartsWith("movie:") ? "影" : "链");
        label.color = netease ? new Color(.96f, .61f, .72f, 1) : accent;
        Transform badge = ((Component)label).transform.parent;
        Image face = badge.GetComponent<Image>();
        if (face != null) face.color = netease ? new Color(.38f, .20f, .28f, 1) : new Color(.14f, .28f, .38f, 1);
        badge.gameObject.SetActive(present); label.gameObject.SetActive(present);
    }

    public void ApplyCurrentTitleLayout(bool hasCurrent)
    {
        if (panel == null || panel.nowTitle == null || currentView == null) return;
        var title = (RectTransform)((Component)panel.nowTitle).transform;
        var viewport = (RectTransform)title.parent;
        var card = (RectTransform)currentView.transform;
        viewport.anchorMin = viewport.anchorMax = viewport.pivot = new Vector2(0, 1);
        viewport.anchoredPosition = hasCurrent ? new Vector2(136, -14) : Vector2.zero;
        viewport.sizeDelta = hasCurrent ? new Vector2(256, 40) : new Vector2(card.rect.width, card.rect.height);
        // Vertical stretch keeps the existing marquee compatible with both layouts.
        title.anchorMin = Vector2.zero; title.anchorMax = new Vector2(0, 1);
        title.pivot = new Vector2(0, .5f);
        title.anchoredPosition = Vector2.zero;
        title.sizeDelta = new Vector2(viewport.rect.width, 0);
        panel.nowTitle.alignment = hasCurrent ? TextAlignmentOptions.TopLeft : TextAlignmentOptions.Center;
        currentTitleLayoutReady = true; currentTitleHasCurrent = hasCurrent;
    }

    public void RefreshPresentation()
    {
        RefreshModePermissions();
        if (panel == null || session == null) return;
        ReleaseQueueLocalization();
        if(functions!=null&&functions.nativeBili!=null)functions.nativeBili.RefreshBreadcrumb();
        DataDictionary current = session.Current;
        DataList waiting = session.Waiting;
        int waitingTotal = waiting != null ? waiting.Count : 0;
        string currentId = Value(current, "id");
        string currentTitle = Value(current, "title");
        bool hasCurrent = currentId != "";
        if (!currentTitleLayoutReady || currentTitleHasCurrent != hasCurrent) ApplyCurrentTitleLayout(hasCurrent);
        if (panel.onlineQueue != null) PaintSource(panel.onlineQueue.currentSourceLabel, currentId);
        if (running)
        {
            string currentKey = Number(current, "uid") + "|" + currentId + "|" + currentTitle;
            if (panel.nowTitle != null) panel.Reveal(panel.nowTitle.gameObject, currentKey, 0);
            if (panel.nowArtist != null) panel.Reveal(panel.nowArtist.gameObject, currentKey, 1);
        }
        SetText(panel.nowTitle, hasCurrent ? currentTitle : "暂无播放");
        SetText(panel.nowArtist, hasCurrent ? "[" + Value(current, "user") + "]" : "");
        SetText(currentArtist, hasCurrent ? Value(current, "artist") : "");
        SetText(currentStatus, !hasCurrent ? "空闲" : player != null && player.IsPaused() ? "已暂停" : "正在播放");
        SetText(waitingCount, waitingTotal + " 项待播");
        int rows = panel.queueRows != null ? panel.queueRows.Length : 0;
        int pages = rows > 0 ? Mathf.Max(1, (waitingTotal + rows - 1) / rows) : 1;
        int page = panel.onlineQueue != null ? panel.onlineQueue.CurrentPage() : 0;
        page = Mathf.Clamp(page, 0, pages - 1);
        SetText(panel.queuePageLabel, (page + 1) + " / " + pages);
        if (panel.queuePrevious != null) panel.queuePrevious.interactable = page > 0;
        if (panel.queueNext != null) panel.queueNext.interactable = page + 1 < pages;
        for (int i = 0; i < rows; i++)
        {
            int at = page * rows + i;
            bool active = rightTab == 0 && at < waitingTotal;
            panel.queueRows[i].SetActive(active);
            if (panel.onlineQueue != null && panel.onlineQueue.favoriteButtons != null && i < panel.onlineQueue.favoriteButtons.Length && panel.onlineQueue.favoriteButtons[i] != null)
                panel.onlineQueue.favoriteButtons[i].gameObject.SetActive(false);
            if (panel.queueImages != null && i < panel.queueImages.Length && panel.queueImages[i] != null && panel.queueImages[i].color.a != 0f)
                panel.queueImages[i].color = Color.clear;
            if (!active)
            {
                if (running) panel.Reveal(panel.queueRows[i], "", i);
                continue;
            }
            DataDictionary row = waiting[at].DataDictionary;
            string title = Value(row, "title");
            if (running) panel.Reveal(panel.queueRows[i], Number(row, "uid") + "|" + title, i);
            if (panel.onlineQueue != null && panel.onlineQueue.sourceLabels != null && i < panel.onlineQueue.sourceLabels.Length)
                PaintSource(panel.onlineQueue.sourceLabels[i], Value(row, "id"));
            if (panel.queueTitles != null && i < panel.queueTitles.Length) SetText(panel.queueTitles[i], title);
            if (panel.queueUsers != null && i < panel.queueUsers.Length) SetText(panel.queueUsers[i], "[" + Value(row, "user") + "]");
            if (panel.queueNumbers != null && i < panel.queueNumbers.Length) SetText(panel.queueNumbers[i], (at + 1).ToString("00"));
            if (queueArtists != null && i < queueArtists.Length) SetText(queueArtists[i], Value(row, "artist"));
            if (nextHints != null && i < nextHints.Length) SetText(nextHints[i], at == 0 ? "下一首" : "");
            if (panel.queueUpButtons != null && i < panel.queueUpButtons.Length && panel.queueUpButtons[i] != null)
            {
                panel.queueUpButtons[i].interactable = at > 0;
                panel.queueUpButtons[i].gameObject.SetActive(at > 0);
            }
        }
        if (ShowingNeteaseHome() || ShowingNeteaseSleepAll())
        {
            for (int i = 0; i < panel.songRows.Length; i++) panel.songRows[i].SetActive(false);
            if (panel.emptyLabel != null) panel.emptyLabel.gameObject.SetActive(false);
        }
        if (player == null) return;
        if (elapsedText != null) elapsedText.text = FormatTime(player.GetPublicTime());
        if (durationText != null) durationText.text = player.IsLive() ? "直播" : FormatTime(player.GetDuration());
        if (volumeText != null) volumeText.text = Mathf.RoundToInt(player.GetVolume() * 100) + "%";
    }

    private string FormatTime(float value)
    {
        int seconds = Mathf.Max(0, Mathf.FloorToInt(value));
        return (seconds / 60).ToString("00") + ":" + (seconds % 60).ToString("00");
    }

}
