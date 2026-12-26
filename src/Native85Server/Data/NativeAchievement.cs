using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed record WorldAchievement(ushort First,ushort Second,ushort Third)
{
    internal bool Complete => First == 0 && Second == 0 && Third == 0;
    internal void Write(PacketWriter w) { w.U16(First); w.U16(Second); w.U16(Third); }
}

internal sealed record NativeAchievement(int Id, WorldAchievement Delta)
{
    internal static NativeAchievement Read(byte[] bytes)
    {
        var r = new PacketReader(bytes); var report = new NativeAchievement(r.I32(),new(r.U16(),r.U16(),r.U16()));
        r.EndWithCipherTail(); return report;
    }
    internal static NativeQuestMail? ReadMail(NativePvfArchive archive,string path,ScriptToken[] row)
    {
        if (row.Length == 0) return null;
        if (row.Length < 4) throw new InvalidDataException($"成就邮寄配置截断：{path}");
        int item = row[0].ScanInt(path), count = row[1].ScanInt(path), at = 2;
        var name = NativeScriptStrings.ReadText(archive,row,ref at,path).ToArray();
        at++;
        var text = NativeScriptStrings.ReadText(archive,row,ref at,path).ToArray();
        return item > 0 ? new(1,name,text,[item,count]) : null;
    }
    internal static byte[] List(WorldState state)
    {
        using var w = new PacketWriter(); w.I32(state.Achievements.Count);
        foreach (var (id,progress) in state.Achievements.OrderBy(p=>p.Key)) { w.I32(id); progress.Write(w); }
        return w.ToArray();
    }
}

internal sealed partial class LocalStore
{
    internal (LoadedCharacter Owner,byte[] Reply,byte[]? Complete) UpdateAchievement(LocalCharacter role,
        NativePvfResources resources,NativeAchievement request)
    {
        lock (_gate)
        {
            using var db = Open(); using var tx = db.BeginTransaction(deferred:false);
            var owner = LoadCharacter(db,tx,role.AccountId,role.Id,resources.Templates[role.Job],resources.Archive);
            var state = owner.State;
            var previous = state.Achievements.GetValueOrDefault(request.Id);
            var quest = resources.Quests.Find(request.Id);
            var now = _clock.GetUtcNow();
            byte error = 0;
            if (quest is not { Grade:7 } || owner.Character.Level < quest.MinimumLevel) error = 1;
            else if (previous?.Complete == true || request.Id is 0x1983 or 0x198b && owner.Character.Level <= 69 ||
                request.Id == 0x19c4 && now.ToLocalTime().Hour <= 20) error = 2;
            using var w = new PacketWriter();
            if (error != 0) { w.Byte(0); w.Byte(error); w.I32(previous == null ? 0 : request.Id); return (owner,w.ToArray(),null); }
            var count = quest!.AchievementCounts;
            // CMD18 owns the debit and progress. A client CMD414 can echo the same use.
            if(quest==resources.Quests.ClearCubeTitle)
            {
                w.Byte(1);w.I32(quest.Id);
                (previous ?? new WorldAchievement((ushort)count[0],0,0)).Write(w);
                return (owner,w.ToArray(),null);
            }
            ushort Remaining(int index,int fallback,ushort amount) => (ushort)Math.Max(0,
                (index < count.Length ? unchecked((ushort)count[index]) : fallback) - amount);
            var delta = request.Delta;
            var value = previous == null ? new WorldAchievement(Remaining(0,1,delta.First),Remaining(1,0,delta.Second),Remaining(2,0,delta.Third))
                : new((ushort)Math.Max(0,previous.First-delta.First),(ushort)Math.Max(0,previous.Second-delta.Second),(ushort)Math.Max(0,previous.Third-delta.Third));
            state = state with { Achievements = new(state.Achievements) { [request.Id] = value } };
            w.Byte(1); w.I32(request.Id); value.Write(w);
            byte[]? complete = null;
            bool posted = false;
            if (value.Complete)
                (state,complete,posted)=CompleteAchievement(db,tx,role.Id,resources.Archive,quest,state,now);
            SaveWorldDocument(db,tx,role.Id,state);
            tx.Commit();
            if (posted) QuestMailDelivered?.Invoke(role.AccountId,role.Id);
            return (owner with { State = state },w.ToArray(),complete);
        }
    }

    private static (WorldState State,byte[] Packet,bool Posted) CompleteAchievement(Microsoft.Data.Sqlite.SqliteConnection db,
        Microsoft.Data.Sqlite.SqliteTransaction tx,int characterId,NativePvfArchive archive,NativeQuestDefinition quest,
        WorldState state,DateTimeOffset now)
    {
        var book=NativeTitleBook.For(archive);
        int id=quest.RewardItems.FirstOrDefault()?.ItemId ?? 0;
        var fit=book.Find(id) ?? (Category:0,Slot:0);
        if(id!=0) state=book.Award(state,id,archive);
        bool posted=quest.AchievementMail!=null && PostQuestMail(db,tx,characterId,quest.AchievementMail,archive,now);
        var sectionMail=book.SectionMail(fit.Category,fit.Slot,state.Achievements);
        if(sectionMail!=null) posted|=PostQuestMail(db,tx,characterId,sectionMail,archive,now);
        using var done=new PacketWriter();
        done.I32(quest.Id);done.I32(fit.Category);done.I32(fit.Slot);done.I32(id);
        done.U16(checked((ushort)(state.BookTitles.SingleOrDefault(e=>e.Category==fit.Category && e.Slot==fit.Slot)?.Item.Durability ?? 0)));
        return (state,done.ToArray(),posted);
    }
}
