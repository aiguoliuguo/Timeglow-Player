using UdonSharp;
using VRC.SDK3.Components.Video;
using Yamadev.YamaStream;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvDecoderRelay : Listener
{
    public EmoKtvLocalAudioDriver driver;
    public VideoPlayerHandle handle;
    public override void OnVideoReady() { if (driver != null) driver.DecoderReady(this); }
    public override void OnVideoStart() { if (driver != null) driver.DecoderStarted(this); }
    public override void OnVideoError(VideoError error) { if (driver != null) driver.DecoderFailed(this, error); }
    public override void OnVideoEnd() { if (driver != null) driver.DecoderEnded(this); }
    public override void OnTextureUpdated() { if (driver != null) driver.TextureUpdated(this); }
}
