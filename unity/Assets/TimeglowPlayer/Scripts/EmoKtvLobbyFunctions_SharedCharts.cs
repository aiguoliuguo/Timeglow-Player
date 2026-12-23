using VRC.SDK3.Data;
using VRC.SDKBase;
using UnityEngine;

public partial class EmoKtvLobbyFunctions
{
    public EmoHome888.EmoKtvSharedContentCache sharedChartCache;
    private bool chartFromCache, chartResponseAccepted, hallWorkSuspended;

    public bool CanRequestHere()
    {
        return gameObject.activeInHierarchy && (session == null || session.player == null || !session.player.HallMediaSuspended);
    }

    private void SuspendLocalRequests()
    {
        CancelLobbyWork();
        if (library != null) library.CancelLocalRequests();
        if (playlist != null) playlist.CancelLocalRequests();
    }

    private void OnDisable()
    {
        SuspendLocalRequests(); hallWorkSuspended = true;
    }

    private string ChartCacheKey(int index)
    {
        VRCUrl url = index < 0 ? chartDirectoryUrl : ChartUrlAt(index);
        return VRCUrl.IsNullOrEmpty(url) ? "" : "netease-chart:" + url.Get();
    }

    private bool ValidChartRows(DataList songs)
    {
        var seen = new DataDictionary();
        for (int i = 0; i < songs.Count; i++)
        {
            if (songs[i].TokenType != TokenType.DataDictionary) return false;
            var row = songs[i].DataDictionary; string id = Text(row, "id");
            if (!library.IsNeteaseId(id) || Text(row, "provider") != "netease" ||
                Text(row, "providerSongId") != id.Substring(3) || Text(row, "title") == "" ||
                Text(row, "singer") == "" || seen.ContainsKey(id)) return false;
            seen.SetValue(id, true);
        }
        return true;
    }

    private bool TryCachedChart(int index)
    {
        if (sharedChartCache == null || !ChartContextVisible()) return false;
        string key = ChartCacheKey(index), json = sharedChartCache.Get(key);
        if (json == "") return false;
        chartIndex = index;
        chartRequestUrl = index < 0 ? chartDirectoryUrl : ChartUrlAt(index);
        chartFromCache = true;
        ReceiveChart(token, chartRequestUrl, json, true);
        chartFromCache = false;
        if (chartResponseAccepted && index == -1)
            chartDirectoryRefreshAt = Time.unscaledTime + sharedChartCache.Remaining(key);
        return chartResponseAccepted;
    }

    public void StoreChartSnapshot(int index, DataDictionary body)
    {
        if (sharedChartCache == null || body == null || index < -1 || index >= TotalChartSlots()) return;
        DataToken json;
        if (VRCJson.TrySerializeToJson(body, JsonExportType.Minify, out json))
            sharedChartCache.Put(ChartCacheKey(index), json.String, 300f, this);
    }
}
