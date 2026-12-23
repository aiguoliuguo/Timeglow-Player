using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.SDK3.StringLoading;

// One local receiver per dispatched request. A late callback can never borrow a new token.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvPoolReply : UdonSharpBehaviour
{
    [System.NonSerialized] public EmoKtvUrlPoolClient owner;
    [System.NonSerialized] public EmoKtv888MediaPanel room888;
    [System.NonSerialized] public int token;
    private bool finished;

    public void Retire()
    {
        finished = true; owner = null; room888 = null;
        gameObject.SetActive(false);
        Destroy(gameObject);
    }

    public override void OnStringLoadSuccess(IVRCStringDownload result)
    {
        if (finished) return;
        if (room888 != null)
        {
            room888.ReceivePlaybackReply(result.Url, result.Result, 0, token);
            Retire();
            return;
        }
        if (owner == null) return;
        var target = owner;
        target.replyToken = token; target.replyUrl = result.Url;
        target.replyBody = result.Result; target.replyError = 0;
        target.ReceiveReply(); target.replyBody = "";
        Retire();
    }

    public override void OnStringLoadError(IVRCStringDownload result)
    {
        if (finished) return;
        if (room888 != null)
        {
            room888.ReceivePlaybackReply(result.Url, "", result.ErrorCode == 0 ? -1 : result.ErrorCode, token);
            Retire();
            return;
        }
        if (owner == null) return;
        var target = owner;
        target.replyToken = token; target.replyUrl = result.Url;
        target.replyBody = ""; target.replyError = result.ErrorCode == 0 ? -1 : result.ErrorCode;
        target.ReceiveReply();
        Retire();
    }
}
