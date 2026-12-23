using TMPro;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Data;

public partial class EmoKtvLobbyFunctions
{
    [Header("Lobby NetEase Sleep Playlists")]
    public GameObject sleepAllPage;
    public RectTransform sleepAllContent;
    public ScrollRect sleepAllScroll;
    public GameObject[] sleepAllCards;
    public string[] sleepIds;
    public string[] sleepNames;
    public string[] sleepTags;
    public int[] sleepTotals;
    public VRC.SDKBase.VRCUrl[] sleepUrls;
    public TMP_Text[] sleepHomeCounts;
    public TMP_Text[] sleepAllCounts;
    public TMP_Text sleepAllCountLabel;
    public Image[] sleepFilterImages;
    public TMP_Text[] sleepFilterLabels;
    public string[] sleepFilterTags;

    [Header("Lobby Top-Row Featured Playlists")]
    public string[] featuredIds;
    public string[] featuredNames;
    public int[] featuredTotals;
    public VRC.SDKBase.VRCUrl[] featuredUrls;
    public TMP_Text[] featuredCounts;

    private bool sleepAllView;
    private int sleepFilter;

    public bool ShowingSleepAll()
    {
        return sleepAllView && ChartContextVisible();
    }

    public void CloseSleepAll()
    {
        sleepAllView = false;
        if (sleepAllPage != null && sleepAllPage.activeSelf) sleepAllPage.SetActive(false);
    }

    public void OpenSleepAll()
    {
        if (!ChartContextVisible() || ui == null) return;
        CancelChartNavigationRequest();
        if (playlist != null) playlist.LeaveSongNavigation();
        sleepFilter = 0;
        sleepAllView = true;
        navigationChartIndex = -1;
        navigationCollectionTitle = "";
        RefreshSleepCounts();
        RefreshSleepAllGrid();
        ResetSleepAllScroll();
        ui.SearchResults();
    }

    public void OpenFeatured0() { OpenFeatured(0); }
    public void OpenFeatured1() { OpenFeatured(1); }
    public void OpenFeatured2() { OpenFeatured(2); }
    public void OpenFeatured3() { OpenFeatured(3); }

    public void OpenSleep0() { OpenSleep(0); }
    public void OpenSleep1() { OpenSleep(1); }
    public void OpenSleep2() { OpenSleep(2); }
    public void OpenSleep3() { OpenSleep(3); }
    public void OpenSleep4() { OpenSleep(4); }
    public void OpenSleep5() { OpenSleep(5); }
    public void OpenSleep6() { OpenSleep(6); }
    public void OpenSleep7() { OpenSleep(7); }
    public void OpenSleep8() { OpenSleep(8); }
    public void OpenSleep9() { OpenSleep(9); }
    public void OpenSleep10() { OpenSleep(10); }
    public void OpenSleep11() { OpenSleep(11); }

    public void FilterSleep0() { SetSleepFilter(0); }
    public void FilterSleep1() { SetSleepFilter(1); }
    public void FilterSleep2() { SetSleepFilter(2); }
    public void FilterSleep3() { SetSleepFilter(3); }
    public void FilterSleep4() { SetSleepFilter(4); }
    public void FilterSleep5() { SetSleepFilter(5); }

    private void SetSleepFilter(int index)
    {
        if (sleepFilterTags == null || index < 0 || index >= sleepFilterTags.Length) return;
        if (sleepFilter == index) return;
        sleepFilter = index;
        RefreshSleepAllGrid();
        ResetSleepAllScroll();
    }

    public int TotalChartSlots()
    {
        int fc = featuredIds == null ? 0 : featuredIds.Length;
        int sc = sleepIds == null ? 0 : sleepIds.Length;
        return 4 + fc + sc;
    }

    public VRC.SDKBase.VRCUrl ChartUrlAt(int index)
    {
        if (index >= 0 && index < 4 && chartUrls != null && index < chartUrls.Length) return chartUrls[index];
        int fc = featuredUrls == null ? 0 : featuredUrls.Length;
        if (index >= 4 && index < 4 + fc) return featuredUrls[index - 4];
        int s = index - 4 - fc;
        if (sleepUrls != null && s >= 0 && s < sleepUrls.Length) return sleepUrls[s];
        return VRC.SDKBase.VRCUrl.Empty;
    }

    public string ChartIdAt(int index)
    {
        if (index >= 0 && index < 4) return chartIds[index];
        int fc = featuredIds == null ? 0 : featuredIds.Length;
        if (index >= 4 && index < 4 + fc) return featuredIds[index - 4];
        int s = index - 4 - fc;
        if (sleepIds != null && s >= 0 && s < sleepIds.Length) return sleepIds[s];
        return "";
    }

    public string ChartNameAt(int index)
    {
        if (index >= 0 && index < 4) return names[index];
        int fc = featuredNames == null ? 0 : featuredNames.Length;
        if (index >= 4 && index < 4 + fc) return featuredNames[index - 4];
        int s = index - 4 - fc;
        if (sleepNames != null && s >= 0 && s < sleepNames.Length) return sleepNames[s];
        return "网易云歌单";
    }

    private void SyncCuratedTotalBySlot(int index, int count)
    {
        int fc = featuredTotals == null ? 0 : featuredTotals.Length;
        if (index >= 4 && index < 4 + fc)
        {
            featuredTotals[index - 4] = count;
            RefreshSleepCounts();
            return;
        }
        int s = index - 4 - fc;
        if (sleepTotals != null && s >= 0 && s < sleepTotals.Length)
        {
            sleepTotals[s] = count;
            RefreshSleepCounts();
        }
    }

