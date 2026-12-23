using UdonSharp;
using VRC.SDK3.Data;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvHotSongs : EmoKtvHotSongsSource
{
    public EmoKtvLibrary library;

    protected override bool ScheduleSnapshot()
    {
        return library != null && library.keywordTransport != null && library.keywordTransport.requests != null &&
            library.keywordTransport.requests.QueueString(this, nameof(DispatchSnapshot), 3);
    }

    protected override void UnscheduleSnapshot()
    {
        if (library != null && library.keywordTransport != null && library.keywordTransport.requests != null)
            library.keywordTransport.requests.CancelString(this);
    }

    protected override bool ValidSong(DataToken row) { return library.ValidSong(row); }
    protected override void RefreshViews() { if (library != null) library.RefreshHotSongs(); }

    protected override bool CanRequestSnapshot()
    { return library != null && library.CanRequestHere(); }
}
