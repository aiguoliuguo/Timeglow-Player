using TMPro;
using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;

[DefaultExecutionOrder(-100)]
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtv888PanelLock : UdonSharpBehaviour
{
    public BoxCollider operatingArea;
    public EmoKtv888MediaPanel media;
    public EmoKtvPanelSummon summon, shortcutSource;
    public EmoKtv888PlaybackControls playback;
    public CanvasGroup controls;
    public GraphicRaycaster[] protectedRaycasters;
    public InputField[] inputFields;
    public TMP_InputField[] tmpInputFields;
    public GameObject mask, returnControl;
    public Text status, hint;
    public float exitPadding = .15f;

    private bool locked = true;
    private bool applied, insideArea, wasSummoned, wasMoving, waitingForRelease;
    private bool[] enabledRaycasters;

    public bool BlocksInput() { return locked; }

    private void OnEnable() { RefreshLock(); }
    private void Update() { RefreshLock(); }

    public void RefreshLock()
    {
        if (!gameObject.activeInHierarchy || summon == null || media == null || mask == null) return;
        var player = Networking.LocalPlayer;
        bool inRoom = Utilities.IsValid(player) && media.InRoom();
        bool moving = summon.panelPickup != null && summon.panelPickup.IsHeld;
        bool inputHeld = shortcutSource != null && shortcutSource.HasPanelUseInput();
        Evaluate(inRoom, inRoom ? player.GetPosition() : Vector3.zero, summon.IsSummoned, moving, inputHeld);
    }

    private void Evaluate(bool inRoom, Vector3 position, bool summoned, bool moving, bool inputHeld)
    {
        if (!inRoom || !summoned)
        {
            bool remainInside = !wasSummoned && insideArea;
            insideArea = inRoom && IsInOperatingArea(position, remainInside ? exitPadding : 0f);
            ResetSummonState();
            if (returnControl.activeSelf) returnControl.SetActive(false);
            if (!insideArea)
                SetMaskText("防误触已开启", "进入面板前的操作区即可使用");
            ApplyLock(!insideArea);
            return;
        }

        if (!wasSummoned || (wasMoving && !moving)) waitingForRelease = inputHeld;
        else if (!inputHeld) waitingForRelease = false;
        insideArea = false;
        wasSummoned = true;
        wasMoving = moving;
        bool canReturn = !waitingForRelease && !moving;
        if (returnControl.activeSelf != canReturn) returnControl.SetActive(canReturn);
        if (moving) SetMaskText("移动面板中", "放下后恢复操作");
        else if (waitingForRelease) SetMaskText("防误触已开启", "松开按键后可操作");
        ApplyLock(moving || waitingForRelease);
    }

    private bool IsInOperatingArea(Vector3 position, float padding)
    {
        if (operatingArea == null) return false;
        Vector3 offset = operatingArea.transform.InverseTransformPoint(position) - operatingArea.center;
        Vector3 half = operatingArea.size * .5f;
        return Mathf.Abs(offset.x) <= half.x + padding && Mathf.Abs(offset.y) <= half.y &&
            Mathf.Abs(offset.z) <= half.z + padding;
    }

    private void ResetSummonState()
    {
        wasSummoned = false;
        wasMoving = false;
        waitingForRelease = false;
    }

    private void SetMaskText(string headline, string detail)
    {
        if (status.text != headline) status.text = headline;
        if (hint.text != detail) hint.text = detail;
    }

    private void ApplyLock(bool value)
    {
        if (applied && locked == value) return;
        applied = true;
        locked = value;
        controls.interactable = !locked;
        mask.SetActive(locked);
        if (locked && enabledRaycasters == null) enabledRaycasters = new bool[protectedRaycasters.Length];
        for (int i = 0; enabledRaycasters != null && i < protectedRaycasters.Length; i++)
        {
            var raycaster = protectedRaycasters[i];
            if (raycaster == null) continue;
            if (locked)
            {
                enabledRaycasters[i] = raycaster.enabled;
                raycaster.enabled = false;
            }
            else raycaster.enabled = enabledRaycasters[i];
        }
        if (!locked) return;
        if (playback != null)
        {
            playback.CancelSeek();
            if (playback.danmaku != null) playback.danmaku.ClosePanelAt(playback.danmakuSettingsMount);
        }
        if (media.bili != null) media.bili.DismissBiliPinyin();
        for (int i = 0; inputFields != null && i < inputFields.Length; i++)
        {
            var field = inputFields[i];
            if (field != null && field.isFocused) field.DeactivateInputField();
        }
        for (int i = 0; tmpInputFields != null && i < tmpInputFields.Length; i++)
        {
            var field = tmpInputFields[i];
            if (field == null || !field.isFocused) continue;
            // TMP closes the input in OnDisable. Its direct deactivation method is unavailable in Udon.
            field.enabled = false;
            field.enabled = true;
        }
    }

    private void OnDisable()
    {
        insideArea = false;
        ResetSummonState();
        if (returnControl != null) returnControl.SetActive(false);
        if (controls != null && mask != null && media != null) ApplyLock(true);
    }
}
