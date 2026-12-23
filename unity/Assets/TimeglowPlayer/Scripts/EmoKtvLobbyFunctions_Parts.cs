using TMPro;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Data;

public partial class EmoKtvLobbyFunctions
{
    public ScrollRect partsScroll;
    public EmoKtvPartsLocator partsLocator;
    public TMP_Text partsStatus;
    public GameObject[] partRows;
    public TMP_Text[] partTitles, partCounts, partDurations, partFavoriteLabels;
    public Button[] partPlayButtons, partDisclosures, partFavoriteButtons;
    public RectTransform[] partChevrons;

    private const float PartRowHeight = 52f;
    private readonly DataList emptyParts = new DataList();
    private string partsVersion = "", expandedMember = "";
    private DataList treeRows, visibleParts;
    private int firstVisiblePart;
    private bool partsDragging;
    private float selectPartAt;

    private void ResetParts()
    {
        partsVersion = expandedMember = "";
        treeRows = visibleParts = null;
        partsDragging = false;
        selectPartAt = 0f;
        if (partsScroll != null)
        {
            partsScroll.StopMovement();
            partsScroll.content.anchoredPosition = Vector2.zero;
        }
    }

    private DataList SelectionRows()
    {
        var catalog = nativeBili == null ? null : nativeBili.selectionCatalog;
        string current = PartsTargetId();
        bool browsing = nativeBili != null && ui.NavigationSource() == 1 && nativeBili.CatalogBrowseActive();
        string version = "";
        if (catalog != null)
        {
            if (!session.HasCurrent && browsing && catalog.BrowseLoading()) return emptyParts;
            string candidate = session.HasCurrent ? Text(session.Current, "catalog") : catalog.BrowseVersion;
            var data = catalog.Get(candidate);
            if (data != null)
                version = candidate;
        }
        if (version != partsVersion)
        {
            partsVersion = version;
            expandedMember = version == "" ? "" : catalog.InitialExpandedMember(version, current);
            treeRows = null;
            visibleParts = null;
        }
        if (version != "")
        {
            if (partsLocator != null && partsLocator.FocusPending)
            {
                string member = catalog.InitialExpandedMember(version, current);
                if (member != expandedMember) { expandedMember = member; treeRows = null; }
            }
            if (treeRows == null) treeRows = catalog.BuildSelectionRows(version, expandedMember);
            return treeRows ?? emptyParts;
        }
        if (session.Sequence.Count > 0) return session.Sequence;
        var parts = browsing ? nativeBili.RoomParts() : null;
        return parts ?? emptyParts;
    }

