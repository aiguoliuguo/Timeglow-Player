namespace EmoHome888
{
using VRC.SDK3.Data;
using VRC.SDKBase;

public partial class EmoKtvBiliCatalog
{
    private bool movieLookup;
    public bool IsMovieVersion(string version) { return version != null && version.StartsWith("movie:"); }

    private VRCUrl DirectoryUrl(string version, int slot)
    {
        if (!IsMovieVersion(version)) return ValidSlot(slot) ? urls[slot] : VRCUrl.Empty;
        var movie = room != null ? room.movies : lobby == null ? null : lobby.movies;
        if (movie == null || movie.catalog == null) return VRCUrl.Empty;
        return movieLookup ? movie.catalog.Lookup("movie:catalog:" + version.Substring(6)) :
            movie.catalog.ValidSlot(slot) ? movie.catalog.Metadata(slot) : VRCUrl.Empty;
    }

    private void LookupMovieDirectory()
    {
        if (requestStatus != null) requestStatus.Succeed();
        movieLookup = true; queued = pending = false; retryAt = 0f;
    }

    private bool ReadMovieLookup(DataDictionary body)
    {
        DataToken rows;
        if (!body.TryGetValue("rows", TokenType.DataList, out rows)) return false;
        string id = "movie:catalog:" + wanted.Substring(6);
        for (int i = 0; i < rows.DataList.Count; i++)
        {
            if (rows.DataList[i].TokenType != TokenType.DataDictionary) continue;
            var row = rows.DataList[i].DataDictionary;
            if (Text(row, "contentId") != id) continue;
            int slot = Number(row, "slot");
            if (slot < 1 || slot > 65535) return false;
            movieLookup = false; rootSlot = nextSlot = slot; return true;
        }
        return false;
    }

    public string ReadMovieDirectory(DataDictionary body)
    {
        Prepare();
        DataToken descriptor, entries;
        bool detail = Text(body, "kind") == "movieDetail";
        var header = detail && body.TryGetValue("catalog", TokenType.DataDictionary, out descriptor)
            ? descriptor.DataDictionary : body;
        string version = Text(header, "version");
        if (!IsMovieVersion(version) || !Version(version) || Number(header, "slot") < 1 ||
            Number(header, "slot") > 65535 ||
            !body.TryGetValue(detail ? "allEpisodes" : "episodes", TokenType.DataList, out entries)) return "";
        var rows = entries.DataList;
        if (rows.Count == 0 || detail && Number(header, "count") != rows.Count) return "";
        var indices = new DataDictionary();
        for (int i = 0; i < rows.Count; i++)
        {
            if (rows[i].TokenType != TokenType.DataDictionary) return "";
            var row = rows[i].DataDictionary;
            string id = Text(row, "id");
            if (!id.StartsWith("movie:") || id.Length > 80 || Text(row, "title") == "" ||
                Number(row, "number") != i + 1 || indices.ContainsKey(id)) return "";
            indices.SetValue(id, i);
        }
        var saved = new DataDictionary();
        saved.SetValue("parts", rows); saved.SetValue("indices", indices);
        saved.SetValue("title", Text(body, "title")); saved.SetValue("slot", Number(header, "slot"));
        saved.SetValue("members", new DataList()); saved.SetValue("memberMap", new DataDictionary());
        CacheDirectory(version, saved);
        return version;
    }

    private void CacheDirectory(string version, DataDictionary saved)
    {
        var owner = DirectoryStore();
        if (owner != this) { owner.CacheDirectory(version, saved); return; }
        Prepare();
        if (!cache.ContainsKey(version)) cacheOrder.Add(version);
        cache.SetValue(version, saved);
        while (cacheOrder.Count > 6)
        {
            string oldest = "";
            for (int i = 0; i < cacheOrder.Count; i++)
            {
                string candidate = cacheOrder[i].String;
                if (candidate == OwnerActiveVersion() || candidate == BrowseVersion || candidate == version ||
                    sharedDirectoryPeer != null && (candidate == sharedDirectoryPeer.OwnerActiveVersion() || candidate == sharedDirectoryPeer.BrowseVersion)) continue;
                oldest = candidate; cacheOrder.RemoveAt(i); break;
            }
            if (oldest == "") break;
            cache.Remove(oldest);
        }
    }

    public int IndexOf(string version, string scope, string id)
    {
        var data = Get(version); DataToken value, member;
        if (data == null || !data["indices"].DataDictionary.TryGetValue(id, out value)) return -1;
        int position = value.Int;
        if (scope == "") return position;
        if (!data["memberMap"].DataDictionary.TryGetValue(scope, TokenType.DataDictionary, out member)) return -1;
        int first = Number(member.DataDictionary, "first"), count = Number(member.DataDictionary, "count");
        return position >= first && position < first + count ? position - first : -1;
    }

    public DataList PlaybackRows(string version, string scope)
    {
        var data = Get(version); DataToken listsToken, cached, member;
        if (data == null) return null;
        var lists = data.TryGetValue("playlists", TokenType.DataDictionary, out listsToken)
            ? listsToken.DataDictionary : new DataDictionary();
        if (lists.TryGetValue(scope, TokenType.DataList, out cached)) return cached.DataList;
        int first = 0, count = data["parts"].DataList.Count;
        if (scope != "")
        {
            if (!data["memberMap"].DataDictionary.TryGetValue(scope, TokenType.DataDictionary, out member)) return null;
            first = Number(member.DataDictionary, "first"); count = Number(member.DataDictionary, "count");
        }
        var rows = new DataList();
        for (int i = 0; i < count; i++) rows.Add(PlaybackRow(version, first + i, scope));
        lists.SetValue(scope, rows); data.SetValue("playlists", lists);
        return rows;
    }
}
}
