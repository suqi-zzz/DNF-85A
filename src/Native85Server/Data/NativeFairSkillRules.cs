using System.Runtime.CompilerServices;

namespace Native85Server.Data;

internal sealed class NativeFairSkillRules
{
    private sealed record Grants(Dictionary<byte,int> Normal,Dictionary<byte,int> Basic);
    private readonly Dictionary<(int Job,int Growth,int Stage,int Grade),Grants> _skills=[];
    private readonly Dictionary<(int Job,int Growth),int> _fallback=[];
    private readonly Dictionary<(int Job,int Growth),Dictionary<byte,int>> _freeLevels=[];
    private readonly int[][] _points;
    internal readonly Dictionary<int,int> ResetGrades=[];
    internal byte Version { get; }
    private static readonly ConditionalWeakTable<NativePvfArchive,NativeFairSkillRules> Catalogs=new();
    internal static NativeFairSkillRules For(NativePvfArchive archive)=>Catalogs.GetValue(archive,a=>new(a));

    private NativeFairSkillRules(NativePvfArchive archive)
    {
        const string points="etc/pvpskillpoint.etc";
        var tokens=archive.Tokens(points);
        int[] Section(string tag) => tokens.Skip(NativePvfSections.FindUnique(tokens,points,tag)+1)
            .TakeWhile(t=>t.Type!=5).Select(t=>t.ScanInt(points)).ToArray();
        var values=Section("[skill point]");
        if(values.Length==0 || values.Length%55!=0) throw new InvalidDataException(points);
        _points=values.Chunk(55).ToArray();
        Version=checked((byte)Section("[version]").Single());
        foreach(var pair in Section("[init skill tree]").Chunk(2))
        {
            if(pair.Length!=2 || !ResetGrades.TryAdd(pair[0],pair[1])) throw new InvalidDataException(points);
        }
        var fair=new Dictionary<(int Job,int Growth,int Stage),Grants>();
        foreach (var path in NativeCharacterInitialData.Index(archive,"etc/pvpskilltree.lst").Values)
        {
            string file="etc/"+path;
            var t=archive.Tokens(file);
            int job=0,growth=0,stage=0,grade=0,at=0;
            int Number()=>at<t.Count ? t[at++].ScanInt(file) : throw new InvalidDataException(file);
            while(at<t.Count)
            {
                var tag=t[at++]; if(tag.Type!=5) continue;
                switch(tag.Text)
                {
                    case "[level]": grade=Number(); break;
                    case "[job index]": job=Number(); break;
                    case "[grow type index]": growth=Number(); break;
                    case "[awakening type]": stage=Number(); break;
                    case "[skill]":
                    case "[static basic skill]":
                        var key=(job,growth,stage,grade);
                        if (!_skills.TryGetValue(key,out var grants)) _skills[key]=grants=new([],[]);
                        if (!fair.TryGetValue((job,growth,stage),out var all)) fair[(job,growth,stage)]=all=new([],[]);
                        bool basic=tag.Text=="[static basic skill]";
                        while(at<t.Count && t[at].Type!=5)
                        {
                            int skill=Number(), level=Number();
                            if (skill is <0 or >255 || level is <0 or >255) throw new InvalidDataException(file);
                            (basic ? grants.Basic : grants.Normal)[(byte)skill]=level;
                            (basic ? all.Basic : all.Normal)[(byte)skill]=level;
                        }
                        break;
                }
            }
        }
        var catalog=NativeSkillCatalog.For(archive);
        foreach(var (key,all) in fair.Where(p=>p.Key.Stage==0))
        {
            int Cost(KeyValuePair<byte,int> row)
            {
                var skill=catalog.Find((byte)key.Job,row.Key);
                if(skill==null) return 0;
                var costs=skill.Learning.PointCosts;
                return row.Value>costs.Length ? -1 : costs.Take(row.Value).Sum();
            }
            _fallback[(key.Job,key.Growth)]=all.Normal.Sum(Cost)-all.Basic.Sum(Cost);
            _freeLevels[(key.Job,key.Growth)]=all.Basic.Where(p=>catalog.Find((byte)key.Job,p.Key)!=null).ToDictionary();
        }
    }

    internal IReadOnlyDictionary<byte,int>? FreeLevels(LocalCharacter role) =>
        _freeLevels.GetValueOrDefault((role.Job,role.FirstGrowType));

    internal WorldSkillTree Tree(LoadedCharacter owner,NativePvfArchive archive,bool reset)
    {
        var role=owner.Character;
        int grade=role.PvpRecord.Grade;
        var grants=new Dictionary<byte,int>();
        void Include(bool basic)
        {
            for(int stage=0;stage<=role.SecondGrowType;stage++)
                for(int rank=0;rank<=grade;rank++)
                    if(_skills.TryGetValue((role.Job,role.FirstGrowType,stage,rank),out var group))
                        foreach(var (id,level) in (basic ? group.Basic : group.Normal))
                            grants[id]=basic ? Math.Max(level,grants.GetValueOrDefault(id)) : level;
        }
        if (!reset) Include(false);
        Include(true);
        int idx=5*role.Job+role.FirstGrowType;
        int sp=idx>=0 && idx<55 ? _points[Math.Min(grade,_points.Length-1)][idx] : 0;
        int fallback=_fallback.GetValueOrDefault((role.Job,role.FirstGrowType));
        sp=reset ? (sp==0 ? fallback : sp) : (sp==0 ? 0 : sp-fallback);
        var skills=NativeCharacterSkillGrants.For(archive).ApplyGrants(role,[],
            grants.Where(kv=>kv.Value>0).Select(kv=>(kv.Key,kv.Value)));
        return new(skills,Math.Max(0,sp),0);
    }
}