    public void RefreshParts()
    {
        bool show = partsScroll != null && partsScroll.gameObject.activeInHierarchy && IsComprehensive();
        if (partsLocator != null) partsLocator.Prepare(PartsTargetId(), show);
        if (!show)
        {
            partsDragging = false;
            selectPartAt = 0f;
            return;
        }
        var rows = SelectionRows();
        var content = partsScroll.content;
        float viewport = partsScroll.viewport.rect.height;
        float pitch = Mathf.Max(56f, (viewport + 1f) / Mathf.Max(1, partRows.Length - 1));
        if (visibleParts != rows)
        {
            if (partsVersion == "" || visibleParts == null) content.anchoredPosition = Vector2.zero;
            partsScroll.StopMovement();
            visibleParts = rows;
        }
        float height = rows.Count == 0 ? 0f : (rows.Count - 1) * pitch + PartRowHeight;
        if (!Mathf.Approximately(content.rect.height, height))
            content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
        if (partsLocator != null) partsLocator.Present(rows, pitch, PartRowHeight);
        float offset = Mathf.Clamp(content.anchoredPosition.y, 0f, Mathf.Max(0f, height - viewport));
        if (!Mathf.Approximately(content.anchoredPosition.y, offset))
            content.anchoredPosition = new Vector2(content.anchoredPosition.x, offset);
        firstVisiblePart = Mathf.FloorToInt(offset / pitch);
        partsScroll.verticalScrollbar.interactable = height > viewport + 1f;
        bool canSelect = !partsDragging && Time.unscaledTime >= selectPartAt && session.CanRequestControl;
        string active = PartsTargetId();
        partsStatus.text = rows.Count == 0 ? biliSelections.Count > 0 ? "正在读取 B站选集…" :
            session.SequenceCatalog.StartsWith("netease:") ? "正在读取网易云歌单…" :
            "打开 B站链接后显示选集，影视可在详情中选集" :
            partsVersion != "" ? (active.StartsWith("movie:") ? "影视选集" : "选集") + " · " + nativeBili.selectionCatalog.ScopeCount(partsVersion, "") + " 项" :
            (session.SequenceKind == 3 ? "影视选集" : session.SequenceKind == 2 ? "歌单" : "选集") + " · " + rows.Count + " 项";
        for (int i = 0; i < partRows.Length; i++)
        {
            int index = firstVisiblePart + i;
            partRows[i].SetActive(index < rows.Count);
            if (index >= rows.Count) continue;
            var row = rows[index].DataDictionary;
            string id = Text(row, "id"), kind = Text(row, "treeKind"), member = Text(row, "treeMember");
            string title = Text(row, "title"), artist = Text(row, "artist");
            if (artist == "") artist = Text(row, "singer");
            bool group = kind == "group", selected = id == active && !group;
            int duration = Number(row, "duration");
            bool favorite = !group && library != null && library.CanFavoriteSong(id, title, artist);
            float left = group ? 38f : kind == "child" ? 50f : 14f;
            ((RectTransform)partRows[i].transform).anchoredPosition = new Vector2(12f, -index * pitch);
            var face = partRows[i].GetComponent<Image>();
            face.color = selected ? ui.selected : ui.idle;
            var titleRect = (RectTransform)((Component)partTitles[i]).transform.parent;
            titleRect.offsetMin = new Vector2(left, duration > 0 && !group ? 17f : 0f);
            titleRect.offsetMax = new Vector2(group ? -72f : favorite ? -52f : -14f, 0f);
            partTitles[i].text = title;
            partTitles[i].color = selected ? ui.accent : ui.ink;
            partDisclosures[i].gameObject.SetActive(group);
            partDisclosures[i].interactable = canSelect;
            partChevrons[i].gameObject.SetActive(group);
            partChevrons[i].localRotation = Quaternion.Euler(0f, 0f, member == expandedMember ? -90f : 0f);
            partCounts[i].gameObject.SetActive(group);
            if (group) partCounts[i].text = Number(row, "treeCount") + " P";
            partDurations[i].gameObject.SetActive(duration > 0 && !group);
            if (duration > 0 && !group)
            {
                var durationRect = (RectTransform)((Component)partDurations[i]).transform;
                durationRect.anchoredPosition = new Vector2(left, -30f);
                partDurations[i].text = (duration / 60) + ":" + (duration % 60).ToString("00");
            }
            partPlayButtons[i].interactable = canSelect;
            partFavoriteButtons[i].gameObject.SetActive(favorite);
            partFavoriteButtons[i].interactable = !partsDragging && Time.unscaledTime >= selectPartAt;
            if (favorite) partFavoriteLabels[i].text = library.IsFavorite(id) ? "★" : "☆";
        }
    }

    public void PartsScrolled()
    {
        selectPartAt = Time.unscaledTime + .1f;
        RefreshParts();
    }

    public void BeginPartsDrag() { partsDragging = true; RefreshParts(); }
    public void EndPartsDrag() { partsDragging = false; PartsScrolled(); }

    private string PartsTargetId()
    {
        string active = Text(session.Current, "id");
        return active != "" ? active : nativeBili != null && ui.NavigationSource() == 1 ? nativeBili.BrowseSelectionId() : "";
    }

