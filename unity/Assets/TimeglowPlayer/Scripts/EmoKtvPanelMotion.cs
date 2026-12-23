using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Data;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvPanelMotion : UdonSharpBehaviour
{
    public CanvasGroup[] contentGroups;
    public Graphic[] tintGraphics;
    public CanvasGroup[] layers;

    private const float ContentDuration = .19f;
    private const float TintDuration = .16f;
    private DataDictionary contentIndex, tintIndex;
    private Graphic[] runtimeTints;
    private string[] contentKeys;
    private float[] contentEnds, tintEnds, layerEnds, layerDurations, layerFrom;
    private Color[] tintFrom, tintTo;
    private int[] activeContent, activeTints;
    private bool[] contentTracked, tintTracked;
    private int activeContentCount, activeTintCount, tintCount;
    private bool[] layerOpen;
    private bool moving;

    private void Prepare()
    {
        if (contentIndex != null) return;
        contentIndex = new DataDictionary();
        tintIndex = new DataDictionary();
        contentKeys = new string[contentGroups.Length];
        contentEnds = new float[contentGroups.Length];
        int tintCapacity = tintGraphics.Length + 24;
        runtimeTints = new Graphic[tintCapacity];
        tintEnds = new float[tintCapacity];
        tintFrom = new Color[tintCapacity];
        tintTo = new Color[tintCapacity];
        activeContent = new int[contentGroups.Length];
        activeTints = new int[tintCapacity];
        contentTracked = new bool[contentGroups.Length];
        tintTracked = new bool[tintCapacity];
        layerEnds = new float[layers.Length];
        layerDurations = new float[layers.Length];
        layerFrom = new float[layers.Length];
        layerOpen = new bool[layers.Length];
        for (int i = 0; i < contentGroups.Length; i++)
            if (contentGroups[i] != null) contentIndex.SetValue(contentGroups[i].gameObject.GetInstanceID(), i);
        for (int i = 0; i < tintGraphics.Length; i++)
        {
            Graphic graphic = tintGraphics[i];
            if (graphic != null) RegisterTint(graphic);
        }
        for (int i = 0; i < layers.Length; i++)
        {
            CanvasGroup layer = layers[i];
            if (layer == null) continue;
            layerOpen[i] = layer.gameObject.activeSelf;
            layer.alpha = layerOpen[i] ? 1f : 0f;
        }
    }

    public void Content(GameObject target, string key, float delay)
    {
        if (target == null) return;
        Prepare();
        DataToken slot;
        if (!contentIndex.TryGetValue(target.GetInstanceID(), out slot)) return;
        int i = slot.Int;
        if (contentKeys[i] == key) return;
        contentKeys[i] = key;
        CanvasGroup group = contentGroups[i];
        if (string.IsNullOrEmpty(key) || !target.activeInHierarchy)
        {
            contentEnds[i] = 0f;
            group.alpha = 1f;
            return;
        }
        group.alpha = .38f;
        contentEnds[i] = Time.unscaledTime + delay + ContentDuration;
        if (!contentTracked[i])
        {
            contentTracked[i] = true;
            activeContent[activeContentCount++] = i;
        }
        moving = true;
    }

    public void Tint(Graphic graphic, Color color)
    {
        if (graphic == null) return;
        Prepare();
        DataToken slot;
        int i = tintIndex.TryGetValue(graphic.GetInstanceID(), out slot) ? slot.Int : RegisterTint(graphic);
        if (i < 0)
        {
            graphic.color = color;
            return;
        }
        if (!graphic.gameObject.activeInHierarchy || graphic.color == color)
        {
            tintEnds[i] = 0f;
            graphic.color = color;
            return;
        }
        if (tintEnds[i] > 0f && tintTo[i] == color) return;
        tintFrom[i] = graphic.color;
        tintTo[i] = color;
        tintEnds[i] = Time.unscaledTime + TintDuration;
        if (!tintTracked[i])
        {
            tintTracked[i] = true;
            activeTints[activeTintCount++] = i;
        }
        moving = true;
    }

    private int RegisterTint(Graphic graphic)
    {
        if (tintCount >= runtimeTints.Length) return -1;
        int i = tintCount++;
        runtimeTints[i] = graphic;
        tintIndex.SetValue(graphic.GetInstanceID(), i);
        return i;
    }

    public bool Layer(int i, bool open, bool immediate)
    {
        Prepare();
        if (i < 0 || i >= layers.Length || layers[i] == null) return false;
        CanvasGroup layer = layers[i];
        if (!immediate && layerOpen[i] == open) return true;
        layerOpen[i] = open;
        layer.interactable = open;
        if (immediate)
        {
            layerEnds[i] = 0f;
            layer.alpha = open ? 1f : 0f;
            layer.gameObject.SetActive(open);
            return true;
        }
        if (open) layer.gameObject.SetActive(true);
        layerFrom[i] = layer.alpha;
        layerDurations[i] = Mathf.Max(.01f, (open ? .22f : .18f) * Mathf.Abs((open ? 1f : 0f) - layer.alpha));
        layerEnds[i] = Time.unscaledTime + layerDurations[i];
        moving = true;
        return true;
    }

    private float Progress(float now, float end, float duration)
    {
        return Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(1f - (end - now) / duration));
    }

    private void Update()
    {
        if (!moving) return;
        moving = false;
        float now = Time.unscaledTime;
        for (int active = activeContentCount - 1; active >= 0; active--)
        {
            int i = activeContent[active];
            if (contentEnds[i] > 0f)
                contentGroups[i].alpha = Mathf.Lerp(.38f, 1f, Progress(now, contentEnds[i], ContentDuration));
            if (now >= contentEnds[i])
            {
                contentEnds[i] = 0f;
                contentTracked[i] = false;
                activeContent[active] = activeContent[--activeContentCount];
            }
            else moving = true;
        }
        for (int active = activeTintCount - 1; active >= 0; active--)
        {
            int i = activeTints[active];
            if (tintEnds[i] > 0f)
                runtimeTints[i].color = Color.Lerp(tintFrom[i], tintTo[i], Progress(now, tintEnds[i], TintDuration));
            if (now >= tintEnds[i])
            {
                tintEnds[i] = 0f;
                tintTracked[i] = false;
                activeTints[active] = activeTints[--activeTintCount];
            }
            else moving = true;
        }
        for (int i = 0; i < layerEnds.Length; i++)
        {
            if (layerEnds[i] == 0f) continue;
            CanvasGroup layer = layers[i];
            layer.alpha = Mathf.Lerp(layerFrom[i], layerOpen[i] ? 1f : 0f, Progress(now, layerEnds[i], layerDurations[i]));
            if (now >= layerEnds[i])
            {
                layerEnds[i] = 0f;
                if (!layerOpen[i]) layer.gameObject.SetActive(false);
            }
            else moving = true;
        }
    }
}
