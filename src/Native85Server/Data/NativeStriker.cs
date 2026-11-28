using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed class NativeStrikerRules
{
    internal int MinimumLevel { get; }
    private readonly Dictionary<(int Job,int Growth),HashSet<int>> _skills = [];
    internal NativeStrikerRules(NativePvfArchive archive)
    {
        const string link = "etc/linksystem/characlinksystem.etc", file = "etc/linksystem/striker.etc";
        var levels = archive.Tokens(link);
        int tag = NativePvfSections.FindUnique(levels,link,"[link level]");
        MinimumLevel = levels[tag+1].ScanInt(link);
        var tokens = archive.Tokens(file);
        int at = NativePvfSections.FindUnique(tokens,file,"[striker skill]") + 1;
        while (at<tokens.Count && tokens[at].Type!=5)
        {
            if (at+5>=tokens.Count || tokens[at+5].Type!=7) throw new InvalidDataException("支援兵技能记录截断。");
            var key=(tokens[at].ScanInt(file),tokens[at+1].ScanInt(file));
            if (!_skills.TryGetValue(key,out var skills)) _skills.Add(key,skills=[]);
            skills.Add(tokens[at+2].ScanInt(file));
            at+=6;
        }
    }
    internal bool Allows(LocalCharacter role, byte skill) =>
        role.Level >= MinimumLevel && _skills.TryGetValue((role.Job,role.FirstGrowType),out var specific) &&
        (specific.Contains(skill) || _skills.TryGetValue((role.Job,0),out var common) && common.Contains(skill));
}
internal sealed record SelectedStriker(LoadedCharacter Partner, byte Skill);
internal sealed partial class LocalStore
{
    internal (byte Error,SelectedStriker? Partner) SelectStriker(LocalCharacter role, LocalCharacter candidate, byte skill,
        bool loadedSkills, NativePvfResources resources)
    {
        lock (_gate)
        {
            using var db=Open(); using var tx=db.BeginTransaction(deferred:false);
            using var cmd=db.CreateCommand();cmd.Transaction=tx;
            cmd.Parameters.AddWithValue("$id",role.Id);
            if (role.Id==candidate.Id)
            {
                cmd.CommandText="DELETE FROM character_striker WHERE character_id=$id"; cmd.ExecuteNonQuery(); tx.Commit();
                return (0,null);
            }
            var partner=LoadCharacter(db,tx,role.AccountId,candidate.Id,resources.Templates[candidate.Job],resources.Archive);
            if (partner.Character.Level < resources.Strikers.MinimumLevel) return (14,null);
            if (!loadedSkills) return (19,null);
            if (!resources.Strikers.Allows(partner.Character,skill)) return (21,null);
            cmd.CommandText="""
                INSERT INTO character_striker(character_id,partner,skill) VALUES($id,$partner,$skill)
                ON CONFLICT(character_id) DO UPDATE SET partner=excluded.partner,skill=excluded.skill
                """;
            cmd.Parameters.AddWithValue("$partner",candidate.Id);cmd.Parameters.AddWithValue("$skill",skill);
            cmd.ExecuteNonQuery();tx.Commit();
            return (0,new(partner,skill));
        }
    }
    internal SelectedStriker? RestoreStriker(LocalCharacter role,NativePvfResources resources)
    {
        lock (_gate)
        {
            using var db=Open();using var tx=db.BeginTransaction(deferred:false);
            using var cmd=db.CreateCommand();cmd.Transaction=tx;
            cmd.Parameters.AddWithValue("$id",role.Id);cmd.Parameters.AddWithValue("$account",role.AccountId);
            cmd.CommandText="""
                SELECT c.id,c.job,s.skill FROM character_striker s JOIN characters c ON c.id=s.partner
                WHERE s.character_id=$id AND c.account_id=$account AND c.slot>=0
                """;
            int partner; byte job, skill;
            using(var r=cmd.ExecuteReader())
            {
                if(!r.Read()) return null;
                partner=r.GetInt32(0);job=r.GetByte(1);skill=r.GetByte(2);
            }
            var loaded=LoadCharacter(db,tx,role.AccountId,partner,resources.Templates[job],resources.Archive);
            if(!resources.Strikers.Allows(loaded.Character,skill))
            {
                cmd.CommandText="DELETE FROM character_striker WHERE character_id=$id";cmd.ExecuteNonQuery();
                tx.Commit();return null;
            }
            tx.Commit();return new(loaded,skill);
        }
    }
}
