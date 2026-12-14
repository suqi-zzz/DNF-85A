using System.Buffers.Binary;
using Microsoft.Data.Sqlite;
using System.Numerics;
using System.Text.Json;
using Native85Server.Protocol;

namespace Native85Server.Data;

internal readonly record struct NativePvpRecord(int Wins, int Losses, int Points, byte Grade, byte Status)
{
    internal static NativePvpRecord FromStorage(byte[] bytes)
    {
        if (bytes.Length != 33 * sizeof(int)) throw new InvalidDataException("决斗记录长度无效。");
        int Field(int index) => BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(index * sizeof(int)));
        return new(Field(0), Field(1), Field(2), checked((byte)Field(5)), unchecked((byte)Field(23)));
    }

    internal byte[] Packet(NativePvpGrades grades)
    {
        var range = grades.Range(Grade);
        using var w = new PacketWriter();
        w.I32(Wins); w.I32(Losses); w.I32(Points);
        w.I32(range.Current); w.I32(range.Next); w.Byte(Grade); w.Byte(Status);
        return w.ToArray();
    }
}

// PvpResultType is the 33-int character record in the 85A server.
internal sealed class NativePvpResult
{
    private readonly int[] _fields = new int[33];
    internal int Kills => _fields[6];
    internal int BattleScore => unchecked(_fields[17] + _fields[18] + _fields[19] + _fields[20] +
        _fields[27] + _fields[28] + _fields[29] + _fields[30]);

    internal static NativePvpResult ReadReport(byte[] body)
    {
        var reader = new PacketReader(body);
        var report = new NativePvpResult();
        report._fields[4] = -1;
        ReadOnlySpan<int> shortFields = [6, 7, 8, 9, 14, 15, 12, 13, 10, 11, 16];
        ReadOnlySpan<int> intFields = [17, 27, 28, 29, 30, 18, 19, 20, 31, 32];
        foreach (int index in shortFields) report._fields[index] = unchecked((short)reader.U16());
        foreach (int index in intFields) report._fields[index] = reader.I32();
        reader.U16();
        reader.U16();
        reader.EndWithCipherTail();
        return report;
    }

    internal byte[] Accumulate(byte[]? previous)
    {
        const int size = 33 * sizeof(int);
        if (previous != null && previous.Length != size) throw new InvalidDataException("决斗记录长度无效。");
        var bytes = previous?.ToArray() ?? new byte[size];
        int Get(int index) => BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(index * sizeof(int)));
        void Set(int index, int value) => BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(index * sizeof(int)), value);
        int count = Get(21);
        if (count < 0 || count == int.MaxValue) throw new InvalidDataException("决斗记录场数无效。");
        if (count == 0)
        {
            // The native first report preserves the character's existing slot 22.
            for (int i = 0; i < _fields.Length; i++)
                if (i != 22) Set(i, _fields[i]);
        }
        else
        {
            for (int i = 6; i <= 20; i++)
                Set(i, (int)(((long)count * Get(i) + _fields[i]) / (count + 1L)));
        }
        Set(21, count + 1);
        return bytes;
    }
}

internal enum NativePvpScoreMode { Duel, Team, Individual, Relay }
internal sealed record WorldPvpMissions(ushort History, ushort TeamHistory, ushort OtherHistory, int Within, int[] Cleared)
{
    public Dictionary<int,GmMissionProgress> Active { get; init; } = [];
}
internal readonly record struct NativePvpScoreAward(int Character, NativePvpScoreMode Mode, bool Won, bool Lost, int Kills,
    int WinPoints, int RatingDelta, NativePvpBattleRules Rules);
internal readonly record struct NativePvpWalletReceipt(int Character, int WinPoints, NativePvpRecord Record, int RatingDelta, int Within,
    bool PaysWinPoints);

