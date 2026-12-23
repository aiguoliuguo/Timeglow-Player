using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.SDK3.Components;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvSearchInput : UdonSharpBehaviour
{
    public const string NativeInputHint = "保留前面内容，在箭头后输入或粘贴 →";
    public EmoKtvLibrary library;
    public VRCUrlInputField field;
    public bool useInternalKeyboard;
    public VRCUrl prefix, focusSeed;
    public GameObject emptyHint;
    public UnityEngine.UI.Text display;
    public TMPro.TMP_Text keywordLabel;
    public bool inputActive = true;
    public int inputLimit = 160;
    public string Keyword = "";
    public VRCUrl CurrentUrl;
    private VRCUrl focusValue;
    private bool focusing, restoring, blockedEdit;
    private int finishFocusFrame;
    private Color keywordSelectionColor;
    private bool selectionColorCached;

    private void Start() { ResetInput(); }

    public void ResetInput()
    {
        restoring = true;
        focusing = false;
        blockedEdit = false;
        CurrentUrl = focusValue = prefix;
        if (field != null) field.SetUrl(prefix);
        Keyword = "";
        SetKeywordVisible(false);
        if (emptyHint != null) emptyHint.SetActive(true);
        restoring = false;
        if (library != null) library.ClearInputEditHint();
    }

    public void SetInputActive(bool active)
    {
        // Native fields may emit value/end-edit callbacks while being enabled.
        // Restore the last accepted URL inside the same guarded transition.
        restoring = true;
        inputActive = active && !useInternalKeyboard && field != null;
        if (field != null) field.gameObject.SetActive(inputActive);
        if (inputActive && !VRCUrl.IsNullOrEmpty(CurrentUrl)) field.SetUrl(CurrentUrl);
        restoring = false;
    }

    public void PrepareFocus()
    {
        if (!inputActive || restoring || library == null || library.searchAdapter != this || focusing) return;
        if (blockedEdit || VRCUrl.IsNullOrEmpty(CurrentUrl)) ResetInput();
        focusValue = CurrentUrl;
        focusing = true;
        finishFocusFrame = Time.frameCount + 3;
        // Re-enter focus so clearing an already focused field follows the same path.
        field.DeactivateInputField();
        field.SetUrl(focusSeed);
        field.ActivateInputField();
        SendCustomEventDelayedFrames(nameof(FinishFocus), 3);
    }

    public void FinishFocus()
    {
        if (!focusing) return;
        if (!inputActive) { focusing = false; return; }
        if (Time.frameCount < finishFocusFrame)
        {
            SendCustomEventDelayedFrames(nameof(FinishFocus), 1);
            return;
        }
        // Shortening the focused seed collapses the selection at the end.
        // Both URLs already exist; this never constructs a URL in Udon.
        field.SetUrl(focusValue);
        focusing = false;
        ValueChanged();
    }

    public void ValueChanged()
    {
        if (!inputActive || focusing || restoring) return;
        VRCUrl value = field.GetUrl();
        string address = value.Get();
        string head = prefix.Get();
        bool wasFocused = field.isFocused;
        if (address.Trim() == "")
        {
            ResetInput();
            // First activation may clear the native field before the user edits it.
            if (wasFocused) PrepareFocus();
            return;
        }
        if (!address.StartsWith(head) || address.Length - head.Length > inputLimit)
        {
            // Restore a valid URL without locking all future edits behind Reset.
            blockedEdit = false;
            restoring = true;
            field.SetUrl(CurrentUrl);
            restoring = false;
            if (wasFocused)
            {
                if (address.StartsWith(head)) library.InputLengthHint();
                else library.InputEditHint();
                PrepareFocus();
            }
            return;
        }
        blockedEdit = false;
        CurrentUrl = value;
        Keyword = address.Substring(head.Length);
        SetKeywordVisible(Keyword.Trim().Length > 0);
        if (emptyHint != null) emptyHint.SetActive(Keyword.Length == 0);
        if (library != null) library.ClearInputEditHint();
    }

    private void SetKeywordVisible(bool visible)
    {
        // The hidden URL prefix must never highlight the empty placeholder.
        if (field == null) return;
        if (!selectionColorCached)
        {
            keywordSelectionColor = field.selectionColor;
            selectionColorCached = true;
        }
        Color selection = keywordSelectionColor;
        if (!visible) selection.a = 0f;
        field.selectionColor = selection;
        // Render only the keyword in a separate label; native selection stays in bounds.
        Color color = field.textComponent.color;
        color.a = 0f;
        field.textComponent.color = color;
        if (display != null) display.text = visible ? Keyword : "";
        if (keywordLabel != null)
        {
            string text = visible ? Keyword : "";
            if (keywordLabel.text != text)
            {
                var ui = keywordLabel.GetComponent<TMPro.TextMeshProUGUI>();
                if (ui != null && ui.textInfo != null) ui.textInfo.ClearMeshInfo(true);
                keywordLabel.text = text;
                if (ui != null) ui.ForceMeshUpdate(true, true);
            }
        }
    }

    public void Submit()
    {
        if (!inputActive || restoring || library == null || library.searchAdapter != this || focusing) return;
        ValueChanged();
        if (blockedEdit || focusing) return;
        library.SubmitSearch();
    }
}

