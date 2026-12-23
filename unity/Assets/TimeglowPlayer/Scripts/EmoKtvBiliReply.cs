using UdonSharp;
using VRC.SDK3.Image;
using VRC.SDK3.StringLoading;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvBiliReply : UdonSharpBehaviour
{
    [System.NonSerialized] public EmoKtvBiliBrowser browser;
    [System.NonSerialized] public int token;
    [System.NonSerialized] public bool rankingAtlas;

    public void Retire()
    {
        browser = null;
        gameObject.SetActive(false);
        Destroy(gameObject);
    }

    public override void OnStringLoadSuccess(IVRCStringDownload result)
    {
        if (browser != null) browser.ReceivePage(token, result.Result);
        Retire();
    }

    public override void OnStringLoadError(IVRCStringDownload result)
    {
        if (browser != null) browser.ReceivePage(token, "");
        Retire();
    }

    public override void OnImageLoadSuccess(IVRCImageDownload result)
    {
        if (browser != null && rankingAtlas) browser.ReceiveRankingAtlas(token, result);
        else if (browser != null) browser.ReceiveAtlas(token, result);
        else result.Dispose();
        Retire();
    }

    public override void OnImageLoadError(IVRCImageDownload result)
    {
        if (browser != null && rankingAtlas) browser.ReceiveRankingAtlas(token, null);
        else if (browser != null) browser.ReceiveAtlas(token, null);
        result.Dispose();
        Retire();
    }
}
