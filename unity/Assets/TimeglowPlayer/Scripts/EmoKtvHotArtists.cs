using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using VRC.SDK3.Data;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvHotArtists : UdonSharpBehaviour
{
    public EmoKtvLanguage localization;
    private string Ui(string key) { return localization==null?key:localization.Get(key); }
    private string UiMessageFor(Component target,string text) { return localization==null?text:localization.TrackMessage(target,text); }
    private string UiContentFor(Component target,string text) { return localization==null?text:localization.Content(target,text); }

    public EmoKtvLibrary library;
    public Button[] buttons;
    public TMP_Text[] labels;
    private string[] ids = new string[6];
    private string[] names = new string[6];
    private DataList catalogs;
    private double snapshotTime;
    private string selectedId = "";
    private void Start()
    {
        if (HasSnapshot()) return;
        for (int i = 0; i < 6; i++)
        {
            buttons[i].interactable = false;
            labels[i].text = UiMessageFor(labels[i], "加载中");
        }
    }

    public void MarkUnavailable()
    {
        if (HasSnapshot()) return;
        for (int i = 0; i < 6; i++) labels[i].text = UiMessageFor(labels[i], "暂不可用");
    }

    public bool HasSnapshot() { return catalogs != null; }

    public bool ApplySnapshot(DataDictionary body)
    {
        DataToken rows, id, name, schema, version, ok, generated;
        if (!body.TryGetValue("schema", TokenType.Double, out schema) || schema.Double != 1 ||
            !body.TryGetValue("snapshotVersion", TokenType.Double, out version) || version.Double != 1 ||
            !body.TryGetValue("ok", TokenType.Boolean, out ok) || !ok.Boolean ||
            !body.TryGetValue("generatedAt", TokenType.Double, out generated) || generated.Double <= 0 ||
            !body.TryGetValue("artists", TokenType.DataList, out rows) || rows.DataList.Count != 6)
            return false;
        // A late response must not roll back an already published snapshot.
        if (generated.Double < snapshotTime) return false;
        string[] nextIds = new string[6];
        string[] nextNames = new string[6];
        DataList nextCatalogs = new DataList();
        DataDictionary seen = new DataDictionary();
        for (int i = 0; i < 6; i++)
        {
            if (rows.DataList[i].TokenType != TokenType.DataDictionary) return false;
            DataDictionary item = rows.DataList[i].DataDictionary;
            if (!item.TryGetValue("id", TokenType.String, out id) || !item.TryGetValue("name", TokenType.String, out name) ||
                id.String == "" || name.String == "" || seen.ContainsKey(id.String)) return false;
            DataToken catalog, artistId, songs, total, query;
            if (!item.TryGetValue("catalog", TokenType.DataDictionary, out catalog) ||
                !catalog.DataDictionary.TryGetValue("schema", TokenType.Double, out schema) || schema.Double != 1 ||
                !catalog.DataDictionary.TryGetValue("ok", TokenType.Boolean, out ok) || !ok.Boolean ||
                !catalog.DataDictionary.TryGetValue("artistId", TokenType.String, out artistId) || artistId.String != id.String ||
                !catalog.DataDictionary.TryGetValue("query", TokenType.String, out query) || query.String == "" ||
                !catalog.DataDictionary.TryGetValue("total", TokenType.Double, out total) || total.Double < 0 ||
                !catalog.DataDictionary.TryGetValue("songs", TokenType.DataList, out songs) || songs.DataList.Count > 100)
                return false;
            for (int j = 0; j < songs.DataList.Count; j++)
                if (!library.ValidSong(songs.DataList[j])) return false;
            seen.SetValue(id.String, true);
            nextIds[i] = id.String; nextNames[i] = name.String;
            nextCatalogs.Add(catalog);
        }
        // Commit only after all six catalogs pass validation.
        ids = nextIds; names = nextNames;
        catalogs = nextCatalogs; snapshotTime = generated.Double;
        for (int i = 0; i < 6; i++) { labels[i].text = UiContentFor(labels[i], names[i]); buttons[i].interactable = true; }
        Highlight(selectedId);
        return true;
    }

    public void Highlight(string id)
    {
        selectedId = id;
        for (int i = 0; i < 6; i++)
        {
            bool active = id != "" && ids[i] == id;
            library.panel.Paint(buttons[i].GetComponent<Image>(), active ? library.panel.accent : library.panel.panelColor);
            library.panel.Paint(labels[i], active ? library.panel.accentInk : library.panel.dimColor);
        }
    }

    private void Select(int index)
    {
        if (catalogs == null || string.IsNullOrEmpty(ids[index])) return;
        if (selectedId == ids[index])
        {
            library.ReturnToTop500();
            return;
        }
        Highlight(ids[index]);
        library.SelectArtistSnapshot(catalogs[index].DataDictionary);
    }

    public void Artist0() { Select(0); } public void Artist1() { Select(1); }
    public void Artist2() { Select(2); } public void Artist3() { Select(3); }
    public void Artist4() { Select(4); } public void Artist5() { Select(5); }
}
