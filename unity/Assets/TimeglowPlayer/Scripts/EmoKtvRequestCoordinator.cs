using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using Yamadev.YamaStream;

// One local coordinator; networking ownership never controls a client's quotas.
[DefaultExecutionOrder(-100)]
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvRequestCoordinator : UdonSharpBehaviour
{
    public VideoPlayerHandle[] videoHandles;
    public VideoPlayerHandle[] accompanimentHandles;
    public EmoKtvMusicVideo musicVideo;
    public EmoKtvUrlPoolClient urlPool;
    [System.NonSerialized] public VRCUrl leaseUrl;
    [System.NonSerialized] public bool leaseAllowed;
    [System.NonSerialized] public string leaseBindingKey;
    [HideInInspector] public VideoPlayerHandle requestedVideo;
    [HideInInspector] public UdonSharpBehaviour requestedStringOwner;
    [HideInInspector] public string requestedStringEvent;
    [HideInInspector] public int requestedStringPriority;
    public float videoInterval = 5.1f;
    public float dataInterval = 5.1f;
    [HideInInspector] public int videoRequests, stringRequests, imageRequests;
    [HideInInspector] public float lastVideoSent = -100f;
    [HideInInspector] public float lastStringSent = -100f;
    [HideInInspector] public float lastImageSent = -100f;

    private UdonSharpBehaviour[] stringOwners = new UdonSharpBehaviour[16];
    private string[] stringEvents = new string[16];
    private int[] stringPriorities = new int[16];
    private float[] stringQueuedAt = new float[16];
    private UdonSharpBehaviour[] imageOwners = new UdonSharpBehaviour[8];
    private string[] imageEvents = new string[8];
    private float nextTick;

    public void CheckLease()
    {
        leaseAllowed = urlPool != null && urlPool.AllowsUrl(leaseUrl);
        leaseBindingKey = leaseAllowed ? urlPool.CurrentKey() : "";
    }

    public void VideoRequested()
    {
        var handle = requestedVideo;
        requestedVideo = null;
        if (handle == null) return;
        if (accompanimentHandles != null)
            for (int i = 0; i < accompanimentHandles.Length; i++) if (handle == accompanimentHandles[i]) return;
        RegisterVideo(handle);
        if (musicVideo != null && handle != musicVideo.video) musicVideo.BeginAudioLoad();
    }

    private void RegisterVideo(VideoPlayerHandle handle)
    {
        int count = videoHandles == null ? 0 : videoHandles.Length;
        for (int i = 0; i < count; i++) if (videoHandles[i] == handle) return;
        var updated = new VideoPlayerHandle[count + 1];
        for (int i = 0; i < count; i++) updated[i] = videoHandles[i];
        updated[count] = handle;
        videoHandles = updated;
    }

    public void RetryVideoDispatch(VideoPlayerHandle handle)
    {
        if (!Utilities.IsValid(handle) || !handle.HasScheduledLoad) return;
        if (accompanimentHandles != null)
            for (int i = 0; i < accompanimentHandles.Length; i++) if (handle == accompanimentHandles[i]) return;
        RegisterVideo(handle);
        // Use the same lease checks and shared quota as Update; never bypass the scheduler.
        DispatchVideo(Time.realtimeSinceStartup);
    }

    public bool QueueString(UdonSharpBehaviour owner, string eventName, int priority)
    {
        if (!Utilities.IsValid(owner)) return false;
        int free = -1;
        for (int i = 0; i < stringOwners.Length; i++)
        {
            if (stringOwners[i] == owner)
            { stringPriorities[i] = Mathf.Min(stringPriorities[i], priority); stringEvents[i] = eventName; return true; }
            if (free < 0 && !Utilities.IsValid(stringOwners[i])) free = i;
        }
        if (free < 0) return false;
        stringOwners[free] = owner; stringEvents[free] = eventName;
        stringPriorities[free] = priority; stringQueuedAt[free] = Time.realtimeSinceStartup;
        return true;
    }

    // Package components use this bridge to avoid referencing Assembly-CSharp.
    public void StringRequested()
    {
        var owner = requestedStringOwner;
        string eventName = requestedStringEvent;
        int priority = requestedStringPriority;
        requestedStringOwner = null; requestedStringEvent = null;
        QueueString(owner, eventName, priority);
    }

    public void CancelString(UdonSharpBehaviour owner)
    {
        for (int i = 0; i < stringOwners.Length; i++)
            if (stringOwners[i] == owner) { stringOwners[i] = null; stringEvents[i] = null; }
    }

    public bool QueueImage(UdonSharpBehaviour owner, string eventName)
    {
        if (!Utilities.IsValid(owner)) return false;
        int free = -1;
        for (int i = 0; i < imageOwners.Length; i++)
        {
            if (imageOwners[i] == owner) return true;
            if (free < 0 && !Utilities.IsValid(imageOwners[i])) free = i;
        }
        if (free < 0) return false;
        imageOwners[free] = owner; imageEvents[free] = eventName;
        return true;
    }

    public void CancelImage(UdonSharpBehaviour owner)
    {
        for (int i = 0; i < imageOwners.Length; i++)
            if (imageOwners[i] == owner) { imageOwners[i] = null; imageEvents[i] = null; }
    }

    private void Update()
    {
        float now = Time.realtimeSinceStartup;
        if (now < nextTick) return;
        nextTick = now + .05f;
        DispatchVideo(now);
        DispatchString(now);
        DispatchImage(now);
    }

    private void DispatchVideo(float now)
    {
        if (videoHandles == null || (urlPool != null && urlPool.HallMediaSuspended)) return;
        VideoPlayerHandle selected = null, timedOut = null;
        int priority = int.MaxValue;
        for (int i = 0; i < videoHandles.Length; i++)
        {
            var handle = videoHandles[i];
            if (!Utilities.IsValid(handle) || !handle.gameObject.activeInHierarchy) continue;
            if (handle.HasLoadTimedOut && timedOut == null) timedOut = handle;
            if (handle.HasScheduledLoad && handle.LeaseAllowsLoad() && handle.LoadPriority < priority)
            { selected = handle; priority = handle.LoadPriority; }
        }
        if (timedOut != null) timedOut.FailLoadTimeout();
        if (selected == null || now - lastVideoSent < Mathf.Max(5.1f, videoInterval)) return;
        // Reserve before calling the decoder: error callbacks can be synchronous.
        lastVideoSent = now; videoRequests++;
        selected.DispatchScheduledLoad();
    }

    private void DispatchString(float now)
    {
        if (now - lastStringSent < Mathf.Max(5.1f, dataInterval)) return;
        int selected = -1;
        float best = float.MaxValue;
        bool criticalSelected = false;
        for (int i = 0; i < stringOwners.Length; i++)
        {
            var owner = stringOwners[i];
            if (!Utilities.IsValid(owner) || !owner.gameObject.activeInHierarchy)
            { stringOwners[i] = null; continue; }
            // Aging allows long keyword transfers to progress without starving.
            bool critical = stringPriorities[i] <= -100;
            float score = critical ? -(now - stringQueuedAt[i]) : stringPriorities[i] - (now - stringQueuedAt[i]) / 15f;
            if (selected < 0 || critical && !criticalSelected || critical == criticalSelected && score < best)
            { selected = i; best = score; criticalSelected = critical; }
        }
        if (selected < 0) return;
        var receiver = stringOwners[selected];
        string eventName = stringEvents[selected];
        stringOwners[selected] = null; stringEvents[selected] = null;
        lastStringSent = now; stringRequests++;
        receiver.SendCustomEvent(eventName);
    }

    private void DispatchImage(float now)
    {
        if (now - lastImageSent < Mathf.Max(5.1f, dataInterval)) return;
        int selected = -1;
        for (int i = 0; i < imageOwners.Length; i++)
        {
            if (!Utilities.IsValid(imageOwners[i]) || !imageOwners[i].gameObject.activeInHierarchy)
            { imageOwners[i] = null; continue; }
            if (selected < 0) selected = i;
        }
        if (selected < 0) return;
        var receiver = imageOwners[selected]; string eventName = imageEvents[selected];
        imageOwners[selected] = null; imageEvents[selected] = null;
        lastImageSent = now; imageRequests++;
        receiver.SendCustomEvent(eventName);
    }
}