internal sealed partial class LocalStore
{
    internal IReadOnlyList<NativePvpWalletReceipt> RecordPvpReport(int character, NativePvpResult report,
        IReadOnlyList<NativePvpScoreAward> awards, long now)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: false);
        using var cmd = db.CreateCommand();
        cmd.Transaction = transaction;
        cmd.Parameters.AddWithValue("$character", character);
        cmd.CommandText = "SELECT result FROM character_pvp_result WHERE character_id=$character";
        byte[] next = report.Accumulate((byte[]?)cmd.ExecuteScalar());
        cmd.CommandText = """
            INSERT INTO character_pvp_result(character_id,result) VALUES($character,$result)
            ON CONFLICT(character_id) DO UPDATE SET result=excluded.result
            """;
        cmd.Parameters.AddWithValue("$result", next);
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidDataException("决斗记录写入失败。");
        var receipts = ApplyPvpAwards(db, transaction, awards, now);
        transaction.Commit();
        return receipts;
    }

    internal IReadOnlyList<NativePvpWalletReceipt> SettleReportedPvp(IReadOnlyList<NativePvpScoreAward> awards, long now)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: false);
        var receipts = ApplyPvpAwards(db, transaction, awards, now);
        transaction.Commit();
        return receipts;
    }

    private static List<NativePvpWalletReceipt> ApplyPvpAwards(SqliteConnection db, SqliteTransaction transaction,
        IReadOnlyList<NativePvpScoreAward> awards, long now)
    {
        var receipts = new List<NativePvpWalletReceipt>();
        foreach (var award in awards)
        {
            UpdateIntegratedScore(db, transaction, award);
            receipts.Add(SettlePvpPlayer(db, transaction, award, now));
        }
        return receipts;
    }

    private static NativePvpWalletReceipt SettlePvpPlayer(SqliteConnection db, SqliteTransaction tx, NativePvpScoreAward award, long now)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.Parameters.AddWithValue("$id", award.Character);
        cmd.CommandText = """
            SELECT format, document, account_id, result FROM character_world_state w
            JOIN characters c ON c.id=w.character_id JOIN character_pvp_result r ON r.character_id=c.id
            WHERE c.id=$id AND c.slot>=0
            """;
        byte[] result;
        int balance;
        WorldPvpMissions missions;
        using (var row = cmd.ExecuteReader())
        {
            if (!row.Read()) throw new InvalidDataException("决斗结算缺少角色记录。");
            var state = ReadWorldState(row, award.Character, row.GetInt32(2));
            result = (byte[])row[3];
            if (result.Length != 132 || state.WinPoints < 0) throw new InvalidDataException("决斗结算数据无效。");
            balance = checked(state.WinPoints + award.WinPoints);
            missions = state.PvpMissions ?? new(0, 0, 0, 0, []);
        }
        // The local economy stores the spendable balance in the world document.
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(22 * sizeof(int)), balance);
        var before = NativePvpRecord.FromStorage(result);
        bool lossEvent = award.RatingDelta < 0 && before.Grade is > 9 and <= 19 && LoadEventParameter(db, tx, 54, now).HasValue;
        int delta = award.Rules.PaysWinPoints ? award.Rules.RevisedRating(award.RatingDelta, before.Grade, lossEvent) : 0;
        int rating = Math.Max(0, checked(before.Points + delta));
        // CUser::update_pvp_point only recalculates ordinary grades through 29.
        int grade = before.Grade<=29 ? award.Rules.Grades.GradeAt(rating) : before.Grade;
        if (delta != 0 && grade > 0 && grade < before.Grade && before.Grade is > 9 and <= 15)
        {
            grade = before.Grade;
            rating = checked(award.Rules.Grades.Range(grade).Current + 1);
        }
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(3 * sizeof(int)), before.Points);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(2 * sizeof(int)), rating);
        if (grade > 0) BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(5 * sizeof(int)), grade);
        if (award.Rules.PaysWinPoints && award.Rules.ChannelType != 0)
        {
            var counter = result.AsSpan((award.Won ? 0 : 1) * sizeof(int));
            BinaryPrimitives.WriteInt32LittleEndian(counter, checked(BinaryPrimitives.ReadInt32LittleEndian(counter) + 1));
        }
        ushort Next(ushort history) => unchecked((ushort)((history << 1) | (award.Won ? 1 : 0)));
        bool team = award.Mode != NativePvpScoreMode.Individual;
        missions = missions with { History = Next(missions.History), TeamHistory = team ? Next(missions.TeamHistory) : missions.TeamHistory,
            OtherHistory = team ? missions.OtherHistory : Next(missions.OtherHistory), Within = delta == 0 ? missions.Within : 0 };
        var record = NativePvpRecord.FromStorage(result);
        int within = missions.Within;
        if (within == 0)
        {
            int winRate = 10 * BitOperations.PopCount((uint)missions.History & 1023u);
            within = award.Rules.Grades.PromotionFor(record.Grade, rating, winRate, missions.Cleared);
            if (within != 0)
            {
                rating = award.Rules.Grades.Range(record.Grade).Next;
                BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(2 * sizeof(int)), rating);
                record = NativePvpRecord.FromStorage(result);
                missions = missions with { Within = within };
            }
        }
        cmd.Parameters.AddWithValue("$balance", balance);
        cmd.Parameters.AddWithValue("$missions", JsonSerializer.Serialize(missions));
        cmd.CommandText = "UPDATE character_world_state SET document=json_set(document,'$.WinPoints',$balance,'$.PvpMissions',json($missions)) WHERE character_id=$id";
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidDataException("决斗胜点入账失败。");
        cmd.Parameters.AddWithValue("$result", result);
        cmd.CommandText = "UPDATE character_pvp_result SET result=$result WHERE character_id=$id";
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidDataException("决斗胜负记录写入失败。");
        return new(award.Character, balance, record, record.Points - before.Points, within, award.Rules.PaysWinPoints);
    }

    private static SqliteCommand OpenIntegratedScore(SqliteConnection db, SqliteTransaction tx, int character)
    {
        using var ensure = db.CreateCommand();
        ensure.Transaction = tx;
        ensure.Parameters.AddWithValue("$id", character);
        ensure.CommandText = "SELECT result FROM character_pvp_result WHERE character_id=$id";
        var old = (byte[]?)ensure.ExecuteScalar();
        int wins = old == null ? 0 : Math.Max(0, NativePvpRecord.FromStorage(old).Wins);
        ensure.CommandText = """
            INSERT INTO integrated_match_pvp_score_0828(charac_no,legacy_accumulated_wins) VALUES($id,$wins)
            ON CONFLICT(charac_no) DO NOTHING
            """;
        ensure.Parameters.AddWithValue("$wins", wins);
        ensure.ExecuteNonQuery();
        var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.Parameters.AddWithValue("$id", character);
        return cmd;
    }

    private static void UpdateIntegratedScore(SqliteConnection db, SqliteTransaction tx, NativePvpScoreAward award)
    {
        using var cmd = OpenIntegratedScore(db, tx, award.Character);
        if (award.Mode == NativePvpScoreMode.Duel)
        {
            if (!award.Won && !award.Lost) return;
            cmd.CommandText = award.Won ? """
                UPDATE integrated_match_pvp_score_0828 SET
                  one_on_one_wins=min(one_on_one_wins+1,4294967295),
                  one_on_one_max_streak=max(one_on_one_max_streak,min(one_on_one_current_streak+1,4294967295)),
                  one_on_one_current_streak=min(one_on_one_current_streak+1,4294967295)
                WHERE charac_no=$id
                """ : "UPDATE integrated_match_pvp_score_0828 SET one_on_one_current_streak=0 WHERE charac_no=$id";
        }
        else
        {
            bool team = award.Mode != NativePvpScoreMode.Individual;
            string group = award.Mode switch {NativePvpScoreMode.Team=>"team_battle",NativePvpScoreMode.Relay=>"leader_battle",_=>"individual_battle"};
            string multi = group + (team ? "_double_kills" : "_multi_kills");
            cmd.CommandText = $"""
                UPDATE integrated_match_pvp_score_0828 SET
                  {group}_wins=min({group}_wins+$win,4294967295),
                  {group}_kills=min({group}_kills+$kills,4294967295),
                  {multi}=min({multi}+$multi,4294967295)
                WHERE charac_no=$id
                """;
            cmd.Parameters.AddWithValue("$win", award.Won ? 1 : 0);
            cmd.Parameters.AddWithValue("$kills", award.Kills);
            cmd.Parameters.AddWithValue("$multi", award.Kills >= 2 ? 1 : 0);
        }
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidDataException("综合决斗战绩写入失败。");
    }

    internal byte[] IntegratedScore(int character, ushort uid)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: false);
        using var cmd = OpenIntegratedScore(db, tx, character);
        cmd.CommandText = """
            SELECT one_on_one_wins,one_on_one_max_streak,one_on_one_perfect_wins,
              leader_battle_wins,leader_battle_kills,leader_battle_double_kills,
              team_battle_wins,team_battle_kills,team_battle_double_kills,
              individual_battle_wins,individual_battle_kills,individual_battle_multi_kills,
              legacy_accumulated_wins FROM integrated_match_pvp_score_0828 WHERE charac_no=$id
            """;
        using var writer = new PacketWriter();
        writer.Byte(1); writer.U16(uid);
        using (var row = cmd.ExecuteReader())
        {
            if (!row.Read()) throw new InvalidDataException("综合决斗战绩读取失败。");
            for (int i = 0; i < row.FieldCount; i++) writer.U32(checked((uint)row.GetInt64(i)));
        }
        tx.Commit();
        return writer.ToArray();
    }
}
