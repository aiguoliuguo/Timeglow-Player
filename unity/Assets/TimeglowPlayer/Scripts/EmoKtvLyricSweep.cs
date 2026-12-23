using UdonSharp;
using UnityEngine;
using UnityEngine.UI;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvLyricSweep : UdonSharpBehaviour
{
    public Text label;
    public Material template;
    private Material instance, original;
    private string cachedText;
    private Vector2 cachedSize;
    private int cachedFontSize;
    private int[] glyphMap;
    private Vector4[] bounds;
    private float[] rowBottom, rowTop;
    private bool geometryValid;
    private bool uniformsValid, sweepValid;
    private Matrix4x4 cachedWorldToLabel;
    private Color cachedHighlight;
    private Vector4 cachedSweep;

    public void ApplySweep(float position, Color highlight, bool enabled)
    {
        if (label == null || template == null) return;
        if (instance == null)
        {
            original = label.material;
            // Each installed display owns a distinct material asset. Udon cannot construct materials.
            instance = template;
            label.material = instance;
        }
        if (!uniformsValid || cachedHighlight != highlight)
        {
            instance.SetColor("_HighlightColor", highlight);
            cachedHighlight = highlight;
        }
        RefreshTransform();
        uniformsValid = true;
        if (!enabled || string.IsNullOrEmpty(label.text))
        {
            SetSweep(Vector4.zero);
            return;
        }
        if (!label.gameObject.activeInHierarchy) return;
        Vector2 size = label.rectTransform.rect.size;
        if (cachedText != label.text || cachedSize != size || cachedFontSize != label.fontSize || !geometryValid)
            CacheGeometry(size);
        if (!geometryValid)
        {
            SetSweep(Vector4.zero);
            return;
        }
        int character = Mathf.Clamp(Mathf.FloorToInt(position), 0, cachedText.Length);
        int glyph = character < glyphMap.Length ? glyphMap[character] : -1;
        float fraction = position - character;
        if (glyph < 0)
        {
            // Spaces have no quad. Hold the edge after the preceding visible glyph.
            int previous = Mathf.Min(character - 1, glyphMap.Length - 1);
            while (previous >= 0 && glyphMap[previous] < 0) previous--;
            if (previous < 0) { SetSweep(new Vector4(-100000f, -100000f, 100000f, 1f)); return; }
            glyph = glyphMap[previous];
            fraction = 1f;
        }
        float x = Mathf.Lerp(bounds[glyph].x, bounds[glyph].z, Mathf.Clamp01(fraction));
        SetSweep(new Vector4(x, rowBottom[glyph], rowTop[glyph], 1f));
    }

    public float CharacterX(float position)
    {
        if (label == null || !geometryValid || cachedText != label.text) return 0f;
        int character = Mathf.Clamp(Mathf.FloorToInt(position), 0, cachedText.Length);
        int glyph = character < glyphMap.Length ? glyphMap[character] : -1;
        float fraction = position - character;
        if (glyph < 0)
        {
            int previous = Mathf.Min(character - 1, glyphMap.Length - 1);
            while (previous >= 0 && glyphMap[previous] < 0) previous--;
            if (previous < 0) return label.rectTransform.rect.xMin;
            glyph = glyphMap[previous]; fraction = 1f;
        }
        return Mathf.Lerp(bounds[glyph].x, bounds[glyph].z, Mathf.Clamp01(fraction));
    }

    // Head-following and scrolling canvases move after the media-time update.
    // Refresh coordinates without moving the paused word edge.
    public void RefreshTransform()
    {
        if (label == null || instance == null) return;
        Matrix4x4 worldToLabel = label.rectTransform.worldToLocalMatrix;
        if (!uniformsValid || cachedWorldToLabel != worldToLabel)
        {
            instance.SetMatrix("_WorldToLabel", worldToLabel);
            cachedWorldToLabel = worldToLabel;
        }
    }

    private void SetSweep(Vector4 value)
    {
        if (sweepValid && cachedSweep == value) return;
        instance.SetVector("_Sweep", value);
        cachedSweep = value;
        sweepValid = true;
    }

    private void CacheGeometry(Vector2 size)
    {
        geometryValid = false;
        // Once per line/layout, not per frame. Read the actual best-fit/wrapped UI mesh.
        Canvas.ForceUpdateCanvases();
        Mesh mesh = label.canvasRenderer.GetMesh();
        if (mesh == null) return;
        Vector3[] vertices = mesh.vertices;
        int count = vertices.Length / 4;
        if (count == 0) return;
        string text = label.text;
        glyphMap = new int[text.Length];
        int glyph = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            bool invisible = char.IsWhiteSpace(c) || char.IsControl(c) || c == '\u200b' || c == '\u200c' || c == '\u200d' || c == '\ufeff';
            glyphMap[i] = invisible || glyph >= count ? -1 : glyph;
            if (!invisible) glyph++;
        }
        // Do not guess positions if font shaping produced a different number of quads.
        // Vertical truncation omits trailing glyphs; those map to the last visible edge.
        if (glyph < count) return;
        bounds = new Vector4[count];
        rowBottom = new float[count];
        rowTop = new float[count];
        int rowStart = 0;
        float bottom = 100000f, top = -100000f, previousX = -100000f;
        for (int i = 0; i < count; i++)
        {
            Vector3 a = vertices[i * 4], b = vertices[i * 4 + 2];
            float left = Mathf.Min(a.x, b.x), right = Mathf.Max(a.x, b.x);
            float low = Mathf.Min(a.y, b.y), high = Mathf.Max(a.y, b.y);
            bounds[i] = new Vector4(left, low, right, high);
            if (i > rowStart && (left < previousX - .5f || high < bottom - .5f))
            {
                // Every glyph is visited once across all rows: total O(line length).
                for (int j = rowStart; j < i; j++) { rowBottom[j] = bottom; rowTop[j] = top; }
                rowStart = i; bottom = 100000f; top = -100000f;
            }
            bottom = Mathf.Min(bottom, low); top = Mathf.Max(top, high); previousX = left;
        }
        for (int j = rowStart; j < count; j++) { rowBottom[j] = bottom; rowTop[j] = top; }
        cachedText = text; cachedSize = size; cachedFontSize = label.fontSize;
        geometryValid = true;
    }

    private void OnDisable()
    {
        cachedText = null;
        uniformsValid = sweepValid = false;
        if (instance != null) instance.SetVector("_Sweep", Vector4.zero);
    }

    private void OnDestroy()
    {
        if (instance == null) return;
        if (label != null && label.material == instance) label.material = original;
        instance.SetVector("_Sweep", Vector4.zero);
    }
}

