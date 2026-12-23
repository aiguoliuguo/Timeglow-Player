using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using Yamadev.YamaStream;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtv888PlaybackControls : UdonSharpBehaviour
{
    public Controller player;
    public BoxCollider roomBounds;
    public EmoKtv888PanelLock interactionLock;
    public Slider seekSlider, volumeSlider;
    public Text elapsedLabel, durationLabel, volumeLabel, statusLabel;
    public Button playButton, loopButton, nextButton;
    public Button exitPlaybackButton;
    public Text exitPlaybackLabel;
    public GameObject playIcon, pauseGroup, pauseIcon, stopIcon;
    public GameObject muteIcon, zeroVolumeIcon, lowVolumeIcon, highVolumeIcon;
    public Image loopImage;
    public EmoKtv888Danmaku danmaku;
    public RectTransform danmakuSettingsMount;
    private EmoKtv888MediaPanel roomMedia;
    private bool updating, dragging, cancelled;
    private float nextRefresh;

    private void Update()
    {
        if(Time.realtimeSinceStartup<nextRefresh)return;
        nextRefresh=Time.realtimeSinceStartup+.1f;
        RefreshView();
    }
    public bool InRoom()
    {
        var local=Networking.LocalPlayer;
        if(!Utilities.IsValid(local)||roomBounds==null)return false;
        Vector3 offset=roomBounds.transform.InverseTransformPoint(local.GetPosition())-roomBounds.center;
        Vector3 half=roomBounds.size*.5f;
        return Mathf.Abs(offset.x)<=half.x&&Mathf.Abs(offset.y)<=half.y&&Mathf.Abs(offset.z)<=half.z;
    }
    private bool CanInteract()
    {return InRoom() && (interactionLock == null || !interactionLock.BlocksInput());}
    public bool CanUseControlBar()
    {return CanInteract()&&player!=null&&(int)player.PlayerPermission>=(int)PlayerPermission.Editor;}
    public void RefreshView()
    {
        if(player==null||player.VideoPlayerHandle==null)return;
        if(roomMedia==null)roomMedia=player.GetComponent<EmoKtv888MediaPanel>();
        bool can=CanUseControlBar(),live=player.IsLive,available=!player.Stopped&&!player.IsLoading;
        if(!can)CancelSeek();
        float duration=player.Duration,time=player.VideoTime,volume=player.Volume;
        updating=true;
        if(seekSlider!=null){seekSlider.interactable=can&&available&&!live&&duration>0;if(!dragging)seekSlider.value=!live&&duration>0?Mathf.Clamp01(time/duration):0;}
        if(volumeSlider!=null){volumeSlider.interactable=CanInteract();volumeSlider.value=volume;}
        updating=false;
        if(elapsedLabel!=null)elapsedLabel.text=live?"直播中":FormatTime(dragging&&seekSlider!=null?seekSlider.value*duration:time);
        if(durationLabel!=null)durationLabel.text=live?"--:--":FormatTime(duration);
        if(volumeLabel!=null)volumeLabel.text=Mathf.RoundToInt(volume*100)+"%";
        bool preparing=roomMedia!=null&&roomMedia.IsPreparingPlayback();
        if(statusLabel!=null){statusLabel.text=preparing?"正在准备…":player.IsLoading?"加载中…":"";statusLabel.gameObject.SetActive(preparing||player.IsLoading);}
        if(playButton!=null)playButton.interactable=can&&available;
        bool stopping = roomMedia != null && roomMedia.IsStoppingAfterCurrent();
        if(loopButton!=null)loopButton.interactable=can&&!stopping;
        if (exitPlaybackButton != null && exitPlaybackLabel != null)
        {
            bool canExit = roomMedia != null && roomMedia.CanExitPlayback();
            bool enabled = can && canExit;
            exitPlaybackButton.interactable = enabled;
            exitPlaybackLabel.text = stopping ? "播完停止" : canExit && !roomMedia.HasManualWaiting() ? "播完停止" : "切回待播";
            exitPlaybackLabel.color = enabled ? new Color32(240, 245, 251, 255) : new Color32(132, 142, 154, 255);
        }
        if (nextButton != null)
        {
            bool playerHasNext = (player.Queue != null && player.Queue.Length > 0) ||
                (player.ActivePlaylist != null && player.ActivePlaylist.Length > 0 && player.PlayingTrackIndex >= 0);
            nextButton.interactable = can && (roomMedia == null ? playerHasNext : roomMedia.HasPlaybackNext(playerHasNext));
        }
        bool playing=player.IsPlaying&&!player.Paused;
        if(playIcon!=null)playIcon.SetActive(!playing);
        if(pauseGroup!=null)pauseGroup.SetActive(playing);
        if(pauseIcon!=null)pauseIcon.SetActive(!live);
        if(stopIcon!=null)stopIcon.SetActive(live);
        if(muteIcon!=null)muteIcon.SetActive(player.Mute);
        if(zeroVolumeIcon!=null)zeroVolumeIcon.SetActive(!player.Mute&&volume<=.001f);
        if(lowVolumeIcon!=null)lowVolumeIcon.SetActive(!player.Mute&&volume>.001f&&volume<.5f);
        if(highVolumeIcon!=null)highVolumeIcon.SetActive(!player.Mute&&volume>=.5f);
        if(loopImage!=null)loopImage.color=player.Loop?new Color(.55f,.78f,1):Color.white;
    }
    private string FormatTime(float value)
    {
        if(float.IsNaN(value)||float.IsInfinity(value)||value<0)value=0;
        int seconds=Mathf.FloorToInt(value);
        string shortTime=((seconds/60)%60).ToString("00")+":"+(seconds%60).ToString("00");
        return seconds>=3600?(seconds/3600).ToString("00")+":"+shortTime:shortTime;
    }
    public void PlayPause(){if(!CanUseControlBar()||player.Stopped||player.IsLoading)return;player.TakeOwnership();if(player.IsLive)player.Stopped=true;else player.Paused=!player.Paused;RefreshView();}
    public void Reload(){if(CanInteract()&&player!=null)player.Reload();}
    public void Loop()
    {
        if (!CanUseControlBar()) return;
        if (roomMedia == null) roomMedia = player.GetComponent<EmoKtv888MediaPanel>();
        if (roomMedia != null && roomMedia.IsStoppingAfterCurrent()) return;
        player.TakeOwnership();
        player.Loop = !player.Loop;
        RefreshView();
    }

    public void ExitPlayback()
    {
        if (!CanUseControlBar()) return;
        if (roomMedia == null) roomMedia = player.GetComponent<EmoKtv888MediaPanel>();
        if (roomMedia != null) roomMedia.ExitPlayback();
        RefreshView();
    }
    public void Next()
    {
        if(!CanUseControlBar())return;
        if(roomMedia==null)roomMedia=player.GetComponent<EmoKtv888MediaPanel>();
        if (roomMedia == null || !roomMedia.TryPlayNext())
        {
            player.TakeOwnership();
            if(player.Queue!=null)player.Queue.TakeOwnership();
            if(player.SlideMode)player.SetPage(player.SlidePage+1);else player.Forward();
        }
        RefreshView();
    }
    public void Mute(){if(!CanInteract()||player==null)return;player.Mute=!player.Mute;RefreshView();}
    public void VolumeChanged(){if(!updating&&CanInteract()&&player!=null&&volumeSlider!=null)player.Volume=Mathf.Clamp01(volumeSlider.value);}
    public void OpenDanmaku()
    {
        if (CanInteract() && danmaku != null) danmaku.TogglePanelAt(danmakuSettingsMount);
    }
    public void BeginSeek(){cancelled=!CanUseControlBar();dragging=!cancelled;}
    public void CancelSeek(){if(dragging)cancelled=true;dragging=false;}
    public void EndSeek(){bool submit=dragging&&!cancelled;dragging=false;cancelled=false;if(submit)ApplySeek();RefreshView();}
    public void SeekChanged(){if(!updating&&!dragging&&!cancelled)ApplySeek();}
    private void ApplySeek(){if(!CanUseControlBar()||seekSlider==null||!seekSlider.interactable||player.Stopped||player.IsLive)return;player.TakeOwnership();player.SetTime(seekSlider.value*player.Duration);}
    private void OnDisable()
    {
        dragging = cancelled = false;
        if (danmaku != null && danmakuSettingsMount != null) danmaku.ClosePanelAt(danmakuSettingsMount);
    }
}
