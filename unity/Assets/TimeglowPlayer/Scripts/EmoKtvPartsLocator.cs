using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Data;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvPartsLocator : UdonSharpBehaviour
{
    public ScrollRect scroll;
    public Button button;
    public UdonSharpBehaviour owner;
    private DataList cachedRows;
    private string target = "";
    private int targetIndex = -1;
    private float pitch, rowHeight;
    private bool visible, focusPending;
    public bool FocusPending { get { return focusPending; } }

    public bool Prepare(string id, bool show)
    {
        if (id != target)
        { target = id; cachedRows = null; targetIndex = -1; focusPending = true; }
        if (show && !visible) focusPending = true;
        visible = show;
        if (!show && button != null) button.gameObject.SetActive(false);
        return show && focusPending;
    }

    public void Present(DataList rows, float rowPitch, float height)
    {
        pitch = rowPitch; rowHeight = height;
        if (cachedRows != rows)
        {
            cachedRows = rows; targetIndex = -1;
            if (rows != null && target != "")
                for (int i = 0; i < rows.Count; i++)
                {
                    var row = rows[i].DataDictionary; DataToken id, kind;
                    if (row.TryGetValue("id", TokenType.String, out id) && id.String == target &&
                        (!row.TryGetValue("treeKind", TokenType.String, out kind) || kind.String != "group"))
                    { targetIndex = i; break; }
                }
        }
        if (visible && focusPending && targetIndex >= 0)
        {
            scroll.StopMovement();
            float end = Mathf.Max(0f, scroll.content.rect.height - scroll.viewport.rect.height);
            scroll.content.anchoredPosition = new Vector2(scroll.content.anchoredPosition.x, Mathf.Clamp(targetIndex * pitch, 0f, end));
            focusPending = false;
        }
        RefreshVisibility();
    }

    public void RefreshVisibility()
    {
        if (button == null) return;
        bool show = visible && target != "" && cachedRows != null && cachedRows.Count > 0;
        if (show && targetIndex >= 0)
        {
            float top = scroll.content.anchoredPosition.y, row = targetIndex * pitch;
            show = row + rowHeight <= top + .5f || row >= top + scroll.viewport.rect.height - .5f;
        }
        if (button.gameObject.activeSelf != show) button.gameObject.SetActive(show);
    }

    public void LocateCurrent()
    {
        if (!visible || target == "" || owner == null) return;
        focusPending = true;
        owner.SendCustomEvent("RefreshParts");
    }

    private void Update() { if (visible) RefreshVisibility(); }
    private void OnDisable()
    { visible = false; focusPending = true; if (button != null) button.gameObject.SetActive(false); }
}
