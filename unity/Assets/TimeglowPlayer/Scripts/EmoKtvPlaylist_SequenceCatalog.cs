using UnityEngine;
using VRC.SDK3.Data;
using VRC.SDKBase;

public partial class EmoKtvPlaylist
{
    private string cachedSequenceKey = "";
    private DataList cachedSequenceRows;
    private string sequenceLoadKey = "", sequenceLoadKind = "", sequenceLoadId = "";
    private float sequenceRetryAt;

    public bool CanPlayAsCatalog()
    {
        EnsureState();
        return !reading && (currentKind == "playlist" || currentKind == "album") &&
            Digits(currentId) != "" && songs != null && songs.Count > 0 &&
            (selected.Count == 0 || allSelected);
    }

    private DataList BuildSequenceRows(DataList sourceSongs)
    {
        if (sourceSongs == null || sourceSongs.Count == 0) return null;
        var playable = new DataList();
        var seen = new DataDictionary();
        for (int i = 0; i < sourceSongs.Count; i++)
        {
            if (sourceSongs[i].TokenType != TokenType.DataDictionary) return null;
            var song = sourceSongs[i].DataDictionary;
            string id = Text(song, "id"), title = Text(song, "title");
            if (!id.StartsWith("ne:") || Digits(id.Substring(3)) == "" || title == "" || seen.ContainsKey(id)) return null;
            seen.SetValue(id, true);
            if (Text(song, "availability") == "DENY") continue;
            string artist = Text(song, "artist");
            if (artist == "") artist = Text(song, "singer");
            if (artist == "") artist = "—";
            if (id.Length > 80) continue;
            if (title.Length > 300) title = title.Substring(0, 300);
            if (artist.Length > 300) artist = artist.Substring(0, 300);
            var row = new DataDictionary();
            row.SetValue("id", id);
            row.SetValue("title", title);
            row.SetValue("artist", artist);
            row.SetValue("slot", song.ContainsKey("slot") ? Number(song, "slot") : Number(song, "playIndex"));
            int duration = Number(song, "duration");
            if (duration > 0) row.SetValue("duration", duration);
            playable.Add(row);
        }
        return playable;
    }

    public DataDictionary BuildCatalogEntry()
    {
        if (!CanPlayAsCatalog()) return null;
        string key = "netease:" + currentKind + ":" + currentId;
        DataList playable = BuildSequenceRows(songs);
        if (playable == null || playable.Count == 0) return null;
        cachedSequenceKey = key;
        cachedSequenceRows = playable;
        var first = playable[0].DataDictionary;
        var entry = new DataDictionary();
        entry.SetValue("catalog", key);
        entry.SetValue("catalogSlot", 1);
        entry.SetValue("catalogScope", "");
        entry.SetValue("catalogCount", playable.Count);
        entry.SetValue("sequenceIndex", 0);
        entry.SetValue("id", Text(first, "id"));
        entry.SetValue("title", Text(first, "title"));
        entry.SetValue("artist", Text(first, "artist"));
        entry.SetValue("slot", Number(first, "slot"));
        int duration = Number(first, "duration");
        if (duration > 0) entry.SetValue("duration", duration);
        return entry;
    }

    public DataList ResolveSequenceCatalog(string catalogKey)
    {
        EnsureState();
        if (string.IsNullOrEmpty(catalogKey)) return null;
        string kind = catalogKey.StartsWith("netease:playlist:") ? "playlist" :
            catalogKey.StartsWith("netease:album:") ? "album" : "";
        if (kind == "") return null;
        string identity = Digits(catalogKey.Substring(kind == "album" ? 14 : 17));
        if (identity == "") return null;
        if (cachedSequenceKey == catalogKey && cachedSequenceRows != null && cachedSequenceRows.Count > 0)
            return cachedSequenceRows;
        if (!reading && currentKind == kind && currentId == identity && songs != null && songs.Count > 0)
        {
            DataList local = BuildSequenceRows(songs);
            if (local != null && local.Count > 0)
            {
                cachedSequenceKey = catalogKey;
                cachedSequenceRows = local;
                return local;
            }
        }
        if (sharedContentCache != null)
        {
            string cached = sharedContentCache.Get(catalogKey);
            if (cached != "")
            {
                DataList parsed = ParseSequenceCollectionBody(cached, kind, identity, true);
                if (parsed != null && parsed.Count > 0)
                {
                    cachedSequenceKey = catalogKey;
                    cachedSequenceRows = parsed;
                    return parsed;
                }
            }
        }
        if (sequenceLoadKey == "" && Time.realtimeSinceStartup >= sequenceRetryAt &&
            transport != null && !transport.Busy && !reading && !adding && !submitQueued && !resetting &&
            gameObject.activeInHierarchy &&
            (lobbyFunctions == null || lobbyFunctions.CanRequestHere() || (session != null && session.IsReady)))
        {
            sequenceLoadKey = catalogKey;
            sequenceLoadKind = kind;
            sequenceLoadId = identity;
            reading = true;
            responseApplied = false;
            transport.SearchNetease = true;
            transport.SearchNeteaseInput = false;
            transport.UseDirect = false;
            transport.NumericImport = true;
            transport.ImportSong = false;
            transport.ImportAlbum = kind == "album";
            transport.ImportId = identity;
            transport.DirectUrl = VRCUrl.Empty;
            transport.Keyword = "playlist";
            transport.BeginSearch();
            if (!transport.Busy) CompleteSequenceCollection(true);
        }
        return null;
    }

    private DataList ParseSequenceCollectionBody(string json, string expectedKind, string expectedId, bool fromCache)
    {
        DataToken root, ok, rowsToken, count;
        if (!VRCJson.TryDeserializeFromJson(json, out root) || root.TokenType != TokenType.DataDictionary)
            return null;
        var body = root.DataDictionary;
        string idKey = expectedKind == "album" ? "albumId" : "playlistId";
        if (!body.TryGetValue("ok", TokenType.Boolean, out ok) || !ok.Boolean ||
            Text(body, "provider") != "netease" || Text(body, "kind") != expectedKind ||
            Text(body, idKey) != expectedId ||
            !body.TryGetValue("songs", TokenType.DataList, out rowsToken) ||
            !body.TryGetValue("total", TokenType.Double, out count) || count.Double != rowsToken.DataList.Count)
            return null;
        DataList playable = BuildSequenceRows(rowsToken.DataList);
        if (playable != null && !fromCache && sharedContentCache != null)
            sharedContentCache.PutNetease(body, this);
        return playable;
    }

    private void ApplySequenceCollectionResponse()
    {
        string key = sequenceLoadKey, kind = sequenceLoadKind, id = sequenceLoadId;
        DataList playable = ParseSequenceCollectionBody(transport.Response, kind, id, false);
        if (playable != null && playable.Count > 0)
        {
            cachedSequenceKey = key;
            cachedSequenceRows = playable;
            CompleteSequenceCollection(false);
            if (lobbyFunctions != null) lobbyFunctions.RefreshParts();
            return;
        }
        CompleteSequenceCollection(true);
    }

    private void CompleteSequenceCollection(bool backoff)
    {
        sequenceLoadKey = sequenceLoadKind = sequenceLoadId = "";
        if (backoff) sequenceRetryAt = Time.realtimeSinceStartup + 15f;
    }
}
