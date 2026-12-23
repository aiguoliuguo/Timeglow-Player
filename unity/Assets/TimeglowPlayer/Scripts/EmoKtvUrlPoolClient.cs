using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.SDK3.Data;
using VRC.SDK3.StringLoading;
using VRC.Udon.Common.Interfaces;

[DefaultExecutionOrder(-90)]
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvUrlPoolClient : UdonSharpBehaviour
{
    public EmoKtvUrlCatalog catalog;
    public EmoKtvSessionController session;
    public EmoKtvRequestCoordinator requests;
    public EmoKtvUrlAccessGuide urlAccessGuide;
    public EmoKtvPoolReply replyTemplate;
    [System.NonSerialized] public int replyToken, replyError;
    [System.NonSerialized] public VRCUrl replyUrl;
    [System.NonSerialized] public string replyBody = "";
    public string LastError = "";
    public int RequestsSent;

    private string currentKey = "", nextKey = "";
    private float currentUntil, nextUntil, currentRenew, nextRenew, currentRetryAt, nextRetryAt, nextTick;
    private string currentTask = "", nextTask = "", currentFailure = "", nextFailure = "", jobBinding = "";
    private bool currentBlocked, nextBlocked;
    private string currentPrepared = "", nextPrepared = "", forceVerifyKey = "";
    private bool waitingReply;
    private float pollAt;
    private bool busy, queued, pending, jobNext, stoppedForExpiry;
    private int jobUid, jobKind, token, retries;
    private string jobId = "", expectedKey = "";
    private int hintSlot;
    private VRCUrl expectedUrl;
    private float sentAt, startedAt;
    private EmoKtvPoolReply receiver;
    private string[] hintIds = new string[32];
    private int[] hintSlots = new int[32];
    private int hintCursor;
    private bool clockObserved, clockInvalidated;
    private long lastUtcTicks;
    private float lastRealtime;

    private bool CheckClock()
    {
        float realtime = Time.realtimeSinceStartup;
        long utc = System.DateTime.UtcNow.Ticks;
        bool gap = clockObserved && (realtime < lastRealtime || realtime - lastRealtime > 15f ||
            Mathf.Abs((float)((utc - lastUtcTicks) / 10000000d) - (realtime - lastRealtime)) > 5f);
        lastRealtime = realtime; lastUtcTicks = utc; clockObserved = true;
        if (gap)
        {
            currentUntil = nextUntil = currentRenew = nextRenew = currentRetryAt = nextRetryAt = 0;
            currentPrepared = nextPrepared = "";
            forceVerifyKey = session != null && session.HasCurrent ? BindingKey(session.Current) : "";
            nextTick = realtime; clockInvalidated = true;
        }
        return !gap;
    }

    public int HintFor(string identity)
    {
        for (int i = 0; i < hintIds.Length; i++) if (hintIds[i] == identity) return hintSlots[i];
        return 0;
    }

    private void RememberHint(string identity, int slot)
    {
        int at = -1;
        for (int i = 0; i < hintIds.Length; i++) if (hintIds[i] == identity) { at = i; break; }
        if (at < 0) { at = hintCursor; hintCursor = (hintCursor + 1) % hintIds.Length; }
        hintIds[at] = identity; hintSlots[at] = slot;
    }

    private string Text(DataDictionary row, string key) { return session.Text(row, key); }
    private int Number(DataDictionary row, string key) { return session.Number(row, key); }

    public string BindingKey(DataDictionary row)
    {
        if (row == null || Number(row, "slot") <= 0 || Text(row, "poolEpoch") == "" || Text(row, "poolGeneration") == "") return "";
        return Text(row, "poolEpoch") + "|" + Number(row, "slot") + "|" + Text(row, "poolGeneration") +
            "|" + Text(row, "id") + "|" + Text(row, "sourceRevision");
    }

    private string ResponseKey(DataDictionary row)
    {
        return Text(row, "epoch") + "|" + Number(row, "slot") + "|" + Text(row, "generation") +
            "|" + Text(row, "contentId") + "|" + Text(row, "sourceRevision");
    }

    private bool TrustsRoomBinding(DataDictionary row)
    {
        if (clockInvalidated || currentBlocked || row == null || session == null || catalog == null) return false;
        if (session.IsReady || !session.HasSnapshot || !session.HasCurrent) return false;
        int slot = Number(row, "slot");
        if (!catalog.ValidSlot(slot)) return false;
        string key = BindingKey(row);
        string audioRevision = Text(row, "audioRevision");
        if (key == "" || audioRevision == "" || forceVerifyKey == key) return false;
        DataDictionary current = session.Current;
        if (Number(row, "uid") != Number(current, "uid") || Text(row, "id") != Text(current, "id") || key != BindingKey(current)) return false;
        if (session.player == null || session.player.controller == null) return false;
        if (!session.player.controller.KtvMode || !session.player.controller.KtvHasSnapshot) return false;
        int phase = session.player.controller.KtvPhase;
        if (phase != 1 && phase != 2 && phase != 3) return false;
        if (session.player.controller.KtvContentId != Text(row, "id") || session.player.controller.KtvAudioRevision != audioRevision) return false;
        VRCUrl coreUrl = session.player.controller.KtvUrl;
        if (VRCUrl.IsNullOrEmpty(coreUrl)) return false;
        string coreAddress = coreUrl.Get();
        return coreAddress == catalog.Audio(slot).Get() || coreAddress == catalog.Video(slot).Get();
    }

    private bool AwaitingRoomPlaybackSync(DataDictionary row)
    {
        if (row == null || session == null || session.IsReady || currentBlocked || catalog == null) return false;
        int slot = Number(row, "slot");
        if (!catalog.ValidSlot(slot)) return false;
        string key = BindingKey(row);
        if (key == "" || forceVerifyKey == key || Text(row, "audioRevision") == "") return false;
        return session.player != null && session.player.controller != null && session.player.controller.KtvMode;
    }

    public bool HasLease(DataDictionary row)
    {
        if (!CheckClock() || clockInvalidated) return false;
        if (TrustsRoomBinding(row)) return true;
        string key = BindingKey(row);
        float now = Time.realtimeSinceStartup;
        return key != "" && ((key == currentKey && now < currentUntil) || (key == nextKey && now < nextUntil));
    }

    public bool AllowsUrl(VRCUrl url)
    {
        if (url == null || session == null || catalog == null) return false;
        string address = url.Get();
        DataDictionary row = session.Current;
        int slot = Number(row, "slot");
        if (slot < 0) return address == session.CurrentUrl().Get();
        if (catalog.ValidSlot(slot) && (address == catalog.Audio(slot).Get() || address == catalog.Video(slot).Get()))
            return HasLease(row) && HasPreparation(row);
        return !address.StartsWith(catalog.baseUrl + "/") && !address.StartsWith(catalog.mediaBaseUrl + "/");
    }

    public bool MetadataMatches(DataDictionary data)
    {
        return session != null && HasLease(session.Current) && ResponseKey(data) == BindingKey(session.Current);
    }

    public bool HallMediaSuspended => session != null && session.player != null && session.player.HallMediaSuspended;

    public void HallMediaZoneChanged()
    {
        if (HallMediaSuspended) Cancel();
        nextTick = 0f;
    }

    public string CurrentKey() { return session == null ? "" : BindingKey(session.Current); }

    public bool HasPreparation(DataDictionary row)
    {
        if (TrustsRoomBinding(row)) return true;
        string key = BindingKey(row);
        return key != "" && (key == currentPrepared || key == nextPrepared);
    }

    private bool CanPrepareNext()
    {
        if (session == null || !session.IsReady || !session.HasCurrent || session.player == null || session.player.audioDriver == null) return false;
        if (Number(session.Current, "slot") >= 0 && (!HasLease(session.Current) || !HasPreparation(session.Current))) return false;
        return session.player.audioDriver.IsLoading || session.player.audioDriver.HasReadyAudio;
    }

    private void Update()
    {
        float now = Time.realtimeSinceStartup;
        if (session == null || catalog == null || HallMediaSuspended) return;
        CheckClock();
        if (clockInvalidated) { Cancel(); clockInvalidated = false; currentRetryAt = nextRetryAt = 0; }
        if (now < nextTick) return;
        nextTick = now + .1f;
        SyncTasks();
        if (busy && !JobStillRelevant()) Cancel();
        if (busy && jobNext && !CanPrepareNext()) Cancel();
        if (pending && now - sentAt >= 10f) Fail("播放地址确认超时，正在重试");
        else if (busy && now - startedAt >= 90f) FinishFailure("播放准备超时，可重试或切歌", 0f, true);
        else if (busy && waitingReply && !pending && !queued && now >= pollAt) { waitingReply = false; Schedule(); }
        if (!session.HasSnapshot || !session.HasCurrent) return;
        DataDictionary current = session.Current;
        int slot = Number(current, "slot");
        if (slot < 0) { stoppedForExpiry = false; PrepareNext(now); return; }
        string promoted = BindingKey(current);
        if (promoted != "" && promoted == nextKey && now < nextUntil)
        {
            currentKey = nextKey; currentUntil = nextUntil; currentRenew = nextRenew;
            currentPrepared = nextPrepared;
            nextPrepared = "";
            nextKey = ""; nextUntil = 0;
        }
        bool valid = HasLease(current);
        if (busy) return;
        string key = BindingKey(current);
        if (!session.IsReady && (TrustsRoomBinding(current) || AwaitingRoomPlaybackSync(current))) return;
        if (!currentBlocked && now >= currentRetryAt && (!valid || !HasPreparation(current) || currentKey != key || now >= currentRenew))
        {
            if (session.IsReady || key != "") Begin(current, false);
            return;
        }
        PrepareNext(now);
    }

    private void PrepareNext(float now)
    {
        if (busy || nextBlocked || now < nextRetryAt || !CanPrepareNext()) return;
        DataDictionary next = session.NextToPrepare();
        if (next == null) return;
        if (Number(next, "slot") < 0) return;
        if (!HasLease(next) || !HasPreparation(next) || nextKey != BindingKey(next) || now >= nextRenew) Begin(next, true);
    }

    private bool JobStillRelevant()
    {
        if (session == null || !session.HasSnapshot) return false;
        DataDictionary row = JobRow();
        return row != null && Number(row, "uid") == jobUid && Text(row, "id") == jobId && BindingKey(row) == jobBinding &&
            (!jobNext || session.IsReady);
    }

    private DataDictionary JobRow()
    {
        if (!jobNext) return session.Current;
        return session.NextToPrepare();
    }

    private void Begin(DataDictionary row, bool next)
    {
        busy = true; jobNext = next; jobUid = Number(row, "uid"); jobId = Text(row, "id");
        hintSlot = Number(row, "slot"); expectedKey = BindingKey(row); jobBinding = expectedKey;
        jobKind = catalog.ValidSlot(hintSlot) ? 1 : 0;
        startedAt = Time.realtimeSinceStartup; retries = 0;
        Schedule();
    }

    private void Schedule()
    {
        if (HallMediaSuspended || !busy || queued || pending || waitingReply || requests == null) return;
        int priority = jobNext ? 3 : -100;
        queued = requests.QueueString(this, nameof(Dispatch), priority);
        if (!queued) SendCustomEventDelayedSeconds(nameof(Reschedule), .2f);
    }

    public void Reschedule() { Schedule(); }

    public void Dispatch()
    {
        queued = false;
        if (HallMediaSuspended || !busy || pending || !JobStillRelevant()) { Cancel(); return; }
        expectedUrl = jobKind == 0 ? catalog.Lookup(jobId) : catalog.State(hintSlot);
        if (VRCUrl.IsNullOrEmpty(expectedUrl) || replyTemplate == null) { Fail("播放地址配置缺失"); return; }
        GameObject go = VRCInstantiate(replyTemplate.gameObject);
        go.transform.SetParent(transform, false);
        go.SetActive(true);
        receiver = go.GetComponent<EmoKtvPoolReply>();
        receiver.owner = this; receiver.token = ++token;
        sentAt = Time.realtimeSinceStartup; pending = true; RequestsSent++;
        VRCStringDownloader.LoadUrl(expectedUrl, (IUdonEventReceiver)receiver);
    }

    public void ReceiveReply()
    {
        if (HallMediaSuspended || !busy || !pending || replyToken != token || replyUrl == null || replyUrl.Get() != expectedUrl.Get()) return;
        pending = false; receiver = null;
        if (!CheckClock() || clockInvalidated) { Fail("连接已恢复，正在重新确认播放"); return; }
        if (!JobStillRelevant()) { Cancel(); return; }
        if (replyError != 0)
        {
            if (replyError == 404 || replyError == 410) InvalidateJobLease();
            if (jobKind == 1 && session.IsReady && (replyError == 404 || replyError == 410)) { LookupAgain(); return; }
            Fail("播放地址暂时不可用，正在重试"); return;
        }
        DataToken root;
        if (replyBody == null || replyBody.Length > 131072 || !VRCJson.TryDeserializeFromJson(replyBody, out root) ||
            root.TokenType != TokenType.DataDictionary) { Fail("播放地址响应无效"); return; }
        DataDictionary data = root.DataDictionary;
        DataToken ok;
        if (!data.TryGetValue("ok", TokenType.Boolean, out ok) || !ok.Boolean)
        { Fail("播放地址响应未成功，请稍后重试"); return; }
        if (jobKind == 0)
        {
            DataToken rows;
            if (!data.TryGetValue("rows", TokenType.DataList, out rows) || rows.DataList.Count > 512)
            { Fail("歌曲索引响应无效"); return; }
            DataDictionary found = null;
            for (int i = 0; i < rows.DataList.Count; i++)
                if (rows.DataList[i].TokenType == TokenType.DataDictionary && Text(rows.DataList[i].DataDictionary, "contentId") == jobId)
                { found = rows.DataList[i].DataDictionary; break; }
            if (found == null) { Fail("这首内容尚未登记，请重新搜索或输入链接"); return; }
            hintSlot = Number(found, "slot"); expectedKey = ResponseKey(found);
            if (!catalog.ValidSlot(hintSlot)) { Fail("播放编号无效"); return; }
            if (!jobNext && urlAccessGuide != null) urlAccessGuide.ApiRecovered();
            jobKind = 1; Schedule(); return;
        }
        if (Number(data, "statusProtocol") != 2)
        { FinishFailure("播放协议版本不匹配，请更新世界或后端", 0f, true); return; }
        DataToken lease;
        string key = ResponseKey(data);
        bool identityMatches = Text(data, "contentId") == jobId && Number(data, "slot") == hintSlot;
        if (!identityMatches || (expectedKey != "" && key != expectedKey))
        {
            InvalidateJobLease();
            if (session.IsReady) LookupAgain();
            else Fail("歌曲地址已更新，等待房间同步");
            return;
        }
        if (Text(data, "epoch") == "" || Text(data, "generation") == "" || Text(data, "sourceRevision") == "")
        { Fail("播放绑定响应无效"); return; }
        if (!jobNext && urlAccessGuide != null) urlAccessGuide.ApiRecovered();
        string status = Text(data, "errorCode");
        if (status == "SOURCE_REBIND_REQUIRED")
        {
            InvalidateJobLease();
            if (session.IsReady) LookupAgain();
            else Fail("歌曲地址已更新，等待房间同步");
            return;
        }
        string preparation = Text(data, "preparationState");
        string provider = jobId.StartsWith("ne:") ? "网易云" : "酷狗";
        if (preparation != "PREPARED")
        {
            if (jobNext) nextPrepared = ""; else currentPrepared = "";
            if (status == "AUTH_REQUIRED") { FinishFailure(provider + (jobId.StartsWith("ne:") ? "账号需要管理员重新扫码授权" : "账号需要重新授权，请授权后重试"), 0f, true); return; }
            if (status == "PROVIDER_DISABLED") { FinishFailure(provider + "播放服务尚未启用，请联系管理员", 0f, true); return; }
            if (status == "UPSTREAM_ERROR" || status == "UPSTREAM_REJECTED")
            { WaitForReply(provider + "取址暂时失败（" + status + "），等待重试", RetryDelay(data)); return; }
            if (status == "VERIFY_REQUIRED") { FinishFailure(provider + "账号需要管理员完成官方验证", 0f, true); return; }
            if (status == "FORMAT_UNSUPPORTED") { FinishFailure(provider + "歌曲音频格式暂不支持，请切换歌曲", 0f, true); return; }
            if (status == "UNAVAILABLE") { FinishFailure("当前歌曲版本不可用，可重试或切歌", 0f, true); return; }
            if (status == "IDENTITY_MISMATCH") { FinishFailure("返回音频与歌曲不一致，已拒绝播放，可重试或切歌", 0f, true); return; }
            string message = status == "AUTH_REFRESHING" ? "正在恢复" + provider + "授权，等待处理" :
                status == "AUTH_BACKOFF" ? provider + "授权恢复暂缓，等待重试" :
                status == "CDN_UNAVAILABLE" ? "媒体线路暂不可用，等待重试" :
                Text(data, "phase") == "verification" ? provider + "要求验证，等待处理" : "正在获取播放地址，请稍候";
            if (preparation == "FAILED" || preparation == "ACTION_REQUIRED")
            { FinishFailure(provider + "播放暂不可用（" + status + "），请联系管理员或切换歌曲", 0f, true); return; }
            if (preparation != "PREPARING" && preparation != "RETRY_WAIT")
            { Fail("播放状态响应无效，正在重试"); return; }
            WaitForReply(message, RetryDelay(data)); return;
        }
        if (Text(data, "epoch") == "" || Text(data, "generation") == "" || Text(data, "sourceRevision") == "" ||
            Text(data, "preparationGeneration") == "" || Text(data, "audioRevision") == "" ||
            !data.TryGetValue("leaseSeconds", TokenType.Double, out lease) || double.IsNaN(lease.Double) ||
            double.IsInfinity(lease.Double) || lease.Double <= 60 || lease.Double > 901)
        { Fail("播放有效期无效"); return; }
        float validUntil = sentAt + (float)lease.Double - 60f;
        if (Time.realtimeSinceStartup >= validUntil) { Fail("播放确认已过期，正在重试"); return; }
        RememberHint(jobId, hintSlot);
        string boundRevision = !session.IsReady ? Text(JobRow(), "audioRevision") :
            jobNext ? "" :
            session.player != null && session.player.controller != null ? session.player.controller.KtvAudioRevision : "";
        if (boundRevision != "" && boundRevision != Text(data, "audioRevision"))
        { FinishFailure("歌曲音源版本已更新，请重新点播", 0f, true); return; }
        if (jobNext) { nextKey = nextPrepared = key; nextUntil = validUntil; nextRenew = Time.realtimeSinceStartup + Random.Range(55f, 65f); }
        else
        {
            currentKey = currentPrepared = key; currentUntil = validUntil;
            currentRenew = Time.realtimeSinceStartup + (session.IsReady ? Random.Range(55f, 65f) : 300f);
            forceVerifyKey = "";
        }
        stoppedForExpiry = false;
        if (jobNext) { nextFailure = ""; nextRetryAt = 0; nextBlocked = false; }
        else { currentFailure = ""; currentRetryAt = 0; currentBlocked = false; LastError = ""; }
        busy = false;
        if (session.IsReady) session.AcceptPoolBinding(jobUid, jobNext, data);
    }

    private void LookupAgain()
    {
        if (++retries > 2) { Fail("播放地址繁忙，请稍后重试"); return; }
        jobKind = 0; expectedKey = ""; hintSlot = 0; Schedule();
    }

    private void InvalidateJobLease()
    {
        if (jobNext) { nextUntil = 0; nextPrepared = ""; }
        else { currentUntil = 0; currentPrepared = ""; }
    }

    private void WaitForReply(string message, float delay)
    {
        waitingReply = true; pollAt = Time.realtimeSinceStartup + Mathf.Max(5.1f, delay);
        if (!jobNext) { LastError = currentFailure = message; session.SetStatus(message); }
        else nextFailure = message;
    }

    private void Fail(string message)
    {
        if (receiver != null) receiver.Retire();
        receiver = null; pending = false;
        // Required API traffic may be blocked before the video decoder is used.
        // A local timeout must be sufficient to show help even without a callback.
        if (!jobNext && session != null && session.HasCurrent && JobStillRelevant() && !HasLease(session.Current) && urlAccessGuide != null)
            urlAccessGuide.ReportApiFailure(message);
        if (++retries <= 3 && Time.realtimeSinceStartup - startedAt < 90f) WaitForReply(message, 10f);
        else FinishFailure(message + "，可重试或切歌", 0f, true);
    }

    private string TaskKey(DataDictionary row)
    { return row == null ? "" : Number(row, "uid") + "|" + Text(row, "id") + "|" + BindingKey(row); }

    private void SyncTasks()
    {
        string current = session.HasCurrent ? TaskKey(session.Current) : "";
        var nextRow = session.NextToPrepare();
        string next = nextRow == null ? "" : TaskKey(nextRow);
        if (currentTask != current)
        { currentTask = current; forceVerifyKey = ""; currentFailure = ""; currentBlocked = false; currentRetryAt = 0; LastError = ""; }
        if (nextTask != next)
        { nextTask = next; nextFailure = ""; nextBlocked = false; nextRetryAt = 0; }
    }

    private float RetryDelay(DataDictionary data)
    {
        DataToken value;
        if (!data.TryGetValue("retryAfter", TokenType.Double, out value) || double.IsNaN(value.Double) ||
            double.IsInfinity(value.Double) || value.Double <= 0 || value.Double > 300) return 10f;
        return (float)value.Double;
    }

    private void FinishFailure(string message, float delay, bool terminal)
    {
        if (jobNext)
        { if (terminal) nextPrepared = ""; nextTask = TaskKey(JobRow()); nextFailure = message; nextBlocked = terminal; nextRetryAt = Time.realtimeSinceStartup + delay; }
        else
        {
            if (terminal) currentPrepared = "";
            currentTask = TaskKey(JobRow()); currentFailure = message; currentBlocked = terminal;
            currentRetryAt = Time.realtimeSinceStartup + delay; LastError = message;
            if (session != null && !HasLease(session.Current)) session.SetStatus(message);
        }
        Cancel();
    }

    public string CurrentStatus()
    {
        if (session == null || !session.HasCurrent || currentTask != TaskKey(session.Current) || HasLease(session.Current)) return "";
        return currentFailure;
    }

    // Only explicit local reload or a new room preparation clears a terminal task.
    public void RetryCurrent()
    {
        if (HallMediaSuspended) return;
        if (busy && !jobNext) Cancel();
        currentTask = session == null ? "" : TaskKey(session.Current);
        forceVerifyKey = session != null && session.HasCurrent ? BindingKey(session.Current) : "";
        currentKey = ""; currentUntil = 0; currentPrepared = "";
        currentFailure = ""; currentBlocked = false; currentRetryAt = 0; LastError = ""; nextTick = 0;
    }

    public void Cancel()
    {
        if (requests != null) requests.CancelString(this);
        if (receiver != null) receiver.Retire();
        receiver = null; busy = pending = queued = waitingReply = false;
    }

    private void OnDisable()
    {
        Cancel(); currentUntil = nextUntil = 0; currentPrepared = nextPrepared = ""; forceVerifyKey = "";
    }
}
