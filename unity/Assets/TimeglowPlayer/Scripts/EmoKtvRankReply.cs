using UdonSharp;
using VRC.SDK3.StringLoading;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvRankReply : UdonSharpBehaviour
{
    [System.NonSerialized] public EmoKtvRankClient owner;

    public override void OnStringLoadSuccess(IVRCStringDownload result)
    {
        if (owner != null) owner.Reply(this, result.Url, result.Result, 0);
    }

    public override void OnStringLoadError(IVRCStringDownload result)
    {
        if (owner != null) owner.Reply(this, result.Url, "", result.ErrorCode);
    }
}
