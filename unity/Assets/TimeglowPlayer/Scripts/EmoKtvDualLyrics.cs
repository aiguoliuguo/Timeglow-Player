using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Data;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvDualLyrics : UdonSharpBehaviour
{
    public Text upper, lower, upperOutline, lowerOutline, title;
    public EmoKtvLyricSweep upperSweep, lowerSweep;
    public Text hudReading, hudReadingOutline;
    public EmoKtvLyricSweep hudReadingSweep;
    public Color restColor = new Color(.84f, .82f, .88f, 1f);
    public Color upcomingColor = new Color(.84f, .82f, .88f, 1f);
    public Color sungColor = new Color(1f, .48f, .70f, 1f);
    public int fontSize = 72;
    public float replacementDuration = .30f;
    public bool currentFirst;
    public bool scrollLongLines;
    private bool[] scrollReady = new bool[2];
    private Vector2[] scrollHomes = new Vector2[2];
    private int[] scrollAlignments = new int[2];
    private string[] scrollTexts = new string[2];
    private float[] scrollWidths = new float[2];
    private float[] scrollViewportWidths = new float[2];
    private DataList source, rows;
    private float lastTime = -1f;
    private int suppressTransition = -2;
    private bool showHudReading, hudLayoutReady;
    private int hudAnchor = -1, hudTransition = -1;
    private Vector2 hudUpperHome, hudLowerHome, hudRiseFrom;
    private Vector3 hudUpperScale;

    public void SetHudReading(bool enabled)
    {
        if (enabled && !showHudReading) hudTransition = -1;
        showHudReading = enabled;
    }

    public void SnapHudMotion()
    {
        lastTime = -1f;
    }

    public void ResetDisplay(string message, string caption)
    {
        source = null; rows = null; lastTime = -1f; suppressTransition = -2;
        hudAnchor = hudTransition = -1;
        if (hudReading != null) LayoutHud(null, 0, false, 1f, 1f);
        SetText(upper, upperOutline, message, fontSize);
        SetText(lower, lowerOutline, "", fontSize);
        ScrollLine(upper, upperOutline, upperSweep, 0f, false);
        ScrollLine(lower, lowerOutline, lowerSweep, 0f, false);
        Paint(upper, upperOutline, upperSweep, 0f, false, restColor, 1f);
        Paint(lower, lowerOutline, lowerSweep, 0f, false, restColor, 1f);
        if (title != null) { title.text = caption; title.canvasRenderer.SetAlpha(1f); }
    }

    public void Render(DataList data, float seconds, bool animate, string caption)
    {
        if (float.IsNaN(seconds) || float.IsInfinity(seconds)) return;
        if (data == null || data.Count == 0) return;
        if (source != data) Prepare(data);
        if (rows == null || rows.Count == 0) { ResetDisplay("", caption); return; }
        int time = Mathf.RoundToInt(Mathf.Max(0f, seconds) * 1000f);
        int lo = 0, hi = rows.Count - 1, current = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (Number(rows[mid].DataDictionary, "time") <= time) { current = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        bool seek = lastTime < 0f || seconds < lastTime - .001f || seconds - lastTime > .5f;
        if (seek || !animate) suppressTransition = current;
        lastTime = seconds;
        int anchor = Mathf.Max(0, current);
        // A real timed word ending can identify a rest. Never use the parser's
        // inferred LRC end for this, and never generate numbers or cue dots.
        if (current >= 0 && current + 1 < rows.Count)
        {
            int end = TimedEnd(rows[current].DataDictionary);
            if (end >= 0 && time >= end + 1000 && Number(rows[current + 1].DataDictionary, "time") - end >= 6000)
                anchor = current + 1;
        }
        int top = currentFirst ? anchor : anchor % 2 == 0 ? anchor : anchor + 1;
        int bottom = currentFirst ? anchor + 1 : anchor % 2 == 1 ? anchor : anchor + 1;
        float topAlpha = 1f, bottomAlpha = 1f;
        if (!currentFirst && animate && current > 0 && anchor == current && suppressTransition != current)
        {
            float elapsed = (time - Number(rows[current].DataDictionary, "time")) / 1000f;
            float duration = Mathf.Max(.02f, replacementDuration);
            // Do not fade the upcoming lyric if it is about to start.
            bool enoughTime = current + 1 >= rows.Count || Number(rows[current + 1].DataDictionary, "time") - time > duration * 1000f;
            if (elapsed < duration && enoughTime)
            {
                bool old = elapsed < duration * .5f;
                int replacement = old ? current - 1 : current + 1;
                float alpha = old ? 1f - elapsed / (duration * .5f) : (elapsed - duration * .5f) / (duration * .5f);
                if (current % 2 == 0) { bottom = replacement; bottomAlpha = alpha; }
                else { top = replacement; topAlpha = alpha; }
            }
        }
        float endingAlpha = 1f;
        if (current == rows.Count - 1)
        {
            int end = TimedEnd(rows[current].DataDictionary);
            if (end >= 0) endingAlpha = 1f - Mathf.Clamp01((time - end - 2000f) / 400f);
        }
        if (currentFirst && hudReading != null)
        {
            float rise = HudRiseProgress(current, anchor, time, seek || !animate);
            DataDictionary readingRow = showHudReading && current >= 0 && anchor == current
                ? rows[current].DataDictionary : null;
            LayoutHud(readingRow, time, animate, rise, endingAlpha);
            topAlpha = Mathf.Lerp(.72f, 1f, rise);
            bottomAlpha = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.42f, 1f, rise));
        }
        Draw(top, time, upper, upperOutline, upperSweep, topAlpha * endingAlpha, animate);
        Draw(bottom, time, lower, lowerOutline, lowerSweep, bottomAlpha * endingAlpha, animate);
        if (title != null)
        {
            title.text = caption;
            title.canvasRenderer.SetAlpha(current < 0 ? 1f : 1f - Mathf.Clamp01((seconds - .5f) / .5f));
        }
    }

    public void RefreshTransforms()
    {
        if (upperSweep != null) upperSweep.RefreshTransform();
        if (lowerSweep != null) lowerSweep.RefreshTransform();
        if (hudReadingSweep != null) hudReadingSweep.RefreshTransform();
    }

    private float HudRiseProgress(int current, int anchor, int time, bool snap)
    {
        if (snap || anchor != current)
            hudTransition = -1;
        else if (hudAnchor != anchor)
        {
            hudTransition = hudAnchor >= 0 && anchor == hudAnchor + 1 ? anchor : -1;
            if (hudTransition >= 0) hudRiseFrom = lower.rectTransform.anchoredPosition;
        }
        hudAnchor = anchor;
        if (hudTransition < 0) return 1f;

        float progress = Mathf.Clamp01((time - Number(rows[current].DataDictionary, "time")) /
            (Mathf.Max(.02f, replacementDuration) * 1000f));
        if (progress >= 1f) hudTransition = -1;
        return progress;
    }

    private void LayoutHud(DataDictionary readingRow, int time, bool animate, float progress, float alpha)
    {
        if (upper == null || lower == null) return;
        string reading = readingRow == null ? "" : HudReadingText(readingRow);
        if (!hudLayoutReady)
        {
            hudUpperHome = upper.rectTransform.anchoredPosition;
            hudLowerHome = lower.rectTransform.anchoredPosition;
            hudUpperScale = upper.rectTransform.localScale;
            hudLayoutReady = true;
        }

        float remaining = 1f - progress;
        float ease = 1f - remaining * remaining * remaining;
        Vector2 upperPosition = Vector2.Lerp(hudRiseFrom, hudUpperHome, ease);
        Vector3 upperScale = Vector3.Lerp(lower.rectTransform.localScale, hudUpperScale, ease);
        Vector2 lowerPosition = hudLowerHome;
        if (reading != "") lowerPosition.y -= 28f;
        MoveHudRow(upper, upperOutline, upperPosition, upperScale);
        MoveHudRow(lower, lowerOutline, lowerPosition, lower.rectTransform.localScale);

        SetText(hudReading, hudReadingOutline, reading, 32);
        DataList words = reading == "" ? null : Track(readingRow, "readingWords");
        float position = words != null && words.Count > 0 && words.Count <= 512
            ? WordPosition(words, time, reading.Length, animate) : -1f;
        bool timed = position >= 0f;
        Color tint = timed ? restColor : Color.Lerp(restColor, sungColor, .42f);
        float readingAlpha = alpha * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.5f, 1f, progress));
        Paint(hudReading, hudReadingOutline, hudReadingSweep, position, timed, tint, readingAlpha);
    }

    private void MoveHudRow(Text label, Text outline, Vector2 position, Vector3 scale)
    {
        label.rectTransform.anchoredPosition = position;
        label.rectTransform.localScale = scale;
        if (outline == null) return;
        outline.rectTransform.anchoredPosition = position;
        outline.rectTransform.localScale = scale;
    }

    private string HudReadingText(DataDictionary row)
    {
        DataToken token;
        if (!row.TryGetValue("reading", TokenType.String, out token)) return "";
        string reading = token.String;
        return reading.Length <= 512 && !string.IsNullOrWhiteSpace(reading) ? reading : "";
    }

    private void Prepare(DataList data)
    {
        source = data; rows = new DataList(); lastTime = -1f;
        // Keep the source sentence, word offsets and timestamps together.
        // The viewport scrolls over long sentences without creating new cues.
        for (int i = 0; i < data.Count; i++)
        {
            if (data[i].TokenType != TokenType.DataDictionary) continue;
            DataDictionary row = data[i].DataDictionary;
            if (!string.IsNullOrWhiteSpace(TextValue(row))) rows.Add(row);
        }
    }

    private void Draw(int index, int time, Text label, Text outline, EmoKtvLyricSweep sweep, float alpha, bool animate)
    {
        if (index < 0 || index >= rows.Count)
        { SetText(label, outline, "", fontSize); Paint(label, outline, sweep, 0f, false, restColor, 1f); return; }
        DataDictionary row = rows[index].DataDictionary;
        string text = TextValue(row);
        SetText(label, outline, text, fontSize);
        DataList words = Words(row);
        if (words == null || words.Count == 0)
        {
            Paint(label, outline, sweep, 0f, false, time >= Number(row, "time") ? sungColor : upcomingColor, alpha);
            int duration = Number(row, "end") - Number(row, "time");
            float fraction = duration <= 0 ? 0f : Mathf.Clamp01((time - Number(row, "time") - 800f) / Mathf.Max(1f, duration - 1600f));
            ScrollLine(label, outline, sweep, fraction, false);
            return;
        }
        float position = WordPosition(words, time, text.Length, animate);
        if (position >= 0f)
            Paint(label, outline, sweep, position, true, time >= Number(row, "time") ? restColor : upcomingColor, alpha);
        ScrollLine(label, outline, sweep, position, true);
    }

    private float WordPosition(DataList words, int time, int length, bool animate)
    {
        int lo = 0, hi = words.Count - 1, active = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (words[mid].TokenType != TokenType.DataList || words[mid].DataList.Count < 3) return -1f;
            if (Item(words[mid].DataList, 0) <= time) { active = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        float position = 0f;
        if (active >= 0)
        {
            DataList word = words[active].DataList;
            int end = Mathf.Clamp(Item(word, 2), 0, length), begin = 0;
            if (active > 0)
            {
                DataToken previous = words[active - 1];
                if (previous.TokenType != TokenType.DataList || previous.DataList.Count < 3) return -1f;
                begin = Mathf.Clamp(Item(previous.DataList, 2), 0, end);
            }
            int start = Item(word, 0), duration = Item(word, 1);
            if (active + 1 < words.Count)
            {
                DataToken next = words[active + 1];
                if (next.TokenType != TokenType.DataList || next.DataList.Count < 3) return -1f;
                duration = Mathf.Min(duration, Mathf.Max(0, Item(next.DataList, 0) - start));
            }
            float fraction = duration <= 0 || !animate ? 1f : Mathf.Clamp01((time - start) / (float)duration);
            position = begin + (end - begin) * fraction;
        }
        return position;
    }

    private void SetText(Text label, Text outline, string text, int size)
    {
        if (label == null) return;
        string singleLine = text.Replace('\n', ' ').Replace('\r', ' ');
        int slot = label == upper ? 0 : 1;
        bool scrolling = scrollLongLines && (label == upper || label == lower);
        if (scrolling && !scrollReady[slot])
        {
            scrollHomes[slot] = label.rectTransform.anchoredPosition;
            scrollViewportWidths[slot] = label.rectTransform.rect.width;
            scrollAlignments[slot] = (int)label.alignment;
            scrollReady[slot] = true;
        }
        if (label.text != singleLine || (scrolling && scrollTexts[slot] != singleLine))
        {
            label.text = singleLine;
            label.fontSize = size;
            if (scrolling)
            {
                label.resizeTextForBestFit = false;
                label.horizontalOverflow = HorizontalWrapMode.Overflow;
                label.verticalOverflow = VerticalWrapMode.Overflow;
                scrollTexts[slot] = singleLine;
                scrollWidths[slot] = label.preferredWidth;
                label.alignment = scrollWidths[slot] > scrollViewportWidths[slot]
                    ? TextAnchor.MiddleLeft : (TextAnchor)scrollAlignments[slot];
                // RectMask2D culls against the content rectangle, not overflow glyphs.
                // Keep that rectangle as wide as the sentence while its parent stays fixed.
                Vector2 contentSize = label.rectTransform.sizeDelta;
                contentSize.x = Mathf.Max(scrollViewportWidths[slot], scrollWidths[slot]);
                label.rectTransform.sizeDelta = contentSize;
                // Rebuild a replacement sentence inside the viewport before sweeping.
                label.rectTransform.anchoredPosition = scrollHomes[slot];
                if (outline != null) outline.rectTransform.anchoredPosition = scrollHomes[slot];
            }
            else
            {
                float width = label.preferredWidth;
                if (width > label.rectTransform.rect.width && width > 0f)
                    label.fontSize = Mathf.Max(8, Mathf.FloorToInt(size * label.rectTransform.rect.width / width));
            }
        }
        if (outline != null)
        {
            outline.text = label.text; outline.fontSize = label.fontSize;
            outline.alignment = label.alignment;
            if (scrolling)
            {
                outline.rectTransform.sizeDelta = label.rectTransform.sizeDelta;
                outline.resizeTextForBestFit = false;
                outline.horizontalOverflow = HorizontalWrapMode.Overflow;
                outline.verticalOverflow = VerticalWrapMode.Overflow;
            }
        }
    }

    private void ScrollLine(Text label, Text outline, EmoKtvLyricSweep sweep, float position, bool timed)
    {
        if (!scrollLongLines || label == null) return;
        int slot = label == upper ? 0 : 1;
        if (!scrollReady[slot]) return;
        float width = scrollViewportWidths[slot];
        float overflow = Mathf.Max(0f, scrollWidths[slot] - width);
        float offset = 0f;
        if (overflow > 0f)
        {
            // Follow the actual glyph edge, rather than assuming equal-width letters.
            // Media-time positions make pause and arbitrary seeks deterministic.
            float edge = timed && sweep != null ? sweep.CharacterX(position) - label.rectTransform.rect.xMin : position * scrollWidths[slot];
            offset = Mathf.Clamp(timed ? edge - width * .58f : edge, 0f, overflow);
        }
        Vector2 home = scrollHomes[slot];
        home.x -= offset;
        label.rectTransform.anchoredPosition = home;
        if (outline != null) outline.rectTransform.anchoredPosition = home;
        if (sweep != null) sweep.RefreshTransform();
    }

    private void Paint(Text label, Text outline, EmoKtvLyricSweep sweep, float position, bool timed, Color color, float alpha)
    {
        if (label == null) return;
        color.a *= Mathf.Clamp01(alpha); label.color = color;
        if (outline != null) outline.color = new Color(.025f, .018f, .035f, Mathf.Clamp01(alpha));
        if (sweep != null) sweep.ApplySweep(position, sungColor, timed);
    }

    private DataList Words(DataDictionary row)
    {
        return Track(row, "words");
    }

    private DataList Track(DataDictionary row, string key)
    {
        DataToken value;
        return row.TryGetValue(key, TokenType.DataList, out value) ? value.DataList : null;
    }
    private string TextValue(DataDictionary row)
    {
        DataToken value;
        return row.TryGetValue("text", TokenType.String, out value) ? value.String : "";
    }
    private int Number(DataDictionary row, string key)
    {
        DataToken value;
        if (!row.TryGetValue(key, out value)) return 0;
        return value.TokenType == TokenType.Double ? (int)value.Double : value.TokenType == TokenType.Int ? value.Int : 0;
    }
    private int Item(DataList list, int index)
    {
        DataToken value = list[index];
        return value.TokenType == TokenType.Double ? (int)value.Double : value.TokenType == TokenType.Int ? value.Int : 0;
    }
    private int TimedEnd(DataDictionary row)
    {
        DataList words = Words(row);
        if (words == null || words.Count == 0) return -1;
        DataToken value = words[words.Count - 1];
        if (value.TokenType != TokenType.DataList || value.DataList.Count < 3) return -1;
        return Item(value.DataList, 0) + Mathf.Max(0, Item(value.DataList, 1));
    }
}
