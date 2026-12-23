using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Data;
using VRC.SDK3.Persistence;
using VRC.SDK3.StringLoading;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;
using Yamadev.YamaStream;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtv888Danmaku : UdonSharpBehaviour
{
    private const int FullRange = 4;
    public const int DefaultRange = FullRange;
    private const string PreferenceKey = "ktv.888.danmaku.v2";
    private const string SpatialPreferenceKey = "ktv.888.danmaku.spatial.v2";
    private const string PreviousSpatialPreferenceKey = "ktv.888.danmaku.spatial";
    private const int DefaultDepthCm = 380;
    private const int MinDepthCm = 10;
    private const int MaxDepthCm = 385;
    private const float SpatialFadeWidth = 96f;
    private const float ScreenViewMaxDepthMetres = .65f;
    private const float Width = 1920f;
    private const float Height = 1080f;
    // The room TV has no playback header to reserve space for.
    private const float TopInset = 0f;
    private const float LaneHeight = 66f;
    private const float FixedSeconds = 4.5f;
    // The official Web timing band for a 1920-wide reference screen.
    private const float MinTravelSeconds = 13f;
    private const float MaxTravelSeconds = 18f;
    private const int RollingMask = 1;
    private const int BottomMask = 2;
    private const int TopMask = 4;
    private const int ColorMask = 8;
    private const int DefaultTypes = RollingMask | BottomMask | TopMask | ColorMask;
    private const int NormalDensity = 0;
    private const int MoreDensity = 1;
    private const int OverlapDensity = 2;

    // 0..7: forward rolling speed tiers; 8: reverse rolling; 9: fixed top/bottom.
    private const int ForwardGroupCount = 8;
    private const int ReverseGroup = 8;
    private const int FixedGroup = 9;
    private const int TotalGroups = 10;
    private const float MinGroupSpeed = 108f;
    private const float GroupSpeedStep = 22f;

    // Small sealed batch buckets prevent mid-flight Outline mesh rebuilds while staying far below 65k vertices.
    private const int MaxBucketItems = 32;
    private const int MaxBucketChars = 640;
    private const float BucketSealWindowSeconds = 1.5f;

    private const int MaxLanes = 40;
    private const int BaseOverlapLayers = 3;
    private const int MaxTrackedSlots = MaxLanes * BaseOverlapLayers;

    private const int InitialPoolCapacity = 512;
    private const int InitialBucketCapacity = 32;
    private const int WarmPoolTarget = 320;
    private const int WarmBucketsTarget = 12;
    private const int PrewarmSlotsPerIdleFrame = 6;
    private const int MaxInstantiationsRegularFrame = 16;
    private const int MaxInstantiationsRebuildFrame = 32;
    private const int MaxSpawnsPerFrame = 48;
    private const float OverlapFrameTimeLimit = 0.022f;
    private const int OverlapSoftActiveCap = 1200;
    private const int MaxMetadataJsonLength = 12000000;

    public Yamadev.YamaStream.Controller controller;
    public EmoKtv888PlaybackControls roomControls;
    public EmoKtvSubtitles subtitles;
    public EmoKtvUrlCatalog catalog;
    public RectTransform viewport;
    public Text[] labels;
    public RectTransform spatialViewport;
    public RectTransform screenViewSpatialViewport;
    public Text[] screenViewSpatialLabels;
    public Text labelTemplate;
    public Text screenViewLabelTemplate;
    public RectTransform bucketTemplate;
    public RectTransform screenViewBucketTemplate;
    public Image spatialButton;
    public Text spatialButtonLabel, depthLabel;
    public Slider depthSlider;
    public GameObject panel;
    public Image entry, master, rollingButton, topButton, bottomButton, colorButton;
    public Image[] densityButtons;
    public RectTransform densityRow, lowerSettings;
    public BoxCollider panelCollider;
    public float compactPanelHeight;
    public Slider rangeSlider, opacitySlider, sizeSlider, speedSlider;
    public Text masterLabel, rangeLabel, opacityLabel, sizeLabel, speedLabel, statusLabel;
    public GameObject retry;
    public Color idleColor, selectedColor;

    private Transform settingsHome;
    private Vector3 settingsHomePosition;
    private DataList rows, weights;
    private int sourceStatus;
    private string loadedDanmakuKey = "";
    private string[] cachedText = new string[0];
    private int cursor;
    private float previous = -1f;
    private bool rebuildingWindow;
    private bool enabledByPlayer = true;
    private bool preferencesReady, changedBeforeRestore, pendingSave;
    private float saveAt;
    private int range = DefaultRange, typeMask = DefaultTypes, speedIndex = 2;
    private int density = NormalDensity;
    private int opacityPercent = 80, sizePercent = 100;
    private float[] rangeFractions = { .1f, .25f, .5f, .75f, 1f };
    private float[] speedFactors = { .4f, .7f, .1f + .9f, 1.3f, 1.6f };
    private string[] speedNames = { "极慢", "较慢", "适中", "较快", "极快" };

    private bool initialized;
    private int poolCount;
    private Text[] poolLabels;
    private RectTransform[] rects;
    private Text[] mirrorLabels;
    private RectTransform[] mirrorRects;
    private int[] kinds, tracks, itemLanes, itemGroups, itemBuckets, itemChars, activeMap;
    private float[] localXs, retireThresholds, widths, born, baseSpeeds, spatialDepth;
    private bool[] spatialEdgeFaded;

    private int[] freeStack;
    private int freeCount;
    private int[] activeIndices;
    private int activeCount;

    private float[] groupSpeeds;
    private float[] groupOffsets;
    private int[] groupActiveCounts;
    private int[] groupOpenBuckets;

    private int bucketCount;
    private int[] bucketGroups, bucketChars, bucketItemCounts;
    private bool[] bucketSealed;
    private float[] bucketFirstBorn;
    private RectTransform[] bucketRects;
    private RectTransform[] mirrorBucketRects;

    // O(1) per-slot and per-lane tail tracking eliminates O(activeCount) scans in FindTrack.
    private int[] tailRolling, tailReverse, tailTop, tailBottom;
    private int[] laneLatestRolling, laneLatestReverse, laneLatestTop, laneLatestBottom;
    private int overflowRoundRobin;
    private int frameInstantiations;
    private int frameSpawns;

    private bool spatialEnabled, spatialActive, spatialDirty;
    private int spatialDepthCm = DefaultDepthCm;
    private float spatialMaxZ;
    private bool screenViewSpatialActive;
    private float screenViewMaxZ;

    private void Start()
    {
        Initialize();
        ApplyLayout();
        RefreshControls();
    }

    private void Initialize()
    {
        if (initialized) return;
        if (labelTemplate == null && labels != null && labels.Length > 0) labelTemplate = labels[0];
        if (screenViewLabelTemplate == null && screenViewSpatialLabels != null && screenViewSpatialLabels.Length > 0)
            screenViewLabelTemplate = screenViewSpatialLabels[0];
        if (labelTemplate == null || viewport == null) return;

        initialized = true;
        if (labelTemplate.gameObject.activeSelf) labelTemplate.gameObject.SetActive(false);
        if (screenViewLabelTemplate != null && screenViewLabelTemplate.gameObject.activeSelf)
            screenViewLabelTemplate.gameObject.SetActive(false);
        if (bucketTemplate != null && bucketTemplate.gameObject.activeSelf)
            bucketTemplate.gameObject.SetActive(false);
        if (screenViewBucketTemplate != null && screenViewBucketTemplate.gameObject.activeSelf)
            screenViewBucketTemplate.gameObject.SetActive(false);

        groupSpeeds = new float[TotalGroups];
        groupOffsets = new float[TotalGroups];
        groupActiveCounts = new int[TotalGroups];
        groupOpenBuckets = new int[TotalGroups];
        for (int g = 0; g < ForwardGroupCount; g++) groupSpeeds[g] = MinGroupSpeed + g * GroupSpeedStep;
        groupSpeeds[ReverseGroup] = (Width + 240f) / 15.5f;
        groupSpeeds[FixedGroup] = 0f;
        for (int g = 0; g < TotalGroups; g++) groupOpenBuckets[g] = -1;

        bucketGroups = new int[InitialBucketCapacity];
        bucketChars = new int[InitialBucketCapacity];
        bucketItemCounts = new int[InitialBucketCapacity];
        bucketSealed = new bool[InitialBucketCapacity];
        bucketFirstBorn = new float[InitialBucketCapacity];
        bucketRects = new RectTransform[InitialBucketCapacity];
        mirrorBucketRects = new RectTransform[InitialBucketCapacity];
        bucketCount = 0;

        tailRolling = new int[MaxTrackedSlots];
        tailReverse = new int[MaxTrackedSlots];
        tailTop = new int[MaxTrackedSlots];
        tailBottom = new int[MaxTrackedSlots];
        laneLatestRolling = new int[MaxLanes];
        laneLatestReverse = new int[MaxLanes];
        laneLatestTop = new int[MaxLanes];
        laneLatestBottom = new int[MaxLanes];
        ResetTrackTails();

        int existing = labels == null ? 0 : labels.Length;
        int initialCap = InitialPoolCapacity;
        while (initialCap < existing) initialCap *= 2;

        poolLabels = new Text[initialCap];
        rects = new RectTransform[initialCap];
        mirrorLabels = new Text[initialCap];
        mirrorRects = new RectTransform[initialCap];
        kinds = new int[initialCap];
        tracks = new int[initialCap];
        itemLanes = new int[initialCap];
        itemGroups = new int[initialCap];
        itemBuckets = new int[initialCap];
        itemChars = new int[initialCap];
        activeMap = new int[initialCap];
        localXs = new float[initialCap];
        retireThresholds = new float[initialCap];
        widths = new float[initialCap];
        born = new float[initialCap];
        baseSpeeds = new float[initialCap];
        spatialDepth = new float[initialCap];
        spatialEdgeFaded = new bool[initialCap];
        freeStack = new int[initialCap];
        activeIndices = new int[initialCap];
        poolCount = 0;
        freeCount = 0;
        activeCount = 0;

        int mirrorExisting = screenViewSpatialLabels == null ? 0 : screenViewSpatialLabels.Length;
        for (int i = 0; i < existing; i++)
        {
            Text item = labels[i];
            if (item == null || item == labelTemplate) continue;
            if (item.gameObject.activeSelf) item.gameObject.SetActive(false);
            Text mirror = i < mirrorExisting ? screenViewSpatialLabels[i] : null;
            if (mirror == screenViewLabelTemplate) mirror = null;
            if (mirror != null && mirror.gameObject.activeSelf) mirror.gameObject.SetActive(false);
            RegisterSlot(item, mirror);
        }
    }

    private void ResetTrackTails()
    {
        for (int s = 0; s < MaxTrackedSlots; s++)
        {
            tailRolling[s] = -1;
            tailReverse[s] = -1;
            tailTop[s] = -1;
            tailBottom[s] = -1;
        }
        for (int l = 0; l < MaxLanes; l++)
        {
            laneLatestRolling[l] = -1;
            laneLatestReverse[l] = -1;
            laneLatestTop[l] = -1;
            laneLatestBottom[l] = -1;
        }
    }

    private void PrewarmIdleStep(bool idlePlayback)
    {
        if (!initialized) return;
        if (!idlePlayback && Time.unscaledDeltaTime > OverlapFrameTimeLimit) return;
        if (bucketCount < WarmBucketsTarget)
        {
            AllocateIdleBucket();
        }
        if (poolCount >= WarmPoolTarget) return;
        int target = Mathf.Min(WarmPoolTarget, poolCount + PrewarmSlotsPerIdleFrame);
        RectTransform hostBucket = bucketCount > 0 ? bucketRects[0] : ActiveDestination();
        while (poolCount < target)
        {
            GameObject clone = Instantiate(labelTemplate.gameObject);
            clone.SetActive(false);
            RectTransform rt = (RectTransform)clone.transform;
            rt.SetParent(hostBucket, false);
            clone.layer = hostBucket.gameObject.layer;
            RegisterSlot(clone.GetComponent<Text>(), null);
        }
    }

    private int RegisterSlot(Text item, Text mirror)
    {
        if (poolCount >= poolLabels.Length) GrowPoolArrays(poolLabels.Length * 2);
        int index = poolCount++;
        poolLabels[index] = item;
        rects[index] = item.rectTransform;
        mirrorLabels[index] = mirror;
        mirrorRects[index] = mirror != null ? mirror.rectTransform : null;
        kinds[index] = 0;
        itemBuckets[index] = -1;
        activeMap[index] = -1;
        freeStack[freeCount++] = index;
        return index;
    }

    private void GrowPoolArrays(int newCapacity)
    {
        Text[] nextLabels = new Text[newCapacity];
        RectTransform[] nextRects = new RectTransform[newCapacity];
        Text[] nextMirrorLabels = new Text[newCapacity];
        RectTransform[] nextMirrorRects = new RectTransform[newCapacity];
        int[] nextKinds = new int[newCapacity];
        int[] nextTracks = new int[newCapacity];
        int[] nextLanes = new int[newCapacity];
        int[] nextGroups = new int[newCapacity];
        int[] nextBuckets = new int[newCapacity];
        int[] nextChars = new int[newCapacity];
        int[] nextActiveMap = new int[newCapacity];
        float[] nextLocalXs = new float[newCapacity];
        float[] nextRetire = new float[newCapacity];
        float[] nextWidths = new float[newCapacity];
        float[] nextBorn = new float[newCapacity];
        float[] nextSpeeds = new float[newCapacity];
        float[] nextDepth = new float[newCapacity];
        bool[] nextFaded = new bool[newCapacity];
        int[] nextFree = new int[newCapacity];
        int[] nextActive = new int[newCapacity];

        for (int i = 0; i < poolCount; i++)
        {
            nextLabels[i] = poolLabels[i];
            nextRects[i] = rects[i];
            nextMirrorLabels[i] = mirrorLabels[i];
            nextMirrorRects[i] = mirrorRects[i];
            nextKinds[i] = kinds[i];
            nextTracks[i] = tracks[i];
            nextLanes[i] = itemLanes[i];
            nextGroups[i] = itemGroups[i];
            nextBuckets[i] = itemBuckets[i];
            nextChars[i] = itemChars[i];
            nextActiveMap[i] = activeMap[i];
            nextLocalXs[i] = localXs[i];
            nextRetire[i] = retireThresholds[i];
            nextWidths[i] = widths[i];
            nextBorn[i] = born[i];
            nextSpeeds[i] = baseSpeeds[i];
            nextDepth[i] = spatialDepth[i];
            nextFaded[i] = spatialEdgeFaded[i];
        }
        for (int i = 0; i < freeCount; i++) nextFree[i] = freeStack[i];
        for (int i = 0; i < activeCount; i++) nextActive[i] = activeIndices[i];

        poolLabels = nextLabels;
        rects = nextRects;
        mirrorLabels = nextMirrorLabels;
        mirrorRects = nextMirrorRects;
        kinds = nextKinds;
        tracks = nextTracks;
        itemLanes = nextLanes;
        itemGroups = nextGroups;
        itemBuckets = nextBuckets;
        itemChars = nextChars;
        activeMap = nextActiveMap;
        localXs = nextLocalXs;
        retireThresholds = nextRetire;
        widths = nextWidths;
        born = nextBorn;
        baseSpeeds = nextSpeeds;
        spatialDepth = nextDepth;
        spatialEdgeFaded = nextFaded;
        freeStack = nextFree;
        activeIndices = nextActive;
    }

    private void GrowBucketArrays(int newCapacity)
    {
        int[] nextGroups = new int[newCapacity];
        int[] nextChars = new int[newCapacity];
        int[] nextCounts = new int[newCapacity];
        bool[] nextSealed = new bool[newCapacity];
        float[] nextFirstBorn = new float[newCapacity];
        RectTransform[] nextRects = new RectTransform[newCapacity];
        RectTransform[] nextMirrors = new RectTransform[newCapacity];
        for (int i = 0; i < bucketCount; i++)
        {
            nextGroups[i] = bucketGroups[i];
            nextChars[i] = bucketChars[i];
            nextCounts[i] = bucketItemCounts[i];
            nextSealed[i] = bucketSealed[i];
            nextFirstBorn[i] = bucketFirstBorn[i];
            nextRects[i] = bucketRects[i];
            nextMirrors[i] = mirrorBucketRects[i];
        }
        bucketGroups = nextGroups;
        bucketChars = nextChars;
        bucketItemCounts = nextCounts;
        bucketSealed = nextSealed;
        bucketFirstBorn = nextFirstBorn;
        bucketRects = nextRects;
        mirrorBucketRects = nextMirrors;
    }

    private RectTransform ActiveDestination()
    {
        return spatialActive && spatialViewport != null ? spatialViewport : viewport;
    }

    private Vector2 GroupContainerPosition(int group)
    {
        if (group < ForwardGroupCount) return new Vector2(-groupOffsets[group], 0f);
        if (group == ReverseGroup) return new Vector2(groupOffsets[group], 0f);
        return Vector2.zero;
    }

    private int AllocateIdleBucket()
    {
        if (bucketCount >= bucketRects.Length) GrowBucketArrays(bucketRects.Length * 2);
        int index = bucketCount++;
        RectTransform created = CreateBucketTransform(bucketTemplate, ActiveDestination());
        created.gameObject.SetActive(false);
        bucketGroups[index] = -1;
        bucketChars[index] = 0;
        bucketItemCounts[index] = 0;
        bucketSealed[index] = false;
        bucketFirstBorn[index] = 0f;
        bucketRects[index] = created;
        mirrorBucketRects[index] = null;
        return index;
    }

    private int AcquireBucket(int group, int charLen, float currentTime)
    {
        int safeChars = Mathf.Min(charLen, MaxBucketChars);
        int open = groupOpenBuckets[group];
        if (open >= 0)
        {
            bool shouldSeal = bucketItemCounts[open] >= MaxBucketItems ||
                bucketChars[open] + safeChars > MaxBucketChars ||
                (bucketItemCounts[open] > 0 && currentTime - bucketFirstBorn[open] > BucketSealWindowSeconds);
            if (!shouldSeal) return open;
            bucketSealed[open] = true;
            groupOpenBuckets[group] = -1;
        }

        int chosen = -1;
        for (int b = 0; b < bucketCount; b++)
        {
            if (bucketItemCounts[b] == 0 && !bucketSealed[b] && bucketGroups[b] < 0)
            {
                chosen = b;
                break;
            }
        }
        if (chosen < 0) chosen = AllocateIdleBucket();

        bucketGroups[chosen] = group;
        bucketChars[chosen] = 0;
        bucketItemCounts[chosen] = 0;
        bucketSealed[chosen] = false;
        bucketFirstBorn[chosen] = currentTime;

        Vector2 pos = GroupContainerPosition(group);
        RectTransform bucketRect = bucketRects[chosen];
        bucketRect.anchoredPosition3D = new Vector3(pos.x, 0f, 0f);
        if (!bucketRect.gameObject.activeSelf) bucketRect.gameObject.SetActive(true);

        if (screenViewSpatialActive)
        {
            EnsureMirrorBucket(chosen);
            if (mirrorBucketRects[chosen] != null)
            {
                mirrorBucketRects[chosen].anchoredPosition3D = new Vector3(pos.x, 0f, 0f);
                if (!mirrorBucketRects[chosen].gameObject.activeSelf)
                    mirrorBucketRects[chosen].gameObject.SetActive(true);
            }
        }
        groupOpenBuckets[group] = chosen;
        return chosen;
    }

    private RectTransform CreateBucketTransform(RectTransform template, RectTransform parent)
    {
        GameObject go;
        if (template != null)
        {
            go = Instantiate(template.gameObject);
        }
        else
        {
            go = Instantiate(labelTemplate.gameObject);
            Text t = go.GetComponent<Text>();
            if (t != null) t.enabled = false;
        }
        RectTransform rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        go.layer = parent.gameObject.layer;
        rect.anchorMin = new Vector2(0f, 1f);
        rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(0f, 1f);
        rect.localScale = Vector3.one;
        rect.localRotation = Quaternion.identity;
        rect.sizeDelta = parent.sizeDelta;
        rect.anchoredPosition3D = Vector3.zero;
        return rect;
    }

    private void EnsureMirrorBucket(int bucketIndex)
    {
        if (mirrorBucketRects[bucketIndex] != null || screenViewSpatialViewport == null) return;
        RectTransform template = screenViewBucketTemplate != null ? screenViewBucketTemplate : bucketTemplate;
        RectTransform mirror = CreateBucketTransform(template, screenViewSpatialViewport);
        int g = bucketGroups[bucketIndex];
        Vector2 pos = g >= 0 ? GroupContainerPosition(g) : Vector2.zero;
        mirror.anchoredPosition3D = new Vector3(pos.x, 0f, 0f);
        mirror.gameObject.SetActive(bucketItemCounts[bucketIndex] > 0);
        mirrorBucketRects[bucketIndex] = mirror;
    }

    private int AcquireSlot()
    {
        if (freeCount > 0) return freeStack[--freeCount];
        int budget = rebuildingWindow ? MaxInstantiationsRebuildFrame : MaxInstantiationsRegularFrame;
        if (frameInstantiations >= budget) return -1;
        frameInstantiations++;
        GameObject clone = Instantiate(labelTemplate.gameObject);
        clone.SetActive(false);
        Text label = clone.GetComponent<Text>();
        RegisterSlot(label, null);
        return freeStack[--freeCount];
    }

    private void EnsureMirrorLabel(int index)
    {
        if (mirrorLabels[index] != null || screenViewSpatialViewport == null) return;
        Text sourceTemplate = screenViewLabelTemplate != null ? screenViewLabelTemplate : labelTemplate;
        if (sourceTemplate == null) return;
        GameObject clone = Instantiate(sourceTemplate.gameObject);
        clone.SetActive(false);
        Text copy = clone.GetComponent<Text>();
        mirrorLabels[index] = copy;
        mirrorRects[index] = copy.rectTransform;
    }

    private void Update()
    {
        Initialize();
        if (pendingSave && Time.unscaledTime >= saveAt) SavePreference();
        if (controller == null || controller.VideoPlayerHandle == null)
        {
            PrewarmIdleStep(true);
            return;
        }
        if (roomControls != null && !roomControls.InRoom())
        {
            if (previous >= 0f) ResetTimeline();
            PrewarmIdleStep(true);
            return;
        }
        PollSource();
        bool video = !controller.Stopped && !controller.IsLoading && !controller.IsLive;
        if (!video)
        {
            if (previous >= 0f) ResetTimeline();
            PrewarmIdleStep(true);
            return;
        }
        RenderAtTime(controller.VideoTime);
        if (frameInstantiations == 0 && frameSpawns == 0) PrewarmIdleStep(false);
    }

    private void OnDisable()
    {
        if (pendingSave) SavePreference();
    }

    public void ClearSource()
    {
        if (subtitles != null) subtitles.ClearSource();
        rows = null;
        weights = null;
        loadedDanmakuKey = "";
        cachedText = new string[0];
        sourceStatus = 0;
        ResetTimeline();
        RefreshControls();
    }

    public void SetSource(DataDictionary data)
    {
        if (data == null)
        {
            if (subtitles != null) subtitles.SetSource(null);
            return;
        }

        string incomingKey = "";
        DataToken cidToken, slotToken;
        if (data.TryGetValue("contentId", TokenType.String, out cidToken) && !string.IsNullOrEmpty(cidToken.String))
            incomingKey = cidToken.String;
        else if (data.TryGetValue("slot", out slotToken) && slotToken.IsNumber)
            incomingKey = "slot:" + (int)slotToken.Number;

        // Subtitle retries re-download the same metadata; never wipe an already-ready danmaku timeline.
        if (sourceStatus == 1 && rows != null && !string.IsNullOrEmpty(incomingKey) && incomingKey == loadedDanmakuKey)
        {
            DataToken subState;
            if (subtitles != null && data.TryGetValue("subtitleStatus", TokenType.String, out subState) && subState.String == "ready")
                subtitles.SetSource(data);
            return;
        }

        if (subtitles != null) subtitles.SetSource(data);

        DataToken state, items, scores;
        sourceStatus = !data.TryGetValue("danmakuStatus", TokenType.String, out state) ? 0 :
            state.String == "ready" ? 1 : state.String == "error" ? 2 : 0;
        rows = sourceStatus == 1 && data.TryGetValue("danmaku", TokenType.DataList, out items) ? items.DataList : null;
        weights = rows != null && data.TryGetValue("danmakuWeights", TokenType.DataList, out scores) &&
            scores.DataList.Count == rows.Count ? scores.DataList : null;
        loadedDanmakuKey = sourceStatus == 1 && rows != null ? incomingKey : "";
        cachedText = new string[rows == null ? 0 : rows.Count];
        ResetTimeline();
        RefreshControls();
    }

    public void ResetTimeline()
    {
        previous = -1f;
        rebuildingWindow = false;
        ClearLabels();
    }

    private void ClearLabels()
    {
        if (!initialized) return;
        while (activeCount > 0) Retire(activeIndices[activeCount - 1]);
        ResetTrackTails();
        for (int g = 0; g < TotalGroups; g++)
        {
            groupOffsets[g] = 0f;
            groupActiveCounts[g] = 0;
            groupOpenBuckets[g] = -1;
        }
        for (int b = 0; b < bucketCount; b++)
        {
            bucketGroups[b] = -1;
            bucketChars[b] = 0;
            bucketItemCounts[b] = 0;
            bucketSealed[b] = false;
            bucketFirstBorn[b] = 0f;
            if (bucketRects[b] != null)
            {
                bucketRects[b].anchoredPosition3D = Vector3.zero;
                if (bucketRects[b].gameObject.activeSelf) bucketRects[b].gameObject.SetActive(false);
            }
            if (mirrorBucketRects[b] != null)
            {
                mirrorBucketRects[b].anchoredPosition3D = Vector3.zero;
                if (mirrorBucketRects[b].gameObject.activeSelf) mirrorBucketRects[b].gameObject.SetActive(false);
            }
        }
    }

    private void Retire(int index)
    {
        int kind = kinds[index];
        if (kind == 0) return;
        kinds[index] = 0;

        int slot = tracks[index];
        int lane = itemLanes[index];
        if (kind == 1)
        {
            if (slot >= 0 && slot < MaxTrackedSlots && tailRolling[slot] == index) tailRolling[slot] = -1;
            if (lane >= 0 && lane < MaxLanes && laneLatestRolling[lane] == index) laneLatestRolling[lane] = -1;
        }
        else if (kind == 6)
        {
            if (slot >= 0 && slot < MaxTrackedSlots && tailReverse[slot] == index) tailReverse[slot] = -1;
            if (lane >= 0 && lane < MaxLanes && laneLatestReverse[lane] == index) laneLatestReverse[lane] = -1;
        }
        else if (kind == 5)
        {
            if (slot >= 0 && slot < MaxTrackedSlots && tailTop[slot] == index) tailTop[slot] = -1;
            if (lane >= 0 && lane < MaxLanes && laneLatestTop[lane] == index) laneLatestTop[lane] = -1;
        }
        else if (kind == 4)
        {
            if (slot >= 0 && slot < MaxTrackedSlots && tailBottom[slot] == index) tailBottom[slot] = -1;
            if (lane >= 0 && lane < MaxLanes && laneLatestBottom[lane] == index) laneLatestBottom[lane] = -1;
        }

        int group = itemGroups[index];
        int bucket = itemBuckets[index];
        if (bucket >= 0 && bucket < bucketCount)
        {
            bucketChars[bucket] = Mathf.Max(0, bucketChars[bucket] - itemChars[index]);
            int remainingInBucket = Mathf.Max(0, bucketItemCounts[bucket] - 1);
            bucketItemCounts[bucket] = remainingInBucket;
            if (remainingInBucket == 0)
            {
                if (group >= 0 && group < TotalGroups && groupOpenBuckets[group] == bucket)
                    groupOpenBuckets[group] = -1;
                bucketGroups[bucket] = -1;
                bucketChars[bucket] = 0;
                bucketSealed[bucket] = false;
                if (bucketRects[bucket] != null)
                {
                    bucketRects[bucket].anchoredPosition3D = Vector3.zero;
                    bucketRects[bucket].gameObject.SetActive(false);
                }
                if (mirrorBucketRects[bucket] != null)
                {
                    mirrorBucketRects[bucket].anchoredPosition3D = Vector3.zero;
                    mirrorBucketRects[bucket].gameObject.SetActive(false);
                }
            }
        }

        if (group >= 0 && group < TotalGroups)
        {
            groupActiveCounts[group] = Mathf.Max(0, groupActiveCounts[group] - 1);
            if (groupActiveCounts[group] == 0)
            {
                groupOffsets[group] = 0f;
                groupOpenBuckets[group] = -1;
            }
        }

        int pos = activeMap[index];
        if (pos >= 0 && pos < activeCount)
        {
            int lastIndex = activeIndices[--activeCount];
            if (pos < activeCount)
            {
                activeIndices[pos] = lastIndex;
                activeMap[lastIndex] = pos;
            }
            activeMap[index] = -1;
        }

        poolLabels[index].gameObject.SetActive(false);
        if (mirrorLabels[index] != null && mirrorLabels[index].gameObject.activeSelf)
            mirrorLabels[index].gameObject.SetActive(false);
        freeStack[freeCount++] = index;
    }

    public void RenderAtTime(float now)
    {
        Initialize();
        RefreshScreenViewSpatialLayer();
        if (!enabledByPlayer || rows == null || !initialized || now < 0f) return;
        frameInstantiations = 0;
        frameSpawns = 0;

        if (previous < 0f || now < previous - .03f || now > previous + .8f)
        {
            ClearLabels();
            float window = Mathf.Max(FixedSeconds, MaxTravelSeconds / speedFactors[speedIndex]);
            float windowStart = Mathf.Max(0f, now - window);
            cursor = LowerBound(windowStart);
            previous = now;
            rebuildingWindow = true;
        }
        else
        {
            if (now < previous) return;
            // Single Advance per frame instead of advancing per comment timestamp.
            Advance(now);
        }

        while (cursor < rows.Count)
        {
            DataToken token;
            if (!rows.TryGetValue(cursor, TokenType.DataList, out token) || token.DataList.Count != 5)
            {
                cursor++;
                continue;
            }
            DataList row = token.DataList;
            float at = Number(row, 0) / 1000f;
            if (at > now)
            {
                rebuildingWindow = false;
                break;
            }
            if (!Spawn(row, at, cursor, now))
            {
                break;
            }
            cursor++;
        }
        if (cursor >= rows.Count) rebuildingWindow = false;
    }

    private int LowerBound(float time)
    {
        int low = 0, high = rows.Count;
        while (low < high)
        {
            int middle = (low + high) / 2;
            DataToken row;
            float at = rows.TryGetValue(middle, TokenType.DataList, out row) ? Number(row.DataList, 0) / 1000f : -1f;
            if (at < time) low = middle + 1;
            else high = middle;
        }
        return low;
    }

    private float Number(DataList row, int index)
    {
        DataToken value;
        return row.TryGetValue(index, out value) && value.IsNumber ? (float)value.Number : 0f;
    }

    private float BaseSpeed(float width)
    {
        float band = MaxTravelSeconds - MinTravelSeconds;
        float travel = MinTravelSeconds + band / (1f + (band * 10f - 1f) * Mathf.Exp(.04f - .2f * width / Width));
        return (Width + width) / travel;
    }

    private int ResolveMotionGroup(int kind, float rawBaseSpeed)
    {
        if (kind == 1)
            return Mathf.Clamp(Mathf.RoundToInt((rawBaseSpeed - MinGroupSpeed) / GroupSpeedStep), 0, ForwardGroupCount - 1);
        if (kind == 6) return ReverseGroup;
        return FixedGroup;
    }

    private float CurrentScreenX(int index)
    {
        int kind = kinds[index];
        int group = itemGroups[index];
        if (kind == 1) return localXs[index] - groupOffsets[group];
        if (kind == 6) return localXs[index] + groupOffsets[group];
        return localXs[index];
    }

    private void Advance(float time)
    {
        float dt = Mathf.Max(0f, time - previous);
        float elapsedAtSpeed = dt * speedFactors[speedIndex];
        previous = Mathf.Max(previous, time);

        if (elapsedAtSpeed > 0f)
        {
            for (int g = 0; g < ReverseGroup; g++)
                if (groupActiveCounts[g] > 0) groupOffsets[g] += elapsedAtSpeed * groupSpeeds[g];
            if (groupActiveCounts[ReverseGroup] > 0)
                groupOffsets[ReverseGroup] += elapsedAtSpeed * groupSpeeds[ReverseGroup];

            for (int b = 0; b < bucketCount; b++)
            {
                if (bucketItemCounts[b] <= 0) continue;
                int g = bucketGroups[b];
                if (g < 0 || g == FixedGroup) continue;
                float x = g < ForwardGroupCount ? -groupOffsets[g] : groupOffsets[g];
                bucketRects[b].anchoredPosition = new Vector2(x, 0f);
                if (screenViewSpatialActive && mirrorBucketRects[b] != null)
                    mirrorBucketRects[b].anchoredPosition = new Vector2(x, 0f);
            }
        }

        int idx = 0;
        while (idx < activeCount)
        {
            int i = activeIndices[idx];
            int kind = kinds[i];
            int group = itemGroups[i];
            bool expired = (kind == 1 || kind == 6)
                ? groupOffsets[group] >= retireThresholds[i]
                : time - born[i] >= FixedSeconds;
            if (expired)
            {
                Retire(i);
                continue;
            }
            if (spatialActive && (kind == 1 || kind == 6)) UpdateSpatialAlpha(i);
            idx++;
        }
    }

    private int TypeBits(int kind)
    {
        if (kind == 4) return BottomMask;
        if (kind == 5) return TopMask;
        return kind == 1 || kind == 6 ? RollingMask : 0;
    }

    private float DensityScoreThreshold()
    {
        int effective = EffectiveDensity();
        if (effective == NormalDensity) return 3f;
        if (effective == MoreDensity) return 2f;
        return 0f;
    }

    // Fast O(lanes) pre-check before touching UI.Text or TextGenerator.preferredWidth.
    private bool AnyTrackPossiblyAvailable(int kind, float lagSeconds, int count, bool overlap)
    {
        if (overlap) return true;
        if (kind == 5)
        {
            for (int s = 0; s < count; s++) if (tailTop[s] < 0) return true;
            return false;
        }
        if (kind == 4)
        {
            for (int s = 0; s < count; s++) if (tailBottom[s] < 0) return true;
            return false;
        }
        float minLagDist = lagSeconds * speedFactors[speedIndex] * MinGroupSpeed;
        if (kind == 1)
        {
            float maxStartScreenX = Width - minLagDist;
            for (int s = 0; s < count; s++)
            {
                int t = tailRolling[s];
                if (t < 0 || CurrentScreenX(t) + widths[t] <= maxStartScreenX - 30f) return true;
            }
            return false;
        }
        if (kind == 6)
        {
            float minRight = minLagDist;
            for (int s = 0; s < count; s++)
            {
                int t = tailReverse[s];
                if (t < 0 || CurrentScreenX(t) >= minRight + 30f) return true;
            }
            return false;
        }
        return false;
    }

    private bool Spawn(DataList row, float at, int rowIndex, float now)
    {
        int kind = (int)Number(row, 1);
        int color = (int)Number(row, 3);
        int bits = TypeBits(kind);
        if (bits == 0 || (typeMask & bits) == 0 || ((typeMask & ColorMask) == 0 && color != 0xffffff)) return true;

        float threshold = DensityScoreThreshold();
        DataToken score;
        if (threshold > 0f && weights != null && weights.TryGetValue(rowIndex, out score) && score.IsNumber &&
            Mathf.Abs((float)score.Number) < threshold) return true;

        float lagSeconds = Mathf.Max(0f, now - at);
        if ((kind == 4 || kind == 5) && lagSeconds >= FixedSeconds) return true;

        float track = TrackHeight();
        int count = TrackCount(track);
        bool overlap = EffectiveDensity() == OverlapDensity;
        if (!AnyTrackPossiblyAvailable(kind, lagSeconds, count, overlap)) return true;

        string message = cachedText[rowIndex];
        if (message == null)
        {
            DataToken text;
            message = row.TryGetValue(4, TokenType.String, out text) ? text.String : "";
            cachedText[rowIndex] = message;
        }
        int charLen = message.Length;
        if (charLen == 0 || charLen > 120) return true;
        if (frameSpawns >= MaxSpawnsPerFrame) return false;

        int free = AcquireSlot();
        if (free < 0) return false;

        Text label = poolLabels[free];
        float baseSize = Mathf.Clamp(Number(row, 2) * 1.75f, 24f, 58f);
        label.fontSize = Mathf.Min(Mathf.RoundToInt(baseSize * sizePercent / 100f), Mathf.FloorToInt(track - 4f));
        label.text = message;
        float width = Mathf.Max(Mathf.Ceil(label.preferredWidth) + 12f, 16f);

        int group = ResolveMotionGroup(kind, BaseSpeed(width));
        float baseSpeed = groupSpeeds[group];
        float lagDistance = lagSeconds * speedFactors[speedIndex] * baseSpeed;
        float startScreenX = kind == 1 ? Width - lagDistance :
            kind == 6 ? -width + lagDistance : (Width - width) * .5f;
        if ((kind == 1 && startScreenX + width <= 0f) || (kind == 6 && startScreenX >= Width))
        {
            freeStack[freeCount++] = free;
            return true;
        }

        int slot = FindTrack(kind, baseSpeed, startScreenX, width, count, overlap);
        if (slot < 0)
        {
            freeStack[freeCount++] = free;
            return true;
        }

        int lane = slot % count;
        int bucket = AcquireBucket(group, charLen, now);
        RectTransform bucketRect = bucketRects[bucket];
        RectTransform rect = rects[free];
        if (itemBuckets[free] != bucket || rect.parent != bucketRect)
        {
            rect.SetParent(bucketRect, false);
            rect.gameObject.layer = bucketRect.gameObject.layer;
        }

        float localX = kind == 1 ? startScreenX + groupOffsets[group] :
            kind == 6 ? startScreenX - groupOffsets[group] : startScreenX;
        float retireAt = kind == 1 ? localX + width :
            kind == 6 ? Width - localX : 0f;
        float y = TrackY(kind, lane, track);

        label.color = new Color32((byte)((color >> 16) & 255), (byte)((color >> 8) & 255),
            (byte)(color & 255), (byte)Mathf.RoundToInt(255f * opacityPercent / 100f));

        kinds[free] = kind;
        tracks[free] = slot;
        itemLanes[free] = lane;
        itemGroups[free] = group;
        itemBuckets[free] = bucket;
        itemChars[free] = charLen;
        localXs[free] = localX;
        retireThresholds[free] = retireAt;
        widths[free] = width;
        born[free] = at;
        baseSpeeds[free] = baseSpeed;
        spatialEdgeFaded[free] = false;

        if (kind == 1)
        {
            if (slot < MaxTrackedSlots) tailRolling[slot] = free;
            laneLatestRolling[lane] = free;
        }
        else if (kind == 6)
        {
            if (slot < MaxTrackedSlots) tailReverse[slot] = free;
            laneLatestReverse[lane] = free;
        }
        else if (kind == 5)
        {
            if (slot < MaxTrackedSlots) tailTop[slot] = free;
            laneLatestTop[lane] = free;
        }
        else if (kind == 4)
        {
            if (slot < MaxTrackedSlots) tailBottom[slot] = free;
            laneLatestBottom[lane] = free;
        }

        bucketChars[bucket] += charLen;
        bucketItemCounts[bucket]++;
        groupActiveCounts[group]++;

        activeMap[free] = activeCount;
        activeIndices[activeCount++] = free;

        rect.sizeDelta = new Vector2(width, track);
        rect.anchoredPosition3D = new Vector3(localX, y, 0f);
        if (spatialActive)
        {
            spatialDepth[free] = DepthFraction(rowIndex);
            UpdateSpatialZ(free);
            UpdateSpatialAlpha(free);
        }
        label.gameObject.SetActive(true);
        if (screenViewSpatialActive) ShowScreenViewLabel(free);
        frameSpawns++;
        return true;
    }

    private float DepthFraction(int rowIndex)
    {
        // Hash the catalogue slot and row so a seek rebuild assigns the same depth.
        int seed = (((rowIndex + 1) * 7919) ^ ((sourceSlot % 65521) * 3571)) & 65535;
        int mixed = (seed * 24137 + 127) & 65535;
        return (mixed ^ (mixed >> 7)) / 65535f;
    }

    private void UpdateSpatialScale()
    {
        if (spatialViewport == null) return;
        float metresPerUnit = spatialViewport.TransformVector(Vector3.forward).magnitude;
        spatialMaxZ = -(spatialDepthCm * .01f) / Mathf.Max(.00001f, metresPerUnit);
        if (screenViewSpatialActive) UpdateScreenViewSpatialScale();
    }

    private void UpdateScreenViewSpatialScale()
    {
        float metresPerUnit = screenViewSpatialViewport.TransformVector(Vector3.forward).magnitude;
        float depthMetres = ScreenViewMaxDepthMetres * spatialDepthCm / MaxDepthCm;
        screenViewMaxZ = -depthMetres / Mathf.Max(.00001f, metresPerUnit);
    }

    private void RefreshScreenViewSpatialLayer()
    {
        bool show = spatialActive && initialized && screenViewSpatialViewport != null &&
            screenViewSpatialViewport.parent.gameObject.activeInHierarchy;
        if (show == screenViewSpatialActive) return;
        screenViewSpatialActive = show;
        if (!show)
        {
            screenViewSpatialViewport.gameObject.SetActive(false);
            return;
        }
        UpdateScreenViewSpatialScale();
        for (int b = 0; b < bucketCount; b++)
        {
            if (bucketItemCounts[b] <= 0) continue;
            EnsureMirrorBucket(b);
            if (mirrorBucketRects[b] != null)
            {
                Vector2 pos = GroupContainerPosition(bucketGroups[b]);
                mirrorBucketRects[b].anchoredPosition3D = new Vector3(pos.x, 0f, 0f);
                mirrorBucketRects[b].gameObject.SetActive(true);
            }
        }
        for (int i = 0; i < poolCount; i++)
        {
            if (kinds[i] != 0) ShowScreenViewLabel(i);
            else if (mirrorLabels[i] != null && mirrorLabels[i].gameObject.activeSelf)
                mirrorLabels[i].gameObject.SetActive(false);
        }
        screenViewSpatialViewport.gameObject.SetActive(true);
    }

    private void ShowScreenViewLabel(int index)
    {
        EnsureMirrorLabel(index);
        Text copy = mirrorLabels[index];
        if (copy == null) return;
        int bucket = itemBuckets[index];
        EnsureMirrorBucket(bucket);
        RectTransform mirrorBucket = mirrorBucketRects[bucket];
        RectTransform rect = mirrorRects[index];
        if (mirrorBucket != null)
        {
            if (!mirrorBucket.gameObject.activeSelf) mirrorBucket.gameObject.SetActive(true);
            if (rect.parent != mirrorBucket)
            {
                rect.SetParent(mirrorBucket, false);
                rect.gameObject.layer = mirrorBucket.gameObject.layer;
            }
        }
        Text source = poolLabels[index];
        copy.text = source.text;
        copy.fontSize = source.fontSize;
        copy.color = source.color;
        rect.sizeDelta = rects[index].sizeDelta;
        Vector3 srcPos = rects[index].anchoredPosition3D;
        rect.anchoredPosition3D = new Vector3(srcPos.x, srcPos.y, screenViewMaxZ * spatialDepth[index]);
        copy.gameObject.SetActive(true);
    }

    private void UpdateScreenViewSpatialZ(int index)
    {
        RectTransform rect = mirrorRects[index];
        if (rect == null) return;
        Vector3 position = rect.anchoredPosition3D;
        position.z = screenViewMaxZ * spatialDepth[index];
        rect.anchoredPosition3D = position;
    }

    private void UpdateSpatialZ(int index)
    {
        Vector3 position = rects[index].anchoredPosition3D;
        position.z = spatialMaxZ * spatialDepth[index];
        rects[index].anchoredPosition3D = position;
        if (screenViewSpatialActive) UpdateScreenViewSpatialZ(index);
    }

    private void UpdateSpatialAlpha(int index)
    {
        int kind = kinds[index];
        float baseAlpha = opacityPercent / 100f;
        float alpha = baseAlpha;
        if (kind == 1 || kind == 6)
        {
            float screenX = CurrentScreenX(index);
            float margin = Mathf.Min(screenX + widths[index], Width - screenX);
            if (margin >= SpatialFadeWidth)
            {
                if (!spatialEdgeFaded[index]) return;
                spatialEdgeFaded[index] = false;
            }
            else
            {
                spatialEdgeFaded[index] = true;
                alpha *= Mathf.Clamp01(margin / SpatialFadeWidth);
            }
        }
        Color color = poolLabels[index].color;
        if (Mathf.Abs(color.a - alpha) < .0039f) return;
        color.a = alpha;
        poolLabels[index].color = color;
        if (screenViewSpatialActive && mirrorLabels[index] != null) mirrorLabels[index].color = color;
    }

    private void ApplySpatialLayer()
    {
        bool active = spatialEnabled && spatialViewport != null;
        if (active == spatialActive || viewport == null) return;
        Initialize();
        if (!initialized) return;
        ResetTimeline();
        spatialActive = active;
        if (active) UpdateSpatialScale();
        RectTransform destination = ActiveDestination();
        int targetLayer = destination.gameObject.layer;
        for (int b = 0; b < bucketCount; b++)
        {
            RectTransform bucket = bucketRects[b];
            if (bucket == null) continue;
            bucket.SetParent(destination, false);
            bucket.gameObject.layer = targetLayer;
            bucket.sizeDelta = destination.sizeDelta;
            bucket.anchoredPosition3D = Vector3.zero;
            int childCount = bucket.childCount;
            for (int c = 0; c < childCount; c++)
            {
                RectTransform child = (RectTransform)bucket.GetChild(c);
                child.gameObject.layer = targetLayer;
                Vector3 pos = child.anchoredPosition3D;
                pos.z = 0f;
                child.anchoredPosition3D = pos;
            }
        }
        RefreshScreenViewSpatialLayer();
    }

    public void ToggleSpatial()
    {
        if (spatialViewport == null) return;
        spatialEnabled = !spatialEnabled;
        ApplySpatialLayer();
        SpatialChanged();
    }

    public void SpatialDepthChanged()
    {
        if (!spatialActive || depthSlider == null) return;
        int cm = Mathf.Clamp(Mathf.RoundToInt(depthSlider.value), MinDepthCm, MaxDepthCm);
        if (cm == spatialDepthCm) return;
        spatialDepthCm = cm;
        UpdateSpatialScale();
        for (int idx = 0; idx < activeCount; idx++)
            UpdateSpatialZ(activeIndices[idx]);
        SpatialChanged();
    }

    private void SpatialChanged()
    {
        spatialDirty = true;
        RefreshSpatialControls();
        if (!preferencesReady) return;
        pendingSave = true;
        saveAt = Time.unscaledTime + .4f;
    }

    private void RefreshSpatialControls()
    {
        if (spatialButton != null) spatialButton.color = spatialActive ? selectedColor : idleColor;
        if (spatialButtonLabel != null) spatialButtonLabel.text = spatialActive ? "开启" : "关闭";
        if (depthSlider != null)
        {
            depthSlider.SetValueWithoutNotify(spatialDepthCm);
            depthSlider.interactable = spatialActive;
        }
        if (depthLabel != null) depthLabel.text = spatialDepthCm + " cm";
    }

    private float RangeHeight() { return (Height - TopInset) * rangeFractions[range]; }
    private float TrackHeight() { return Mathf.Min(RangeHeight(), LaneHeight * sizePercent / 100f); }
    private int TrackCount(float track) { return Mathf.Clamp(Mathf.FloorToInt(RangeHeight() / track), 1, MaxLanes); }
    private int EffectiveDensity() { return range == FullRange ? density : NormalDensity; }
    private float TrackY(int kind, int lane, float height)
    {
        return kind == 4 ? -(Height - TopInset) + (lane + 1) * height : -lane * height;
    }

    // O(count) track search using only each track's tail item instead of scanning all active comments.
    private int FindTrack(int kind, float incomingSpeed, float startScreenX, float incomingWidth, int count, bool overlap)
    {
        int layers = overlap ? BaseOverlapLayers : 1;
        int limit = count * layers;

        if (kind == 1)
        {
            for (int slot = 0; slot < limit; slot++)
            {
                int t = tailRolling[slot];
                if (t < 0) return slot;
                float rightEdge = CurrentScreenX(t) + widths[t];
                if (rightEdge > startScreenX) continue;
                float gap = startScreenX - rightEdge;
                float remaining = Mathf.Max(0f, rightEdge);
                float currentSpeed = baseSpeeds[t];
                float closing = Mathf.Max(0f, incomingSpeed - currentSpeed) * remaining / currentSpeed;
                if (gap - closing >= 30f) return slot;
            }
        }
        else if (kind == 6)
        {
            float incomingRight = startScreenX + incomingWidth;
            for (int slot = 0; slot < limit; slot++)
            {
                int t = tailReverse[slot];
                if (t < 0) return slot;
                float screenX = CurrentScreenX(t);
                if (screenX < incomingRight) continue;
                float gap = screenX - incomingRight;
                float remaining = Mathf.Max(0f, Width - screenX);
                float currentSpeed = baseSpeeds[t];
                float closing = Mathf.Max(0f, incomingSpeed - currentSpeed) * remaining / currentSpeed;
                if (gap - closing >= 30f) return slot;
            }
        }
        else if (kind == 5)
        {
            for (int slot = 0; slot < limit; slot++)
                if (tailTop[slot] < 0) return slot;
        }
        else if (kind == 4)
        {
            for (int slot = 0; slot < limit; slot++)
                if (tailBottom[slot] < 0) return slot;
        }

        if (!overlap) return -1;

        // Frame-rate guardrail: hold back 4th+ layer overdraw spikes when frame time is already heavy.
        if (!rebuildingWindow && (Time.unscaledDeltaTime > OverlapFrameTimeLimit || activeCount >= OverlapSoftActiveCap))
            return -1;

        int startLane = overflowRoundRobin % count;
        overflowRoundRobin = (startLane + 1) % count;
        int bestLane = startLane;
        float bestMetric = LaneTailMetric(kind, startLane);
        for (int step = 1; step < count; step++)
        {
            int candidate = (startLane + step) % count;
            float m = LaneTailMetric(kind, candidate);
            bool better = kind == 6 ? m > bestMetric : m < bestMetric;
            if (better)
            {
                bestMetric = m;
                bestLane = candidate;
            }
        }
        return limit + bestLane;
    }

    private float LaneTailMetric(int kind, int lane)
    {
        if (kind == 1)
        {
            int t = laneLatestRolling[lane];
            return t < 0 ? -99999f : CurrentScreenX(t) + widths[t];
        }
        if (kind == 6)
        {
            int t = laneLatestReverse[lane];
            return t < 0 ? 99999f : CurrentScreenX(t);
        }
        int tf = kind == 5 ? laneLatestTop[lane] : laneLatestBottom[lane];
        return tf < 0 ? -99999f : born[tf];
    }

    private void ApplyLayout()
    {
        if (viewport == null) return;
        viewport.anchoredPosition = new Vector2(0f, -TopInset);
        viewport.sizeDelta = new Vector2(Width, Height - TopInset);
    }

    public void TogglePanel()
    {
        TogglePanelAt(null);
    }

    public void TogglePanelAt(RectTransform mount)
    {
        if (panel == null) return;
        var rect = (RectTransform)panel.transform;
        if (settingsHome == null)
        {
            settingsHome = rect.parent;
            settingsHomePosition = rect.anchoredPosition3D;
        }
        Transform parent = mount == null ? settingsHome : (Transform)mount;
        if (panel.activeSelf && rect.parent == parent)
        {
            ClosePanel();
            return;
        }
        rect.SetParent(parent, false);
        rect.anchoredPosition3D = mount == null ? settingsHomePosition : new Vector3(settingsHomePosition.x, 0f, -1f);
        panel.SetActive(true);
    }

    public void ClosePanelAt(RectTransform mount)
    {
        if (panel != null && panel.transform.parent == mount) ClosePanel();
    }

    public void ClosePanel()
    {
        if (panel == null) return;
        panel.SetActive(false);
        if (settingsHome == null || panel.transform.parent == settingsHome) return;
        var rect = (RectTransform)panel.transform;
        rect.SetParent(settingsHome, false);
        rect.anchoredPosition3D = settingsHomePosition;
    }

    public void ToggleEnabled()
    {
        enabledByPlayer = !enabledByPlayer;
        ResetTimeline();
        Changed();
    }

    public void RangeChanged()
    {
        int value = Mathf.RoundToInt(rangeSlider.value);
        if (range == value) return;
        range = value;
        ResetTimeline();
        Changed();
    }

    public void SelectNormalDensity() { SetDensity(NormalDensity); }
    public void SelectMoreDensity() { SetDensity(MoreDensity); }
    public void SelectOverlapDensity() { SetDensity(OverlapDensity); }
    private void SetDensity(int value)
    {
        if (range != FullRange || density == value) return;
        density = value;
        ResetTimeline();
        Changed();
    }

    public void ToggleRolling() { ToggleType(RollingMask); }
    public void ToggleTop() { ToggleType(TopMask); }
    public void ToggleBottom() { ToggleType(BottomMask); }
    public void ToggleColor() { ToggleType(ColorMask); }
    private void ToggleType(int bits)
    {
        bool show = (typeMask & bits) == 0;
        typeMask = show ? typeMask | bits : typeMask & ~bits;
        if (show)
        {
            ResetTimeline();
        }
        else if (initialized)
        {
            int idx = 0;
            while (idx < activeCount)
            {
                int i = activeIndices[idx];
                Color32 color = poolLabels[i].color;
                if (TypeBits(kinds[i]) == bits ||
                    (bits == ColorMask && (color.r != 255 || color.g != 255 || color.b != 255)))
                {
                    Retire(i);
                    continue;
                }
                idx++;
            }
        }
        Changed();
    }

    public void SpeedChanged()
    {
        int value = Mathf.RoundToInt(speedSlider.value);
        if (speedIndex == value) return;
        speedIndex = value;
        Changed();
    }

    public void OpacityChanged() { SetOpacity(Mathf.RoundToInt(opacitySlider.value)); }
    private void SetOpacity(int value)
    {
        if (opacityPercent == value) return;
        opacityPercent = value;
        if (initialized)
        {
            float alpha = value / 100f;
            for (int idx = 0; idx < activeCount; idx++)
            {
                int i = activeIndices[idx];
                if (spatialActive)
                {
                    spatialEdgeFaded[i] = true;
                    UpdateSpatialAlpha(i);
                    continue;
                }
                Color color = poolLabels[i].color;
                color.a = alpha;
                poolLabels[i].color = color;
                if (screenViewSpatialActive && mirrorLabels[i] != null) mirrorLabels[i].color = color;
            }
        }
        Changed();
    }

    public void SizeChanged() { SetSize(Mathf.RoundToInt(sizeSlider.value)); }
    private void SetSize(int value)
    {
        if (sizePercent == value) return;
        sizePercent = value;
        ResetTimeline();
        Changed();
    }

    public void ResetSettings()
    {
        enabledByPlayer = true;
        range = DefaultRange;
        density = NormalDensity;
        typeMask = DefaultTypes;
        speedIndex = 2;
        opacityPercent = 80;
        sizePercent = 100;
        spatialEnabled = false;
        spatialDepthCm = DefaultDepthCm;
        spatialDirty = true;
        ApplySpatialLayer();
        ResetTimeline();
        Changed();
    }

    public void Retry()
    {
        if (pendingDownload) return;
        loadedDanmakuKey = "";
        requestNeeded = true;
        nextSourcePoll = 0f;
        PollSource();
    }

    public void RetryFailed()
    {
        sourceStatus = 2;
        RefreshControls();
    }

    private void Changed()
    {
        RefreshControls();
        if (!preferencesReady) { changedBeforeRestore = true; return; }
        pendingSave = true;
        saveAt = Time.unscaledTime + .4f;
    }

    public override void OnPlayerRestored(VRCPlayerApi restored)
    {
        if (restored == null || !restored.isLocal || preferencesReady) return;
        preferencesReady = true;
        if (!spatialDirty)
        {
            int spatial;
            if (PlayerData.TryGetInt(restored, SpatialPreferenceKey, out spatial))
            {
                spatialEnabled = (spatial & 1) != 0;
                spatialDepthCm = Mathf.Clamp(spatial >> 1, MinDepthCm, MaxDepthCm);
            }
            else if (PlayerData.TryGetInt(restored, PreviousSpatialPreferenceKey, out spatial))
            {
                spatialEnabled = (spatial & 1) != 0;
            }
            ApplySpatialLayer();
        }
        RefreshSpatialControls();
        if (changedBeforeRestore) { SavePreference(); return; }
        if (spatialDirty)
        {
            pendingSave = true;
            saveAt = Time.unscaledTime + .4f;
        }
        int packed;
        if (!PlayerData.TryGetInt(restored, PreferenceKey, out packed)) return;
        enabledByPlayer = (packed & 1) != 0;
        range = Mathf.Clamp((packed >> 1) & 7, 0, FullRange);
        typeMask = (packed >> 4) & DefaultTypes;
        speedIndex = Mathf.Clamp((packed >> 8) & 7, 0, 4);
        int storedDensity = (packed >> 11) & 15;
        density = storedDensity <= OverlapDensity ? storedDensity : NormalDensity;
        opacityPercent = Mathf.Clamp((packed >> 15) & 127, 10, 100);
        sizePercent = Mathf.Clamp((packed >> 22) & 255, 50, 170);
        ApplyLayout();
        ResetTimeline();
        RefreshControls();
    }

    private void SavePreference()
    {
        pendingSave = false;
        PlayerData.SetInt(PreferenceKey, (enabledByPlayer ? 1 : 0) | (range << 1) | (typeMask << 4) |
            (speedIndex << 8) | (density << 11) | (opacityPercent << 15) | (sizePercent << 22));
        if (!spatialDirty) return;
        spatialDirty = false;
        PlayerData.SetInt(SpatialPreferenceKey, (spatialDepthCm << 1) | (spatialEnabled ? 1 : 0));
    }

    private void RefreshDensityControls()
    {
        if (densityRow == null) return;
        bool show = range == FullRange;
        if (densityRow.gameObject.activeSelf != show)
        {
            float extra = show ? densityRow.sizeDelta.y : 0f;
            var settingsRect = (RectTransform)panel.transform;
            Vector2 size = settingsRect.sizeDelta;
            size.y = compactPanelHeight + extra;
            settingsRect.sizeDelta = size;
            lowerSettings.anchoredPosition = new Vector2(0f, -extra);
            panelCollider.center = new Vector3(-size.x / 2f, size.y / 2f, 0f);
            panelCollider.size = new Vector3(size.x, size.y, 1f);
            densityRow.gameObject.SetActive(show);
        }
        if (show)
            for (int i = 0; i < densityButtons.Length; i++)
                densityButtons[i].color = density == i ? selectedColor : idleColor;
    }

    private void RefreshControls()
    {
        RefreshSpatialControls();
        if (entry == null) return;
        entry.color = master.color = enabledByPlayer ? selectedColor : idleColor;
        masterLabel.text = enabledByPlayer ? "开启" : "关闭";
        RefreshDensityControls();
        if (rollingButton != null) rollingButton.color = (typeMask & RollingMask) != 0 ? selectedColor : idleColor;
        if (topButton != null) topButton.color = (typeMask & TopMask) != 0 ? selectedColor : idleColor;
        if (bottomButton != null) bottomButton.color = (typeMask & BottomMask) != 0 ? selectedColor : idleColor;
        if (colorButton != null) colorButton.color = (typeMask & ColorMask) != 0 ? selectedColor : idleColor;
        if (rangeSlider != null)
        {
            rangeSlider.SetValueWithoutNotify(range);
            rangeLabel.text = Mathf.RoundToInt(rangeFractions[range] * 100f) + "%";
        }
        if (speedSlider != null)
        {
            speedSlider.SetValueWithoutNotify(speedIndex);
            speedLabel.text = speedNames[speedIndex];
        }
        if (opacitySlider != null)
        {
            opacitySlider.SetValueWithoutNotify(opacityPercent);
            opacityLabel.text = opacityPercent + "%";
        }
        if (sizeSlider != null)
        {
            sizeSlider.SetValueWithoutNotify(sizePercent);
            sizeLabel.text = sizePercent + "%";
        }
        statusLabel.text = sourceStatus == 2 ? "弹幕加载失败" : sourceStatus == 3 ? "加载弹幕…" : sourceStatus == 0 ? "当前视频暂无弹幕" : "";
        retry.SetActive(sourceStatus == 2);
    }

    private string observedSource = "", requestSource = "";
    private int sourceGeneration, requestGeneration, sourceSlot, requestSlot;
    private int subtitleRetries;
    private float subtitleRetryAt;
    private bool pendingDownload, requestNeeded;
    private float nextSourcePoll;
    private VRCUrl expectedUrl;
    private void PollSource()
    {
        if (Time.realtimeSinceStartup < nextSourcePoll) return;
        nextSourcePoll = Time.realtimeSinceStartup + .5f;
        string url = controller.Track.GetUrl();
        if (url != observedSource)
        {
            observedSource = url;
            sourceGeneration++;
            subtitleRetries = 0; subtitleRetryAt = 0f;
            ClearSource();
            sourceSlot = ResolveSlot(url);
            requestNeeded = sourceSlot > 0;
        }
        if (!requestNeeded || pendingDownload || sourceSlot <= 0 || catalog == null || Time.realtimeSinceStartup < subtitleRetryAt) return;
        requestNeeded = false;
        expectedUrl = catalog.Metadata(sourceSlot);
        if (VRCUrl.IsNullOrEmpty(expectedUrl)) return;
        requestSource = observedSource; requestGeneration = sourceGeneration; requestSlot = sourceSlot;
        pendingDownload = true;
        if (sourceStatus != 1) { sourceStatus = 3; RefreshControls(); }
        VRCStringDownloader.LoadUrl(expectedUrl, (IUdonEventReceiver)this);
    }
    private int ResolveSlot(string url)
    {
        if (catalog == null || string.IsNullOrEmpty(url)) return 0;
        if (!url.StartsWith(catalog.baseUrl + "/play/") && !url.StartsWith(catalog.mediaBaseUrl + "/play/") &&
            !url.StartsWith(catalog.baseUrl + "/audio/") && !url.StartsWith(catalog.mediaBaseUrl + "/audio/")) return 0;
        int slash = url.LastIndexOf('/'), dot = url.LastIndexOf('.');
        int slot;
        if (dot <= slash || !int.TryParse(url.Substring(slash + 1, dot - slash - 1), out slot)) return 0;
        return catalog.ValidSlot(slot) ? slot : 0;
    }
    public override void OnStringLoadSuccess(IVRCStringDownload result)
    {
        if (!pendingDownload || expectedUrl == null || result.Url.Get() != expectedUrl.Get()) return;
        pendingDownload = false;
        if (requestGeneration != sourceGeneration || requestSource != observedSource) return;
        DataToken root, slot;
        if (result.Result == null || result.Result.Length > MaxMetadataJsonLength ||
            !VRCJson.TryDeserializeFromJson(result.Result, out root) || root.TokenType != TokenType.DataDictionary ||
            !root.DataDictionary.TryGetValue("slot", out slot) || !slot.IsNumber || (int)slot.Number != requestSlot)
        {
            if (sourceStatus != 1) RetryFailed();
            return;
        }
        SetSource(root.DataDictionary);
        DataToken subtitleState;
        if (root.DataDictionary.TryGetValue("subtitleStatus", TokenType.String, out subtitleState) &&
            subtitleState.String == "error" && subtitleRetries < 2)
        { subtitleRetries++; subtitleRetryAt = Time.realtimeSinceStartup + 10f; requestNeeded = true; }
    }
    public override void OnStringLoadError(IVRCStringDownload result)
    {
        if (!pendingDownload || expectedUrl == null || result.Url.Get() != expectedUrl.Get()) return;
        pendingDownload = false;
        if (requestGeneration == sourceGeneration && requestSource == observedSource && sourceStatus != 1) RetryFailed();
    }
}
