using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Data;
using Yamadev.YamaStream;

[DefaultExecutionOrder(90)]
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvSubtitles : UdonSharpBehaviour
{
    public EmoKtvVideoPlayer hallPlayer;
    public Controller roomPlayer;
    public EmoKtv888PlaybackControls roomControls;
    public RectTransform controlsBar;
    public RectTransform presentation;
    public Text label;
    public Text[] replacedLabels;
    public Image toggleButton;
    public Text toggleLabel;
    public Color toggleOnColor, toggleOffColor;
    public bool television;
    public int fontSize = 25;
    public int minimumFontSize = 16;
    public float maximumWidth = 860f;
    public float maximumTextHeight = 68f;
    public float horizontalPadding = 12f;
    public float verticalPadding = 8f;
    public float bottomMargin = 16f;

    private float[] starts, ends, prefixEnds;
    private string[] messages;
    private bool[] originalEnabled;
    private bool initialized, hasSource;
    private bool subtitlesEnabled = true;
    private int sourceState;
    private string sourceUrl = "";
    private float nextRefresh;

    private void Start() { Initialize(); Hide(); }

    public void ToggleSubtitles()
    {
        subtitlesEnabled = !subtitlesEnabled;
        if (toggleButton != null) toggleButton.color = subtitlesEnabled ? toggleOnColor : toggleOffColor;
        if (toggleLabel != null) toggleLabel.text = subtitlesEnabled ? "字幕 开启" : "字幕 关闭";
        if (subtitlesEnabled) nextRefresh = 0f;
        else SuspendPresentation();
    }

    private void Initialize()
    {
        if (initialized) return;
        initialized = true;
        int count = replacedLabels == null ? 0 : replacedLabels.Length;
        originalEnabled = new bool[count];
        for (int i = 0; i < count; i++)
            originalEnabled[i] = replacedLabels[i] != null && replacedLabels[i].enabled;
    }

    private string CurrentUrl()
    {
        if (hallPlayer != null) return hallPlayer.GetCurrentURL().Get();
        return roomPlayer == null ? "" : roomPlayer.Track.GetUrl();
    }

    public void ClearSource()
    {
        Initialize();
        hasSource = false;
        starts = ends = prefixEnds = null;
        messages = null;
        sourceUrl = "";
        sourceState = 0;
        RestoreLabels();
        Hide();
    }

    private void RestoreLabels()
    {
        if (originalEnabled == null || replacedLabels == null) return;
        for (int i = 0; i < originalEnabled.Length; i++)
            if (replacedLabels[i] != null) replacedLabels[i].enabled = originalEnabled[i];
    }

    private void SuppressLabels()
    {
        if (replacedLabels == null) return;
        for (int i = 0; i < replacedLabels.Length; i++)
            if (replacedLabels[i] != null && replacedLabels[i].enabled) replacedLabels[i].enabled = false;
    }

    public void SetSource(DataDictionary data)
    {
        ClearSource();
        if (data == null) return;
        DataToken identity, state, language, rows, bvid, cid;
        if (!data.TryGetValue("contentId", TokenType.String, out identity) || !identity.String.StartsWith("bili:")) return;
        hasSource = true;
        sourceUrl = CurrentUrl();
        if (subtitlesEnabled) SuppressLabels();
        if (!data.TryGetValue("subtitleStatus", TokenType.String, out state)) return;
        if (state.String == "error") { sourceState = 2; return; }
        if (state.String != "ready") return;
        if (!data.TryGetValue("subtitleBvid", TokenType.String, out bvid) || !identity.String.StartsWith("bili:" + bvid.String + ":") ||
            !data.TryGetValue("subtitleCid", TokenType.String, out cid) || cid.String.Length == 0 || cid.String.Length > 20 ||
            !data.TryGetValue("subtitleLanguage", TokenType.String, out language) || language.String != "zh-Hans" ||
            !data.TryGetValue("subtitleLines", TokenType.DataList, out rows) || rows.DataList.Count > 10000)
        { sourceState = 2; return; }
        DataList list = rows.DataList;
        float[] a = new float[list.Count], b = new float[list.Count], prefix = new float[list.Count];
        string[] text = new string[list.Count];
        float previousStart = -1f, maximumEnd = 0f;
        for (int i = 0; i < list.Count; i++)
        {
            DataToken item, start, end, message;
            if (!list.TryGetValue(i, TokenType.DataList, out item) || item.DataList.Count != 3 ||
                !item.DataList.TryGetValue(0, out start) || !start.IsNumber ||
                !item.DataList.TryGetValue(1, out end) || !end.IsNumber ||
                !item.DataList.TryGetValue(2, TokenType.String, out message))
            { sourceState = 2; return; }
            float from = (float)start.Number / 1000f, to = (float)end.Number / 1000f;
            if (float.IsNaN(from) || float.IsInfinity(from) || float.IsNaN(to) || float.IsInfinity(to) ||
                from < 0f || from < previousStart || to < from || to > 86400f || message.String.Length > 512)
            { sourceState = 2; return; }
            a[i] = from; b[i] = to; text[i] = message.String;
            previousStart = from; maximumEnd = Mathf.Max(maximumEnd, to); prefix[i] = maximumEnd;
        }
        starts = a; ends = b; messages = text; prefixEnds = prefix;
        sourceState = list.Count > 0 ? 1 : 0;
    }

    private void Update()
    {
        if (!hasSource) return;
        if (CurrentUrl() != sourceUrl) { ClearSource(); return; }
        if (!subtitlesEnabled) return;
        if ((hallPlayer != null && (hallPlayer.HallMediaSuspended || hallPlayer.IsLoading() || hallPlayer.IsStopped() || hallPlayer.IsLive())) ||
            (roomPlayer != null && (roomPlayer.Stopped || roomPlayer.IsLoading || roomPlayer.IsLive)) ||
            (roomControls != null && !roomControls.InRoom()))
        { Hide(); return; }
        UpdateLayout();
        if (Time.realtimeSinceStartup < nextRefresh) return;
        nextRefresh = Time.realtimeSinceStartup + .05f;
        RenderAtTime(hallPlayer != null ? hallPlayer.GetTime() : roomPlayer == null ? 0f : roomPlayer.VideoTime);
    }

    public void RenderAtTime(float seconds)
    {
        if (!subtitlesEnabled || !hasSource || label == null || float.IsNaN(seconds) || float.IsInfinity(seconds)) { Hide(); return; }
        SuppressLabels();
        if (sourceState != 1 || starts == null)
        {
            if (television) Hide();
            else Show(sourceState == 2 ? "字幕暂时不可用" : "暂无简体中文字幕");
            return;
        }
        int left = 0, right = starts.Length;
        while (left < right)
        {
            int middle = (left + right) / 2;
            if (starts[middle] <= seconds) left = middle + 1; else right = middle;
        }
        int index = left - 1;
        while (index >= 0 && prefixEnds[index] > seconds)
        {
            if (ends[index] > seconds)
            {
                string text = messages[index].Replace("\r", " ").Replace("\n", " ");
                // Very long cues use timed pages so the two-line display never drops their tail.
                int pages = (text.Length + 47) / 48;
                if (pages > 1)
                {
                    int page = Mathf.Min(pages - 1, Mathf.FloorToInt(Mathf.Clamp01((seconds - starts[index]) / Mathf.Max(.001f, ends[index] - starts[index])) * pages));
                    int begin = page * 48, end = Mathf.Min(begin + 48, text.Length);
                    if (begin > 0 && text[begin] >= '\uDC00' && text[begin] <= '\uDFFF') begin--;
                    if (end < text.Length && text[end] >= '\uDC00' && text[end] <= '\uDFFF') end++;
                    text = text.Substring(begin, end - begin);
                }
                Show(text);
                return;
            }
            index--;
        }
        Hide();
    }

    private void Show(string text)
    {
        if (presentation == null || label == null) return;
        if (!presentation.gameObject.activeSelf) presentation.gameObject.SetActive(true);
        if (label.text != text)
        {
            label.text = text;
            label.fontSize = fontSize;
            float width = television ? Mathf.Clamp(label.preferredWidth + 2f * horizontalPadding, 40f, maximumWidth) : maximumWidth;
            label.rectTransform.sizeDelta = new Vector2(width - 2f * horizontalPadding, maximumTextHeight);
            while (label.preferredHeight > maximumTextHeight && label.fontSize > minimumFontSize)
                label.fontSize -= 2;
            float height = Mathf.Min(maximumTextHeight, Mathf.Max(label.fontSize * 1.3f, label.preferredHeight));
            presentation.sizeDelta = new Vector2(width, height + 2f * verticalPadding);
            label.rectTransform.sizeDelta = new Vector2(width - 2f * horizontalPadding, height);
        }
        UpdateLayout();
    }

    public void UpdateLayout()
    {
        if (!television || presentation == null) return;
        float lift = controlsBar != null && controlsBar.gameObject.activeInHierarchy ?
            Mathf.Max(0f, controlsBar.rect.height + controlsBar.anchoredPosition.y) : 0f;
        presentation.anchoredPosition = new Vector2(0f, bottomMargin + lift);
    }

    private void Hide()
    {
        if (label != null) label.text = "";
        if (presentation != null && presentation.gameObject.activeSelf) presentation.gameObject.SetActive(false);
    }

    public void SuspendPresentation() { RestoreLabels(); Hide(); }
    private void OnDisable() { SuspendPresentation(); }
}
