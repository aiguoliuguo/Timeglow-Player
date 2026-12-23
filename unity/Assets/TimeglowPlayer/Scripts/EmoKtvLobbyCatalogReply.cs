using UdonSharp;
using VRC.SDK3.StringLoading;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvLobbyCatalogReply : UdonSharpBehaviour
{
    [System.NonSerialized] public EmoKtvLobbyFunctions owner;
    [System.NonSerialized] public int token;
    [System.NonSerialized] public bool biliSelection;
    private bool retired;
    public void Dispatch()
    { if (!retired && biliSelection && owner != null) owner.DispatchBiliSelection(token); }
    public void Retire()
    {
        if (retired) return;
        if (owner != null && owner.requests != null) owner.requests.CancelString(this);
        retired = true; owner = null; gameObject.SetActive(false); Destroy(gameObject);
    }
    public override void OnStringLoadSuccess(IVRCStringDownload result)
    {
        if (!retired && owner != null)
        {
            if (biliSelection) owner.ReceiveBiliSelection(token, result.Url, result.Result, true);
            else owner.ReceiveChart(token, result.Url, result.Result, true);
        }
        Retire();
    }
    public override void OnStringLoadError(IVRCStringDownload result)
    {
        if (!retired && owner != null)
        {
            if (biliSelection) owner.ReceiveBiliSelection(token, result.Url, "", false);
            else owner.ReceiveChart(token, result.Url, "", false);
        }
        Retire();
    }
}
