namespace EmoHome888
{
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.SDK3.Image;
using VRC.SDK3.Data;
using UnityEngine.UI;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvSharedContentCache : UdonSharpBehaviour
{
    public Transform[] imageSurfaces;
    private const int Capacity = 24, MaximumChars = 6000000;
    private string[] keys = new string[Capacity], bodies = new string[Capacity];
    private float[] expires = new float[Capacity], used = new float[Capacity], leases = new float[Capacity];
    private UdonSharpBehaviour[] producers = new UdonSharpBehaviour[Capacity];
    private int characters;
    private string[] imageKeys = new string[8];
    private IVRCImageDownload[] images = new IVRCImageDownload[8];
    private float[] imageUsed = new float[8];
    private string[] decodedKeys = new string[8];
    private Texture2D[] decoded = new Texture2D[8];
    private float[] decodedUsed = new float[8];

    private int Find(string key)
    { for (int i = 0; i < Capacity; i++) if (keys[i] == key) return i; return -1; }
    private bool PendingAt(int i)
    { return Utilities.IsValid(producers[i]) && producers[i].enabled && producers[i].gameObject.activeInHierarchy && Time.realtimeSinceStartup < leases[i]; }
    private void ClearBody(int i)
    { if (bodies[i] != null) characters -= bodies[i].Length; bodies[i] = ""; expires[i] = 0f; }
    private int Allocate(string key)
    {
        int found = Find(key); if (found >= 0) return found;
        int target = -1; float oldest = float.PositiveInfinity;
        for (int i = 0; i < Capacity; i++)
        {
            if (PendingAt(i)) continue;
            if (string.IsNullOrEmpty(keys[i])) { target = i; break; }
            if (used[i] < oldest) { oldest = used[i]; target = i; }
        }
        if (target < 0) return -1;
        ClearBody(target); keys[target] = key; producers[target] = null; leases[target] = 0f;
        used[target] = Time.realtimeSinceStartup; return target;
    }
    public string Get(string key)
    {
        if (string.IsNullOrEmpty(key)) return "";
        int i = Find(key); if (i < 0) return "";
        if (Time.realtimeSinceStartup >= expires[i]) { ClearBody(i); return ""; }
        used[i] = Time.realtimeSinceStartup; return bodies[i] ?? "";
    }

    public float Remaining(string key)
    {
        int i = Find(key);
        return i < 0 ? 0f : Mathf.Max(0f, expires[i] - Time.realtimeSinceStartup);
    }
    // 1 owns the request, 0 waits for another producer, -1 bypasses caching.
    public int Claim(string key, UdonSharpBehaviour producer)
    {
        if (string.IsNullOrEmpty(key)) return -1;
        int i = Allocate(key); if (i < 0) return -1;
        if (PendingAt(i) && producers[i] != producer) return 0;
        producers[i] = producer; leases[i] = Time.realtimeSinceStartup + 60f;
        used[i] = Time.realtimeSinceStartup; return 1;
    }
    public bool Pending(string key)
    { int i = Find(key); return i >= 0 && PendingAt(i); }
    public void Renew(string key, UdonSharpBehaviour producer)
    { int i = Find(key); if (i >= 0 && producers[i] == producer) leases[i] = Time.realtimeSinceStartup + 60f; }
    public void Release(string key, UdonSharpBehaviour producer)
    { int i = Find(key); if (i >= 0 && producers[i] == producer) { producers[i] = null; leases[i] = 0f; } }
    public bool Put(string key, string body, float seconds, UdonSharpBehaviour producer)
    {
        if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(body) || body.Length > MaximumChars) return false;
        int i = Allocate(key); if (i < 0 || PendingAt(i) && producers[i] != producer) return false;
        ClearBody(i);
        while (characters + body.Length > MaximumChars)
        {
            int victim = -1; float oldest = float.PositiveInfinity;
            for (int j = 0; j < Capacity; j++)
                if (j != i && !PendingAt(j) && !string.IsNullOrEmpty(bodies[j]) && used[j] < oldest)
                { victim = j; oldest = used[j]; }
            if (victim < 0) return false;
            ClearBody(victim);
        }
        bodies[i] = body; characters += body.Length; used[i] = Time.realtimeSinceStartup;
        expires[i] = used[i] + Mathf.Clamp(seconds, 1f, 480f);
        producers[i] = null; leases[i] = 0f; return true;
    }
    public string NeteaseKey(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return "";
        string value = raw.Trim().Replace("：", ":"), kind = "playlist", id = value;
        string lower = value.ToLowerInvariant();
        if (lower.StartsWith("album:")) { kind = "album"; id = value.Substring(6); }
        else if (lower.StartsWith("song:")) { kind = "song"; id = value.Substring(5); }
        else if (lower.StartsWith("playlist:")) id = value.Substring(9);
        else if (value.StartsWith("歌单:")) id = value.Substring(3);
        else if (value.StartsWith("专辑:")) { kind = "album"; id = value.Substring(3); }
        else if (value.StartsWith("单曲:")) { kind = "song"; id = value.Substring(3); }
        else if (lower.StartsWith("https://163cn.tv/") || lower.StartsWith("http://163cn.tv/"))
            return "netease-link:" + value;
        else if (lower.StartsWith("https://music.163.com/") || lower.StartsWith("http://music.163.com/") ||
            lower.StartsWith("https://y.music.163.com/") || lower.StartsWith("http://y.music.163.com/") ||
            lower.StartsWith("https://m.music.163.com/") || lower.StartsWith("http://m.music.163.com/") ||
            lower.StartsWith("https://www.music.163.com/") || lower.StartsWith("http://www.music.163.com/"))
        {
            kind = value.Contains("/album") ? "album" : value.Contains("/song") ? "song" : "playlist";
            int at = value.IndexOf("?id="); if (at < 0) at = value.IndexOf("&id=");
            if (at < 0 || value.IndexOf("&id=", at + 4) >= 0) return "";
            id = value.Substring(at + 4); int end = 0;
            while (end < id.Length && id[end] >= '0' && id[end] <= '9') end++;
            id = id.Substring(0, end);
        }
        if (id.Length < 1 || id.Length > 20) return "";
        for (int i = 0; i < id.Length; i++) if (id[i] < '0' || id[i] > '9') return "";
        return "netease:" + kind + ":" + id;
    }
    public bool PutNetease(DataDictionary body, UdonSharpBehaviour producer, string alias = "")
    {
        DataToken token, tracks;
        string kind = body.TryGetValue("inputKind", TokenType.String, out token) ? token.String :
            body.TryGetValue("kind", TokenType.String, out token) ? token.String : "";
        if (kind != "playlist" && kind != "album" && kind != "song") return false;
        string id = body.TryGetValue(kind + "Id", TokenType.String, out token) ? token.String : "";
        string key = NeteaseKey(kind + ":" + id);
        if (key == "" || !body.TryGetValue("songs", TokenType.DataList, out tracks)) return false;
        var copy = body.ShallowClone(); var rows = new DataList();
        for (int i = 0; i < tracks.DataList.Count; i++)
        {
            var row = tracks.DataList[i].DataDictionary.ShallowClone();
            string identity = row["id"].String;
            row.SetValue("provider", "netease"); row.SetValue("providerSongId", identity.Substring(3));
            if (!row.TryGetValue("singer", TokenType.String, out token) || token.String == "") row.SetValue("singer", "—");
            rows.Add(row);
        }
        string title = body.TryGetValue("query", TokenType.String, out token) ? token.String :
            body.TryGetValue(kind == "album" ? "albumName" : "playlistName", TokenType.String, out token) ? token.String : "网易云内容";
        copy.SetValue("kind", kind); copy.SetValue("inputKind", kind); copy.SetValue("schema", 1d);
        copy.SetValue("provider", "netease"); copy.SetValue("collectionId", key); copy.SetValue("songs", rows);
        copy.SetValue("query", title); copy.SetValue(kind == "album" ? "albumName" : "playlistName", title);
        DataToken json;
        if (!VRCJson.TrySerializeToJson(copy, JsonExportType.Minify, out json)) return false;
        bool stored = Put(key, json.String, 300f, producer);
        if (alias.StartsWith("netease-link:")) stored = Put(alias, json.String, 300f, producer) || stored;
        return stored;
    }
    public Texture GetImage(string key)
    {
        for (int i = 0; i < images.Length; i++) if (imageKeys[i] == key && images[i] != null)
        { imageUsed[i] = Time.realtimeSinceStartup; return images[i].Result; }
        return null;
    }
    public Texture GetDecodedImage(string key)
    {
        for (int i = 0; i < decoded.Length; i++) if (decodedKeys[i] == key && decoded[i] != null)
        { decodedUsed[i] = Time.realtimeSinceStartup; return decoded[i]; }
        return null;
    }
    private bool ImageInUse(Texture texture)
    {
        if (texture == null || imageSurfaces == null) return false;
        for (int i = 0; i < imageSurfaces.Length; i++)
        {
            if (imageSurfaces[i] == null) continue;
            var pictures = imageSurfaces[i].GetComponentsInChildren<RawImage>();
            for (int j = 0; j < pictures.Length; j++) if (pictures[j].isActiveAndEnabled && pictures[j].texture == texture) return true;
        }
        return false;
    }
    public bool PutDecodedImage(string key, Texture2D texture)
    {
        int target = -1; float oldest = float.PositiveInfinity;
        for (int i = 0; i < decoded.Length; i++)
        {
            if (decodedKeys[i] == key || decoded[i] == null) { target = i; break; }
            if (decodedUsed[i] < oldest && !ImageInUse(decoded[i])) { oldest = decodedUsed[i]; target = i; }
        }
        if (target < 0) return false;
        if (decoded[target] != null && decoded[target] != texture) Destroy(decoded[target]);
        decodedKeys[target] = key; decoded[target] = texture; decodedUsed[target] = Time.realtimeSinceStartup;
        return true;
    }
    public bool PutImage(string key, IVRCImageDownload image)
    {
        int target = -1; float oldest = float.PositiveInfinity;
        for (int i = 0; i < images.Length; i++)
        {
            if (imageKeys[i] == key && images[i] == image) return true;
            if (imageKeys[i] == key || images[i] == null) { target = i; break; }
            if (imageUsed[i] < oldest && !ImageInUse(images[i].Result)) { target = i; oldest = imageUsed[i]; }
        }
        if (target < 0) return false;
        if (images[target] != null) images[target].Dispose();
        imageKeys[target] = key; images[target] = image; imageUsed[target] = Time.realtimeSinceStartup;
        return true;
    }
    private void OnDestroy()
    {
        for (int i = 0; i < images.Length; i++) if (images[i] != null) { images[i].Dispose(); images[i] = null; }
        for (int i = 0; i < decoded.Length; i++) if (decoded[i] != null) { Destroy(decoded[i]); decoded[i] = null; }
    }
}
}
