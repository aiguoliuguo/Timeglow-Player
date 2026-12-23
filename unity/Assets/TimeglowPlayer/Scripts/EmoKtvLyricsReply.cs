using UdonSharp;
using UnityEngine;
using VRC.SDK3.Image;
using VRC.SDK3.StringLoading;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvLyricsReply : UdonSharpBehaviour
{
    [System.NonSerialized] public EmoKtvLyricsScreen owner;
    [System.NonSerialized] public string bindingKey;
    [System.NonSerialized] public int token;
    private bool retired;

    public void Retire()
    {
        retired = true; owner = null;
        gameObject.SetActive(false); Destroy(gameObject);
    }

    public override void OnStringLoadSuccess(IVRCStringDownload result)
    {
        if (!retired && owner != null) owner.ReceiveMetadata(result, token, bindingKey, true);
        Retire();
    }

    public override void OnStringLoadError(IVRCStringDownload result)
    {
        if (!retired && owner != null) owner.ReceiveMetadata(result, token, bindingKey, false);
        Retire();
    }

    public override void OnImageLoadSuccess(IVRCImageDownload result)
    {
        if (!retired && owner != null) owner.ReceiveCover(result, token, bindingKey, true);
        else result.Dispose();
        Retire();
    }

    public override void OnImageLoadError(IVRCImageDownload result)
    {
        if (!retired && owner != null) owner.ReceiveCover(result, token, bindingKey, false);
        else result.Dispose();
        Retire();
    }
}
