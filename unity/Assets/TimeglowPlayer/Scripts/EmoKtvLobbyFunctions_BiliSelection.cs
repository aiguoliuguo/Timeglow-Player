using UnityEngine;
using VRC.SDK3.Data;
using VRC.SDK3.StringLoading;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

public partial class EmoKtvLobbyFunctions
{
    private DataList biliSelections = new DataList();
    private EmoKtvLobbyCatalogReply biliSelectionReceiver;
    private VRCUrl biliSelectionUrl;
    private int biliSelectionToken;
    private float biliSelectionSentAt, biliSelectionQueuedAt;
    private bool biliSelectionDispatched;

    private bool QueueBiliSelection(DataDictionary row)
    {
        if (requests == null || replyTemplate == null || !session.CanRequestControl) return false;
        string id = Text(row, "id");
        if (ContainsHall(id)) return true;
        for (int i = 0; i < biliSelections.Count; i++)
            if (Text(biliSelections[i].DataDictionary, "id") == id) return true;
        if (biliSelections.Count + session.Waiting.Count >= 128)
        { Status("待播已满"); return false; }
        biliSelections.Add(row.ShallowClone());
        Status("正在读取 B站选集…");
        return true;
    }

    private void CancelBiliSelections()
    {
        biliSelectionToken++;
        if (biliSelectionReceiver != null) biliSelectionReceiver.Retire();
        biliSelectionReceiver = null;
        biliSelectionDispatched = false;
        biliSelections = new DataList();
    }

    private void PumpBiliSelections()
    {
        if (biliSelections.Count == 0) return;
        if (!IsComprehensive()) { CancelBiliSelections(); return; }
        if (biliSelectionReceiver != null)
        {
            float started = biliSelectionDispatched ? biliSelectionSentAt : biliSelectionQueuedAt;
            if (Time.realtimeSinceStartup - started > 30f) FinishBiliSelection(null);
            return;
        }
        var row = biliSelections[0].DataDictionary;
        biliSelectionUrl = nativeBili.RoomPartsUrl(Number(row, "partsSlot"));
        if (VRCUrl.IsNullOrEmpty(biliSelectionUrl)) { FinishBiliSelection(null); return; }
        var go = VRCInstantiate(replyTemplate.gameObject);
        go.transform.SetParent(transform, false);
        go.SetActive(true);
        biliSelectionReceiver = go.GetComponent<EmoKtvLobbyCatalogReply>();
        biliSelectionReceiver.owner = this;
        biliSelectionReceiver.token = ++biliSelectionToken;
        biliSelectionReceiver.biliSelection = true;
        biliSelectionDispatched = false;
        biliSelectionQueuedAt = Time.realtimeSinceStartup;
        if (!requests.QueueString(biliSelectionReceiver, nameof(EmoKtvLobbyCatalogReply.Dispatch), -100))
            FinishBiliSelection(null);
    }

    public void DispatchBiliSelection(int requestToken)
    {
        if (requestToken != biliSelectionToken || biliSelectionReceiver == null ||
            biliSelections.Count == 0 || !IsComprehensive()) return;
        var connection = nativeBili.connectionSession;
        if (connection != null && connection.IsPrivate(biliSelectionUrl))
        {
            if (!connection.CanLoad(null))
            {
                requests.QueueString(biliSelectionReceiver, nameof(EmoKtvLobbyCatalogReply.Dispatch), 6);
                return;
            }
            if (!connection.Load(biliSelectionUrl, biliSelectionReceiver, null)) return;
        }
        else VRCStringDownloader.LoadUrl(biliSelectionUrl, (IUdonEventReceiver)biliSelectionReceiver);
        biliSelectionDispatched = true;
        biliSelectionSentAt = Time.realtimeSinceStartup;
    }

    public void ReceiveBiliSelection(int requestToken, VRCUrl url, string body, bool success)
    {
        if (requestToken != biliSelectionToken || biliSelectionReceiver == null || !biliSelectionDispatched ||
            url == null || biliSelectionUrl == null || url.Get() != biliSelectionUrl.Get() || biliSelections.Count == 0) return;
        if (!IsComprehensive()) { CancelBiliSelections(); return; }
        DataToken parsed;
        var entry = success && body != null && body.Length <= 2000000 &&
            VRCJson.TryDeserializeFromJson(body, out parsed) && parsed.TokenType == TokenType.DataDictionary
            ? ReadBiliSelection(parsed.DataDictionary, Text(biliSelections[0].DataDictionary, "id")) : null;
        FinishBiliSelection(entry);
    }

    private DataDictionary ReadBiliSelection(DataDictionary data, string selected)
    {
        DataToken ok, all, rows, descriptor;
        string video = Text(data, "videoId"), prefix = "bili:" + video + ":";
        if (video.Length != 12 || !selected.StartsWith(prefix) || Number(data, "schema") != 1 || Text(data, "kind") != "link" ||
            !data.TryGetValue("ok", TokenType.Boolean, out ok) || !ok.Boolean ||
            !data.TryGetValue("allParts", TokenType.Boolean, out all) || !all.Boolean ||
            !data.TryGetValue("rows", TokenType.DataList, out rows) || rows.DataList.Count < 1 ||
            rows.DataList.Count != Number(data, "total") ||
            !data.TryGetValue("catalog", TokenType.DataDictionary, out descriptor)) return null;
        var header = descriptor.DataDictionary;
        if (Text(header, "state") != "ready" || Text(header, "version").Length != 24 ||
            Number(header, "slot") < 1 || Number(header, "slot") > 8192) return null;
        DataDictionary entry = null;
        for (int i = 0; i < rows.DataList.Count; i++)
        {
            if (rows.DataList[i].TokenType != TokenType.DataDictionary) return null;
            var row = rows.DataList[i].DataDictionary;
            if (Text(row, "id") != prefix + (i + 1) || Number(row, "part") != i + 1 || Text(row, "title") == "") return null;
            if (Text(row, "id") != selected) continue;
            entry = row.ShallowClone();
            entry.SetValue("artist", Text(row, "singer"));
            entry.SetValue("sequenceIndex", i);
        }
        if (entry == null) return null;
        entry.SetValue("catalog", Text(header, "version"));
        entry.SetValue("catalogSlot", Number(header, "slot"));
        entry.SetValue("catalogScope", video);
        entry.SetValue("catalogCount", rows.DataList.Count);
        nativeBili.selectionCatalog.ReadResponse(data);
        return entry;
    }

    private void FinishBiliSelection(DataDictionary entry)
    {
        var row = biliSelections[0].DataDictionary;
        biliSelections.RemoveAt(0);
        if (biliSelectionReceiver != null) biliSelectionReceiver.Retire();
        biliSelectionReceiver = null;
        biliSelectionDispatched = false;
        if (ContainsHall(Text(row, "id"))) return;
        if (entry != null) session.RequestCatalog(entry, false);
        else if (session.RequestSongTicket(Number(row, "playIndex"), Text(row, "id"), Text(row, "title"), Text(row, "singer")) > 0)
            Status("选集暂时未能读取，已提交当前视频，可重新打开链接读取选集");
    }
}
