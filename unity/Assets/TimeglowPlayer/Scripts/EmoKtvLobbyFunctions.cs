using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using VRC.SDK3.Data;
using VRC.SDK3.StringLoading;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class EmoKtvLobbyFunctions : UdonSharpBehaviour
{
    public EmoKtvLobbyUi ui;
    public EmoKtvSessionController session;
    public EmoKtvLibrary library;
    public EmoKtvPlaylist playlist;
    public EmoHome888.EmoMovieBrowser movies;
    public EmoHome888.EmoKtvBiliBrowser nativeBili;
    public GameObject biliNavigation;
    public EmoKtvDanmaku danmaku;
    public EmoKtvRequestCoordinator requests;
    public EmoKtvLobbyCatalogReply replyTemplate;
    public VRCUrl[] chartUrls;
    public TMP_Text catalogStatus;
    private EmoKtvLobbyCatalogReply receiver;
    private int token, chartIndex = -2;
    private VRCUrl chartRequestUrl;
    private bool chartQueued;
    private float sentAt, refreshAt;
    private string[] names = { "飙升榜", "新歌榜", "原创榜", "热歌榜" };

    public void CancelLobbyWork()
    {
        CancelBiliSelections();
        CancelDirectInput();
        CloseSleepAll();
        token++; chartQueued = false; chartIndex = -2;
        if (requests != null) requests.CancelString(this);
        if (receiver != null) receiver.Retire();
        receiver = null;
        if (movies != null) movies.Hide();
        if (nativeBili != null) nativeBili.CancelHallBrowse();
        ResetParts();
        if (danmaku != null) danmaku.ClosePanel();
        if (catalogStatus != null) catalogStatus.text = "";
        RefreshParts();
    }

    public void OpenMoviePage() { if (movies != null) movies.Show(); }

    public bool IsComprehensive() { return session != null && session.LobbyMode == 1; }
    public void OpenBiliPage() { if (nativeBili != null) nativeBili.ShowHallPage(); if(biliNavigation!=null)biliNavigation.SetActive(true); }
    public void CloseBiliPage() { if (nativeBili != null) nativeBili.HideHallPage(); if(biliNavigation!=null)biliNavigation.SetActive(true); }
    public void Status(string message) { if(ui!=null&&ui.panel!=null)ui.panel.ShowStatusFrom(this,message); }
    public bool ContainsHall(string id)
    {
        if(session==null)return false;
        if(Text(session.Current,"id")==id)return true;
        var waiting=session.Waiting;
        for(int i=0;i<waiting.Count;i++)if(Text(waiting[i].DataDictionary,"id")==id)return true;
        return false;
    }
    public void RefreshBiliDirectory()
    {
        if(nativeBili==null||nativeBili.selectionCatalog==null)return;
        nativeBili.CatalogDirectoryReady(nativeBili.selectionCatalog.BrowseVersion);
        RefreshParts();
    }
    public bool SubmitBiliRow(DataDictionary row,bool allowContinuation)
    {
        if(session==null||row==null)return false;
        string id=Text(row,"id");
        if(IsComprehensive()&&allowContinuation&&nativeBili!=null&&nativeBili.selectionCatalog!=null&&id.StartsWith("bili:")&&id.Length>17)
        {
            var directory = nativeBili.selectionCatalog;
            string version = directory.BrowseVersion, scope = id.Substring(5, 12);
            int position = directory.IndexOf(version, "", id);
            if (position >= 0)
                return SubmitCatalogRow(directory.PlaybackRow(version, position, scope), false);
            if (!VRCUrl.IsNullOrEmpty(nativeBili.RoomPartsUrl(Number(row, "partsSlot"))))
                return QueueBiliSelection(row);
        }
        return session.RequestSongTicket(Number(row,"playIndex"),id,Text(row,"title"),Text(row,"singer"))>0;
    }
    private int Number(DataDictionary row,string key)
    { DataToken value;return row!=null&&row.TryGetValue(key,out value)&&value.IsNumber?(int)value.Number:0; }
    public void CloseMoviePage() { if (movies != null) movies.Hide(); }
    public bool RequestMovie(DataDictionary episode, DataList episodes)
    {
        if (session == null || session.LobbyMode != 1 || episode == null || episodes == null) return false;
        if (Text(episode, "catalog") != "") return SubmitCatalogRow(episode, false);
        DataList remaining = new DataList(); bool found = false;
        for (int i = 0; i < episodes.Count; i++)
        {
            if (episodes[i].TokenType != TokenType.DataDictionary) return false;
            DataDictionary row = episodes[i].DataDictionary;
            if (Text(row, "id") == Text(episode, "id")) found = true;
            if (found) remaining.Add(row);
        }
        return found && session.RequestSequence(remaining, 3) > 0;
    }

    public string ActiveCatalogVersion()
    {
        string version = session == null ? "" : Text(session.Current, "catalog");
        return version != "" ? version : session == null ? "" : session.SequenceCatalog;
    }
    public int ActiveCatalogSlot()
    {
        return session == null ? 0 : Text(session.Current, "catalog") != ""
            ? Number(session.Current, "catalogSlot") : session.SequenceCatalogSlot;
    }
    private bool SubmitCatalogRow(DataDictionary row, bool immediate)
    {
        if (row == null || nativeBili == null || nativeBili.selectionCatalog == null) return false;
        var directory = nativeBili.selectionCatalog;
        int index = directory.IndexOf(Text(row, "catalog"), Text(row, "catalogScope"), Text(row, "id"));
        if (index < 0) return false;
        var entry = row.ShallowClone(); entry.SetValue("sequenceIndex", index);
        return session.RequestCatalog(entry, immediate) > 0;
    }

    public void OpenChart0() { OpenChart(0); }
    public void OpenChart1() { OpenChart(1); }
    public void OpenChart2() { OpenChart(2); }
    public void OpenChart3() { OpenChart(3); }
    private void OpenChart(int index)
    {
        if (!CanRequestHere() || index < 0 || index >= TotalChartSlots() || requests == null) return;
        CloseSleepAll();
        if (receiver != null) receiver.Retire(); receiver = null;
        requests.CancelString(this); token++;
        if (playlist != null) playlist.LeaveSongNavigation();
        navigationChartIndex = index; navigationCollectionTitle = "";
        library.BeginNeteaseContent(ChartNameAt(index));
        if (TryCachedChart(index)) return;
        chartIndex = index;
        chartQueued = requests.QueueString(this, nameof(DispatchChart), 0);
        if (!chartQueued) { ChartRequestFailed(); return; }
        Status("正在读取" + ChartNameAt(index) + "…");
    }
    public void DispatchChart()
    {
        if (!chartQueued || chartIndex < -1 || replyTemplate == null) return;
        chartQueued = false;
        if (!ChartContextVisible()) { CancelChartNavigationRequest(); return; }
        chartRequestUrl = chartIndex == -1 ? chartDirectoryUrl : ChartUrlAt(chartIndex);
        if (VRCUrl.IsNullOrEmpty(chartRequestUrl)) { ChartRequestFailed(); return; }
        GameObject go = VRCInstantiate(replyTemplate.gameObject); go.transform.SetParent(transform, false); go.SetActive(true);
        receiver = go.GetComponent<EmoKtvLobbyCatalogReply>(); receiver.owner = this; receiver.token = token;
        sentAt = Time.realtimeSinceStartup;
        VRCStringDownloader.LoadUrl(chartRequestUrl, (IUdonEventReceiver)receiver);
    }
    public void ReceiveChart(int responseToken, VRCUrl address, string body, bool success)
    {
        chartResponseAccepted = false;
        if (responseToken != token || chartIndex < -1 || address == null || VRCUrl.IsNullOrEmpty(chartRequestUrl) || address.Get() != chartRequestUrl.Get()) return;
        receiver = null;
        if (!ChartContextVisible()) { chartIndex = -2; return; }
        DataToken root;
        if (!success || !VRCJson.TryDeserializeFromJson(body, out root) || root.TokenType != TokenType.DataDictionary || Text(root.DataDictionary, "provider") != "netease")
        { ChartRequestFailed(); return; }
        if (chartIndex == -1)
        {
            if (!ApplyChartDirectory(root.DataDictionary)) { ChartRequestFailed(); return; }
            chartResponseAccepted = true;
            if (!chartFromCache && chartDirectoryReady) StoreChartSnapshot(-1, root.DataDictionary);
            chartIndex = -2; return;
        }
        DataToken songs, schema, ok, total;
        if (chartIndex >= TotalChartSlots() || Text(root.DataDictionary, "playlistId") != ChartIdAt(chartIndex) ||
            !root.DataDictionary.TryGetValue("schema", TokenType.Double, out schema) || schema.Double != 1 ||
            !root.DataDictionary.TryGetValue("ok", TokenType.Boolean, out ok) || !ok.Boolean ||
            !root.DataDictionary.TryGetValue("songs", TokenType.DataList, out songs) || songs.DataList.Count < 1 || songs.DataList.Count > 1000 ||
            !root.DataDictionary.TryGetValue("total", TokenType.Double, out total) || total.Double != songs.DataList.Count || !ValidChartRows(songs.DataList))
        { ChartRequestFailed(); return; }
        navigationChartIndex = chartIndex; navigationCollectionTitle = "";
        if (chartIndex < 4) { chartTotals[chartIndex] = songs.DataList.Count; chartCountReady[chartIndex] = true; }
        else SyncCuratedTotalBySlot(chartIndex, songs.DataList.Count);
        chartResponseAccepted = true;
        if (!chartFromCache) StoreChartSnapshot(chartIndex, root.DataDictionary);
        RefreshChartCounts(); chartIndex = -2;
        library.ShowNeteaseCatalog(root.DataDictionary); ui.SearchResults();
        if (catalogStatus != null) catalogStatus.text = "";
    }
    private void Update()
    {
        if (!CanRequestHere())
        {
            if (!hallWorkSuspended) { hallWorkSuspended = true; SuspendLocalRequests(); }
            return;
        }
        hallWorkSuspended = false;
        UpdateDirectInput();
        PumpBiliSelections();
        if (receiver != null && Time.realtimeSinceStartup - sentAt > 30f)
        { receiver.Retire(); receiver = null; token++; ChartRequestFailed(); }
        if (Time.unscaledTime < refreshAt) return;
        refreshAt = Time.unscaledTime + .2f; RefreshParts(); EnsureChartDirectory();
    }
    public bool OpenCollection(string value)
    { return OpenCollectionInput(value, VRCUrl.Empty); }
    public bool OpenCollectionInput(string value, VRCUrl directUrl)
    {
        BeginSongSearch();
        if (playlist == null || !playlist.OpenCollectionInput(value, directUrl)) return false;
        return true;
    }
    public void CollectionLoaded(DataDictionary body)
    {
        navigationChartIndex = -1;
        string kind = Text(body, "kind");
        string title = Text(body, kind == "album" ? "albumName" : "playlistName");
        if (kind == "song" && body["songs"].DataList.Count > 0) title = Text(body["songs"].DataList[0].DataDictionary, "title");
        if (title == "") title = Text(body, "query");
        if (Text(body, "query") == "") body.SetValue("query", title);
        library.ShowNeteaseCatalog(body);
        navigationCollectionTitle = kind == "song" ? "" : title;
        ui.SearchResults();
    }
    public void PlayPlaylist()
    {
        if (playlist == null || session == null || session.LobbyMode != 1) return;
        if (playlist.CanPlayAsCatalog())
        {
            DataDictionary entry = playlist.BuildCatalogEntry();
            if (entry == null) { session.SetStatus("歌单没有可播放的歌曲"); return; }
            session.RequestCatalog(entry, false);
            return;
        }
        DataList rows = playlist.SequenceTracks();
        if (rows == null || rows.Count == 0) { session.SetStatus("请先导入网易云歌单或专辑"); return; }
        session.RequestSequence(rows, 2);
    }
    public void OpenDanmaku() { if (danmaku != null) danmaku.TogglePanel(); }
    private string Text(DataDictionary row, string key)
    { DataToken t; return row != null && row.TryGetValue(key, TokenType.String, out t) ? t.String : ""; }
}
