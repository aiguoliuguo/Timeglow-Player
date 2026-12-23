using UdonSharp;
using UnityEngine;
using VRC.SDK3.Data;
using VRC.SDKBase;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class EmoKtvRecommendClient : UdonSharpBehaviour
{
    public const int ModePersonal = 0;
    public const int ModeRoom = 1;
    private const float CacheTtlSeconds = 300f;
    private const float PasserbyMinSeconds = 45f;
    private const int MaxClientRoomMembers = 6;
    private const int MaxPayloadBytes = 96;

    public EmoKtvLibrary library;
    public EmoKtvKeywordTransport transport;
    public EmoKtvRankClient rankClient;
    public EmoKtvSessionController session;
    public EmoKtvQueue songQueue;

    [System.NonSerialized] public int Mode;
    [System.NonSerialized] public bool IsLoading;
    [System.NonSerialized] public bool Failed;
    [System.NonSerialized] public string ErrorMessage = "";
    [System.NonSerialized] public int ProgressConfirmed;
    [System.NonSerialized] public int ProgressTotal;

    private DataList personalSongs, roomSongs;
    private float personalFetchedAt = -1000f;
    private float roomFetchedAt = -1000f;
    private bool personalHasData, roomHasData;
    private int personalPageOffset, roomPageOffset;

    private bool pending, resultApplied;
    private int requestVersion, pendingVersion, pendingMode;
    private DataDictionary playerJoinedAt;
    private bool initialized;

    private void EnsureState()
    {
        if (initialized) return;
        initialized = true;
        personalSongs = new DataList();
        roomSongs = new DataList();
        playerJoinedAt = new DataDictionary();
        // Existing players present when the world finishes loading are immediately eligible.
        int count = VRCPlayerApi.GetPlayerCount();
        VRCPlayerApi[] players = new VRCPlayerApi[Mathf.Max(1, count)];
        VRCPlayerApi.GetPlayers(players);
        float baseline = Time.realtimeSinceStartup - PasserbyMinSeconds - 1f;
        for (int i = 0; i < players.Length; i++)
        {
            if (Utilities.IsValid(players[i]))
                playerJoinedAt.SetValue(players[i].playerId, baseline);
        }
    }

    private void Start()
    {
        EnsureState();
    }

    public override void OnPlayerJoined(VRCPlayerApi player)
    {
        EnsureState();
        if (!Utilities.IsValid(player)) return;
        float stamp = player.isLocal ? Time.realtimeSinceStartup - PasserbyMinSeconds - 1f : Time.realtimeSinceStartup;
        playerJoinedAt.SetValue(player.playerId, stamp);
    }

    public override void OnPlayerLeft(VRCPlayerApi player)
    {
        EnsureState();
        if (!Utilities.IsValid(player)) return;
        playerJoinedAt.Remove(player.playerId);
    }

    public bool HasCurrentCache()
    {
        EnsureState();
        return Mode == ModeRoom ? roomHasData : personalHasData;
    }

    public DataList RawSongs()
    {
        EnsureState();
        return Mode == ModeRoom ? roomSongs : personalSongs;
    }

    public DataList FilteredSongs()
    {
        EnsureState();
        DataList source = RawSongs();
        if (source == null || source.Count == 0 || songQueue == null) return source == null ? new DataList() : source;
        DataList filtered = new DataList();
        for (int i = 0; i < source.Count; i++)
        {
            DataToken row = source[i];
            if (row.TokenType != TokenType.DataDictionary) continue;
            DataToken idToken;
            string id = row.DataDictionary.TryGetValue("id", TokenType.String, out idToken) ? idToken.String : "";
            if (id != "" && songQueue.ContainsSongId(id)) continue;
            filtered.Add(row);
        }
        return filtered;
    }

    public void EnsureLoaded(bool forceRefresh)
    {
        EnsureState();
        if (!forceRefresh)
        {
            float age = Time.realtimeSinceStartup - (Mode == ModeRoom ? roomFetchedAt : personalFetchedAt);
            if (HasCurrentCache() && age < CacheTtlSeconds)
            {
                Failed = false;
                ErrorMessage = "";
                NotifyLibrary();
                return;
            }
        }
        RequestCurrent(forceRefresh);
    }

    public void SetMode(int nextMode)
    {
        EnsureState();
        int clamped = nextMode == ModeRoom ? ModeRoom : ModePersonal;
        if (Mode == clamped && (HasCurrentCache() || pending))
        {
            NotifyLibrary();
            return;
        }
        CancelPending();
        Mode = clamped;
        Failed = false;
        ErrorMessage = "";
        EnsureLoaded(false);
    }

    public void RefreshCurrent()
    {
        EnsureState();
        RequestCurrent(true);
    }

    public void CancelPending()
    {
        EnsureState();
        requestVersion++;
        if (pending)
        {
            pending = false;
            IsLoading = false;
            if (transport != null && transport.Busy && transport.IsRecommendActive())
                transport.CancelSearch();
        }
    }

    private void RequestCurrent(bool refresh)
    {
        if (transport == null || VRCUrl.IsNullOrEmpty(transport.recommendOpenUrl))
        {
            Failed = true;
            ErrorMessage = "推荐接口未配置";
            IsLoading = false;
            NotifyLibrary();
            return;
        }
        if (transport.Busy) transport.CancelSearch();

        requestVersion++;
        pendingVersion = requestVersion;
        pendingMode = Mode;
        pending = true;
        resultApplied = false;
        IsLoading = true;
        Failed = false;
        ErrorMessage = "";
        ProgressConfirmed = ProgressTotal = 0;

        int pageOffset = 0;
        if (refresh)
        {
            if (Mode == ModeRoom) { roomPageOffset = (roomPageOffset + 1) & 15; pageOffset = roomPageOffset; }
            else { personalPageOffset = (personalPageOffset + 1) & 15; pageOffset = personalPageOffset; }
        }

        byte[] payload = Mode == ModeRoom
            ? BuildRoomPayload(0, refresh)
            : BuildPersonalPayload(0, refresh);

        // If refresh flag is true, server rotates exposure epoch so page=0 always gets fresh top songs.
        if (!refresh && pageOffset > 0)
        {
            payload = Mode == ModeRoom
                ? BuildRoomPayload(pageOffset, false)
                : BuildPersonalPayload(pageOffset, false);
        }

        if (payload == null || payload.Length < 2)
        {
            pending = false;
            IsLoading = false;
            Failed = true;
            ErrorMessage = "推荐请求编码失败";
            NotifyLibrary();
            return;
        }

        ProgressTotal = (payload.Length * 8 + 11) / 12;
        NotifyLibrary();
        transport.BeginRecommend(payload);
    }

    private int WriteVaruint(byte[] buffer, int cursor, long value)
    {
        if (value < 0) value = 0;
        while (cursor < buffer.Length)
        {
            byte chunk = (byte)(value & 0x7FL);
            value >>= 7;
            if (value > 0) buffer[cursor++] = (byte)(chunk | 0x80);
            else { buffer[cursor++] = chunk; return cursor; }
        }
        return -1;
    }

    private byte[] SliceBytes(byte[] buffer, int length)
    {
        if (length <= 0) return null;
        byte[] outBytes = new byte[length];
        for (int i = 0; i < length; i++) outBytes[i] = buffer[i];
        return outBytes;
    }

    private long LocalPlayerNumber()
    {
        if (rankClient == null || !Utilities.IsValid(Networking.LocalPlayer)) return 0L;
        return rankClient.PlayerRankNumber(Networking.LocalPlayer);
    }

    private long CurrentRoomNumber()
    {
        if (rankClient == null || session == null) return 0L;
        return rankClient.RoomRankNumber(session.RankRoomId);
    }

    private byte[] BuildPersonalPayload(int page, bool refresh)
    {
        byte[] buf = new byte[16];
        int flags = (refresh ? 2 : 0) | ((page & 15) << 2);
        buf[0] = (byte)flags;
        int cursor = WriteVaruint(buf, 1, LocalPlayerNumber());
        return SliceBytes(buf, cursor);
    }

    private byte[] BuildRoomPayload(int page, bool refresh)
    {
        long roomNum = CurrentRoomNumber();
        long[] members = CollectRoomMemberNumbers();
        int count = members == null ? 0 : members.Length;

        byte[] buf = new byte[MaxPayloadBytes];
        int flags = 1 | (refresh ? 2 : 0) | ((page & 15) << 2) | (roomNum > 0 ? 64 : 0);
        buf[0] = (byte)flags;
        int cursor = 1;
        if (roomNum > 0)
        {
            cursor = WriteVaruint(buf, cursor, roomNum);
            if (cursor < 0) return null;
        }
        if (cursor >= buf.Length) return null;
        buf[cursor++] = (byte)count;
        long prev = 0L;
        for (int i = 0; i < count; i++)
        {
            long delta = members[i] - prev;
            if (delta <= 0) continue;
            cursor = WriteVaruint(buf, cursor, delta);
            if (cursor < 0) return null;
            prev = members[i];
        }
        return SliceBytes(buf, cursor);
    }

    private long[] CollectRoomMemberNumbers()
    {
        if (rankClient == null) return new long[0];
        string targetEpoch = "";
        if (session != null && !string.IsNullOrEmpty(session.RankRoomId))
            targetEpoch = rankClient.IdentityEpoch(session.RankRoomId);
        if (targetEpoch == "" && Utilities.IsValid(Networking.LocalPlayer))
            targetEpoch = rankClient.IdentityEpoch(rankClient.PlayerRankId(Networking.LocalPlayer));

        long[] picked = new long[MaxClientRoomMembers];
        int pickedCount = 0;

        // Always prioritize the local player first.
        long localNum = LocalPlayerNumber();
        if (localNum > 0) picked[pickedCount++] = localNum;

        int playerCount = VRCPlayerApi.GetPlayerCount();
        VRCPlayerApi[] players = new VRCPlayerApi[Mathf.Max(1, playerCount)];
        VRCPlayerApi.GetPlayers(players);
        float now = Time.realtimeSinceStartup;

        for (int i = 0; i < players.Length && pickedCount < MaxClientRoomMembers; i++)
        {
            VRCPlayerApi p = players[i];
            if (!Utilities.IsValid(p) || p.isLocal) continue;

            // Passerby debounce: ignore players who joined less than 45 seconds ago.
            DataToken joinedToken;
            if (playerJoinedAt != null && playerJoinedAt.TryGetValue(p.playerId, TokenType.Float, out joinedToken))
            {
                if (now - joinedToken.Float < PasserbyMinSeconds) continue;
            }

            string rid = rankClient.PlayerRankId(p);
            if (rid == "") continue;
            if (targetEpoch != "" && rankClient.IdentityEpoch(rid) != targetEpoch) continue;
            long num = rankClient.PlayerRankNumber(p);
            if (num <= 0) continue;

            bool duplicate = false;
            for (int j = 0; j < pickedCount; j++)
            {
                if (picked[j] == num) { duplicate = true; break; }
            }
            if (!duplicate) picked[pickedCount++] = num;
        }

        // Insertion sort ascending for compact positive delta varuint encoding.
        long[] sorted = new long[pickedCount];
        for (int i = 0; i < pickedCount; i++) sorted[i] = picked[i];
        for (int i = 1; i < pickedCount; i++)
        {
            long key = sorted[i];
            int j = i - 1;
            while (j >= 0 && sorted[j] > key)
            {
                sorted[j + 1] = sorted[j];
                j--;
            }
            sorted[j + 1] = key;
        }
        return sorted;
    }

    public void UpdateProgress(int confirmed, int total)
    {
        if (!pending || pendingVersion != requestVersion) return;
        ProgressConfirmed = confirmed;
        ProgressTotal = total;
        NotifyLibrary();
    }

    public void TransportResultReady()
    {
        if (!pending || resultApplied || pendingVersion != requestVersion) return;
        resultApplied = true;
        ApplyResponse(transport == null ? "" : transport.Response);
    }

    public void TransportSucceeded()
    {
        if (!pending || pendingVersion != requestVersion) return;
        pending = false;
        IsLoading = false;
        if (!resultApplied) ApplyResponse(transport == null ? "" : transport.Response);
        else NotifyLibrary();
    }

    public void TransportFailed()
    {
        if (!pending || pendingVersion != requestVersion) return;
        pending = false;
        IsLoading = false;
        Failed = true;
        ErrorMessage = transport != null && transport.Error != "" ? transport.Error : "推荐加载失败，请重试";
        NotifyLibrary();
    }

    public void TransportCancelled()
    {
        if (!pending || pendingVersion != requestVersion) return;
        pending = false;
        IsLoading = false;
        NotifyLibrary();
    }

    private void ApplyResponse(string json)
    {
        DataToken root;
        if (string.IsNullOrEmpty(json) || !VRCJson.TryDeserializeFromJson(json, out root) || root.TokenType != TokenType.DataDictionary)
        {
            Failed = true;
            ErrorMessage = "推荐响应无效，请重试";
            IsLoading = false;
            NotifyLibrary();
            return;
        }
        DataDictionary body = root.DataDictionary;
        DataToken okTok, songsTok;
        if (!body.TryGetValue("ok", TokenType.Boolean, out okTok) || !okTok.Boolean ||
            !body.TryGetValue("songs", TokenType.DataList, out songsTok))
        {
            DataToken errTok;
            Failed = true;
            ErrorMessage = body.TryGetValue("error", TokenType.String, out errTok) && errTok.String != "" ? errTok.String : "推荐暂不可用，请重试";
            IsLoading = false;
            NotifyLibrary();
            return;
        }

        DataList incoming = songsTok.DataList;
        DataList clean = new DataList();
        DataDictionary seen = new DataDictionary();
        for (int i = 0; i < incoming.Count; i++)
        {
            DataToken row = incoming[i];
            if (library != null && !library.ValidSong(row)) continue;
            if (row.TokenType != TokenType.DataDictionary) continue;
            DataToken idTok;
            if (!row.DataDictionary.TryGetValue("id", TokenType.String, out idTok)) continue;
            if (seen.ContainsKey(idTok.String)) continue;
            seen.SetValue(idTok.String, true);
            clean.Add(row);
        }

        float now = Time.realtimeSinceStartup;
        if (pendingMode == ModeRoom)
        {
            roomSongs = clean;
            roomFetchedAt = now;
            roomHasData = true;
        }
        else
        {
            personalSongs = clean;
            personalFetchedAt = now;
            personalHasData = true;
        }
        Failed = false;
        ErrorMessage = "";
        IsLoading = false;
        NotifyLibrary();
    }

    private void NotifyLibrary()
    {
        if (library != null) library.RefreshRecommendationsView();
    }
}
