namespace EmoHome888
{
using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using VRC.SDKBase;
using VRC.SDK3.StringLoading;
using VRC.Udon.Common.Interfaces;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvPageRequestStatus : UdonSharpBehaviour
{
    public EmoKtvRequestCoordinator requests;
    public EmoKtvConnectionSession connectionSession;
    public EmoKtvPageRequestView view;
    public int displayPriority = 10;
    public string taskName = "";
    [System.NonSerialized] public float BeganAt;
    public UdonSharpBehaviour owner;
    public string completionEvent, retryEvent, cancelEvent;
    public GameObject visibilityRoot, surface;
    public TMP_Text label;
    public RectTransform fill;
    public Button cancelButton, retryButton;
    public EmoKtvPageRequestReply replyTemplate;
    public float responseTimeout = 30f;
    public bool cancelWhenHidden = true;
    [System.NonSerialized] public bool Active, Waiting, Failed, NativeMode, Delivering, ServiceBusy;
    [System.NonSerialized] public bool PresentationLoading;
    [System.NonSerialized] public bool PresentationRetry;
    [System.NonSerialized] public int OwnerToken, ErrorCode, Confirmed, Total;
    [System.NonSerialized] public VRCUrl ResponseUrl;
    [System.NonSerialized] public string Response = "", Message = "";
    [System.NonSerialized] public float RetryAt;
    [System.NonSerialized] public int ReplyGeneration, ReplyError;
    [System.NonSerialized] public VRCUrl ReplyUrl;
    [System.NonSerialized] public string ReplyBody;
    private EmoKtvKeywordTransport transport;
    private EmoKtvPageRequestReply receiver;
    private VRCUrl nativeUrl;
    private int generation;
    private bool pending, queued, scopeWasVisible;
    private float sentAt, nextPaint;

    public void BeginTransport(EmoKtvKeywordTransport source)
    {
        Cancel(); BeganAt = Time.realtimeSinceStartup; transport = source; NativeMode = false;
        Active = true; Failed = Waiting = false;
        Confirmed = Total = 0; Message = "正在准备请求…";
        Paint();
    }
    public void Progress(int confirmed, int total, bool waitingForResult)
    {
        Confirmed = confirmed; Total = total;
        Message = waitingForResult || total <= 0 ? "正在获取结果…" : "正在传输…";
        Paint();
    }
    public void Load(VRCUrl url, int token)
    {
        Cancel(); BeganAt = Time.realtimeSinceStartup; NativeMode = true; transport = null;
        nativeUrl = url; OwnerToken = token; Active = true;
        Failed = Waiting = false; Message = "正在加载…";
        Confirmed = Total = 0;
        SendNative();
    }
    public void Queue(VRCUrl url, int token)
    {
        Cancel(); BeganAt = Time.realtimeSinceStartup; NativeMode = true; transport = null; nativeUrl = url;
        OwnerToken = token; Active = Waiting = true; Failed = ServiceBusy = false;
        Confirmed = Total = 0; Message = "正在等待发送…";
        RetryAt = Time.realtimeSinceStartup; Paint();
    }
    private void SendNative()
    {
        queued = false;
        if (!Active || !NativeMode) return;
        if (replyTemplate == null || VRCUrl.IsNullOrEmpty(nativeUrl))
        { Complete("", -2); return; }
        if (connectionSession != null && connectionSession.IsPrivate(nativeUrl) && !connectionSession.CanLoad(null))
        { Waiting = true; RetryAt = Time.realtimeSinceStartup + .1f; return; }
        if (receiver != null) receiver.Retire();
        var clone = VRCInstantiate(replyTemplate.gameObject);
        clone.transform.SetParent(transform, false); clone.SetActive(true);
        receiver = clone.GetComponent<EmoKtvPageRequestReply>();
        receiver.status = this; receiver.generation = ++generation;
        pending = true; Waiting = false; sentAt = Time.realtimeSinceStartup;
        RetryAt = sentAt + 5.1f; Message = "正在加载…"; Paint();
        if (connectionSession != null && connectionSession.IsPrivate(nativeUrl)) connectionSession.Load(nativeUrl, receiver, null);
        else VRCStringDownloader.LoadUrl(nativeUrl, (IUdonEventReceiver)receiver);
    }
    public void DispatchRetry() { if (Active && NativeMode && Waiting) SendNative(); }
    public void Receive(int receivedGeneration, VRCUrl url, string body, int error)
    {
        ReplyGeneration = receivedGeneration; ReplyUrl = url; ReplyBody = body; ReplyError = error;
        ReceiveResponse();
    }
    public void ReceiveResponse()
    {
        int receivedGeneration = ReplyGeneration; VRCUrl url = ReplyUrl; string body = ReplyBody; int error = ReplyError;
        if (!Active || !pending || receivedGeneration != generation || url == null ||
            nativeUrl == null || url.Get() != nativeUrl.Get()) return;
        pending = false; receiver = null;
        if (error == 503)
        {
            Waiting = ServiceBusy = true; Message = "服务繁忙，正在等待…";
            RetryAt = Mathf.Max(RetryAt, Time.realtimeSinceStartup + .05f);
            Paint(); return;
        }
        Complete(body, error);
    }
    private void Complete(string body, int error)
    {
        pending = queued = false; Response = body; ErrorCode = error; ResponseUrl = nativeUrl;
        Active = Waiting = false;
        if (error == 0) Succeed(); else Fail(error == -1 ? "请求超时，请重试" : "请求失败（" + error + "），请重试");
        if (owner != null && completionEvent != "")
        { Delivering = true; owner.SendCustomEvent(completionEvent); Delivering = false; }
    }
    public void ContinueWaiting(string message, int confirmed, int total)
    {
        Active = Waiting = true; Failed = ServiceBusy = false;
        Message = message; Confirmed = confirmed; Total = total;
        RetryAt = Mathf.Max(RetryAt, Time.realtimeSinceStartup + .05f); Paint();
    }
    public void Succeed()
    {
        Active = Waiting = Failed = false; Message = ""; Paint();
    }
    public void SetPresentationLoading(bool value)
    {
        if (PresentationLoading == value) return;
        PresentationLoading = value; Paint();
    }
    public void Fail(string message)
    {
        Active = Waiting = false; Failed = true; Message = message; Paint();
    }
    public void Cancel()
    {
        if (Delivering) return;
        generation++; if (requests != null) requests.CancelString(this);
        if (receiver != null) receiver.Retire(); receiver = null;
        pending = queued = Active = Waiting = Failed = PresentationLoading = PresentationRetry = false;
        Message = ""; Paint();
    }
    public void CancelClicked()
    {
        if (!Active && !PresentationLoading) return;
        bool presentation = PresentationLoading && !Active;
        Cancel();
        PresentationRetry = presentation;
        Delivering = true;
        if (owner != null && cancelEvent != "") owner.SendCustomEvent(cancelEvent);
        Delivering = false; Fail("已取消请求");
    }
    public void RetryClicked()
    {
        if (Active || !Failed || owner == null) return;
        if (PresentationRetry)
        { Delivering = true; owner.SendCustomEvent(retryEvent); Delivering = false; return; }
        if (!NativeMode) { owner.SendCustomEvent(retryEvent); return; }
        Delivering = true; owner.SendCustomEvent(retryEvent); Delivering = false;
        generation++; Active = Waiting = true; Failed = pending = queued = false;
        RetryAt = Mathf.Max(RetryAt, Time.realtimeSinceStartup);
        Message = "等待重试…"; Paint();
    }
    private void Update()
    {
        bool visible = visibilityRoot == null || visibilityRoot.activeInHierarchy;
        if (cancelWhenHidden && !visible && scopeWasVisible && (Active || PresentationLoading))
        {
            Cancel(); Delivering = true;
            if (owner != null && cancelEvent != "") owner.SendCustomEvent(cancelEvent);
            Delivering = false;
        }
        scopeWasVisible = visible;
        float now = Time.realtimeSinceStartup;
        if (Active && NativeMode)
        {
            if (pending && now - sentAt >= responseTimeout)
            {
                if (receiver != null) receiver.Retire(); receiver = null; generation++;
                Complete("", -1);
            }
            else if (Waiting && !pending && !queued && now >= RetryAt && requests != null)
            {
                queued = requests.QueueString(this, nameof(DispatchRetry), 12);
                if (!queued) RetryAt = now + 5.1f;
            }
        }
        if (Active && !NativeMode && transport != null)
        {
            Waiting = ServiceBusy = transport.WaitingForService; RetryAt = transport.BusyRetryAt;
        }
        if (now >= nextPaint) { nextPaint = now + .2f; Paint(); }
    }
    private void Paint()
    {
        bool holding = PresentationLoading && !Active && !Failed;
        bool show = (Active || Failed || holding) && (visibilityRoot == null || visibilityRoot.activeInHierarchy);
        if (view != null && !view.Present(this, show)) return;
        if (surface != null && surface.activeSelf != show) surface.SetActive(show);
        if (!show) return;
        if (cancelButton != null) cancelButton.gameObject.SetActive(Active || holding);
        if (retryButton != null) retryButton.gameObject.SetActive(Failed && !Active);
        if (fill != null)
        {
            fill.transform.parent.gameObject.SetActive(Active || holding);
            if (Total > 0 && !holding) { fill.anchorMin = Vector2.zero; fill.anchorMax = new Vector2(Mathf.Clamp01((float)Confirmed / Total), 1f); }
            else
            {
                float at = Mathf.Repeat(Time.realtimeSinceStartup / 1.4f, 1.3f) - .3f;
                fill.anchorMin = new Vector2(Mathf.Clamp01(at), 0f); fill.anchorMax = new Vector2(Mathf.Clamp01(at + .3f), 1f);
            }
        }
        string text = holding ? "正在加载…" : Message;
        if (Waiting && !holding)
        {
            int seconds = Mathf.CeilToInt(Mathf.Max(0f, RetryAt - Time.realtimeSinceStartup));
            text = (ServiceBusy ? "服务繁忙，正在等待…" : Message) + "\n" + (Total > 0 ? Confirmed + " / " + Total + " 段 · " : "") +
                (seconds > 0 ? seconds + " 秒后重试" : "等待发送");
        }
        else if (Active && Total > 0) text += "\n" + Confirmed + " / " + Total + " 段";
        if (taskName != "") text = taskName + " · " + text;
        if (label != null && label.text != text) label.text = text;
    }
    private void OnDisable() { Cancel(); }
}

}
