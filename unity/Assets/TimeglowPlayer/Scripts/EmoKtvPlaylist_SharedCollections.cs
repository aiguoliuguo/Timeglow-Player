using VRC.SDK3.Data;
using UnityEngine;

public partial class EmoKtvPlaylist
{
    public EmoHome888.EmoKtvSharedContentCache sharedContentCache;
    private string sharedCollectionKey = "", sharedCollectionValue = "", sharedCollectionResponse = "";
    private bool sharedCollectionWaiting, sharedCollectionFromCache;

    private bool TrySharedCollection(string value)
    {
        if (sharedContentCache == null) return false;
        string key = sharedContentCache.NeteaseKey(value); if (key == "") return false;
        sharedCollectionKey = key; sharedCollectionValue = value;
        string json = sharedContentCache.Get(key);
        if (json != "")
        {
            sharedCollectionResponse = json; sharedCollectionFromCache = true;
            ApplyResponse(); reading = false; ReleaseSharedCollection(); Render(); return true;
        }
        if (sharedContentCache.Claim(key, this) != 0) return false;
        sharedCollectionWaiting = true; return true;
    }
    private void TickSharedCollection()
    {
        if (sharedContentCache == null || sharedCollectionKey == "") return;
        if (!reading) { ReleaseSharedCollection(); return; }
        if (!sharedCollectionWaiting) { sharedContentCache.Renew(sharedCollectionKey, this); return; }
        string json = sharedContentCache.Get(sharedCollectionKey);
        if (json != "")
        {
            sharedCollectionResponse = json; sharedCollectionFromCache = true; sharedCollectionWaiting = false;
            ApplyResponse(); reading = false; ReleaseSharedCollection(); Render(); return;
        }
        if (sharedContentCache.Pending(sharedCollectionKey)) return;
        string value = sharedCollectionValue; ReleaseSharedCollection(); reading = false; OpenNumericCollection(value);
    }
    private void ReleaseSharedCollection()
    {
        if (sharedContentCache != null && sharedCollectionKey != "") sharedContentCache.Release(sharedCollectionKey, this);
        sharedCollectionKey = sharedCollectionResponse = ""; sharedCollectionWaiting = sharedCollectionFromCache = false;
    }
}
