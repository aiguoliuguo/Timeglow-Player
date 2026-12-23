using TMPro;
using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Components;
using VRC.SDK3.Data;
using VRC.SDK3.Image;
using VRC.SDK3.StringLoading;
using VRC.SDKBase;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvBiliBrowser : UdonSharpBehaviour
{
    private const int Video = 0, Author = 1, Link = 2, Favorite = 3, Creator = 4, Direct = 5, Ranking = 6;
    public const int RankingCount = 100, RankingAtlasSlots = 512;
    public const int SearchPageSize = 20;
    public const int CollectionSlotCount = 8192, CollectionRowCount = 8;
    private const int CollectionRowPitch = 46;
    private const int CreatorPageSize = 30, ActionsPerPage = SearchPageSize + 2;
    private const int MaxParts = 200, PartsPageSize = 5;
    private const int RowPitch = 96, RowHeight = 86;
    private const int ListRowPitch = 90, ListRowHeight = 82;
    private const float OpenDuration = .18f, CloseDuration = .14f;
    private const float AtlasMaxAge = 100f, RequestTimeout = 20f;
    public EmoKtvLanguage localization;
    public EmoKtvLibrary library;
    public EmoKtvSessionController session;
    public EmoKtv888MediaPanel room888;
    public EmoKtvBiliBrowser sharedUrlConfig;
    public EmoKtvRequestCoordinator requests;
    public EmoKtvBiliReply replyTemplate;
    public VRCUrl[] prefixes, pageActions, atlasUrls, creatorPrefixes;
    public VRCUrl[] rankingAtlasUrls;
    public VRCUrlInputField field;
    public Text inputText;
    public GameObject overlay, tabBar, searchKinds, inputArea, pageBar, selectPage, creatorBack;
    public CanvasGroup[] modeContentGroups;
    public TMP_Text heading, inputLabel, listTitle, pageText, statusText, submitText;
    public Button submitButton, previousButton, nextButton;
    public Button rankingTab;
    public Button[] entryButtons;
    public TMP_Text[] entryLabels;
    public Button[] tabButtons, kindButtons, checks, actions;
    public GameObject[] rows, coverFrames;
    public ScrollRect rowScroll;
    public RectTransform rowContent;
    public GameObject rowScrollbar;
    public RawImage[] covers;
    public TMP_Text[] titles, details, checkText, actionText;
    public Image[] rowImages;
    public Button[] favoriteButtons;
    public TMP_Text[] favoriteLabels;
    public Color rowColor, selectedColor;
    public VRCUrl[] collectionUrls;
    public TMP_InputField collectionSearch;
    public Button collectionToggle, collectionReset;
    public TMP_Text collectionPlaceholder, collectionToggleText, collectionResetText, collectionTitle,
                    collectionCount, collectionEmpty, collectionVideoTitle;
    public RectTransform collectionPicker, collectionContent;
    public ScrollRect collectionScroll;
    public Button[] collectionRows;
    public TMP_Text[] collectionRowTitles, collectionRowMarks;

    private int mode = Video;
    private DataDictionary current, authorPage, pages, selected, selectedOrder;
    private DataDictionary rankingCatalog;
    private DataDictionary sharedRankingSeen;
    private bool sharedRankingStale;
    private int rankingFirst;
    private Texture rankingTexture;
    private IVRCImageDownload rankingAtlas, pendingRankingAtlas;
    private EmoKtvBiliReply rankingReply;
    private string rankingAtlasKey = "", pendingRankingKey = "", requestedRankingKey = "";
    private int pendingRankingToken;
    private float rankingAtlasStarted, rankingAtlasRetryAt;
    private DataList batch, partList;
    private DataList collectionMembers;
    private DataDictionary collectionPages;
    private string collectionName, collectionQuery = "", expectedMember = "";
    private int[] collectionMatches;
    private int collectionMatchCount, collectionFirst = -1;
    private bool collectionOpen;
    private int maxRank, batchAt, ticket;
    private string addingId;
    private float nextAddAt;
    private bool adding, resetting, blockedEdit, submitQueued, waiting, dispatched;
    private string inputAtFocus = "";
    private VRCUrl submitUrl;
    private int resetFrame = -1, submitFrame, listToken, imageToken;
    private float listStarted, imageStarted;
    private string expectedKind, expectedBrowse, expectedAuthor;
    private VRCUrl targetUrl, acceptedUrl;
    private EmoKtvBiliReply listReply, imageReply;
    private VRCImageDownloader downloader;
    private IVRCImageDownload pendingImage;
    private IVRCImageDownload[] atlasCache = new IVRCImageDownload[4];
    private string[] atlasKeys = new string[4];
    private int atlasCursor;
    private CanvasGroup panelGroup;
    private float transition;
    private float modeTransition = 1f;
    private bool closing;

    [Header("Bilibili pinyin search")]
    public HX2xianglong90.HXIME.HXIMEUI pinyinKeyboard;
    public EmoHome888.EmoKtvKeyboard sharedKeyboard;
    private int[] sharedKeyboardModes = new int[3];
    private string[] sharedKeyboardDisplays = new string[3];
    public TMP_InputField pinyinComposition;
    public TMP_InputField pinyinDraft;
    public GameObject pinyinSearchField;
    public TMP_Text pinyinSearchLabel;
    public GameObject pinyinSongField, pinyinCollectionField;
    public TMP_Text pinyinSongLabel, pinyinCollectionLabel;
    public GameObject pinyinCollectionSubmit;
    public TMP_Text inputModeLabel;
    private bool inputModeInitialized;
    private bool vrInputMode = true;
    public Button pinyinSearchButton;
    public TMP_Text pinyinSubmitLabel;
    public GameObject pinyinProgressRow;
    [HideInInspector] public bool centerRoomSearchProgress;
    public RectTransform pinyinProgressFill;
    public TMP_Text pinyinProgressStatus, pinyinProgressCount;
    public Button pinyinSongSubmitButton;
    public TMP_Text pinyinSongSubmitLabel;
    public GameObject pinyinSongProgressRow;
    public RectTransform pinyinSongProgressFill;
    public TMP_Text pinyinSongProgressStatus, pinyinSongProgressCount;
    public Button lobbySongRetryButton;
    public GameObject pinyinCloseButton;
    public EmoKtvKeywordTransport pinyinSearchTransport;

    private const int BiliInput = 0, SongInput = 1, CollectionInput = 2;
    private int pinyinEditingInput = -1;
    private string[] pinyinValues = new string[3];
    private string[] pinyinSavedCompositions = new string[3];
    private bool[] pinyinLanguageSaved = new bool[3];
    private bool[] pinyinChinese = new bool[3];
    private bool pinyinSearchPending;
    private int pinyinConfirmedSegments, pinyinTotalSegments;
    private bool pinyinWaitingForResult;
    private bool nativeSearchPending;
    private bool songProgressActive, songProgressFramed, songProgressWaiting;
    private int songProgressConfirmed, songProgressTotal;
    private float nextProgressTextAt;
    private string pinyinProgressError = "";
    private UdonSharpBehaviour pinyinPreviousSubmitTarget;
    private bool pinyinKeyboardWasActive;
    private bool pinyinCompositionWasInteractable;
    private string pinyinPreviousComposition;
    private TMP_InputField pinyinPreviousTarget;

    public void InitializeInputMode()
    {
        if (sharedKeyboard != null)
        {
            if (!inputModeInitialized || !vrInputMode) { inputModeInitialized = true; vrInputMode = true; ApplyInputMode(); }
            return;
        }
        if (inputModeInitialized || inputModeLabel == null) return;
        var player = Networking.LocalPlayer;
        if (!Utilities.IsValid(player)) return;
        inputModeInitialized = true;
        vrInputMode = player.IsUserInVR();
        ApplyInputMode();
    }

    public void ToggleInputMode()
    {
        if (sharedKeyboard != null) { InitializeInputMode(); OpenPinyinInput(pinyinEditingInput >= 0 ? pinyinEditingInput : overlay.activeSelf ? BiliInput : SongInput); return; }
        InitializeInputMode();
        DismissBiliPinyin();
        inputModeInitialized = true;
        vrInputMode = !vrInputMode;
        submitQueued = false;
        ApplyInputMode();
    }

    public void SeedSongPinyin(string keyword)
    {
        if (PinyinValue(SongInput) != "" || string.IsNullOrEmpty(keyword)) return;
        pinyinValues[SongInput] = keyword;
        RefreshPinyinLabel(SongInput);
    }

    private void ApplyInputMode()
    {
        if (inputModeLabel != null)
            inputModeLabel.text = vrInputMode ? "输入 · VR" : "输入 · PC";
        if (pinyinSongField != null)
        {
            pinyinSongField.SetActive(vrInputMode);
            if (pinyinSongSubmitButton != null) pinyinSongSubmitButton.gameObject.SetActive(vrInputMode);
            if (library != null) library.SetSongInputMode(vrInputMode);
        }
        if (UsesBiliPinyinInput() && PinyinValue(BiliInput) == "" && acceptedUrl != null)
        {
            string prefix = InputPrefix().Get().TrimEnd();
            string address = acceptedUrl.Get();
            if (prefix != "" && address.StartsWith(prefix))
                pinyinValues[BiliInput] = address.Substring(prefix.Length).Trim();
        }
        if (vrInputMode && pinyinCollectionField != null && collectionSearch != null)
        {
            pinyinValues[CollectionInput] = collectionSearch.text;
            RefreshPinyinLabel(CollectionInput);
        }
        ApplyBiliPinyinMode();
        ApplyCollectionInputMode();
        if (overlay.activeSelf) Render();
    }

    private void ApplyCollectionInputMode()
    {
        if (pinyinCollectionField == null || collectionSearch == null) return;
        pinyinCollectionField.SetActive(vrInputMode);
        if (pinyinCollectionSubmit != null) pinyinCollectionSubmit.SetActive(vrInputMode);
        collectionSearch.gameObject.SetActive(!vrInputMode);
    }

    public void OpenSongPinyin() { OpenPinyinInput(SongInput); }
    public void OpenCollectionPinyin() { OpenPinyinInput(CollectionInput); }

    public void SubmitInternalKeyboard()
    {
        if (pinyinEditingInput == BiliInput) SubmitBiliPinyin();
        else if (pinyinEditingInput == SongInput) SubmitSongPinyin();
        else if (pinyinEditingInput == CollectionInput) SubmitCollectionPinyin();
    }

    public void SubmitSongPinyin()
    {
        if (!CanEditPinyin(SongInput) || library == null || !ReadyToSubmitPinyin(SongInput)) return;
        CloseBiliPinyin();
        library.SubmitInternalSearch(PinyinValue(SongInput));
    }

    public void SubmitCollectionPinyin()
    {
        if (!CanEditPinyin(CollectionInput) || !ReadyToSubmitPinyin(CollectionInput)) return;
        CloseBiliPinyin();
        CollectionSearchChanged();
    }

    public void ResetSongPinyin() { ClearPinyinValue(SongInput); }

    private GameObject PinyinField(int input)
    {
        if (input == BiliInput) return pinyinSearchField;
        if (input == SongInput) return pinyinSongField;
        return pinyinCollectionField;
    }

    private bool CanEditPinyin(int input)
    {
        if (sharedKeyboard != null)
        {
            var visibleField = PinyinField(input);
            if (!vrInputMode || visibleField == null || !visibleField.activeInHierarchy || (room888 != null && room888.IsScreenViewOpen())) return false;
            if (room888 == null && library != null && library.panel.screenView != null && library.panel.screenView.activeSelf) return false;
            if (input == BiliInput) return !closing && SupportsBiliPinyin();
            if (input == CollectionInput) return !closing && !waiting && !adding && HasCollection();
            return true;
        }
        var inputField = PinyinField(input);
        if (!vrInputMode || inputField == null || !inputField.activeInHierarchy ||
            (room888 != null && room888.IsScreenViewOpen())) return false;
        if (room888 == null && (!pinyinKeyboard.transform.parent.gameObject.activeInHierarchy ||
            library.panel.screenView != null && library.panel.screenView.activeSelf)) return false;
        if (input == BiliInput) return !closing && SupportsBiliPinyin();
        if (input == CollectionInput) return !closing && !waiting && !adding && HasCollection();
        return true;
    }

    private string PinyinValue(int input) { return pinyinValues[input] ?? ""; }

    private bool ReadyToSubmitPinyin(int input)
    {
        if (sharedKeyboard != null)
        {
            string pending = sharedKeyboard.targetInput == pinyinDraft && pinyinEditingInput == input ? sharedKeyboard.GetComposition() : pinyinSavedCompositions[input];
            if (!string.IsNullOrEmpty(pending)) { OpenPinyinInput(input); Status("请先选中候选词"); return false; }
            return true;
        }
        if (pinyinEditingInput == input && pinyinComposition != null && pinyinComposition.text != "" ||
            !string.IsNullOrEmpty(pinyinSavedCompositions[input]))
        {
            OpenPinyinInput(input);
            Status("请先选中拼音候选");
            return false;
        }
        return true;
    }

    private void ClearPinyinValue(int input)
    {
        if (sharedKeyboard != null)
        {
            pinyinValues[input] = pinyinSavedCompositions[input] = sharedKeyboardDisplays[input] = "";
            if (pinyinEditingInput == input && sharedKeyboard.targetInput == pinyinDraft) { pinyinDraft.SetTextWithoutNotify(""); sharedKeyboard.ClearContext(input); }
            RefreshPinyinLabel(input); return;
        }
        pinyinValues[input] = "";
        pinyinSavedCompositions[input] = "";
        pinyinLanguageSaved[input] = false;
        if (pinyinEditingInput == input)
        {
            if (pinyinDraft != null) pinyinDraft.SetTextWithoutNotify("");
            if (pinyinComposition != null) pinyinComposition.text = "";
        }
        RefreshPinyinLabel(input);
    }

    public void OpenBiliPinyin() { OpenPinyinInput(BiliInput); }

    private void OpenPinyinInput(int input)
    {
        if (sharedKeyboard != null) { OpenSharedKeyboard(input); return; }
        if (pinyinKeyboard == null || pinyinDraft == null || !CanEditPinyin(input)) return;
        if (pinyinEditingInput == input)
        {
            pinyinKeyboard._ShowKeyboardForInput();
            return;
        }
        DismissBiliPinyin();
        pinyinDraft.SetTextWithoutNotify(PinyinValue(input));
        pinyinEditingInput = input;
        pinyinKeyboardWasActive = pinyinKeyboard.gameObject.activeSelf;
        pinyinPreviousTarget = pinyinKeyboard.targetInputfield;
        pinyinPreviousSubmitTarget = pinyinKeyboard.panelSubmitTarget;
        pinyinKeyboard.targetInputfield = pinyinDraft;
        pinyinKeyboard._SetPanelSubmitTarget(this);
        if (pinyinComposition != null)
        {
            pinyinPreviousComposition = pinyinComposition.text;
            pinyinCompositionWasInteractable = pinyinComposition.interactable;
            pinyinComposition.interactable = false;
            pinyinComposition.text = "";
        }
        bool chinese = !pinyinLanguageSaved[input] || pinyinChinese[input];
        // Place the controls before the first visible frame. The LM camera stays in place.
        const float dockScale = .84f;
        pinyinKeyboard._DockKeyboard(KeyboardDockOffset(input, dockScale), dockScale);
        pinyinKeyboard.gameObject.SetActive(true);
        pinyinKeyboard._SetInputLanguage(chinese);
        pinyinKeyboard._SetCompactCandidateBar(true);
        pinyinKeyboard._ShowKeyboardForInput();
        if (pinyinCloseButton != null) pinyinCloseButton.SetActive(true);
        if (pinyinComposition != null && !string.IsNullOrEmpty(pinyinSavedCompositions[input]))
        {
            pinyinComposition.text = pinyinSavedCompositions[input];
            pinyinSavedCompositions[input] = "";
        }
    }

    private void OpenSharedKeyboard(int input)
    {
        InitializeInputMode();
        if (pinyinDraft == null || !CanEditPinyin(input)) return;
        if (pinyinEditingInput == input && sharedKeyboard.targetInput == pinyinDraft && sharedKeyboard.IsVisible())
        { sharedKeyboard.Show(); sharedKeyboard.DockTo((RectTransform)PinyinField(input).transform); return; }
        CloseBiliPinyin();
        pinyinDraft.SetTextWithoutNotify(PinyinValue(input));
        pinyinEditingInput = input;
        sharedKeyboard.OpenForInput(pinyinDraft, this, sharedKeyboardModes[input], pinyinSavedCompositions[input], input);
        sharedKeyboard.DockTo((RectTransform)PinyinField(input).transform);
    }

    public void RefreshKeyboardComposition()
    {
        int input = pinyinEditingInput;
        if (input < 0 || sharedKeyboard == null || sharedKeyboard.targetInput != pinyinDraft) return;
        pinyinValues[input] = pinyinDraft.text.Replace("\r", "").Replace("\n", "");
        pinyinSavedCompositions[input] = sharedKeyboard.GetComposition();
        sharedKeyboardDisplays[input] = sharedKeyboard.GetDisplay();
        sharedKeyboardModes[input] = sharedKeyboard.GetInputMode();
        RefreshPinyinLabel(input);
    }

    public void DismissInternalKeyboard()
    {
        int input = pinyinEditingInput;
        if (input < 0) return;
        if (sharedKeyboard != null && sharedKeyboard.targetInput == pinyinDraft)
        { RefreshKeyboardComposition(); sharedKeyboard.ClearContext(input); sharedKeyboard.Close(); }
        pinyinSavedCompositions[input] = sharedKeyboardDisplays[input] = "";
        pinyinEditingInput = -1;
        RefreshPinyinLabel(input);
    }

    private Vector3 KeyboardDockOffset(int input, float dockScale)
    {
        Transform keyboard = pinyinKeyboard.transform;
        float panelScale = keyboard.localScale.x;
        float verticalOffset = input == CollectionInput ? -128f : -96f;
        Vector3 offset = new Vector3(-292f, verticalOffset, 0f) / panelScale;
        if (room888 != null || pinyinKeyboard.compactCandidateBar == null) return offset;

        var field = (RectTransform)PinyinField(input).transform;
        var candidates = (RectTransform)pinyinKeyboard.compactCandidateBar.transform;
        Vector3 fieldBottom = field.TransformPoint(new Vector3(field.rect.center.x, field.rect.yMin, 0f));
        Vector3 candidateTop = candidates.TransformPoint(new Vector3(candidates.rect.center.x, candidates.rect.yMax, 0f));
        // Docking scales each handle about the keyboard root before adding the offset.
        float dockedTop = keyboard.InverseTransformPoint(candidateTop).y * dockScale;
        const float fieldGap = 16f;
        float belowField = keyboard.InverseTransformPoint(fieldBottom).y - dockedTop - fieldGap / panelScale;
        offset.y = Mathf.Min(offset.y, belowField);
        return offset;
    }

    public void SubmitBiliPinyin()
    {
        if (!UsesBiliPinyinInput() || pinyinSearchTransport == null || closing || adding || waiting ||
            !overlay.activeInHierarchy ||
            (room888 != null && room888.IsScreenViewOpen())) return;
        if (pinyinSearchTransport.Busy) { Status("上次搜索正在结束，请稍候"); return; }
        if (!ReadyToSubmitPinyin(BiliInput)) return;

        string keyword = PinyinValue(BiliInput).Trim();
        if (keyword == "") { Status("请输入 B 站搜索关键词"); return; }
        if (keyword.Length > 100) { Status("关键词过长，最多 100 字"); return; }
        for (int i = 0; i < keyword.Length; i++)
            if (keyword[i] < 32) { Status("输入不能包含换行或控制字符"); return; }

        var urls = pinyinSearchTransport.biliOpenUrls;
        if (urls == null || mode >= urls.Length || VRCUrl.IsNullOrEmpty(urls[mode]))
        { Status("当前页面的拼音搜索地址未配置"); return; }
        int creatorSlot = 0;
        if (mode == Creator)
        {
            creatorSlot = Number(current, "slot");
            if (creatorSlot <= 0) { Status("请重新打开 UP 主投稿页"); return; }
        }
        submitQueued = false;
        expectedKind = Kind();
        expectedBrowse = expectedMember = "";
        expectedAuthor = mode == Creator ? Text(current, "ownerId") : "";
        listToken++;
        pinyinConfirmedSegments = pinyinTotalSegments = 0;
        pinyinWaitingForResult = false;
        pinyinProgressError = "";
        waiting = pinyinSearchPending = true;
        CloseBiliPinyin();
        Status(HasCenteredBiliSearch() ? "" : "正在搜索 B 站…");
        Render();
        pinyinSearchTransport.BiliSearchIndex = mode;
        pinyinSearchTransport.Keyword = creatorSlot > 0 ? creatorSlot + ":" + keyword : keyword;
        pinyinSearchTransport.UseDirect = false;
        pinyinSearchTransport.BeginSearch();
    }

    public void UpdatePinyinSearchProgress(int confirmed, int total, bool waitingForResult)
    {
        if (!pinyinSearchPending) return;
        pinyinConfirmedSegments = confirmed;
        pinyinTotalSegments = total;
        pinyinWaitingForResult = waitingForResult;
        RefreshPinyinProgress();
    }

    private void RefreshPinyinProgress()
    {
        bool supported = UsesBiliPinyinInput();
        if (centerRoomSearchProgress)
        {
            PaintCenteredProgress(false, HasCenteredBiliSearch(), !vrInputMode || nativeSearchPending,
                pinyinConfirmedSegments, pinyinTotalSegments, pinyinWaitingForResult,
                supported ? pinyinProgressError : "");
            return;
        }
        PaintSearchProgress(false, supported && pinyinSearchPending, pinyinConfirmedSegments, pinyinTotalSegments,
            pinyinWaitingForResult, supported ? pinyinProgressError : "");
    }

    private bool HasCenteredBiliSearch()
    {
        return centerRoomSearchProgress && pinyinProgressRow != null && SupportsBiliPinyin() &&
               (pinyinSearchPending || nativeSearchPending);
    }

    public void ShowSongSearchProgress(bool active, bool framed, int confirmed, int total, bool waitingForResult, string error)
    {
        if (pinyinSongSubmitButton != null) pinyinSongSubmitButton.interactable = !active;
        if (centerRoomSearchProgress)
        {
            songProgressActive = active;
            songProgressFramed = framed;
            songProgressConfirmed = confirmed;
            songProgressTotal = total;
            songProgressWaiting = waitingForResult;
            PaintCenteredProgress(true, active, !vrInputMode || !framed, confirmed, total, waitingForResult, error);
            return;
        }
        bool show = vrInputMode || lobbySongRetryButton != null;
        PaintSearchProgress(true, show && active, confirmed, total, waitingForResult, show ? error : "");
    }

    private void PaintCenteredProgress(bool song, bool active, bool indeterminate, int confirmed, int total,
        bool waitingForResult, string error)
    {
        var row = song ? pinyinSongProgressRow : pinyinProgressRow;
        var submit = song ? pinyinSongSubmitLabel : pinyinSubmitLabel;
        bool failed = !active && !string.IsNullOrEmpty(error);
        if (submit != null) submit.text = active ? "搜索中" : failed ? "重试" : "搜索";
        if (row == null) return;
        bool hasRetry = song && lobbySongRetryButton != null;
        if (hasRetry)
        {
            lobbySongRetryButton.gameObject.SetActive(failed);
            pinyinSongProgressFill.parent.gameObject.SetActive(active);
            var status = pinyinSongProgressStatus;
            SetTop((RectTransform)((Component)status).transform, failed ? 8f : -23f);
            status.color = failed ? new Color(1f, .66f, .6f) : new Color(.67f, .79f, .83f);
            if (failed) status.text = error;
        }
        row.SetActive(active || hasRetry && failed);
        if (active) AnimateSearchProgress(song, indeterminate, confirmed, total, waitingForResult, Time.realtimeSinceStartup, true);
    }

    private void UpdateCenteredProgress(float now)
    {
        if (!centerRoomSearchProgress) return;
        bool showBili = HasCenteredBiliSearch() && pinyinProgressRow.activeInHierarchy;
        bool showSong = songProgressActive && pinyinSongProgressRow != null && pinyinSongProgressRow.activeInHierarchy;
        if (!showBili && !showSong) return;
        bool refreshText = now >= nextProgressTextAt;
        if (refreshText) nextProgressTextAt = now + .25f;
        if (showBili)
            AnimateSearchProgress(false, !vrInputMode || nativeSearchPending, pinyinConfirmedSegments,
                pinyinTotalSegments, pinyinWaitingForResult, now, refreshText);
        if (showSong)
            AnimateSearchProgress(true, !vrInputMode || !songProgressFramed, songProgressConfirmed,
                songProgressTotal, songProgressWaiting, now, refreshText);
    }

    private void AnimateSearchProgress(bool song, bool indeterminate, int confirmed, int total,
        bool waitingForResult, float now, bool refreshText)
    {
        var fill = song ? pinyinSongProgressFill : pinyinProgressFill;
        var status = song ? pinyinSongProgressStatus : pinyinProgressStatus;
        if (indeterminate)
        {
            const float span = .28f;
            float start = Mathf.Repeat(now / 1.35f, 1f) * (1f + span) - span;
            fill.anchorMin = new Vector2(Mathf.Clamp01(start), 0f);
            fill.anchorMax = new Vector2(Mathf.Clamp01(start + span), 1f);
            if (status.text != "正在搜索…") status.text = "正在搜索…";
            return;
        }
        if (!refreshText) return;
        float fraction = waitingForResult ? 1f : total > 0 ? Mathf.Clamp01((float)confirmed / total) : 0f;
        fill.anchorMin = Vector2.zero;
        fill.anchorMax = new Vector2(fraction, 1f);
        string message;
        if (waitingForResult) message = "正在等待搜索结果…";
        else if (total <= 0) message = "正在准备搜索…";
        else
        {
            var transport = song ? library.keywordTransport : pinyinSearchTransport;
            int seconds = transport == null ? 0 : Mathf.CeilToInt(transport.EstimateKeywordSendSeconds(now, confirmed, total));
            message = confirmed + " / " + total + " 段" + (seconds > 0 ? " · 约 " + seconds + " 秒发完" : " · 等待发送");
        }
        if (status.text != message) status.text = message;
    }

    private void PaintSearchProgress(bool song, bool active, int confirmed, int total, bool waitingForResult, string error)
    {
        var row = song ? pinyinSongProgressRow : pinyinProgressRow;
        var submit = song ? pinyinSongSubmitLabel : pinyinSubmitLabel;
        bool failed = !active && !string.IsNullOrEmpty(error);
        bool centeredSong = song && lobbySongRetryButton != null;
        if (submit != null) submit.text = active ? "搜索中" : failed ? "重试" : "搜索";
        if (row == null) return;
        row.SetActive(active || failed);
        if (!active && !failed) return;

        var fill = song ? pinyinSongProgressFill : pinyinProgressFill;
        var status = song ? pinyinSongProgressStatus : pinyinProgressStatus;
        var count = song ? pinyinSongProgressCount : pinyinProgressCount;
        if (centeredSong) lobbySongRetryButton.gameObject.SetActive(failed);
        fill.parent.gameObject.SetActive(active && (!centeredSong || total > 0));
        status.color = failed ? new Color(1f, .66f, .6f) : new Color(.67f, .79f, .83f);
        if (failed)
        {
            status.text = error;
            count.text = "";
            return;
        }
        float fraction = waitingForResult ? 1f : total > 0 ? Mathf.Clamp01((float)confirmed / total) : 0f;
        fill.anchorMax = new Vector2(fraction, 1f);
        if (centeredSong && total == 0)
        {
            status.text = "搜索中…";
            count.text = "";
            return;
        }
        if (centeredSong && waitingForResult)
        {
            status.text = library.searchAdapter == library.neteaseSearchAdapter
                ? "等待网易云返回结果…" : "等待酷狗返回结果…";
            count.text = "";
            return;
        }
        status.text = waitingForResult
            ? song ? "关键词已发出，正在等待曲库结果…" : "关键词已发出，正在等待 B 站结果…"
            : "正在发送关键词";
        count.text = waitingForResult || total <= 0 ? "" : confirmed + " / " + total + " 段";
    }

    private void RejectPage(bool pinyin, string message)
    {
        if (pinyin) pinyinProgressError = message;
        Status(message);
        Render();
    }

    public void PinyinSearchResult()
    {
        if (!pinyinSearchPending || !waiting || !overlay.activeSelf) return;
        pinyinSearchPending = false;
        AcceptPage(listToken, pinyinSearchTransport.Response, true);
    }

    public void PinyinSearchFinished()
    {
        if (pinyinSearchPending)
        {
            pinyinSearchPending = false;
            StopPage();
            if (overlay.activeSelf && !closing)
            {
                string error = pinyinSearchTransport.Error;
                pinyinProgressError = error == "" ? "读取 B 站结果失败，请重试" : error;
                Status(pinyinProgressError);
            }
        }
        if (overlay.activeSelf && !closing) Render();
    }

    public void BiliPinyinChanged()
    {
        int input = pinyinEditingInput;
        if (input < 0 || pinyinDraft == null) return;
        string value = pinyinDraft.text.Replace("\r", "").Replace("\n", "");
        pinyinValues[input] = value;
        RefreshPinyinLabel(input);
        if (input == BiliInput && pinyinProgressError != "")
        {
            pinyinProgressError = "";
            Status("");
            Render();
        }
        if (input == SongInput && library != null) library.ClearSongSearchProgressError();
        if (input == CollectionInput && collectionSearch != null) collectionSearch.text = value;
    }

    private void RefreshPinyinLabel(int input)
    {
        TMP_Text label;
        string hint;
        if (input == SongInput)
        {
            label = pinyinSongLabel;
            hint = room888 == null ? "搜歌曲 / 歌手" :
                library != null && library.searchAdapter == library.neteaseSearchAdapter
                ? "搜索网易云歌曲 / 歌手" : "搜索酷狗歌曲 / 歌手";
        }
        else if (input == CollectionInput) { label = pinyinCollectionLabel; hint = "搜索合集视频标题"; }
        else { label = pinyinSearchLabel; hint = InputHint(); }
        if (label == null) return;
        string value = PinyinValue(input);
        if (sharedKeyboard != null) value += pinyinEditingInput == input && sharedKeyboard.targetInput == pinyinDraft ? sharedKeyboard.GetDisplay() : sharedKeyboardDisplays[input];
        label.text = value == "" ? hint : value;
        label.color = value == "" ? new Color(.49f, .68f, .74f) : new Color(.9f, .97f, .98f);
    }

    private bool SupportsBiliPinyin()
    {
        return mode == Video || mode == Author || mode == Creator;
    }

    private bool UsesBiliPinyinInput()
    {
        return vrInputMode && pinyinSearchField != null && SupportsBiliPinyin();
    }

    private void ApplyBiliPinyinMode()
    {
        if (pinyinSearchField == null) return;
        bool show = UsesBiliPinyinInput();
        if (show) submitQueued = false;
        if (field.gameObject.activeSelf == show)
        {
            bool wasResetting = resetting;
            resetting = true;
            field.gameObject.SetActive(!show);
            if (!show && acceptedUrl != null) field.SetUrl(acceptedUrl);
            resetting = wasResetting;
        }
        pinyinSearchField.SetActive(show);
        if (pinyinSearchButton != null) pinyinSearchButton.gameObject.SetActive(show);
        if (show) RefreshPinyinLabel(BiliInput);
    }

    public void DismissBiliPinyin()
    {
        if (sharedKeyboard != null) { DismissInternalKeyboard(); return; }
        int input = pinyinEditingInput;
        if (input < 0 || pinyinKeyboard.targetInputfield != pinyinDraft) return;
        pinyinSavedCompositions[input] = pinyinComposition == null ? "" : pinyinComposition.text;
        pinyinLanguageSaved[input] = true;
        pinyinChinese[input] = pinyinKeyboard._IsChineseInput();
        pinyinKeyboardWasActive = false;
        CloseBiliPinyin();
    }

    private void CloseBiliPinyin()
    {
        if (sharedKeyboard != null)
        {
            int context = pinyinEditingInput;
            if (context >= 0 && sharedKeyboard.targetInput == pinyinDraft) { RefreshKeyboardComposition(); sharedKeyboard.Close(); }
            pinyinEditingInput = -1;
            if (pinyinCloseButton != null) pinyinCloseButton.SetActive(false);
            return;
        }
        if (pinyinEditingInput < 0) return;
        pinyinEditingInput = -1;
        if (pinyinCloseButton != null) pinyinCloseButton.SetActive(false);
        if (pinyinKeyboard.targetInputfield == pinyinDraft)
        {
            pinyinKeyboard.targetInputfield = pinyinPreviousTarget;
            pinyinKeyboard._SetPanelSubmitTarget(pinyinPreviousSubmitTarget);
            pinyinKeyboard._SetCompactCandidateBar(false);
            pinyinKeyboard._UndockKeyboard();
            if (pinyinComposition != null)
            {
                pinyinComposition.interactable = pinyinCompositionWasInteractable;
                pinyinComposition.text = pinyinPreviousComposition;
            }
            pinyinKeyboard.gameObject.SetActive(pinyinKeyboardWasActive);
        }
        pinyinPreviousTarget = null;
        pinyinPreviousSubmitTarget = null;
    }

    private void OnDisable()
    {
        CloseBiliPinyin();
        if (pinyinSearchPending) StopPage();
    }

    private void Start()
    {
        if (sharedUrlConfig != null)
        {
            prefixes = sharedUrlConfig.prefixes;
            pageActions = sharedUrlConfig.pageActions;
            atlasUrls = sharedUrlConfig.atlasUrls;
            creatorPrefixes = sharedUrlConfig.creatorPrefixes;
            rankingAtlasUrls = sharedUrlConfig.rankingAtlasUrls;
            collectionUrls = sharedUrlConfig.collectionUrls;
        }
        ClearBrowse();
        downloader = new VRCImageDownloader();
        panelGroup = overlay.GetComponent<CanvasGroup>();
        ApplyPanelTransition();
        overlay.SetActive(false);
        RefreshEntries();
        InitializeInputMode();
    }

    private string Kind()
    {
        if (mode == Video) return "video";
        if (mode == Author) return "author";
        if (mode == Link) return "link";
        if (mode == Favorite) return "favorite";
        return "creator";
    }

    private int RowsPerPage(string kind)
    { return kind == "creator" ? CreatorPageSize : kind == "link" ? PartsPageSize : SearchPageSize; }

    private bool ScrollResults()
    { return mode == Video || mode == Author || mode == Creator || mode == Favorite || mode == Ranking || room888 != null && mode == Link; }

    private Vector2Int AtlasGrid()
    {
        if (mode == Ranking) return new Vector2Int(10, 10);
        int size = RowsPerPage(Text(current, "kind"));
        return new Vector2Int(5, size / 5);
    }

    private string Text(DataDictionary body, string key)
    { DataToken token; return body != null && body.TryGetValue(key, TokenType.String, out token) ? token.String : ""; }
    private int Number(DataDictionary body, string key)
    {
        DataToken token;
        if (body == null || !body.TryGetValue(key, out token)) return 0;
        if (token.TokenType == TokenType.Int) return token.Int;
        return token.TokenType == TokenType.Double ? (int)token.Double : 0;
    }
    private bool Flag(DataDictionary body, string key)
    { DataToken token; return body != null && body.TryGetValue(key, TokenType.Boolean, out token) && token.Boolean; }
    private DataList Items()
    { DataToken token; return current != null && current.TryGetValue("rows", TokenType.DataList, out token) ? token.DataList : null; }

    public DataList RoomParts()
    {
        if (mode != Link || Number(current, "total") < 2) return null;
        return partList != null ? partList : Items();
    }

    public VRCUrl RoomPartsUrl(int slot)
    {
        VRCUrl[] urls = sharedUrlConfig == null ? collectionUrls : sharedUrlConfig.collectionUrls;
        return urls != null && slot > 0 && slot < urls.Length ? urls[slot] : VRCUrl.Empty;
    }

    private void ClearBrowse()
    {
        current = null; partList = null; pages = new DataDictionary();
        selected = new DataDictionary(); selectedOrder = new DataDictionary(); maxRank = -1;
        collectionMembers = null; collectionPages = null; collectionMatches = null; collectionOpen = false;
        collectionQuery = "";
        if (pinyinCollectionField != null) ClearPinyinValue(CollectionInput);
        if (collectionSearch != null) collectionSearch.text = "";
    }

    public void OpenBili() { Open(Video); }
    public void OpenDirect() { Open(Direct); }
    private void Open(int view)
    {
        if (overlay.activeSelf && !closing && (mode == Direct) == (view == Direct))
        {
            Close();
            if (session != null && session.view != null && session.view.library != null)
                session.view.library.ReturnToTop500();
            return;
        }
        if (adding) return;
        // A newly activated native URL field can emit ValueChanged from Awake.
        resetting = true;
        if (!overlay.activeSelf)
        {
            transition = room888 == null ? 0f : 1f;
            if (modeTransition < 1f)
            {
                modeTransition = 1f;
                ApplyModeTransition();
            }
        }
        closing = false;
        ApplyPanelTransition();
        overlay.SetActive(true);
        SetMode(view);
    }
    public void Close()
    {
        if (closing) return;
        CloseBiliPinyin();
        StopPage();
        closing = room888 == null && panelGroup != null && overlay.activeSelf && transition > 0f;
        StopAtlas(!closing);
        if (!closing) overlay.SetActive(false);
        ApplyPanelTransition();
        Status("");
        RefreshEntries();
        submitQueued = false;
    }

    public void ShowVideo() { SetMode(Video); }
    public void ShowAuthor() { SetMode(Author); }
    public void ShowLink() { SetMode(Link); }
    public void ShowFavorite() { SetMode(Favorite); }
    public void ShowRanking() { SetMode(Ranking); }
    private void SetMode(int view)
    {
        if (adding || closing) return;
        CloseBiliPinyin();
        if (mode != view) FadeModeChange();
        mode = view; authorPage = null; ClearBrowse();
        if (mode == Ranking)
        {
            ReadSharedRanking();
            current = rankingCatalog;
        }
        StopAtlas(); ResetScroll(); ResetInput(); Render();
        if (mode == Ranking) QueueRankingAtlas();
    }

    private void ReadSharedRanking()
    {
        if (sharedUrlConfig == null) return;
        var chart = sharedUrlConfig.GetRankingCatalog();
        bool stale = Flag(chart, "stale");
        if (chart == null || (sharedRankingSeen == chart && stale == sharedRankingStale)) return;
        sharedRankingSeen = chart;
        sharedRankingStale = stale;
        ApplyRankingCatalog(chart.ShallowClone());
    }

    public DataDictionary GetRankingCatalog() { return rankingCatalog; }

    public void ApplyRankingCatalog(DataDictionary chart)
    {
        if (rankingTab == null || library == null || Text(chart, "provider") != "bilibili" ||
            Number(chart, "schema") != 1 || !Flag(chart, "ok") || Number(chart, "total") != RankingCount) return;
        DataToken rowsToken, generated;
        if (!chart.TryGetValue("rows", TokenType.DataList, out rowsToken) || rowsToken.DataList.Count != RankingCount ||
            !chart.TryGetValue("generatedAt", TokenType.Double, out generated) || generated.Double <= 0) return;
        DataToken previous;
        if (rankingCatalog != null && rankingCatalog.TryGetValue("generatedAt", TokenType.Double, out previous) &&
            previous.Double >= generated.Double)
        {
            if (previous.Double == generated.Double && Flag(rankingCatalog, "stale") != Flag(chart, "stale"))
            {
                rankingCatalog.SetValue("stale", Flag(chart, "stale"));
                if (mode == Ranking && overlay.activeSelf && !closing) Render();
            }
            return;
        }
        DataList entries = rowsToken.DataList;
        DataDictionary seen = new DataDictionary();
        for (int i = 0; i < entries.Count; i++)
        {
            if (entries[i].TokenType != TokenType.DataDictionary) return;
            DataDictionary entry = entries[i].DataDictionary;
            string id = Text(entry, "id");
            if (!library.IsBilibiliVideoId(id) || !id.EndsWith(":1") || seen.ContainsKey(id) ||
                Text(entry, "title") == "" || Text(entry, "singer") == "") return;
            seen.SetValue(id, true);
        }
        rankingCatalog = chart;
        if (mode != Ranking || !overlay.activeSelf || closing) return;
        StopAtlas();
        current = rankingCatalog;
        Render();
        QueueRankingAtlas();
    }

    private void QueueRankingAtlas()
    {
        int slot = Number(current, "atlasSlot");
        if (slot < 1 || ApplyCachedAtlas()) return;
        var owner = sharedUrlConfig == null ? this : sharedUrlConfig;
        owner.RequestRankingAtlas(AtlasKey());
    }

    public void RequestRankingAtlas(string key)
    {
        if (requests == null || key == "" || key != RankingKey(rankingCatalog) ||
            (rankingAtlas != null && rankingAtlasKey == key) || pendingRankingAtlas != null || requestedRankingKey == key ||
            Time.realtimeSinceStartup < rankingAtlasRetryAt) return;
        if (requests.QueueImage(this, nameof(DispatchAtlas))) requestedRankingKey = key;
    }

    public void PrepareReset() { submitQueued = false; resetFrame = Time.frameCount + 1; }
    public void ResetInput()
    {
        PrepareReset(); StopPage();
        pinyinProgressError = "";
        ClearPinyinValue(BiliInput);
        ResetField();
        ApplyBiliPinyinMode();
        if (!adding) Status("");
        Render();
    }
    private VRCUrl InputPrefix()
    {
        if (mode < Creator) return prefixes[mode];
        int slot = Number(current, "slot");
        if (mode == Creator && slot > 0) return creatorPrefixes[slot];
        return VRCUrl.Empty;
    }
    private void ResetField()
    {
        resetting = true;
        blockedEdit = false;
        acceptedUrl = InputPrefix();
        inputAtFocus = acceptedUrl.Get();
        field.SetUrl(acceptedUrl);
        resetting = false;
        RefreshInput();
    }

    public void PrepareFocus()
    {
        if (!resetting && !closing && overlay.activeSelf) inputAtFocus = field.GetUrl().Get();
    }

    public void ValueChanged()
    {
        if (resetting || closing || !overlay.activeSelf || acceptedUrl == null) return;
        VRCUrl value = field.GetUrl();
        if (mode != Direct && !value.Get().StartsWith(InputPrefix().Get().TrimEnd()))
        {
            blockedEdit = true;
            submitQueued = false;
            resetting = true; field.SetUrl(acceptedUrl); resetting = false;
            Status("请保留输入前缀，点击重置后重新输入");
            return;
        }
        if (blockedEdit && value.Get() == acceptedUrl.Get()) return;
        blockedEdit = false;
        acceptedUrl = value; RefreshInput();
    }
    private string InputHint()
    {
        if (mode == Video) return "视频名或关键词";
        if (mode == Author) return "UP 主名称或 UID";
        if (mode == Link) return "BV 号、视频或直播间链接";
        if (mode == Favorite) return "公开收藏夹链接或 ID";
        if (mode == Creator) return "搜索该 UP 主的投稿";
        return "媒体直链";
    }
    private void RefreshInput()
    {
        string value = acceptedUrl == null ? "" : acceptedUrl.Get();
        if (mode != Direct)
        {
            string prefix = InputPrefix().Get().TrimEnd();
            if (value.StartsWith(prefix)) value = value.Substring(prefix.Length).Trim();
        }
        inputText.text = value == "" ? Ui(inputText, InputHint()) : Content(inputText, value);
    }

    private string Ui(Component target, string raw)
    { return localization == null ? raw : localization.TrackMessage(target, raw); }

    private string Content(Component target, string raw)
    { return localization == null ? raw : localization.Content(target, raw); }
    public void SubmitInput()
    {
        if (UsesBiliPinyinInput() || mode == Ranking || resetting || closing || adding || waiting || submitQueued || !overlay.activeSelf ||
            (room888 != null && room888.IsScreenViewOpen()) ||
            Time.frameCount <= resetFrame) return;
        if (field.wasCanceled && field.GetUrl().Get() == inputAtFocus) return;
        ValueChanged();
        if (blockedEdit || VRCUrl.IsNullOrEmpty(acceptedUrl)) return;
        submitUrl = acceptedUrl;
        inputAtFocus = submitUrl.Get();
        // Update consumes this once the frame advances, after same-frame input events.
        submitQueued = true; submitFrame = Time.frameCount + 1;
    }
    public void ReadInput()
    {
        if (!submitQueued || Time.frameCount < submitFrame) return;
        submitQueued = false;
        if (closing || adding || waiting || blockedEdit || !overlay.activeSelf ||
            submitUrl == null || field.GetUrl().Get() != submitUrl.Get()) return;
        if (mode == Direct) { AddSelected(); return; }
        string address = submitUrl.Get();
        string prefix = InputPrefix().Get().TrimEnd();
        if (!address.StartsWith(prefix) || address.Substring(prefix.Length).Trim() == "") return;
        if (address.Length > 2200 || address.Contains("#")) { Status("请使用不带 # 的有效链接或关键词"); return; }
        RequestPage(submitUrl, Kind(), "", mode == Creator ? Text(current, "ownerId") : "", "",
            centerRoomSearchProgress && SupportsBiliPinyin());
    }

    private EmoKtvBiliReply NewReceiver(int token)
    {
        GameObject clone = VRCInstantiate(replyTemplate.gameObject);
        if (clone == null) return null;
        clone.transform.SetParent(transform, false);
        EmoKtvBiliReply receiver = clone.GetComponent<EmoKtvBiliReply>();
        receiver.browser = this; receiver.token = token; clone.SetActive(true);
        return receiver;
    }
    private void RequestPage(VRCUrl url, string kind, string key, string owner, string member = "", bool keywordSearch = false)
    {
        if (waiting || adding) return;
        if (requests == null || !requests.QueueString(this, nameof(DispatchPage), 6))
        { Status("请求繁忙，请稍后重试"); return; }
        targetUrl = url; expectedKind = kind; expectedBrowse = key; expectedAuthor = owner; expectedMember = member;
        waiting = true; dispatched = false; listStarted = Time.realtimeSinceStartup;
        nativeSearchPending = keywordSearch;
        Status(room888 == null || HasCenteredBiliSearch() ? "" : "正在加载 B 站内容…"); Render();
    }
    public void DispatchPage()
    {
        if (!waiting || dispatched || !overlay.activeSelf) return;
        listReply = NewReceiver(++listToken);
        if (listReply == null) { StopPage(); Status("请求暂时不可用"); Render(); return; }
        dispatched = true; listStarted = Time.realtimeSinceStartup;
        VRCStringDownloader.LoadUrl(targetUrl, (VRC.Udon.Common.Interfaces.IUdonEventReceiver)listReply);
    }
    private void StopPage()
    {
        waiting = dispatched = nativeSearchPending = false; listToken++;
        if (pinyinSearchPending)
        {
            pinyinSearchPending = false;
            pinyinSearchTransport.CancelSearch();
        }
        if (requests != null) requests.CancelString(this);
        if (listReply != null) listReply.Retire();
        listReply = null;
    }
    public void ReceivePage(int token, string json)
    {
        AcceptPage(token, json, false);
    }

    private void AcceptPage(int token, string json, bool pinyin)
    {
        if (!waiting || token != listToken || !overlay.activeSelf) return;
        listReply = null; StopPage();
        DataToken root, items;
        if (json == "" || !VRCJson.TryDeserializeFromJson(json, out root) || root.TokenType != TokenType.DataDictionary)
        { RejectPage(pinyin, "读取失败，请重试"); return; }
        DataDictionary body = root.DataDictionary;
        if (!Flag(body, "ok"))
        { string error = Text(body, "error"); RejectPage(pinyin, error == "" ? "读取失败，请重试" : error); return; }
        int page = Number(body, "page"), slot = Number(body, "slot");
        string key = Text(body, "browseId");
        bool allParts = Flag(body, "allParts");
        bool memberReply = expectedMember != "";
        if (Number(body, "schema") != 1 || page < 1 || page > 2500 ||
            (memberReply ? !allParts || slot != 0 : slot < 1 || slot >= atlasUrls.Length ||
                pageActions == null || (slot + 1) * ActionsPerPage > pageActions.Length) ||
            key.Length != 24 || Text(body, "kind") != expectedKind ||
            (expectedBrowse != "" && key != expectedBrowse) ||
            (expectedAuthor != "" && Text(body, "ownerId") != expectedAuthor) ||
            !body.TryGetValue("rows", TokenType.DataList, out items) ||
            Number(body, "pageSize") != RowsPerPage(expectedKind) ||
            (allParts ? expectedKind != "link" || page != 1 || Flag(body, "atlas") ||
                        items.DataList.Count != Number(body, "total") || items.DataList.Count > MaxParts :
                        items.DataList.Count > RowsPerPage(expectedKind) || items.DataList.Count > rows.Length))
        { RejectPage(pinyin, "返回页面不匹配，请重新读取"); return; }
        for (int i = 0; i < items.DataList.Count; i++)
            if (items.DataList[i].TokenType != TokenType.DataDictionary)
            { RejectPage(pinyin, "返回列表无效，请重新读取"); return; }
        if (memberReply && Text(body, "videoId") != expectedMember)
        { RejectPage(pinyin, "合集目录已过期，请重新读取链接"); return; }
        if (expectedKind == "creator" && mode == Author)
        {
            CloseBiliPinyin();
            authorPage = current; mode = Creator; ClearBrowse(); FadeModeChange();
            ClearPinyinValue(BiliInput);
            ApplyBiliPinyinMode();
        }
        if (!memberReply && key != Text(current, "browseId")) ClearBrowse();
        body.SetValue("received", (double)Time.realtimeSinceStartup);
        if (allParts)
        {
            if (!memberReply) ReadCollection(body);
            partList = items.DataList;
            if (HasCollection())
            {
                body.SetValue("fullParts", partList);
                collectionPages.SetValue(Text(body, "videoId"), body);
            }
            ShowPartsPage(body, 1);
            if (room888 != null) room888.RefreshParts();
            string collectionError = Text(body, "collectionError");
            if (collectionError != "") Status(collectionError);
            return;
        }
        if (pages.Count >= 24 && !pages.ContainsKey(page.ToString())) pages.Remove(pages.GetKeys()[0]);
        pages.SetValue(page.ToString(), body);
        ShowPage(body);
    }
    private void ShowPage(DataDictionary body)
    {
        StopAtlas(); current = body; ResetScroll();
        if (mode == Creator) ResetField();
        Status(""); Render();
        if (Flag(current, "atlas") && !ApplyCachedAtlas())
            requests.QueueImage(this, nameof(DispatchAtlas));
    }
    public void PreviousPage() { MovePage(-1); }
    public void NextPage() { MovePage(1); }
    private bool HasNextPage()
    {
        return partList != null ? Number(current, "page") * PartsPageSize < partList.Count :
                                  Flag(current, "hasNext");
    }
    private void ShowPartsPage(DataDictionary body, int page)
    {
        int start = (page - 1) * PartsPageSize;
        int end = Mathf.Min(start + PartsPageSize, partList.Count);
        DataList visible = new DataList();
        for (int i = start; i < end; i++) visible.Add(partList[i]);
        body.SetValue("page", page);
        body.SetValue("rows", visible);
        ShowPage(body);
    }
    private bool HasCollection()
    { return mode == Link && collectionMembers != null; }

    private void ReadCollection(DataDictionary body)
    {
        DataToken collection, members;
        if (collectionSearch == null || collectionUrls == null ||
            !body.TryGetValue("collection", TokenType.DataDictionary, out collection) ||
            !collection.DataDictionary.TryGetValue("members", TokenType.DataList, out members)) return;
        DataList list = members.DataList;
        if (list.Count < 2 || list.Count > CollectionSlotCount) return;
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].TokenType != TokenType.DataDictionary) return;
            int slot = Number(list[i].DataDictionary, "slot");
            if (slot < 1 || slot >= collectionUrls.Length || Text(list[i].DataDictionary, "id") == "") return;
        }
        collectionName = Text(collection.DataDictionary, "title");
        collectionMembers = list;
        collectionPages = new DataDictionary();
        collectionMatches = new int[list.Count];
        FilterCollection();
    }

    public void ToggleCollection()
    {
        if (!HasCollection() || waiting || adding) return;
        collectionOpen = !collectionOpen;
        Render();
        if (collectionOpen) PositionCollection();
    }

    public void CollectionSearchChanged()
    {
        if (!HasCollection() || waiting || adding || !overlay.activeSelf) return;
        if (!vrInputMode && pinyinCollectionField != null)
        {
            pinyinValues[CollectionInput] = collectionSearch.text;
            RefreshPinyinLabel(CollectionInput);
        }
        string query = collectionSearch.text.Trim().Replace("　", " ").ToLowerInvariant();
        if (query == collectionQuery)
        {
            collectionReset.interactable = collectionSearch.text != "";
            return;
        }
        collectionQuery = query;
        collectionOpen = true;
        FilterCollection();
        Render();
        PositionCollection();
    }

    public void ResetCollectionSearch()
    {
        if (!HasCollection() || waiting || adding) return;
        collectionQuery = "";
        ClearPinyinValue(CollectionInput);
        collectionSearch.text = "";
        FilterCollection();
        Render();
        if (collectionOpen) PositionCollection();
    }

    private void FilterCollection()
    {
        string[] words = collectionQuery.Split(' ');
        collectionMatchCount = 0;
        for (int i = 0; i < collectionMembers.Count; i++)
        {
            string title = Text(collectionMembers[i].DataDictionary, "title").ToLowerInvariant();
            bool match = true;
            for (int j = 0; j < words.Length; j++)
                if (words[j] != "" && !title.Contains(words[j])) { match = false; break; }
            if (match) collectionMatches[collectionMatchCount++] = i;
        }
    }

    private void PositionCollection()
    {
        string active = Text(current, "videoId");
        int index = 0;
        if (collectionQuery == "")
            for (int i = 0; i < collectionMatchCount; i++)
                if (Text(collectionMembers[collectionMatches[i]].DataDictionary, "id") == active) { index = i; break; }
        float height = collectionScroll.viewport.rect.height;
        float offset = Mathf.Clamp(index * CollectionRowPitch - (height - CollectionRowPitch) * .5f,
                                   0f, Mathf.Max(0f, collectionContent.rect.height - height));
        collectionScroll.velocity = Vector2.zero;
        collectionContent.anchoredPosition = new Vector2(0, offset);
        RenderCollectionRows();
    }

    public void RenderCollectionRows()
    {
        if (!collectionOpen || !HasCollection() || !collectionPicker.gameObject.activeInHierarchy) return;
        int start = Mathf.Clamp(Mathf.FloorToInt(collectionContent.anchoredPosition.y / CollectionRowPitch),
                                0, Mathf.Max(0, collectionMatchCount - 1));
        if (start == collectionFirst) return;
        collectionFirst = start;
        string active = Text(current, "videoId");
        for (int i = 0; i < collectionRows.Length; i++)
        {
            int match = start + i;
            Button row = collectionRows[i];
            row.gameObject.SetActive(match < collectionMatchCount);
            if (match >= collectionMatchCount) continue;
            int index = collectionMatches[match];
            DataDictionary member = collectionMembers[index].DataDictionary;
            bool picked = Text(member, "id") == active;
            SetTop((RectTransform)row.transform, -match * CollectionRowPitch);
            row.image.color = picked ? selectedColor : rowColor;
            collectionRowTitles[i].text = Content(collectionRowTitles[i], (index + 1) + "  " + Text(member, "title"));
            collectionRowMarks[i].text = Ui(collectionRowMarks[i], picked ? "当前视频" : "");
        }
    }

    private void OpenCollectionRow(int index)
    {
        if (!collectionOpen || !HasCollection() || waiting || adding || collectionFirst < 0) return;
        int match = collectionFirst + index;
        if (match >= collectionMatchCount) return;
        DataDictionary member = collectionMembers[collectionMatches[match]].DataDictionary;
        string identity = Text(member, "id");
        collectionOpen = false;
        ResetCollectionSearch();
        if (identity == Text(current, "videoId")) return;
        DataToken body, parts;
        if (collectionPages.TryGetValue(identity, TokenType.DataDictionary, out body) &&
            body.DataDictionary.TryGetValue("fullParts", TokenType.DataList, out parts))
        {
            partList = parts.DataList;
            ShowPartsPage(body.DataDictionary, 1);
            if (room888 != null) room888.RefreshParts();
            return;
        }
        RequestPage(collectionUrls[Number(member, "slot")], "link", "", "", identity);
    }

    public void CollectionRow0() { OpenCollectionRow(0); }
    public void CollectionRow1() { OpenCollectionRow(1); }
    public void CollectionRow2() { OpenCollectionRow(2); }
    public void CollectionRow3() { OpenCollectionRow(3); }
    public void CollectionRow4() { OpenCollectionRow(4); }
    public void CollectionRow5() { OpenCollectionRow(5); }
    public void CollectionRow6() { OpenCollectionRow(6); }
    public void CollectionRow7() { OpenCollectionRow(7); }

    private void MovePage(int offset)
    {
        if (mode == Ranking || waiting || adding || current == null) return;
        int page = Number(current, "page"), next = page + offset;
        if (next < 1 || (offset > 0 && !HasNextPage())) return;
        if (partList != null) { ShowPartsPage(current, next); return; }
        DataToken cached;
        if (pages.TryGetValue(next.ToString(), TokenType.DataDictionary, out cached)) { ShowPage(cached.DataDictionary); return; }
        RequestPage(pageActions[Number(current, "slot") * ActionsPerPage + (offset > 0 ? 1 : 0)],
                    Kind(), Text(current, "browseId"), Text(current, "ownerId"));
    }
    public void BackToAuthors()
    {
        if (waiting || adding || authorPage == null) return;
        DataDictionary saved = authorPage; authorPage = null; mode = Author;
        FadeModeChange();
        ClearBrowse(); ResetInput(); ShowPage(saved);
    }
    private string AtlasKey()
    {
        if (current == null) return "";
        if (mode == Ranking) return RankingKey(current);
        return Text(current, "browseId") + ":" + Number(current, "page") + ":" + Number(current, "slot");
    }

    private string RankingKey(DataDictionary chart)
    {
        DataToken generated;
        return chart != null && chart.TryGetValue("generatedAt", TokenType.Double, out generated) ?
            "ranking:" + generated.Double.ToString("0") : "";
    }

    public Texture GetRankingAtlas(string key)
    {
        return rankingAtlas != null && rankingAtlasKey == key ? rankingAtlas.Result : null;
    }

    private bool ApplyCachedAtlas()
    {
        string key = AtlasKey();
        if (mode == Ranking)
        {
            var owner = sharedUrlConfig == null ? this : sharedUrlConfig;
            var atlas = owner.GetRankingAtlas(key);
            if (atlas == null) return false;
            ApplyAtlas(atlas);
            return true;
        }
        for (int i = 0; i < atlasCache.Length; i++)
            if (atlasCache[i] != null && atlasKeys[i] == key) { ApplyAtlas(atlasCache[i].Result); return true; }
        return false;
    }
    public void DispatchAtlas()
    {
        if (requestedRankingKey != "")
        {
            DispatchRankingAtlas();
            if (overlay.activeSelf && !closing && current != null && mode != Ranking && Flag(current, "atlas"))
                requests.QueueImage(this, nameof(DispatchAtlas));
            return;
        }
        if (!overlay.activeSelf || closing || current == null || mode == Ranking || downloader == null || ApplyCachedAtlas()) return;
        DataToken received;
        if (!Flag(current, "atlas") || !current.TryGetValue("received", TokenType.Double, out received) ||
            Time.realtimeSinceStartup - received.Double > AtlasMaxAge) return;
        VRCUrl url = atlasUrls[Number(current, "slot")];
        if (VRCUrl.IsNullOrEmpty(url)) return;
        imageReply = NewReceiver(++imageToken);
        if (imageReply == null) return;
        imageStarted = Time.realtimeSinceStartup;
        pendingImage = downloader.DownloadImage(url, null,
                       (VRC.Udon.Common.Interfaces.IUdonEventReceiver)imageReply, new TextureInfo());
    }

    private void DispatchRankingAtlas()
    {
        string key = requestedRankingKey;
        requestedRankingKey = "";
        int slot = Number(rankingCatalog, "atlasSlot");
        if (downloader == null || pendingRankingAtlas != null || key != RankingKey(rankingCatalog) ||
            rankingAtlasUrls == null || slot < 1 || slot >= rankingAtlasUrls.Length) return;
        VRCUrl url = rankingAtlasUrls[slot];
        if (VRCUrl.IsNullOrEmpty(url)) return;
        rankingReply = NewReceiver(++pendingRankingToken);
        if (rankingReply == null) return;
        rankingReply.rankingAtlas = true;
        pendingRankingKey = key;
        rankingAtlasStarted = Time.realtimeSinceStartup;
        pendingRankingAtlas = downloader.DownloadImage(url, null,
                       (VRC.Udon.Common.Interfaces.IUdonEventReceiver)rankingReply, new TextureInfo());
    }

    public void ReceiveRankingAtlas(int token, IVRCImageDownload result)
    {
        if (token != pendingRankingToken || pendingRankingAtlas == null)
        { if (result != null) result.Dispose(); return; }
        pendingRankingAtlas = null;
        rankingReply = null;
        if (result == null || result.Result == null || result.Result.width != 1600 || result.Result.height != 900)
        {
            if (result != null) result.Dispose();
            rankingAtlasRetryAt = Time.realtimeSinceStartup + 15f;
            return;
        }
        if (pendingRankingKey != RankingKey(rankingCatalog)) { result.Dispose(); return; }
        if (rankingAtlas != null) rankingAtlas.Dispose();
        rankingAtlas = result;
        rankingAtlasKey = pendingRankingKey;
    }
    private void StopAtlas(bool clearCovers = true)
    {
        rankingTexture = null;
        imageToken++;
        if (requests != null && requestedRankingKey == "") requests.CancelImage(this);
        if (imageReply != null) imageReply.Retire();
        imageReply = null;
        if (pendingImage != null) pendingImage.Dispose();
        pendingImage = null;
        if (clearCovers && covers != null)
            for (int i = 0; i < covers.Length; i++)
                if (covers[i] != null) { covers[i].texture = null; covers[i].gameObject.SetActive(false); }
    }
    public void ReceiveAtlas(int token, IVRCImageDownload result)
    {
        if (token != imageToken || imageReply == null || !overlay.activeSelf)
        { if (result != null) result.Dispose(); return; }
        imageReply = null; pendingImage = null;
        if (result == null) return;
        var grid = AtlasGrid();
        if (result.Result == null || result.Result.width != grid.x * 160 ||
            result.Result.height != grid.y * 90)
        { result.Dispose(); return; }
        if (atlasCache[atlasCursor] != null) atlasCache[atlasCursor].Dispose();
        atlasCache[atlasCursor] = result; atlasKeys[atlasCursor] = AtlasKey();
        atlasCursor = (atlasCursor + 1) % atlasCache.Length;
        ApplyAtlas(result.Result);
    }
    private void ApplyAtlas(Texture texture)
    {
        DataList items = Items();
        if (items == null || texture == null) return;
        var grid = AtlasGrid();
        if (mode == Ranking) rankingTexture = texture;
        int count = mode == Ranking ? VisibleRankingRows() : Mathf.Min(items.Count, covers.Length);
        for (int i = 0; i < count; i++)
        {
            int index = ResultIndex(i);
            if (index < items.Count) SetCover(i, index, texture, grid);
        }
    }

    private void SetCover(int row, int index, Texture texture, Vector2Int grid)
    {
        float width = grid.x * 160f, height = grid.y * 90f;
        covers[row].texture = texture;
        covers[row].uvRect = new Rect((index % grid.x * 160 + .5f) / width,
            ((grid.y - 1 - index / grid.x) * 90 + .5f) / height, 159f / width, 89f / height);
        covers[row].gameObject.SetActive(true);
    }

    private bool InQueue(string id)
    {
        if (room888 != null) return room888.Contains(id);
        if (session == null || id == "") return false;
        if (Text(session.Current, "id") == id) return true;
        DataList waitingSongs = session.Waiting;
        for (int i = 0; i < waitingSongs.Count; i++)
            if (Text(waitingSongs[i].DataDictionary, "id") == id) return true;
        return false;
    }
    private bool Playable(DataDictionary row)
    {
        string id = Text(row, "id");
        return !Flag(row, "unavailable") && (id.StartsWith("bili:") || id.StartsWith("bili-live:"));
    }
    private void MarkRow(int index, bool value)
    {
        DataDictionary row = Items()[index].DataDictionary;
        string id = Text(row, "id");
        if (value && !selected.ContainsKey(id))
        {
            if (selected.Count >= 128) { Status("一次最多选择 128 条"); return; }
            int rank = HasCollection() ? maxRank + 1 : (Number(current, "page") - 1) * RowsPerPage(Kind()) + index;
            selected.SetValue(id, rank); selectedOrder.SetValue(rank, row); maxRank = Mathf.Max(maxRank, rank);
        }
        else if (!value)
            RemoveSelection(id);
    }
    private void ToggleRow(int index)
    {
        if (mode == Ranking) return;
        DataList items = Items();
        if (adding || waiting || items == null || index >= items.Count || mode == Author) return;
        DataDictionary row = items[index].DataDictionary; string id = Text(row, "id");
        if (Playable(row) && !InQueue(id)) MarkRow(index, !selected.ContainsKey(id));
        Render();
    }
    public void TogglePage()
    {
        DataList items = Items();
        if (adding || waiting || items == null || mode == Author || mode == Ranking) return;
        bool select = false;
        for (int i = 0; i < items.Count; i++)
        {
            DataDictionary row = items[i].DataDictionary; string id = Text(row, "id");
            if (Playable(row) && !InQueue(id) && !selected.ContainsKey(id)) select = true;
        }
        for (int i = 0; i < items.Count; i++)
        {
            DataDictionary row = items[i].DataDictionary;
            if (Playable(row) && !InQueue(Text(row, "id"))) MarkRow(i, select);
        }
        Render();
    }
    private void ActivateRow(int index, bool playIfIdle = true)
    {
        if (mode == Ranking && (index >= VisibleRankingRows() || closing)) return;
        index = ResultIndex(index);
        DataList items = Items();
        if (adding || waiting || items == null || index >= items.Count) return;
        DataDictionary row = items[index].DataDictionary;
        if (mode == Author)
            RequestPage(pageActions[Number(current, "slot") * ActionsPerPage + 2 + index], "creator", "", Text(row, "id"));
        else if (Playable(row) && !InQueue(Text(row, "id")))
        {
            if (room888 != null && playIfIdle)
            {
                room888.RequestSong(Number(row, "playIndex"), Text(row, "id"), Text(row, "title"),
                    Text(row, "singer"), Number(row, "partsSlot"));
                Render();
                return;
            }
            batch = new DataList(); batch.Add(row); StartBatch();
        }
    }
    private void ToggleFavorite(int index)
    {
        if (mode == Ranking && (index >= VisibleRankingRows() || closing)) return;
        index = ResultIndex(index);
        DataList items = Items();
        if (library == null || !overlay.activeSelf || adding || waiting || mode == Author ||
            items == null || index >= items.Count) return;
        DataDictionary row = items[index].DataDictionary;
        string id = Text(row, "id");
        string title = Text(row, "title");
        string singer = Text(row, "singer");
        if (Playable(row) && library.IsBilibiliVideoId(id) && library.CanFavoriteSong(id, title, singer))
            library.ToggleSongFavorite(id, title, singer);
    }

    public void RefreshFavoriteViews()
    {
        if (library == null || favoriteButtons == null || favoriteLabels == null || !overlay.activeSelf) return;
        DataList items = Items();
        int count = items == null || waiting || mode == Author ? 0 : items.Count;
        for (int i = 0; i < favoriteButtons.Length; i++)
        {
            int index = ResultIndex(i);
            DataDictionary row = index < count && (mode != Ranking || i < VisibleRankingRows()) ?
                items[index].DataDictionary : null;
            string id = Text(row, "id");
            bool visible = row != null && Playable(row) && library.IsBilibiliVideoId(id);
            favoriteButtons[i].gameObject.SetActive(visible);
            if (!visible) continue;
            bool favorite = library.IsFavorite(id);
            favoriteLabels[i].text = Ui(favoriteLabels[i], favorite ? "★" : "☆");
            Paint(favoriteLabels[i], favorite ? new Color(1f, .79f, .35f) : new Color(.71f, .76f, .82f));
            favoriteButtons[i].interactable = !adding && library.CanFavoriteSong(id, Text(row, "title"), Text(row, "singer"));
        }
    }

    public void AddSelected()
    {
        if (mode == Ranking || adding || waiting || (session == null && room888 == null)) return;
        if (mode == Direct)
        {
            submitQueued = false;
            ValueChanged();
            if (session != null && session.RequestDirectTicket(acceptedUrl) <= 0) Status(session.StatusMessage);
            return;
        }
        if (mode == Link && Number(current, "total") == 1 && !HasCollection()) { ActivateRow(0, false); return; }
        if (selected.Count == 0) return;
        batch = new DataList();
        for (int i = 0; i <= maxRank; i++)
        {
            DataToken row;
            if (selectedOrder.TryGetValue(i, TokenType.DataDictionary, out row)) batch.Add(row);
        }
        StartBatch();
    }
    private void StartBatch()
    {
        if (batch.Count == 0) return;
        adding = true; batchAt = ticket = 0; nextAddAt = Time.realtimeSinceStartup;
        Status(""); Render();
    }
    private void RemoveSelection(string id)
    {
        DataToken rank;
        if (selected.TryGetValue(id, out rank)) selectedOrder.Remove(rank);
        selected.Remove(id);
        while (HasCollection() && maxRank >= 0 && !selectedOrder.ContainsKey(maxRank)) maxRank--;
    }
    private void EndBatch(string error)
    { adding = false; ticket = 0; Status(error); Render(); }
    private void PumpBatch()
    {
        if (ticket > 0)
        {
            if (session.CompletedRequestId != ticket)
            {
                if (!session.RequestPending(ticket)) EndBatch("入队结果未确认，请检查播放队列");
                return;
            }
            string result = session.CompletedRequestMessage;
            if (!session.CompletedRequestConfirmed || (!result.StartsWith("已点歌") && !result.Contains("已在")))
            { EndBatch(result); return; }
            RemoveSelection(addingId); ticket = 0; batchAt++; nextAddAt = Time.realtimeSinceStartup + .1f;
        }
        if (batchAt >= batch.Count) { EndBatch(""); return; }
        if (Time.realtimeSinceStartup < nextAddAt) return;
        DataDictionary row = batch[batchAt].DataDictionary;
        addingId = Text(row, "id");
        if (InQueue(addingId)) { RemoveSelection(addingId); batchAt++; return; }
        if (room888 != null)
        {
            if (!room888.EnqueueSong(Number(row, "playIndex"), addingId, Text(row, "title"),
                Text(row, "singer"), Number(row, "partsSlot")))
            { EndBatch("加入 888 待播失败，请重试"); return; }
            RemoveSelection(addingId); batchAt++; nextAddAt = Time.realtimeSinceStartup + .1f;
            return;
        }
        ticket = session.RequestSongTicket(Number(row, "playIndex"), addingId, Text(row, "title"), Text(row, "singer"));
        if (ticket < 0) EndBatch(session.StatusMessage);
    }
    private void Update()
    {
        TickBrowser();
    }

    private void TickBrowser()
    {
        TickPanelTransition(Time.unscaledDeltaTime);
        if (pinyinEditingInput >= 0 && !CanEditPinyin(pinyinEditingInput)) DismissBiliPinyin();
        if (submitQueued) ReadInput();
        float now = Time.realtimeSinceStartup;
        UpdateCenteredProgress(now);
        if (pendingRankingAtlas != null && now - rankingAtlasStarted >= RequestTimeout)
        {
            pendingRankingToken++;
            if (rankingReply != null) rankingReply.Retire();
            rankingReply = null;
            pendingRankingAtlas.Dispose();
            pendingRankingAtlas = null;
            rankingAtlasRetryAt = now + 15f;
        }
        if (mode == Ranking && overlay.activeInHierarchy && !closing)
        {
            ReadSharedRanking();
            if (rankingTexture == null && current != null) QueueRankingAtlas();
        }
        if (waiting && !pinyinSearchPending && now - listStarted >= RequestTimeout)
        { StopPage(); Status("读取超时，请重试"); Render(); }
        if (imageReply != null && now - imageStarted >= RequestTimeout)
        {
            imageReply.Retire(); imageReply = null;
            if (pendingImage != null) pendingImage.Dispose();
            pendingImage = null;
        }
        if (adding) PumpBatch();
    }

    private void FadeModeChange()
    {
        if (room888 != null || transition < 1f || modeContentGroups == null) return;
        modeTransition = Mathf.Min(modeTransition, .55f);
        ApplyModeTransition();
    }

    private void ApplyModeTransition()
    {
        float alpha = modeTransition * modeTransition * (3f - 2f * modeTransition);
        for (int i = 0; i < modeContentGroups.Length; i++)
            modeContentGroups[i].alpha = alpha;
    }

    private void TickPanelTransition(float delta)
    {
        if (panelGroup == null || !overlay.activeSelf) return;
        float target = closing ? 0f : 1f;
        if (transition != target)
        {
            transition = Mathf.MoveTowards(transition, target, delta / (closing ? CloseDuration : OpenDuration));
            ApplyPanelTransition();
        }
        if (modeTransition < 1f)
        {
            modeTransition = Mathf.MoveTowards(modeTransition, 1f, delta / OpenDuration);
            ApplyModeTransition();
        }
        if (closing && transition <= 0f)
        {
            overlay.SetActive(false);
            closing = false;
            StopAtlas();
        }
    }

    public void ApplyPanelTransition()
    {
        if (panelGroup == null) return;
        bool preview = room888 != null && room888.IsScreenViewOpen();
        if (preview) CloseBiliPinyin();
        panelGroup.alpha = preview ? 0f : transition * transition * (3f - 2f * transition);
        panelGroup.interactable = !preview && !closing;
        panelGroup.blocksRaycasts = !preview && !closing;
    }
    private void OnDestroy()
    {
        StopPage(); StopAtlas();
        if (requests != null) requests.CancelImage(this);
        if (rankingReply != null) rankingReply.Retire();
        if (pendingRankingAtlas != null) pendingRankingAtlas.Dispose();
        if (rankingAtlas != null) rankingAtlas.Dispose();
        for (int i = 0; i < atlasCache.Length; i++) if (atlasCache[i] != null) atlasCache[i].Dispose();
        if (downloader != null) downloader.Dispose();
    }
    private void Status(string value)
    {
        if (room888 != null) room888.SetStatusFrom(this, value);
        else if (session != null && session.view != null && session.view.panel != null)
            session.view.panel.ShowStatusFrom(this, value);
    }
    private void ResetScroll()
    {
        rankingFirst = 0;
        if (rowScroll != null) rowScroll.velocity = Vector2.zero;
        if (rowContent != null) rowContent.anchoredPosition = Vector2.zero;
    }
    private void RefreshEntries()
    {
        if (entryButtons == null || entryButtons.Length != 2 || entryLabels == null || entryLabels.Length != 2) return;
        int active = overlay.activeSelf && !closing ? (mode == Direct ? 1 : 0) : -1;
        for (int i = 0; i < entryButtons.Length; i++)
        {
            bool picked = i == active;
            Paint(entryButtons[i].image, picked ? new Color(.565f, .784f, 1f) : rowColor);
            Paint(entryLabels[i], picked ? new Color(.039f, .082f, .149f) : new Color(.961f, .969f, .98f));
        }
    }

    private void LayoutResults()
    {
        var input = (RectTransform)inputArea.transform;
        float headingSpace = room888 != null && !heading.gameObject.activeSelf ? 44f : 0f;
        float inputTop = (mode == Direct ? -70f : mode == Link || mode == Favorite ? -109f : -154f) + headingSpace;
        SetTop(input, inputTop);
        if (rowScroll == null || rowScroll.viewport == null || rowContent == null) return;

        var fieldRect = (RectTransform)field.transform;
        float inputBottomPadding = !centerRoomSearchProgress &&
                                   pinyinProgressRow != null && pinyinProgressRow.activeSelf ? 52f : 16f;
        float top = mode == Ranking ? -112f + headingSpace :
            inputTop + fieldRect.anchoredPosition.y - fieldRect.rect.height - inputBottomPadding;
        var title = (RectTransform)((Component)listTitle).transform;
        bool collection = HasCollection();
        title.sizeDelta = new Vector2(collection ? 505f : 566f, title.sizeDelta.y);
        if (collection)
        {
            var searchRow = (RectTransform)collectionSearch.transform.parent;
            SetTop(searchRow, top);
            top -= searchRow.rect.height + 8f;
            SetTop((RectTransform)collectionToggle.transform, top);
            if (room888 == null) SetTop((RectTransform)((Component)collectionVideoTitle).transform, top - 22f);
            else top -= ((RectTransform)collectionToggle.transform).rect.height + 8f;
        }
        SetTop(title, top);
        if (listTitle.gameObject.activeSelf && listTitle.text != "") top -= title.rect.height + 8f;

        var pager = (RectTransform)pageBar.transform;
        var submit = (RectTransform)submitButton.transform;
        float bottom = 14f - ((RectTransform)overlay.transform).rect.height;
        bool hasSubmit = submit.gameObject.activeSelf;
        float submitTop = bottom + submit.rect.height;
        float pagerTop = hasSubmit ? submitTop + pager.rect.height + 8f :
                         bottom + ((RectTransform)previousButton.transform).rect.height;
        SetTop(submit, submitTop);
        SetTop(pager, pagerTop);
        float listBottom = pageBar.activeSelf ? pagerTop + 12f : hasSubmit ? submitTop + 12f : bottom;
        float resultHeight = Mathf.Max(0f, top - listBottom);
        if (centerRoomSearchProgress && pinyinProgressRow != null)
        {
            SetTop((RectTransform)pinyinProgressRow.transform, (top + listBottom) * .5f);
            rowScroll.viewport.gameObject.SetActive(!HasCenteredBiliSearch());
        }
        if (collection && collectionOpen && !waiting)
        {
            float pickerHeight = Mathf.Min(322f, resultHeight);
            SetListBounds(collectionPicker, top, pickerHeight);
            float header = room888 == null ? 44f : 8f;
            SetListBounds(collectionScroll.viewport, -header, Mathf.Max(0f, pickerHeight - header - 8f));
            if (room888 == null)
                SetListBounds((RectTransform)((Component)collectionEmpty).transform, -header, Mathf.Max(0f, pickerHeight - header - 8f));
        }
        if (waiting && room888 == null)
            SetListBounds((RectTransform)((Component)statusText).transform, top, resultHeight);
        float contentHeight = rowContent.rect.height;
        float listHeight = Mathf.Min(contentHeight, resultHeight);
        SetListBounds(rowScroll.viewport, top, listHeight);
        if (rowScrollbar != null)
        {
            SetListBounds((RectTransform)rowScrollbar.transform, top, listHeight);
            rowScrollbar.SetActive(!waiting && ScrollResults() && contentHeight > listHeight);
        }
    }

    private void SetTop(RectTransform rect, float top)
    { rect.anchoredPosition = new Vector2(rect.anchoredPosition.x, top); }

    private void SetListBounds(RectTransform rect, float top, float height)
    {
        SetTop(rect, top);
        rect.sizeDelta = new Vector2(rect.sizeDelta.x, height);
    }

    private void RenderCollection()
    {
        if (collectionSearch == null) return;
        bool visible = HasCollection();
        collectionSearch.transform.parent.gameObject.SetActive(visible);
        collectionToggle.gameObject.SetActive(visible);
        collectionVideoTitle.gameObject.SetActive(room888 == null && visible && !waiting);
        bool pickerVisible = visible && collectionOpen && !waiting;
        var motion = library != null && library.panel != null ? library.panel.motion : null;
        if (motion == null || !motion.Layer(2, pickerVisible, !visible || waiting))
            collectionPicker.gameObject.SetActive(pickerVisible);
        if (!visible) return;
        ApplyCollectionInputMode();
        collectionSearch.interactable = !waiting && !adding;
        collectionReset.interactable = !waiting && !adding && collectionSearch.text != "";
        collectionToggle.interactable = !waiting && !adding;
        collectionPlaceholder.text = Ui(collectionPlaceholder, "搜索合集视频标题");
        collectionResetText.text = Ui(collectionResetText, "重置");
        collectionVideoTitle.text = Content(collectionVideoTitle, Text(current, "title"));
        string identity = Text(current, "videoId");
        int position = 0;
        for (int i = 0; i < collectionMembers.Count; i++)
            if (Text(collectionMembers[i].DataDictionary, "id") == identity) { position = i + 1; break; }
        collectionToggleText.text = Ui(collectionToggleText,
            "切换视频 · " + position + " / " + collectionMembers.Count) + (collectionOpen ? "  ▴" : "  ▾");
        if (!collectionOpen || waiting) return;
        collectionTitle.text = Ui(collectionTitle, collectionName == "" ? "合集" : "合集 · " + collectionName);
        string count = collectionQuery == "" ? "共 " + collectionMembers.Count + " 个视频" :
            "找到 " + collectionMatchCount + " 个视频";
        if (room888 != null)
        {
            string name = collectionName == "" ? "合集" : collectionName;
            room888.SetCatalogSummary(1, name + " · " + (collectionMatchCount == 0 ? "没有匹配的视频" : count));
            collectionTitle.gameObject.SetActive(false);
            collectionCount.gameObject.SetActive(false);
        }
        else collectionCount.text = Ui(collectionCount, count);
        collectionEmpty.gameObject.SetActive(room888 == null && collectionMatchCount == 0);
        collectionEmpty.text = Ui(collectionEmpty, "没有匹配的视频");
        collectionContent.sizeDelta = new Vector2(collectionContent.sizeDelta.x, collectionMatchCount * CollectionRowPitch);
        collectionFirst = -1;
    }

    public void RefreshLanguage() { Render(); }

    private int ResultIndex(int row) { return mode == Ranking ? rankingFirst + row : row; }

    private int VisibleRankingRows()
    {
        return rowScroll == null || rowScroll.viewport == null ? rows.Length :
            Mathf.Min(rows.Length, Mathf.CeilToInt(rowScroll.viewport.rect.height / RowPitch) + 3);
    }

    private int FirstRankingRow()
    {
        DataList items = Items();
        if (rowContent == null || items == null) return 0;
        return Mathf.Clamp(Mathf.FloorToInt(rowContent.anchoredPosition.y / RowPitch) - 1, 0, items.Count - 1);
    }

    public void ScrollRankingRows()
    {
        if (mode != Ranking || closing || !overlay.activeSelf) return;
        int first = FirstRankingRow();
        if (first == rankingFirst) return;
        rankingFirst = first;
        RenderRows(false, false, false, false, RowPitch, RowHeight);
    }

    public void Render()
    {
        if (!overlay.activeSelf) return;
        RefreshEntries();
        bool direct = mode == Direct, author = mode == Author, creator = mode == Creator, ranking = mode == Ranking;
        bool collection = HasCollection();
        bool single = mode == Link && Number(current, "total") == 1 && !collection;
        bool canSelect = !direct && !author && !single && !ranking;
        bool compactRows = mode == Favorite || mode == Link && !single;
        int rowPitch = collection ? 80 : compactRows ? ListRowPitch : RowPitch;
        int rowHeight = collection ? 74 : compactRows ? ListRowHeight : RowHeight;
        DataList items = Items(); int count = items == null ? 0 : items.Count;
        if (rowScroll != null) rowScroll.vertical = !waiting && ScrollResults();
        if (rowContent != null) rowContent.sizeDelta = new Vector2(rowContent.sizeDelta.x, count > 0 ? (count - 1) * rowPitch + rowHeight : 0);
        heading.text = Ui(heading, direct ? "直链播放" : "B站播放");
        tabBar.SetActive(!direct); searchKinds.SetActive(mode == Video || author);
        inputArea.SetActive(!ranking);
        if (pinyinSearchButton != null) pinyinSearchButton.interactable = !waiting && !adding &&
            pinyinSearchTransport != null && !pinyinSearchTransport.Busy;
        RefreshPinyinProgress();
        bool centeredSearch = HasCenteredBiliSearch();
        int activeTab = mode == Link ? 1 : mode == Favorite ? 2 : ranking ? -1 : 0;
        for (int i = 0; i < tabButtons.Length; i++)
        {
            tabButtons[i].interactable = !adding && i != activeTab;
            PaintModeTab(tabButtons[i], i == activeTab);
        }
        if (rankingTab != null)
        {
            rankingTab.interactable = !adding && !ranking;
            PaintModeTab(rankingTab, ranking);
        }
        kindButtons[0].interactable = !adding && mode != Video; kindButtons[1].interactable = !adding && !author;
        PaintModeTab(kindButtons[0], mode == Video);
        PaintModeTab(kindButtons[1], author);
        creatorBack.SetActive(creator);
        string title = Text(current, "title");
        string caption = "";
        if (creator && count > 0)
        {
            if (Flag(current, "complete")) caption = title + " · 已加载全部投稿";
            else if (!Flag(current, "hasNext") && !Flag(current, "filtered")) caption = title + " · 完整性待核对";
            else if (Number(current, "total") > 0) caption = title + " · " + Number(current, "total") + " 条投稿";
        }
        if (mode == Link && !single && count > 0) caption = "分 P 列表 · 共 " + Number(current, "total") + " P";
        if (ranking) caption = count == 0 ? "B站排行榜暂未就绪" :
            "全站排行榜 · " + count + " 条" + (Flag(current, "stale") ? " · 上次更新" : "");
        else if (current != null && count == 0) caption = "没有找到内容";
        else if (room888 != null && current == null)
            caption = mode == Favorite ? "暂无收藏视频" : mode == Link ? "粘贴链接后按回车" :
                      pinyinSearchPending ? "正在搜索 B 站…" : UsesBiliPinyinInput()
                      ? "选词后点搜索" : "输入关键词后按回车";
        listTitle.text = caption == "" ? Content(listTitle, title) : Ui(listTitle, caption);
        listTitle.alignment = collection ? TextAlignmentOptions.TopLeft : TextAlignmentOptions.MidlineLeft;
        listTitle.gameObject.SetActive(room888 == null && !waiting);
        statusText.gameObject.SetActive(room888 == null && waiting && !centeredSearch);
        if (room888 == null && library != null && library.panel != null)
            library.panel.Reveal(statusText.gameObject, waiting && !centeredSearch ? "loading" : "", 0);
        if (room888 != null)
        {
            string summary = caption == "" ? title : collection && title != "" && !waiting ? title + " · " + caption : caption;
            if (summary == "" && count > 0) summary = (author ? "UP 主 · " : "B 站视频 · ") + Number(current, "total") + " 条";
            if (!waiting && selected != null && selected.Count > 0) summary += (summary == "" ? "" : " · ") + "已选 " + selected.Count + " 项";
            if (!collection || !collectionOpen || waiting) room888.SetCatalogSummary(1, centeredSearch ? "" : summary);
        }
        else if (waiting && !centeredSearch)
        {
            statusText.alignment = TextAlignmentOptions.Center;
            statusText.text = Ui(statusText, "加载中…");
        }
        selectPage.SetActive(!centeredSearch && canSelect && count > 0);
        int page = Number(current, "page"), total = Number(current, "total");
        pageBar.SetActive(!centeredSearch && current != null && !single && !ranking &&
                          (room888 == null || page > 1 || HasNextPage() || canSelect && count > 0));
        int upstreamPages = Number(current, "pages");
        int pagesCount = creator || (mode == Video || author) && upstreamPages > 0 ? upstreamPages :
                         Mathf.CeilToInt(total / (float)RowsPerPage(Kind()));
        pageText.text = Ui(pageText, pagesCount > 0 ? page + " / " + pagesCount : "第 " + page + " 页");
        previousButton.interactable = !adding && !waiting && page > 1;
        nextButton.interactable = !adding && !waiting && HasNextPage();
        bool hasSelection = selected != null && selected.Count > 0;
        submitButton.gameObject.SetActive(!centeredSearch && !author && !ranking &&
                                          (room888 == null || direct || count > 0 || hasSelection));
        submitButton.interactable = !adding && !waiting && (direct || single && count == 1 && Playable(items[0].DataDictionary) ||
                                     hasSelection);
        submitText.text = Ui(submitText, direct || single ? "加入待播" : hasSelection
                          ? "加入选中项（" + selected.Count + "）" : "加入选中项");
        RenderCollection();
        LayoutResults();
        RenderCollectionRows();
        if (ranking) rankingFirst = FirstRankingRow();
        RenderRows(author, collection, single, canSelect, rowPitch, rowHeight);
    }

    private void RenderRows(bool author, bool collection, bool single, bool canSelect, int rowPitch, int rowHeight)
    {
        bool ranking = mode == Ranking;
        DataList items = Items();
        int count = items == null ? 0 : items.Count;
        int visibleRows = ranking ? VisibleRankingRows() : rows.Length;
        Color checkFill = submitButton.image.color;
        Color uncheckedFill = new Color(.17f, .19f, .22f, 1f);
        EmoKtvPanel panel = library == null ? null : library.panel;
        for (int i = 0; i < rows.Length; i++)
        {
            int index = ResultIndex(i);
            bool visible = !waiting && i < visibleRows && index < count;
            rows[i].SetActive(visible);
            if (!visible) { if (panel != null) panel.Reveal(rows[i], "", i); continue; }
            var rowRect = (RectTransform)rows[i].transform;
            SetListBounds(rowRect, -index * rowPitch, rowHeight);
            DataDictionary row = items[index].DataDictionary; string id = Text(row, "id");
            bool queued = InQueue(id), enabled = !adding && !waiting && Playable(row) && !queued;
            bool picked = selected != null && selected.ContainsKey(id);
            int part = Number(row, "part");
            string partTitle = Text(row, "partTitle");
            string rowTitle = mode == Link && !single ? "P" + part + "  " + partTitle : Text(row, "title");
            if (ranking) rowTitle = "#" + (index + 1).ToString("00") + "  " + rowTitle;
            if (panel != null) panel.Reveal(rows[i], ranking ? "" : mode + "|" + index + "|" + id + "|" + rowTitle, i);
            titles[i].text = id == "" && rowTitle == "视频暂不可用" ? Ui(titles[i], rowTitle) : Content(titles[i], rowTitle);
            int seconds = Number(row, "duration");
            details[i].text = id.StartsWith("bili-live:")
                ? Ui(details[i], "直播间 " + id.Substring(10) + (Flag(row, "unavailable") ? " · 未开播" : ""))
                : Content(details[i], Text(row, "singer") + (seconds > 0 ? " · " + seconds / 60 + ":" + (seconds % 60).ToString("00") : ""));
            bool showCover = mode != Link && !author;
            coverFrames[i].SetActive(showCover);
            if (ranking && rankingTexture != null) SetCover(i, index, rankingTexture, AtlasGrid());
            float textLeft = showCover ? 189 : author || single ? 18 : 61;
            var titleRect = (RectTransform)((Component)titles[i]).transform;
            var detailRect = (RectTransform)((Component)details[i]).transform;
            titleRect.anchoredPosition = new Vector2(textLeft, collection ? -7 : -11);
            detailRect.anchoredPosition = new Vector2(textLeft, collection ? -41 : -47);
            float textRight = library != null && favoriteButtons != null && Playable(row) && library.IsBilibiliVideoId(id) ? 541 : 589;
            titleRect.sizeDelta = new Vector2(textRight - textLeft, 34);
            detailRect.sizeDelta = new Vector2(textRight - textLeft, 27);
            Paint(rowImages[i], picked ? selectedColor : rowColor);
            checks[i].gameObject.SetActive(canSelect); checks[i].interactable = enabled;
            Paint(checks[i].image, picked ? checkFill : uncheckedFill);
            actions[i].gameObject.SetActive(!single || room888 != null);
            actions[i].interactable = author ? !adding && !waiting : enabled;
            actionText[i].text = Ui(actionText[i], author ? "查看投稿" : queued ? "已在队列" : Playable(row) ? "点播" : "不可用");
        }
        RefreshFavoriteViews();
    }
    private void Paint(Graphic graphic, Color color)
    {
        if (library != null && library.panel != null) library.panel.Paint(graphic, color);
        else graphic.color = color;
    }

    private void PaintModeTab(Button button, bool selected)
    {
        if (room888 != null) room888.PaintTab(button.image, selected);
        else Paint(button.image, selected ? selectedColor : new Color(.16f, .19f, .22f));
    }
    public void Favorite0() { ToggleFavorite(0); }
    public void Favorite1() { ToggleFavorite(1); }
    public void Favorite2() { ToggleFavorite(2); }
    public void Favorite3() { ToggleFavorite(3); }
    public void Favorite4() { ToggleFavorite(4); }
    public void Favorite5() { ToggleFavorite(5); }
    public void Favorite6() { ToggleFavorite(6); }
    public void Favorite7() { ToggleFavorite(7); }
    public void Favorite8() { ToggleFavorite(8); }
    public void Favorite9() { ToggleFavorite(9); }
    public void Favorite10() { ToggleFavorite(10); }
    public void Favorite11() { ToggleFavorite(11); }
    public void Favorite12() { ToggleFavorite(12); }
    public void Favorite13() { ToggleFavorite(13); }
    public void Favorite14() { ToggleFavorite(14); }
    public void Favorite15() { ToggleFavorite(15); }
    public void Favorite16() { ToggleFavorite(16); }
    public void Favorite17() { ToggleFavorite(17); }
    public void Favorite18() { ToggleFavorite(18); }
    public void Favorite19() { ToggleFavorite(19); }
    public void Favorite20() { ToggleFavorite(20); }
    public void Favorite21() { ToggleFavorite(21); }
    public void Favorite22() { ToggleFavorite(22); }
    public void Favorite23() { ToggleFavorite(23); }
    public void Favorite24() { ToggleFavorite(24); }
    public void Favorite25() { ToggleFavorite(25); }
    public void Favorite26() { ToggleFavorite(26); }
    public void Favorite27() { ToggleFavorite(27); }
    public void Favorite28() { ToggleFavorite(28); }
    public void Favorite29() { ToggleFavorite(29); }

    public void Select0() { ToggleRow(0); } public void Select1() { ToggleRow(1); }
    public void Select2() { ToggleRow(2); } public void Select3() { ToggleRow(3); }
    public void Row0() { ActivateRow(0); } public void Row1() { ActivateRow(1); }
    public void Row2() { ActivateRow(2); } public void Row3() { ActivateRow(3); }
    public void Select4() { ToggleRow(4); }
    public void Row4() { ActivateRow(4); }
    public void Select5() { ToggleRow(5); }
    public void Row5() { ActivateRow(5); }
    public void Select6() { ToggleRow(6); }
    public void Row6() { ActivateRow(6); }
    public void Select7() { ToggleRow(7); }
    public void Row7() { ActivateRow(7); }
    public void Select8() { ToggleRow(8); }
    public void Row8() { ActivateRow(8); }
    public void Select9() { ToggleRow(9); }
    public void Row9() { ActivateRow(9); }
    public void Select10() { ToggleRow(10); }
    public void Row10() { ActivateRow(10); }
    public void Select11() { ToggleRow(11); }
    public void Row11() { ActivateRow(11); }
    public void Select12() { ToggleRow(12); }
    public void Row12() { ActivateRow(12); }
    public void Select13() { ToggleRow(13); }
    public void Row13() { ActivateRow(13); }
    public void Select14() { ToggleRow(14); }
    public void Row14() { ActivateRow(14); }
    public void Select15() { ToggleRow(15); }
    public void Row15() { ActivateRow(15); }
    public void Select16() { ToggleRow(16); }
    public void Row16() { ActivateRow(16); }
    public void Select17() { ToggleRow(17); }
    public void Row17() { ActivateRow(17); }
    public void Select18() { ToggleRow(18); }
    public void Row18() { ActivateRow(18); }
    public void Select19() { ToggleRow(19); }
    public void Row19() { ActivateRow(19); }
    public void Select20() { ToggleRow(20); }
    public void Row20() { ActivateRow(20); }
    public void Select21() { ToggleRow(21); }
    public void Row21() { ActivateRow(21); }
    public void Select22() { ToggleRow(22); }
    public void Row22() { ActivateRow(22); }
    public void Select23() { ToggleRow(23); }
    public void Row23() { ActivateRow(23); }
    public void Select24() { ToggleRow(24); }
    public void Row24() { ActivateRow(24); }
    public void Select25() { ToggleRow(25); }
    public void Row25() { ActivateRow(25); }
    public void Select26() { ToggleRow(26); }
    public void Row26() { ActivateRow(26); }
    public void Select27() { ToggleRow(27); }
    public void Row27() { ActivateRow(27); }
    public void Select28() { ToggleRow(28); }
    public void Row28() { ActivateRow(28); }
    public void Select29() { ToggleRow(29); }
    public void Row29() { ActivateRow(29); }
}
