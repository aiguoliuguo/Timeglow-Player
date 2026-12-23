using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Components.Video;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvUrlAccessGuide : UdonSharpBehaviour
{
    public EmoKtvLanguage localization;
    private string Ui(string key) { return localization==null?key:localization.Get(key); }
    private string UiMessageFor(Component target,string text) { return localization==null?text:localization.TrackMessage(target,text); }
    private string UiContentFor(Component target,string text) { return localization==null?text:localization.Content(target,text); }

    public EmoKtvVideoPlayer player;
    public EmoKtvMusicVideo musicVideo;
    public EmoKtvUrlPoolClient urlPool;
    public GameObject overlay;
    public Button retryButton;
    public Text statusLabel, retryLabel, headingLabel, descriptionLabel;
    private bool audioDenied, videoDenied, apiFailed, dismissed, retrying;
    private string apiFailure = "";
    private bool initialized;
    private string observedUrl = "", observedBinding = "";
    private int observedPlayback;
    private float nextTick, retryAfter, retryDeadline;

    public bool AudioDenied => audioDenied;
    public bool VideoDenied => videoDenied;
    public bool VideoOnlyDenied => videoDenied && !audioDenied && !apiFailed;
    public bool ApiFailed => apiFailed;

    private string Address()
    {
        if (player == null) return "";
        var url = player.GetCurrentURL();
        return url == null ? "" : url.Get();
    }

    private void Start() { ObserveCurrent(); RefreshView(); }

    public void ObserveCurrent()
    {
        string address = Address();
        string binding = urlPool == null ? "" : urlPool.CurrentKey();
        int playback = player == null || player.controller == null ? 0 : player.controller.KtvPlaybackId;
        if (initialized && address == observedUrl && binding == observedBinding && playback == observedPlayback) return;
        initialized = true;
        observedUrl = address; observedBinding = binding; observedPlayback = playback;
        ResetState();
    }

    private void ResetState()
    {
        audioDenied = videoDenied = apiFailed = dismissed = retrying = false;
        apiFailure = "";
        retryAfter = retryDeadline = 0;
        RefreshView();
    }

    private void Update()
    {
        if (Time.realtimeSinceStartup < nextTick) return;
        nextTick = Time.realtimeSinceStartup + .25f;
        ObserveCurrent();
        if (retrying && Time.realtimeSinceStartup >= retryDeadline) retrying = false;
        RefreshView();
    }

    public void RefreshView()
    {
        bool visible = !dismissed && (audioDenied || videoDenied || apiFailed);
        if (overlay != null && overlay.activeSelf != visible) overlay.SetActive(visible);
        bool hasCurrent = urlPool != null && urlPool.session != null && urlPool.session.HasCurrent;
        bool canRetry = player != null && (Address() != "" || apiFailed && hasCurrent) && Time.realtimeSinceStartup >= retryAfter && !retrying;
        if (retryButton != null) retryButton.interactable = canRetry;
        if (retryLabel != null) retryLabel.text = UiMessageFor(retryLabel, retrying ? "正在重试…" : VideoOnlyDenied ? "已开启，重试 MV" : "已开启，重试播放");
        if (headingLabel != null) headingLabel.text = UiMessageFor(headingLabel, apiFailed ? "播放地址确认失败" : "播放内容被拦截");
        if (descriptionLabel != null) descriptionLabel.text = UiMessageFor(descriptionLabel, apiFailed ? "请检查网址访问权限；若已开启，请检查网络或稍后重试" : "请检查 VRChat 的网址访问权限");
        if (statusLabel != null)
            statusLabel.text = UiMessageFor(statusLabel, retrying ? "正在重新加载，请稍候…" : apiFailed ? apiFailure : VideoOnlyDenied ?
                "MV 访问被拒绝，声音继续播放。开启后重试。" :
                "开启后返回这里重试；若已开启，请检查播放源或房间域名设置。");
    }

    public void CloseHelp() { dismissed = true; RefreshView(); }

    private void MarkRetry()
    {
        retrying = true;
        retryAfter = Time.realtimeSinceStartup + 6f;
        retryDeadline = Time.realtimeSinceStartup + 60f;
        RefreshView();
    }

    public void Retry()
    {
        ObserveCurrent();
        if (player == null || Address() == "" && !apiFailed || retrying || Time.realtimeSinceStartup < retryAfter) return;
        player.Reload();
    }

    // Called by the existing local reload button as well as the tutorial.
    public bool TryReloadVideoOnly()
    {
        ObserveCurrent();
        if (!VideoOnlyDenied || musicVideo == null) return false;
        if (!retrying && Time.realtimeSinceStartup >= retryAfter && musicVideo.RetryLocalVideo()) MarkRetry();
        return true;
    }

    // API failures can happen before a video URL exists, with no decoder error.
    public bool TryRetryApi()
    {
        ObserveCurrent();
        if (!apiFailed || urlPool == null || urlPool.session == null || !urlPool.session.HasCurrent) return false;
        if (retrying || Time.realtimeSinceStartup < retryAfter) return true;
        if (player != null && player.controller != null && player.controller.KtvMode && player.controller.KtvPhase == 5 &&
            player.session != null && player.session.CanRequestControl) player.TogglePlayback();
        urlPool.RetryCurrent();
        MarkRetry();
        return true;
    }

    public void ReportApiFailure(string message)
    {
        ObserveCurrent();
        if (!apiFailed) dismissed = false;
        apiFailed = true;
        apiFailure = message;
        retrying = false;
        RefreshView();
    }

    public void ApiRecovered()
    {
        apiFailed = false;
        apiFailure = "";
        if (!audioDenied && !videoDenied) { retrying = dismissed = false; }
        RefreshView();
    }

    public void OnEmoVideoError()
    {
        ObserveCurrent();
        bool denied = player != null && player.LastVideoError == VideoError.AccessDenied;
        if (denied && !audioDenied) dismissed = false;
        audioDenied = denied;
        retrying = false;
        RefreshView();
    }

    public void ReportVideoDenied()
    {
        ObserveCurrent();
        if (!videoDenied) dismissed = false;
        videoDenied = true; retrying = false;
        RefreshView();
    }

    public void VideoRecovered()
    {
        videoDenied = false;
        if (!audioDenied && !apiFailed) { retrying = dismissed = false; }
        RefreshView();
    }

    public void OnEmoVideoPlay()
    {
        ObserveCurrent();
        audioDenied = false;
        if (!videoDenied && !apiFailed) { retrying = dismissed = false; }
        RefreshView();
    }

    public void OnEmoVideoUnpause() { OnEmoVideoPlay(); }
    public void OnEmoVideoLoadStart() { ObserveCurrent(); }
    public void OnEmoVideoDeserialization() { ObserveCurrent(); }
    public void OnEmoVideoModeChange() { ObserveCurrent(); }
    public void OnEmoVideoReload() { ObserveCurrent(); MarkRetry(); }
    public void OnEmoVideoStop() { ResetState(); }
}
