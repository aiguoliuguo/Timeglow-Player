namespace EmoHome888
{
using TMPro;
using UdonSharp;
using UnityEngine;
using UnityEngine.UI;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvKeyboard : UdonSharpBehaviour
{
    public GameObject view;
    public EmoKtvImeComposer composer;
    public EmoKtvImeDictionary[] dictionaries;
    public RectTransform keyArea;
    public float[] asciiAdvances;
    public TMP_Text modeLabel;
    public TMP_Text spaceLabel;
    public TMP_Text confirmLabel;
    public TMP_Text numberLabel;
    public GameObject languageMenu;
    public GameObject retryButton;
    public Button previousButton;
    public Button nextButton;
    public RectTransform candidateArea;
    public Button[] candidateButtons;
    public TMP_Text[] candidateLabels;
    public Button[] keyButtons;
    public TMP_Text[] keyLabels;
    public Image backspaceIcon;
    [HideInInspector] public TMP_InputField targetInput;
    [HideInInspector] public UdonSharpBehaviour submitTarget;
    [HideInInspector] public int inputMode;
    private string[] modeShort = { "拼", "注", "En", "あ", "한" };
    private string[] convertNames = { "转换", "變換", "確認原文", "変換", "입력확정" };
    private string[] confirmNames = { "确定", "確定", "Done", "確定", "확정" };
    private string[] keyValues = new string[42];
    private string[] choices = new string[84];
    private int[] choiceConsumed = new int[84];
    private float[] choiceWidths = new float[84];
    private int choiceCount;
    private int page;
    private int[] pageStarts = new int[85];
    private int pageCount;
    private bool shifted;
    private bool numbers;
    private bool initialized;
    private int context = -1;
    private string[] contextRaw = new string[20];
    private int cursorStart;
    private int cursorEnd;
    private bool pendingConversion;
    private string pendingConversionQuery = "";
    private Vector3 homePosition;
    private Quaternion homeRotation;
    private Vector3 homeScale;

    private void Start()
    {
        Initialize();
    }

    public void Initialize()
    {
        if (initialized) return;
        initialized = true;
#if UNITY_EDITOR && !COMPILER_UDONSHARP
        if (!Application.isPlaying) initialized = false;
#endif
        homePosition = transform.localPosition;
        homeRotation = transform.localRotation;
        homeScale = transform.localScale;
        composer.SetInput(inputMode, "");
        BuildKeys();
        RefreshView();
    }

    public bool IsVisible()
    {
        return view != null && view.activeSelf;
    }

    public string GetComposition()
    {
        return composer == null ? "" : composer.raw;
    }

    public string GetDisplay()
    {
        return composer == null ? "" : composer.Display();
    }

    public int GetInputMode()
    {
        return inputMode;
    }

    public void OpenForInput(TMP_InputField target, UdonSharpBehaviour receiver, int mode, string raw, int inputContext)
    {
        if (submitTarget != null && submitTarget != receiver) submitTarget.SendCustomEvent("DismissInternalKeyboard");
        pendingConversion = false;
        Initialize();
        if (context >= 0) contextRaw[context * 5 + inputMode] = composer.raw;
        context = Mathf.Clamp(inputContext, 0, 3);
        targetInput = target;
        submitTarget = receiver;
        inputMode = Mathf.Clamp(mode, 0, 4);
        composer.SetInput(inputMode, raw);
        contextRaw[context * 5 + inputMode] = composer.raw;
        cursorStart = target == null ? 0 : target.text.Length;
        cursorEnd = cursorStart;
        numbers = false;
        shifted = false;
        view.SetActive(true);
        languageMenu.SetActive(false);
        BuildKeys();
        RefreshCandidates();
        dictionaries[inputMode].EnsureLoaded();
    }

    public void Close()
    {
        pendingConversion = false;
        if (context >= 0) contextRaw[context * 5 + inputMode] = composer.raw;
        if (view != null) view.SetActive(false);
        if (languageMenu != null) languageMenu.SetActive(false);
    }

    public void Show()
    {
        if (view != null) view.SetActive(true);
        RefreshView();
        dictionaries[inputMode].EnsureLoaded();
    }

    public void ClosePressed()
    {
        if (submitTarget != null) submitTarget.SendCustomEvent("DismissInternalKeyboard");
        else Close();
    }

    public void DockTo(RectTransform anchor)
    {
        if (anchor == null) { RestoreHome(); return; }
        Vector3[] corners = new Vector3[4];
        anchor.GetWorldCorners(corners);
        float width = Mathf.Clamp(Vector3.Distance(corners[0], corners[3]), .55f, .95f);
        float parentScale = transform.parent == null ? 1f : Mathf.Abs(transform.parent.lossyScale.x);
        float scale = width / 980f / Mathf.Max(.000001f, parentScale);
        transform.localScale = Vector3.one * scale;
        transform.rotation = anchor.rotation;
        Vector3 bottom = (corners[0] + corners[3]) * .5f;
        transform.position = bottom - anchor.up * (width * 560f / 980f * .5f + .015f) - anchor.forward * .012f;
    }

    public void RestoreHome()
    {
        transform.localPosition = homePosition;
        transform.localRotation = homeRotation;
        transform.localScale = homeScale;
    }

    public void ClearComposition()
    {
        pendingConversion = false;
        composer.SetInput(inputMode, "");
        if (context >= 0) contextRaw[context * 5 + inputMode] = "";
        page = 0;
        RefreshCandidates();
    }

    public void ClearContext(int inputContext)
    {
        if (inputContext < 0 || inputContext > 3) return;
        for (int i = 0; i < 5; i++) contextRaw[inputContext * 5 + i] = "";
        if (context == inputContext) ClearComposition();
    }

    public void DictionaryLoaded(EmoKtvImeDictionary dictionary)
    {
        if (dictionary == dictionaries[inputMode]) RefreshCandidates();
    }

    public void CandidatesChanged(EmoKtvImeDictionary dictionary)
    {
        if (dictionary != dictionaries[inputMode] || dictionary.query != composer.Normalized()) return;
        CollectCandidates();
        RefreshView();
        if (pendingConversion && !dictionary.querying && pendingConversionQuery == dictionary.query)
            SendCustomEventDelayedFrames(nameof(CommitPendingConversion), 1);
    }

    private void RefreshCandidates()
    {
        page = 0;
        string normalized = composer.Normalized();
        var dictionary = dictionaries[inputMode];
        if (dictionary.query != normalized) dictionary.Query(normalized);
        CollectCandidates();
        RefreshView();
    }

    private void AddChoice(string value, int count)
    {
        if (string.IsNullOrEmpty(value) || choiceCount >= choices.Length) return;
        for (int i = 0; i < choiceCount; i++) if (choices[i] == value) return;
        choices[choiceCount] = value;
        choiceConsumed[choiceCount++] = count;
    }

    private string EnglishCase(string value)
    {
        string raw = composer.raw;
        if (raw != raw.ToLowerInvariant() && raw == raw.ToUpperInvariant()) return value.ToUpperInvariant();
        if (raw.Length > 0 && raw[0] >= 'A' && raw[0] <= 'Z') return value.Substring(0, 1).ToUpperInvariant() + value.Substring(1);
        return value;
    }

    private void CollectCandidates()
    {
        choiceCount = 0;
        string normalized = composer.Normalized();
        if (normalized == "") return;
        var dictionary = dictionaries[inputMode];
        string display = composer.Display();
        bool available = dictionary.ready && dictionary.query == normalized;
        bool rawAdded = false;
        for (int i = 0; available && i < dictionary.resultCount; i++)
        {
            string word = dictionary.words[i];
            int count = dictionary.consumed[i];
            if (inputMode == 2)
            {
                if (!word.ToLowerInvariant().StartsWith(normalized)) continue;
                word = EnglishCase(word);
                count = normalized.Length;
            }
            if (inputMode == 4) count = normalized.Length;
            AddChoice(word, count);
            if (inputMode == 3 && !rawAdded)
            {
                AddChoice(display, normalized.Length);
                AddChoice(composer.Katakana(display), normalized.Length);
                rawAdded = true;
            }
            if (choiceCount == 8 && !rawAdded)
            {
                AddChoice(inputMode == 1 ? normalized : display, normalized.Length);
                rawAdded = true;
            }
        }
        if (available || inputMode == 3 || inputMode == 4)
        {
            AddChoice(inputMode == 1 ? normalized : display, normalized.Length);
            if (inputMode == 3) AddChoice(composer.Katakana(display), normalized.Length);
        }
    }

    private void RefreshView()
    {
        if (composer == null) return;
        SetLabel(modeLabel, modeShort[inputMode]);
        SetLabel(confirmLabel, confirmNames[inputMode]);
        SetLabel(numberLabel, numbers ? (inputMode == 3 ? "かな" : inputMode == 4 ? "가" : "ABC") : "123");
        SetLabel(spaceLabel, choiceCount > 0 ? convertNames[inputMode] : "space");
        var dictionary = dictionaries[inputMode];
        retryButton.SetActive(!dictionary.ready && !dictionary.loading && dictionary.error != "");
        DrawCandidates();
        if (submitTarget != null) submitTarget.SendCustomEvent("RefreshKeyboardComposition");
    }

    private void DrawCandidates()
    {
        float width = candidateArea.rect.width;
        pageCount = 1;
        pageStarts[0] = 0;
        float used = 0f;
        int count = 0;
        for (int i = 0; i < choiceCount; i++)
        {
            choiceWidths[i] = Mathf.Clamp(Measure(choices[i], candidateLabels[0].fontSize) + 38f, 52f, width);
            if (count > 0 && (used + 10f + choiceWidths[i] > width || count >= candidateButtons.Length))
            {
                pageStarts[pageCount++] = i;
                used = 0f; count = 0;
            }
            used += (count > 0 ? 10f : 0f) + choiceWidths[i];
            count++;
        }
        pageStarts[pageCount] = choiceCount;
        page = Mathf.Clamp(page, 0, pageCount - 1);
        int start = pageStarts[page];
        int end = pageStarts[page + 1];
        float x = 0f;
        for (int i = 0; i < candidateButtons.Length; i++)
        {
            int index = start + i;
            candidateButtons[i].gameObject.SetActive(index < end);
            if (index >= end) continue;
            float size = choiceWidths[index];
            var rect = (RectTransform)candidateButtons[i].transform;
            rect.sizeDelta = new Vector2(size, 54f);
            rect.anchoredPosition = new Vector2(x + size * .5f, 0f);
            SetLabel(candidateLabels[i], choices[index]);
            x += size + 10f;
        }
        previousButton.interactable = page > 0;
        nextButton.interactable = page + 1 < pageCount;
    }

    private float Measure(string text, float size)
    {
        float width = 0f;
        for (int i = 0; i < text.Length; i++)
        {
            int code = text[i];
            if (code >= 0xdc00 && code <= 0xdfff) continue;
            width += code < 128 && asciiAdvances != null && asciiAdvances.Length > code ? asciiAdvances[code] : code >= 0xd800 && code <= 0xdbff ? 1.2f : 1f;
        }
        return width * size;
    }

    private void SetLabel(TMP_Text label, string text)
    {
        if (label.text == text) return;
        // TMP can retain vertices in an empty primary mesh after switching to a fallback font.
        var uiLabel = label.GetComponent<TextMeshProUGUI>();
        if (uiLabel != null && uiLabel.textInfo != null) uiLabel.textInfo.ClearMeshInfo(true);
        label.text = text;
        if (uiLabel != null) uiLabel.ForceMeshUpdate(true, true);
    }

    private void InsertTarget(string text)
    {
        if (targetInput == null) return;
        int start = Mathf.Clamp(cursorStart, 0, targetInput.text.Length);
        int end = Mathf.Clamp(cursorEnd, start, targetInput.text.Length);
        targetInput.text = targetInput.text.Substring(0, start) + text + targetInput.text.Substring(end);
        cursorStart = start + text.Length;
        cursorEnd = cursorStart;
    }

    private void SelectChoice(int localIndex)
    {
        pendingConversion = false;
        int index = pageStarts[page] + localIndex;
        if (index >= choiceCount || index >= pageStarts[page + 1]) return;
        InsertTarget(choices[index]);
        composer.Consume(choiceConsumed[index]);
        RefreshCandidates();
    }

    private void CommitRaw()
    {
        InsertTarget(composer.Display());
        composer.SetInput(inputMode, "");
    }

    private void InsertKey(string value)
    {
        pendingConversion = false;
        string lower = value.ToLowerInvariant();
        bool letter = value.Length == 1 && "abcdefghijklmnopqrstuvwxyzü'’".Contains(lower);
        bool phonetic = inputMode == 1 && value.Length == 1 && "1qaz2wsxedcrfv5tgbyhnujm8ik,9ol.0p;/-6347ㄅㄆㄇㄈㄉㄊㄋㄌㄍㄎㄏㄐㄑㄒㄓㄔㄕㄖㄗㄘㄙㄧㄨㄩㄚㄛㄜㄝㄞㄟㄠㄡㄢㄣㄤㄥㄦˊˇˋ˙".Contains(lower);
        if (!numbers && (letter || phonetic || inputMode == 3 && value == "-")) composer.Append(value);
        else
        {
            if (inputMode == 2 || inputMode == 4) CommitRaw();
            else if (composer.raw != "" && choiceCount > 0) SelectChoice(0);
            else if (composer.raw != "") CommitRaw();
            InsertTarget(value);
        }
    }

    public void CaptureCursor()
    {
        if (targetInput == null) return;
        cursorStart = targetInput.text.Length;
        cursorEnd = cursorStart;
    }

    public void SpacePressed()
    {
        if (inputMode == 2 || inputMode == 4) { CommitRaw(); InsertTarget(" "); }
        else if (composer.raw == "") InsertTarget(" ");
        else
        {
            composer.FinishSyllable();
            RefreshCandidates();
            if (dictionaries[inputMode].querying)
            {
                pendingConversion = true;
                pendingConversionQuery = composer.Normalized();
                return;
            }
            if (choiceCount > 0) SelectChoice(0);
        }
        RefreshCandidates();
    }

    public void ConfirmPressed()
    {
        if (inputMode == 2 || inputMode == 4) CommitRaw();
        if (composer.raw != "") { SpacePressed(); return; }
        RefreshCandidates();
        if (submitTarget != null) submitTarget.SendCustomEvent("SubmitInternalKeyboard");
    }

    public void BackspacePressed()
    {
        pendingConversion = false;
        if (composer.raw != "") composer.Backspace();
        else if (targetInput != null)
        {
            if (cursorStart == cursorEnd && cursorStart > 0)
            {
                cursorStart--;
                int code = targetInput.text[cursorStart];
                if (code >= 0xdc00 && code <= 0xdfff && cursorStart > 0) cursorStart--;
            }
            InsertTarget("");
        }
        RefreshCandidates();
    }

    private void SetMode(int mode)
    {
        pendingConversion = false;
        if (context >= 0) contextRaw[context * 5 + inputMode] = composer.raw;
        inputMode = mode;
        shifted = false; numbers = false;
        composer.SetInput(mode, context < 0 ? "" : contextRaw[context * 5 + mode]);
        languageMenu.SetActive(false);
        BuildKeys();
        dictionaries[mode].EnsureLoaded();
        RefreshCandidates();
    }

    public void CommitPendingConversion()
    {
        if (!pendingConversion || composer.Normalized() != pendingConversionQuery ||
            dictionaries[inputMode].querying || !IsVisible()) return;
        pendingConversion = false;
        if (choiceCount > 0) SelectChoice(0);
        RefreshCandidates();
    }

    public void UsePinyin() { SetMode(0); }
    public void UseZhuyin() { SetMode(1); }
    public void UseEnglish() { SetMode(2); }
    public void UseJapanese() { SetMode(3); }
    public void UseKorean() { SetMode(4); }
    public void ToggleLanguage() { languageMenu.SetActive(!languageMenu.activeSelf); }
    public void RetryDictionary() { dictionaries[inputMode].EnsureLoaded(); RefreshView(); }
    public void PreviousPage() { page = Mathf.Max(0, page - 1); DrawCandidates(); }
    public void NextPage() { page = Mathf.Min(pageCount - 1, page + 1); DrawCandidates(); }
    public void ToggleNumbers() { numbers = !numbers; BuildKeys(); RefreshView(); }

    private void BuildKeys()
    {
        if (keyButtons == null || keyArea == null) return;
        bool zhuyin = !numbers && inputMode == 1;
        string[] rows;
        if (numbers) rows = new string[] { "1234567890", "-/:;()￥&@\"", ".,?!'#+=%" };
        else if (zhuyin) rows = new string[] { "ㄅㄉˇˋㄓˊ˙ㄚㄞㄢㄦ", "ㄆㄊㄍㄐㄔㄗㄧㄛㄟㄣ", "ㄇㄋㄎㄑㄕㄘㄨㄜㄠㄤ", "ㄈㄌㄏㄒㄖㄙㄩㄝㄡㄥ" };
        else rows = new string[] { "qwertyuiop", "asdfghjkl", "zxcvbnm" };
        int pool = 0;
        float available = keyArea.rect.width;
        float keyHeight = zhuyin ? (keyArea.rect.height - 24f) / 4f : 73f;
        float rowPitch = zhuyin ? keyHeight + 8f : 86f;
        for (int row = 0; row < rows.Length; row++)
        {
            bool lastRow = row == rows.Length - 1;
            bool latinLast = !numbers && !zhuyin && lastRow;
            int count = rows[row].Length + (lastRow ? 1 : 0) + (latinLast ? 1 : 0);
            float indent = !numbers && !zhuyin && row == 1 ? available * .05f : 0f;
            float rowWidth = available - indent * 2f;
            float width = zhuyin ? (available - 70f) / 11f : (rowWidth - (count - 1) * 7f) / count;
            if (zhuyin)
            {
                float unused = available - (count * width + (count - 1) * 7f);
                indent = unused * (row == 1 ? 1f / 3f : row == 2 ? 2f / 3f : .5f);
            }
            for (int column = 0; column < count; column++)
            {
                bool back = lastRow && column == count - 1;
                bool shift = latinLast && column == 0;
                int index = column - (latinLast ? 1 : 0);
                string value = back ? "__back" : shift ? "__shift" : rows[row][index].ToString();
                if (shifted && !numbers && !zhuyin && !shift && !back) value = value.ToUpperInvariant();
                keyValues[pool] = value;
                SetLabel(keyLabels[pool], back ? "" : shift ? "⇧" : composer.KeyLabel(value));
                if (back && backspaceIcon != null)
                {
                    backspaceIcon.transform.SetParent(keyButtons[pool].transform, false);
                }
                keyButtons[pool].gameObject.SetActive(true);
                var rect = (RectTransform)keyButtons[pool].transform;
                rect.sizeDelta = new Vector2(width, keyHeight);
                rect.anchoredPosition = new Vector2(indent + width * .5f + column * (width + 7f), -keyHeight * .5f - row * rowPitch);
                pool++;
            }
        }
        for (int i = pool; i < keyButtons.Length; i++) keyButtons[i].gameObject.SetActive(false);
    }

    private void PressKey(int index)
    {
        string value = keyValues[index];
        if (value == "__back") { BackspacePressed(); return; }
        if (value == "__shift") { shifted = !shifted; BuildKeys(); return; }
        InsertKey(value);
        RefreshCandidates();
    }

    public void SelectCandidate0() { SelectChoice(0); }
    public void SelectCandidate1() { SelectChoice(1); }
    public void SelectCandidate2() { SelectChoice(2); }
    public void SelectCandidate3() { SelectChoice(3); }
    public void SelectCandidate4() { SelectChoice(4); }
    public void SelectCandidate5() { SelectChoice(5); }
    public void SelectCandidate6() { SelectChoice(6); }
    public void SelectCandidate7() { SelectChoice(7); }
    public void SelectCandidate8() { SelectChoice(8); }
    public void PressKey0() { PressKey(0); }
    public void PressKey1() { PressKey(1); }
    public void PressKey2() { PressKey(2); }
    public void PressKey3() { PressKey(3); }
    public void PressKey4() { PressKey(4); }
    public void PressKey5() { PressKey(5); }
    public void PressKey6() { PressKey(6); }
    public void PressKey7() { PressKey(7); }
    public void PressKey8() { PressKey(8); }
    public void PressKey9() { PressKey(9); }
    public void PressKey10() { PressKey(10); }
    public void PressKey11() { PressKey(11); }
    public void PressKey12() { PressKey(12); }
    public void PressKey13() { PressKey(13); }
    public void PressKey14() { PressKey(14); }
    public void PressKey15() { PressKey(15); }
    public void PressKey16() { PressKey(16); }
    public void PressKey17() { PressKey(17); }
    public void PressKey18() { PressKey(18); }
    public void PressKey19() { PressKey(19); }
    public void PressKey20() { PressKey(20); }
    public void PressKey21() { PressKey(21); }
    public void PressKey22() { PressKey(22); }
    public void PressKey23() { PressKey(23); }
    public void PressKey24() { PressKey(24); }
    public void PressKey25() { PressKey(25); }
    public void PressKey26() { PressKey(26); }
    public void PressKey27() { PressKey(27); }
    public void PressKey28() { PressKey(28); }
    public void PressKey29() { PressKey(29); }
    public void PressKey30() { PressKey(30); }
    public void PressKey31() { PressKey(31); }
    public void PressKey32() { PressKey(32); }
    public void PressKey33() { PressKey(33); }
    public void PressKey34() { PressKey(34); }
    public void PressKey35() { PressKey(35); }
    public void PressKey36() { PressKey(36); }
    public void PressKey37() { PressKey(37); }
    public void PressKey38() { PressKey(38); }
    public void PressKey39() { PressKey(39); }
    public void PressKey40() { PressKey(40); }
    public void PressKey41() { PressKey(41); }
}

}
