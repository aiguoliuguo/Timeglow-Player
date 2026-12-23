using UdonSharp;
using UnityEngine;
using UnityEngine.UI;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvPlaybackControls : UdonSharpBehaviour
{
    public EmoKtvLanguage localization;
    private string Ui(string key) { return localization==null?key:localization.Get(key); }
    private string UiMessageFor(Component target,string text) { return localization==null?text:localization.TrackMessage(target,text); }
    private string UiContentFor(Component target,string text) { return localization==null?text:localization.Content(target,text); }

    public EmoKtvVideoPlayer player;
    public EmoKtvQueue queue;
    public EmoKtvControlArea controlArea;
    public EmoKtvLyricsScreen lyrics;
    public Slider seekSlider, volumeSlider;
    public Text timeLabel, timeShadow, volumeLabel;
    public Button playButton;
    public GameObject playbackChoice;
    public Text sequenceChoiceLabel;
    private string choiceContext = "";
    public GameObject playIcon, pauseGroup, pauseIcon, stopIcon;
    public GameObject muteIcon, zeroVolumeIcon, lowVolumeIcon, highVolumeIcon;
    public Image loopImage, autoBackground, lyricsBackground;
    public Color normalColor = new Color(.19f, .17f, .20f, 1f);
    public Color selectedColor = new Color(.35f, .27f, .43f, 1f);
    private bool updating, dragging, seekCancelled;
    private float nextRefresh;

    private void Update()
    {
        if (Time.realtimeSinceStartup < nextRefresh) return;
        nextRefresh = Time.realtimeSinceStartup + .1f;
        RefreshView();
    }

    public void RefreshView()
    {
        if (player == null) return;
        bool inArea = CanUseControlBar();
        if (playbackChoice != null && playbackChoice.activeSelf &&
            (!player.CanControlVideoPlayer() || choiceContext != player.session.PlaybackSwitchContext()))
            ClosePlaybackChoice();
        if (!inArea) CancelSeek();
        bool live = player.IsLive() || (queue != null && queue.IsCurrentLive());
        bool playing = player.IsPlaying() && !player.IsPaused();
        bool available = !player.IsStopped() && !player.IsLoading();
        float duration = player.GetDuration(), time = player.GetPublicTime(), volume = player.GetVolume();
        updating = true;
        if (seekSlider != null)
        {
            seekSlider.interactable = inArea && available && !live && duration > 0 && player.CanControlVideoPlayer();
            if (!dragging) seekSlider.value = !live && duration > 0 ? Mathf.Clamp01(time / duration) : 0f;
        }
        if (volumeSlider != null) volumeSlider.value = volume;
        if (volumeLabel != null) volumeLabel.text = UiMessageFor(volumeLabel, Mathf.RoundToInt(volume * 100) + "%");
        updating = false;
        string caption = live ? "直播中" : FormatTime(time) + "/" + FormatTime(duration);
        if (timeLabel != null && timeLabel.text != caption) timeLabel.text = UiMessageFor(timeLabel, caption);
        if (timeShadow != null && timeShadow.text != caption) timeShadow.text = UiMessageFor(timeShadow, caption);
        if (playButton != null) playButton.interactable = inArea && player.CanControlVideoPlayer() && player.session != null && player.session.HasCurrent;
        if (playIcon != null) playIcon.SetActive(!playing);
        if (pauseGroup != null) pauseGroup.SetActive(playing);
        if (pauseIcon != null) pauseIcon.SetActive(!live);
        if (stopIcon != null) stopIcon.SetActive(live);
        bool muted = player.IsMuted();
        if (muteIcon != null) muteIcon.SetActive(muted);
        if (zeroVolumeIcon != null) zeroVolumeIcon.SetActive(!muted && volume <= .001f);
        if (lowVolumeIcon != null) lowVolumeIcon.SetActive(!muted && volume > .001f && volume < .5f);
        if (highVolumeIcon != null) highVolumeIcon.SetActive(!muted && volume >= .5f);
        if (loopImage != null) loopImage.color = player.IsLooping() ? selectedColor : normalColor;
        // Each control bar renders the shared local lyrics mode into its own buttons.
        if (lyrics != null)
        {
            bool lyricsOnly = lyrics.IsLyricsOnly();
            if (autoBackground != null) autoBackground.color = lyricsOnly ? lyrics.normalColor : lyrics.selectedColor;
            if (lyricsBackground != null) lyricsBackground.color = lyricsOnly ? lyrics.selectedColor : lyrics.normalColor;
        }
    }

    private string FormatTime(float value)
    {
        if (float.IsNaN(value) || float.IsInfinity(value) || value < 0) value = 0;
        int seconds = Mathf.FloorToInt(value);
        return (seconds / 3600).ToString("00") + ":" + ((seconds / 60) % 60).ToString("00") + ":" + (seconds % 60).ToString("00");
    }

    public bool CanUseControlBar() { return controlArea == null || controlArea.CanUseControls(); }
    public void SwitchLobbyPlayback()
    {
        if (playbackChoice != null && playbackChoice.activeSelf) { ClosePlaybackChoice(); return; }
        if (player == null || !player.CanControlVideoPlayer()) return;
        var session = player.session;
        if (!session.HasPlaybackSwitchChoice()) { session.RequestSkip(); return; }
        if (playbackChoice == null) return;
        choiceContext = session.PlaybackSwitchContext();
        sequenceChoiceLabel.text = session.SequenceKind == 2 ? "下一首" : "下一集";
        if (session.lobbyUi != null && session.lobbyUi.functions != null)
        {
            var pages = session.lobbyUi.functions;
            if (pages.nativeBili != null) pages.nativeBili.DismissInternalKeyboard();
            if (pages.movies != null) pages.movies.DismissInternalKeyboard();
        }
        playbackChoice.SetActive(true);
    }

    public void ChooseSequenceNext() { ApplyPlaybackChoice(true); }
    public void ChooseWaitingPlayback() { ApplyPlaybackChoice(false); }
    private void ApplyPlaybackChoice(bool continueSequence)
    {
        if (playbackChoice == null || !playbackChoice.activeSelf) return;
        bool valid = player != null && player.CanControlVideoPlayer() &&
            choiceContext != "" && choiceContext == player.session.PlaybackSwitchContext();
        ClosePlaybackChoice();
        if (valid) player.session.RequestPlaybackChoice(continueSequence);
    }

    public void ClosePlaybackChoice()
    {
        if (playbackChoice != null && playbackChoice.activeSelf) playbackChoice.SetActive(false);
        choiceContext = "";
    }
    public void PlayPause() { if (CanUseControlBar() && player != null) player.TogglePlayback(); RefreshView(); }
    public void Reload() { if (player != null) player.Reload(); }
    public void Mute() { if (player != null) player.ToggleMute(); RefreshView(); }
    public void Loop() { if (CanUseControlBar() && player != null) player.ToggleLoop(); RefreshView(); }
    public void SelectAuto() { if (lyrics != null) lyrics.SelectAuto(); RefreshView(); }
    public void SelectLyrics() { if (lyrics != null) lyrics.SelectLyrics(); RefreshView(); }
    public void VolumeChanged()
    {
        if (updating) return;
        if (player != null && volumeSlider != null) player.SetVolume(volumeSlider.value);
        else RefreshView();
    }
    public void BeginSeek()
    {
        seekCancelled = !CanUseControlBar();
        dragging = !seekCancelled;
    }
    public void CancelSeek()
    {
        // Keep a cancelled gesture blocked until release, including after re-entry.
        if (dragging) seekCancelled = true;
        dragging = false;
    }
    public void EndSeek()
    {
        bool submit = dragging && !seekCancelled && CanUseControlBar();
        dragging = false; seekCancelled = false;
        if (submit) ApplySeek();
        RefreshView();
    }
    public void SeekChanged() { if (!updating && !dragging && !seekCancelled) ApplySeek(); }
    private void ApplySeek()
    {
        if (CanUseControlBar() && player != null && seekSlider != null && seekSlider.interactable)
            if (player.session != null) player.session.RequestSeek(seekSlider.value * player.GetDuration());
    }
    private void OnDisable() { dragging = false; seekCancelled = false; ClosePlaybackChoice(); }
}
