using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed record EscortCargo(int Item,int Value,int Fee,bool Free);
internal sealed record EscortRoute(int Minimum,int Maximum,int[] Choices);
internal sealed record EscortPayout(LoadedCharacter Owner,NativePacket[] Packets,bool Mail);

internal sealed class NativeGoldenCommerce
{
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<NativePvfArchive,NativeGoldenCommerce> Catalogs = new();
    internal static NativeGoldenCommerce For(NativePvfArchive archive) => Catalogs.GetValue(archive,a=>new(a));
    private readonly Dictionary<int,EscortCargo> _cargo = [];
    internal readonly Dictionary<int,EscortRoute> Routes = [];
    internal int SelectMilliseconds { get; }
    internal int ExperiencePermyriad { get; }
    private readonly List<(int High,int Low)> _ranks = [];
    internal EscortCargo? Cargo(int dungeon,int item) =>
        Routes.TryGetValue(dungeon,out var route) && route.Choices.Contains(item) ? _cargo.GetValueOrDefault(item) : null;
    internal EscortCargo Default(int dungeon) => Routes[dungeon].Choices.Select(id => _cargo[id]).Single(c => c.Free);
    internal int Rank(int percent) => _ranks.FindIndex(range=>percent<=range.High && percent>=range.Low);

    internal NativeGoldenCommerce(NativePvfArchive archive)
    {
        const string path = "event/goldencommerce/goldencommerce.info";
        var tokens = archive.Tokens(path);
        int at = 0;
        int Number() => at < tokens.Count ? tokens[at++].ScanInt(path) : throw new InvalidDataException(path);
        float Float() => at < tokens.Count ? tokens[at++].ScanFloat(path) : throw new InvalidDataException(path);
        bool Data() => at < tokens.Count && tokens[at].Type != 5;
        void End(string tag)
        {
            if (at >= tokens.Count || tokens[at++].Text != tag) throw new InvalidDataException(path+" "+tag);
        }
        while (at < tokens.Count)
        {
            if (tokens[at++] is not {Type:5,Text:{ } tag}) continue;
            switch (tag)
            {
                case "[load item]":
                    while (Data())
                    {
                        int id=Number(), value=Number(), fee=Number();
                        float param3=Float(), param4=Float();
                        int free=Number(), type=Number();
                        if (id<=0 || value<=0 || fee<0 || param3<=0 || param4<=0 || type<0 ||
                            free is <0 or >1 || free==1 && fee!=0 || !_cargo.TryAdd(id,new(id,value,fee,free==1)))
                            throw new InvalidDataException(path+" "+tag);
                    }
                    End("[/load item]"); break;
                case "[dungeon each condition]":
                    while (Data())
                    {
                        int dungeon=Number(), min=Number(), max=Number();
                        var choices=new List<int>();
                        while (Data())
                        {
                            int id=Number();
                            if (id==-1) break;
                            if (id<=0 || choices.Contains(id)) throw new InvalidDataException(path+" "+tag);
                            choices.Add(id);
                        }
                        if (min<=0 || max<min || max>255 || choices.Count==0 || !Routes.TryAdd(dungeon,new(min,max,choices.ToArray())))
                            throw new InvalidDataException(path+" "+tag);
                    }
                    End("[/dungeon each condition]"); break;
                case "[rank data]":
                    while (Data())
                    {
                        int high=Number(),low=Number();
                        if (low<0 || high>100 || high<low) throw new InvalidDataException(path+" "+tag);
                        _ranks.Add((high,low));
                    }
                    End("[/rank data]"); break;
                case "[select time]": SelectMilliseconds=Number(); break;
                case "[exp rate]": ExperiencePermyriad=checked((int)Math.Round(Float()*10000)); break;
            }
        }
        if (SelectMilliseconds<=0 || ExperiencePermyriad<=0 || Enumerable.Range(0,101).Any(i=>_ranks.Count(r=>i>=r.Low && i<=r.High)!=1))
            throw new InvalidDataException(path);
        foreach (var route in Routes.Values)
            if (route.Choices.Any(id=>!_cargo.ContainsKey(id)) || route.Choices.Count(id=>_cargo[id].Free)!=1)
                throw new InvalidDataException(path+" 货物配置无效。");
    }
}

