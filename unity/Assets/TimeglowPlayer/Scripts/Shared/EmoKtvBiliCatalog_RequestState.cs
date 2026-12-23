namespace EmoHome888
{
public partial class EmoKtvBiliCatalog
{
    public EmoKtvPageRequestStatus requestStatus;
    public void PageRequestCompleted()
    {
        Receive(requestStatus.OwnerToken, requestStatus.ResponseUrl, requestStatus.Response, requestStatus.ErrorCode);
    }
    public void RetryPageRequest()
    {
        Loading = pending = true; token = requestStatus.OwnerToken;
        attempts = 0; browseFailed = false; Error = "";
    }
    public void CancelPageRequest()
    {
        Cancel(); browseFailed = true; token++;
        RefreshOwner();
    }
}

}
