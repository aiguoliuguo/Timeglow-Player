using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using VRC.SDKBase;
using VRC.SDK3.Components;
using VRC.SDK3.Data;

[DefaultExecutionOrder(60)]
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class EmoKtvPlaylist : UdonSharpBehaviour
{
    public const int SongsPerPage = 7;

    public EmoKtvLanguage localization;
    public EmoKtvPanel panel;
    public EmoKtvSessionController session;
    public EmoKtvLobbyFunctions lobbyFunctions;
    public bool embedded;
    public EmoKtv888MediaPanel room888;
    public EmoKtvKeywordTransport transport;
    public GameObject overlay;
    public RectTransform drawer;
    public CanvasGroup drawerGroup;
    public Image backdrop;
    public VRCUrlInputField field;
    public VRCUrl prefix;
    public Text inputDisplay;
    public TMP_Text nameLabel, countLabel, statusLabel, pageLabel, selectedLabel, selectAllLabel;
    public GameObject[] rows;
    public TMP_Text[] titles, singers, addLabels, checkLabels;
    public Image[] rowImages, checkImages;
    public Button[] addButtons, checkButtons;
    public Button readButton, previousButton, nextButton, batchButton, selectPageButton, selectAllButton;
    public Color rowColor, selectedColor, accent, ink, dim;
    public bool IsOpen;
    private DataList songs, batch;
    private DataDictionary selected, queued;
    private bool initialized, resetting, reading, responseApplied, adding, blockedEdit, submitQueued, allSelected;
    private int page, batchAt, added, skipped, activeTicket;
    private int selectAllAt = -1;
    private string currentId = "", currentKind = "", pendingIdentity = "", pendingKind = "", activeSong = "", lastFailure = "";
    private VRCUrl acceptedUrl, submitUrl;
    private string inputAtFocus = "";
    private RectTransform resultDivider, resultTitle;
    private int submitAfterFrame, resetUntilFrame = -1;
    private float opening, addAt;

    private void EnsureState()
    {
        if (initialized) return;
        initialized = true;
        songs = new DataList(); batch = new DataList(); selected = new DataDictionary(); queued = new DataDictionary();
        acceptedUrl = prefix;
        inputAtFocus = prefix == null ? "" : prefix.Get();
    }

    private void Start()
    {
#if UNITY_ANDROID || UNITY_IOS
        if (backdrop != null) backdrop.material = null;
#endif
        EnsureState(); ResetInput(); QueueChanged(); Render();
        IsOpen = false; opening = 0f; ApplySidebarPose();
        overlay.SetActive(false);
    }

    public void Open()
    {
        if (room888 == null && session != null && session.view != null)
        {
            var library = session.view.library;
            if (library != null && library.sharedSongInput != null) library.sharedSongInput.DismissInternalKeyboard();
            else if (library != null && library.internalKeyboard != null) library.internalKeyboard.DismissBiliPinyin();
        }
        EnsureState();
        IsOpen = true;
        if (room888 != null) opening = 1f;
        ApplySidebarPose();
        // The first activation runs the native field's Awake, which can clear
        // its text and emit value/end-edit callbacks before Start has run.
        resetting = true; overlay.SetActive(true);
        if (field != null) field.SetUrl(acceptedUrl);
        resetting = false; ValueChanged(); if (!embedded) overlay.transform.SetAsLastSibling();
        if (panel != null)
        {
            Transform pinyin = panel.transform.Find("Lobby Pinyin Search");
            if (pinyin != null) pinyin.SetAsLastSibling();
        }
        QueueChanged(); Render();
        if (room888 != null && (reading || adding)) room888.SetStatusFrom(this, statusLabel.text);
    }

    public void Close()
    {
        IsOpen = false;
        if (embedded && overlay != null) overlay.SetActive(false);
        if (room888 != null) opening = 0f;
        ApplySidebarPose();
        if (room888 != null)
        {
            overlay.SetActive(false);
            room888.SetStatusFrom(this, "");
        }
    }

    public void CancelLobbyWork()
    {
        ReleaseSharedCollection();
        EnsureState();
        adding = false; activeTicket = 0; batchAt = 0; selectAllAt = -1;
        batch = new DataList(); songs = new DataList(); selected = new DataDictionary();
        currentId = ""; currentKind = ""; page = 0;
        ResetInput(); Close();
    }
    public void Toggle() { if (IsOpen) Close(); else Open(); }

    public DataList RoomPlaylistTracks()
    {
        return (currentKind == "playlist" || currentKind == "album") && !reading ? songs : null;
    }

    public DataList SequenceTracks()
    {
        EnsureState();
        if (reading || currentKind != "playlist" && currentKind != "album") return null;
        if (selected.Count == 0) return songs;
        DataList choice = new DataList();
        for (int i = 0; i < songs.Count; i++)
            if (selected.ContainsKey(Text(songs[i].DataDictionary, "id"))) choice.Add(songs[i]);
        return choice;
    }

    public string RoomPlaylistId() { return currentKind == "playlist" ? currentId : ""; }

    public void ClearRoomPlaylistSelection()
    {
        selectAllAt = -1;
        allSelected = false;
        selected.Clear();
        Render();
    }

    private void Update()
    { TickSidebar(); }

    public void TickSidebar()
    {
        TickSharedCollection();
        if (!initialized) return;
        if (submitQueued) ReadPlaylist();
        if (overlay != null && overlay.activeSelf)
        {
            float target = IsOpen ? 1f : 0f;
            if (opening != target)
            {
                opening = Mathf.MoveTowards(opening, target, Time.unscaledDeltaTime / (IsOpen ? .24f : .20f));
                ApplySidebarPose();
            }
            if (!IsOpen && opening <= 0f) overlay.SetActive(false);
        }
        if (selectAllAt >= 0) SelectAllSlice();
        if (adding) PumpBatch();
    }

    public void ApplySidebarPose()
    {
        if (embedded)
        {
            if (drawer != null) drawer.anchoredPosition = new Vector2(52, 0);
            if (backdrop != null) backdrop.gameObject.SetActive(false);
            if (drawerGroup != null) { drawerGroup.alpha = 1; drawerGroup.interactable = IsOpen; drawerGroup.blocksRaycasts = IsOpen; }
            return;
        }
        if (overlay == null || drawer == null || backdrop == null) return;
        float eased = opening * opening * (3f - 2f * opening);
        float width = ((RectTransform)overlay.transform).rect.width;
        drawer.anchoredPosition = room888 == null ? new Vector2(width - drawer.rect.width * eased, 0f) : Vector2.zero;
        Color color = backdrop.color; color.a = .32f * eased; backdrop.color = color;
        if (drawerGroup != null)
        {
            bool preview = room888 != null && room888.IsScreenViewOpen();
            drawerGroup.alpha = preview ? 0f : eased;
            drawerGroup.interactable = !preview && IsOpen;
            drawerGroup.blocksRaycasts = !preview && IsOpen;
        }
    }

    public void ResetInput()
    {
        ReleaseSharedCollection();
        EnsureState();
        if (sequenceLoadKey != "") CompleteSequenceCollection(false);
        resetting = true; submitQueued = blockedEdit = reading = false;
        pendingIdentity = pendingKind = ""; responseApplied = false;
        if (transport != null && transport.Busy) transport.CancelSearch();
        acceptedUrl = prefix;
        inputAtFocus = prefix == null ? "" : prefix.Get();
        if (field != null) field.SetUrl(prefix);
        RefreshInputDisplay("");
        if (!adding) Status("");
        resetting = false; Render();
    }

    public void PrepareReset()
    {
        // End-edit can run before pointer-down/click. Defer submission so a
        // reset press suppresses it even when the button is held before release.
        submitQueued = false; resetUntilFrame = Time.frameCount + 1;
    }

    public void PrepareFocus()
    {
        if (!IsOpen || resetting || field == null) return;
        if (blockedEdit) ResetInput();
        inputAtFocus = field.GetUrl().Get();
    }

    private string InputValue()
    {
        string value = field.GetUrl().Get();
        if (value.StartsWith(prefix.Get())) value = value.Substring(prefix.Get().Length);
        return value.Trim();
    }

    public void ValueChanged()
    {
        if (!initialized || resetting || field == null) return;
        VRCUrl url = field.GetUrl(); string address = url.Get();
        if (blockedEdit || !address.StartsWith(prefix.Get()))
        {
            blockedEdit = true; submitQueued = false;
            resetting = true; field.SetUrl(acceptedUrl); resetting = false;
            Status("请保留输入前缀，点击重置后重新输入"); return;
        }
        if (acceptedUrl == null || acceptedUrl.Get() != address) submitQueued = false;
        acceptedUrl = url;
        string value = InputValue();
        RefreshInputDisplay(value);
    }

    private void RefreshInputDisplay(string value)
    {
        if (inputDisplay == null) return;
        string hint = room888 == null ? "输入歌单、单曲或专辑链接，回车读取" : "粘贴分享链接";
        inputDisplay.text = value == "" ? Ui(inputDisplay, hint) : Content(inputDisplay, value);
    }

    private string Digits(string value)
    {
        if (value.Length < 1 || value.Length > 16 || value[0] == '0') return "";
        for (int i = 0; i < value.Length; i++) if (value[i] < '0' || value[i] > '9') return "";
        return value;
    }

    private string CompactLink(string value)
    {
        if (Digits(value) != "") return value;
        if (value.StartsWith("playlist:")) return Digits(value.Substring(9));
        if (value.StartsWith("song:")) return Digits(value.Substring(5)) != "" ? value : "";
        if (value.StartsWith("album:")) return Digits(value.Substring(6)) != "" ? value : "";
        int at = value.IndexOf("https://"); if (at < 0) at = value.IndexOf("http://");
        if (at < 0) return "";
        value = value.Substring(at);
        int end = value.IndexOf(" "); if (end >= 0) value = value.Substring(0, end);
        end = value.IndexOf("\n"); if (end >= 0) value = value.Substring(0, end);
        int hostAt = value.IndexOf("://") + 3;
        int pathAt = value.IndexOf("/", hostAt); if (pathAt < 0) return "";
        string host = value.Substring(hostAt, pathAt - hostAt).ToLower();
        if (host == "163cn.tv") return value.Length <= 145 ? value : "";
        if (host != "music.163.com" && host != "www.music.163.com" && host != "y.music.163.com" && host != "m.music.163.com") return "";
        string target = value.Substring(pathAt);
        if (target.StartsWith("/#/")) target = target.Substring(2);
        int fragment = target.IndexOf("#");
        if (fragment >= 0) target = target.Substring(0, fragment);
        target = target.TrimEnd('。', '，', ',', '）', ')', '】', ']');
        int queryAt = target.IndexOf("?");
        string path = (queryAt < 0 ? target : target.Substring(0, queryAt)).TrimEnd('/');
        if (path == "/album" || path == "/m/album" || path.StartsWith("/album/") || path.StartsWith("/m/album/"))
            return CompactAlbum(path, queryAt < 0 ? "" : target.Substring(queryAt + 1));
        if (queryAt < 0) return "";
        bool single = path == "/song" || path == "/m/song";
        if (!single && path != "/playlist" && path != "/m/playlist") return "";
        int idAt = value.IndexOf("?id="); if (idAt < 0) idAt = value.IndexOf("&id=");
        if (idAt < 0) return "";
        string id = value.Substring(idAt + 4);
        int stop = 0; while (stop < id.Length && id[stop] >= '0' && id[stop] <= '9') stop++;
        id = Digits(id.Substring(0, stop));
        return id == "" ? "" : single ? "song:" + id : id;
    }

    private string CompactAlbum(string path, string query)
    {
        string pathId = path.StartsWith("/m/album/") ? path.Substring(9) :
            path.StartsWith("/album/") ? path.Substring(7) : "";
        string id = Digits(pathId);
        if (pathId != "" && id == "") return "";
        foreach (string parameter in query.Replace("&amp;", "&").Split(new[] { '&' }))
        {
            if (!parameter.StartsWith("id=")) continue;
            if (id != "") return "";
            id = Digits(parameter.Substring(3));
            if (id == "") return "";
        }
        return id == "" ? "" : "album:" + id;
    }

    public void Submit()
    {
        EnsureState();
        if (!IsOpen || resetting || Time.frameCount <= resetUntilFrame || field == null ||
            (room888 != null && room888.IsScreenViewOpen())) return;
        if (field.wasCanceled && field.GetUrl().Get() == inputAtFocus) return;
        ValueChanged();
        if (blockedEdit || reading || submitQueued || selectAllAt >= 0 || transport == null || transport.Busy) return;
        if (adding) { Status("正在加入待播，完成后再读取"); return; }
        if (InputValue() == "") return;
        // TickSidebar waits for the next real frame so Reset can cancel this confirmation.
        submitUrl = acceptedUrl; submitQueued = true; submitAfterFrame = Time.frameCount + 1;
        inputAtFocus = submitUrl.Get();
    }

    private bool songInputRead, publishToSongPage;

    public void LeaveSongNavigation()
    {
        if (sharedCollectionWaiting) reading = false;
        ReleaseSharedCollection();
        publishToSongPage = false;
        if (!songInputRead) return;
        songInputRead = false;
        if (reading && transport != null && transport.Busy) transport.CancelSearch();
    }

    public void CancelLocalRequests()
    {
        if (sequenceLoadKey != "" && session != null && session.IsReady && gameObject.activeInHierarchy) return;
        if (sequenceLoadKey != "") CompleteSequenceCollection(false);
        ReleaseSharedCollection();
        if (reading && transport != null) transport.CancelSearch();
        reading = songInputRead = publishToSongPage = false;
    }

    private void OnDisable() { CancelLocalRequests(); }

    public void ReadPlaylist()
    {
        if (!submitQueued || Time.frameCount < submitAfterFrame) return;
        submitQueued = false;
        if (!IsOpen || resetting || blockedEdit || reading || adding || selectAllAt >= 0 || transport == null || transport.Busy ||
            submitUrl == null || acceptedUrl == null || submitUrl.Get() != acceptedUrl.Get()) return;
        string value = InputValue();
        if (value.Length > 2048) { Status("分享内容过长，请只粘贴分享链接"); return; }
        string compact = CompactLink(value);
        if (compact == "") { Status("请输入网易云歌单、单曲或专辑分享链接"); return; }
        songInputRead = false;
        publishToSongPage = lobbyFunctions != null && lobbyFunctions.ui.NavigationSource() == 0 && !lobbyFunctions.ui.IsFavoritesPage();
        reading = true; responseApplied = false;
        bool album = compact.StartsWith("album:");
        bool single = compact.StartsWith("song:");
        pendingIdentity = Digits(album ? compact.Substring(6) : single ? compact.Substring(5) : compact);
        pendingKind = album ? "album" : single ? "song" : pendingIdentity != "" ? "playlist" : "";
        if (TrySharedCollection(compact)) { Render(); return; }
        transport.SearchNetease = true;
        transport.SearchNeteaseInput = sharedContentCache != null;
        // A known ID behind # cannot reach HTTP. Send its numeric value through
        // the existing prebuilt URL alphabet; ordinary prefixed links stay direct.
        transport.UseDirect = !submitUrl.Get().Contains("#") || pendingIdentity == "";
        if (sharedContentCache != null && pendingIdentity != "" && compact == pendingIdentity) transport.UseDirect = false;
        transport.NumericImport = !transport.UseDirect;
        transport.ImportSong = single;
        transport.ImportAlbum = album;
        transport.ImportId = pendingIdentity;
        transport.DirectUrl = submitUrl;
        transport.Keyword = sharedContentCache != null && pendingIdentity != "" ? pendingKind + ":" + pendingIdentity : "playlist";
        Status(transport.UseDirect ? "正在读取网易云内容…" : "正在传送分享链接…");
        Render(); transport.BeginSearch();
    }

    public bool OpenNumericCollection(string value)
    { return OpenCollectionInput(value, VRCUrl.Empty); }
    public bool OpenCollectionInput(string value, VRCUrl directUrl)
    {
        EnsureState();
        if (transport == null || transport.Busy || adding) { Status("上一条请求正在结束，请稍候"); return false; }
        string compact = CompactLink(value), kind = compact.StartsWith("album:") ? "album" : compact.StartsWith("song:") ? "song" : "playlist";
        string id = Digits(kind == "album" ? compact.Substring(6) : kind == "song" ? compact.Substring(5) : compact);
        if (id == "") { Status("请输入网易云单曲、专辑或歌单链接"); return false; }
        songInputRead = publishToSongPage = true;
        reading = true; responseApplied = false; pendingIdentity = id; pendingKind = kind;
        if (lobbyFunctions != null) lobbyFunctions.library.BeginNeteaseContent(value);
        if (TrySharedCollection(compact)) { Render(); return true; }
        transport.SearchNetease = true;
        transport.UseDirect = directUrl != null && !VRCUrl.IsNullOrEmpty(directUrl) && directUrl.Get().Contains("/netease/input?") && !value.Contains("#") && !value.Contains("%");
        transport.DirectUrl = directUrl; transport.NumericImport = !transport.UseDirect;
        transport.SearchNeteaseInput = sharedContentCache != null;
        transport.ImportSong = kind == "song"; transport.ImportAlbum = kind == "album"; transport.ImportId = id;
        transport.Keyword = sharedContentCache != null ? kind + ":" + id : "playlist"; transport.BeginSearch(); Status("正在读取网易云内容…"); return true;
    }

    public void TransportResultReady()
    {
        if (!reading || responseApplied) return;
        responseApplied = true; ApplyResponse();
    }
    public void TransportSucceeded()
    {
        if (!reading) return;
        if (reading && !responseApplied) ApplyResponse();
        reading = false; Render();
    }
    public void TransportFailed()
    {
        if (!reading) return;
        if (sequenceLoadKey != "") { CompleteSequenceCollection(true); reading = false; ReleaseSharedCollection(); Render(); return; }
        reading = false; ReleaseSharedCollection(); Status(transport.Error); Render();
    }
    public void TransportCancelled()
    {
        ReleaseSharedCollection();
        if (!reading) return;
        if (sequenceLoadKey != "") CompleteSequenceCollection(false);
        reading = false;
        if (room888 != null) Status("");
        Render();
    }
    public void TransportProgress(string message) { if (reading && sequenceLoadKey == "") Status(message); }

    private void ApplyResponse()
    {
        if (sequenceLoadKey != "") { ApplySequenceCollectionResponse(); return; }
        EnsureState();
        DataToken root, ok, rowsToken, count, identity;
        if (!VRCJson.TryDeserializeFromJson(sharedCollectionResponse != "" ? sharedCollectionResponse : transport.Response, out root) || root.TokenType != TokenType.DataDictionary)
        { Status("返回格式无效，请重试"); return; }
        DataDictionary body = root.DataDictionary;
        if (!body.TryGetValue("ok", TokenType.Boolean, out ok) || !ok.Boolean)
        { string error = Text(body, "error"); Status(error == "" ? "读取失败，请重试" : error); return; }
        string resultKind = Text(body, "kind"); bool single = resultKind == "song";
        bool album = resultKind == "album";
        string idKey = single ? "songId" : album ? "albumId" : "playlistId";
        if (Text(body, "provider") != "netease" || (!single && !album && resultKind != "playlist") ||
            (pendingKind != "" && resultKind != pendingKind) ||
            !body.TryGetValue(idKey, TokenType.String, out identity) || Digits(identity.String) == "" ||
            (pendingIdentity != "" && identity.String != pendingIdentity) ||
            !body.TryGetValue("songs", TokenType.DataList, out rowsToken) ||
            !body.TryGetValue("total", TokenType.Double, out count) || count.Double != rowsToken.DataList.Count ||
            (single && count.Double != 1))
        { Status("响应不匹配，请重新读取"); return; }
        DataList incoming = rowsToken.DataList;
        DataDictionary seen = new DataDictionary();
        for (int i = 0; i < incoming.Count; i++)
        {
            if (incoming[i].TokenType != TokenType.DataDictionary) { Status("歌单曲目数据不完整"); return; }
            DataDictionary song = incoming[i].DataDictionary; string id = Text(song, "id");
            if (!id.StartsWith("ne:") || Digits(id.Substring(3)) == "" || Text(song, "title") == "" || seen.ContainsKey(id) ||
                (single && id != "ne:" + identity.String))
            { Status("歌单曲目数据不完整"); return; }
            seen.SetValue(id, song);
        }
        bool changed = currentId != identity.String || currentKind != resultKind;
        if (!sharedCollectionFromCache && sharedContentCache != null) sharedContentCache.PutNetease(body, this, sharedCollectionKey);
        ReleaseSharedCollection();
        songs = incoming; currentId = identity.String; currentKind = resultKind; page = 0;
        allSelected = false;
        if (changed) selected.Clear();
        else
        {
            DataList keys = selected.GetKeys();
            for (int i = 0; i < keys.Count; i++)
            {
                DataToken replacement;
                if (seen.TryGetValue(keys[i], TokenType.DataDictionary, out replacement) && Text(replacement.DataDictionary, "availability") != "DENY")
                    selected.SetValue(keys[i], replacement);
                else selected.Remove(keys[i]);
            }
        }
        nameLabel.text = Content(nameLabel, single ? Text(incoming[0].DataDictionary, "title") : Text(body, album ? "albumName" : "playlistName"));
        countLabel.text = Ui(countLabel, (single ? "网易云单曲" : album ? "网易云专辑" : "网易云歌单") + " · " + songs.Count + " 首");
        QueueChanged();
        if (lobbyFunctions != null && publishToSongPage)
        {
            publishToSongPage = false;
            body.SetValue("schema", 1d);
            lobbyFunctions.CollectionLoaded(body);
        }
        Status(songs.Count == 0 ? (album ? "这张专辑还没有歌曲" : "这个歌单还没有歌曲") : "");
    }

    private string Text(DataDictionary data, string key)
    { DataToken token; return data.TryGetValue(key, TokenType.String, out token) ? token.String : ""; }
    private int Number(DataDictionary data, string key)
    { DataToken token; if (!data.TryGetValue(key, out token)) return 0; return token.TokenType == TokenType.Int ? token.Int : token.TokenType == TokenType.Double ? (int)token.Double : 0; }
    private void Status(string message)
    {
        if (room888 != null)
        {
            statusLabel.text = message;
            if (IsOpen) room888.SetStatusFrom(this, message);
            return;
        }
        if (statusLabel == null) return;
        statusLabel.text = Ui(statusLabel, message);
        statusLabel.gameObject.SetActive(!string.IsNullOrEmpty(message));
        if (panel != null) panel.Reveal(statusLabel.gameObject, message != null && message.StartsWith("正在加入 ") ? "batch-progress" : message, 0);
        if (IsOpen) LayoutResults();
    }

    private string Ui(Component target, string raw)
    { return localization == null ? raw : localization.TrackMessage(target, raw); }

    private string Content(Component target, string raw)
    { return localization == null ? raw : localization.Content(target, raw); }

    public void QueueChanged()
    {
        EnsureState(); queued.Clear();
        if (session != null)
        {
            string id = Text(session.Current, "id"); if (id != "") queued.SetValue(id, true);
            DataList waiting = session.Waiting;
            for (int i = 0; i < waiting.Count; i++) if (waiting[i].TokenType == TokenType.DataDictionary)
            { id = Text(waiting[i].DataDictionary, "id"); if (id != "") queued.SetValue(id, true); }
        }
        if (IsOpen) Render();
    }

    private bool CanSelect(DataDictionary song)
    {
        string id = Text(song, "id");
        return Text(song, "availability") != "DENY" && (room888 == null ? !queued.ContainsKey(id) : !room888.Contains(id));
    }

    public void PreviousPage() { if (page > 0) { page--; Render(); } }
    public void NextPage() { EnsureState(); if (rows != null && rows.Length > 0 && (page + 1) * rows.Length < songs.Count) { page++; Render(); } }

    private void ToggleRow(int row)
    {
        if (rows == null || row < 0 || row >= rows.Length) return;
        EnsureState(); int at = page * rows.Length + row;
        if (adding || selectAllAt >= 0 || at < 0 || at >= songs.Count) return;
        DataDictionary song = songs[at].DataDictionary; if (!CanSelect(song)) return;
        string id = Text(song, "id");
        if (selected.ContainsKey(id)) selected.Remove(id);
        else selected.SetValue(id, song);
        allSelected = false;
        Render();
    }

    public void SelectPage()
    {
        EnsureState(); if (rows == null || adding || selectAllAt >= 0) return;
        bool all = true;
        int start = page * rows.Length;
        int end = Mathf.Min(songs.Count, start + rows.Length);
        for (int i = start; i < end; i++)
        { DataDictionary song = songs[i].DataDictionary; if (CanSelect(song) && !selected.ContainsKey(Text(song, "id"))) all = false; }
        for (int i = start; i < end; i++)
        {
            DataDictionary song = songs[i].DataDictionary; string id = Text(song, "id"); if (!CanSelect(song)) continue;
            if (all) selected.Remove(id); else selected.SetValue(id, song);
        }
        allSelected = false;
        Render();
    }

    public void SelectAll()
    {
        EnsureState();
        if (adding || reading || selectAllAt >= 0 || currentKind != "playlist" || songs.Count == 0) return;
        selected.Clear();
        if (allSelected)
        {
            allSelected = false;
            Render();
            return;
        }
        selectAllAt = 0;
        SelectAllSlice();
    }

    private void SelectAllSlice()
    {
        // Large playlists are already local. Keep each Udon frame's work bounded.
        int end = Mathf.Min(songs.Count, selectAllAt + 256);
        for (; selectAllAt < end; selectAllAt++)
        {
            DataDictionary song = songs[selectAllAt].DataDictionary;
            if (CanSelect(song)) selected.SetValue(Text(song, "id"), song);
        }
        if (selectAllAt == songs.Count)
        {
            selectAllAt = -1;
            allSelected = selected.Count > 0;
        }
        Render();
    }

    private void AddRow(int row)
    {
        if (rows == null || row < 0 || row >= rows.Length) return;
        EnsureState(); int at = page * rows.Length + row;
        if (adding || reading || selectAllAt >= 0 || at < 0 || at >= songs.Count) return;
        DataDictionary song = songs[at].DataDictionary; if (!CanSelect(song)) return;
        if (room888 != null)
        {
            room888.RequestSong(Number(song, "playIndex"), Text(song, "id"), Text(song, "title"), Text(song, "singer"));
            Render();
            return;
        }
        selected.SetValue(Text(song, "id"), song);
        batch = new DataList(); batch.Add(song); BeginBatch();
    }

    public void AddSelected()
    {
        EnsureState(); if (adding || reading || selectAllAt >= 0 || selected.Count == 0) return;
        if (room888 != null && currentKind == "playlist" && allSelected)
        {
            room888.LoadContinuation();
            return;
        }
        batch = new DataList();
        for (int i = 0; i < songs.Count; i++)
        { DataDictionary song = songs[i].DataDictionary; if (selected.ContainsKey(Text(song, "id"))) batch.Add(song); }
        BeginBatch();
    }

    private void BeginBatch()
    {
        if (session == null && room888 == null) { Status("播放队列未连接"); return; }
        adding = true; activeTicket = 0; batchAt = added = skipped = 0; lastFailure = ""; addAt = Time.realtimeSinceStartup;
        Status("正在加入房间待播…"); Render();
    }

    private void FinishBatch()
    {
        adding = false; activeTicket = 0; QueueChanged();
        Status("已加入 " + added + " 首，跳过 " + skipped + " 首" + (lastFailure == "" ? "" : "；未加入的选择已保留。" + lastFailure));
        Render();
    }

    private void PumpBatch()
    {
        if (room888 != null)
        {
            if (batchAt >= batch.Count) { FinishBatch(); return; }
            if (Time.realtimeSinceStartup < addAt) return;
            var row = batch[batchAt].DataDictionary;
            string id = Text(row, "id");
            if (room888.Contains(id)) skipped++;
            else if (room888.EnqueueSong(Number(row, "playIndex"), id, Text(row, "title"), Text(row, "singer"))) added++;
            else { lastFailure = "加入 888 待播失败，请重试"; FinishBatch(); return; }
            selected.Remove(id); allSelected = false; batchAt++; addAt = Time.realtimeSinceStartup + .1f;
            return;
        }
        if (session == null) { lastFailure = "播放队列未连接"; FinishBatch(); return; }
        if (activeTicket > 0)
        {
            if (session.CompletedRequestId != activeTicket)
            {
                if (session.RequestPending(activeTicket)) return;
                lastFailure = "结果未确认，请先检查播放队列"; FinishBatch(); return;
            }
            string result = session.CompletedRequestMessage;
            if (!session.CompletedRequestConfirmed || (!result.StartsWith("已点歌") && !result.Contains("已在")))
            { lastFailure = result; FinishBatch(); return; }
            if (result.StartsWith("已点歌")) added++; else skipped++;
            selected.Remove(activeSong); allSelected = false;
            activeTicket = 0; batchAt++; addAt = Time.realtimeSinceStartup + .1f; QueueChanged();
        }
        if (batchAt >= batch.Count) { FinishBatch(); return; }
        if (Time.realtimeSinceStartup < addAt) return;
        DataDictionary song = batch[batchAt].DataDictionary; activeSong = Text(song, "id");
        if (queued.ContainsKey(activeSong)) { selected.Remove(activeSong); allSelected = false; skipped++; batchAt++; Render(); return; }
        activeTicket = session.RequestSongTicket(Number(song, "playIndex"), activeSong, Text(song, "title"), Text(song, "singer"));
        if (activeTicket < 0) { lastFailure = session.StatusMessage; FinishBatch(); return; }
        Status("正在加入 " + (batchAt + 1) + " / " + batch.Count + " 首…"); Render();
    }

    private void LayoutResults()
    {
        if (rows == null || rows.Length == 0 || field == null) return;
        var input = (RectTransform)field.transform;
        var content = (RectTransform)input.parent;
        if (resultDivider == null || resultTitle == null)
        {
            resultDivider = (RectTransform)content.Find("Divider");
            resultTitle = (RectTransform)content.Find("ListTitle");
        }
        if (resultDivider == null || resultTitle == null) return;

        float height = content.rect.height;
        float top = input.anchoredPosition.y - input.rect.height - 16f;
        bool hasRows = songs.Count > 0;
        var status = (RectTransform)((Component)statusLabel).transform;
        if (room888 == null && !hasRows && status.gameObject.activeSelf)
        {
            SetContentTop(status, top, height);
            top -= status.rect.height + 12f;
        }
        if (room888 == null)
        {
            var name = (RectTransform)((Component)nameLabel).transform;
            var count = (RectTransform)((Component)countLabel).transform;
            SetContentTop(name, top, height);
            SetContentTop(count, top - name.rect.height - 2f, height);
            top -= name.rect.height + 2f + count.rect.height + 18f;
        }

        resultDivider.gameObject.SetActive(hasRows);
        resultTitle.gameObject.SetActive(hasRows);
        if (!hasRows) return;

        SetContentTop(resultDivider, top, height);
        top -= resultDivider.rect.height + 13f;
        SetContentTop(resultTitle, top, height);
        if (selectAllButton != null) SetContentTop((RectTransform)selectAllButton.transform, top, height);
        top -= resultTitle.rect.height + 12f;
        int visible = Mathf.Min(rows.Length, songs.Count - page * rows.Length);
        for (int i = 0; i < visible; i++)
        {
            var row = (RectTransform)rows[i].transform;
            SetContentTop(row, top, height);
            top -= row.rect.height + (i + 1 < visible ? 8f : 12f);
        }
        if (room888 == null) SetContentTop(status, top, height);
    }

    private void SetContentTop(RectTransform rect, float top, float contentHeight)
    {
        // The feedback label uses a bottom anchor; align it to the content's top coordinates.
        rect.anchoredPosition = new Vector2(rect.anchoredPosition.x, top + (1f - rect.anchorMax.y) * contentHeight);
    }

    public void Render()
    {
        EnsureState(); if (rows == null || rows.Length == 0) return;
        if (currentKind == "")
        {
            nameLabel.text = Ui(nameLabel, "还没有打开内容");
            countLabel.text = Ui(countLabel, "歌单 / 单曲 / 专辑");
        }
        if (room888 != null)
        {
            string summary = currentKind == "" ? "" :
                (nameLabel.text == "" ? countLabel.text : nameLabel.text + " · " + countLabel.text);
            if (selected.Count > 0) summary += " · 已选 " + selected.Count + " 首";
            room888.SetCatalogSummary(2, summary);
            nameLabel.gameObject.SetActive(false);
            countLabel.gameObject.SetActive(false);
            statusLabel.gameObject.SetActive(false);
        }
        bool canEditSelection = !adding && selectAllAt < 0;
        for (int i = 0; i < rows.Length; i++)
        {
            int at = page * rows.Length + i; bool visible = at < songs.Count; rows[i].SetActive(visible);
            if (!visible) { if (panel != null) panel.Reveal(rows[i], "", i); continue; }
            DataDictionary song = songs[at].DataDictionary; string id = Text(song, "id"); bool picked = selected.ContainsKey(id);
            bool unavailable = Text(song, "availability") == "DENY", inQueue = room888 == null ? queued.ContainsKey(id) : room888.Contains(id),
                pending = adding && activeSong == id && activeTicket > 0;
            string title = Text(song, "title");
            if (panel != null) panel.Reveal(rows[i], currentId + "|" + at + "|" + id + "|" + title, i);
            titles[i].text = Text(song, "availabilityReason") == "METADATA_UNAVAILABLE" ? Ui(titles[i], title) : Content(titles[i], title);
            singers[i].text = Text(song, "singer");
            Paint(rowImages[i], picked ? selectedColor : rowColor);
            checkImages[i].gameObject.SetActive(true);
            Paint(checkImages[i], picked ? accent : new Color(.17f,.19f,.22f,1));
            checkLabels[i].text = "";
            checkButtons[i].interactable = canEditSelection && !unavailable && !inQueue;
            addButtons[i].interactable = canEditSelection && !reading && !unavailable && !inQueue;
            addLabels[i].text = Ui(addLabels[i], unavailable ? "不可点" : inQueue ? "已在队列" : pending ? "加入中" : "点歌");
            addLabels[i].color = unavailable ? dim : accent;
        }
        int pages = Mathf.Max(1, (songs.Count + rows.Length - 1) / rows.Length);
        pageLabel.text = (page + 1) + " / " + pages;
        selectedLabel.text = Ui(selectedLabel, "已选 " + selected.Count + " 首");
        if (room888 != null)
        {
            bool showPages = pages > 1;
            previousButton.gameObject.SetActive(showPages);
            pageLabel.gameObject.SetActive(showPages);
            nextButton.gameObject.SetActive(showPages);
            bool hasSongs = songs.Count > 0;
            selectPageButton.gameObject.SetActive(hasSongs);
            selectedLabel.gameObject.SetActive(false);
            batchButton.gameObject.SetActive(hasSongs);
            var batchLabel = batchButton.GetComponentInChildren<TMP_Text>(true);
            string batchText = allSelected ? "添加网易云歌单" : "加入待播";
            if (batchLabel != null && batchLabel.text != batchText) batchLabel.text = batchText;
        }
        previousButton.interactable = page > 0; nextButton.interactable = page + 1 < pages;
        readButton.interactable = true; batchButton.interactable = !reading && canEditSelection && selected.Count > 0;
        selectPageButton.interactable = canEditSelection && songs.Count > 0;
        if (selectAllButton != null)
        {
            selectAllButton.gameObject.SetActive(currentKind == "playlist" && songs.Count > 0);
            selectAllButton.interactable = canEditSelection && !reading;
            selectAllLabel.text = Ui(selectAllLabel, selectAllAt >= 0 ? "全选中…" : allSelected ? "取消全选" : "全选歌单");
        }
        LayoutResults();
    }

    private void Paint(Graphic graphic, Color color)
    {
        if (panel != null) panel.Paint(graphic, color);
        else graphic.color = color;
    }

    public void Select0() { ToggleRow(0); } public void Select1() { ToggleRow(1); } public void Select2() { ToggleRow(2); }
    public void Select3() { ToggleRow(3); } public void Select4() { ToggleRow(4); }
    public void Select5() { ToggleRow(5); } public void Select6() { ToggleRow(6); }
    public void Add0() { AddRow(0); } public void Add1() { AddRow(1); } public void Add2() { AddRow(2); }
    public void Add3() { AddRow(3); } public void Add4() { AddRow(4); }
    public void Add5() { AddRow(5); } public void Add6() { AddRow(6); }
}
