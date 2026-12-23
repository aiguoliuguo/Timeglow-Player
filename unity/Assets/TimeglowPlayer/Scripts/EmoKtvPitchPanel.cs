using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvPitchPanel : UdonSharpBehaviour
{
    public EmoKtvSessionController session;
    public EmoKtvPitchProcessor processor;
    public GameObject window;
    public Button lower, higher, reset;
    public Text value;
    private float nextRefresh;

    public void TogglePanel()
    {
        if (window.activeSelf) ClosePanel();
        else { window.SetActive(true); Refresh(); }
    }

    public void ClosePanel() { window.SetActive(false); }
    public void Lower() { Request(-1); }
    public void Higher() { Request(1); }
    public void ResetPitch() { Request(0); }

    private void Request(int step)
    {
        if (session == null || processor == null || !processor.Eligible) return;
        session.RequestPitch(step);
        Refresh();
    }

    private void Update()
    {
        if (window != null && window.activeSelf && Time.unscaledTime >= nextRefresh) Refresh();
    }

    public void Refresh()
    {
        nextRefresh = Time.unscaledTime + .1f;
        bool available = session != null && processor != null && processor.Eligible;
        bool canAdjust = available && session.CanAdjustPitch(Networking.LocalPlayer);
        int sharedTarget = available ? session.PitchTarget : 0;
        int target = canAdjust ? session.LocalPitchTarget : sharedTarget;
        int current = available && processor.Audible ? processor.AudibleSemitones : sharedTarget;
        lower.interactable = canAdjust && target > -EmoKtvPitchProcessor.MaxSemitones;
        higher.interactable = canAdjust && target < EmoKtvPitchProcessor.MaxSemitones;
        reset.interactable = canAdjust && (target != 0 || current != 0);
        string display = Format(current);
        if (current != target) display += "  →  " + Format(target);
        if (value.text != display) value.text = display;
    }

    private string Format(int semitones)
    {
        if (semitones == 0) return "原调";
        return (semitones > 0 ? "+" : "") + semitones;
    }
}
