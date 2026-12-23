using UdonSharp;
using UnityEngine;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvSharedKeyboardGuard : UdonSharpBehaviour
{
    public EmoHome888.EmoKtvKeyboard keyboard;
    public UdonSharpBehaviour hallUi, hallMovies, hallBili;
    public GameObject hallPanel, roomPanel, hallStandby, roomStandby;
    public CanvasGroup hallFade, roomFade;
    public EmoHome888.EmoKtv888PanelLock roomLock;

    private void LateUpdate()
    {
        if (keyboard == null || !keyboard.IsVisible()) return;
        bool hall = keyboard.submitTarget == hallUi || keyboard.submitTarget == hallMovies || keyboard.submitTarget == hallBili;
        GameObject panel = hall ? hallPanel : roomPanel;
        GameObject cover = hall ? hallStandby : roomStandby;
        CanvasGroup fade = hall ? hallFade : roomFade;
        Canvas canvas = panel == null ? null : panel.GetComponent<Canvas>();
        bool hidden = panel == null || !panel.activeInHierarchy || canvas != null && !canvas.enabled ||
            !hall && roomLock != null && roomLock.BlocksInput() ||
            cover != null && cover.activeInHierarchy && (fade == null || fade.alpha >= .999f);
        if (hidden) keyboard.ClosePressed();
    }
}
