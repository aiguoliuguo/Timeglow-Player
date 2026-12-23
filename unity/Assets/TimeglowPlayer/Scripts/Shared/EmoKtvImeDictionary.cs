namespace EmoHome888
{
using System.Text;
using UdonSharp;
using UnityEngine;
using VRC.SDK3.StringLoading;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class EmoKtvImeDictionary : UdonSharpBehaviour
{
    public VRCUrl source;
    public TextAsset embeddedDictionary;
    public int language;
    public EmoKtvKeyboard keyboard;
    [HideInInspector] public bool ready;
    [HideInInspector] public bool loading;
    [HideInInspector] public bool querying;
    [HideInInspector] public bool truncated;
    [HideInInspector] public string error = "";
    [HideInInspector] public string query = "";
    [HideInInspector] public int resultCount;
    [HideInInspector] public string[] words = new string[81];
    [HideInInspector] public string[] readings = new string[81];
    [HideInInspector] public int[] consumed = new int[81];
    private int[] ranks = new int[81];
    private int[] costs = new int[81];
    private byte[] data;
    private string readingText;
    private string wordText;
    private int readingIndex;
    private int wordIndex;
    private int costIndex;
    private int readingCount;
    private int wordCount;
    private int phase;
    private int readingCursor;
    private int candidateCursor;
    private int candidateEnd;
    private int prefixLength;
    private int scanned;
    private int visited;
    private int currentRank;
    private int currentConsumed;
    private string currentReading;
    private bool scheduled;

    public void EnsureLoaded()
    {
        if (ready || loading) return;
        if (embeddedDictionary != null)
        {
            LoadBytes(embeddedDictionary.bytes);
            if (keyboard != null) keyboard.DictionaryLoaded(this);
            return;
        }
        if (VRCUrl.IsNullOrEmpty(source)) { Fail("尚未設定詞庫網址"); return; }
        loading = true;
        error = "";
        VRCStringDownloader.LoadUrl(source, (IUdonEventReceiver)this);
    }

    public override void OnStringLoadSuccess(IVRCStringDownload result)
    {
        loading = false;
        LoadBytes(result.ResultBytes);
        if (keyboard != null) keyboard.DictionaryLoaded(this);
    }

    public override void OnStringLoadError(IVRCStringDownload result)
    {
        loading = false;
        Debug.LogWarning("EmoKTV IME download " + result.ErrorCode + ": " + result.Error);
        Fail("詞庫載入失敗，請檢查網路與允許不受信任網址");
        if (keyboard != null) keyboard.DictionaryLoaded(this);
    }

    public bool LoadBytes(byte[] bytes)
    {
        ready = false;
        querying = false;
        resultCount = 0;
        query = "";
        data = bytes;
        if (data == null || data.Length < 24 || data.Length > 40000000) return Fail("詞庫檔案大小錯誤");
        if (data[0] != 84 || data[1] != 73 || data[2] != 77 || data[3] != 68) return Fail("詞庫格式錯誤");
        int version = Read32(4);
        if (version < 1 || version > 3) return Fail("不支援此詞庫版本");
        int blockCount = version + 3;
        int offset = 8 + blockCount * 4;
        if (offset > data.Length) return Fail("詞庫檔頭不完整");
        int[] offsets = new int[6];
        int[] lengths = new int[6];
        for (int i = 0; i < blockCount; i++)
        {
            int length = Read32(8 + i * 4);
            if (length < 0 || length > data.Length - offset) return Fail("詞庫區塊長度錯誤");
            offsets[i] = offset;
            lengths[i] = length;
            offset += length;
        }
        if (offset != data.Length || lengths[2] % 8 != 0 || lengths[3] % 4 != 0) return Fail("詞庫索引格式錯誤");
        readingCount = lengths[2] / 8 - 1;
        wordCount = lengths[3] / 4 - 1;
        if (readingCount < 1 || wordCount < 1) return Fail("詞庫為空");
        if (version >= 2 && lengths[4] != wordCount * 2 || version >= 3 && lengths[5] != wordCount) return Fail("詞庫權重數量錯誤");
        readingIndex = offsets[2];
        wordIndex = offsets[3];
        costIndex = version >= 2 ? offsets[4] : -1;
        readingText = Encoding.UTF8.GetString(data, offsets[0], lengths[0]);
        wordText = Encoding.UTF8.GetString(data, offsets[1], lengths[1]);
        if (Read32(readingIndex) != 0 || Read32(readingIndex + 4) != 0 || Read32(readingIndex + readingCount * 8) != readingText.Length || Read32(readingIndex + readingCount * 8 + 4) != wordCount) return Fail("讀音索引邊界錯誤");
        if ((Read32(wordIndex) & 0x3fffffff) != 0 || (Read32(wordIndex + wordCount * 4) & 0x3fffffff) != wordText.Length) return Fail("文字索引邊界錯誤");
        error = "";
        ready = true;
        LoadPhoneticIndex();
        return true;
    }

    private bool Fail(string message)
    {
        ready = false;
        error = message;
        querying = false;
        phoneticQuery = false;
        phoneticReady = false;
        data = null;
        readingText = "";
        wordText = "";
        return false;
    }

    private int Read32(int offset)
    {
        return data[offset] | data[offset + 1] << 8 | data[offset + 2] << 16 | data[offset + 3] << 24;
    }

    private string Reading(int index)
    {
        int start = Read32(readingIndex + index * 8);
        int end = Read32(readingIndex + (index + 1) * 8);
        if (start < 0 || end < start || end > readingText.Length) { Fail("讀音索引損壞"); return ""; }
        return readingText.Substring(start, end - start);
    }

    private int LowerBound(string input)
    {
        int low = 0;
        int high = readingCount;
        while (low < high && ready)
        {
            int middle = low + (high - low) / 2;
            if (string.CompareOrdinal(Reading(middle), input) < 0) low = middle + 1;
            else high = middle;
        }
        return low;
    }

    private string Word(int index)
    {
        int encoded = Read32(wordIndex + index * 4);
        int start = encoded & 0x3fffffff;
        int end = Read32(wordIndex + (index + 1) * 4) & 0x3fffffff;
        if (start < 0 || end < start || end > wordText.Length) { Fail("文字索引損壞"); return ""; }
        int variant = encoded >> 30 & 3;
        if (variant == 2) return currentReading;
        if (variant == 1)
        {
            var result = new StringBuilder();
            for (int i = 0; i < currentReading.Length; i++)
            {
                int c = currentReading[i];
                result.Append(c >= 0x3041 && c <= 0x3096 ? (char)(c + 0x60) : currentReading[i]);
            }
            return result.ToString();
        }
        if (variant != 0) { Fail("不支援的詞條標記"); return ""; }
        return wordText.Substring(start, end - start);
    }

    public void Query(string input)
    {
        query = input == null ? "" : input;
        resultCount = 0;
        truncated = false;
        querying = ready && query.Length > 0;
        if (!querying) return;
        phase = 0;
        readingCursor = LowerBound(query);
        prefixLength = Mathf.Min(64, query.Length - 1);
        candidateCursor = 0;
        candidateEnd = 0;
        scanned = 0;
        visited = 0;
        baseQuery = true;
        BeginPhoneticQuery();
        if (!scheduled) ProcessQuery();
    }

    private bool SetRange(int index, int count, int rank)
    {
        currentReading = Reading(index);
        candidateCursor = Read32(readingIndex + index * 8 + 4);
        candidateEnd = Read32(readingIndex + (index + 1) * 8 + 4);
        if (candidateCursor < 0 || candidateEnd < candidateCursor || candidateEnd > wordCount) return Fail("候選區間損壞");
        candidateEnd = Mathf.Min(candidateEnd, candidateCursor + 120);
        currentConsumed = count;
        currentRank = phoneticReady ? rank * 4 : rank;
        return ready;
    }

    private bool NextRange()
    {
        if (phase == 0)
        {
            if (readingCursor < readingCount && visited < 240)
            {
                string value = Reading(readingCursor);
                if (value.StartsWith(query))
                {
                    int index = readingCursor++;
                    visited++;
                    return SetRange(index, query.Length, value == query ? 0 : 1);
                }
            }
            phase = 1;
        }
        while (prefixLength > 0 && ready)
        {
            string prefix = query.Substring(0, prefixLength--);
            int index = LowerBound(prefix);
            if (index < readingCount && Reading(index) == prefix) return SetRange(index, prefix.Length, 2);
        }
        return false;
    }

    public void ProcessQuery()
    {
        scheduled = false;
        if (!querying || !ready) return;
        int budget = 32;
        while (baseQuery && budget > 0 && scanned < 512 && ready)
        {
            if (candidateCursor >= candidateEnd && !NextRange()) { baseQuery = false; break; }
            if (candidateCursor >= candidateEnd) continue;
            int index = candidateCursor++;
            string word = Word(index);
            int cost = costIndex < 0 ? index : data[costIndex + index * 2] | data[costIndex + index * 2 + 1] << 8;
            Insert(word, cost);
            budget--;
            scanned++;
        }
        if (scanned >= 512) { truncated = true; baseQuery = false; }
        if (ready && phoneticQuery) ProcessPhoneticQuery();
        querying = ready && (baseQuery || phoneticQuery);
        if (keyboard != null) keyboard.CandidatesChanged(this);
        bool runNextFrame = querying;
#if UNITY_EDITOR && !COMPILER_UDONSHARP
        runNextFrame = runNextFrame && Application.isPlaying;
#endif
        if (runNextFrame)
        {
            scheduled = true;
            SendCustomEventDelayedFrames(nameof(ProcessQuery), 1);
        }
    }

    private bool Better(int rank, int count, int cost, int position)
    {
        if (rank != ranks[position]) return rank < ranks[position];
        if (count != consumed[position]) return count > consumed[position];
        return cost < costs[position];
    }

    private void Insert(string word, int cost)
    {
        if (word == "" || !ready) return;
        for (int i = 0; i < resultCount; i++)
        {
            if (words[i] != word) continue;
            if (!Better(currentRank, currentConsumed, cost, i)) return;
            for (int j = i; j < resultCount - 1; j++) CopyResult(j + 1, j);
            resultCount--;
            break;
        }
        int position = 0;
        while (position < resultCount && !Better(currentRank, currentConsumed, cost, position)) position++;
        if (position >= words.Length) { truncated = true; return; }
        for (int i = Mathf.Min(resultCount, words.Length - 1); i > position; i--) CopyResult(i - 1, i);
        words[position] = word;
        readings[position] = currentReading;
        consumed[position] = currentConsumed;
        ranks[position] = currentRank;
        costs[position] = cost;
        resultCount = Mathf.Min(resultCount + 1, words.Length);
    }

    private void CopyResult(int from, int to)
    {
        words[to] = words[from]; readings[to] = readings[from]; consumed[to] = consumed[from]; ranks[to] = ranks[from]; costs[to] = costs[from];
    }
}

}
