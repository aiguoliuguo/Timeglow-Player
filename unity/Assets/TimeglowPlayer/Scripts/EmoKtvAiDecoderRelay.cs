using UdonSharp;
using VRC.SDK3.Components.Video;
using Yamadev.YamaStream;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvAiDecoderRelay : Listener
{
    public EmoKtvAccompaniment owner;
    public VideoPlayerHandle handle;
    public override void OnVideoReady() { if (owner != null) owner.AuxReady(this); }
    public override void OnVideoError(VideoError error) { if (owner != null) owner.AuxError(this, error); }
}
