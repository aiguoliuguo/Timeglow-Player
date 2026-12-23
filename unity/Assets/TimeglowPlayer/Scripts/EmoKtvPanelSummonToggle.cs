using UdonSharp;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvPanelSummonToggle : UdonSharpBehaviour
{
    public EmoKtvPanelSummon summon;

    private void OnEnable()
    {
        if (summon != null) summon.EnableShortcuts();
    }

    private void OnDisable()
    {
        if (summon != null) summon.DisableShortcuts();
    }
}
