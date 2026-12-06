using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Native85Server.Data;

internal sealed class NativeFairSkillSession : IDisposable
{
    private static readonly AsyncLocal<NativeFairSkillSession?> Current=new();
    private readonly NativeFairSkillSession? _prior=Current.Value;
    private bool _fair;
    internal int Role { get; set; }
    internal NativeFairSkillSession(bool fair)
    {
        _fair=fair;
        Current.Value=this;
    }
    internal static bool UsesFairSkills(int role)=>Current.Value is { _fair:true } view && view.Role==role;
    internal bool SetMode(bool fair)
    {
        if (_fair==fair) return false;
        _fair=fair;
        return true;
    }
    public void Dispose()=>Current.Value=_prior;
}

internal sealed record FairSkillData(WorldSkillTree First,WorldSkillTree Second,Dictionary<ushort,byte[]> Commands,byte Version)
{
    public byte LetheState {get;init;}=byte.MaxValue;
    public byte SecondLetheState {get;init;}=byte.MaxValue;
    public WorldSkillTree? LetheBackup {get;init;}
    public WorldSkillTree? SecondLetheBackup {get;init;}
    internal static FairSkillData Capture(WorldState state,byte version)=>
        new(state.GetSkillTree(0),state.GetSkillTree(1),state.SkillCommands,version)
        {LetheState=state.OneDayLetheState,SecondLetheState=state.OneDayLetheSecondState,
            LetheBackup=state.OneDayLetheBackup,SecondLetheBackup=state.OneDayLetheSecondBackup};
    internal WorldState Apply(WorldState state)
    {
        var active=state.SkillTreeIndex==1 ? Second : First;
        return state with {Skills=active.Skills,Sp=active.Sp,Sfp=active.Sfp,
            InactiveSkillTree=state.SkillTreeIndex==1 ? First : Second,SkillCommands=Commands,
            OneDayLetheState=LetheState,OneDayLetheSecondState=SecondLetheState,
            OneDayLetheBackup=LetheBackup,OneDayLetheSecondBackup=SecondLetheBackup};
    }
}

internal sealed partial class LocalStore
{
    private static LoadedCharacter FairChannelView(SqliteConnection db,SqliteTransaction tx,LocalCharacter role,
        WorldState state,NativePvfArchive archive)
    {
        var owner=new LoadedCharacter(role,state);
        if(!NativeFairSkillSession.UsesFairSkills(role.Id)) return owner;
        var rules=NativeFairSkillRules.For(archive);
        using var cmd=db.CreateCommand(); cmd.Transaction=tx;
        cmd.CommandText="SELECT document FROM native_fair_pvp_skill WHERE character_id=$id";
        cmd.Parameters.AddWithValue("$id",role.Id);
        var document=cmd.ExecuteScalar() as string;
        var saved=document==null ? null : JsonSerializer.Deserialize<FairSkillData>(document)
            ?? throw new InvalidDataException("公平决斗技能存档无效。");
        if(saved==null || saved.Version!=rules.Version && role.PvpRecord.Grade<rules.ResetGrades.GetValueOrDefault(rules.Version))
        {
            var tree=rules.Tree(owner,archive,false);
            saved=new(tree,tree,[],rules.Version);
        }
        var view=saved.Apply(state) with { DungeonSkillData=FairSkillData.Capture(state,rules.Version) };
        return owner with {State=view};
    }
    private static WorldState SaveFairChannelSkills(SqliteConnection db,SqliteTransaction tx,int role,WorldState state)
    {
        if (state.DungeonSkillData is not { } normal) return state;
        var skills=FairSkillData.Capture(state,normal.Version);
        using var cmd=db.CreateCommand(); cmd.Transaction=tx;
        cmd.CommandText="""
            INSERT INTO native_fair_pvp_skill(character_id,document) VALUES($id,$doc)
            ON CONFLICT(character_id) DO UPDATE SET document=excluded.document WHERE document<>excluded.document
            """;
        cmd.Parameters.AddWithValue("$id",role); cmd.Parameters.AddWithValue("$doc",JsonSerializer.Serialize(skills));
        cmd.ExecuteNonQuery();
        // Another subsystem can award dungeon SP while the player is on a fair channel.
        // Read that tree in the writing transaction before replacing the shared world document.
        cmd.CommandText="SELECT document FROM character_world_state WHERE character_id=$id";
        var current=JsonSerializer.Deserialize<WorldState>((string)cmd.ExecuteScalar()!) ?? throw new InvalidDataException("角色技能存档无效。");
        return FairSkillData.Capture(current,normal.Version).Apply(state) with { DungeonSkillData=null };
    }
}
