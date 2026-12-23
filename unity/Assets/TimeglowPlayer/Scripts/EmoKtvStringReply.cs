using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.SDK3.StringLoading;

// Reused only after a completed callback. Abandoned receivers are replaced by
// a different local object, so late same-URL callbacks cannot inherit a new token.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvStringReply : UdonSharpBehaviour
{
    public EmoKtvKeywordTransport transport;
    [System.NonSerialized] public bool busy;
    [System.NonSerialized] public int token;
    [System.NonSerialized] public bool cleanup;
    [System.NonSerialized] public bool abandoned;
    [System.NonSerialized] public VRCUrl cleanupUrl;
    [System.NonSerialized] public EmoKtvRequestCoordinator coordinator;
    private bool cleanupSent;
    private float cleanupStarted;

    public void InitializeReceiver(EmoKtvKeywordTransport owner)
    {
        transport = owner; busy = cleanup = cleanupSent = abandoned = false; token = 0;
        coordinator = null; cleanupUrl = VRCUrl.Empty;
    }

    public void BeginCleanup(VRCUrl url, EmoKtvRequestCoordinator scheduler)
    {
        cleanupUrl = url; coordinator = scheduler; transport = null;
        cleanup = busy = true; cleanupSent = false; cleanupStarted = Time.realtimeSinceStartup;
        if (coordinator == null || !coordinator.QueueString(this, nameof(DispatchCleanup), 1)) Retire();
    }

    public void DispatchCleanup()
    {
        if (!busy || !cleanup || cleanupSent) return;
        cleanupSent = true; cleanupStarted = Time.realtimeSinceStartup;
        VRCStringDownloader.LoadUrl(cleanupUrl, (VRC.Udon.Common.Interfaces.IUdonEventReceiver)this);
    }

    private void Update()
    {
        if (cleanup && busy && Time.realtimeSinceStartup - cleanupStarted >= (cleanupSent ? 10f : 20f)) Retire();
    }

    public void Retire()
    {
        busy = false; transport = null;
        if (coordinator != null) coordinator.CancelString(this);
        coordinator = null; cleanup = false;
        gameObject.SetActive(false);
        Destroy(gameObject);
    }

    public void Abandon()
    {
        busy = false; abandoned = true; transport = null;
    }

    public override void OnStringLoadSuccess(IVRCStringDownload result)
    {
        if (!busy) return;
        if (cleanup) { Retire(); return; }
        busy = false;
        if (transport == null) return;
        transport.replyToken = token;
        transport.replyUrl = result.Url;
        transport.replyBody = result.Result;
        transport.ReceiveStringSuccess();
        transport.replyBody = "";
    }

    public override void OnStringLoadError(IVRCStringDownload result)
    {
        if (!busy) return;
        if (cleanup) { Retire(); return; }
        busy = false;
        if (transport == null) return;
        transport.replyToken = token;
        transport.replyUrl = result.Url;
        transport.replyErrorCode = result.ErrorCode;
        transport.ReceiveStringError();
    }
}
