using System.Text;
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.SDK3.Data;
using VRC.SDK3.StringLoading;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvKeywordTransport : UdonSharpBehaviour
{
    public EmoKtvLibrary library;
    public EmoKtvRecommendClient recommendClient;
    public EmoKtvMediaInput mediaInput;
    public EmoKtvPlaylist playlistInput;
    public EmoKtvBiliBrowser biliBrowser;
    public VRCUrl[] biliOpenUrls;
    [HideInInspector] public int BiliSearchIndex;
    public EmoKtvRequestCoordinator requests;
    public EmoKtvKeywordTransport sharedUrlConfig;
    public EmoKtvStringReply[] replyReceivers;
    [System.NonSerialized] public int replyToken, replyErrorCode;
    [System.NonSerialized] public VRCUrl replyUrl;
    [System.NonSerialized] public string replyBody = "";
    public VRCUrl openUrl, neteaseOpenUrl, recommendOpenUrl, songImportOpenUrl, playlistImportOpenUrl, albumImportOpenUrl;
    public bool NumericImport, ImportSong, ImportAlbum;
    public string ImportId = "";
    public bool SearchNetease;
    private bool requestNetease, requestRecommend;
    public bool SearchNeteaseInput;
    public VRCUrl neteaseInputOpenUrl;
    private bool requestNeteaseInput;
    public VRCUrl DirectUrl;
    public bool UseDirect;
    [HideInInspector] public VRCUrl[] frameUrls;
    public VRCUrl[] closeUrls;
    public EmoKtvUrlCatalog urlCatalog;
    public string Keyword = "", Response = "", Error = "";
    public bool Busy;
    public int RequestCount;
    public float Elapsed, ResultElapsed;
    public const float ResponseTimeoutSeconds = 10f;
    public const float QueueTimeoutSeconds = 20f;

    private byte[] bytes, utf8Fallback;
    private VRCUrl utf16OpenUrl;
    private bool numericImport, requestImportSong, requestImportAlbum;
    private long numericValue;
    private int numericBits;
    private int slot = -1, phase, bitOffset, action;
    private bool pending, scheduled, cancelled, lastFrame;
    private bool dispatchQueued;
    private float sentAt;
    private int requestToken;
    private VRCUrl expectedUrl;
    private float nextRequestTime, started;
    private float lastProgressAt;
    private int retries;
    private bool closeWasSent, disabling;
    private EmoKtvStringReply activeReceiver, cleanupReceiver;

    public void BeginSearch()
    {
        if (Busy) return;
        if (sharedUrlConfig != null)
        {
            openUrl = sharedUrlConfig.openUrl;
            neteaseOpenUrl = sharedUrlConfig.neteaseOpenUrl;
            recommendOpenUrl = sharedUrlConfig.recommendOpenUrl;
            songImportOpenUrl = sharedUrlConfig.songImportOpenUrl;
            playlistImportOpenUrl = sharedUrlConfig.playlistImportOpenUrl;
            albumImportOpenUrl = sharedUrlConfig.albumImportOpenUrl;
            closeUrls = sharedUrlConfig.closeUrls;
            frameUrls = sharedUrlConfig.frameUrls;
        }
        Busy = true;
        requestRecommend = false;
        requestNetease = SearchNetease;
        requestNeteaseInput = SearchNetease && SearchNeteaseInput && playlistInput != null;
        Response = Error = "";
        ResultElapsed = 0;
        cancelled = false;
        closeWasSent = false; retries = 0;
        slot = -1;
        phase = bitOffset = RequestCount = 0;
        started = Time.realtimeSinceStartup;
        lastProgressAt = started;
        numericImport = NumericImport && !UseDirect && playlistInput != null && !requestNeteaseInput;
        requestImportSong = ImportSong;
        requestImportAlbum = ImportAlbum;
        numericValue = 0; numericBits = 12; bytes = null;
        utf8Fallback = null;
        utf16OpenUrl = VRCUrl.Empty;
        if (numericImport)
        {
            if (ImportId.Length < 1 || ImportId.Length > 16 || ImportId[0] == '0')
            { Error = "分享链接中的 ID 无效"; Finish(); return; }
            for (int i = 0; i < ImportId.Length; i++)
            {
                if (ImportId[i] < '0' || ImportId[i] > '9')
                { Error = "分享链接中的 ID 无效"; Finish(); return; }
                numericValue = numericValue * 10 + ImportId[i] - '0';
            }
            if (numericValue > 9007199254740991L)
            { Error = "分享链接中的 ID 无效"; Finish(); return; }
            long remaining = numericValue;
            while (remaining > 4095) { numericBits += 12; remaining >>= 12; }
        }
        else
        {
            bytes = Encoding.UTF8.GetBytes(Keyword);
            if (bytes.Length == 0 || bytes.Length > 480)
            { Error = "关键词过长，请缩短后重试"; Finish(); return; }
            SelectKeywordEncoding();
        }
        action = UseDirect ? 4 : 1;
        ReportKeywordProgress(false);
        Schedule();
    }

    private void SelectKeywordEncoding()
    {
        if (UseDirect || requestNeteaseInput || urlCatalog == null || (library == null && biliBrowser == null)) return;
        // The UTF-16 little-endian open request carries the first 12 bits.
        int utf16Bits = Keyword.Length * 16;
        if (utf16Bits > 480 * 8 || (utf16Bits + 11) / 12 >= 1 + (bytes.Length * 8 + 11) / 12) return;
        int provider = requestNetease ? 1 : 0;
        if (biliBrowser != null)
        {
            if (BiliSearchIndex == 0) provider = 2;
            else if (BiliSearchIndex == 1) provider = 3;
            else if (BiliSearchIndex == 4) provider = 4;
            else return;
        }
        byte[] utf16 = Encoding.Unicode.GetBytes(Keyword);
        VRCUrl open = urlCatalog.Utf16SearchOpen(provider, ReadKeywordFrame(utf16, 0, 12));
        if (VRCUrl.IsNullOrEmpty(open)) return;
        utf16OpenUrl = open;
        utf8Fallback = bytes;
        bytes = utf16;
    }

    private int ReadKeywordFrame(byte[] payload, int offset, int bits)
    {
        int at = offset / 8;
        int word = payload[at] << 8;
        if (at + 1 < payload.Length) word |= payload[at + 1];
        return (word >> (16 - offset % 8 - bits)) & ((1 << bits) - 1);
    }

    public bool IsRecommendActive() { return Busy && requestRecommend; }

    public void BeginRecommend(byte[] payload)
    {
        if (Busy || payload == null || payload.Length == 0 || payload.Length > 480) return;
        if (sharedUrlConfig != null)
        {
            recommendOpenUrl = sharedUrlConfig.recommendOpenUrl;
            closeUrls = sharedUrlConfig.closeUrls;
            frameUrls = sharedUrlConfig.frameUrls;
        }
        Busy = true;
        requestRecommend = true;
        requestNetease = false;
        requestNeteaseInput = false;
        numericImport = requestImportSong = requestImportAlbum = false;
        UseDirect = false;
        Response = Error = "";
        ResultElapsed = 0;
        cancelled = false;
        closeWasSent = false; retries = 0;
        slot = -1;
        phase = bitOffset = RequestCount = 0;
        started = Time.realtimeSinceStartup;
        lastProgressAt = started;
        utf8Fallback = null;
        utf16OpenUrl = VRCUrl.Empty;
        bytes = payload;
        action = 1;
        ReportKeywordProgress(false);
        Schedule();
    }

    public void CancelSearch()
    {
        if (!Busy) return;
        cancelled = true;
        if (requests != null) requests.CancelString(this);
        dispatchQueued = false;
        // Release the UI immediately. Known server slots are closed separately;
        // an in-flight receiver is never reassigned to the next search.
        AbandonPending();
        Finish();
    }

    private void Schedule()
    {
        if (!Busy || pending || scheduled) return;
        scheduled = true;
        SendCustomEventDelayedSeconds(nameof(SendNext), Mathf.Max(0.05f, nextRequestTime - Time.realtimeSinceStartup));
    }

    public void SendNext()
    {
        scheduled = false;
        if (!Busy || pending) return;
        if (Time.realtimeSinceStartup < nextRequestTime) { Schedule(); return; }
        if (dispatchQueued) return;
        if (requests == null) { Error = "请求调度未配置"; Finish(); return; }
        dispatchQueued = requests.QueueString(this, nameof(DispatchNext), action == 3 ? 1 : 2);
        if (!dispatchQueued) Schedule();
    }

    private void ReportKeywordProgress(bool waitingForResult)
    {
        if (cancelled || UseDirect || bytes == null) return;
        int total = (bytes.Length * 8 + 11) / 12;
        int confirmed = bitOffset / 12;
        if (requestRecommend && recommendClient != null) recommendClient.UpdateProgress(confirmed, total);
        else if (biliBrowser != null) biliBrowser.UpdatePinyinSearchProgress(confirmed, total, waitingForResult);
        else if (library != null) library.UpdateSongSearchProgress(confirmed, total, waitingForResult);
    }

    public float EstimateKeywordSendSeconds(float now, int confirmed, int total)
    {
        if (!Busy || UseDirect || total <= 0 || action == 3) return 0f;
        int unsent = total - confirmed;
        bool opensWithKeyword = action == 1 && !VRCUrl.IsNullOrEmpty(utf16OpenUrl);
        if (action == 1 && !opensWithKeyword && !pending) unsent++;
        else if (pending && (action == 2 || opensWithKeyword)) unsent--;
        if (unsent <= 0) return 0f;

        float interval = requests == null ? 5.1f : Mathf.Max(5.1f, requests.dataInterval);
        float earliest = nextRequestTime;
        if (requests != null) earliest = Mathf.Max(earliest, requests.lastStringSent + interval);
        // Replies and higher-priority queued requests can delay the next frame.
        return Mathf.Max(0f, earliest - now) + (unsent - 1) * interval;
    }

    public void DispatchNext()
    {
        dispatchQueued = false;
        if (!Busy || pending) return;
        VRCUrl url;
        if (action == 4) url = DirectUrl;
        else if (action == 1)
        {
            if (requestRecommend) url = recommendOpenUrl;
            else if (numericImport)
                url = requestImportAlbum ? albumImportOpenUrl : requestImportSong ? songImportOpenUrl : playlistImportOpenUrl;
            else if (!VRCUrl.IsNullOrEmpty(utf16OpenUrl)) url = utf16OpenUrl;
            else if (biliBrowser != null) url = biliOpenUrls[BiliSearchIndex];
            else url = requestNeteaseInput ? neteaseInputOpenUrl : requestNetease ? neteaseOpenUrl : openUrl;
        }
        else if (action == 3) url = closeUrls[slot];
        else
        {
            int remaining = (numericImport ? numericBits : bytes.Length * 8) - bitOffset;
            int bits = Mathf.Min(12, remaining);
            int value = numericImport ? (int)((numericValue >> (remaining - 12)) & 4095L)
                : ReadKeywordFrame(bytes, bitOffset, bits);
            lastFrame = remaining <= 12;
            int frame = !lastFrame ? value : bits == 4 ? 4096 + value : bits == 8 ? 4112 + value : 4368 + value;
            int index = (slot * 2 + phase) * 8464 + frame;
            VRCUrl[] frames = urlCatalog != null ? urlCatalog.transportFrames : frameUrls;
            if (frames == null || index < 0 || index >= frames.Length)
            { Error = "搜索配置不完整"; Finish(); return; }
            url = frames[index];
        }
        if (VRCUrl.IsNullOrEmpty(url)) { Error = "搜索地址未就绪，请重试"; Finish(); return; }
        expectedUrl = url;
        EmoKtvStringReply receiver = AvailableReceiver();
        if (receiver == null) { Error = "搜索接收器未配置，请检查播放器连接"; Finish(); return; }
        receiver.busy = true;
        receiver.token = ++requestToken;
        activeReceiver = receiver;
        pending = true;
        sentAt = Time.realtimeSinceStartup;
        lastProgressAt = sentAt;
        if (action == 3) closeWasSent = true;
        RequestCount++;
        nextRequestTime = Time.realtimeSinceStartup + 5.1f;
        if (action == 2 && lastFrame)
        {
            if (numericImport) playlistInput.TransportProgress("正在读取网易云内容…");
            ReportKeywordProgress(true);
        }
        VRCStringDownloader.LoadUrl(url, (VRC.Udon.Common.Interfaces.IUdonEventReceiver)receiver);
    }

    private EmoKtvStringReply CloneReceiver(EmoKtvStringReply source)
    {
        GameObject freshObject = VRCInstantiate(source.gameObject);
        freshObject.name = source.gameObject.name;
        freshObject.transform.SetParent(source.transform.parent, false);
        EmoKtvStringReply fresh = freshObject.GetComponent<EmoKtvStringReply>();
        fresh.InitializeReceiver(this);
        return fresh;
    }

    private EmoKtvStringReply ReplaceReceiver(int index)
    {
        EmoKtvStringReply old = replyReceivers[index];
        EmoKtvStringReply fresh = CloneReceiver(old);
        replyReceivers[index] = fresh;
        old.Retire();
        return fresh;
    }

    private EmoKtvStringReply AvailableReceiver()
    {
        if (replyReceivers == null) return null;
        int abandoned = -1;
        for (int i = 0; i < replyReceivers.Length; i++)
        {
            if (!Utilities.IsValid(replyReceivers[i])) continue;
            if (replyReceivers[i].abandoned) return ReplaceReceiver(i);
            if (!replyReceivers[i].busy) return replyReceivers[i];
            if (abandoned < 0) abandoned = i;
        }
        // DispatchNext is called only without a current pending request. Any
        // remaining busy receiver is abandoned; reclaim its slot with a clone.
        return abandoned < 0 ? null : ReplaceReceiver(abandoned);
    }

    private void AbandonPending()
    {
        if (pending && Utilities.IsValid(activeReceiver) && replyReceivers != null)
        {
            int index = -1;
            for (int i = 0; i < replyReceivers.Length; i++)
                if (replyReceivers[i] == activeReceiver) { index = i; break; }
            if (index >= 0) ReplaceReceiver(index);
            else activeReceiver.Retire();
        }
        activeReceiver = null;
        pending = false;
    }

    private void CloseAbandonedSlot()
    {
        if (disabling || slot < 0 || closeWasSent || closeUrls == null || slot >= closeUrls.Length || requests == null) return;
        EmoKtvStringReply template = null;
        if (replyReceivers != null)
            for (int i = 0; i < replyReceivers.Length; i++)
                if (Utilities.IsValid(replyReceivers[i])) { template = replyReceivers[i]; break; }
        if (template == null) return;
        // At most one cleanup object per transport, outside the four query slots.
        if (Utilities.IsValid(cleanupReceiver)) cleanupReceiver.Retire();
        cleanupReceiver = CloneReceiver(template);
        cleanupReceiver.BeginCleanup(closeUrls[slot], requests);
    }

    private bool RetryDirect()
    {
        // Open/frame requests mutate server state; never resend a possibly
        // accepted fragment. Direct searches are safe to retry once.
        if (cancelled || action != 4 || retries >= 1) return false;
        retries++; lastProgressAt = Time.realtimeSinceStartup;
        if (library != null) library.TransportProgress("请求响应较慢，正在重试一次…");
        if (mediaInput != null) mediaInput.TransportProgress("请求响应较慢，正在重试一次…");
        if (playlistInput != null) playlistInput.TransportProgress("请求响应较慢，正在重试读取…");
        Schedule();
        return true;
    }

    private void Update() { CheckTimeout(); }

    public void CheckTimeout()
    {
        if (!Busy) return;
        float now = Time.realtimeSinceStartup;
        float timeout = requestNeteaseInput && (action == 4 || action == 2 && lastFrame) ? 40f :
            playlistInput != null && (action == 4 || numericImport && action == 2 && lastFrame) ? 30f : ResponseTimeoutSeconds;
        if (pending && now - sentAt >= timeout)
        {
            AbandonPending();
            if (RetryDirect()) return;
            if (action != 3 || Response == "") Error = "搜索响应超时，请稍后重试";
            Finish();
        }
        else if (!pending && now - lastProgressAt >= QueueTimeoutSeconds)
        {
            if (action != 3 || Response == "") Error = "搜索排队超时，请重试";
            Finish();
        }
    }

    private void OnDisable()
    {
        disabling = true;
        if (requests != null) requests.CancelString(this);
        dispatchQueued = false;
        // Do not clone/reparent children during Unity's hierarchy activation
        // transition. Detach the old callback now, replace it on next dispatch.
        if (pending && Utilities.IsValid(activeReceiver)) activeReceiver.Abandon();
        activeReceiver = null; pending = false;
        if (Busy) { cancelled = true; Finish(); }
        disabling = false;
    }

    public void ReceiveStringSuccess()
    {
        if (!Busy || !pending || replyToken != requestToken || replyUrl == null || replyUrl.Get() != expectedUrl.Get()) return;
        pending = false;
        activeReceiver = null; lastProgressAt = Time.realtimeSinceStartup;
        if (action == 4)
        {
            Response = replyBody;
            ResultElapsed = Time.realtimeSinceStartup - started;
            Finish();
            return;
        }
        if (action == 3) { slot = -1; Finish(); return; }
        if (action == 2 && lastFrame)
        {
            Response = replyBody;
            ResultElapsed = Time.realtimeSinceStartup - started;
            if (!cancelled && requestRecommend && recommendClient != null) recommendClient.TransportResultReady();
            else if (!cancelled && biliBrowser != null) biliBrowser.PinyinSearchResult();
            else if (!cancelled && playlistInput != null) playlistInput.TransportResultReady();
            else if (!cancelled && mediaInput == null && library != null) library.TransportResultReady();
            action = 3;
            Schedule();
            return;
        }
        DataToken root, ok, number;
        if (!VRCJson.TryDeserializeFromJson(replyBody, out root) || root.TokenType != TokenType.DataDictionary ||
            !root.DataDictionary.TryGetValue("ok", TokenType.Boolean, out ok) || !ok.Boolean)
        {
            Error = library != null && root.TokenType == TokenType.DataDictionary ? library.SearchFailureMessage(root.DataDictionary) : "搜索响应无效，请重试";
            Finish(); return;
        }
        bool openedWithKeyword = action == 1 && !VRCUrl.IsNullOrEmpty(utf16OpenUrl);
        if (action == 1)
        {
            if (!root.DataDictionary.TryGetValue("slot", TokenType.Double, out number) || number.Double < 0 || number.Double >= closeUrls.Length)
            { Error = "搜索通道不可用，请重试"; Finish(); return; }
            slot = (int)number.Double;
            if (openedWithKeyword)
            {
                if (!root.DataDictionary.TryGetValue("phase", TokenType.Double, out number) || number.Double != 1)
                { Error = "搜索响应顺序异常，请重试"; Finish(); return; }
                phase = 1;
                bitOffset = 12;
                utf8Fallback = null;
            }
        }
        else
        {
            if (!root.DataDictionary.TryGetValue("phase", TokenType.Double, out number) || number.Double != (phase ^ 1))
            { Error = "搜索响应顺序异常，请重试"; Finish(); return; }
            phase ^= 1;
            bitOffset += 12;
            ReportKeywordProgress(false);
        }
        if (numericImport && playlistInput != null)
            playlistInput.TransportProgress("正在传送链接 " + (bitOffset / 12) + " / " + (numericBits / 12) + "…");
        action = cancelled ? 3 : 2;
        if (openedWithKeyword) ReportKeywordProgress(false);
        Schedule();
    }

    public void ReceiveStringError()
    {
        if (!Busy || !pending || replyToken != requestToken || replyUrl == null || replyUrl.Get() != expectedUrl.Get()) return;
        pending = false;
        activeReceiver = null; lastProgressAt = Time.realtimeSinceStartup;
        if (action == 1 && replyErrorCode == 404 && utf8Fallback != null)
        {
            bytes = utf8Fallback;
            utf8Fallback = null;
            utf16OpenUrl = VRCUrl.Empty;
            ReportKeywordProgress(false);
            Schedule();
            return;
        }
        if ((replyErrorCode == 0 || replyErrorCode == -1 || (replyErrorCode >= 500 && replyErrorCode <= 599)) && RetryDirect()) return;
        // A failed close must not discard an already completed search result.
        if (action != 3 || Response == "")
            Error = replyErrorCode == 503 ? "搜索服务繁忙或暂不可用，请稍后重试" :
                replyErrorCode == 410 ? "搜索已过期，请重新提交" : "搜索连接失败，请重试（" + replyErrorCode + "）";
        Finish();
    }

    private void Finish()
    {
        if (!Busy) return;
        if (requests != null) requests.CancelString(this);
        CloseAbandonedSlot(); slot = -1;
        dispatchQueued = scheduled = false;
        Busy = pending = false;
        Elapsed = Time.realtimeSinceStartup - started;
        bool wasRecommend = requestRecommend;
        requestRecommend = false;
        bytes = null;
        utf8Fallback = null;
        if (wasRecommend)
        {
            if (recommendClient != null)
            {
                if (cancelled) recommendClient.TransportCancelled();
                else if (Error != "") recommendClient.TransportFailed();
                else recommendClient.TransportSucceeded();
            }
            return;
        }
        if (biliBrowser != null)
        {
            biliBrowser.PinyinSearchFinished();
            return;
        }
        if (playlistInput != null)
        {
            if (cancelled) playlistInput.TransportCancelled();
            else if (Error != "") playlistInput.TransportFailed();
            else playlistInput.TransportSucceeded();
            return;
        }
        if (mediaInput != null)
        {
            if (cancelled) mediaInput.TransportCancelled();
            else if (Error != "") mediaInput.TransportFailed();
            else mediaInput.TransportSucceeded();
            return;
        }
        if (library == null) return;
        if (cancelled) library.TransportCancelled();
        else if (Error != "") library.TransportFailed();
        else library.TransportSucceeded();
    }
}
