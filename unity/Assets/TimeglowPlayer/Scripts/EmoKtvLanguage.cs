using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using VRC.SDKBase;

[DefaultExecutionOrder(-200)]
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvLanguage : UdonSharpBehaviour
{
    public int language;
    public bool automatic=true;
    public string[] keys, chinese, english, japanese, korean, traditional;
    public Text[] textTargets;
    public int[] textIds;
    public TMP_Text[] tmpTargets;
    public int[] tmpIds;
    public UdonSharpBehaviour[] listeners;
    public Component[] initialTargets;
    public string[] initialSources;
    public int[] messageIds, messageArity, messageLocalArgs;
    public string[] messageTokens;
    [System.NonSerialized] public int revision, missingKeys;
    private bool started, applying;
    private Component[] tracked=new Component[512];
    private Text[] trackedText=new Text[512];
    private TMP_Text[] trackedTmp=new TMP_Text[512];
    private string[] rawMessages=new string[512], renderedMessages=new string[512];
    private int[] trackedRevisions=new int[512];
    private int trackedCount;
    private int[] sortedTargetIds=new int[512],sortedTargetSlots=new int[512];
    private bool[] contentTargets=new bool[512];

    private void Start()
    {
        started=true;if(automatic)language=Detect(VRCPlayerApi.GetCurrentLanguage());RegisterDefaults();ApplyLanguage();
    }
    public int Detect(string code)
    {
        if(code==null||code=="")return 1;code=code.ToLowerInvariant();
        if(code.StartsWith("ja"))return 2;if(code.StartsWith("ko"))return 3;
        if(code.StartsWith("zh"))return code.Contains("hant")||code.Contains("tw")||code.Contains("hk")||code.Contains("mo")?4:0;
        return 1;
    }
    public override void OnLanguageChanged(string language)
    {if(automatic){this.language=Detect(language);if(started)ApplyLanguage();}}
    public void SetLanguage(int value){language=Mathf.Clamp(value,0,4);automatic=false;ApplyLanguage();}
    public void SelectAutomatic(){automatic=true;language=Detect(VRCPlayerApi.GetCurrentLanguage());ApplyLanguage();}
    public void SelectChinese(){SetLanguage(0);} public void SelectEnglish(){SetLanguage(1);}
    public void SelectJapanese(){SetLanguage(2);} public void SelectKorean(){SetLanguage(3);} public void SelectTraditional(){SetLanguage(4);}

    public int Find(string key)
    {
        if(key==null||keys==null)return -1;int low=0,high=keys.Length-1;
        while(low<=high){int middle=(low+high)/2;int comparison=string.CompareOrdinal(keys[middle],key);if(comparison==0)return middle;if(comparison<0)low=middle+1;else high=middle-1;}return -1;
    }
    public string Value(int id)
    {
        if(id<0||keys==null||id>=keys.Length)return "";
        string value=language==0?chinese[id]:language==1?english[id]:language==2?japanese[id]:language==3?korean[id]:traditional[id];
        return value==null||value==""?english[id]:value;
    }
    public string Get(string key)
    {
        if(key==null)return "";int id=Find(key);if(id<0){missingKeys++;return key;}return Value(id);
    }
    public string Context(string key,string fallbackEnglish)
    {
        int id=Find(key+"|"+fallbackEnglish);if(id>=0)return Value(id);
        if(language==1)return fallbackEnglish;return Get(key);
    }
    public string Format(string key,string a,string b,string c,string d)
    {return string.Format(Get(key),new object[]{a,b,c,d});}
    public string Message(string raw)
    {return TranslateMessage(raw,0);}
    [RecursiveMethod]
    private string TranslateMessage(string raw,int depth)
    {
        if(raw==null)return "";if(raw=="")return raw;int exact=Find(raw);if(exact>=0)return Value(exact);if(language==0)return raw;
        if(messageIds==null)return raw;
        for(int rule=0;rule<messageIds.Length;rule++)
        {
            int arity=messageArity[rule],at=rule*5;string first=messageTokens[at],last=messageTokens[at+arity];
            if(!raw.StartsWith(first)||!raw.EndsWith(last)||raw.Length<first.Length+last.Length)continue;
            string a="",b="",c="",d="";int position=first.Length;bool matched=true;
            for(int parameter=0;parameter<arity;parameter++)
            {
                string delimiter=messageTokens[at+parameter+1];int end;
                if(parameter==arity-1)end=raw.Length-delimiter.Length;
                else end=delimiter==""?-1:raw.IndexOf(delimiter,position);
                if(end<position){matched=false;break;}
                string argument=raw.Substring(position,end-position);
                if(depth<2 && (messageLocalArgs[rule]&(1<<parameter))!=0)argument=TranslateMessage(argument,depth+1);
                if(parameter==0)a=argument;else if(parameter==1)b=argument;else if(parameter==2)c=argument;else d=argument;
                position=end+delimiter.Length;
            }
            if(matched&&position==raw.Length)return string.Format(Value(messageIds[rule]),new object[]{a,b,c,d});
        }
        return raw;
    }
    public string TrackMessage(Component target,string raw)
    {
        if(target==null)return Message(raw);int slot=TargetSlot(target,true);if(slot<0)return Message(raw);
        bool wasContent=contentTargets[slot];contentTargets[slot]=false;
        if(wasContent||rawMessages[slot]!=raw||trackedRevisions[slot]!=revision)
        {rawMessages[slot]=raw;renderedMessages[slot]=Message(raw);trackedRevisions[slot]=revision;}
        return renderedMessages[slot];
    }
    public string Content(Component target,string value)
    {
        if(target!=null){int slot=TargetSlot(target,true);if(slot>=0){contentTargets[slot]=true;rawMessages[slot]=renderedMessages[slot]=null;}}
        return value;
    }

    private int TargetSlot(Component target,bool create)
    {
        int id=target.GetInstanceID(),low=0,high=trackedCount-1;
        while(low<=high){int middle=(low+high)/2;int found=sortedTargetIds[middle];if(found==id)return sortedTargetSlots[middle];if(found<id)low=middle+1;else high=middle-1;}
        if(!create||trackedCount>=tracked.Length)return -1;
        int slot=trackedCount;for(int i=trackedCount;i>low;i--){sortedTargetIds[i]=sortedTargetIds[i-1];sortedTargetSlots[i]=sortedTargetSlots[i-1];}
        sortedTargetIds[low]=id;sortedTargetSlots[low]=slot;trackedCount++;
        tracked[slot]=target;trackedText[slot]=target.GetComponent<Text>();trackedTmp[slot]=target.GetComponent<TMP_Text>();trackedRevisions[slot]=-1;return slot;
    }
    private void RegisterDefaults()
    {
        if(initialTargets==null)return;
        for(int i=0;i<initialTargets.Length;i++)if(initialTargets[i]!=null&&TargetSlot(initialTargets[i],false)<0)
            TrackMessage(initialTargets[i],initialSources[i]);
    }
    public void ApplyLanguage()
    {
        if(applying)return;if(!started)RegisterDefaults();applying=true;revision++;
        if(textTargets!=null)for(int i=0;i<textTargets.Length;i++)if(textTargets[i]!=null)textTargets[i].text=Value(textIds[i]);
        if(tmpTargets!=null)for(int i=0;i<tmpTargets.Length;i++)if(tmpTargets[i]!=null)tmpTargets[i].text=Value(tmpIds[i]);
        for(int i=0;i<trackedCount;i++)if(tracked[i]!=null&&!contentTargets[i])
        {
            string value=Message(rawMessages[i]);renderedMessages[i]=value;trackedRevisions[i]=revision;
            if(trackedText[i]!=null)trackedText[i].text=value;else if(trackedTmp[i]!=null)trackedTmp[i].text=value;
        }
        if(started&&listeners!=null)for(int i=0;i<listeners.Length;i++)if(listeners[i]!=null)listeners[i].SendCustomEvent("RefreshLanguage");
        applying=false;
    }
}
