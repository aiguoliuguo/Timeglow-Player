using UdonSharp;
using UnityEngine;
using VRC.SDK3.Data;
using VRC.SDK3.StringLoading;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public abstract class EmoKtvHotSongsSource : UdonSharpBehaviour
{
    public VRCUrl snapshotUrl;

    private DataList songs;
    private bool queued;
    protected bool pending, failed;
    protected float expiresAt;
    private float deadline;

    public DataList Songs => songs;
    public bool IsLoading => queued || pending;
    public bool Failed => failed;

    protected abstract bool ScheduleSnapshot();
    protected abstract void UnscheduleSnapshot();
    protected abstract bool ValidSong(DataToken row);
    protected abstract void RefreshViews();

    public EmoHome888.EmoKtvSharedContentCache sharedContentCache;
    protected virtual bool CanRequestSnapshot() { return gameObject.activeInHierarchy; }

    protected void StoreSnapshot(string json)
    {
        if (sharedContentCache != null && !VRCUrl.IsNullOrEmpty(snapshotUrl))
            sharedContentCache.Put("hot-songs:" + snapshotUrl.Get(), json, expiresAt - Time.realtimeSinceStartup, this);
    }

    private bool ReadSharedSnapshot()
    {
        if (sharedContentCache == null || VRCUrl.IsNullOrEmpty(snapshotUrl)) return false;
        string key = "hot-songs:" + snapshotUrl.Get(), json = sharedContentCache.Get(key);
        if (json == "" || !ApplySnapshot(json)) return false;
        expiresAt = Time.realtimeSinceStartup + sharedContentCache.Remaining(key);
        failed = false; RefreshViews(); return true;
    }

    public virtual void RequestIfExpired()
    {
        if (!CanRequestSnapshot() || queued || pending || Time.realtimeSinceStartup < expiresAt) return;
        if (ReadSharedSnapshot()) return;
        queued = !VRCUrl.IsNullOrEmpty(snapshotUrl) && ScheduleSnapshot();
        failed = !queued;
        RefreshViews();
    }

    public virtual void CancelQueued() { ReleaseQueued(); }

    private void ReleaseQueued()
    {
        if (!queued) return;
        UnscheduleSnapshot();
        queued = false;
    }

    public void DispatchSnapshot()
    {
        if (!queued) return;
        queued = false;
        if (!CanRequestSnapshot()) return;
        pending = true;
        LoadSnapshot();
    }

    protected virtual void LoadSnapshot()
    {
        deadline = Time.realtimeSinceStartup + 30f;
        SendCustomEventDelayedSeconds(nameof(SnapshotTimeout), 30.1f);
        VRCStringDownloader.LoadUrl(snapshotUrl, (IUdonEventReceiver)this);
    }

    public void SnapshotTimeout()
    {
        if (pending && Time.realtimeSinceStartup >= deadline) Complete(false);
    }

    public override void OnStringLoadSuccess(IVRCStringDownload download)
    {
        if (!IsExpected(download)) return;
        bool success = ApplySnapshot(download.Result);
        if (success) StoreSnapshot(download.Result);
        Complete(success);
    }

    public override void OnStringLoadError(IVRCStringDownload download)
    {
        if (IsExpected(download)) Complete(false);
    }

    private bool IsExpected(IVRCStringDownload download)
    {
        return pending && !VRCUrl.IsNullOrEmpty(download.Url) && download.Url.Get() == snapshotUrl.Get();
    }

    protected bool ApplySnapshot(string json)
    {
        DataToken root, ok, schema, rows, refresh;
        if (!VRCJson.TryDeserializeFromJson(json, out root) || root.TokenType != TokenType.DataDictionary) return false;
        DataDictionary body = root.DataDictionary;
        if (!body.TryGetValue("ok", TokenType.Boolean, out ok) || !ok.Boolean ||
            !body.TryGetValue("schema", TokenType.Double, out schema) || schema.Double != 1 ||
            !body.TryGetValue("songs", TokenType.DataList, out rows) || rows.DataList.Count > 100 ||
            !body.TryGetValue("refreshAfter", TokenType.Double, out refresh) || refresh.Double < 1 ||
            refresh.Double > 3600 || refresh.Double % 1.0 != 0) return false;
        if (!ValidRows(rows.DataList)) return false;
        songs = rows.DataList;
        expiresAt = Time.realtimeSinceStartup + (float)refresh.Double;
        return true;
    }

    private bool ValidRows(DataList rows)
    {
        if (rows.Count > 100) return false;
        for (int i = 0; i < rows.Count; i++)
        {
            DataToken row = rows[i], count;
            if (!ValidSong(row) || !row.DataDictionary.TryGetValue("count", TokenType.Double, out count) ||
                count.Double < 1 || count.Double > int.MaxValue || count.Double % 1.0 != 0) return false;
            DataDictionary song = row.DataDictionary;
            DataToken heat, tier, newEntry, delta;
            if (!song.TryGetValue("heat", out heat)) continue;
            if (heat.TokenType != TokenType.Double || heat.Double < 1 ||
                heat.Double > count.Double || heat.Double % 1.0 != 0 ||
                !song.TryGetValue("heatTier", TokenType.Double, out tier) || tier.Double < 0 ||
                tier.Double > 2 || tier.Double % 1.0 != 0 ||
                !song.TryGetValue("newEntry", TokenType.Boolean, out newEntry) ||
                !song.TryGetValue("rankDelta", out delta)) return false;
            if (delta.TokenType != TokenType.Null && (delta.TokenType != TokenType.Double ||
                delta.Double < -99 || delta.Double > 99 || delta.Double % 1.0 != 0)) return false;
        }
        return true;
    }

    protected void Complete(bool success)
    {
        pending = false;
        failed = !success;
        RefreshViews();
    }

    protected virtual void OnDisable()
    {
        ReleaseQueued();
        pending = false;
    }
}
