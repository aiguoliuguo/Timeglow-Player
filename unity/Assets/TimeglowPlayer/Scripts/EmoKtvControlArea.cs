using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

[DefaultExecutionOrder(-50)]
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvControlArea : UdonSharpBehaviour
{
    [Tooltip("Edit the disabled BoxCollider's Center and Size to adjust the operation area.")]
    public BoxCollider operationBounds;
    public CanvasGroup controlGroup;
    public EmoKtvPlaybackControls controls;
    private bool initialized, allowed;

    public bool ContainsWorldPosition(Vector3 position)
    {
        if (!enabled || !gameObject.activeInHierarchy || operationBounds == null ||
            !operationBounds.gameObject.activeInHierarchy) return false;
        Vector3 offset = operationBounds.transform.InverseTransformPoint(position) - operationBounds.center;
        Vector3 half = operationBounds.size * .5f;
        return Mathf.Abs(offset.x) <= half.x && Mathf.Abs(offset.y) <= half.y && Mathf.Abs(offset.z) <= half.z;
    }

    public bool CanUseControls()
    {
        VRCPlayerApi local = Networking.LocalPlayer;
        return Utilities.IsValid(local) && ContainsWorldPosition(local.GetPosition());
    }

    private void Start() { RefreshAccess(); }
    private void Update() { RefreshAccess(); }

    public void RefreshAccess()
    {
        bool current = CanUseControls();
        if (initialized && current == allowed) return;
        initialized = true;
        allowed = current;
        if (!allowed && controls != null) controls.CancelSeek();
        if (controlGroup != null)
        {
            controlGroup.interactable = allowed;
            controlGroup.blocksRaycasts = allowed;
        }
        if (controls != null) controls.RefreshView();
    }

    private void OnDisable()
    {
        initialized = false;
        if (controls != null) controls.CancelSeek();
        if (controlGroup != null)
        {
            controlGroup.interactable = false;
            controlGroup.blocksRaycasts = false;
        }
    }
}