internal sealed partial class LocalStore
{
    internal EscortPayout SettleEscort(LocalCharacter role,NativePvfResources resources,TutorialRun run,ChannelDefinition channel,
        float globalExperience,ushort uid,int seat,int members,EscortCargo cargo,byte percent,bool samePcRoom)
    {
        var manage=CharacterManage(role.AccountId,resources.CharacterManage);
        using var db=Open(); using var tx=db.BeginTransaction(deferred:false);
        var template=resources.Templates[role.Job];
        var owner=LoadCharacter(db,tx,role.AccountId,role.Id,template,resources.Archive);
        if (owner.State.LastEscortReward==run.InstanceId) return new(owner,[],false);
        int grade=resources.GoldenCommerce.Rank(percent);
        if (grade<0) throw new InvalidDataException("护送结果缺少 PVF 评级。");
        int payout=checked((int)((long)cargo.Value*percent/100));
        int elapsed=checked((int)run.Clock.PlayingMilliseconds);
        var result=new NativeDungeonResult(run.Scene.DungeonId,run.Scene.Difficulty,elapsed,grade,0,0,false);
        var best=PlanDungeonBestTime(owner,result);
        var experience=NativeSoloClearPlan.ClearExperience(run,owner,channel,resources,MonsterRewards,
            ClearRewardEvents,manage,members,resources.Ranks.RewardBonusIndex(grade),globalExperience,samePcRoom);
        var saved=NativeExperience.Add(best.Loaded,checked((int)experience.Total),template,resources.Archive);
        saved=saved with {State=saved.State with {LastEscortReward=run.InstanceId}};
        SaveDungeonCharacter(db,tx,saved);
        var now=_clock.GetUtcNow();
        bool mail=PostLevelQuestMail(db,tx,owner.Character.Level,saved,resources.Archive,now);
        if (payout>0)
        {
            InsertMail(db,tx,role.Id,0,"Golden Commerce Reward"u8.ToArray(),[],payout,null,now.ToUnixTimeSeconds(),MailExpiration(now));
            mail=true;
        }
        uint token=BitConverter.ToUInt32(run.InstanceId.ToByteArray()) ^ (uint)role.Id ^ (uint)cargo.Item ^ ((uint)percent<<24) ^ 0x47434D52u;
        using var receipt=new PacketWriter(); receipt.I32(payout); receipt.Byte(percent); receipt.U32(token==0 ? 1 : token);
        var cards=new NativeCardReward?[4];
        if (payout>0) cards[seat]=new(payout,null);
        var reward=DungeonRewardPackets.ClearReward(new(experience,[],cards,0,new NativeCardReward?[4],0,false,false,false));
        NativePacket[] notices=[new(0,(ushort)NotificationType.ENUM_NOTIPACKET_GOLDEN_COMMERCE_REWARD,receipt.ToArray()),
            new(0,(ushort)NotificationType.ENUM_NOTIPACKET_PLAY_RESULT,DungeonResultPackets.SoloPlayResult(result,best,uid)),
            new(0,(ushort)NotificationType.ENUM_NOTIPACKET_CLEAR_DUNGEON_REWARD,reward)];
        tx.Commit();
        return new(saved,notices,mail);
    }

    internal (LoadedCharacter? Owner,byte Error,int Slot) LoadEscortCargo(LocalCharacter role,NativePvfResources resources,
        int dungeon,int item)
    {
        var cargo = resources.GoldenCommerce.Cargo(dungeon,item);
        if (cargo == null) return (null,23,-1);
        using var db = Open(); using var tx = db.BeginTransaction(deferred:false);
        var owner = LoadCharacter(db,tx,role.AccountId,role.Id,resources.Templates[role.Job],resources.Archive);
        if (cargo.Free) return (owner,0,-1);
        var supply = owner.State.Items.Where(i=>i.Location=="main" && i.ItemId==item && i.Slot>0)
            .OrderBy(i=>i.Slot).FirstOrDefault();
        if (supply == null || supply.Count<1 || supply.UnlockAtUtc.HasValue) return (null,21,-1);
        if (owner.State.Money<cargo.Fee) return (null,22,-1);
        var updated = owner.State with { Money=owner.State.Money-cargo.Fee,
            Items=owner.State.Items.Where(i=>i!=supply || i.Count>1).Select(i=>i==supply ? i with {Count=i.Count-1} : i).ToArray() };
        SaveWorldAndItems(db,tx,role.Id,updated);
        tx.Commit();
        return (owner with {State=updated},0,supply.Slot);
    }
}
