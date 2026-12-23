using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.SDK3.Components;
using VRC.Udon.Common;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvPanelSummon : UdonSharpBehaviour
{
    public Canvas panelCanvas;
    public VRCPickup panelPickup;
    public Collider pickupCollider;
    public GameObject pickupVisual;
    public GameObject dockRoot;
    public EmoKtv888PanelLock interactionLock;
    public BoxCollider privateRoomRegion;
    public BoxCollider sleepRoomRegion;
    public BoxCollider rooftopRegion;
    public EmoKtvPanelSummon sleepRoomSummon;
    // Optional receiver for the independently versioned 888 panel.
    public EmoHome888.EmoKtvPanelSummon independentRoomSummon;
    public bool routedOnly;
    public InputField[] textInputs;
    public VRCUrlInputField[] urlInputs;
    public TMPro.TMP_InputField[] internalInputs;
    public EmoHome888.EmoKtvKeyboard sharedKeyboard;
    public float holdSeconds = 0.6f;
    public float distance = 1.2f;
    public float width = 1.4f;
    public float verticalOffset = -0.15f;
    public bool IsSummoned;
    public bool shortcutsEnabled = true;
    private bool leftHeld, rightHeld, waitForRelease;
    private float heldTime;
    private Vector3 originalPosition, originalScale;
    private Quaternion originalRotation;
    private Vector3 gripPosition, gripScale;
    private Quaternion gripRotation;
    private bool followingPickup;
    private Vector3 heldPositionOffset;
    private Quaternion heldRotationOffset;
    private int heldPoseSource;
    private bool initialized;
    private int summonedRegionMask;
    private bool shortcutRoom, shortcutRegionKnown;

    private void Start()
    {
        RememberOriginalTransform();
        SetPickupAvailable(false);
    }

    private void RememberOriginalTransform()
    {
        if (initialized) return;
        Transform target = panelCanvas.transform;
        originalPosition = target.localPosition;
        originalRotation = target.localRotation;
        originalScale = target.localScale;
        var pinyin = panelCanvas.GetComponentInChildren<HX2xianglong90.HXIME.PinyinLM>(true);
        if (pinyin != null) pinyin._DetachScoreCapture();
        // Keep the dock at the authored location when the panel moves or scales.
        if (dockRoot != null)
        {
            Transform dock = dockRoot.transform;
            Vector3 dockPosition = dock.position;
            Quaternion dockRotation = dock.rotation;
            dock.SetParent(target.parent, true);
            // A nested Canvas becoming a root Canvas can override its RectTransform pose.
            dock.SetPositionAndRotation(dockPosition, dockRotation);
            dockRoot.SetActive(false);
        }
        if (panelPickup != null)
        {
            gripPosition = panelPickup.transform.localPosition;
            gripRotation = panelPickup.transform.localRotation;
            gripScale = panelPickup.transform.localScale;
        }
        initialized = true;
    }

    private void SetPickupAvailable(bool available)
    {
        if (panelPickup != null) panelPickup.pickupable = available;
        if (pickupCollider != null)
            pickupCollider.enabled = available && (panelPickup == null || !panelPickup.IsHeld);
        if (pickupVisual != null) pickupVisual.SetActive(available);
    }

    private void ReleasePickup()
    {
        SetPickupAvailable(false);
        if (panelPickup != null && panelPickup.IsHeld) panelPickup.Drop();
        followingPickup = false;
    }

    private void ResetGripTransform()
    {
        if (panelPickup == null) return;
        Transform grip = panelPickup.transform;
        grip.localPosition = gripPosition;
        grip.localRotation = gripRotation;
        grip.localScale = gripScale;
    }

    public override void PostLateUpdate()
    {
        if (!initialized || !IsSummoned || panelPickup == null) return;
        bool held = panelPickup.IsHeld;
        // The native pickup can snap this child in front of the UI before we reset it.
        // Keep its collider out of the click ray until the grab is released.
        if (pickupCollider != null) pickupCollider.enabled = !held;
        if (!held)
        {
            // Never copy the pickup's final/drop pose back into the visible panel.
            followingPickup = false;
            ResetGripTransform();
            return;
        }
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player)) return;
        VRCPlayerApi.TrackingDataType source = VRCPlayerApi.TrackingDataType.Head;
        if (player.IsUserInVR())
        {
            if (panelPickup.currentHand == VRC_Pickup.PickupHand.None) return;
            source = panelPickup.currentHand == VRC_Pickup.PickupHand.Left
                ? VRCPlayerApi.TrackingDataType.LeftHand : VRCPlayerApi.TrackingDataType.RightHand;
        }
        // Track the actual hand (desktop: view), independently of default pickup snapping.
        VRCPlayerApi.TrackingData pose = player.GetTrackingData(source);
        FollowHeldPose(pose.position, pose.rotation, (int)source);
        ResetGripTransform();
    }

    private void FollowHeldPose(Vector3 position, Quaternion rotation, int source)
    {
        Transform target = panelCanvas.transform;
        if (!followingPickup || heldPoseSource != source)
        {
            // The canvas has not moved with its pickup child. Rebase without moving it,
            // including when changing hands, regardless of the child's snapped pose.
            Quaternion inverse = Quaternion.Inverse(rotation);
            heldPositionOffset = inverse * (target.position - position);
            heldRotationOffset = inverse * target.rotation;
            heldPoseSource = source;
            followingPickup = true;
            return;
        }
        target.SetPositionAndRotation(position + rotation * heldPositionOffset,
            rotation * heldRotationOffset);
    }

    public override void InputUse(bool value, UdonInputEventArgs args)
    {
        if (args.handType == HandType.LEFT) leftHeld = value;
        if (args.handType == HandType.RIGHT) rightHeld = value;
    }

    public bool HasPanelUseInput()
    {
        var player = Networking.LocalPlayer;
        return Input.GetKey(KeyCode.E) || (Utilities.IsValid(player) && player.IsUserInVR() && (leftHeld || rightHeld));
    }

    private void Update()
    {
        if (initialized && pickupCollider != null)
            pickupCollider.enabled = IsSummoned && (panelPickup == null || !panelPickup.IsHeld);
        if (!shortcutsEnabled)
        {
            heldTime = 0f;
            waitForRelease = true;
            return;
        }
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player)) return;
        Vector3 position = player.GetPosition();
        if (IsSummoned && GetRegionMask(position) != summonedRegionMask)
        {
            ReturnPanel();
            heldTime = 0f;
            waitForRelease = true;
            return;
        }
        if (routedOnly) return;

        bool keyHeld = Input.GetKey(KeyCode.E);
        bool vr = player.IsUserInVR();
        bool released = !keyHeld && (!vr || (!leftHeld && !rightHeld));
        var room = RoomSummonAt(position);
        bool independentRoom = independentRoomSummon != null && ContainsPosition(sleepRoomRegion, position);
        bool inShortcutRoom = room != null || independentRoom;
        if (shortcutRegionKnown && shortcutRoom != inShortcutRoom)
        {
            heldTime = 0f;
            waitForRelease = !released;
        }
        shortcutRegionKnown = true;
        shortcutRoom = inShortcutRoom;
        if (released)
        {
            heldTime = 0f;
            waitForRelease = false;
            return;
        }
        if (IsEditing() || room != null && room.IsEditing() || independentRoom && independentRoomSummon.IsEditing())
        {
            heldTime = 0f;
            waitForRelease = true;
            return;
        }
        if (waitForRelease) return;
        if (!keyHeld && !(vr && leftHeld && rightHeld))
        {
            heldTime = 0f;
            return;
        }
        heldTime += Time.unscaledDeltaTime;
        if (heldTime < Mathf.Max(0.1f, holdSeconds)) return;
        waitForRelease = true;
        heldTime = 0f;
        if (room != null) room.ToggleLocalPanel();
        else if (independentRoomSummon != null && ContainsPosition(sleepRoomRegion, player.GetPosition())) independentRoomSummon.ToggleLocalPanel();
        else ToggleLocalPanel();
    }

    private EmoKtvPanelSummon RoomSummonAt(Vector3 position)
    {
        return sleepRoomSummon != null && ContainsPosition(sleepRoomRegion, position) ? sleepRoomSummon : null;
    }

    private int GetRegionMask(Vector3 position)
    {
        int mask = 0;
        // The main hall, stairs and corridor share the default region (0).
        // Only entering or leaving a separate room should return the panel.
        if (ContainsPosition(privateRoomRegion, position)) mask |= 1;
        if (ContainsPosition(sleepRoomRegion, position)) mask |= 2;
        if (ContainsPosition(rooftopRegion, position)) mask |= 4;
        return mask;
    }

    private bool ContainsPosition(BoxCollider region, Vector3 position)
    {
        if (region == null || !region.enabled || !region.gameObject.activeInHierarchy) return false;
        Vector3 offset = region.transform.InverseTransformPoint(position) - region.center;
        Vector3 halfSize = region.size * 0.5f;
        return Mathf.Abs(offset.x) <= halfSize.x && Mathf.Abs(offset.y) <= halfSize.y &&
            Mathf.Abs(offset.z) <= halfSize.z;
    }

    private bool IsEditing()
    {
        if (sharedKeyboard != null && sharedKeyboard.IsVisible()) return true;
        if (internalInputs != null)
            for (int i = 0; i < internalInputs.Length; i++)
                if (internalInputs[i] != null && internalInputs[i].isFocused) return true;
        for (int i = 0; i < textInputs.Length; i++)
            if (textInputs[i] != null && textInputs[i].isFocused) return true;
        for (int i = 0; i < urlInputs.Length; i++)
            if (urlInputs[i] != null && urlInputs[i].isFocused) return true;
        return false;
    }

    public void TogglePanel()
    {
        if (!shortcutsEnabled) return;
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player)) return;
        var room = RoomSummonAt(player.GetPosition());
        if (room != null) room.ToggleLocalPanel();
        else if (independentRoomSummon != null && ContainsPosition(sleepRoomRegion, player.GetPosition())) independentRoomSummon.ToggleLocalPanel();
        else ToggleLocalPanel();
    }

    private void ToggleLocalPanel()
    {
        if (IsSummoned) ReturnPanel();
        else ShowLocalPanel();
    }

    public void ShowPanel()
    {
        if (!shortcutsEnabled) return;
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player)) return;
        var room = RoomSummonAt(player.GetPosition());
        if (room != null) room.ShowLocalPanel();
        else if (independentRoomSummon != null && ContainsPosition(sleepRoomRegion, player.GetPosition())) independentRoomSummon.ShowLocalPanel();
        else ShowLocalPanel();
    }

    private void ShowLocalPanel()
    {
        if (!gameObject.activeInHierarchy) return;
        VRCPlayerApi player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player)) return;
        int region = GetRegionMask(player.GetPosition());
        if (routedOnly && (region & 2) == 0) return;
        RememberOriginalTransform();
        summonedRegionMask = region;
        ReleasePickup();
        VRCPlayerApi.TrackingData head = player.GetTrackingData(VRCPlayerApi.TrackingDataType.Head);
        PlacePanelInView(head.position, head.rotation);
        Transform target = panelCanvas.transform;
        RectTransform rect = (RectTransform)target;
        float scale = Mathf.Max(0.5f, width) / rect.rect.width;
        target.localScale = Vector3.one * scale;
        ResetGripTransform();
        IsSummoned = true;
        if (interactionLock != null) interactionLock.RefreshLock();
        SetPickupAvailable(true);
        if (dockRoot != null) dockRoot.SetActive(true);
    }

    private void PlacePanelInView(Vector3 headPosition, Quaternion headRotation)
    {
        // Offset in head space also works looking straight up/down or lying sideways.
        Vector3 offset = headRotation * new Vector3(0f, verticalOffset, Mathf.Max(0.5f, distance));
        panelCanvas.transform.SetPositionAndRotation(headPosition + offset,
            Quaternion.LookRotation(offset, headRotation * Vector3.up));
    }

    public void ReturnPanel()
    {
        RememberOriginalTransform();
        ReleasePickup();
        Transform target = panelCanvas.transform;
        target.localPosition = originalPosition;
        target.localRotation = originalRotation;
        target.localScale = originalScale;
        ResetGripTransform();
        IsSummoned = false;
        if (interactionLock != null) interactionLock.RefreshLock();
        if (dockRoot != null) dockRoot.SetActive(false);
    }

    public void EnableShortcuts()
    {
        shortcutsEnabled = true;
        heldTime = 0f;
        // Require a release before accepting a hold that began while disabled.
        waitForRelease = true;
    }

    public void DisableShortcuts()
    {
        shortcutsEnabled = false;
        heldTime = 0f;
        waitForRelease = true;
        if (initialized && IsSummoned) ReturnPanel();
        if (sleepRoomSummon != null && sleepRoomSummon.IsSummoned) sleepRoomSummon.ReturnPanel();
    }

    private void OnDisable()
    {
        if (initialized) ReturnPanel();
        if (sleepRoomSummon != null && sleepRoomSummon.IsSummoned) sleepRoomSummon.ReturnPanel();
        leftHeld = rightHeld = false;
        heldTime = 0f;
        waitForRelease = true;
    }
}
