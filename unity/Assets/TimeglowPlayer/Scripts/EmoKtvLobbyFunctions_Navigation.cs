using TMPro;
using UnityEngine;
using VRC.SDK3.Data;
using VRC.SDKBase;

public partial class EmoKtvLobbyFunctions
{
    public VRCUrl chartDirectoryUrl;
    public TMP_Text[] chartCountLabels;
    private string[] chartKeys={"rising","new","original","hot"};
    private string[] chartIds={"19723756","3779629","2884035","3778678"};
    private int[] chartTotals=new int[4];
    private bool[] chartCountReady=new bool[4];
    private bool chartDirectoryReady,chartDirectoryFailed;
    private int chartDirectoryAttempts;
    private float chartDirectoryRefreshAt,chartDirectoryRetryAt;
    private int navigationChartIndex=-1;
    private string navigationCollectionTitle="";

    public bool ChartContextVisible()
    {return CanRequestHere()&&ui!=null&&ui.NavigationSource()==0&&!ui.IsFavoritesPage()&&library!=null&&!library.IsFavoritesView()&&!library.IsHotSongsView()&&library.searchProvider==1;}

    public void NeteaseHomeOpened()
    {
        if(receiver!=null||chartQueued)CancelChartNavigationRequest();
        CloseSleepAll();
        if (playlist != null) playlist.LeaveSongNavigation();
        navigationChartIndex=-1;navigationCollectionTitle="";
        if(chartDirectoryFailed){chartDirectoryFailed=false;chartDirectoryAttempts=0;chartDirectoryRetryAt=0;}
        RefreshSleepCounts();
    }
    public void BeginSongSearch()
    {
        CancelChartNavigationRequest();
        CloseSleepAll();
        if (playlist != null) playlist.LeaveSongNavigation();
        navigationChartIndex = -1;
        navigationCollectionTitle = "";
    }

    private void EnsureChartDirectory()
    {
        if (!ChartContextVisible() || !ui.ShowingNeteaseHome() || receiver != null || chartQueued || requests == null || VRCUrl.IsNullOrEmpty(chartDirectoryUrl)) return;
        if (chartDirectoryReady && Time.unscaledTime < chartDirectoryRefreshAt) return;
        if (TryCachedChart(-1)) return;
        if (chartDirectoryAttempts >= 6 || Time.unscaledTime < chartDirectoryRetryAt) return;
        chartIndex = -1; chartQueued = requests.QueueString(this, nameof(DispatchChart), 3);
        if (chartQueued) chartDirectoryAttempts++;
        RefreshChartCounts();
    }
    private bool ApplyChartDirectory(DataDictionary body)
    {
        DataToken schema,ok,rows;
        if(!body.TryGetValue("schema",TokenType.Double,out schema)||schema.Double!=1||
            !body.TryGetValue("ok",TokenType.Boolean,out ok)||!ok.Boolean||
            !body.TryGetValue("charts",TokenType.DataList,out rows)||rows.DataList.Count!=4)return false;
        for(int i=0;i<4;i++)
        {
            if(rows.DataList[i].TokenType!=TokenType.DataDictionary)return false;
            var row=rows.DataList[i].DataDictionary;DataToken total,ready;
            if(Text(row,"key")!=chartKeys[i]||Text(row,"playlistId")!=chartIds[i]||
                !row.TryGetValue("total",TokenType.Double,out total)||total.Double<0||total.Double>1000||
                !row.TryGetValue("ready",TokenType.Boolean,out ready))return false;
        }
        bool allReady=true;
        for(int i=0;i<4;i++)
        {
            var row=rows.DataList[i].DataDictionary;
            if(row["ready"].Boolean){chartTotals[i]=(int)row["total"].Double;chartCountReady[i]=true;}else allReady=false;
        }
        ApplyBundledCuratedDirectory(body);
        chartDirectoryReady=allReady;chartDirectoryFailed=false;
        if(allReady)chartDirectoryAttempts=0;else chartDirectoryRetryAt=Time.unscaledTime+6f;
        chartDirectoryRefreshAt=Time.unscaledTime+300f;RefreshChartCounts();
        if(catalogStatus!=null)catalogStatus.text="";
        return true;
    }
    private void RefreshChartCounts()
    {
        for(int i=0;chartCountLabels!=null&&i<chartCountLabels.Length&&i<4;i++)
        {
            var label=chartCountLabels[i];if(label==null)continue;
            label.gameObject.SetActive(true);
            label.text=chartCountReady[i]||chartTotals[i]>0?chartTotals[i]+" 首":chartDirectoryFailed?"暂不可用":"加载中";
        }
        RefreshSleepCounts();
    }
    private void ChartRequestFailed()
    {
        if (chartFromCache) { chartIndex = -2; chartQueued = false; return; }
        bool directory = chartIndex == -1; chartIndex = -2; chartQueued = false;
        if(directory){chartDirectoryFailed=true;chartDirectoryRetryAt=Time.unscaledTime+6f;RefreshChartCounts();}
        else if (ChartContextVisible()) { library.NavigateContentBack(); Status("榜单读取失败，点击封面重试"); }
        if(catalogStatus!=null)catalogStatus.text=directory?"榜单信息暂未就绪，点击封面可重试":"榜单读取失败，点击封面重试";
    }
    private void CancelChartNavigationRequest()
    {
        if (chartIndex >= 0) Status("");
        token++;chartQueued=false;chartIndex=-2;
        if(requests!=null)requests.CancelString(this);
        if(receiver!=null)receiver.Retire();receiver=null;
        if(catalogStatus!=null)catalogStatus.text="";
    }

    public bool NeteaseDetail() { return navigationChartIndex >= 0 || navigationCollectionTitle != ""; }

    public string NeteasePageTitle()
    {
        if (ShowingSleepAll()) return "助眠歌单";
        if (navigationChartIndex >= 0) return ChartNameAt(navigationChartIndex);
        if (navigationCollectionTitle != "") return navigationCollectionTitle;
        return ui.ShowingNeteaseHome() ? "网易云" : "“" + library.NavigationPageTitle() + "”";
    }

    public void SongPageChanged()
    {
        if (ui.NavigationSource() == 0 && !ui.IsFavoritesPage() && library.searchProvider == 1 && !library.IsFavoritesView()) return;
        CloseSleepAll();
        if (chartQueued || receiver != null) CancelChartNavigationRequest();
        if (playlist != null) playlist.LeaveSongNavigation();
    }
}
