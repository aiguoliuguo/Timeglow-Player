using System;
using System.Text;
using UdonSharp;
using UnityEngine;
using VRC.SDK3.Data;
using VRC.SDK3.Persistence;
using VRC.SDK3.StringLoading;
using VRC.SDK3.UdonNetworkCalling;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvRankClient : UdonSharpBehaviour
{
    private const string IdKey = "emo.ktv.rank.issued-id.v1";
    private const string NameKey = "emo.ktv.rank.confirmed-name.v2";
    private const string RegistrationKey = "emo.ktv.rank.registration.v2";
    private const string RecipientKey = "emo.ktv.rank.receipt-recipient.v2";
    private const string OutboxKey = "emo.ktv.rank.receipt-outbox.v2";
    private const string LegacyOutboxKey = "emo.ktv.rank.issued-outbox.v1";
    private const int OutboxLimit = 128;
    private const int BatchLimit = 5;
    private const int LegacyHeaderBytes = 10;
    private const int CompactTagBytes = 8;
    private const int FastRegistrationBytes = 7;
    private const int FastRegistration = 0x80;
    private const int FastRoomAndPlayer = 0xc0;
    private const int CompactMaxBytes = 127;
    private const int CoverageBins = 4096;

    public EmoKtvSessionController session;
    public EmoKtvRequestCoordinator requests;
    public EmoKtvRankReply replyTemplate;
    public VRCUrl openUrl;
    public VRCUrl registerPlayerUrl, registerRoomUrl, profileUrl;
    [HideInInspector] public VRCUrl[] frames;

    private DataList outbox, batch, missingProfiles;
    private DataDictionary knownNames, sentNames, retryRows, completedReceipts;
    private DataDictionary legacyReclaimed;
    private string profileEpoch = "";
    private string issuedEpoch = "", localIdentity = "";
    private int registration, registrationFrameRetries;
    private bool registrationCurrentRoom, registrationIncludesPlayer;
    private string playerRequestKey = "", receiptRecipient = "", registrationRoomKey = "";
    private string playerGeneration = "";
    private bool registrationRecyclable, activatingPlayer;
    private float playerRetryAt, roomRetryAt, nextNameCheck, firstOwnerRegistrationAt;
    private bool restored;
    private int mirroredRevision = -1;
    private string lastSavedOutbox = "[]";
    private float pollAt, retryAt, sentAt, reportAt;
    private int sampleEntry, samplePlayback, sampleClock, sampleStream;
    private float sampleAt, samplePosition, coverageDuration;
    private bool sampleRunning;
    private string coverageAudio = "";
    private bool[] coverage;
    private int coveredBins, nextBin;
    private EmoKtvRankReply receiver;
    private VRCUrl expected;
    private byte[] payload;
    private int channel, frame, length;
    private string lease;
    private bool queued, pending;
    [System.NonSerialized] public int RejectedRecords;

    public int NowSeconds()
    {
        return (int)((DateTime.UtcNow.Ticks - 621355968000000000L) / 10000000L);
    }

    public bool IsRankedSong(string song)
    {
        return song.StartsWith("kg:") || song.StartsWith("ne:") || song.StartsWith("hash:");
    }

    public string PlayerRankId(VRCPlayerApi player)
    {
        string id;
        return Utilities.IsValid(player) && PlayerData.TryGetString(player, IdKey, out id) && ValidIdentity(id) ? id : "";
    }

    public long PlayerRankNumber(VRCPlayerApi player)
    {
        string id = PlayerRankId(player);
        return id == "" ? 0L : (long)IdentityNumber(id);
    }

    public long RoomRankNumber(string roomIdentity)
    {
        return ValidIdentity(roomIdentity) ? (long)IdentityNumber(roomIdentity) : 0L;
    }

    public string IdentityEpoch(string identity)
    {
        return !string.IsNullOrEmpty(identity) && identity.Length > 17 && identity[16] == ':' ? identity.Substring(0, 16) : "";
    }

    public bool ValidIdentity(string identity)
    {
        return HexId(IdentityEpoch(identity), 16) && IdentityNumber(identity) > 0;
    }

    private ulong IdentityNumber(string identity)
    {
        identity = NumericIdentity(identity);
        ulong number = ReadPositiveNumber(identity, 17);
        return number <= (ulong)long.MaxValue ? number : 0;
    }

    private string NumericIdentity(string identity)
    {
        return identity.EndsWith("!") ? identity.Substring(0, identity.Length - 1) : identity;
    }

    public bool IsRetiredLegacyId(string identity)
    {
        return legacyReclaimed != null && legacyReclaimed.ContainsKey(identity);
    }

    public string NewRequestKey()
    {
        const string digits = "0123456789abcdef";
        char[] key = new char[24];
        for (int group = 0; group < 6; group++)
        {
            int value = UnityEngine.Random.Range(0, 65536);
            for (int digit = 0; digit < 4; digit++) key[group * 4 + digit] = digits[(value >> (digit * 4)) & 15];
        }
        return new string(key);
    }

    public string ReceiptRecipient(VRCPlayerApi player)
    {
        if (!Utilities.IsValid(player)) return "";
        if (player.isLocal && receiptRecipient != "") return receiptRecipient;
        string key;
        return PlayerData.TryGetString(player, RecipientKey, out key) && HexId(key, 24) ? key : "";
    }

    public override void OnPlayerRestored(VRCPlayerApi player)
    {
        if (!Utilities.IsValid(player)) return;
        if (!player.isLocal)
        {
            if (session != null) session.RankIdentityReady(player, PlayerRankId(player));
            return;
        }
        if (restored) return;
        restored = true;
        firstOwnerRegistrationAt = Time.realtimeSinceStartup + 6f;
        outbox = new DataList();
        retryRows = new DataDictionary();
        completedReceipts = new DataDictionary();
        string key;
        if (PlayerData.TryGetString(player, RegistrationKey, out key) && HexId(key, 24)) playerRequestKey = key;
        RestorePlayerRegistration(player);
        receiptRecipient = ReceiptRecipient(player);
        if (receiptRecipient == "")
        {
            receiptRecipient = NewRequestKey();
            PlayerData.SetString(RecipientKey, receiptRecipient);
        }
        DataToken saved;
        string json;
        bool hasNewOutbox = PlayerData.TryGetString(player, OutboxKey, out json);
        if ((hasNewOutbox || PlayerData.TryGetString(player, LegacyOutboxKey, out json)) &&
            VRCJson.TryDeserializeFromJson(json, out saved) &&
            saved.TokenType == TokenType.DataList && saved.DataList.Count <= OutboxLimit + 1)
        {
            for (int i = 0; i < saved.DataList.Count; i++)
            {
                DataToken entry = saved.DataList[i];
                if (entry.TokenType != TokenType.DataDictionary) continue;
                DataDictionary row = entry.DataDictionary;
                if ((session.Number(row, "uid") != 0 && ValidEntry(row)) ||
                    (session.Number(row, "uid") == 0 && session.Text(row, "profile") == "v2" &&
                     localIdentity != "" && session.Text(row, "player") == localIdentity) ||
                    OwnReceipt(row)) outbox.Add(entry);
            }
            if (hasNewOutbox) lastSavedOutbox = json;
            else Save();
        }

        if (localIdentity != "")
        {
            if (playerGeneration == "")
            {
                ResolveOwnReceipts();
                if (session != null) session.RankIdentityReady(player, localIdentity);
            }
            RememberName(player);
        }
    }

    private void RestorePlayerRegistration(VRCPlayerApi player)
    {
        localIdentity = PlayerRankId(player);
        if (localIdentity != "" || !HexId(playerRequestKey, 24)) return;
        string reservation;
        if (!PlayerData.TryGetString(player, IdKey, out reservation)) return;
        int separator = reservation.IndexOf('\n');
        if (separator < 0) return;
        string identity = reservation.Substring(0, separator);
        string generation = reservation.Substring(separator + 1);
        if (!ValidIdentity(identity) || !ValidPlayerGeneration(generation)) return;
        localIdentity = identity;
        playerGeneration = generation;
    }

    private bool MakeOutboxSpace()
    {
        if (outbox.Count < OutboxLimit) return true;
        for (int i = 0; i < outbox.Count; i++)
        {
            if (session.Text(outbox[i].DataDictionary, "rankRejected") == "") continue;
            outbox.RemoveAt(i);
            return true;
        }
        return false;
    }

    private void RememberName(VRCPlayerApi player)
    {
        if (!Utilities.IsValid(player) || !ValidIdentity(localIdentity)) return;
        string previous;
        if (playerGeneration == "" && PlayerData.TryGetString(player, NameKey, out previous))
        {
            string prefix = localIdentity + "\n";
            if (profileEpoch != "" && previous == prefix + profileEpoch + "\n" + player.displayName) return;
            if (profileEpoch == "" && previous.StartsWith(prefix) && previous.EndsWith("\n" + player.displayName)) return;
        }
        for (int i = 0; i < outbox.Count; i++)
        {
            DataDictionary row = outbox[i].DataDictionary;
            if (session.Number(row, "uid") == 0 && session.Text(row, "player") == localIdentity) return;
        }
        // A queued nickname must be able to activate a player with a full score outbox.
        if (!MakeOutboxSpace() && outbox.Count > OutboxLimit) return;
        DataDictionary change = new DataDictionary();
        change.SetValue("room", ""); change.SetValue("uid", 0); change.SetValue("player", localIdentity);
        change.SetValue("named", NowSeconds());
        change.SetValue("name", player.displayName); change.SetValue("song", "");
        change.SetValue("profile", "v2");
        outbox.Add(change);
        Save();
    }

    public override void OnPlayerDataUpdated(VRCPlayerApi player, PlayerData.Info[] infos)
    {
        if (session == null || !session.IsReady || !Utilities.IsValid(player)) return;
        for (int i = 0; i < infos.Length; i++)
        {
            if (infos[i].Key != IdKey) continue;
            session.RankIdentityReady(player, PlayerRankId(player));
            return;
        }
    }

    private void Update()
    {
        if (session == null) return;
        float now = Time.realtimeSinceStartup;
        if (now < pollAt) return;
        pollAt = now + .15f;
        SampleAudio(now);
        if (restored)
        {
            MirrorRoom();
            if (now >= nextNameCheck)
            {
                nextNameCheck = now + 5f;
                RememberName(Networking.LocalPlayer);
            }
        }
        if (pending && now - sentAt > 15f && !RetryRegistrationFrame()) ResetTransfer(45f);
        if (!restored || requests == null || replyTemplate == null || frames == null || pending || queued) return;
        if (registrationCurrentRoom && !session.IsReady) { ResetTransfer(0f); return; }
        if (!CanSendCurrentFrame())
        {
            if (now - sentAt > 50f) ResetTransfer(10f);
            return;
        }
        if (receiver == null && RegistrationNeeded() == 0 && (now < retryAt || FirstUpload() < 0)) return;
        queued = requests.QueueString(this, nameof(DispatchUpload), 1000);
    }

    private bool NeedsCurrentRoom()
    {
        return session.IsReady && (!ValidIdentity(session.RankRoomId) ||
            (issuedEpoch != "" && IdentityEpoch(session.RankRoomId) != issuedEpoch));
    }

    private bool NeedsPlayer()
    {
        return localIdentity == "" || (issuedEpoch != "" && IdentityEpoch(localIdentity) != issuedEpoch);
    }

    private string PendingRoomKey()
    {
        for (int i = 0; i < outbox.Count; i++)
        {
            DataDictionary row = outbox[i].DataDictionary;
            if (OwnReceipt(row) && session.Text(row, "room") == "") return session.Text(row, "roomKey");
        }
        return "";
    }

    private int RegistrationNeeded()
    {
        float now = Time.realtimeSinceStartup;
        if (now >= roomRetryAt && (NeedsCurrentRoom() || PendingRoomKey() != "")) return 2;
        if (now >= playerRetryAt && NeedsPlayer())
        {
            // Give a new instance owner a short chance to enroll both in one lease.
            if (playerRequestKey == "" && now < firstOwnerRegistrationAt &&
                !session.IsReady && Networking.IsOwner(session.gameObject)) return 0;
            return 1;
        }
        return 0;
    }

    private void SampleAudio(float now)
    {
        if (session.player == null || session.player.controller == null || session.player.audioDriver == null) return;
        var core = session.player.controller;
        var audio = session.player.audioDriver;
        DataDictionary song = session.Current;
        int entry = session.Number(song, "uid");
        int playback = core.KtvPlaybackId;
        if (entry != sampleEntry || coverageAudio != core.KtvAudioRevision)
        {
            sampleEntry = entry;
            coverageAudio = core.KtvAudioRevision;
            coverage = null;
            coveredBins = 0;
            reportAt = 0f;
            sampleRunning = false;
        }

        if (entry <= 0 || !IsRankedSong(session.Text(song, "id")) || session.Number(song, "rankDone") != 0)
        { sampleRunning = false; return; }

        bool running = core.KtvEntryId == entry && core.KtvPhase == 2 && audio.IsCurrentRankAudioPlaying;
        MeasureAudio(now, audio.MediaTime, audio.MediaDuration, playback, core.KtvClockRevision, audio.StreamRevision,
            core.KtvRate, running);
        if (running && sampleRunning && coveredBins >= CoverageBins / 2 && now >= reportAt)
        {
            reportAt = now + 3f;
            session.SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(EmoKtvSessionController.RankPlayedRpc), entry, playback);
        }
    }

    private void MeasureAudio(float now, float position, float duration, int playback, int clock, int stream,
        float speed, bool running)
    {
        if (!running || duration <= 0f || float.IsNaN(duration) || float.IsInfinity(duration) ||
            float.IsNaN(position) || float.IsInfinity(position))
        {
            sampleRunning = false;
            return;
        }
        if (coverage == null || Mathf.Abs(duration - coverageDuration) > Mathf.Max(.1f, coverageDuration / CoverageBins))
        {
            coverage = new bool[CoverageBins];
            coverageDuration = duration;
            coveredBins = 0;
            sampleRunning = false;
        }

        position = Mathf.Clamp(position, 0f, coverageDuration);
        float bin = position / coverageDuration * CoverageBins;
        float elapsed = now - sampleAt;
        float advance = position - samplePosition;
        bool continuous = sampleRunning && playback == samplePlayback && clock == sampleClock &&
            stream == sampleStream && elapsed > 0f && elapsed <= 2f && advance >= 0f &&
            advance <= elapsed * Mathf.Max(.1f, speed) + .12f;
        if (continuous)
        {
            // Credit only bins fully traversed by a continuous playback segment.
            int end = Mathf.FloorToInt(bin);
            for (; nextBin < end; nextBin++)
            {
                if (coverage[nextBin]) continue;
                coverage[nextBin] = true;
                coveredBins++;
            }
        }
        else nextBin = Mathf.CeilToInt(bin);

        sampleAt = now; samplePosition = position; samplePlayback = playback;
        sampleClock = clock; sampleStream = stream; sampleRunning = true;
    }

    private bool OwnReceipt(DataDictionary entry)
    {
        return receiptRecipient != "" && session.Text(entry, "recipient") == receiptRecipient &&
            session.Number(entry, "uid") > 0 && HexId(session.Text(entry, "roomKey"), 24) &&
            IsRankedSong(session.Text(entry, "song"));
    }

    private void ResolveOwnReceipts()
    {
        bool changed = false;
        for (int i = 0; i < outbox.Count; i++)
        {
            DataDictionary row = outbox[i].DataDictionary;
            string player = session.Text(row, "player");
            if (!OwnReceipt(row) || (player != "" && !IsRetiredLegacyId(player))) continue;
            row.SetValue("player", localIdentity);
            changed = true;
        }
        if (changed) Save();
    }

    private void ResolveRoomReceipts(string key, string id)
    {
        bool changed = false;
        for (int i = 0; i < outbox.Count; i++)
        {
            DataDictionary row = outbox[i].DataDictionary;
            if (session.Text(row, "room") != "" || session.Text(row, "roomKey") != key) continue;
            row.SetValue("room", id);
            changed = true;
        }
        if (changed) Save();
    }

    public void MirrorRoom()
    {
        if (!restored || mirroredRevision == session.RankRevision) return;
        DataList room = session.RankPending;
        mirroredRevision = session.RankRevision;
        if (room.Count == 0)
        {
            completedReceipts.Clear();
            return;
        }
        DataDictionary present = new DataDictionary();
        for (int i = 0; i < room.Count; i++)
            if (room[i].TokenType == TokenType.DataDictionary) present.SetValue(EntryKey(room[i].DataDictionary), true);
        DataList completed = completedReceipts.GetKeys();
        for (int i = 0; i < completed.Count; i++)
            if (!present.ContainsKey(completed[i])) completedReceipts.Remove(completed[i]);
        DataDictionary known = new DataDictionary();
        for (int i = 0; i < outbox.Count; i++)
        {
            DataDictionary row = outbox[i].DataDictionary;
            known.SetValue(EntryKey(row), row);
        }
        bool changed = false;
        for (int i = 0; i < room.Count; i++)
        {
            if (room[i].TokenType != TokenType.DataDictionary) continue;
            DataDictionary entry = room[i].DataDictionary;
            bool own = OwnReceipt(entry);
            if (!own && (!session.IsReady || !ValidEntry(entry))) continue;
            string key = EntryKey(entry);
            if (completedReceipts.ContainsKey(key)) continue;
            DataToken existing;
            if (known.TryGetValue(key, TokenType.DataDictionary, out existing))
            {
                string id = session.Text(entry, "room");
                if (id != "" && session.Text(existing.DataDictionary, "room") == "")
                {
                    existing.DataDictionary.SetValue("room", id);
                    changed = true;
                }
                string identity = session.Text(entry, "player");
                if (IsRetiredLegacyId(session.Text(existing.DataDictionary, "player")) &&
                    ValidIdentity(identity) && !IsRetiredLegacyId(identity))
                {
                    existing.DataDictionary.SetValue("player", identity);
                    changed = true;
                }
                continue;
            }
            if (!MakeOutboxSpace()) break;
            DataDictionary copy = entry.ShallowClone();
            if (own && session.Text(copy, "player") == "" && playerGeneration == "" && ValidIdentity(localIdentity))
                copy.SetValue("player", localIdentity);
            outbox.Add(copy);
            known.SetValue(key, copy);
            changed = true;
        }
        if (changed) Save();
    }

    private void Save()
    {
        DataToken json;
        if (!VRCJson.TrySerializeToJson(outbox, JsonExportType.Minify, out json)) return;
        VRCPlayerApi local = Networking.LocalPlayer;
        if (!Utilities.IsValid(local)) return;
        int estimate = Networking.GetPlayerDataStorageUsage(local) - Encoding.UTF8.GetBytes(lastSavedOutbox).Length
            + Encoding.UTF8.GetBytes(json.String).Length;
        if (estimate > Networking.GetPlayerDataStorageLimit()) return;
        PlayerData.SetString(OutboxKey, json.String);
        lastSavedOutbox = json.String;
    }

    private bool ValidEntry(DataDictionary entry)
    {
        int uid = session.Number(entry, "uid");
        string song = session.Text(entry, "song");
        string player = session.Text(entry, "player");
        string room = session.Text(entry, "room");
        if (!ValidIdentity(player) || session.Number(entry, "named") <= 0) return false;
        if (uid == 0) return room == "" && song == "";
        return uid > 0 && ValidIdentity(room) && IdentityEpoch(room) == IdentityEpoch(player) &&
            IsRankedSong(song) && song.Length <= 37;
    }

    private string EntryKey(DataDictionary entry)
    {
        int uid = session.Number(entry, "uid");
        if (uid == 0) return "name:" + session.Text(entry, "player");
        string key = session.Text(entry, "roomKey");
        return (key == "" ? session.Text(entry, "room") : key) + ":" + uid;
    }

    public bool RemoveSent(DataList entries, DataList sent)
    {
        DataDictionary keys = new DataDictionary();
        for (int i = 0; i < sent.Count; i++)
        {
            DataDictionary entry = sent[i].DataDictionary;
            keys.SetValue(EntryKey(entry), session.Number(entry, "named"));
        }
        bool changed = false;
        for (int i = entries.Count - 1; i >= 0; i--)
        {
            if (entries[i].TokenType != TokenType.DataDictionary) continue;
            DataDictionary entry = entries[i].DataDictionary;
            DataToken named;
            if (!keys.TryGetValue(EntryKey(entry), TokenType.Int, out named) ||
                (session.Number(entry, "uid") == 0 && session.Number(entry, "named") != named.Int)) continue;
            entries.RemoveAt(i);
            changed = true;
        }
        return changed;
    }

    private bool Uploadable(DataDictionary row, string epoch)
    {
        if (IdentityEpoch(session.Text(row, "player")) != epoch || !ValidEntry(row) ||
            session.Text(row, "rankRejected") != "") return false;
        bool profile = session.Number(row, "uid") == 0;
        if ((profile && session.Text(row, "player") != localIdentity) ||
            (!profile && (playerGeneration != "" || IsRetiredLegacyId(session.Text(row, "player")))))
            return false;
        DataToken delay;
        return !retryRows.TryGetValue(EntryKey(row), TokenType.Float, out delay) ||
            Time.realtimeSinceStartup >= delay.Float;
    }

    private int FirstUpload()
    {
        string epoch = issuedEpoch == "" ? IdentityEpoch(localIdentity) : issuedEpoch;
        if (epoch == "") return -1;
        int firstScore = -1;
        for (int i = 0; i < outbox.Count; i++)
        {
            DataDictionary row = outbox[i].DataDictionary;
            if (!Uploadable(row, epoch)) continue;
            if (session.Number(row, "uid") == 0) return i;
            if (firstScore == -1) firstScore = i;
        }
        return firstScore;
    }

    private DataList SelectBatch(int first)
    {
        DataList selected = new DataList();
        if (first < 0) return selected;
        DataDictionary head = outbox[first].DataDictionary;
        if (session.Number(head, "uid") == 0)
        {
            selected.Add(head);
            return selected;
        }
        string room = session.Text(head, "room");
        string epoch = IdentityEpoch(session.Text(head, "player"));
        int bytes = 26;
        DataDictionary keys = new DataDictionary();
        for (int i = first; i < outbox.Count && selected.Count < BatchLimit; i++)
        {
            DataDictionary row = outbox[i].DataDictionary;
            int size = 25 + NameBytes(row).Length + session.Text(row, "song").Length;
            string key = EntryKey(row);
            if (session.Text(row, "room") != room || !Uploadable(row, epoch) ||
                bytes + size > 512 || keys.ContainsKey(key)) continue;
            selected.Add(row); bytes += size; keys.SetValue(key, true);
        }
        return selected;
    }

    private byte[] NameBytes(DataDictionary row)
    {
        string value = session.Text(row, "name").Trim();
        byte[] name = Encoding.UTF8.GetBytes(value == "" ? "玩家" : value);
        if (name.Length <= 72) return name;
        int end = 72;
        while ((name[end] & 192) == 128) end--;
        byte[] truncated = new byte[end];
        Array.Copy(name, truncated, end);
        return truncated;
    }

    private int Hex(char digit)
    {
        if (digit >= '0' && digit <= '9') return digit - '0';
        return digit >= 'a' && digit <= 'f' ? digit - 'a' + 10 : -1;
    }

    private bool HexId(string id, int size)
    {
        if (string.IsNullOrEmpty(id) || id.Length != size) return false;
        bool nonzero = false;
        for (int i = 0; i < size; i++)
        {
            int value = Hex(id[i]);
            if (value < 0) return false;
            if (value != 0) nonzero = true;
        }
        return nonzero;
    }

    private void PutHex(string id, int at)
    {
        for (int i = 0; i < id.Length; i += 2) payload[at + i / 2] = (byte)(Hex(id[i]) * 16 + Hex(id[i + 1]));
    }

    private void PutInt(uint number, int at)
    {
        for (int i = 0; i < 4; i++) payload[at + i] = (byte)((number >> ((3 - i) * 8)) & 255u);
    }

    private int PutVariable(ulong number, int at)
    {
        while (number >= 128)
        {
            payload[at++] = (byte)((number & 127ul) | 128ul);
            number >>= 7;
        }
        payload[at++] = (byte)number;
        return at;
    }

    private ulong ReadPositiveNumber(string value, int start)
    {
        if (value.Length <= start || value[start] == '0') return 0;
        ulong number = 0;
        for (int i = start; i < value.Length; i++)
        {
            int digit = value[i] - '0';
            if (digit < 0 || digit > 9 || number > (ulong.MaxValue - (ulong)digit) / 10ul) return 0;
            number = number * 10ul + (ulong)digit;
        }
        return number;
    }

    private int PutSong(string song, int at)
    {
        if (song.StartsWith("kg:") || song.StartsWith("ne:"))
        {
            ulong number = ReadPositiveNumber(song, 3);
            if (number != 0)
            {
                payload[at++] = song.StartsWith("kg:") ? (byte)1 : (byte)2;
                return PutVariable(number, at);
            }
        }
        if (song.StartsWith("hash:"))
        {
            string hash = song.Substring(5);
            if (HexId(hash, 32))
            {
                payload[at++] = 3;
                PutHex(hash, at);
                return at + 16;
            }
        }
        byte[] raw = Encoding.UTF8.GetBytes(song);
        payload[at++] = 0;
        payload[at++] = (byte)raw.Length;
        Array.Copy(raw, 0, payload, at, raw.Length);
        return at + raw.Length;
    }

    private uint UpdateCrc(uint crc, byte value)
    {
        crc ^= value;
        for (int bit = 0; bit < 8; bit++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xedb88320u : crc >> 1;
        return crc;
    }

    private int PutCompactSong(string song, int at)
    {
        if (song.StartsWith("kg:") || song.StartsWith("ne:"))
        {
            ulong number = ReadPositiveNumber(song, 3);
            if (number == 0 || number > (ulong.MaxValue >> 1)) return 0;
            return PutVariable((number << 1) | (song.StartsWith("ne:") ? 1ul : 0ul), at);
        }
        if (!song.StartsWith("hash:") || !HexId(song.Substring(5), 32)) return 0;
        payload[at++] = 0;
        PutHex(song.Substring(5), at);
        return at + 16;
    }

    private ulong RotateLeft(ulong value, int bits)
    {
        return (value << bits) | (value >> (64 - bits));
    }

    private void SipRound(ulong[] v)
    {
        v[0] += v[1];
        v[1] = RotateLeft(v[1], 13) ^ v[0];
        v[0] = RotateLeft(v[0], 32);
        v[2] += v[3];
        v[3] = RotateLeft(v[3], 16) ^ v[2];
        v[0] += v[3];
        v[3] = RotateLeft(v[3], 21) ^ v[0];
        v[2] += v[1];
        v[1] = RotateLeft(v[1], 17) ^ v[2];
        v[2] = RotateLeft(v[2], 32);
    }

    private ulong ReadCompactKey(string key, int offset)
    {
        ulong number = 0;
        for (int i = 0; i < 8; i++)
        {
            int at = offset + 2 * i;
            number |= (ulong)(Hex(key[at]) * 16 + Hex(key[at + 1])) << (8 * i);
        }
        return number;
    }

    private void PutCompactTag(string key, int size)
    {
        // SipHash-2-4 checks the payload against this upload's lease key.
        ulong k0 = ReadCompactKey(key, 0), k1 = ReadCompactKey(key, 16);
        ulong[] v = new ulong[] { k0 ^ 0x736f6d6570736575ul, k1 ^ 0x646f72616e646f6dul,
            k0 ^ 0x6c7967656e657261ul, k1 ^ 0x7465646279746573ul };
        for (int offset = 0; offset <= size; offset += 8)
        {
            int count = Mathf.Min(8, size - offset);
            ulong block = count == 8 ? 0ul : (ulong)size << 56;
            for (int i = 0; i < count; i++) block |= (ulong)payload[offset + i] << (i * 8);
            v[3] ^= block;
            SipRound(v);
            SipRound(v);
            v[0] ^= block;
        }
        v[2] ^= 0xfful;
        for (int i = 0; i < 4; i++) SipRound(v);
        ulong tag = v[0] ^ v[1] ^ v[2] ^ v[3];
        for (int i = 0; i < CompactTagBytes; i++) payload[size + i] = (byte)((tag >> (8 * i)) & 255ul);
    }

    private bool TryEncodeCompact(string key, string roomId)
    {
        int cursor = PutVariable(IdentityNumber(roomId), 1);
        for (int i = 0; i < batch.Count; i++)
        {
            DataDictionary row = batch[i].DataDictionary;
            string player = session.Text(row, "player");
            int uid = session.Number(row, "uid");
            if (uid <= 0) return false;
            cursor = PutVariable((ulong)uid, cursor);
            cursor = PutVariable(IdentityNumber(player), cursor);
            cursor = PutCompactSong(session.Text(row, "song"), cursor);
            if (cursor == 0 || cursor + CompactTagBytes > CompactMaxBytes) return false;
        }
        length = cursor + CompactTagBytes;
        payload[0] = (byte)length;
        PutCompactTag(key, cursor);
        return true;
    }

    private void Encode(string compactKey, bool supportsCompactGrouping)
    {
        payload = new byte[512];
        sentNames = new DataDictionary();
        string roomId = session.Text(batch[0].DataDictionary, "room");
        bool compactAllowed = missingProfiles == null && HexId(compactKey, 32) && compactKey.StartsWith(lease);
        int reclaimedMask = 0;
        for (int i = 0; i < batch.Count; i++)
            if (session.Text(batch[i].DataDictionary, "player").EndsWith("!")) reclaimedMask |= 1 << i;
        if (reclaimedMask != 0 && compactAllowed) compactKey = ReclaimedTransportKey(compactKey, reclaimedMask);
        bool direct = compactAllowed && TryEncodeCompact(compactKey, roomId);
        if (direct && (!supportsCompactGrouping || batch.Count == 1)) return;

        if (compactAllowed && supportsCompactGrouping && roomId != "")
        {
            byte[] directPayload = payload;
            if (direct) payload = new byte[512];
            int bodyBytes = EncodeGrouped(roomId, true) - LegacyHeaderBytes;
            int groupedLength = 2 + bodyBytes + CompactTagBytes;
            if (direct && length <= groupedLength)
            {
                payload = directPayload;
                return;
            }
            if (groupedLength <= CompactMaxBytes)
            {
                Array.Copy(payload, LegacyHeaderBytes, payload, 2, bodyBytes);
                length = groupedLength;
                payload[0] = (byte)length;
                payload[1] = 0;
                PutCompactTag(compactKey, length - CompactTagBytes);
                return;
            }
        }

        int cursor = EncodeGrouped(roomId, false);
        if (reclaimedMask != 0)
        {
            int countAt = LegacyHeaderBytes;
            while ((payload[countAt++] & 128) != 0) { }
            payload[countAt] |= (byte)(reclaimedMask << 3);
        }
        PutHex(lease, 2);
        length = cursor + 4;
        payload[0] = (byte)((length >> 8) | (reclaimedMask == 0 ? 240 : 208));
        payload[1] = (byte)(length & 255);
        uint crc = 0xffffffffu;
        for (int i = 0; i < issuedEpoch.Length; i += 2)
            crc = UpdateCrc(crc, (byte)(Hex(issuedEpoch[i]) * 16 + Hex(issuedEpoch[i + 1])));
        for (int i = 0; i < cursor; i++)
            crc = UpdateCrc(crc, payload[i]);
        PutInt(crc ^ 0xffffffffu, cursor);
    }

    private int EncodeGrouped(string roomId, bool omitProfiles)
    {
        // These indexes exist only inside this packet. The tables carry the original IDs.
        var playerIndexes = new DataDictionary();
        var songIndexes = new DataDictionary();
        var profiles = new DataDictionary[BatchLimit];
        var songs = new string[BatchLimit];
        var pairs = new byte[BatchLimit];
        var forceName = new bool[BatchLimit];
        int players = 0, songCount = 0;
        for (int i = 0; i < batch.Count; i++)
        {
            DataDictionary row = batch[i].DataDictionary;
            string playerId = session.Text(row, "player");
            string songId = session.Text(row, "song");
            int playerIndex, songIndex;
            if (playerIndexes.ContainsKey(playerId))
            {
                playerIndex = session.Number(playerIndexes, playerId);
                if (session.Number(row, "named") > session.Number(profiles[playerIndex], "named"))
                    profiles[playerIndex] = row;
            }
            else
            {
                playerIndex = players++;
                playerIndexes.SetValue(playerId, playerIndex);
                profiles[playerIndex] = row;
            }
            if (songIndexes.ContainsKey(songId)) songIndex = session.Number(songIndexes, songId);
            else
            {
                songIndex = songCount++;
                songIndexes.SetValue(songId, songIndex);
                songs[songIndex] = songId;
            }
            pairs[i] = (byte)((playerIndex << 4) | songIndex);
            if (session.Number(row, "uid") == 0) forceName[playerIndex] = true;
        }

        int cursor = PutVariable(IdentityNumber(roomId), LegacyHeaderBytes);
        payload[cursor++] = (byte)batch.Count;
        payload[cursor++] = (byte)players;
        for (int i = 0; i < players; i++)
        {
            DataDictionary profile = profiles[i];
            string playerId = session.Text(profile, "player");
            string displayName = session.Text(profile, "name");
            cursor = PutVariable(IdentityNumber(playerId), cursor);
            bool nameStored = omitProfiles || (missingProfiles != null ? !missingProfiles.Contains(NumericIdentity(playerId)) :
                knownNames.ContainsKey(playerId) && session.Text(knownNames, playerId) == displayName);
            if (!forceName[i] && nameStored)
            {
                payload[cursor++] = 0;
                continue;
            }
            byte[] name = NameBytes(profile);
            payload[cursor++] = (byte)name.Length;
            PutInt((uint)session.Number(profile, "named"), cursor);
            cursor += 4;
            Array.Copy(name, 0, payload, cursor, name.Length);
            cursor += name.Length;
            sentNames.SetValue(playerId, displayName);
        }
        payload[cursor++] = (byte)songCount;
        for (int i = 0; i < songCount; i++)
            cursor = PutSong(songs[i], cursor);
        for (int i = 0; i < batch.Count; i++)
        {
            DataDictionary row = batch[i].DataDictionary;
            int uid = session.Number(row, "uid");
            cursor = PutVariable((ulong)uid, cursor);
            payload[cursor++] = pairs[i];
        }
        return cursor;
    }

    public void DispatchUpload()
    {
        queued = false;
        if (receiver == null)
        {
            registration = RegistrationNeeded();
            if (registration == 2)
            {
                registrationCurrentRoom = NeedsCurrentRoom();
                registrationRoomKey = registrationCurrentRoom ? session.RankRoomKey : PendingRoomKey();
            }
            if (registration == 0)
            {
                if (Time.realtimeSinceStartup < retryAt) return;
                int first = FirstUpload();
                if (first < 0) return;
                batch = SelectBatch(first);
                if (session.Number(batch[0].DataDictionary, "uid") == 0) registration = 3;
            }
            channel = -1;
            OpenReceiver();
        }
        if (registrationCurrentRoom && !session.IsReady) { ResetTransfer(0f); return; }
        if (!CanSendCurrentFrame()) return;
        VRCUrl address;
        if (channel < 0)
        {
            address = openUrl;
            if (registration == 1) address = registerPlayerUrl;
            if (registration == 2) address = registerRoomUrl;
            if (registration == 3) address = profileUrl;
        }
        else
        {
            int offset = frame * 12;
            int at = offset / 8;
            int word = (payload[at] << 8) | (at + 1 < length ? payload[at + 1] : 0);
            int value = (word >> (4 - offset % 8)) & 4095;
            address = frames[(channel * 2 + frame % 2) * 4096 + value];
        }
        Send(address);
    }

    private void OpenReceiver()
    {
        receiver = VRCInstantiate(replyTemplate.gameObject).GetComponent<EmoKtvRankReply>();
        receiver.owner = this;
        receiver.gameObject.SetActive(true);
    }

    private void Send(VRCUrl address)
    {
        if (VRCUrl.IsNullOrEmpty(address)) { ResetTransfer(45f); return; }
        expected = address;
        pending = true;
        sentAt = Time.realtimeSinceStartup;
        VRCStringDownloader.LoadUrl(expected, (IUdonEventReceiver)receiver);
    }

    private bool SavePlayerRequestKey(string key)
    {
        if (!HexId(key, 24)) return false;
        if (playerRequestKey != "") return playerRequestKey == key;
        VRCPlayerApi local = Networking.LocalPlayer;
        if (!Utilities.IsValid(local) ||
            Networking.GetPlayerDataStorageUsage(local) + 64 > Networking.GetPlayerDataStorageLimit()) return false;
        PlayerData.SetString(RegistrationKey, key);
        playerRequestKey = key;
        return true;
    }

    private bool EncodeRegistration(DataDictionary reply, string compactKey)
    {
        bool fast = session.Number(reply, "fastRegistration") == 1;
        registrationRecyclable = session.Number(reply, "playerRecycling") == 1;
        string candidate = session.Text(reply, "requestKey");
        string key;
        int marker = 0;
        bool firstPlayer = false;
        if (registration == 1)
        {
            firstPlayer = SavePlayerRequestKey(candidate);
            key = playerRequestKey;
            if (fast && firstPlayer) marker = FastRegistration;
        }
        else
        {
            string roomCandidate = session.Text(reply, "roomRequestKey");
            if (registrationCurrentRoom)
            {
                // Publish the same key used by receipts and by the next room owner.
                registrationRoomKey = session.PrepareRankRoomKey(fast && HexId(roomCandidate, 24) ? roomCandidate : "");
            }
            key = registrationRoomKey;
            if (fast && key == roomCandidate && registrationCurrentRoom)
            {
                registrationIncludesPlayer = NeedsPlayer() && SavePlayerRequestKey(candidate);
                marker = registrationIncludesPlayer ? FastRoomAndPlayer : FastRegistration;
            }
        }
        if (!HexId(key, 24)) return false;
        payload = new byte[32];
        if (marker != 0)
        {
            EncodeFastRegistration(marker, compactKey);
        }
        else
        {
            int size = firstPlayer ? 1 : 13;
            if (!firstPlayer) PutHex(key, 1);
            length = size + CompactTagBytes;
            payload[0] = (byte)length;
            if (registrationRecyclable && registration == 1)
            {
                payload[size] = 0x52;
                PutCompactTag(compactKey, size + 1);
                Array.Copy(payload, size + 1, payload, size, CompactTagBytes);
            }
            else PutCompactTag(compactKey, size);
        }
        return true;
    }

    private void EncodeFastRegistration(int marker, string compactKey)
    {
        payload[0] = (byte)marker;
        int tagAt = registrationRecyclable && (registration == 1 || registrationIncludesPlayer) ? 2 : 1;
        if (tagAt == 2) payload[1] = 0x52;
        PutCompactTag(compactKey, tagAt);
        Array.Copy(payload, tagAt, payload, 0, FastRegistrationBytes);
        payload[0] = (byte)(marker | (payload[0] & 63));
        length = FastRegistrationBytes;
    }

    private bool EncodeProfile(DataDictionary reply, string compactKey)
    {
        DataDictionary row = batch[0].DataDictionary;
        string version = session.Text(row, "profileVersion");
        if (version == "")
        {
            version = session.Text(reply, "profileVersion");
            if (ReadPositiveNumber(version, 0) == 0) return false;
            VRCPlayerApi local = Networking.LocalPlayer;
            if (!Utilities.IsValid(local)) return false;
            row.SetValue("profileVersion", version);
            row.SetValue("name", local.displayName);
            Save();
        }
        ulong order = ReadPositiveNumber(version, 0);
        if (order == 0 || order > ReadPositiveNumber(session.Text(reply, "profileVersion"), 0)) return false;
        activatingPlayer = playerGeneration != "";
        payload = new byte[128];
        int cursor = PutVariable(IdentityNumber(localIdentity), 1);
        cursor = PutVariable(activatingPlayer ? ReadPositiveNumber(playerGeneration, 0) : order, cursor);
        byte[] name = NameBytes(row);
        Array.Copy(name, 0, payload, cursor, name.Length);
        cursor += name.Length;
        length = cursor + CompactTagBytes;
        payload[0] = (byte)(length | (activatingPlayer ? 0x80 : 0));
        if (activatingPlayer)
        {
            PutHex(compactKey, cursor);
            PutCompactTag(playerRequestKey + "52616e6b", cursor + 16);
            Array.Copy(payload, cursor + 16, payload, cursor, CompactTagBytes);
        }
        else PutCompactTag(localIdentity.EndsWith("!") ? ReclaimedTransportKey(compactKey, 1) : compactKey, cursor);
        return true;
    }

    private string ReclaimedTransportKey(string key, int mask)
    {
        const string digits = "0123456789abcdef";
        return key.Substring(0, 30) + digits.Substring(Hex(key[30]) ^ (mask >> 4), 1) +
            digits.Substring(Hex(key[31]) ^ (mask & 15), 1);
    }

    private bool ValidPlayerGeneration(string generation)
    {
        ulong value = ReadPositiveNumber(generation, 0);
        return generation == "0" || value > 0 && value <= uint.MaxValue;
    }

    private void AcceptPlayerRegistration(string identity, string generation)
    {
        if (!ValidPlayerGeneration(generation))
        {
            AcceptPlayerNumber(identity);
            return;
        }
        localIdentity = identity;
        playerGeneration = generation;
        // The suffix keeps a reservation out of PlayerRankId until confirmation.
        PlayerData.SetString(IdKey, identity + "\n" + generation);
        RememberName(Networking.LocalPlayer);
    }

    private void AcceptPlayerNumber(string identity)
    {
        localIdentity = identity;
        PlayerData.SetString(IdKey, identity);
        playerGeneration = "";
        ResolveOwnReceipts();
        VRCPlayerApi player = Networking.LocalPlayer;
        RememberName(player);
        session.RankIdentityReady(player, identity);
    }

    private void AcceptRegistration(DataDictionary reply)
    {
        string epoch = session.Text(reply, "issuedEpoch");
        string identity = epoch + ":" + session.Text(reply, "number");
        string player = epoch + ":" + session.Text(reply, "playerNumber");
        if (!ValidIdentity(identity) || epoch != issuedEpoch ||
            (registrationIncludesPlayer && !ValidIdentity(player))) { ResetTransfer(45f); return; }
        string generation = session.Text(reply, "playerGeneration");
        if (registration == 1) AcceptPlayerRegistration(identity, generation);
        else
        {
            ResolveRoomReceipts(registrationRoomKey, identity);
            session.AcceptRankRoom(registrationRoomKey, identity);
            if (registrationIncludesPlayer) AcceptPlayerRegistration(player, generation);
        }
        ResetTransfer(0f);
    }

    private void AcceptProfile(DataDictionary reply)
    {
        DataDictionary row = batch[0].DataDictionary;
        string status = session.Text(reply, "profileStatus");
        string number = session.Text(reply, "number");
        bool valid = activatingPlayer ? session.Text(reply, "playerGeneration") == playerGeneration &&
            ValidIdentity(issuedEpoch + ":" + number) :
            session.Text(reply, "profileVersion") == session.Text(row, "profileVersion") &&
            ReadPositiveNumber(number, 0) == IdentityNumber(localIdentity);
        if ((status != "accepted" && status != "superseded") || !valid)
        { ResetTransfer(45f); return; }
        DataToken reclaimed;
        bool marked = reply.TryGetValue("reclaimedIdentity", TokenType.Boolean, out reclaimed) && reclaimed.Boolean;
        string identity = activatingPlayer ? issuedEpoch + ":" + number + (marked ? "!" : "") : localIdentity;
        if (status == "accepted")
            PlayerData.SetString(NameKey, identity + "\n" + profileEpoch + "\n" + session.Text(row, "name"));
        else
            PlayerData.SetString(NameKey, "");
        if (activatingPlayer) AcceptPlayerNumber(identity);
        retryRows.Remove(EntryKey(row));
        RemoveSent(outbox, batch);
        Save();
        ResetTransfer(0f);
        RememberName(Networking.LocalPlayer);
    }

    private bool UidIn(DataList values, int uid)
    {
        for (int i = 0; i < values.Count; i++)
        {
            DataToken value = values[i];
            if ((value.TokenType == TokenType.Int && value.Int == uid) ||
                (value.TokenType == TokenType.Double && value.Double == uid)) return true;
        }
        return false;
    }

    private bool LoadLegacyReclaims(DataDictionary reply)
    {
        if (registration != 0 && registration != 3) return true;
        int previousCount = legacyReclaimed == null ? 0 : legacyReclaimed.Count;
        DataToken retired;
        legacyReclaimed = new DataDictionary();
        if (reply.TryGetValue("legacyReclaimed", TokenType.DataList, out retired))
        {
            for (int i = 0; i < retired.DataList.Count; i++)
            {
                DataToken identity = retired.DataList[i];
                if (identity.TokenType == TokenType.String) legacyReclaimed.SetValue(identity.String, true);
            }
        }
        if (legacyReclaimed.Count > previousCount) session.RefreshReclaimedRankReceipts();
        if (playerGeneration == "" && IsRetiredLegacyId(localIdentity))
        {
            VRCPlayerApi player = Networking.LocalPlayer;
            if (!HexId(playerRequestKey, 24))
            {
                for (int i = outbox.Count - 1; i >= 0; i--)
                {
                    DataDictionary entry = outbox[i].DataDictionary;
                    if (session.Number(entry, "uid") == 0 && session.Text(entry, "player") == localIdentity)
                        outbox.RemoveAt(i);
                }
                localIdentity = "";
                PlayerData.SetString(IdKey, "");
                PlayerData.SetString(NameKey, "");
                Save();
                return false;
            }
            playerGeneration = "0";
            PlayerData.SetString(IdKey, localIdentity + "\n0");
            RememberName(player);
            return registration == 3;
        }
        if (registration == 0 && batch != null)
        {
            for (int i = batch.Count - 1; i >= 0; i--)
                if (IsRetiredLegacyId(session.Text(batch[i].DataDictionary, "player"))) batch.RemoveAt(i);
            return batch.Count > 0;
        }
        return true;
    }

    public void Reply(EmoKtvRankReply source, VRCUrl url, string body, int errorCode)
    {
        if (source != receiver || !pending || VRCUrl.IsNullOrEmpty(url) || url.Get() != expected.Get()) return;
        pending = false;
        if (errorCode != 0 || string.IsNullOrEmpty(body))
        {
            bool transient = errorCode <= 0 || errorCode == 408 || errorCode == 429 || errorCode >= 500;
            if (!transient || !RetryRegistrationFrame()) ResetTransfer(45f);
            return;
        }
        DataToken response, success;
        if (!VRCJson.TryDeserializeFromJson(body, out response) || response.TokenType != TokenType.DataDictionary ||
            !response.DataDictionary.TryGetValue("ok", TokenType.Boolean, out success) || !success.Boolean ||
            session.Number(response.DataDictionary, "schema") != 1)
        { ResetTransfer(45f); return; }
        DataDictionary row = response.DataDictionary;
        string token = session.Text(row, "lease");
        if (channel < 0)
        {
            int slot = session.Number(row, "slot");
            string compactKey = session.Text(row, "compactKey");
            if (!HexId(token, 16) || !HexId(compactKey, 32) || !compactKey.StartsWith(token) ||
                slot < 0 || (slot + 1) * 8192 > frames.Length)
            { ResetTransfer(45f); return; }
            string epoch = session.Text(row, "profileEpoch");
            if (knownNames == null || epoch != profileEpoch || knownNames.Count > OutboxLimit)
                knownNames = new DataDictionary();
            profileEpoch = epoch;
            issuedEpoch = session.Text(row, "issuedEpoch");
            if (!HexId(issuedEpoch, 16)) { ResetTransfer(45f); return; }
            if (!LoadLegacyReclaims(row)) { ResetTransfer(0f); return; }
            if (batch != null && IdentityEpoch(session.Text(batch[0].DataDictionary, "player")) != issuedEpoch)
            { ResetTransfer(0f); return; }
            lease = token; channel = slot; frame = 0;
            if (registration == 1 || registration == 2)
            {
                if (!EncodeRegistration(row, compactKey)) ResetTransfer(45f);
                return;
            }
            if (registration == 3)
            {
                if (!EncodeProfile(row, compactKey)) ResetTransfer(45f);
                return;
            }
            DataToken grouping;
            bool supportsCompactGrouping = row.TryGetValue("compactGrouped", TokenType.Boolean, out grouping) && grouping.Boolean;
            Encode(compactKey, supportsCompactGrouping);
            return;
        }
        if (token != lease || session.Number(row, "step") != frame + 1)
        { ResetTransfer(45f); return; }
        if ((frame + 1) * 12 < length * 8)
        {
            frame++;
            registrationFrameRetries = 0;
            return;
        }
        DataToken done;
        if (!row.TryGetValue("done", TokenType.Boolean, out done) || !done.Boolean)
        { ResetTransfer(45f); return; }
        if (registration == 1 || registration == 2) { AcceptRegistration(row); return; }
        if (registration == 3) { AcceptProfile(row); return; }
        DataToken missing;
        if (missingProfiles == null && payload[0] < 128 &&
            row.TryGetValue("missingProfiles", TokenType.DataList, out missing) && missing.DataList.Count > 0)
        {
            missingProfiles = missing.DataList;
            channel = -1;
            return;
        }
        DataToken rejected, retry, conflicts;
        if (!row.TryGetValue("rejected", TokenType.DataList, out rejected))
        { ResetTransfer(45f); return; }
        DataList retryable = row.TryGetValue("retry", TokenType.DataList, out retry) ? retry.DataList : new DataList();
        DataList conflicting = row.TryGetValue("conflicts", TokenType.DataList, out conflicts) ? conflicts.DataList : new DataList();
        DataList committed = new DataList(), completed = new DataList();
        for (int i = 0; i < batch.Count; i++)
        {
            DataDictionary entry = batch[i].DataDictionary;
            int uid = session.Number(entry, "uid");
            string key = EntryKey(entry);
            if (UidIn(retryable, uid))
            {
                retryRows.SetValue(key, Time.realtimeSinceStartup + 45f);
                continue;
            }
            retryRows.Remove(key);
            completed.Add(entry);
            completedReceipts.SetValue(key, true);
            if (!UidIn(rejected.DataList, uid)) committed.Add(entry);
            else
            {
                string reason = UidIn(conflicting, uid) ? "conflict" : "rejected";
                entry.SetValue("rankRejected", reason);
                RejectedRecords++;
                Debug.LogWarning("[EmoKTV Rank] " + reason + " for " + key);
            }
        }
        RemoveSent(outbox, committed);
        mirroredRevision = -1;
        Save();
        session.RankAcknowledge(completed);
        ResetTransfer(0f);
    }

    private bool CanSendCurrentFrame()
    {
        return !registrationCurrentRoom || channel < 0 ||
            (frame + 1) * 12 < length * 8 || session.CanConfirmRankRoom(registrationRoomKey);
    }

    private bool RetryRegistrationFrame()
    {
        bool retryable = registration == 1 || registration == 2 ||
            (activatingPlayer && (frame + 1) * 12 >= length * 8);
        if (receiver == null || channel < 0 || registrationFrameRetries != 0 ||
            !retryable || (registrationCurrentRoom && !session.IsReady)) return false;
        // Re-send exactly this frame. The server replays its cached response.
        registrationFrameRetries++;
        pending = false;
        CloseReceiver();
        OpenReceiver();
        return true;
    }

    private void ResetTransfer(float delay)
    {
        if (requests != null) requests.CancelString(this);
        if (delay > 0f) knownNames = null;
        if (registration == 1) playerRetryAt = Time.realtimeSinceStartup + delay;
        if (registration == 2) roomRetryAt = Time.realtimeSinceStartup + delay;
        if (registration == 0) retryAt = Time.realtimeSinceStartup + delay;
        if (registration == 3 && delay > 0f && batch != null)
            retryRows.SetValue(EntryKey(batch[0].DataDictionary), Time.realtimeSinceStartup + delay);
        registration = 0;
        registrationFrameRetries = 0;
        registrationCurrentRoom = registrationIncludesPlayer = registrationRecyclable = activatingPlayer = false;
        registrationRoomKey = "";
        queued = pending = false;
        batch = missingProfiles = null;
        CloseReceiver();
    }

    private void CloseReceiver()
    {
        if (receiver == null) return;
        receiver.owner = null;
        receiver.gameObject.SetActive(false);
        Destroy(receiver.gameObject);
        receiver = null;
    }

    private void OnDisable() { ResetTransfer(0f); }
}
