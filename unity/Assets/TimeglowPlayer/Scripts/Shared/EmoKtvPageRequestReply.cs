namespace EmoHome888
{
using UdonSharp;
using UnityEngine;
using VRC.SDK3.StringLoading;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvPageRequestReply : UdonSharpBehaviour
{
    [System.NonSerialized] public EmoKtvPageRequestStatus status;
    [System.NonSerialized] public int generation;
    public override void OnStringLoadSuccess(IVRCStringDownload result)
    {
        if (status != null) status.Receive(generation, result.Url, result.Result, 0);
        Retire();
    }
    public override void OnStringLoadError(IVRCStringDownload result)
    {
        if (status != null) status.Receive(generation, result.Url, "", result.ErrorCode);
        Retire();
    }
    public void Retire() { status = null; Destroy(gameObject); }
}

}
