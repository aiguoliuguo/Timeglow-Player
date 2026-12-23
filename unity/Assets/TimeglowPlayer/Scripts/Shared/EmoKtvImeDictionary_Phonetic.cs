namespace EmoHome888
{
using System.Text;
using UnityEngine;

public partial class EmoKtvImeDictionary
{
    public TextAsset phoneticIndex;
    private bool phoneticReady, phoneticQuery, baseQuery;
    private byte[] phoneticData;
    private string[] syllables;
    private int phoneticNodes, phoneticTerms, phoneticCosts, phoneticNodeCount;
    private int[] searchNodes = new int[4096];
    private int[] searchPositions = new int[4096];
    private int[] searchPenalties = new int[4096];
    private int searchHead, searchTail, searchCount, searchSteps;
    private int activeNode = -1, activePosition, activePenalty;
    private int activeTerm, activeTermEnd, activeChild, activeChildEnd;

    private int Phonetic32(int at)
    {
        return phoneticData[at] | phoneticData[at + 1] << 8 |
               phoneticData[at + 2] << 16 | phoneticData[at + 3] << 24;
    }

    private int NodeValue(int node, int field) { return Phonetic32(phoneticNodes + node * 24 + field * 4); }

    private void LoadPhoneticIndex()
    {
        phoneticReady = phoneticQuery = false;
        if (phoneticIndex == null || language > 1) return;
        phoneticData = phoneticIndex.bytes;
        if (phoneticData.Length < 36 || phoneticData.Length > 32000000 ||
            phoneticData[0] != 69 || phoneticData[1] != 77 || phoneticData[2] != 80 || phoneticData[3] != 72 ||
            Phonetic32(4) != 2 || Phonetic32(8) != data.Length ||
            Phonetic32(12) != readingCount || Phonetic32(16) != wordCount) return;
        int textLength = Phonetic32(20), syllableCount = Phonetic32(24);
        phoneticNodeCount = Phonetic32(28);
        int termCount = Phonetic32(32);
        if (textLength < 1 || textLength > 100000 || syllableCount < 1 || syllableCount > 10000 ||
            phoneticNodeCount < 1 || phoneticNodeCount > 1000000 || termCount < 0 || termCount > 1000000) return;
        phoneticNodes = 36 + textLength;
        phoneticTerms = phoneticNodes + phoneticNodeCount * 24;
        phoneticCosts = phoneticTerms + termCount * 4;
        if (phoneticCosts + wordCount * 2 != phoneticData.Length) return;
        syllables = Encoding.UTF8.GetString(phoneticData, 36, textLength).Split('\n');
        if (syllables.Length != syllableCount) return;
        phoneticReady = true;
    }

    private void BeginPhoneticQuery()
    {
        searchHead = searchTail = searchCount = searchSteps = 0;
        activeNode = -1;
        phoneticQuery = phoneticReady && query.Length >= 2;
        if (phoneticQuery) QueuePhonetic(0, 0, 0);
    }

    private void QueuePhonetic(int node, int position, int penalty)
    {
        if (searchCount == searchNodes.Length) { truncated = true; return; }
        searchNodes[searchTail] = node;
        searchPositions[searchTail] = position;
        searchPenalties[searchTail] = penalty;
        searchTail = (searchTail + 1) % searchNodes.Length;
        searchCount++;
    }

    private int ChildBound(int start, int count, char c, bool after)
    {
        int low = start, high = start + count;
        while (low < high)
        {
            int middle = low + (high - low) / 2;
            char first = syllables[NodeValue(middle, 0)][0];
            if (first < c || after && first == c) low = middle + 1;
            else high = middle;
        }
        return low;
    }

    private bool AtQuery(string token, int position)
    {
        if (position + token.Length > query.Length) return false;
        for (int i = 0; i < token.Length; i++) if (token[i] != query[position + i]) return false;
        return true;
    }

    private bool IsTone(char c) { return c == 'ˊ' || c == 'ˇ' || c == 'ˋ' || c == '˙' || c == 'ˉ'; }

    private void MatchChild(int child)
    {
        string token = syllables[NodeValue(child, 0)];
        int fullEnd = -1, plainEnd = -1;
        if (AtQuery(token, activePosition))
        {
            fullEnd = activePosition + token.Length;
            QueuePhonetic(child, fullEnd, activePenalty);
        }
        if (language == 1)
        {
            string plain = token.Replace("ˊ", "").Replace("ˇ", "").Replace("ˋ", "").Replace("˙", "");
            int end = activePosition + plain.Length;
            if (plain != token && AtQuery(plain, activePosition) &&
                (end == query.Length || !IsTone(query[end])))
            {
                plainEnd = end;
                QueuePhonetic(child, end, activePenalty + 1);
            }
        }
        int shortEnd = activePosition + 1;
        if (shortEnd != fullEnd && shortEnd != plainEnd &&
            (shortEnd == query.Length || !IsTone(query[shortEnd])))
            QueuePhonetic(child, shortEnd, activePenalty + 1);
        if (language == 0 && token.Length > 2 && token[1] == 'h' &&
            (token[0] == 'z' || token[0] == 'c' || token[0] == 's') &&
            activePosition + 2 <= query.Length && query[activePosition + 1] == 'h' &&
            activePosition + 2 != fullEnd)
            QueuePhonetic(child, activePosition + 2, activePenalty + 1);
        int remaining = query.Length - activePosition;
        if (remaining > 1 && remaining < token.Length && token.StartsWith(query.Substring(activePosition)) &&
            query.Length != fullEnd && query.Length != plainEnd)
            QueuePhonetic(child, query.Length, activePenalty + 1);
    }

    private void ProcessPhoneticQuery()
    {
        int budget = 128;
        while (budget-- > 0 && phoneticQuery && ready)
        {
            if (++searchSteps > 120000) { truncated = true; phoneticQuery = false; break; }
            if (activeNode < 0)
            {
                if (searchCount == 0) { phoneticQuery = false; break; }
                activeNode = searchNodes[searchHead];
                activePosition = searchPositions[searchHead];
                activePenalty = searchPenalties[searchHead];
                searchHead = (searchHead + 1) % searchNodes.Length;
                searchCount--;
                activeTerm = NodeValue(activeNode, 3);
                activeTermEnd = activeTerm + Mathf.Min(120, NodeValue(activeNode, 4));
                activeChild = activeChildEnd = 0;
                if (activePosition < query.Length)
                {
                    int start = NodeValue(activeNode, 1), count = NodeValue(activeNode, 2);
                    activeChild = ChildBound(start, count, query[activePosition], false);
                    activeChildEnd = ChildBound(start, count, query[activePosition], true);
                }
            }
            else if (activePosition > 0 && activeTerm < activeTermEnd)
            {
                int word = Phonetic32(phoneticTerms + activeTerm++ * 4);
                if (word < 0 || word >= wordCount) { phoneticQuery = false; break; }
                int reading = NodeValue(activeNode, 5);
                currentReading = Reading(reading);
                currentConsumed = activePosition;
                currentRank = activePosition == query.Length ? (activePenalty == 0 ? 0 : 2) : 9;
                int cost = phoneticData[phoneticCosts + word * 2] | phoneticData[phoneticCosts + word * 2 + 1] << 8;
                Insert(Word(word), cost);
            }
            else if (activeChild < activeChildEnd) MatchChild(activeChild++);
            else activeNode = -1;
        }
    }
}

}
