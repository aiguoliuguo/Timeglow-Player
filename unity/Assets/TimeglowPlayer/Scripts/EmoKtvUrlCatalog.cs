using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvUrlCatalog : UdonSharpBehaviour
{
    public string baseUrl = "https://api.example.com/v2";
    public string mediaBaseUrl = "https://api.example.com/v3";
    [HideInInspector] public VRCUrl[] audioUrls, videoUrls, metadataUrls, coverUrls, stateUrls, lookupUrls;
    [HideInInspector] public VRCUrl[] transportFrames;
    [HideInInspector] public VRCUrl[] utf16SearchOpenUrls;

    public VRCUrl Utf16SearchOpen(int provider, int firstFrame)
    {
        int index = provider * 4096 + firstFrame;
        return utf16SearchOpenUrls != null && index >= 0 && index < utf16SearchOpenUrls.Length
            ? utf16SearchOpenUrls[index] : VRCUrl.Empty;
    }

    public int Bucket(string identity)
    {
        long value = 2166136261L;
        for (int i = 0; i < identity.Length; i++)
        {
            if (identity[i] > 127) return -1;
            value = ((value ^ (long)identity[i]) * 16777619L) & 4294967295L;
        }
        return (int)((value ^ (value >> 16)) & 65535L);
    }

    public bool ValidSlot(int slot) { return slot > 0 && audioUrls != null && slot < audioUrls.Length; }
    public VRCUrl Audio(int slot) { return ValidSlot(slot) ? audioUrls[slot] : VRCUrl.Empty; }
    public VRCUrl Video(int slot) { return ValidSlot(slot) ? videoUrls[slot] : VRCUrl.Empty; }
    public VRCUrl Metadata(int slot) { return ValidSlot(slot) ? metadataUrls[slot] : VRCUrl.Empty; }
    public VRCUrl Cover(int slot) { return ValidSlot(slot) ? coverUrls[slot] : VRCUrl.Empty; }
    public VRCUrl State(int slot) { return ValidSlot(slot) ? stateUrls[slot] : VRCUrl.Empty; }
    public VRCUrl Lookup(string identity)
    {
        int index = Bucket(identity);
        return index >= 0 && lookupUrls != null && index < lookupUrls.Length ? lookupUrls[index] : VRCUrl.Empty;
    }
}
