using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Data;
using VRC.SDK3.StringLoading;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvRankBoard : UdonSharpBehaviour
{
    private const float RefreshIntervalSeconds = 3600f;

    public EmoKtvRequestCoordinator requests;
    public VRCUrl snapshotUrl;
    public Text[] ranks, names, counts;
    public Text status, footerStatus, pageLabel;
    public Button previous, next;

    private DataList rows;
    private float checkAt, refreshAt;
    private float sentAt = -5f;
    private bool queued, pending, requested;
    private int page, updatedAt;

    private void Start()
    {
        Render();
        ShowStatus("等待加载全服排行…");
    }

    private void Update()
    {
        float now = Time.realtimeSinceStartup;
        if (now < checkAt) return;
        checkAt = now + .5f;
        if (pending && now - sentAt > 15f) Failed();
        if (requests == null || queued || pending || now < refreshAt) return;
        VRCPlayerApi local = Networking.LocalPlayer;
        if (!requested && (!Utilities.IsValid(local) || Vector3.Distance(local.GetPosition(), transform.position) > 4f)) return;
        queued = requests.QueueString(this, nameof(Dispatch), 100);
        if (queued) ShowStatus("已排队 · 等待刷新…");
    }

    public void RefreshBoard()
    {
        if (requests == null || VRCUrl.IsNullOrEmpty(snapshotUrl)) { Failed(); return; }
        requested = true;
        if (!pending && !queued) refreshAt = Mathf.Max(Time.realtimeSinceStartup, sentAt + 5f);
        ShowStatus(pending ? "正在刷新全服排行…" : queued ? "已排队 · 等待刷新…" : "等待刷新…");
    }

    public void Dispatch()
    {
        queued = false;
        if (pending) return;
        if (VRCUrl.IsNullOrEmpty(snapshotUrl)) { Failed(); return; }
        sentAt = Time.realtimeSinceStartup;
        pending = true;
        ShowStatus(rows == null && !requested ? "正在加载全服排行…" : "正在刷新全服排行…");
        VRCStringDownloader.LoadUrl(snapshotUrl, (IUdonEventReceiver)this);
    }

    public override void OnStringLoadSuccess(IVRCStringDownload result)
    {
        if (!pending || result.Url.Get() != snapshotUrl.Get()) return;
        DataToken parsed, schema, list, timestamp;
        if (!VRCJson.TryDeserializeFromJson(result.Result, out parsed) || parsed.TokenType != TokenType.DataDictionary)
        { Failed(); return; }
        DataDictionary root = parsed.DataDictionary;
        if (!root.TryGetValue("schema", TokenType.Double, out schema) || schema.Double != 1 ||
            !root.TryGetValue("rows", TokenType.DataList, out list) || list.DataList.Count > 100 ||
            !root.TryGetValue("updatedAt", TokenType.Double, out timestamp) || timestamp.Double <= 0 ||
            timestamp.Double < updatedAt)
        { Failed(); return; }
        for (int i = 0; i < list.DataList.Count; i++)
        {
            DataToken row = list.DataList[i], player, count;
            if (row.TokenType != TokenType.DataDictionary ||
                !row.DataDictionary.TryGetValue("name", TokenType.String, out player) ||
                !row.DataDictionary.TryGetValue("count", TokenType.Double, out count) || count.Double < 1)
            { Failed(); return; }
        }
        rows = list.DataList;
        updatedAt = (int)timestamp.Double;
        refreshAt = Time.realtimeSinceStartup + RefreshIntervalSeconds;
        pending = false;
        Render();
        if (rows.Count == 0)
            ShowStatus(requested ? "刷新成功 · 暂无有效播放记录" : "暂时没有有效播放记录");
        else ShowStatus((requested ? "刷新成功 · " : "更新于 ") + UpdatedTime());
        requested = false;
    }

    public override void OnStringLoadError(IVRCStringDownload result)
    {
        if (pending && result.Url.Get() == snapshotUrl.Get()) Failed();
    }

    private void Failed()
    {
        pending = requested = false;
        refreshAt = Time.realtimeSinceStartup + 45f;
        if (rows == null || rows.Count == 0) ShowStatus("暂时无法读取排行 · 可手动刷新");
        else ShowStatus("刷新失败 · 上次 " + UpdatedTime());
    }

    private void ShowStatus(string message)
    {
        if (footerStatus == null) { status.text = message; return; }
        bool centered = rows == null || rows.Count == 0;
        status.gameObject.SetActive(centered);
        footerStatus.gameObject.SetActive(!centered);
        if (centered) status.text = message;
        else footerStatus.text = message;
    }

    private string UpdatedTime()
    {
        int minutes = ((updatedAt % 86400 + 28800) % 86400) / 60;
        return (minutes / 60).ToString("00") + ":" + (minutes % 60).ToString("00");
    }

    public void PreviousPage() { if (page > 0) { page--; Render(); } }
    public void NextPage() { if (rows != null && (page + 1) * 10 < rows.Count) { page++; Render(); } }

    private void Render()
    {
        int total = rows == null ? 0 : rows.Count;
        int pages = Mathf.Max(1, (total + 9) / 10);
        page = Mathf.Clamp(page, 0, pages - 1);
        for (int i = 0; i < 10; i++)
        {
            int at = page * 10 + i;
            bool visible = at < total;
            ranks[i].text = visible ? (at + 1).ToString("00") : "";
            names[i].text = visible ? rows[at].DataDictionary["name"].String : "";
            counts[i].text = visible ? rows[at].DataDictionary["count"].Double.ToString("0") : "";
        }
        pageLabel.text = (page + 1).ToString("00") + " / " + pages.ToString("00");
        previous.interactable = page > 0;
        next.interactable = page + 1 < pages;
    }

    private void OnDisable()
    {
        if (requests != null) requests.CancelString(this);
        queued = pending = false;
    }
}
