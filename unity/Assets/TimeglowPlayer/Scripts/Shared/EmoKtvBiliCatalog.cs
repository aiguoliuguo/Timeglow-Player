namespace EmoHome888
{
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.SDK3.Data;
using VRC.SDK3.StringLoading;
using VRC.Udon.Common.Interfaces;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class EmoKtvBiliCatalog : UdonSharpBehaviour
{
    public EmoKtv888MediaPanel room;
    public global::EmoKtvLobbyFunctions lobby;
    public EmoKtvRequestCoordinator requests;
    public EmoKtvBiliCatalogReply replyTemplate;
    public EmoKtvBiliCatalog sharedDirectoryStore, sharedDirectoryPeer;
    public VRCUrl[] urls;
    public string BrowseVersion = "", BrowseSource = "", Error = "";
    public bool Loading;
    private DataDictionary cache;
    private DataList cacheOrder;
    private DataDictionary browseFirst;
    private string browseWanted = "", wanted = "", title = "", collectionId = "";
    private string requestVideo = "";
    private string failedVersion = "";
    private string failedMessage = "";
    private bool browseFailed;
    private int browseSlot, nextSlot, rootSlot, token, index, chunks, memberCount, partCount, attempts;
    private DataList members, parts;
    private bool queued, pending, forBrowse;
    private float sentAt, retryAt, startedAt;
    private VRCUrl expected;
    private EmoKtvBiliCatalogReply receiver;

    private void Prepare() { if (cache == null) { cache = new DataDictionary(); cacheOrder = new DataList(); } }

    public void CancelHall() { Cancel(); browseSlot = 0; browseFirst = null; browseWanted = ""; BrowseVersion = ""; }

    private string OwnerActiveVersion() { return room != null ? room.ActiveCatalogVersion() : lobby == null ? "" : lobby.ActiveCatalogVersion(); }
    private int OwnerActiveSlot() { return room != null ? room.ActiveCatalogSlot() : lobby == null ? 0 : lobby.ActiveCatalogSlot(); }
    private void RefreshOwner()
    {
        if (room != null) room.RefreshParts();
        else if (lobby != null) lobby.RefreshBiliDirectory();
    }
    private string Text(DataDictionary d, string key) { DataToken t; return d != null && d.TryGetValue(key, TokenType.String, out t) ? t.String : ""; }
    private int Number(DataDictionary d, string key)
    {
        DataToken t; if (d == null || !d.TryGetValue(key, out t)) return 0;
        if (t.TokenType == TokenType.Int) return t.Int;
        return t.TokenType == TokenType.Double && !double.IsNaN(t.Double) && !double.IsInfinity(t.Double) &&
            t.Double >= 0 && t.Double <= int.MaxValue && t.Double == System.Math.Floor(t.Double) ? (int)t.Double : 0;
    }
    private bool ValidSlot(int slot) { return urls != null && slot > 0 && slot < urls.Length; }
    private double Seconds(DataDictionary row)
    {
        DataToken value; if (row == null || !row.TryGetValue("duration", out value)) return 0d;
        double seconds = value.TokenType == TokenType.Double ? value.Double : value.TokenType == TokenType.Int ? value.Int : 0d;
        return !double.IsNaN(seconds) && !double.IsInfinity(seconds) && seconds > 0d && seconds <= 10000000d ? seconds : 0d;
    }
    private bool Version(string value)
    {
        if (value == null) return false;
        int first = IsMovieVersion(value) ? 6 : 0;
        if (value.Length != first + 24) return false;
        for (int i = first; i < value.Length; i++) if (!(value[i] >= '0' && value[i] <= '9') && !(value[i] >= 'a' && value[i] <= 'f')) return false;
        return true;
    }
    private EmoKtvBiliCatalog DirectoryStore() { return sharedDirectoryStore == null ? this : sharedDirectoryStore; }
    private bool PeerLoading(string version)
    {
        var peer = sharedDirectoryStore == null ? sharedDirectoryPeer : sharedDirectoryStore;
        return peer != null && peer.gameObject.activeInHierarchy && peer.Loading && peer.wanted == version && (version != "" || peer.requestVideo == requestVideo);
    }
    public bool Has(string version) { var owner = DirectoryStore(); owner.Prepare(); return version != null && owner.cache.ContainsKey(version); }
    public DataDictionary Get(string version) { var owner = DirectoryStore(); owner.Prepare(); DataToken t; return version != null && owner.cache.TryGetValue(version, TokenType.DataDictionary, out t) ? t.DataDictionary : null; }
    public bool BrowseLoading() { return browseSlot > 0 && !Has(browseWanted); }

    public void ReadResponse(DataDictionary body)
    {
        Prepare(); DataToken d;
        if (!body.TryGetValue("catalog", TokenType.DataDictionary, out d)) return;
        BrowseSource = Text(body, "videoId");
        ReadFirst(d.DataDictionary, true);
        if (body.TryGetValue("collectionCatalog", TokenType.DataDictionary, out d))
        {
            var job = d.DataDictionary;
            if (Text(job, "state") == "preparing" && ValidSlot(Number(job, "slot")))
            {
                if (Loading && forBrowse) Cancel(); browseFirst = null; browseWanted = ""; BrowseVersion = "";
                browseSlot = Number(job, "slot"); requestVideo = Text(job, "videoId");
                Error = ""; RefreshOwner();
            }
        }
    }

    private void ReadFirst(DataDictionary first, bool browse)
    {
        if (Number(first, "schema") != 1 || Text(first, "kind") != "biliCatalog" || Text(first, "state") != "ready" ||
            !Version(Text(first, "version")) || !ValidSlot(Number(first, "slot"))) return;
        string version = Text(first, "version");
        if (browse) { browseWanted = version; browseSlot = Number(first, "slot"); browseFirst = first; BrowseVersion = ""; Error = ""; failedVersion = ""; browseFailed = false; }
        if (Has(version))
        {
            if (browse) { BrowseVersion = version; browseSlot = 0; browseFirst = null; RefreshOwner(); }
            return;
        }
        if (Loading && wanted == version || PeerLoading(version)) return;
        string active = OwnerActiveVersion();
        if (!Loading || forBrowse && (active == "" || Has(active)))
        { Begin(version, Number(first, "slot"), browse); Consume(first); }
    }

    public void EnsurePlayback(string version, int slot)
    {
        if (Has(version) || version == failedVersion || !Version(version) || slot < 1 ||
            slot > (IsMovieVersion(version) ? 65535 : 8192)) return;
        if (Loading && wanted == version || PeerLoading(version)) return;
        Begin(version, slot, false);
    }

    private void Begin(string version, int slot, bool browse)
    {
        Cancel(); Loading = true; forBrowse = browse; wanted = version; rootSlot = nextSlot = slot;
        members = new DataList(); parts = new DataList(); index = chunks = memberCount = partCount = attempts = 0;
        retryAt = 0; startedAt = Time.realtimeSinceStartup; Error = "";
        movieLookup = false;
    }

    private void Update()
    {
        Prepare();
        if (requestStatus != null && (requestStatus.Active || requestStatus.Failed)) return;
        string active = OwnerActiveVersion();
        if (active != "" && !Has(active)) EnsurePlayback(active, OwnerActiveSlot());
        if (Loading && !forBrowse && active == "") Cancel();
        if (!Loading && browseSlot > 0 && !browseFailed)
        {
            if (Has(browseWanted))
            { BrowseVersion = browseWanted; browseSlot = 0; browseFirst = null; if (room != null) room.CatalogReady(BrowseVersion); RefreshOwner(); }
            else if (!PeerLoading(browseWanted)) { Begin(browseWanted, browseSlot, true); if (browseFirst != null) Consume(browseFirst); }
        }
        if (!Loading) return;
        if (Time.realtimeSinceStartup - startedAt > 600f) { Fail("选集目录读取超时，请重新读取链接"); return; }
        if (pending && Time.realtimeSinceStartup - sentAt >= 15f) Retry();
        if (!pending && !queued && Time.realtimeSinceStartup >= retryAt)
            queued = requests.QueueString(this, nameof(Dispatch), forBrowse ? 2 : -90);
    }

    public void Dispatch()
    {
        queued = false;
        if (!Loading || pending) return;
        expected = DirectoryUrl(wanted, nextSlot);
        if (VRCUrl.IsNullOrEmpty(expected)) return;
        pending = true; sentAt = Time.realtimeSinceStartup;
        if (requestStatus != null)
        {
            requestStatus.cancelWhenHidden = forBrowse;
            requestStatus.Load(expected, ++token); requestStatus.Progress(index, chunks, false); return;
        }
        var go = VRCInstantiate(replyTemplate.gameObject); go.transform.SetParent(transform, false); go.SetActive(true);
        receiver = go.GetComponent<EmoKtvBiliCatalogReply>(); receiver.owner = this; receiver.token = ++token;
        VRCStringDownloader.LoadUrl(expected, (IUdonEventReceiver)receiver);
    }

    public void Receive(int receivedToken, VRCUrl url, string body, int error)
    {
        if (!Loading || !pending || receivedToken != token || url == null || expected == null || url.Get() != expected.Get()) return;
        receiver = null; pending = false;
        if (error != 0)
        {
            if (IsMovieVersion(wanted) && !movieLookup && (error == 404 || error == 410))
            { LookupMovieDirectory(); return; }
            if (requestStatus != null) Fail(requestStatus.Message); else Retry(); return;
        }
        DataToken parsed;
        if (body == null || body.Length > (IsMovieVersion(wanted) ? 2000000 : 65536) || !VRCJson.TryDeserializeFromJson(body, out parsed) || parsed.TokenType != TokenType.DataDictionary)
        { Fail("选集目录响应无效，请重新读取"); return; }
        var data = parsed.DataDictionary;
        if (IsMovieVersion(wanted))
        {
            if (movieLookup)
            {
                if (!ReadMovieLookup(data)) Fail("影视选集目录已过期，请重新打开影片");
                return;
            }
            if (Text(data, "version") != wanted) { LookupMovieDirectory(); return; }
            if (Text(data, "kind") != "movieCatalog" || Text(data, "version") != wanted ||
                Number(data, "slot") != rootSlot || ReadMovieDirectory(data) != wanted)
            { Fail("影视选集目录已失效，请重新打开影片"); return; }
            Loading = false; Error = ""; RefreshOwner(); return;
        }
        if (Number(data, "schema") != 1 || Text(data, "kind") != "biliCatalog") { Fail("选集目录协议不匹配"); return; }
        string state = Text(data, "state");
        if (state == "preparing" && wanted == "" && Text(data, "videoId") == requestVideo)
        { retryAt = Time.realtimeSinceStartup + 5.1f;
            if (requestStatus != null) { pending = true; requestStatus.ContinueWaiting("正在准备选集目录…", index, chunks); }
            return; }
        if (state == "redirect" && wanted == "" && Text(data, "videoId") == requestVideo && Version(Text(data, "version")) && ValidSlot(Number(data, "slot")))
        { wanted = browseWanted = Text(data, "version"); rootSlot = nextSlot = browseSlot = Number(data, "slot"); return; }
        if (state != "ready") { Fail(Text(data, "error") == "" ? "选集目录未能读取完整" : Text(data, "error")); return; }
        Consume(data);
    }

    private void Consume(DataDictionary data)
    {
        DataToken m, p;
        int count = Number(data, "count");
        if (Text(data, "version") != wanted || Number(data, "slot") != rootSlot || Number(data, "index") != index ||
            count < 1 || count > 8192 || (chunks != 0 && chunks != count) ||
            !data.TryGetValue("members", TokenType.DataList, out m) || !data.TryGetValue("parts", TokenType.DataList, out p))
        { Fail("选集目录分块不匹配，请重新读取"); return; }
        if (index == 0)
        {
            chunks = count; memberCount = Number(data, "memberCount"); partCount = Number(data, "partCount");
            title = Text(data, "title"); collectionId = Text(data, "collectionId");
            if (memberCount < 1 || memberCount > 8192 || partCount < 1 || partCount > 65536) { Fail("选集目录数量无效"); return; }
        }
        if (Number(data, "memberCount") != memberCount || Number(data, "partCount") != partCount ||
            members.Count + m.DataList.Count > memberCount || parts.Count + p.DataList.Count > partCount)
        { Fail("选集目录不完整"); return; }
        // VRCJson lists parse lazily. AddRange copies their unparsed backing slots.
        // Index each token before appending so later chunks cannot become null records.
        for (int i = 0; i < m.DataList.Count; i++) members.Add(m.DataList[i]);
        for (int i = 0; i < p.DataList.Count; i++) parts.Add(p.DataList[i]);
        index++; attempts = 0;
        nextSlot = Number(data, "nextSlot");
        if (index < chunks) { if (!ValidSlot(nextSlot)) Fail("选集目录缺少后续分块"); return; }
        if (nextSlot != 0 || members.Count != memberCount || parts.Count != partCount) { Fail("选集目录未读取完整"); return; }
        var indices = new DataDictionary(); var memberMap = new DataDictionary(); int offset = 0;
        for (int i = 0; i < members.Count; i++)
        {
            if (members[i].TokenType != TokenType.DataDictionary) { Fail("合集视频格式无效"); return; }
            var member = members[i].DataDictionary; string bv = Text(member, "id"); int n = Number(member, "count");
            if (bv.Length != 12 || !bv.StartsWith("BV") || memberMap.ContainsKey(bv) || Number(member, "first") != offset ||
                n < 1 || n > 1000 || offset + n > parts.Count) { Fail("合集视频范围无效"); return; }
            for (int k = 2; k < bv.Length; k++) if (!(bv[k] >= '0' && bv[k] <= '9') && !(bv[k] >= 'a' && bv[k] <= 'z') && !(bv[k] >= 'A' && bv[k] <= 'Z')) { Fail("合集 BV 身份无效"); return; }
            memberMap.SetValue(bv, member);
            double duration = 0d; bool durationKnown = true;
            for (int j = 0; j < n; j++)
            {
                if (parts[offset + j].TokenType != TokenType.DataDictionary) { Fail("分 P 格式无效"); return; }
                var part = parts[offset + j].DataDictionary; string identity = "bili:" + bv + ":" + (j + 1);
                string cid = Text(part, "cid");
                if (Text(part, "id") != identity || Number(part, "part") != j + 1 || cid.Length < 1 || cid.Length > 20 || cid == "0" || indices.ContainsKey(identity))
                { Fail("分 P 身份不匹配"); return; }
                for (int k = 0; k < cid.Length; k++) if (cid[k] < '0' || cid[k] > '9') { Fail("分 P CID 无效"); return; }
                indices.SetValue(identity, offset + j);
                double seconds = Seconds(part); duration += seconds;
                if (seconds <= 0d) durationKnown = false;
            }
            member.SetValue("duration", durationKnown ? duration : 0d);
            offset += n;
        }
        if (offset != parts.Count) { Fail("目录存在未归属的分 P"); return; }
        var saved = new DataDictionary(); saved.SetValue("members", members); saved.SetValue("parts", parts);
        saved.SetValue("indices", indices); saved.SetValue("memberMap", memberMap); saved.SetValue("title", title);
        saved.SetValue("slot", rootSlot); saved.SetValue("collectionId", collectionId);
        CacheDirectory(wanted, saved);
        if (browseWanted == wanted || forBrowse && browseWanted == "")
        { BrowseVersion = wanted; browseWanted = wanted; browseSlot = 0; browseFirst = null; }
        Loading = false; Error = ""; if (room != null) room.CatalogReady(wanted); RefreshOwner();
    }

    private DataDictionary CatalogDisplayRow(string version, int position, string kind, string member)
    {
        var row = PlaybackRow(version, position, "");
        row.SetValue("treeKind", kind); row.SetValue("treeMember", member); row.SetValue("catalogIndex", position);
        var data = Get(version);
        if (kind == "group" || kind == "single" && data["members"].DataList.Count > 1)
            row.SetValue("title", Text(data["memberMap"].DataDictionary[member].DataDictionary, "title"));
        if (kind == "group")
        {
            var parent = data["memberMap"].DataDictionary[member].DataDictionary;
            row.SetValue("duration", parent["duration"]);
            row.SetValue("treeCount", Number(parent, "count"));
        }
        return row;
    }

    public string InitialExpandedMember(string version, string activeId)
    {
        var data = Get(version);
        if (data == null) return "";
        var map = data["memberMap"].DataDictionary;
        string member = activeId.StartsWith("bili:") && activeId.Length >= 17 ? activeId.Substring(5, 12) : BrowseSource;
        if (!map.ContainsKey(member)) member = BrowseSource;
        DataToken selected;
        return map.TryGetValue(member, TokenType.DataDictionary, out selected) && Number(selected.DataDictionary, "count") > 1 ? member : "";
    }

    public DataList BuildSelectionRows(string version, string expandedMember)
    {
        var data = Get(version);
        if (data == null) return null;
        if (IsMovieVersion(version)) return PlaybackRows(version, "");
        var members = data["members"].DataList;
        var visible = new DataList();
        for (int i = 0; i < members.Count; i++)
        {
            var member = members[i].DataDictionary; string bv = Text(member, "id");
            int first = Number(member, "first"), count = Number(member, "count");
            if (members.Count == 1)
            {
                for (int j = 0; j < count; j++) visible.Add(CatalogDisplayRow(version, first + j, "single", bv));
                continue;
            }
            visible.Add(CatalogDisplayRow(version, first, count > 1 ? "group" : "single", bv));
            if (count > 1 && expandedMember == bv)
                for (int j = 0; j < count; j++) visible.Add(CatalogDisplayRow(version, first + j, "child", bv));
        }
        return visible;
    }

    public DataDictionary PlaybackRow(string version, int position, string scope)
    {
        var data = Get(version); if (data == null) return null;
        var all = data["parts"].DataList; if (position < 0 || position >= all.Count) return null;
        var part = all[position].DataDictionary; var row = new DataDictionary();
        row.SetValue("id", Text(part, "id")); row.SetValue("title", Text(part, "partTitle") == "" ? Text(part, "title") : Text(part, "partTitle"));
        row.SetValue("artist", Text(part, "singer") == "" ? Text(part, "artist") : Text(part, "singer")); row.SetValue("slot", 0d);
        if (IsMovieVersion(version)) { row.SetValue("label", Text(part, "label")); row.SetValue("number", Number(part, "number")); }
        row.SetValue("duration", Seconds(part));
        row.SetValue("catalog", version); row.SetValue("catalogSlot", Number(data, "slot"));
        row.SetValue("catalogScope", scope); row.SetValue("catalogCount", ScopeCount(version, scope));
        row.SetValue("catalogIndex", position);
        return row;
    }

    public int ScopeCount(string version, string scope)
    {
        var d = Get(version); if (d == null) return 0;
        if (scope == "") return d["parts"].DataList.Count;
        DataToken member; return d["memberMap"].DataDictionary.TryGetValue(scope, TokenType.DataDictionary, out member) ? Number(member.DataDictionary, "count") : 0;
    }

    public int BrowseMemberCount(string bv)
    {
        var data = Get(BrowseVersion); DataToken found;
        return data != null && data["memberMap"].DataDictionary.TryGetValue(bv, TokenType.DataDictionary, out found) ? Number(found.DataDictionary, "count") : 0;
    }

    public DataList BrowseMemberParts(string bv)
    {
        var data = Get(BrowseVersion); DataToken found;
        if (data == null || !data["memberMap"].DataDictionary.TryGetValue(bv, TokenType.DataDictionary, out found)) return null;
        int first = Number(found.DataDictionary, "first"), count = Number(found.DataDictionary, "count");
        var list = new DataList(); var all = data["parts"].DataList;
        for (int i = 0; i < count; i++)
        {
            var part = all[first + i].DataDictionary; var row = PlaybackRow(BrowseVersion, first + i, bv);
            row.SetValue("singer", Text(part, "singer")); row.SetValue("playIndex", 0);
            row.SetValue("part", i + 1); row.SetValue("partTitle", Text(part, "partTitle"));
            list.Add(row);
        }
        return list;
    }

    public DataDictionary Next(string version, string scope, string current)
    {
        var d = Get(version); if (d == null) return null; DataToken at;
        if (!d["indices"].DataDictionary.TryGetValue(current, out at)) return null;
        int position = at.Int + 1; int end = d["parts"].DataList.Count;
        if (scope != "") { DataToken member; if (!d["memberMap"].DataDictionary.TryGetValue(scope, TokenType.DataDictionary, out member)) return null;
            if (at.Int < Number(member.DataDictionary, "first")) return null;
            end = Number(member.DataDictionary, "first") + Number(member.DataDictionary, "count"); }
        return position < end ? PlaybackRow(version, position, scope) : null;
    }

    private void Retry()
    {
        if (receiver != null) receiver.Retire(); receiver = null; pending = false;
        if (++attempts > 3) { Fail("选集目录读取失败，请重新读取链接"); return; }
        retryAt = Time.realtimeSinceStartup + 5.1f;
    }
    public void RetryDirectory()
    {
        if (room == null && lobby == null || room != null && !room.InRoom()) return;
        failedVersion = failedMessage = ""; Error = ""; browseFailed = false;
        string active = OwnerActiveVersion();
        if (active != "" && !Has(active)) EnsurePlayback(active, OwnerActiveSlot());
        else if (browseWanted != "" && !Has(browseWanted)) Begin(browseWanted, browseSlot, true);
    }
    public string ErrorFor(string version) { return failedVersion == version ? failedMessage : ""; }
    private void Fail(string message) { failedVersion = wanted; failedMessage = message; if (forBrowse) browseFailed = true; Cancel(); Error = message; if (requestStatus != null) requestStatus.Fail(message); RefreshOwner(); if (forBrowse && room != null && room.bili != null) room.bili.CatalogDirectoryFailed(message); }
    private void Cancel() { if (requestStatus != null) requestStatus.Cancel(); requests.CancelString(this); if (receiver != null) receiver.Retire(); receiver = null; pending = queued = Loading = false; }
    private void OnDisable() { Cancel(); }
}

}
