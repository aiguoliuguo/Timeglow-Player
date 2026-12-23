namespace EmoHome888
{
using UdonSharp;
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvPageRequestView : UdonSharpBehaviour
{
    [System.NonSerialized] public EmoKtvPageRequestStatus current;
    public bool Present(EmoKtvPageRequestStatus candidate, bool visible)
    {
        if (!visible)
        {
            if (current != candidate) return false;
            current = null; return true;
        }
        if (current == candidate) return true;
        if (current != null && (current.Active || current.Failed || current.PresentationLoading) &&
            (current.visibilityRoot == null || current.visibilityRoot.activeInHierarchy) &&
            (current.displayPriority > candidate.displayPriority ||
                current.displayPriority == candidate.displayPriority && current.BeganAt > candidate.BeganAt)) return false;
        current = candidate; return true;
    }
    public void CancelCurrent() { if (current != null) current.CancelClicked(); }
    public void RetryCurrent() { if (current != null) current.RetryClicked(); }
}

}
