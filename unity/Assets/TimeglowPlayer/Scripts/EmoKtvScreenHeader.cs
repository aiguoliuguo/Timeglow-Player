using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Data;

[DefaultExecutionOrder(50)]
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvScreenHeader : UdonSharpBehaviour
{
    public EmoKtvLanguage localization;
    private string Ui(string key) { return localization==null?key:localization.Get(key); }
    private string UiMessageFor(Component target,string text) { return localization==null?text:localization.TrackMessage(target,text); }
    private string UiContentFor(Component target,string text) { return localization==null?text:localization.Content(target,text); }

    public EmoKtvSessionController session;
    public Text[] labels;
    public RectTransform[] viewports;
    public float marqueeSpeed = 60f;
    public float marqueePause = 1.5f;
    private float nextRefresh;
    private string[] captions = new string[2];
    private float[] widths = new float[2], distances = new float[2], elapsed = new float[2];
    private int[] songIds = new int[2];
    private Canvas headerCanvas;

    private void Start() { RefreshView(); }
    private void OnEnable() { RefreshView(); }

    private void Update()
    {
        if (Time.realtimeSinceStartup < nextRefresh) return;
        nextRefresh = Time.realtimeSinceStartup + .2f;
        RefreshView();
    }

    private string Field(DataDictionary row, string key)
    {
        return session.Text(row, key).Replace("\r", " ").Replace("\n", " ");
    }

    private string Caption(DataDictionary song, string prefix, string empty)
    {
        prefix=Ui(prefix);empty=Ui(empty);
        if (song == null || Field(song, "id") == "") return prefix + empty;
        string title = Field(song, "title"), artist = Field(song, "artist"), user = Field(song, "user");
        string caption = prefix + (title == "" ? Ui("未命名歌曲") : title);
        if (artist != "") caption += " \u00b7 " + artist;
        return caption + Ui(" · 点歌：") + (user == "" ? Ui("未知") : user);
    }

    public void RefreshLanguage() { RefreshView(); }
    public void RefreshView()
    {
        if (session == null) return;
        if (headerCanvas == null) headerCanvas = GetComponent<Canvas>();
        bool visible = session.LobbyMode != 1;
        if (headerCanvas != null && headerCanvas.enabled != visible) headerCanvas.enabled = visible;
        if (!visible) return;
        DataDictionary current = session.Current;
        DataList waiting = session.Waiting;
        DataDictionary next = waiting.Count > 0 && waiting[0].TokenType == TokenType.DataDictionary ? waiting[0].DataDictionary : null;
        SetCaption(0, Caption(current, "\u5f53\u524d\u64ad\u653e\uff1a", "\u6682\u65e0\u6b4c\u66f2"), session.Number(current, "uid"));
        SetCaption(1, Caption(next, "\u4e0b\u4e00\u9996\uff1a", "\u6682\u65e0\u5f85\u64ad\u6b4c\u66f2"), session.Number(next, "uid"));
    }

    private void SetCaption(int index, string caption, int songId)
    {
        if (labels == null || labels.Length <= index || labels[index] == null ||
            viewports == null || viewports.Length <= index || viewports[index] == null) return;
        float width = viewports[index].rect.width;
        if (captions[index] == caption && songIds[index] == songId && Mathf.Abs(widths[index] - width) < .01f) return;
        captions[index] = caption;
        songIds[index] = songId;
        widths[index] = width;
        labels[index].text = UiContentFor(labels[index], caption);
        RectTransform rect = labels[index].rectTransform;
        float textWidth = Mathf.Ceil(LayoutUtility.GetPreferredWidth(rect));
        distances[index] = Mathf.Max(0f, textWidth - width);
        elapsed[index] = 0f;
        rect.sizeDelta = new Vector2(Mathf.Max(width, textWidth), 0f);
        rect.anchoredPosition = Vector2.zero;
    }

    private void LateUpdate()
    {
        if (headerCanvas != null && !headerCanvas.enabled) return;
        TickMarquees(Time.unscaledDeltaTime);
    }

    private void TickMarquees(float deltaTime)
    {
        if (labels == null || viewports == null || marqueeSpeed <= 0f) return;
        for (int i = 0; i < 2; i++)
        {
            if (i >= labels.Length || i >= viewports.Length || labels[i] == null || viewports[i] == null || distances[i] <= 0f) continue;
            float pause = Mathf.Max(0f, marqueePause);
            float travel = distances[i] / marqueeSpeed;
            float time = elapsed[i] + deltaTime;
            if (time >= travel + pause * 2f) time = 0f;
            elapsed[i] = time;
            Vector2 position = new Vector2(-Mathf.Clamp((time - pause) * marqueeSpeed, 0f, distances[i]), 0f);
            if (labels[i].rectTransform.anchoredPosition != position) labels[i].rectTransform.anchoredPosition = position;
        }
    }
}
