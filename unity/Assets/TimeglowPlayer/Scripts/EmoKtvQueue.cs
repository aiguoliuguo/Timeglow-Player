using UdonSharp;
using UnityEngine;
using TMPro;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.SDK3.Data;

// UI/legacy button facade only. The Session owns every shared mutation.
[DefaultExecutionOrder(40)]
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvQueue : UdonSharpBehaviour
{
    public EmoKtvLanguage localization;
    private string Ui(string key) { return localization==null?key:localization.Get(key); }
    private string UiMessageFor(Component target,string text) { return localization==null?text:localization.TrackMessage(target,text); }

    public EmoKtvPanel panel;
    public EmoKtvVideoPlayer player;
    public EmoKtvSessionController session;
    public EmoKtvLibrary library;
    public EmoKtvPlaylist playlistView;
    public Button[] favoriteButtons;
    public TMP_Text[] favoriteLabels;
    public Button currentFavoriteButton;
    public TMP_Text currentFavoriteLabel;
    public TMP_Text[] sourceLabels;
    public TMP_Text currentSourceLabel;
    // Migration source only; the installer empties this serialized table.
    [HideInInspector] public VRCUrl[] playUrls;
    public VRCUrl[] PlayUrls
    {
        get { return session != null && session.urlPool != null ? session.urlPool.catalog.audioUrls : session != null ? session.playUrls : playUrls; }
        set { if (session != null) session.playUrls = value; else playUrls = value; }
    }
    private DataList waiting;
    private DataDictionary current;
    private int page;
    private bool initialized;

    // Local UI animation only; no network events or per-frame text measurement.
    private TMP_Text[] marqueeLabels;
    private RectTransform[] marqueeRects;
    private RectTransform[] marqueeViews;
    private string[] marqueeText;
    private int[] marqueeIds;
    private float[] marqueeWidths;
    private float[] marqueeDistances;
    private float[] marqueeElapsed;
    private const float MarqueePause = 1.5f;
    private const float MarqueeSpeed = 24f;

    private void EnsureMarquees()
    {
        if (marqueeLabels != null || panel == null || panel.queueTitles == null) return;
        int rows = panel.queueTitles.Length;
        int count = rows * 2 + 2;
        marqueeLabels = new TMP_Text[count];
        marqueeRects = new RectTransform[count];
        marqueeViews = new RectTransform[count];
        marqueeText = new string[count];
        marqueeIds = new int[count];
        marqueeWidths = new float[count];
        marqueeDistances = new float[count];
        marqueeElapsed = new float[count];
        for (int i = 0; i < count; i++)
        {
            TMP_Text label = i == 0 ? panel.nowTitle : i == count - 1 ? panel.nowArtist :
                i <= rows ? panel.queueTitles[i - 1] : panel.queueUsers[i - rows - 1];
            if (label == null) continue;
            RectTransform rect = (RectTransform)((Component)label).transform;
            if (rect.parent.name != "TitleViewport" && rect.parent.name != "ArtistViewport" && rect.parent.name != "RequesterViewport") continue;
            marqueeLabels[i] = label;
            marqueeRects[i] = rect;
            marqueeViews[i] = (RectTransform)rect.parent;
        }
    }

    private void ResetMarquee(int index, int id)
    {
        EnsureMarquees();
        if (marqueeLabels == null || marqueeIds[index] == id) return;
        marqueeIds[index] = id;
        marqueeText[index] = null;
        marqueeElapsed[index] = 0f;
        if (marqueeRects[index] != null) marqueeRects[index].anchoredPosition = Vector2.zero;
    }

    private void ResetQueueMarquees()
    {
        EnsureMarquees();
        if (marqueeLabels == null) return;
        for (int i = 1; i < marqueeLabels.Length - 1; i++)
        {
            marqueeText[i] = null;
            marqueeElapsed[i] = 0f;
            if (marqueeRects[i] != null) marqueeRects[i].anchoredPosition = Vector2.zero;
        }
    }

    private void LateUpdate()
    {
        TickMarquees(Time.unscaledDeltaTime);
    }

    private void TickMarquees(float deltaTime)
    {
        EnsureMarquees();
        if (marqueeLabels == null) return;
        for (int i = 0; i < marqueeLabels.Length; i++)
        {
            TMP_Text label = marqueeLabels[i];
            if (label == null) continue;
            if (!((Component)label).gameObject.activeInHierarchy)
            {
                marqueeText[i] = null;
                marqueeElapsed[i] = 0f;
                continue;
            }
            float width = marqueeViews[i].rect.width;
            if (width <= 0f) continue;
            if (marqueeText[i] != label.text || Mathf.Abs(marqueeWidths[i] - width) > 0.01f)
            {
                marqueeText[i] = label.text;
                marqueeWidths[i] = width;
                float textWidth = Mathf.Ceil(LayoutUtility.GetPreferredWidth(marqueeRects[i]));
                marqueeDistances[i] = Mathf.Max(0f, textWidth - width);
                marqueeRects[i].sizeDelta = new Vector2(Mathf.Max(width, textWidth), 0f);
                marqueeRects[i].anchoredPosition = Vector2.zero;
                marqueeElapsed[i] = 0f;
                continue;
            }
            float distance = marqueeDistances[i];
            if (distance <= 0f) continue;
            marqueeElapsed[i] = AdvanceMarquee(marqueeRects[i], marqueeElapsed[i], distance, deltaTime);
        }
    }

    public static float AdvanceMarquee(RectTransform rect, float elapsed, float distance, float deltaTime)
    {
        elapsed += deltaTime;
        // Pause at both ends and jump back to the start for the next pass.
        if (elapsed >= distance / MarqueeSpeed + MarqueePause * 2f) elapsed = 0f;
        float offset = Mathf.Clamp((elapsed - MarqueePause) * MarqueeSpeed, 0f, distance);
        Vector2 position = new Vector2(-offset, 0f);
        if (rect.anchoredPosition != position) rect.anchoredPosition = position;
        return elapsed;
    }

    private void Start() { RefreshSession(); }
    private void OnEnable() { RefreshSession(); }
    private void EnsureState()
    {
        if (!initialized) { initialized = true; waiting = new DataList(); current = new DataDictionary(); }
        if (session != null) { waiting = session.Waiting; current = session.Current; }
    }
    private string Text(DataDictionary row, string key)
    {
        DataToken value;
        return row.TryGetValue(key, TokenType.String, out value) ? value.String : "";
    }
    private int Number(DataDictionary row, string key)
    {
        DataToken value;
        if (!row.TryGetValue(key, out value)) return 0;
        return value.TokenType == TokenType.Int ? value.Int : value.TokenType == TokenType.Double ? (int)value.Double : 0;
    }
    public EmoKtvBiliBrowser biliBrowser;
    public void RefreshSession()
    {
        EnsureState();
        SyncQueueMarquees();
        RefreshNowView();
        if (playlistView != null) playlistView.QueueChanged();
        if (library != null && library.IsRecommendView()) library.RefreshRecommendationsView();
        if (library != null && library.sharedSongInput != null) library.sharedSongInput.Render();
        else if (biliBrowser != null) biliBrowser.Render();
    }
    public void ShowStatus(string message) { if (panel != null) panel.ShowStatusFrom(this, message); }
    public void RequestSong(int slot, string id, string title, string artist)
    { if (session != null) session.RequestSong(slot, id, title, artist); else ShowStatus("播放调度器未连接"); }
    public void RequestDirect(VRCUrl address)
    { if (session != null) session.RequestDirect(address); else ShowStatus("播放调度器未连接"); }
    public void SkipSong() { if (session != null) session.RequestSkip(); }
    public void StartCurrent() { if (player != null) player.TogglePlayback(); }
    public void RestartCurrent() { if (session != null) session.RequestRestart(); }
    public bool IsCurrentLive() { return session != null && session.IsCurrentLive(); }
    private void RequestRow(int row, bool remove)
    {
        EnsureState();
        if (session == null || panel == null || row < 0 || row >= panel.queueRows.Length) return;
        int index = page * panel.queueRows.Length + row;
        if (index >= waiting.Count) return;
        int uid = Number(waiting[index].DataDictionary, "uid");
        if (remove) session.RequestRemove(uid); else session.RequestNext(uid);
    }
    private void RequestNext(int row)
    {
        EnsureState();
        if (session == null || panel == null || row < 0 || row >= panel.queueRows.Length) return;
        int index = page * panel.queueRows.Length + row;
        if (index >= waiting.Count) return;
        session.RequestNext(Number(waiting[index].DataDictionary, "uid"));
    }
    public void PreviousPage() { if (page > 0) { page--; ResetQueueMarquees(); RefreshSession(); } }
    public void NextPage() { EnsureState(); if (panel != null && (page + 1) * panel.queueRows.Length < waiting.Count) { page++; ResetQueueMarquees(); RefreshSession(); } }
    public int CurrentPage()
    {
        EnsureState();
        if (panel == null || panel.queueRows == null || panel.queueRows.Length == 0) return 0;
        int pages = Mathf.Max(1, (waiting.Count + panel.queueRows.Length - 1) / panel.queueRows.Length);
        page = Mathf.Clamp(page, 0, pages - 1);
        return page;
    }

    private void SyncQueueMarquees()
    {
        if (panel == null || panel.queueRows == null || panel.queueRows.Length == 0) return;
        int rows = panel.queueRows.Length;
        int currentPage = CurrentPage();
        for (int row = 0; row < rows; row++)
        {
            int index = currentPage * rows + row;
            if (index >= waiting.Count) continue;
            int uid = Number(waiting[index].DataDictionary, "uid");
            ResetMarquee(row + 1, uid);
            ResetMarquee(rows + row + 1, uid);
        }
    }

    private void SyncCurrentMarquee()
    {
        int uid = Number(current, "uid");
        ResetMarquee(0, uid);
        if (marqueeLabels != null) ResetMarquee(marqueeLabels.Length - 1, uid);
    }

    public void RefreshNowView()
    {
        EnsureState();
        if (panel == null) return;
        RefreshFavoriteViews();
        SyncCurrentMarquee();
        if (session != null && session.lobbyUi != null) session.lobbyUi.RefreshPresentation();
    }
    public string CurrentSongCaption()
    {
        EnsureState();
        if (Text(current, "id") == "") return Ui("当前");
        string caption = Text(current, "title");
        if (caption == "") caption = Ui("未命名歌曲");
        string artist = Text(current, "artist");
        string requester = Text(current, "user");
        if (artist != "") caption += " — " + artist;
        if (requester != "") caption += Ui(" · 点歌：") + requester;
        return caption;
    }

    public int CurrentSongIdentity()
    {
        EnsureState();
        return Text(current, "id") == "" ? -1 : Number(current, "uid");
    }

    public bool ContainsSongId(string id)
    {
        EnsureState();
        if (string.IsNullOrEmpty(id)) return false;
        if (Text(current, "id") == id) return true;
        for (int i = 0; i < waiting.Count; i++)
        {
            if (waiting[i].TokenType == TokenType.DataDictionary && Text(waiting[i].DataDictionary, "id") == id)
                return true;
        }
        return false;
    }

    public string CurrentSongTitle()
    {
        EnsureState();
        return Text(current, "id") == "" ? "" : Text(current, "title");
    }

    public string CurrentSongArtist()
    {
        EnsureState();
        return Text(current, "id") == "" ? "" : Text(current, "artist");
    }
    public void RefreshFavoriteViews()
    {
        EnsureState();
        if (panel == null || library == null) return;
        if (favoriteButtons != null)
        {
            for (int row = 0; row < favoriteButtons.Length; row++)
                if (favoriteButtons[row] != null) favoriteButtons[row].gameObject.SetActive(false);
        }
        UpdateFavorite(currentFavoriteButton, currentFavoriteLabel, current);
    }
    private void UpdateFavorite(Button button, TMP_Text label, DataDictionary song)
    {
        if (button == null || label == null) return;
        string id = song == null ? "" : Text(song, "id");
        bool favorite = library.IsFavorite(id);
        label.text = UiMessageFor(label, favorite ? "★" : "☆");
        panel.Paint(label, favorite ? panel.accent : panel.dimColor);
        button.interactable = song != null && library.CanFavoriteSong(id, Text(song, "title"), Text(song, "artist"));
        button.gameObject.SetActive(song != null && id != "");
    }
    private void FavoriteRow(int row)
    {
        EnsureState();
        if (panel == null || library == null || row < 0 || row >= panel.queueRows.Length) return;
        int index = page * panel.queueRows.Length + row;
        if (index >= waiting.Count) return;
        FavoriteSong(waiting[index].DataDictionary);
    }
    private void FavoriteSong(DataDictionary song)
    {
        if (library != null) library.ToggleSongFavorite(Text(song, "id"), Text(song, "title"), Text(song, "artist"));
    }
    public void FavoriteCurrent() { EnsureState(); FavoriteSong(current); }
    public void Favorite0() { FavoriteRow(0); }
    public void Favorite1() { FavoriteRow(1); }
    public void Favorite2() { FavoriteRow(2); }
    public void Favorite3() { FavoriteRow(3); }
    public void Favorite4() { FavoriteRow(4); }
    public void Favorite5() { FavoriteRow(5); }
    public void Favorite6() { FavoriteRow(6); }
    public void Favorite7() { FavoriteRow(7); }
    public void Favorite8() { FavoriteRow(8); }
    public void Favorite9() { FavoriteRow(9); }
    public void Favorite10() { FavoriteRow(10); }
    public void Next0() { RequestNext(0); }
    public void Next1() { RequestNext(1); }
    public void Next2() { RequestNext(2); }
    public void Next3() { RequestNext(3); }
    public void Next4() { RequestNext(4); }
    public void Next5() { RequestNext(5); }
    public void Next6() { RequestNext(6); }
    public void Next7() { RequestNext(7); }
    public void Next8() { RequestNext(8); }
    public void Next9() { RequestNext(9); }
    public void Next10() { RequestNext(10); }
    public void Up0() { RequestRow(0, false); } public void Remove0() { RequestRow(0, true); }
    public void Up1() { RequestRow(1, false); } public void Remove1() { RequestRow(1, true); }
    public void Up2() { RequestRow(2, false); } public void Remove2() {
        RequestRow(2, true);
    }
    public void Up3() { RequestRow(3, false); } public void Remove3() { RequestRow(3, true); }
    public void Up4() { RequestRow(4, false); } public void Remove4() { RequestRow(4, true); }
    public void Up5() { RequestRow(5, false); } public void Remove5() { RequestRow(5, true); }
    public void Up6() { RequestRow(6, false); } public void Remove6() { RequestRow(6, true); }
    public void Up7() { RequestRow(7, false); } public void Remove7() { RequestRow(7, true); }
    public void Up8() { RequestRow(8, false); } public void Remove8() { RequestRow(8, true); }
    public void Up9() { RequestRow(9, false); } public void Remove9() { RequestRow(9, true); }
    public void Up10() { RequestRow(10, false); } public void Remove10() { RequestRow(10, true); }
}
