using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvChorusFacingBar : UdonSharpBehaviour
{
    public float turnSharpness = 8f;
    private bool facingInitialized;

    public override void PostLateUpdate()
    {
        var player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player)) return;
        Vector3 head = player.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position;
        Quaternion target = FacingFor(head);
        if (!facingInitialized)
        {
            transform.rotation = target;
            facingInitialized = true;
            return;
        }
        // Interpolate pitch and yaw independently so the bottom edge stays level.
        float blend = 1f - Mathf.Exp(-Mathf.Max(0f, turnSharpness) * Time.deltaTime);
        Vector3 current = transform.eulerAngles;
        Vector3 desired = target.eulerAngles;
        transform.rotation = Quaternion.Euler(Mathf.LerpAngle(current.x, desired.x, blend),
            Mathf.LerpAngle(current.y, desired.y, blend), 0f);
    }

    public Quaternion FacingFor(Vector3 headPosition)
    {
        // Canvas graphics face opposite their local forward axis.
        Vector3 away = transform.position - headPosition;
        if (away.sqrMagnitude < .0001f) return transform.rotation;
        float horizontal = Mathf.Sqrt(away.x * away.x + away.z * away.z);
        float yaw = horizontal < .001f ? transform.eulerAngles.y : Mathf.Atan2(away.x, away.z) * Mathf.Rad2Deg;
        float pitch = Mathf.Atan2(-away.y, horizontal) * Mathf.Rad2Deg;
        return Quaternion.Euler(pitch, yaw, 0f);
    }
}
