using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Data;
using VRC.SDKBase;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvAppleLyricsView : UdonSharpBehaviour
{
    public const int RowCount = 9;
    public RectTransform viewport;
    public Text[] labels;
    public EmoKtvLyricSweep[] sweeps;
    public Text[] readingLabels;
    public EmoKtvLyricSweep[] readingSweeps;
    private DataList readingData;
    private bool showReading;
    public Text[] translationLabels;
    public Material[] translationMaterials;
    private DataList translationData;
    private bool showTranslation;
    public Material background;
    public Material artworkBlur;
    public RenderTexture artworkA, artworkB, artworkScratch;
    public float focusTop = -376f, transitionDuration = .64f;
    public float paragraphGap = 42f, minimumRowHeight = 62f;
    private DataList source;
    private int previous = -2;
    private float lastTime = -1f, transitionStart = -1f, scrollOffset, transitionDistance, previousHeight;
    private int[] assigned = new int[RowCount];
    private float[] rowHeights = new float[RowCount], targetPositions = new float[RowCount];
    private Color[] palette = new Color[4], paletteFrom = new Color[4], paletteTarget = new Color[4];
    private float accentStarted;
    private bool artworkIsA, hasArtwork;
    private bool artworkTransition;
    private float artworkVisibility, artworkVisibilityFrom, artworkVisibilityTarget;
    private Texture2D pendingArtwork;
    private bool artworkDirty;
    private bool visualsDirty = true, cachedTimed;
    private Matrix4x4 cachedViewportMatrix;
    private float cachedViewportHeight, cachedFocusTop, cachedParagraphGap;
    private bool[] styleReady = new bool[RowCount];
    private Vector2[] cachedStyles = new Vector2[RowCount];
    private int visualPasses;

    private void OnEnable() { lastTime = -1f; visualsDirty = true; }
    private void OnDisable() { SuspendPresentation(); }

    public void SuspendPresentation()
    {
        lastTime = -1f;
        visualsDirty = true;
        artworkDirty = true;
        hasArtwork = false;
        artworkTransition = false;
        artworkVisibility = 0f;
        if (background != null)
        {
            background.SetTexture("_ArtworkFrom", null);
            background.SetTexture("_ArtworkTo", null);
            background.SetFloat("_ArtworkPresence", 0f);
        }
        if (artworkA != null && artworkA.IsCreated()) artworkA.Release();
        if (artworkB != null && artworkB.IsCreated()) artworkB.Release();
        if (artworkScratch != null && artworkScratch.IsCreated()) artworkScratch.Release();
    }

    public void ResumePresentation()
    {
        lastTime = -1f;
        visualsDirty = true;
        if (gameObject.activeInHierarchy && artworkDirty) PrepareArtwork();
    }

    public void ResetDisplay()
    {
        source = null; previous = -2; lastTime = -1f; transitionStart = -1f; scrollOffset = 0f;
        if (assigned == null || assigned.Length != RowCount) assigned = new int[RowCount];
        if (rowHeights == null || rowHeights.Length != RowCount) rowHeights = new float[RowCount];
        if (targetPositions == null || targetPositions.Length != RowCount) targetPositions = new float[RowCount];
        if (styleReady == null || styleReady.Length != RowCount) styleReady = new bool[RowCount];
        if (cachedStyles == null || cachedStyles.Length != RowCount) cachedStyles = new Vector2[RowCount];
        visualsDirty = true;
        if (labels == null) return;
        for (int i = 0; i < labels.Length; i++)
        {
            assigned[i] = -10000;
            styleReady[i] = false;
            if (labels[i] != null) labels[i].text = "";
            if (readingLabels != null && i < readingLabels.Length && readingLabels[i] != null) readingLabels[i].text = "";
            if (translationLabels != null && i < translationLabels.Length && translationLabels[i] != null) translationLabels[i].text = "";
        }
    }

    public void SetArtwork(Texture2D texture)
    {
        pendingArtwork = texture;
        artworkDirty = true;
        if (texture == null)
        {
            // A new song starts with a complete neutral backdrop, never the previous cover.
            artworkDirty = false;
            hasArtwork = artworkTransition = false;
            artworkVisibility = artworkVisibilityFrom = artworkVisibilityTarget = 0f;
            Color neutral = new Color(.18f, .18f, .18f, 1f);
            for (int i = 0; i < 4; i++) palette[i] = paletteFrom[i] = paletteTarget[i] = neutral;
            if (background != null)
            {
                background.SetTexture("_ArtworkFrom", null);
                background.SetTexture("_ArtworkTo", null);
                background.SetFloat("_ArtworkPresence", 0f);
                background.SetFloat("_ArtworkMix", 1f);
                background.SetColor("_ColorA", neutral);
                background.SetColor("_ColorB", neutral);
                background.SetColor("_ColorC", neutral);
                background.SetColor("_ColorD", neutral);
            }
            return;
        }
        if (!gameObject.activeInHierarchy) return;
        PrepareArtwork();
    }

    private void PrepareArtwork()
    {
        Texture2D texture = pendingArtwork;
        artworkDirty = false;
        artworkVisibilityFrom = artworkVisibility;
        artworkVisibilityTarget = 0f;
        if (texture != null && background != null && artworkBlur != null && artworkA != null && artworkB != null && artworkScratch != null)
        {
            RenderTexture next = artworkIsA ? artworkB : artworkA;
            RenderTexture previous = artworkIsA ? artworkA : artworkB;
            if (!next.IsCreated()) next.Create();
            if (!artworkScratch.IsCreated()) artworkScratch.Create();
            // Eight four-tap Kawase passes run only when artwork changes.
            // Half-texel offsets and bilinear sampling remove the old three-pixel sampling comb.
            VRCGraphics.Blit(texture, artworkScratch);
            for (int pass = 0; pass < 8; pass++)
            {
                float offset = pass * .5f + .5f;
                artworkBlur.SetVector("_Direction", new Vector4(offset / next.width, offset / next.height, 0, 0));
                if ((pass & 1) == 0) VRCGraphics.Blit(artworkScratch, next, artworkBlur, 0);
                else VRCGraphics.Blit(next, artworkScratch, artworkBlur, 0);
            }
            VRCGraphics.Blit(artworkScratch, next);
            background.SetTexture("_ArtworkFrom", hasArtwork ? previous : next);
            background.SetTexture("_ArtworkTo", next);
            artworkIsA = !artworkIsA; hasArtwork = true;
            artworkVisibilityTarget = 1f;
        }
        for (int quadrant = 0; quadrant < 4; quadrant++)
        {
            paletteFrom[quadrant] = palette[quadrant];
            Color sample = Color.gray;
            if (texture != null && texture.isReadable)
            {
                sample = Color.clear;
                for (int point = 0; point < 4; point++)
                {
                    float u = ((quadrant % 2) + .2f + (point % 2) * .6f) * .5f;
                    float v = ((quadrant / 2) + .2f + (point / 2) * .6f) * .5f;
                    sample += texture.GetPixelBilinear(u, v) * .25f;
                }
            }
            float h, s, b;
            Color.RGBToHSV(sample, out h, out s, out b);
            paletteTarget[quadrant] = Color.HSVToRGB(h, s * .78f, Mathf.Clamp(.17f + b * .42f, .18f, .53f));
        }
        accentStarted = Time.realtimeSinceStartup;
        artworkTransition = true;
    }

    public void ApplyTheme(Color dominant)
    {
        if (!gameObject.activeInHierarchy || background == null) return;
        if (artworkDirty) PrepareArtwork();
        if (!artworkTransition) return;
        float t = Mathf.Clamp01((Time.realtimeSinceStartup - accentStarted) / .8f);
        float eased = t * t * (3f - 2f * t);
        artworkVisibility = Mathf.Lerp(artworkVisibilityFrom, artworkVisibilityTarget, eased);
        background.SetFloat("_ArtworkMix", eased);
        background.SetFloat("_ArtworkPresence", artworkVisibility);
        for (int i = 0; i < 4; i++)
            palette[i] = Color.Lerp(paletteFrom[i], paletteTarget[i], t * t * (3f - 2f * t));
        background.SetColor("_ColorA", palette[0]);
        background.SetColor("_ColorB", palette[1]);
        background.SetColor("_ColorC", palette[2]);
        background.SetColor("_ColorD", palette[3]);
        if (t >= 1f) artworkTransition = false;
    }

    public void SetReading(DataList data, bool enabled)
    {
        if (readingData == data && showReading == enabled) return;
        readingData = data; showReading = enabled;
        ResetDisplay();
    }

    public void SetTranslation(DataList data, bool enabled)
    {
        if (translationData == data && showTranslation == enabled) return;
        translationData = data; showTranslation = enabled;
        ResetDisplay();
    }

    private string TranslationText(int row)
    {
        DataToken text;
        if (!showTranslation || translationData == null || row < 0 || row >= translationData.Count
            || translationData[row].TokenType != TokenType.DataDictionary) return "";
        return translationData[row].DataDictionary.TryGetValue("text", TokenType.String, out text) ? text.String : "";
    }

    private void RenderTranslationRows(int current)
    {
        if (translationLabels == null || translationLabels.Length != RowCount) return;
        for (int i = 0; i < RowCount; i++)
        {
            Text label = translationLabels[i];
            if (label == null) continue;
            bool visible = showTranslation && labels[i] != null && labels[i].color.a > 0f && label.text != "";
            float alpha = visible ? (assigned[i] == current ? .94f : labels[i].color.a) : 0f;
            label.color = new Color(1f, 1f, 1f, alpha);
            if (!visible || translationMaterials == null || i >= translationMaterials.Length || translationMaterials[i] == null) continue;
            Material material = translationMaterials[i];
            material.SetMatrix("_WorldToViewport", viewport.worldToLocalMatrix);
            material.SetVector("_ViewportFade", new Vector4(-viewport.rect.height, 0f, 80f, 1f));
            material.SetFloat("_RestOpacity", 1f);
            material.SetVector("_Sweep", Vector4.zero);
        }
    }

    private string ReadingText(int row)
    {
        DataToken text;
        if (!showReading || readingData == null || row < 0 || row >= readingData.Count || readingData[row].TokenType != TokenType.DataDictionary) return "";
        return readingData[row].DataDictionary.TryGetValue("text", TokenType.String, out text) ? text.String : "";
    }

    private DataList ReadingWords(int row)
    {
        DataToken words;
        if (readingData == null || row < 0 || row >= readingData.Count || readingData[row].TokenType != TokenType.DataDictionary) return null;
        return readingData[row].DataDictionary.TryGetValue("words", TokenType.DataList, out words) ? words.DataList : null;
    }

    private int ReadingNumber(DataList list, int index)
    {
        DataToken value = list[index];
        return value.TokenType == TokenType.Double ? (int)value.Double : value.TokenType == TokenType.Int ? value.Int : 0;
    }

    private float ReadingPosition(int row, float seconds, bool animate)
    {
        DataList words = ReadingWords(row);
        if (words == null || words.Count == 0 || words.Count > 512) return 0f;
        int time = Mathf.RoundToInt(seconds * 1000f), lo = 0, hi = words.Count - 1, active = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (words[mid].TokenType != TokenType.DataList || words[mid].DataList.Count < 3) return 0f;
            if (ReadingNumber(words[mid].DataList, 0) <= time) { active = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        if (active < 0) return 0f;
        DataList word = words[active].DataList;
        int end = Mathf.Clamp(ReadingNumber(word, 2), 0, ReadingText(row).Length), begin = 0;
        if (active > 0)
        {
            if (words[active - 1].TokenType != TokenType.DataList || words[active - 1].DataList.Count < 3) return 0f;
            begin = Mathf.Clamp(ReadingNumber(words[active - 1].DataList, 2), 0, end);
        }
        int start = ReadingNumber(word, 0), duration = ReadingNumber(word, 1);
        if (active + 1 < words.Count && words[active + 1].TokenType == TokenType.DataList && words[active + 1].DataList.Count >= 3)
            duration = Mathf.Min(duration, Mathf.Max(0, ReadingNumber(words[active + 1].DataList, 0) - start));
        float fraction = !animate || duration <= 0 ? 1f : Mathf.Clamp01((time - start) / (float)duration);
        return begin + (end - begin) * fraction;
    }

    private void RefreshReadingSweep(int current, float seconds, bool animate)
    {
        if (!showReading || current < 0 || readingSweeps == null || readingSweeps.Length != RowCount) return;
        int slot = current % RowCount;
        DataList words = ReadingWords(current);
        if (readingSweeps[slot] != null)
            readingSweeps[slot].ApplySweep(ReadingPosition(current, seconds, animate), Color.white, words != null && words.Count > 0);
    }

    private void RenderReadingRows(int current, float seconds, bool animate)
    {
        if (readingLabels == null || readingLabels.Length != RowCount) return;
        int target = Mathf.Max(0, current);
        for (int offset = -3; offset <= 5; offset++)
        {
            int row = target + offset, slot = ((row % RowCount) + RowCount) % RowCount;
            Text label = readingLabels[slot];
            if (label == null) continue;
            bool visible = showReading && labels[slot] != null && labels[slot].color.a > 0f && label.text != "";
            label.color = new Color(1f, 1f, 1f, visible ? (row == current ? .9f : labels[slot].color.a) : 0f);
            if (!visible || readingSweeps == null || readingSweeps.Length != RowCount || readingSweeps[slot] == null) continue;
            Material material = readingSweeps[slot].template;
            if (material != null)
            {
                material.SetMatrix("_WorldToViewport", viewport.worldToLocalMatrix);
                material.SetVector("_ViewportFade", new Vector4(-viewport.rect.height, 0f, 80f, 1f));
                material.SetFloat("_RestOpacity", .55f);
                material.SetFloat("_FilledOpacity", 1f);
                material.SetFloat("_SweepFeather", 5f);
            }
            DataList words = ReadingWords(row);
            bool timed = row == current && words != null && words.Count > 0;
            readingSweeps[slot].ApplySweep(timed ? ReadingPosition(row, seconds, animate) : 0f, Color.white, timed);
        }
    }

    public void Render(DataList data, int current, float seconds, float sweep, bool timed, bool animate)
    {
        if (!gameObject.activeInHierarchy) return;
        if (float.IsNaN(seconds) || float.IsInfinity(seconds)) return;
        if (data == null || data.Count == 0) { ResetDisplay(); return; }
        if (labels == null || labels.Length != RowCount || viewport == null || sweeps == null || sweeps.Length != RowCount) return;
        if (assigned == null || assigned.Length != RowCount || rowHeights == null || rowHeights.Length != RowCount
            || targetPositions == null || targetPositions.Length != RowCount) ResetDisplay();
        bool changedSource = source != data;
        bool seek = changedSource || lastTime < 0f || seconds < lastTime - .001f || seconds - lastTime > .5f;
        if (changedSource) { ResetDisplay(); source = data; }
        int target = Mathf.Max(0, current);
        bool lineChanged = current != previous;
        float previousOffset = scrollOffset;
        bool adjacent = current > 0 && current == previous + 1;
        if (seek || !animate || (current != previous && !adjacent))
        {
            scrollOffset = 0f; transitionStart = -1f;
        }
        else if (current != previous)
        {
            transitionDistance = scrollOffset + previousHeight + paragraphGap;
            transitionStart = seconds;
        }
        if (transitionStart >= 0f)
        {
            float t = Mathf.Clamp01((seconds - transitionStart) / Mathf.Max(.05f, transitionDuration));
            float q = t - 1f;
            float eased = 1f + 1.6f * q * q * q + .6f * q * q;
            scrollOffset = transitionDistance * (1f - eased);
            if (t >= 1f) { transitionStart = -1f; scrollOffset = 0f; }
        }
        Matrix4x4 viewportMatrix = viewport.localToWorldMatrix;
        float viewportHeight = viewport.rect.height;
        bool viewportChanged = viewportMatrix != cachedViewportMatrix || viewportHeight != cachedViewportHeight;
        bool configurationChanged = focusTop != cachedFocusTop || paragraphGap != cachedParagraphGap;
        bool rebuildLayout = visualsDirty || lineChanged || configurationChanged;
        bool refreshVisuals = rebuildLayout || viewportChanged || previousOffset != scrollOffset || timed != cachedTimed;
        if (!refreshVisuals)
        {
            if (current >= 0 && timed && sweeps[target % RowCount] != null)
                sweeps[target % RowCount].ApplySweep(sweep, Color.white, true);
            RefreshReadingSweep(current, seconds, animate);
            lastTime = seconds;
            return;
        }
        visualPasses++;
        int currentSlot = target % RowCount;
        if (rebuildLayout)
        {
            // Measure only newly visible paragraphs, never the whole song in the frame loop.
            for (int offset = -3; offset <= 5; offset++)
            {
                int row = target + offset;
                int slot = ((row % RowCount) + RowCount) % RowCount;
                Text label = labels[slot];
                if (label == null) continue;
                if (assigned[slot] != row)
                {
                    DataToken value;
                    label.text = row >= 0 && row < data.Count && data[row].TokenType == TokenType.DataDictionary
                        && data[row].DataDictionary.TryGetValue("text", TokenType.String, out value) ? value.String : "";
                    assigned[slot] = row;
                    rowHeights[slot] = Mathf.Max(minimumRowHeight, Mathf.Ceil(label.preferredHeight));
                    if (readingLabels != null && readingLabels.Length == RowCount && readingLabels[slot] != null)
                    {
                        Text phonetic = readingLabels[slot];
                        phonetic.text = ReadingText(row);
                        float readingHeight = phonetic.text == "" ? 0f : Mathf.Ceil(phonetic.preferredHeight);
                        phonetic.rectTransform.anchoredPosition = new Vector2(0f, -rowHeights[slot] - 8f);
                        phonetic.rectTransform.sizeDelta = new Vector2(label.rectTransform.rect.width, readingHeight);
                        if (readingHeight > 0f) rowHeights[slot] += readingHeight + 8f;
                    }
                    if (translationLabels != null && translationLabels.Length == RowCount && translationLabels[slot] != null)
                    {
                        Text translated = translationLabels[slot];
                        translated.text = TranslationText(row);
                        float translatedHeight = translated.text == "" ? 0f : Mathf.Ceil(translated.preferredHeight);
                        translated.rectTransform.anchoredPosition = new Vector2(0f, -rowHeights[slot] - 8f);
                        translated.rectTransform.sizeDelta = new Vector2(label.rectTransform.rect.width, translatedHeight);
                        if (translatedHeight > 0f) rowHeights[slot] += translatedHeight + 8f;
                    }
                    label.rectTransform.sizeDelta = new Vector2(label.rectTransform.sizeDelta.x, rowHeights[slot]);
                }
            }
            targetPositions[currentSlot] = focusTop;
            for (int offset = 1; offset <= 5; offset++)
            {
                int slot = (target + offset) % RowCount, before = (target + offset - 1) % RowCount;
                targetPositions[slot] = targetPositions[before] - rowHeights[before] - paragraphGap;
            }
            for (int offset = -1; offset >= -3; offset--)
            {
                int slot = ((target + offset) % RowCount + RowCount) % RowCount, after = ((target + offset + 1) % RowCount + RowCount) % RowCount;
                targetPositions[slot] = targetPositions[after] + rowHeights[slot] + paragraphGap;
            }
        }
        float progress = transitionStart < 0f ? 1f : Mathf.Clamp01(1f - scrollOffset / Mathf.Max(1f, transitionDistance));
        Matrix4x4 worldToViewport = viewport.worldToLocalMatrix;
        for (int offset = -3; offset <= 5; offset++)
        {
            int row = target + offset, slot = ((row % RowCount) + RowCount) % RowCount;
            Text label = labels[slot];
            if (label == null) continue;
            bool active = row == current;
            float focus = active ? progress : 0f;
            bool passed = row < current;
            bool previousLine = current > 0 && row == current - 1;
            float depth = Mathf.Max(0, row - Mathf.Max(0, current));
            float restAlpha = passed ? (previousLine ? Mathf.Lerp(1f, .28f, progress) : 0f)
                : Mathf.Max(.2f, .5f - depth * .06f);
            Vector2 position = new Vector2(0f, targetPositions[slot] - scrollOffset);
            bool visible = (!passed || previousLine) && label.text != "" && position.y < 18f && position.y + rowHeights[slot] > -viewportHeight - 18f;
            if (!visible)
            {
                if (label.color.a != 0f) label.color = new Color(1f, 1f, 1f, 0f);
                styleReady[slot] = false;
                continue;
            }
            bool moved = label.rectTransform.anchoredPosition != position;
            if (moved) label.rectTransform.anchoredPosition = position;
            if (label.rectTransform.localScale != Vector3.one) label.rectTransform.localScale = Vector3.one;
            Color color = new Color(1f, 1f, 1f, active && timed ? 1f : Mathf.Lerp(restAlpha, 1f, focus));
            if (label.color != color) label.color = color;
            if (sweeps[slot] == null) continue;
            Material material = sweeps[slot].template;
            if (material != null)
            {
                bool first = !styleReady[slot];
                if (first || viewportChanged)
                {
                    material.SetMatrix("_WorldToViewport", worldToViewport);
                    material.SetVector("_ViewportFade", new Vector4(-viewportHeight, 0f, 80f, 1f));
                }
                if (first) material.SetFloat("_SweepFeather", 6f);
                Vector2 style = new Vector2(active && timed ? Mathf.Lerp(restAlpha, .36f, focus) : 1f,
                    active && timed ? Mathf.Lerp(restAlpha, 1f, focus) : 1f);
                if (first || cachedStyles[slot].x != style.x) material.SetFloat("_RestOpacity", style.x);
                if (first || cachedStyles[slot].y != style.y) material.SetFloat("_FilledOpacity", style.y);
                cachedStyles[slot] = style;
                styleReady[slot] = true;
            }
            sweeps[slot].ApplySweep(sweep, Color.white, active && timed);
        }
        RenderReadingRows(current, seconds, animate);
        RenderTranslationRows(current);
        previousHeight = rowHeights[currentSlot];
        previous = current; lastTime = seconds;
        cachedViewportMatrix = viewportMatrix; cachedViewportHeight = viewportHeight;
        cachedFocusTop = focusTop; cachedParagraphGap = paragraphGap; cachedTimed = timed;
        visualsDirty = false;
    }
}
