namespace EmoHome888
{
using UdonSharp;
using VRC.SDK3.StringLoading;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvBiliCatalogReply : UdonSharpBehaviour
{
    [System.NonSerialized] public EmoKtvBiliCatalog owner;
    [System.NonSerialized] public int token;
    public void Retire() { owner = null; gameObject.SetActive(false); Destroy(gameObject); }
    public override void OnStringLoadSuccess(IVRCStringDownload result)
    { if (owner != null) owner.Receive(token, result.Url, result.Result, 0); Retire(); }
    public override void OnStringLoadError(IVRCStringDownload result)
    { if (owner != null) owner.Receive(token, result.Url, "", result.ErrorCode); Retire(); }
}

}
