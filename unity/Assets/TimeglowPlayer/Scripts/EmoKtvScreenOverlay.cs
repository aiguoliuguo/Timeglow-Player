using UdonSharp;
using UnityEngine;
using UnityEngine.UI;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvScreenOverlay : UdonSharpBehaviour
{
    public RectTransform bar;
    public GraphicRaycaster barRaycaster;
    public BoxCollider barCollider;
    public CanvasGroup accessGroup;
    public EmoKtv888PlaybackControls controls;
    public GameObject danmakuPanel;
    public float hideDelay = 3f;
    public float slideDuration = .18f;
    private bool initialized, visible, hovered, pressed, focused, seeking;
    private float reveal, hideAt;

    private void Start() { InitializeHidden(); }

    public void InitializeHidden()
    {
        initialized = true;
        visible = hovered = pressed = focused = seeking = false;
        reveal = 0f;
        if (barRaycaster != null) barRaycaster.enabled = false;
        if (barCollider != null) barCollider.enabled = false;
        if (bar != null) { bar.anchoredPosition = new Vector2(0f, -bar.rect.height); bar.gameObject.SetActive(false); }
    }

    public void ToggleControls() { if (visible) HideControls(); else ShowControls(); }
    public void ShowControls()
    {
        if (controls != null && !controls.InRoom()) return;
        if (!initialized) InitializeHidden();
        visible = true;
        if (bar != null) bar.gameObject.SetActive(true);
        if (barRaycaster != null) barRaycaster.enabled = true;
        if (barCollider != null) barCollider.enabled = true;
        if (controls != null) controls.RefreshView();
        Touch();
    }
    public void HideControls()
    {
        if (pressed || seeking || DanmakuSettingsVisible()) { Touch(); return; }
        visible = hovered = focused = false;
        if (barRaycaster != null) barRaycaster.enabled = false;
        if (barCollider != null) barCollider.enabled = false;
        if (reveal <= 0f && bar != null) bar.gameObject.SetActive(false);
    }
    public void Touch() { hideAt = Time.realtimeSinceStartup + Mathf.Max(.5f, hideDelay); }
    public void PointerEnter() { hovered = true; Touch(); }
    public void PointerExit() { hovered = false; Touch(); }
    public void BeginInteraction() { pressed = true; focused = false; Touch(); }
    public void EndInteraction() { pressed = false; seeking = false; Touch(); }
    public void BeginSeekInteraction() { seeking = true; BeginInteraction(); }
    public void FocusEnter() { focused = true; Touch(); }
    public void FocusExit() { focused = false; Touch(); }
    public void CancelInteraction()
    {
        if (seeking && controls != null) controls.CancelSeek();
        seeking = pressed = focused = false;
        Touch();
    }

    private bool DanmakuSettingsVisible()
    {
        return danmakuPanel != null && danmakuPanel.activeInHierarchy && danmakuPanel.transform.parent == transform;
    }

    private void Update()
    {
        if (!initialized || bar == null) return;
        if (seeking && controls != null && !controls.CanUseControlBar()) CancelInteraction();
        if (visible)
        {
            if (hovered || pressed || focused || DanmakuSettingsVisible()) Touch();
            else if (Time.realtimeSinceStartup >= hideAt) HideControls();
            if (Input.GetKeyDown(KeyCode.Escape)) { CancelInteraction(); HideControls(); }
        }
        float target = visible ? 1f : 0f;
        if (reveal == target) return;
        reveal = Mathf.MoveTowards(reveal, target, Time.unscaledDeltaTime / Mathf.Max(.01f, slideDuration));
        float eased = 1f - (1f - reveal) * (1f - reveal) * (1f - reveal);
        bar.anchoredPosition = new Vector2(0f, (eased - 1f) * bar.rect.height);
        if (!visible && reveal <= 0f) bar.gameObject.SetActive(false);
    }

    private void OnDisable()
    {
        if (seeking && controls != null) controls.CancelSeek();
        InitializeHidden();
    }
}
