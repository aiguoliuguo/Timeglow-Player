namespace EmoHome888
{
using System.Text;
using UdonSharp;
using UnityEngine;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvImeComposer : UdonSharpBehaviour
{
    public string[] romajiKeys;
    public string[] kanaValues;
    [HideInInspector] public int language;
    [HideInInspector] public string raw = "";

    private string leadChars = "ㄱㄲㄴㄷㄸㄹㅁㅂㅃㅅㅆㅇㅈㅉㅊㅋㅌㅍㅎ";
    private string vowelChars = "ㅏㅐㅑㅒㅓㅔㅕㅖㅗㅘㅙㅚㅛㅜㅝㅞㅟㅠㅡㅢㅣ";
    private string tailChars = " ㄱㄲㄳㄴㄵㄶㄷㄹㄺㄻㄼㄽㄾㄿㅀㅁㅂㅄㅅㅆㅇㅈㅊㅋㅌㅍㅎ";
    private string[] vowelPairs = { "ㅗㅏ", "ㅗㅐ", "ㅗㅣ", "ㅜㅓ", "ㅜㅔ", "ㅜㅣ", "ㅡㅣ" };
    private string vowelCombined = "ㅘㅙㅚㅝㅞㅟㅢ";
    private string[] tailPairs = { "ㄱㅅ", "ㄴㅈ", "ㄴㅎ", "ㄹㄱ", "ㄹㅁ", "ㄹㅂ", "ㄹㅅ", "ㄹㅌ", "ㄹㅍ", "ㄹㅎ", "ㅂㅅ" };
    private string tailCombined = "ㄳㄵㄶㄺㄻㄼㄽㄾㄿㅀㅄ";
    private string zhInitials = "ㄅㄆㄇㄈㄉㄊㄋㄌㄍㄎㄏㄐㄑㄒㄓㄔㄕㄖㄗㄘㄙ";

    public void SetInput(int mode, string value)
    {
        language = mode;
        raw = value == null ? "" : value;
        if (language == 4) raw = DecomposeKorean(raw);
        if (raw.Length > 360) raw = raw.Substring(0, 360);
    }

    public string KeyLabel(string key)
    {
        if (language != 4) return key;
        string latin = "qwertyuiopasdfghjklzxcvbnm";
        string jamo = "ㅂㅈㄷㄱㅅㅛㅕㅑㅐㅔㅁㄴㅇㄹㅎㅗㅓㅏㅣㅋㅌㅊㅍㅠㅜㅡ";
        int index = latin.IndexOf(key.ToLowerInvariant());
        if (index < 0 || key.Length != 1) return key;
        string shifted = "QWERTOP";
        int upper = shifted.IndexOf(key);
        if (upper >= 0) return "ㅃㅉㄸㄲㅆㅒㅖ"[upper].ToString();
        return jamo[index].ToString();
    }

    public void Append(string value)
    {
        if (string.IsNullOrEmpty(value)) return;
        if (language == 1)
        {
            for (int i = 0; i < value.Length; i++) AppendZhuyin(value[i].ToString());
        }
        else if (language == 4)
        {
            for (int i = 0; i < value.Length; i++) raw += KeyLabel(value[i].ToString());
        }
        else raw += value;
        if (raw.Length > 360) raw = raw.Substring(0, 360);
    }

    public void Backspace()
    {
        raw = raw.TrimEnd();
        if (raw.Length == 0) return;
        int amount = 1;
        int last = raw[raw.Length - 1];
        if (last >= 0xdc00 && last <= 0xdfff && raw.Length > 1) amount = 2;
        raw = raw.Substring(0, raw.Length - amount);
    }

    public string Display()
    {
        if (language == 3) return Japanese(false);
        if (language == 4) return Korean();
        return raw;
    }

    public void FinishSyllable()
    {
        if (language == 3) raw = Japanese(true);
    }

    public string Normalized()
    {
        string text = Display().ToLowerInvariant().Replace(" ", "").Replace("\t", "").Replace("\r", "").Replace("\n", "");
        if (language != 2) text = text.Replace("'", "").Replace("’", "").Replace("ˉ", "");
        if (language == 0) text = text.Replace("ü", "v");
        if (language == 1) text = text.Replace("一", "ㄧ");
        return text;
    }

    public void Consume(int characters)
    {
        string text = Display();
        int consumed = 0;
        int end = 0;
        while (end < text.Length && consumed < characters)
        {
            char c = text[end++];
            if (c == ' ' || c == '\t' || c == '\r' || c == '\n') continue;
            if (language != 2 && (c == '\'' || c == '’' || c == 'ˉ')) continue;
            consumed++;
        }
        SetInput(language, text.Substring(end).Trim());
    }

    public string Katakana(string text)
    {
        var result = new StringBuilder();
        for (int i = 0; i < text.Length; i++)
        {
            int c = text[i];
            result.Append(c >= 0x3041 && c <= 0x3096 ? (char)(c + 0x60) : text[i]);
        }
        return result.ToString();
    }

    private int ZhSlot(string c)
    {
        if (zhInitials.Contains(c)) return 0;
        return "ㄧㄨㄩ".Contains(c) ? 1 : 2;
    }

    private void AppendZhuyin(string c)
    {
        string keys = "1qaz2wsxedcrfv5tgbyhnu jm8ik,9ol.0p;/-6347".Replace(" ", "");
        string symbols = "ㄅㄆㄇㄈㄉㄊㄋㄌㄍㄎㄏㄐㄑㄒㄓㄔㄕㄖㄗㄘㄙㄧㄨㄩㄚㄛㄜㄝㄞㄟㄠㄡㄢㄣㄤㄥㄦˊˇˋ˙";
        int mapped = keys.IndexOf(c.ToLowerInvariant());
        if (mapped >= 0) c = symbols[mapped].ToString();
        if (!symbols.Contains(c)) { raw += c; return; }
        raw = raw.TrimEnd();
        int space = raw.LastIndexOf(' ');
        string prefix = space < 0 ? "" : raw.Substring(0, space + 1);
        string current = raw.Substring(space + 1);
        if ("ˊˇˋ˙".Contains(c))
        {
            if (current.Length == 0) return;
            raw = prefix + current.Replace("ˊ", "").Replace("ˇ", "").Replace("ˋ", "").Replace("˙", "") + c;
            return;
        }
        if (current.Length > 0 && "ˊˇˋ˙".Contains(current[current.Length - 1].ToString()))
        {
            prefix += current + " ";
            current = "";
        }
        int slot = ZhSlot(c);
        // A repeated/earlier slot starts another syllable, including consecutive initials.
        if (current.Length > 0 && slot <= ZhSlot(current[current.Length - 1].ToString()))
        { prefix += current + " "; current = ""; }
        string[] parts = new string[] { "", "", "" };
        for (int i = 0; i < current.Length; i++) parts[ZhSlot(current[i].ToString())] = current[i].ToString();
        parts[slot] = c;
        raw = prefix + parts[0] + parts[1] + parts[2];
    }

    private string RomanjiValue(string key)
    {
        if (romajiKeys == null) return "";
        int low = 0;
        int high = romajiKeys.Length;
        while (low < high)
        {
            int middle = low + (high - low) / 2;
            int compared = string.CompareOrdinal(romajiKeys[middle], key);
            if (compared < 0) low = middle + 1;
            else high = middle;
        }
        return low < romajiKeys.Length && romajiKeys[low] == key ? kanaValues[low] : "";
    }

    private string Japanese(bool complete)
    {
        string input = raw.ToLowerInvariant();
        int end = input.Length;
        int trailing = 0;
        while (end > 0 && input[end - 1] == 'n') { trailing++; end--; }
        var result = new StringBuilder();
        int position = 0;
        while (position < end)
        {
            char c = input[position];
            if (c == 'n' && position + 1 < end && (input[position + 1] == '\'' || !"aiueoy".Contains(input[position + 1].ToString())))
            {
                result.Append("ん");
                position += input[position + 1] == '\'' ? 2 : 1;
                continue;
            }
            if (position + 1 < end && c >= 'a' && c <= 'z' && !"aiueon".Contains(c.ToString()) && (c == input[position + 1] || c == 't' && input[position + 1] == 'c'))
            {
                result.Append("っ"); position++; continue;
            }
            bool matched = false;
            for (int length = Mathf.Min(4, end - position); length > 0; length--)
            {
                string kana = RomanjiValue(input.Substring(position, length));
                if (kana == "") continue;
                result.Append(kana); position += length; matched = true; break;
            }
            if (matched) continue;
            if (c >= 0x30a1 && c <= 0x30f6) c = (char)(c - 0x60);
            if (c == '-') result.Append("ー");
            else if (c == '.') result.Append("。");
            else if (c == ',') result.Append("、");
            else result.Append(c);
            position++;
        }
        int nCount = complete ? (trailing + 1) / 2 : trailing / 2;
        for (int i = 0; i < nCount; i++) result.Append("ん");
        if (!complete && trailing % 2 == 1) result.Append("n");
        return result.ToString();
    }

    private string DecomposeKorean(string input)
    {
        var result = new StringBuilder();
        for (int i = 0; i < input.Length; i++)
        {
            int code = input[i] - 0xac00;
            if (code < 0 || code >= 11172) { result.Append(ExpandJamo(input[i].ToString())); continue; }
            result.Append(leadChars[code / 588]);
            result.Append(ExpandJamo(vowelChars[code / 28 % 21].ToString()));
            if (code % 28 > 0) result.Append(ExpandJamo(tailChars[code % 28].ToString()));
        }
        return result.ToString();
    }

    private string ExpandJamo(string value)
    {
        int vowel = vowelCombined.IndexOf(value);
        if (vowel >= 0) return vowelPairs[vowel];
        int tail = tailCombined.IndexOf(value);
        return tail >= 0 ? tailPairs[tail] : value;
    }

    private int CombineVowel(int first, int second)
    {
        string pair = vowelChars[first].ToString() + vowelChars[second];
        for (int i = 0; i < vowelPairs.Length; i++) if (vowelPairs[i] == pair) return vowelChars.IndexOf(vowelCombined[i]);
        return -1;
    }

    private int CombineTail(int first, string second)
    {
        string pair = tailChars[first].ToString() + second;
        for (int i = 0; i < tailPairs.Length; i++) if (tailPairs[i] == pair) return tailChars.IndexOf(tailCombined[i]);
        return -1;
    }

    private string Syllable(int lead, int vowel, int tail)
    {
        if (lead >= 0 && vowel >= 0) return ((char)(0xac00 + lead * 588 + vowel * 28 + tail)).ToString();
        if (lead >= 0) return leadChars[lead].ToString();
        return vowel >= 0 ? vowelChars[vowel].ToString() : "";
    }

    private string Korean()
    {
        var result = new StringBuilder();
        int lead = -1;
        int vowel = -1;
        int tail = 0;
        for (int i = 0; i < raw.Length; i++)
        {
            string c = raw[i].ToString();
            int incomingVowel = vowelChars.IndexOf(c);
            int incomingLead = leadChars.IndexOf(c);
            if (incomingVowel >= 0)
            {
                if (tail > 0)
                {
                    int combined = tailCombined.IndexOf(tailChars[tail]);
                    string moving = tailChars[tail].ToString();
                    int retained = 0;
                    if (combined >= 0) { retained = tailChars.IndexOf(tailPairs[combined][0]); moving = tailPairs[combined][1].ToString(); }
                    result.Append(Syllable(lead, vowel, retained));
                    lead = leadChars.IndexOf(moving); vowel = incomingVowel; tail = 0;
                }
                else if (vowel < 0) vowel = incomingVowel;
                else
                {
                    int joined = CombineVowel(vowel, incomingVowel);
                    if (joined >= 0) vowel = joined;
                    else { result.Append(Syllable(lead, vowel, 0)); lead = -1; vowel = incomingVowel; }
                }
            }
            else if (incomingLead >= 0)
            {
                int incomingTail = tailChars.IndexOf(c);
                int joinedTail = tail > 0 ? CombineTail(tail, c) : -1;
                if (lead >= 0 && vowel >= 0 && tail == 0 && incomingTail > 0) tail = incomingTail;
                else if (lead >= 0 && vowel >= 0 && joinedTail > 0) tail = joinedTail;
                else { result.Append(Syllable(lead, vowel, tail)); lead = incomingLead; vowel = -1; tail = 0; }
            }
            else { result.Append(Syllable(lead, vowel, tail)); result.Append(c); lead = -1; vowel = -1; tail = 0; }
        }
        result.Append(Syllable(lead, vowel, tail));
        return result.ToString();
    }
}

}
