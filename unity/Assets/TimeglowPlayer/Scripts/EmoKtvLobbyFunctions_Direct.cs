using UnityEngine;
using UnityEngine.UI;
using TMPro;
using VRC.SDK3.Components;
using VRC.SDKBase;

public partial class EmoKtvLobbyFunctions
{
    public VRCUrlInputField directField;
    public TMP_Text directStatus;
    public Button directSubmit;
    private int directSubmitFrame=-1,directTicket;
    private VRCUrl directPendingUrl;

    private void Start()
    {
        if (directField != null) directField.characterLimit = 0;
    }

    public void SubmitDirectInput() { directSubmitFrame=Time.frameCount+1; }
    public void ClearDirectInput()
    {
        directSubmitFrame=-1;
        if(directField!=null)directField.SetUrl(VRCUrl.Empty);
        if(directStatus!=null&&directTicket==0)directStatus.text="";
    }
    private void CancelDirectInput()
    {directTicket=0;if(directSubmit!=null)directSubmit.interactable=true;ClearDirectInput();}
    public void SubmitDirect()
    {
        directSubmitFrame=-1;
        if(ui==null||ui.NavigationSource()!=3||directField==null||!directField.gameObject.activeInHierarchy||directTicket>0)return;
        var url=directField.GetUrl();
        if(session==null){DirectMessage("播放会话尚未连接");return;}
        directTicket=session.RequestDirectTicket(url);
        if(directTicket<=0){directTicket=0;DirectMessage(session.StatusMessage);return;}
        directPendingUrl=url;if(directSubmit!=null)directSubmit.interactable=false;
        DirectMessage("正在加入播放列表…");
    }
    private void UpdateDirectInput()
    {
        if(directSubmitFrame>=0&&Time.frameCount>=directSubmitFrame)SubmitDirect();
        if(directTicket<=0||session==null)return;
        if(session.CompletedRequestId!=directTicket)
        {
            if(session.RequestPending(directTicket))return;
            directTicket=0;if(directSubmit!=null)directSubmit.interactable=true;
            DirectMessage("入队结果未确认，请检查播放列表后重试");return;
        }
        string message=session.CompletedRequestMessage;
        bool success=session.CompletedRequestConfirmed&&(message.StartsWith("已点歌")||message.Contains("已在"));
        directTicket=0;if(directSubmit!=null)directSubmit.interactable=true;
        if(success&&directPendingUrl!=null&&directField!=null&&directField.GetUrl().Get()==directPendingUrl.Get())directField.SetUrl(VRCUrl.Empty);
        DirectMessage(message);
    }
    private void DirectMessage(string message)
    {if(directStatus!=null)directStatus.text=message;Status(message);}
}
