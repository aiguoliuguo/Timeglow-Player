using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.SDK3.Components;
using VRC.SDK3.Data;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvMediaInput : UdonSharpBehaviour
{
    public EmoKtvLanguage localization;
    private string Ui(string key) { return localization==null?key:localization.Get(key); }
    private string UiMessageFor(Component target,string text) { return localization==null?text:localization.TrackMessage(target,text); }
    private string UiContentFor(Component target,string text) { return localization==null?text:localization.Content(target,text); }

    public EmoKtvQueue queue;
    public EmoKtvPanel panel;
    public VRCUrlInputField field;
    public VRCUrl prefix;
    public EmoKtvKeywordTransport transport;
    public Text display;
    private bool resetting, submitting;

    private void Start() { ResetInput(); }

    public void ResetInput()
    {
        resetting = true;
        field.SetUrl(prefix);
        display.text = UiMessageFor(display, "输入 BV 号或视频/直播链接");
        resetting = false;
    }

    public void ValueChanged()
    {
        if (resetting) return;
        string value = field.GetUrl().Get();
        if (value.StartsWith(prefix.Get())) value = value.Substring(prefix.Get().Length);
        display.text = value.Trim() == "" ? UiMessageFor(display, "输入 BV 号或视频/直播链接") : UiContentFor(display, value);
    }

    private string Host(string value)
    {
        int start = value.IndexOf("://");
        if (start < 0) return "";
        string rest = value.Substring(start + 3);
        int end = rest.IndexOf("/");
        if (end >= 0) rest = rest.Substring(0, end);
        return rest.ToLower();
    }

    public void Submit()
    {
        if (resetting) return;
        VRCUrl original = field.GetUrl();
        if (original.Get().Length > 2048) { Fail("输入内容过长，最多2048字符"); return; }
        string value = original.Get().Trim();
        bool prefixed = value.StartsWith(prefix.Get().TrimEnd());
        if (prefixed) value = value.Substring(prefix.Get().TrimEnd().Length).Trim();
        if (value == "") { ResetInput(); return; }
        if (submitting || transport.Busy) { Status("正在解析，请稍候再提交"); return; }
        string host = Host(value);
        bool bili = host == "www.bilibili.com" || host == "bilibili.com" || host == "m.bilibili.com" || host == "live.bilibili.com";
        bool http = value.StartsWith("http://") || value.StartsWith("https://");
        if (http && !bili && !prefixed)
        {
            if (host == "b23.tv") { Fail("请使用完整 B站视频链接，暂不支持短链"); return; }
            queue.RequestDirect(original);
            ResetInput();
            return;
        }
        if (!prefixed)
        {
            // A pasted page URL is reduced before using the existing bounded transport.
            if (bili && host != "live.bilibili.com")
            {
                int at = value.IndexOf("/video/BV");
                if (at < 0 || value.Length < at + 19) { Fail("链接缺少有效 BV 号"); return; }
                string bv = value.Substring(at + 7, 12);
                int p = value.IndexOf("?p=");
                if (p < 0) p = value.IndexOf("&p=");
                string part = "";
                if (p >= 0)
                {
                    part = value.Substring(p + 3);
                    int end = part.IndexOf("&");
                    if (end >= 0) part = part.Substring(0, end);
                }
                value = part == "" ? bv : "https://www.bilibili.com/video/" + bv + "?p=" + part;
            }
            else if (host == "live.bilibili.com")
            {
                string room = value.Substring(value.IndexOf(host) + host.Length + 1);
                if (room.StartsWith("h5/")) room = room.Substring(3);
                int end = room.IndexOf("?");
                if (end >= 0) room = room.Substring(0, end);
                value = "live:" + room.TrimEnd('/');
            }
        }
        bool directRequest = prefixed && !original.Get().Contains("#");
        if (!directRequest && value.Length > 150) { Fail("链接过长，请在箭头后输入 BV 号或直播间链接"); return; }
        submitting = true;
        transport.Keyword = directRequest ? "media" : "~media:" + value;
        transport.DirectUrl = original;
        transport.UseDirect = directRequest;
        Status(transport.UseDirect ? "正在处理视频/直播…" : "正在传送 BV/直播间信息，请稍候…");
        transport.BeginSearch();
    }

    public void TransportSucceeded()
    {
        submitting = false;
        DataToken root, ok, rows, slot, title, artist, id;
        if (!VRCJson.TryDeserializeFromJson(transport.Response, out root) || root.TokenType != TokenType.DataDictionary ||
            !root.DataDictionary.TryGetValue("ok", TokenType.Boolean, out ok) || !ok.Boolean ||
            !root.DataDictionary.TryGetValue("songs", TokenType.DataList, out rows) || rows.DataList.Count != 1 ||
            rows.DataList[0].TokenType != TokenType.DataDictionary)
        { Fail("解析返回无效，请重试"); return; }
        DataDictionary song = rows.DataList[0].DataDictionary;
        if (!song.TryGetValue("playIndex", TokenType.Double, out slot) ||
            !song.TryGetValue("id", TokenType.String, out id) ||
            !song.TryGetValue("title", TokenType.String, out title) ||
            !song.TryGetValue("singer", TokenType.String, out artist))
        { Fail("解析缺少播放信息"); return; }
        queue.RequestSong((int)slot.Double, id.String, title.String, artist.String);
        ResetInput();
    }

    public void TransportFailed() { Fail("解析失败，请检查 BV/直播间是否有效或已开播，再重试"); }
    public void TransportProgress(string message) { if (submitting) Status(message); }
    public void TransportCancelled() { submitting = false; }
    private void Fail(string message)
    {
        submitting = false;
        ResetInput();
        Status(message);
    }

    private void Status(string message) { if (panel != null) panel.ShowStatusFrom(this, message); }
}
