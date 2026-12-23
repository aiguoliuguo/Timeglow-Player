using UdonSharp;
using UnityEngine;
using TMPro;
using VRC.SDKBase;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvPanelHelp : UdonSharpBehaviour
{
    public EmoKtvLanguage localization;
    private string Ui(string key) { return localization==null?key:localization.Get(key); }
    private string UiMessageFor(Component target,string text) { return localization==null?text:localization.TrackMessage(target,text); }
    private string UiContentFor(Component target,string text) { return localization==null?text:localization.Content(target,text); }

    public GameObject overlay;
    public GameObject helpButtonRoot;
    public EmoKtvPanelMotion panelMotion;
    public TMP_Text panelLabel, searchLabel, songLabel, queueLabel, chorusLabel, playbackLabel;

    public CanvasGroup welcomeOverlay, welcomeArtwork, welcomeSand;
    public RectTransform welcomeLogoMask, welcomeLogo, welcomeSandPile;
    public RectTransform[] welcomeGrains;
    public CanvasGroup[] welcomeTextGroups;
    public TMP_Text welcomeGreeting, welcomePlayerName, welcomeCaption, welcomeSkip;
    public EmoKtvPanelSummon welcomeSummon;
    public float welcomeDistance = 1.6f;
    public GameObject standbyOverlay;
    public CanvasGroup standbyFade;
    public TMP_Text standbyHint;
    public float standbyExitPadding = .25f;

    [TextArea(2, 8)] public string panelInstructions =
        "桌面：长按 E 键\nVR：同时长按双手扳机\n再次长按即可恢复原位\n\n抓住面板两侧即可移动\n点击原位置的停靠按钮\n即可归位";
    [TextArea(2, 8)] public string searchInstructions =
        "输入歌名或歌手\n按回车搜索";
    [TextArea(2, 8)] public string songInstructions =
        "点击歌曲即可加入播放队列\n\n点击星标收藏歌曲\n在「我的收藏」中查看收藏\n\n点击下方箭头翻页";
    [TextArea(2, 8)] public string queueInstructions =
        "已点歌曲会显示在这里\n\n点击歌曲，设为下一首\n点击 × 移除歌曲\n\n点击下方箭头翻页";
    [TextArea(2, 8)] public string chorusInstructions =
        "拿起麦克风，或在唱歌控制台点击「加入合唱」\n系统自动补偿延迟，让人声与伴奏更合拍\n\n只听歌的观众无需加入\n唱完请放下麦克风；通过按钮加入的，请点击「退出合唱」";
    [TextArea(2, 8)] public string playbackInstructions =
        "拖动音量条调整音量    点击「重新同步」校正本地播放    点击「切歌」跳过当前歌曲";

    private GameObject pinyinControls;
    private bool started;
    private bool welcomePlayed, welcomePlaying, welcomeHelpReady;
    private bool fixedPanelNear, lastSummoned;
    private bool standbyRequested = true;
    private float nextProximityCheck, welcomeStartedAt;
    private float standbyFadeFrom, standbyFadeStartedAt, standbyFadeDuration;

    private void Start()
    {
        if (started) return;
        started = true;
        Transform pinyin = transform.Find("Lobby Pinyin Search");
        if (pinyin != null) pinyinControls = pinyin.gameObject;
        if (standbyFade != null)
        {
            standbyFade.alpha = 1f;
            standbyOverlay.SetActive(true);
        }
        SetStandby(true);
        if (welcomeOverlay == null)
        {
            ShowHelp();
            return;
        }
        welcomeOverlay.gameObject.SetActive(false);
        SetHelpVisible(false, true);
    }

    private void Update()
    {
        float now = Time.unscaledTime;
        bool summoned = welcomeSummon != null && welcomeSummon.IsSummoned;
        if ((standbyOverlay != null || (!welcomePlayed && welcomeOverlay != null))
            && (now >= nextProximityCheck || summoned != lastSummoned))
        {
            nextProximityCheck = now + .15f;
            lastSummoned = summoned;
            UpdatePanelProximity(summoned);
        }
        if (welcomePlaying) UpdateWelcome(now - welcomeStartedAt);
        UpdateStandbyFade(now);
    }

    private void UpdatePanelProximity(bool summoned)
    {
        VRCPlayerApi player = Networking.LocalPlayer;
        if (summoned)
        {
            fixedPanelNear = false;
            // Summoning shares the fixed panel's one-time welcome and help flow.
            if (!welcomePlayed && welcomeOverlay != null && Utilities.IsValid(player))
                BeginWelcome(player.displayName);
            SetStandby(false);
            return;
        }

        if (!Utilities.IsValid(player))
        {
            fixedPanelNear = false;
            SetStandby(true);
            return;
        }
        Vector3 head = player.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position;
        Vector3 offset = head - transform.position;
        // The Canvas faces local -Z. Approach from the visible side of the fixed panel.
        float distance = welcomeDistance;
        if (fixedPanelNear && standbyOverlay != null) distance += Mathf.Max(0f, standbyExitPadding);
        fixedPanelNear = offset.sqrMagnitude <= distance * distance && Vector3.Dot(offset, transform.forward) < 0f;
        if (fixedPanelNear && !welcomePlayed && welcomeOverlay != null) BeginWelcome(player.displayName);
        SetStandby(!fixedPanelNear);
    }

    private void SetStandby(bool visible)
    {
        if (standbyOverlay == null) return;
        if (visible && pinyinControls != null && pinyinControls.activeSelf) pinyinControls.SetActive(false);
        if (visible && standbyHint != null)
        {
            string hint = WelcomeText("靠近或召唤点歌台", "Approach or summon the panel",
                "近づくか、パネルを呼び出す", "가까이 가거나 패널을 호출하세요", "靠近或召喚點歌台");
            if (standbyHint.text != hint) standbyHint.text = hint;
        }
        if (standbyFade == null)
        {
            if (standbyOverlay.activeSelf != visible) standbyOverlay.SetActive(visible);
            if (!visible && pinyinControls != null && !pinyinControls.activeSelf) pinyinControls.SetActive(true);
            return;
        }
        if (standbyRequested == visible) return;
        standbyRequested = visible;
        standbyFadeFrom = standbyFade.alpha;
        standbyFadeStartedAt = Time.unscaledTime;
        float remaining = visible ? 1f - standbyFadeFrom : standbyFadeFrom;
        standbyFadeDuration = Mathf.Max(.01f, remaining * (visible ? .36f : .32f));
        if (visible)
        {
            standbyOverlay.transform.SetAsLastSibling();
            standbyOverlay.SetActive(true);
        }
    }

    private void UpdateStandbyFade(float now)
    {
        if (standbyFadeDuration <= 0f) return;
        float progress = Mathf.Clamp01((now - standbyFadeStartedAt) / standbyFadeDuration);
        standbyFade.alpha = Mathf.Lerp(standbyFadeFrom, standbyRequested ? 1f : 0f,
            Mathf.SmoothStep(0f, 1f, progress));
        if (progress < 1f) return;
        standbyFadeDuration = 0f;
        if (!standbyRequested)
        {
            standbyOverlay.SetActive(false);
            if (pinyinControls != null) pinyinControls.SetActive(true);
        }
    }

    private void BeginWelcome(string displayName)
    {
        welcomePlayed = true;
        welcomePlaying = true;
        welcomeStartedAt = Time.unscaledTime;
        SetHelpVisible(false, true);
        if (helpButtonRoot != null) helpButtonRoot.SetActive(false);
        welcomeGreeting.text = Greeting(System.DateTime.Now.Hour);
        welcomePlayerName.text = string.IsNullOrEmpty(displayName)
            ? WelcomeText("欢迎你", "Welcome", "ようこそ", "환영합니다", "歡迎你") : displayName;
        welcomeCaption.text = WelcomeText("点一首歌，慢慢听", "Pick a song and settle in",
            "一曲選んで、ゆっくり聴こう", "한 곡 골라 천천히 들어요", "點一首歌，慢慢聽");
        welcomeSkip.text = WelcomeText("跳过", "Skip", "スキップ", "건너뛰기", "跳過");
        UpdateWelcome(0f);
        welcomeOverlay.transform.SetAsLastSibling();
        if (standbyOverlay != null) standbyOverlay.transform.SetAsLastSibling();
        welcomeOverlay.gameObject.SetActive(true);
    }

    private string Greeting(int hour)
    {
        if (hour >= 5 && hour < 12)
            return WelcomeText("早上好，", "Good morning,", "おはようございます、", "좋은 아침이에요,", "早上好，");
        if (hour >= 12 && hour < 18)
            return WelcomeText("下午好，", "Good afternoon,", "こんにちは、", "안녕하세요,", "下午好，");
        return WelcomeText("晚上好，", "Good evening,", "こんばんは、", "좋은 저녁이에요,", "晚上好，");
    }

    private string WelcomeText(string simplified, string english, string japanese, string korean, string traditional)
    {
        int language = localization == null ? 0 : localization.language;
        if (language == 1) return english;
        if (language == 2) return japanese;
        if (language == 3) return korean;
        if (language == 4) return traditional;
        return simplified;
    }

    private float Ease(float start, float end, float elapsed)
    {
        return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(start, end, elapsed));
    }

    private void UpdateWelcome(float elapsed)
    {
        if (elapsed >= 4.7f)
        {
            FinishWelcome();
            return;
        }
        // Put the guide underneath before fading the welcome, so the main UI cannot flash through.
        if (elapsed >= 4.37f && !welcomeHelpReady)
        {
            welcomeHelpReady = true;
            ShowHelp();
        }
        welcomeOverlay.alpha = 1f - Ease(4.37f, 4.7f, elapsed);
        float shrink = Ease(1.36f, 2.54f, elapsed);
        float width = Mathf.Lerp(1700f, 480f, shrink);
        float height = width * (981f / 2391f);
        Vector2 center = new Vector2(960f - 1700f * .183f, -540f + 1700f * (981f / 2391f) * .445f);
        welcomeLogoMask.anchoredPosition = Vector2.Lerp(center, new Vector2(134f, -97f), shrink);
        welcomeLogoMask.sizeDelta = new Vector2(width * Mathf.Lerp(.37f, 1f, Ease(1.69f, 2.54f, elapsed)), height);
        welcomeLogo.sizeDelta = new Vector2(width, height);
        welcomeSand.alpha = Ease(0f, .18f, elapsed) * (1f - Ease(1.36f, 1.69f, elapsed));
        if (welcomeSand.alpha > 0f)
        {
            for (int i = 0; i < welcomeGrains.Length; i++)
            {
                float time = elapsed - .09f - i * .083f;
                float fall = Mathf.Repeat(Mathf.Max(0f, time), .33f) / .33f;
                RectTransform grain = welcomeGrains[i];
                grain.anchoredPosition = new Vector2(width * (.18f + i * .0006f), -height * (.48f + .18f * fall * fall));
                grain.localScale = time < 0f ? Vector3.zero : Vector3.one;
            }
            float pileHeight = height * .059f * Ease(.3f, 1.45f, elapsed);
            welcomeSandPile.anchoredPosition = new Vector2(width * .154f, -height * .723f + pileHeight);
            welcomeSandPile.sizeDelta = new Vector2(width * .058f, pileHeight);
        }
        float art = Ease(1.5f, 2.5f, elapsed);
        ((RectTransform)welcomeArtwork.transform).anchoredPosition = new Vector2(Mathf.Lerp(1920f, 729f, art), 0f);
        welcomeArtwork.alpha = art;
        welcomeTextGroups[0].alpha = Ease(2.57f, 2.9f, elapsed);
        welcomeTextGroups[1].alpha = Ease(2.79f, 3.28f, elapsed);
        welcomeTextGroups[2].alpha = Ease(3.13f, 3.51f, elapsed);
        ((RectTransform)welcomeTextGroups[1].transform).anchoredPosition =
            new Vector2(134f, Mathf.Lerp(-539f, -512f, welcomeTextGroups[1].alpha));
    }

    public void FinishWelcome()
    {
        if (!welcomePlaying) return;
        if (!welcomeHelpReady)
        {
            welcomeHelpReady = true;
            ShowHelp();
        }
        welcomePlaying = false;
        welcomeOverlay.gameObject.SetActive(false);
    }

    public void ShowHelp()
    {
        if (panelLabel != null) panelLabel.text = UiMessageFor(panelLabel, panelInstructions);
        if (searchLabel != null) searchLabel.text = UiMessageFor(searchLabel, searchInstructions);
        if (songLabel != null) songLabel.text = UiMessageFor(songLabel, songInstructions);
        if (queueLabel != null) queueLabel.text = UiMessageFor(queueLabel, queueInstructions);
        if (chorusLabel != null) chorusLabel.text = UiMessageFor(chorusLabel, chorusInstructions);
        if (playbackLabel != null) playbackLabel.text = UiMessageFor(playbackLabel, playbackInstructions);
        SetHelpVisible(true, welcomePlaying);
    }

    public void CloseHelp()
    {
        SetHelpVisible(false, false);
    }

    private void SetHelpVisible(bool visible, bool immediate)
    {
        if (visible && overlay != null)
        {
            overlay.transform.SetAsLastSibling();
            if (pinyinControls != null) pinyinControls.transform.SetAsLastSibling();
            if (welcomePlaying) welcomeOverlay.transform.SetAsLastSibling();
            if (standbyOverlay != null) standbyOverlay.transform.SetAsLastSibling();
        }
        if (overlay != null && (panelMotion == null || !panelMotion.Layer(0, visible, immediate)))
            overlay.SetActive(visible);
        if (helpButtonRoot != null) helpButtonRoot.SetActive(!visible);
    }
}
