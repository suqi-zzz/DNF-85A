using System.Text.Json;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed record NativeDragonRecord(byte[] Name,byte Job,byte Grow,byte Awakening,byte Level,int Milliseconds,long UpdatedUtc);

internal sealed partial class LocalStore
{
    private LoadedCharacter RecordDragonTime(LoadedCharacter owner,NativeDungeonResult result)
    {
        if(result.DungeonId!=3539 || result.Difficulty!=2 || result.QuestMaze || result.ClearMilliseconds<=0 ||
            owner.State.DragonTimeAttack is { } prior && prior.Milliseconds<=result.ClearMilliseconds) return owner;
        var role=owner.Character;
        var record=new NativeDragonRecord(role.Name,role.Job,checked((byte)role.FirstGrowType),checked((byte)role.SecondGrowType),
            role.Level,result.ClearMilliseconds,_clock.GetUtcNow().ToUnixTimeSeconds());
        return owner with {State=owner.State with {DragonTimeAttack=record}};
    }

    internal byte[] DragonRanking(int characterId,byte job)
    {
        // A database belongs to one server group. Rank the complete job partition before limiting the displayed rows.
        using var db=Open();using var cmd=db.CreateCommand();
        cmd.CommandText="""
            WITH scores AS (
                SELECT character_id,json_extract(document,'$.DragonTimeAttack') AS record
                FROM character_world_state WHERE json_extract(document,'$.DragonTimeAttack.Job')=$job
            ), ranked AS (
                SELECT character_id,record,row_number() OVER (ORDER BY json_extract(record,'$.Milliseconds'),
                    json_extract(record,'$.UpdatedUtc'),character_id) AS place FROM scores
            )
            SELECT character_id,record,place FROM ranked WHERE place<=100 OR character_id=$id ORDER BY place
            """;
        cmd.Parameters.AddWithValue("$id",characterId);cmd.Parameters.AddWithValue("$job",job);
        using var records=new PacketWriter();
        int count=0,personalTime=0,personalRank=0;
        using var rows=cmd.ExecuteReader();
        while(rows.Read())
        {
            var record=JsonSerializer.Deserialize<NativeDragonRecord>(rows.GetString(1));
            if(record is not {Name.Length:>0 and <=29,Milliseconds:>0,Level:>0} || record.Job!=job)
                throw new InvalidDataException($"巨龙计时榜角色 {rows.GetInt32(0)} 的成绩记录无效。");
            int place=rows.GetInt32(2);
            if(rows.GetInt32(0)==characterId) {personalTime=record.Milliseconds;personalRank=place;}
            if(place>100) continue;
            records.Dstr(record.Name);records.Byte(job);records.Byte(record.Grow);records.Byte(record.Awakening);
            records.Byte(record.Level);records.I32(record.Milliseconds);count++;
        }
        using var response=new PacketWriter();response.Byte(1);response.Byte((byte)count);response.Bytes(records.ToArray());
        response.I32(personalTime);response.I32(personalRank);return response.ToArray();
    }
}
