using UdonSharp;
using UnityEngine;
using UnityEngine.UI;

[DefaultExecutionOrder(50)]
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvPlayerBar : UdonSharpBehaviour
{
    public EmoKtvLanguage localization;
    public void RefreshLanguage() { RefreshView(); }
    private string Ui(string key) { return localization==null?key:localization.Get(key); }
    private string UiMessageFor(Component target,string text) { return localization==null?text:localization.TrackMessage(target,text); }
    private string UiContentFor(Component target,string text) { return localization==null?text:localization.Content(target,text); }

    public EmoKtvVideoPlayer player;
    public EmoKtvQueue queue;
    public EmoKtvControlArea controlArea;
    public Text currentSong, loadingText, skipText;
    public GameObject timeText, timeShadow;
    public Button skipButton;
    public Image skipBackground;
    public Slider[] seekSliders;
    public Color normalColor = new Color(0.19f, 0.17f, 0.20f, 1f);
    public Color waitingColor = new Color(0.23f, 0.22f, 0.12f, 1f);
    private bool started, registered;
    private int phase;
    private float nextRefresh;
    private string observedUrl = "";
    private Button panelSkipButton;
    private Text observedCaptionLabel;
    private RectTransform captionRect, captionViewport;
    private string marqueeCaption;
    private int marqueeSongIdentity = int.MinValue;
    private float marqueeWidth, marqueeDistance, marqueeElapsed;
    private const float CaptionMarqueePause = 1.5f;
    private const float CaptionMarqueeSpeed = 24f;

    private void Start()
    {
        started = true;
        ResolveQueue();
        Connect();
        RefreshView();
    }

    private void ResolveQueue()
    {
        if (queue != null) return;
        GameObject obj = GameObject.Find("拾光KTV_Panel/OnlineQueue");
        if (obj != null) queue = obj.GetComponent<EmoKtvQueue>();
    }

    private void Connect()
    {
        if (registered || player == null) return;
        player.RegisterCallbackReceiver(this);
        registered = true;
    }

    private void OnEnable() { if (started) { Connect(); RefreshView(); } }
    private void OnDisable()
    {
        if (registered && player != null) player.UnregisterCallbackReceiver(this);
        registered = false;
    }

    private void Update()
    {
        TickCaptionMarquee(Time.unscaledDeltaTime);
        if (Time.realtimeSinceStartup < nextRefresh) return;
        nextRefresh = Time.realtimeSinceStartup + 0.2f;
        RefreshView();
    }

    private void RefreshCaption(string caption, int songIdentity)
    {
        if (currentSong == null) return;
        if (observedCaptionLabel != currentSong)
        {
            observedCaptionLabel = currentSong;
            captionRect = currentSong.rectTransform;
            captionViewport = captionRect.parent.name == "KtvCurrentSong" ? (RectTransform)captionRect.parent : null;
            marqueeCaption = null;
        }
        if (currentSong.text != caption) currentSong.text = UiContentFor(currentSong, caption);
        if (captionViewport == null) return;
        float width = captionViewport.rect.width;
        if (width <= 0f) return;
        if (marqueeCaption == caption && marqueeSongIdentity == songIdentity && Mathf.Abs(marqueeWidth - width) < .01f) return;
        marqueeCaption = caption;
        marqueeSongIdentity = songIdentity;
        marqueeWidth = width;
        // Measure only when the song, text or available width changes.
        float textWidth = Mathf.Ceil(currentSong.preferredWidth);
        marqueeDistance = Mathf.Max(0f, textWidth - width);
        marqueeElapsed = 0f;
        captionRect.sizeDelta = new Vector2(Mathf.Max(width, textWidth), 0f);
        captionRect.anchoredPosition = Vector2.zero;
    }

    private void TickCaptionMarquee(float deltaTime)
    {
        if (currentSong == null || captionRect == null || captionViewport == null || marqueeDistance <= 0f
            || !currentSong.isActiveAndEnabled) return;
        float cycle = marqueeDistance / CaptionMarqueeSpeed + CaptionMarqueePause * 2f;
        marqueeElapsed = (marqueeElapsed + Mathf.Max(0f, deltaTime)) % cycle;
        float offset = Mathf.Clamp((marqueeElapsed - CaptionMarqueePause) * CaptionMarqueeSpeed, 0f, marqueeDistance);
        captionRect.anchoredPosition = new Vector2(-offset, 0f);
    }

    public void RefreshView()
    {
        ResolveQueue();
        if (started && player != null)
        {
            var url = player.GetCurrentURL();
            string address = url == null ? "" : url.Get();
            if (address != observedUrl)
            {
                observedUrl = address;
                phase = address == "" || player.IsPlaying() ? 0 : 1;
            }
            if (phase == 1 && player.IsPlaying()) phase = 0;
        }
        string caption = queue == null ? "当前" : queue.CurrentSongCaption();
        RefreshCaption(caption, queue == null ? -1 : queue.CurrentSongIdentity());
        bool waiting = phase == 1;
        bool ktv = player != null && player.controller != null && player.controller.KtvMode && player.audioDriver != null;
        bool overlay = phase != 0 || ktv && (player.controller.KtvPhase == 1 || player.controller.KtvPhase == 5);
        bool live = queue != null && queue.IsCurrentLive();
        bool inArea = controlArea == null || controlArea.CanUseControls();
        if (seekSliders != null)
            for (int i = 0; i < seekSliders.Length; i++)
                if (seekSliders[i] != null) seekSliders[i].interactable = inArea && !live && player != null &&
                    !player.IsLive() && !player.IsStopped() && !player.IsLoading() && player.GetDuration() > 0 && player.CanControlVideoPlayer();
        if (loadingText != null)
        {
            string status = ktv ? player.audioDriver.Status : "";
            loadingText.text = UiMessageFor(loadingText, status != "" ? status : waiting ? "全力加载中..." : phase == 2 ? "加载失败，请重试" : "直播中");
            loadingText.gameObject.SetActive(overlay || live);
        }
        if (timeText != null) timeText.SetActive(!overlay && !live);
        if (timeShadow != null) timeShadow.SetActive(!overlay && !live);
        if (skipText != null) skipText.text = UiMessageFor(skipText, "切歌");
        // Resolve once so existing scenes need no additional serialized binding.
        if (panelSkipButton == null && queue != null && queue.panel != null)
        {
            Transform panelSkip = queue.panel.transform.Find("Lobby Playback Bar/ExitPlayback");
            if (panelSkip != null) panelSkipButton = panelSkip.GetComponent<Button>();
        }
        bool canSkip = queue != null && player != null && player.CanControlVideoPlayer();
        if (skipButton != null) skipButton.interactable = canSkip;
        if (panelSkipButton != null) panelSkipButton.interactable = canSkip;
        if (skipBackground != null) skipBackground.color = waiting ? waitingColor : normalColor;
    }

    public void Skip()
    {
        var controls = GetComponentInParent<EmoKtvPlaybackControls>();
        if (controls != null) controls.SwitchLobbyPlayback();
    }

    public void OnEmoVideoLoadStart() { phase = 1; RefreshView(); }
    public void OnEmoVideoPlay() { phase = 0; RefreshView(); }
    public void OnEmoVideoPause() { RefreshView(); }
    public void OnEmoVideoUnpause() { phase = 0; RefreshView(); }
    public void OnEmoVideoStop() { phase = 0; RefreshView(); }
    // Queue callbacks may already have started the next song before this end callback.
    public void OnEmoVideoEnd() { if (phase != 1) phase = 0; RefreshView(); }
    public void OnEmoVideoError() { phase = 2; RefreshView(); }
    public void OnEmoVideoModeChange() { phase = 0; RefreshView(); }
    public void OnEmoVideoDeserialization() { RefreshView(); }
}
