using UdonSharp;
using UnityEngine;
using UnityEngine.UI;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvLyricSwitch : UdonSharpBehaviour
{
    public EmoKtvLanguage localization;
    private string Ui(string key) { return localization==null?key:localization.Get(key); }
    private string UiMessageFor(Component target,string text) { return localization==null?text:localization.TrackMessage(target,text); }
    private string UiContentFor(Component target,string text) { return localization==null?text:localization.Content(target,text); }

    public EmoKtvLyricsScreen owner;
    public EmoKtvAccompaniment accompaniment;
    private int lastAiState = -1;
    private bool lastAiRequested, lastAiAvailable;
    private string lastAiHint = "";
    public Toggle toggle;
    public Image track, knob;
    public Text label;
    public Button originalOption, translatedOption;
    public Image originalSelection, translatedSelection;
    public Image originalBorder, translatedBorder;
    public Image originalMarker, translatedMarker;
    public Text originalLabel, translatedLabel;
    public Text originalStatus, translatedStatus;
    public RectTransform thumb;
    public bool readingSwitch;
    public float offX = -22f, onX = 22f;
    public Color offColor = new Color(.357f, .357f, .376f, 1f);
    public Color onColor = new Color(.702f, .604f, .420f, 1f);
    public Color availableColor = new Color(.471f, .273f, .094f, 1f);
    public Color availableTextColor = new Color(1f, .95f, .83f, 1f);
    private bool refreshing, moving;
    private float animationStart, fromX, targetX;
    private Color fromColor, targetColor;

    private void Start()
    {
        if (owner != null) owner.RefreshLanguageControls();
    }

    public void Changed()
    {
        if (refreshing || owner == null || toggle == null || !toggle.interactable) return;
        if (readingSwitch) owner.SetReading(toggle.isOn);
        else owner.SetTranslation(toggle.isOn);
    }

    public void SelectOriginal()
    {
        if (owner != null) owner.SetTranslation(false);
    }

    public void SelectTranslation()
    {
        if (owner != null && owner.TranslationAvailable()) owner.SetTranslation(true);
    }

    public void EnableReading()
    {
        if (owner != null && owner.ReadingAvailable()) owner.SetReading(true);
    }

    public void DisableReading()
    {
        if (owner != null) owner.SetReading(false);
    }

    public void ToggleAccompaniment()
    {
        if (accompaniment != null) accompaniment.Toggle();
        if (owner != null) owner.RefreshLanguageControls();
    }

    public void ToggleReading()
    {
        if (owner != null && owner.ReadingAvailable()) owner.SetReading(!owner.ReadingSelected());
    }

    public void Refresh(bool selected, bool available)
    {
        if (toggle == null || thumb == null || track == null) return;
        refreshing = true;
        toggle.SetIsOnWithoutNotify(selected);
        toggle.interactable = available;
        refreshing = false;
        targetX = selected ? onX : offX;
        targetColor = selected ? onColor : offColor;
        targetColor.a = available ? 1f : .45f;
        if (knob != null) knob.color = new Color(1f, 1f, 1f, available ? 1f : .45f);
        if (label != null) label.color = Color.white;
        bool firstSelected = readingSwitch ? selected : !selected;
        if (originalOption != null) originalOption.interactable = !readingSwitch || available;
        bool aiAvailable = accompaniment != null && accompaniment.CanToggle();
        bool aiSelected = accompaniment != null && accompaniment.Requested;
        bool aiEnabled = aiSelected && accompaniment.State == 2;
        if (translatedOption != null) translatedOption.interactable = readingSwitch ? aiAvailable : available;
        RefreshOption(originalSelection, originalBorder, originalMarker, originalLabel, originalStatus,
            firstSelected, !readingSwitch || available,
            readingSwitch ? (available ? (selected ? "已开启 · 可关闭" : "未开启 · 可点击") : "暂无读音") : (firstSelected ? "已选中" : "可点击"));
        string secondStatus = available ? (selected ? "已选中" : "可点击") : "暂无译文";
        bool pending = false;
        if (readingSwitch)
        {
            pending = accompaniment != null && (accompaniment.State == 1 || accompaniment.State == 3 || (aiSelected && accompaniment.State == 0));
            secondStatus = AccompanimentHint(aiAvailable, aiSelected);
            if (pending) secondStatus = accompaniment.State == 3 ? "关闭中" : "准备中 · 可取消";
        }
        RefreshOption(translatedSelection, translatedBorder, translatedMarker, translatedLabel, translatedStatus,
            readingSwitch ? aiEnabled : !firstSelected, readingSwitch ? aiAvailable : available, secondStatus);
        if (translatedLabel != null) translatedLabel.text = UiMessageFor(translatedLabel, readingSwitch ? "伴奏" : "双语");
        if (pending)
        {
            if (translatedSelection != null) translatedSelection.color = availableColor;
            if (translatedLabel != null) translatedLabel.color = availableTextColor;
            if (translatedStatus != null) translatedStatus.color = availableTextColor;
        }
        fromX = thumb.anchoredPosition.x;
        fromColor = track.color;
        animationStart = Time.realtimeSinceStartup;
        moving = true;
#if UNITY_EDITOR && !COMPILER_UDONSHARP
        if (!Application.isPlaying) Apply(1f);
#endif
    }

    private void RefreshOption(Image background, Image border, Image marker, Text title, Text status, bool selected, bool available, string caption)
    {
        bool enabled = selected && available;
        if (background != null) background.color = enabled ? Color.Lerp(availableColor, new Color(.831f, .482f, .166f, 1f), .8f)
            : available ? availableColor : new Color(.07f, .05f, .035f, 1f);
        if (border != null) border.color = enabled ? availableTextColor : available ? new Color(.72f, .45f, .20f, 1f) : new Color(.24f, .19f, .13f, 1f);
        if (marker != null) marker.gameObject.SetActive(enabled);
        if (title != null) title.color = available ? availableTextColor : new Color(.58f, .55f, .49f, 1f);
        if (status != null)
        {
            status.text = UiMessageFor(status, caption);
            status.color = available ? availableTextColor : new Color(.64f, .59f, .51f, 1f);
        }
    }

    private string AccompanimentHint(bool available, bool selected)
    {
        if (available) return selected ? "已开启 · 可关闭" : "未开启 · 可点击";
#if UNITY_ANDROID
        return "仅PC可用";
#else
        if (accompaniment == null || accompaniment.core == null || accompaniment.driver == null) return "暂不可用";
        if (accompaniment.core.KtvIsLive) return "直播不可用";
        if (Mathf.Abs(accompaniment.core.KtvRate - 1f) >= .001f) return "仅原速可用";
        if (!accompaniment.core.KtvMode) return "播放后可用";
        if (!accompaniment.driver.HasReadyAudio) return "等待音频";
        return "暂不可用";
#endif
    }

    private void Update()
    {
        if (readingSwitch && accompaniment != null)
        {
            bool selected = accompaniment.Requested, available = accompaniment.CanToggle();
            string hint = AccompanimentHint(available, selected);
            if (lastAiState != accompaniment.State || selected != lastAiRequested || available != lastAiAvailable || hint != lastAiHint)
            {
                lastAiState = accompaniment.State; lastAiRequested = selected; lastAiAvailable = available;
                lastAiHint = hint;
                if (owner != null) owner.RefreshLanguageControls();
            }
        }
        if (!moving) return;
        float t = Mathf.Clamp01((Time.realtimeSinceStartup - animationStart) / .16f);
        Apply(t * t * (3f - 2f * t));
        if (t >= 1f) moving = false;
    }

    private void Apply(float fraction)
    {
        if (thumb != null) thumb.anchoredPosition = new Vector2(Mathf.Lerp(fromX, targetX, fraction), thumb.anchoredPosition.y);
        if (track != null) track.color = Color.Lerp(fromColor, targetColor, fraction);
    }
}
