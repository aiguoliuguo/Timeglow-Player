using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using VRC.SDKBase;
using VRC.SDK3.Components;
using VRC.SDK3.Data;
using VRC.Udon;
using VRC.Udon.Common;
using Yamadev.YamaStream;

[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class EmoKtvChorus : UdonSharpBehaviour
{
    public EmoKtvLanguage localization;
    private string Ui(string key) { return localization==null?key:localization.Get(key); }
    private string UiMessageFor(Component target,string text) { return localization==null?text:localization.TrackMessage(target,text); }
    private string UiContentFor(Component target,string text) { return localization==null?text:localization.Content(target,text); }

    public Controller controller;
    public UdonBehaviour legacyLink;
    public VRCPickup[] microphones;
    public EmoKtvChorusMember[] members;
    [UdonSynced, FieldChangeCallback(nameof(PlayerIds))] public int[] playerIds = new int[100];
    public int[] PlayerIds
    {
        get => playerIds;
        set
        {
            if (value != null && members != null && value.Length == members.Length) playerIds = value;
        }
    }
    public Button joinButton, increaseButton, decreaseButton, resetButton;
    public TextMeshProUGUI joinLabel, singerLabel, statusLabel, offsetLabel, modeLabel;
    public TextMeshProUGUI joinStatusLabel;
    public Image joinImage, joinIndicator;
    public Color joinColor = new Color(.22f, .82f, .75f, 1f);
    public Color joinedColor = new Color(.18f, .22f, .25f, 1f);
    public TextMeshProUGUI singerCountLabel, delayStatusLabel;
    public ScrollRect singerScroll;
    public Button singerUpButton, singerDownButton;
    public float singerLeadSeconds = .5f;
    public float wirelessExtraLeadSeconds = .12f;
    public float maxLocalDelay = 1.5f;
    public float maxNetworkDelay = .8f;
    public float expirySeconds = 10f;
    public int compensationMode;
    [System.NonSerialized] public bool buttonJoined, localHolding, localParticipating;
    [System.NonSerialized] public float manualAdvance, appliedDelay;
    [System.NonSerialized] public int activeCount, measuredCount;
    [System.NonSerialized] public float estimatedSpread;
    private VRCPlayerApi[] players = new VRCPlayerApi[100];
    private float[] effectiveDelays = new float[100];
    private string[] singerNames = new string[100];
    private int rosterCount, previousRosterCount;
    private bool rosterChanged;
    private DataDictionary assignedPlayers = new DataDictionary();
    private bool initialized, publishNeeded, registryDirty;
    private float nextTick, nextHeartbeat, nextRegistrySend, nextMasterScan;
    private float lastWritten = float.NaN;
    private bool lastActive;
    private int lastSlot = -1;

    private void Start() { SendCustomEventDelayedFrames(nameof(Initialize), 3); }

    public void Initialize()
    {
        if (initialized) return;
        // Keep the original pickup/reverb facade alive, but give the player a
        // single writer. Wait until its startup has allocated the pickup arrays.
        if (legacyLink != null && legacyLink.GetProgramVariable("_micHeld") == null)
        { SendCustomEventDelayedFrames(nameof(Initialize), 2); return; }
        if (legacyLink != null) legacyLink.SetProgramVariable("controller", null);
        BindRosterView();
        initialized = true;
        publishNeeded = true;
    }

    private void Update()
    {
        if (!initialized || Time.realtimeSinceStartup < nextTick) return;
        nextTick = Time.realtimeSinceStartup + .1f;
        var local = Networking.LocalPlayer;
        if (!Utilities.IsValid(local)) return;
        if (local.isMaster && Networking.IsNetworkSettled && Time.realtimeSinceStartup >= nextMasterScan)
        {
            nextMasterScan = Time.realtimeSinceStartup + .2f;
            MaintainRegistry();
        }
        localHolding = false;
        for (int i = 0; i < microphones.Length; i++)
            if (microphones[i] != null && microphones[i].IsHeld && Networking.IsOwner(microphones[i].gameObject)) localHolding = true;
        localParticipating = buttonJoined || localHolding;
        int mySlot = FindPlayer(local.playerId);
        if (lastActive != localParticipating || lastSlot != mySlot) publishNeeded = true;
        lastActive = localParticipating; lastSlot = mySlot;
        if (mySlot >= 0 && Networking.IsOwner(members[mySlot].gameObject)
            && (publishNeeded || (localParticipating && Time.realtimeSinceStartup >= nextHeartbeat)))
        {
            publishNeeded = false;
            nextHeartbeat = Time.realtimeSinceStartup + .7f;
            members[mySlot].PublishLocal();
        }
        RefreshCompensation();
        if (registryDirty && local.isMaster && Networking.IsOwner(gameObject) && Time.realtimeSinceStartup >= nextRegistrySend)
        {
            registryDirty = false; nextRegistrySend = Time.realtimeSinceStartup + .3f;
            RequestSerialization();
        }
    }

    public int FindPlayer(int id)
    {
        if (playerIds == null) return -1;
        for (int i = 0; i < playerIds.Length; i++) if (playerIds[i] == id) return i;
        return -1;
    }

    public int AssignedPlayerId(int slot)
    {
        return playerIds != null && slot >= 0 && slot < playerIds.Length ? playerIds[slot] : 0;
    }

    private void MaintainRegistry()
    {
        if (!Networking.IsOwner(gameObject)) { Networking.SetOwner(Networking.LocalPlayer, gameObject); return; }
        if (playerIds == null || playerIds.Length != members.Length)
        {
            playerIds = new int[members.Length];
            registryDirty = true;
        }
        // One assignment/ownership repair per tick; no burst of network writes.
        int target = -1;
        VRCPlayerApi targetPlayer = null;
        assignedPlayers.Clear();
        for (int i = 0; i < playerIds.Length; i++)
        {
            if (playerIds[i] == 0) continue;
            var p = VRCPlayerApi.GetPlayerById(playerIds[i]);
            if (!Utilities.IsValid(p)) { playerIds[i] = 0; registryDirty = true; }
            else
            {
                assignedPlayers.SetValue(playerIds[i], i);
                var owner = Networking.GetOwner(members[i].gameObject);
                if (target < 0 && (!Utilities.IsValid(owner) || owner.playerId != p.playerId)) { target = i; targetPlayer = p; }
            }
        }
        if (target >= 0) { Networking.SetOwner(targetPlayer, members[target].gameObject); return; }
        VRCPlayerApi.GetPlayers(players);
        int count = Mathf.Min(VRCPlayerApi.GetPlayerCount(), players.Length);
        for (int i = 0; i < count; i++)
        {
            var p = players[i];
            if (!Utilities.IsValid(p) || assignedPlayers.ContainsKey(p.playerId)) continue;
            target = FindPlayer(0); targetPlayer = p; break;
        }
        if (target < 0 || !Utilities.IsValid(targetPlayer)) return;
        playerIds[target] = targetPlayer.playerId;
        registryDirty = true;
        Networking.SetOwner(targetPlayer, members[target].gameObject);
    }

    public void ToggleJoin()
    {
        if (localHolding && !buttonJoined) return;
        buttonJoined = !buttonJoined;
        Debug.Log("[EmoKTV Chorus] buttonJoined=" + buttonJoined + " holding=" + localHolding);
        publishNeeded = true; nextTick = 0f;
        RefreshJoinView();
    }

    public void RefreshJoinView()
    {
        bool participating = buttonJoined || localHolding;
        if (joinButton != null) joinButton.interactable = !localHolding || buttonJoined;
        if (joinLabel != null)
        {
            joinLabel.text = UiMessageFor(joinLabel, buttonJoined ? "退出合唱" : localHolding ? "持麦中 · 已参与" : "加入合唱");
            if (joinImage != null) joinLabel.color = participating ? Color.white : new Color(.03f, .15f, .13f, 1f);
        }
        if (joinStatusLabel != null) joinStatusLabel.text = UiMessageFor(joinStatusLabel, localHolding ? "你正在合唱 · 持麦中" : buttonJoined ? "你正在合唱" : "未加入");
        if (joinImage != null) joinImage.color = participating ? joinedColor : joinColor;
        if (joinIndicator != null) joinIndicator.color = participating ? joinColor : new Color(.52f, .58f, .62f, 1f);
    }
    public void ManualOffsetIncrease() { ChangeOffset(.05f); }
    public void ManualOffsetDecrease() { ChangeOffset(-.05f); }
    public void ResetManualOffset() { manualAdvance = 0f; RequestPublish(); }
    private void ChangeOffset(float amount)
    {
        if (!localParticipating) return;
        manualAdvance = Mathf.Clamp(Mathf.Round((manualAdvance + amount) * 20f) / 20f, -maxLocalDelay, maxLocalDelay);
        RequestPublish();
    }
    public void RequestPublish() { publishNeeded = true; nextTick = 0f; }

    public float EffectiveManualAdvance()
    {
        bool wireless = legacyLink != null && (bool)legacyLink.GetProgramVariable("_wirelessHmdMode");
        float baseline = singerLeadSeconds + (wireless ? wirelessExtraLeadSeconds : 0f);
        return Mathf.Clamp(baseline + manualAdvance, -maxLocalDelay, maxLocalDelay)
            - Mathf.Clamp(baseline, -maxLocalDelay, maxLocalDelay);
    }

    public void RefreshCompensation()
    {
        int localId = Utilities.IsValid(Networking.LocalPlayer) ? Networking.LocalPlayer.playerId : -1;
        activeCount = localParticipating ? 1 : 0; measuredCount = 0;
        rosterCount = 0; rosterChanged = false;
        if (localParticipating && Utilities.IsValid(Networking.LocalPlayer)) AddSinger(Networking.LocalPlayer.displayName);
        float lowest = 0f, highest = 0f;
        for (int i = 0; i < members.Length; i++)
        {
            int assigned = AssignedPlayerId(i);
            if (assigned == 0 || assigned == localId || !members[i].IsCurrent()) continue;
            activeCount++;
            var p = VRCPlayerApi.GetPlayerById(assigned);
            if (Utilities.IsValid(p)) AddSinger(p.displayName);
            if (!members[i].HasFreshEstimate()) continue;
            float effective = members[i].smoothedDelay - members[i].receivedAdvance;
            if (measuredCount == 0) lowest = highest = effective;
            else { lowest = Mathf.Min(lowest, effective); highest = Mathf.Max(highest, effective); }
            effectiveDelays[measuredCount++] = effective;
        }
        estimatedSpread = measuredCount > 1 ? highest - lowest : 0f;
        float delay = 0f;
        if (localParticipating)
        {
            bool wireless = legacyLink != null && (bool)legacyLink.GetProgramVariable("_wirelessHmdMode");
            delay = singerLeadSeconds + (wireless ? wirelessExtraLeadSeconds : 0f) + manualAdvance;
        }
        else if (measuredCount > 0) delay = -Aggregate(effectiveDelays, measuredCount);
        appliedDelay = Mathf.Clamp(delay, -maxLocalDelay, maxLocalDelay);
        if (controller != null && (float.IsNaN(lastWritten) || Mathf.Abs(appliedDelay - lastWritten) >= .02f))
        { controller.LocalDelay = appliedDelay; lastWritten = appliedDelay; }
        RefreshJoinView();
        if (increaseButton != null) increaseButton.interactable = localParticipating;
        if (decreaseButton != null) decreaseButton.interactable = localParticipating;
        if (resetButton != null) resetButton.interactable = localParticipating || manualAdvance != 0f;
        if (offsetLabel != null) offsetLabel.text = UiMessageFor(offsetLabel, manualAdvance == 0f ? "AUTO" : (manualAdvance > 0f ? "+" : "") + Mathf.RoundToInt(manualAdvance * 1000f) + " ms");
        if (modeLabel != null) modeLabel.text = UiMessageFor(modeLabel, manualAdvance == 0f ? "自动补偿" : "个人微调");
        RefreshRosterView();
        if (delayStatusLabel != null)
        {
            string value = "播放同步 " + (appliedDelay > 0f ? "+" : "") + Mathf.RoundToInt(appliedDelay * 1000f) + " ms";
            int remoteCount = activeCount - (localParticipating ? 1 : 0);
            if (measuredCount < remoteCount) value += " · 校准 " + measuredCount + "/" + remoteCount;
            else if (measuredCount > 1) value += " · 估计差 " + Mathf.RoundToInt(estimatedSpread * 1000f) + " ms";
            if (delayStatusLabel.text != value) delayStatusLabel.text = UiMessageFor(delayStatusLabel, value);
        }
        if (statusLabel != null) statusLabel.text = UiMessageFor(statusLabel, localParticipating ? (lastSlot < 0 ? "等待分配" : localHolding ? "持麦参与" : "无麦参与") : activeCount == 0 ? "空闲" : measuredCount == 0 ? "校准中" : "观众");
    }

    public float Aggregate(float[] values, int count)
    {
        if (count <= 0) return 0f;
        if (compensationMode == 2) return values[0];
        if (compensationMode == 1)
        { float sum = 0f; for (int i = 0; i < count; i++) sum += values[i]; return sum / count; }
        System.Array.Sort((System.Array)values, 0, count);
        return count % 2 == 0 ? (values[count / 2 - 1] + values[count / 2]) * .5f : values[count / 2];
    }

    private void BindRosterView()
    {
        if (singerLabel == null) return;
        if (singerScroll == null) singerScroll = singerLabel.GetComponentInParent<ScrollRect>();
        if (singerScroll == null) return;
        Transform ui = singerScroll.transform.parent;
        if (singerCountLabel == null) singerCountLabel = ui.Find("SingerHeading").GetComponent<TextMeshProUGUI>();
        if (delayStatusLabel == null) delayStatusLabel = ui.Find("LocalNote").GetComponent<TextMeshProUGUI>();
        if (singerUpButton == null) singerUpButton = ui.Find("SingersUp").GetComponent<Button>();
        if (singerDownButton == null) singerDownButton = ui.Find("SingersDown").GetComponent<Button>();
    }

    private void AddSinger(string name)
    {
        if (rosterCount >= singerNames.Length) return;
        if (singerNames[rosterCount] != name) { singerNames[rosterCount] = name; rosterChanged = true; }
        rosterCount++;
    }

    private void RefreshRosterView()
    {
        BindRosterView();
        if (singerCountLabel != null)
        {
            string countText = "当前合唱 · " + activeCount + " 人";
            if (singerCountLabel.text != countText) singerCountLabel.text = UiMessageFor(singerCountLabel, countText);
        }
        if (singerLabel == null) return;
        if (rosterChanged || rosterCount != previousRosterCount || singerLabel.text == "")
        {
            singerLabel.text = rosterCount == 0 ? UiMessageFor(singerLabel, "暂无合唱成员") : UiContentFor(singerLabel, string.Join(" · ", singerNames, 0, rosterCount));
            if (singerScroll != null)
            {
                float height = Mathf.Max(singerScroll.viewport.rect.height, LayoutUtility.GetPreferredHeight(singerScroll.content));
                singerScroll.content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
                if (rosterCount == 0) singerScroll.verticalNormalizedPosition = 1f;
            }
        }
        previousRosterCount = rosterCount;
        if (singerScroll != null)
        {
            bool overflow = singerScroll.content.rect.height > singerScroll.viewport.rect.height + 1f;
            if (singerUpButton != null) singerUpButton.interactable = overflow && singerScroll.verticalNormalizedPosition < .999f;
            if (singerDownButton != null) singerDownButton.interactable = overflow && singerScroll.verticalNormalizedPosition > .001f;
        }
    }

    public void ScrollSingersUp() { ScrollSingers(1f); }
    public void ScrollSingersDown() { ScrollSingers(-1f); }
    private void ScrollSingers(float direction)
    {
        if (singerScroll == null) return;
        float range = singerScroll.content.rect.height - singerScroll.viewport.rect.height;
        if (range <= 0f) return;
        singerScroll.StopMovement();
        singerScroll.verticalNormalizedPosition = Mathf.Clamp01(singerScroll.verticalNormalizedPosition + direction * singerScroll.viewport.rect.height * .8f / range);
        RefreshRosterView();
    }

    public override void OnDeserialization() { RequestPublish(); }
    public override void OnPlayerJoined(VRCPlayerApi player) { nextMasterScan = 0f; }
    public override void OnPlayerLeft(VRCPlayerApi player) { nextMasterScan = 0f; nextTick = 0f; }
    public override void OnMasterTransferred(VRCPlayerApi master) { nextMasterScan = 0f; registryDirty = true; }
    public override void OnPostSerialization(SerializationResult result) { if (!result.success) registryDirty = true; }
    public override bool OnOwnershipRequest(VRCPlayerApi requester, VRCPlayerApi newOwner)
    { return Utilities.IsValid(newOwner) && newOwner.isMaster; }
}
