using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon.Common;

// One master-assigned record per player, shared by physical and button joining.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class EmoKtvChorusMember : UdonSharpBehaviour
{
    public EmoKtvChorus chorus;
    public int slot;
    [UdonSynced] public int playerId;
    [UdonSynced] public bool participating;
    [UdonSynced] public float manualAdvance;
    [UdonSynced] public int stampMs;
    [UdonSynced] public int sequence;

    [System.NonSerialized] public bool receivedActive;
    [System.NonSerialized] public float receivedAdvance;
    [System.NonSerialized] public float receivedAt;
    [System.NonSerialized] public float smoothedDelay;
    [System.NonSerialized] public bool measured;
    [System.NonSerialized] public float measuredAt;
    private int acceptedPlayer, acceptedSequence, head, count;
    private float[] samples = new float[7];
    private float[] sorted = new float[7];
    private bool sendPending;
    private float requestedAt;

    public bool BelongsToAssignedPlayer()
    {
        if (chorus == null || playerId <= 0 || chorus.AssignedPlayerId(slot) != playerId) return false;
        var owner = Networking.GetOwner(gameObject);
        return Utilities.IsValid(owner) && owner.playerId == playerId;
    }

    public bool IsCurrent()
    {
        return BelongsToAssignedPlayer() && acceptedPlayer == playerId && receivedActive
            && Time.realtimeSinceStartup - receivedAt < chorus.expirySeconds;
    }

    public bool HasFreshEstimate()
    {
        return measured && chorus != null && Time.realtimeSinceStartup - measuredAt < chorus.expirySeconds;
    }

    public void PublishLocal()
    {
        var local = Networking.LocalPlayer;
        if (!Utilities.IsValid(local) || !Networking.IsOwner(gameObject) || chorus == null
            || chorus.AssignedPlayerId(slot) != local.playerId) return;
        playerId = local.playerId;
        participating = chorus.localParticipating;
        manualAdvance = chorus.EffectiveManualAdvance();
        // If serialization is queued, OnPreSerialization uses the latest fields.
        if (sendPending && Time.realtimeSinceStartup - requestedAt < 2f) return;
        sendPending = true;
        requestedAt = Time.realtimeSinceStartup;
        RequestSerialization();
    }

    public override void OnPreSerialization()
    {
        stampMs = Networking.GetServerTimeInMilliseconds();
        sequence++;
    }

    public override void OnPostSerialization(SerializationResult result)
    {
        sendPending = false;
        if (!result.success && chorus != null) chorus.RequestPublish();
    }

    public override void OnDeserialization()
    {
        if (!BelongsToAssignedPlayer() || float.IsNaN(manualAdvance) || float.IsInfinity(manualAdvance)) return;
        int age = Networking.GetServerTimeInMilliseconds() - stampMs;
        if (age < 0 || age > chorus.expirySeconds * 1000f) return;
        if (acceptedPlayer != playerId || Time.realtimeSinceStartup - receivedAt >= chorus.expirySeconds)
        {
            ResetEstimate();
            acceptedPlayer = playerId;
            acceptedSequence = sequence - 1;
        }
        if (sequence - acceptedSequence <= 0) return;
        acceptedSequence = sequence;
        receivedAt = Time.realtimeSinceStartup;
        receivedAdvance = Mathf.Clamp(manualAdvance, -chorus.maxLocalDelay, chorus.maxLocalDelay);
        receivedActive = participating;
        if (!participating) { ResetEstimate(); return; }
        AddSample(Mathf.Clamp(age * .001f, 0f, chorus.maxNetworkDelay));
    }

    public void ResetEstimate()
    {
        count = 0;
        head = 0;
        measured = false;
        smoothedDelay = 0f;
        measuredAt = 0f;
    }

    public void AddSample(float value)
    {
        if (float.IsNaN(value) || float.IsInfinity(value)) return;
        samples[head] = value;
        head = (head + 1) % 7;
        if (count < 7) count++;
        if (count < 7) return;
        for (int i = 0; i < 7; i++) sorted[i] = samples[i];
        // Fixed seven-sample window: trim the two highest and lowest samples.
        for (int i = 1; i < 7; i++)
        {
            float v = sorted[i]; int j = i - 1;
            while (j >= 0 && sorted[j] > v) { sorted[j + 1] = sorted[j]; j--; }
            sorted[j + 1] = v;
        }
        if (sorted[6] - sorted[0] > .3f) return;
        float estimate = (sorted[2] + sorted[3] + sorted[4]) / 3f;
        smoothedDelay = !measured || Mathf.Abs(estimate - smoothedDelay) > .15f
            ? estimate : Mathf.Lerp(smoothedDelay, estimate, .3f);
        measured = true;
        measuredAt = Time.realtimeSinceStartup;
    }

    public override bool OnOwnershipRequest(VRCPlayerApi requester, VRCPlayerApi newOwner)
    {
        return Utilities.IsValid(newOwner) && chorus != null
            && (newOwner.isMaster || chorus.AssignedPlayerId(slot) == newOwner.playerId);
    }
}