    private void ApplyBundledCuratedDirectory(DataDictionary body)
    {
        DataToken curatedToken;
        if (body == null || !body.TryGetValue("curated", TokenType.DataList, out curatedToken)) return;
        DataList rows = curatedToken.DataList;
        bool updated = false;
        for (int i = 0; i < rows.Count; i++)
        {
            if (rows[i].TokenType != TokenType.DataDictionary) continue;
            var row = rows[i].DataDictionary;
            DataToken readyToken, totalToken;
            if (!row.TryGetValue("ready", TokenType.Boolean, out readyToken) || !readyToken.Boolean) continue;
            if (!row.TryGetValue("total", TokenType.Double, out totalToken) || totalToken.Double <= 0 || totalToken.Double > 1000) continue;
            string pid = Text(row, "playlistId");
            int count = (int)totalToken.Double;
            if (featuredIds != null && featuredTotals != null)
            {
                for (int fi = 0; fi < featuredIds.Length && fi < featuredTotals.Length; fi++)
                    if (featuredIds[fi] == pid) { featuredTotals[fi] = count; updated = true; }
            }
            if (sleepIds != null && sleepTotals != null)
            {
                for (int si = 0; si < sleepIds.Length && si < sleepTotals.Length; si++)
                    if (sleepIds[si] == pid) { sleepTotals[si] = count; updated = true; }
            }
        }
        if (updated) RefreshSleepCounts();
    }

    private void OpenFeatured(int index)
    {
        if (featuredIds == null || index < 0 || index >= featuredIds.Length) return;
        OpenChart(4 + index);
    }

    private void OpenSleep(int index)
    {
        if (sleepIds == null || index < 0 || index >= sleepIds.Length) return;
        int fc = featuredIds == null ? 0 : featuredIds.Length;
        OpenChart(4 + fc + index);
    }

    private void RefreshSleepCounts()
    {
        string pending = chartDirectoryFailed ? "暂不可用" : "加载中";
        if (featuredTotals != null && featuredCounts != null)
        {
            for (int i = 0; i < featuredCounts.Length && i < featuredTotals.Length; i++)
                if (featuredCounts[i] != null)
                    featuredCounts[i].text = featuredTotals[i] > 0 ? featuredTotals[i] + " 首" : pending;
        }
        if (sleepTotals == null) return;
        if (sleepHomeCounts != null)
        {
            for (int i = 0; i < sleepHomeCounts.Length && i < sleepTotals.Length; i++)
                if (sleepHomeCounts[i] != null)
                    sleepHomeCounts[i].text = sleepTotals[i] > 0 ? sleepTotals[i] + " 首" : pending;
        }
        if (sleepAllCounts != null)
        {
            for (int i = 0; i < sleepAllCounts.Length && i < sleepTotals.Length; i++)
                if (sleepAllCounts[i] != null)
                    sleepAllCounts[i].text = sleepTotals[i] > 0 ? sleepTotals[i] + " 首" : pending;
        }
    }

    private void RefreshSleepAllGrid()
    {
        if (sleepAllCards == null) return;
        string selectedTag = sleepFilterTags != null && sleepFilter > 0 && sleepFilter < sleepFilterTags.Length
            ? sleepFilterTags[sleepFilter]
            : "";
        int shown = 0;
        for (int i = 0; i < sleepAllCards.Length; i++)
        {
            GameObject card = sleepAllCards[i];
            if (card == null) continue;
            string cardTag = sleepTags != null && i < sleepTags.Length ? sleepTags[i] : "";
            bool match = selectedTag == "" || cardTag == selectedTag;
            card.SetActive(match);
            if (!match) continue;
            int col = shown % 4;
            int row = shown / 4;
            var rect = (RectTransform)card.transform;
            rect.anchoredPosition = new Vector2(20f + col * 214f, -8f - row * 248f);
            shown++;
        }
        if (sleepAllContent != null)
        {
            int rows = shown > 0 ? (shown + 3) / 4 : 1;
            float height = Mathf.Max(554f, 8f + rows * 248f + 12f);
            sleepAllContent.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
        }
        if (sleepAllCountLabel != null) sleepAllCountLabel.text = shown + " 个";
        RefreshSleepFilterVisuals();
    }

    private void RefreshSleepFilterVisuals()
    {
        if (sleepFilterImages == null || sleepFilterLabels == null) return;
        Color activeBg = new Color32(45, 72, 96, 255);
        Color idleBg = new Color32(35, 40, 51, 255);
        Color activeText = new Color32(174, 218, 250, 255);
        Color idleText = new Color32(155, 170, 184, 255);
        for (int i = 0; i < sleepFilterImages.Length && i < sleepFilterLabels.Length; i++)
        {
            bool active = i == sleepFilter;
            if (sleepFilterImages[i] != null) sleepFilterImages[i].color = active ? activeBg : idleBg;
            if (sleepFilterLabels[i] != null) sleepFilterLabels[i].color = active ? activeText : idleText;
        }
    }

    private void ResetSleepAllScroll()
    {
        if (sleepAllScroll != null)
        {
            sleepAllScroll.velocity = Vector2.zero;
            sleepAllScroll.verticalNormalizedPosition = 1f;
        }
        if (sleepAllContent != null)
            sleepAllContent.anchoredPosition = new Vector2(sleepAllContent.anchoredPosition.x, 0f);
    }
}