    private void ActivatePart(int offset, int action)
    {
        if (!IsComprehensive() || partsScroll == null || !partsScroll.gameObject.activeInHierarchy ||
            partsDragging || Time.unscaledTime < selectPartAt || visibleParts == null) return;
        var rendered = visibleParts;
        int index = firstVisiblePart + offset;
        if (index < 0 || index >= rendered.Count || SelectionRows() != rendered) return;
        var row = rendered[index].DataDictionary;
        string id = Text(row, "id");
        if (action == 2)
        {
            string title = Text(row, "title"), artist = Text(row, "artist");
            if (artist == "") artist = Text(row, "singer");
            if (library != null && library.CanFavoriteSong(id, title, artist)) library.ToggleSongFavorite(id, title, artist);
            RefreshParts();
            return;
        }
        if (!session.CanRequestControl) return;
        if (action == 1)
        {
            if (Text(row, "treeKind") != "group") return;
            string member = Text(row, "treeMember");
            expandedMember = expandedMember == member ? "" : member;
            treeRows = null;
            RefreshParts();
            return;
        }
        if (rendered == session.Sequence) { session.RequestSequenceJump(index); return; }
        if (partsVersion == "")
        {
            RequestPartList(rendered, index);
            return;
        }
        var catalog = nativeBili.selectionCatalog;
        int position = Number(row, "catalogIndex");
        string scope = Text(session.Current, "catalog") == partsVersion ? Text(session.Current, "catalogScope") : "";
        SubmitCatalogRow(catalog.PlaybackRow(partsVersion, position, scope), true);
    }

    private void RequestPartList(DataList rows, int index)
    {
        if (rows.Count <= 200) { session.RequestSequenceFrom(rows, 1, index); return; }
        int first = Mathf.Clamp(rows.Count - 200, 0, index);
        var slice = new DataList();
        for (int i = first; i < first + 200; i++) slice.Add(rows[i]);
        session.RequestSequenceFrom(slice, 1, index - first);
    }

    public void Part0() { ActivatePart(0, 0); } public void Part1() { ActivatePart(1, 0); }
    public void Part2() { ActivatePart(2, 0); } public void Part3() { ActivatePart(3, 0); }
    public void Part4() { ActivatePart(4, 0); } public void Part5() { ActivatePart(5, 0); }
    public void Part6() { ActivatePart(6, 0); } public void Part7() { ActivatePart(7, 0); }
    public void Part8() { ActivatePart(8, 0); } public void Part9() { ActivatePart(9, 0); }
    public void ExpandPart0() { ActivatePart(0, 1); } public void ExpandPart1() { ActivatePart(1, 1); }
    public void ExpandPart2() { ActivatePart(2, 1); } public void ExpandPart3() { ActivatePart(3, 1); }
    public void ExpandPart4() { ActivatePart(4, 1); } public void ExpandPart5() { ActivatePart(5, 1); }
    public void ExpandPart6() { ActivatePart(6, 1); } public void ExpandPart7() { ActivatePart(7, 1); }
    public void ExpandPart8() { ActivatePart(8, 1); } public void ExpandPart9() { ActivatePart(9, 1); }
    public void FavoritePart0() { ActivatePart(0, 2); } public void FavoritePart1() { ActivatePart(1, 2); }
    public void FavoritePart2() { ActivatePart(2, 2); } public void FavoritePart3() { ActivatePart(3, 2); }
    public void FavoritePart4() { ActivatePart(4, 2); } public void FavoritePart5() { ActivatePart(5, 2); }
    public void FavoritePart6() { ActivatePart(6, 2); } public void FavoritePart7() { ActivatePart(7, 2); }
    public void FavoritePart8() { ActivatePart(8, 2); } public void FavoritePart9() { ActivatePart(9, 2); }
    public void Part10() { ActivatePart(10, 0); } public void Part11() { ActivatePart(11, 0); }
    public void Part12() { ActivatePart(12, 0); } public void Part13() { ActivatePart(13, 0); }
    public void Part14() { ActivatePart(14, 0); } public void Part15() { ActivatePart(15, 0); }
    public void ExpandPart10() { ActivatePart(10, 1); } public void ExpandPart11() { ActivatePart(11, 1); }
    public void ExpandPart12() { ActivatePart(12, 1); } public void ExpandPart13() { ActivatePart(13, 1); }
    public void ExpandPart14() { ActivatePart(14, 1); } public void ExpandPart15() { ActivatePart(15, 1); }
    public void FavoritePart10() { ActivatePart(10, 2); } public void FavoritePart11() { ActivatePart(11, 2); }
    public void FavoritePart12() { ActivatePart(12, 2); } public void FavoritePart13() { ActivatePart(13, 2); }
    public void FavoritePart14() { ActivatePart(14, 2); } public void FavoritePart15() { ActivatePart(15, 2); }
}
