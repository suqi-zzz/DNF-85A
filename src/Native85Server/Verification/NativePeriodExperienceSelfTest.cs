using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativePeriodExperienceSelfTest
{
    internal static async Task Run(NativePvfArchive original, string directory)
    {
        const int potion = 7544;
        Directory.CreateDirectory(directory);
        NativeStackableUseCatalog.For(original).ValidateAllDefinitions();
        var definition = NativeStackableUseCatalog.For(original).Get(potion);
        string file = definition.Resource;
        byte[] script = NativePvfFixture.ChangeAfter(original, file, "[stat change duration]", 1, 11000);
        NativePvfFixture.ChangeAfter(original, file, "[exp bonus rate]", 1, BitConverter.SingleToUInt32Bits(0.5f), script);
        string path = Path.Combine(directory, "period.pvf");
        var replacements = new Dictionary<string,byte[]> { [file] = script };
        string alchemist = "character/" + NativeCharacterInitialData.Index(original,"character/expertjob.lst")[2];
        var tokens = original.Tokens(alchemist);
        int first = NativePvfSections.FindUnique(tokens,alchemist,"[potion info]")+1;
        int row = Enumerable.Range(first,tokens.Count-first).TakeWhile(i=>tokens[i].Type!=5)
            .Single(i=>(i-first)%2==0 && tokens[i].Integer==690000190);
        replacements[alchemist]=NativePvfFixture.ChangeToken(original,alchemist,tokens[row+1],30000);
        var quest=NativeQuestCatalog.Load(original).Find(201)!;
        var rewardTag=NativePvfFixture.EnsureString(original,replacements,"[enemy reward item]");
        replacements[quest.Resource]=NativePvfFixture.AppendIntegerSection(original.Read(quest.Resource),rewardTag,
            1,1,1,0,3080,1,25,-1);
        NativePvfFixture.Write(original, path, replacements);
        using var runtime = new NativePvfRuntime(path);
        using var bound = runtime.Acquire();
        var resources = bound.Resources;
        var archive = resources.Archive;
        var clock = new NativeNetworkRecoverySelfTest.ManualTime(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        var channel = ChannelCatalog.Enabled(archive).Single(c => c.ChannelId == 11);
        var template = resources.Templates[0];
        string database=Path.Combine(directory,"native85.db");
        var store = new LocalStore(database,clock);
        var account = store.Login("period-exp",20,0);
        Check(store.Create(account,"PeriodExp"u8.ToArray(),template) == 0, "create role");
        var role = store.Characters(account.Id).Single();
        var added = store.PickupMonsterStackable(account.Id,role.Id,template,archive,
            NativeItemFactory.Standalone.CreateDefault(NativeItemCatalog.For(archive).Get(potion),2,0));
        const int statPotion = 1148;
        var statStock = store.PickupMonsterStackable(account.Id,role.Id,template,archive,
            NativeItemFactory.Standalone.CreateDefault(NativeItemCatalog.For(archive).Get(statPotion),1,0));
        Check(added.Error == 0 && statStock.Error == 0, "grant stock");
        using var log = new StringWriter();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await using var host = new ServerHost(archive,directory,log,clock);
        var run = NativeNetworkRecoverySelfTest.CompletedLorien(archive,clock);
        LoadedCharacter Load() => store.LoadCharacter(account.Id,role.Id,template,archive);
        NativeClearExperienceResult Reward() => NativeSoloClearPlan.ClearExperience(run,Load(),channel,resources,
            store.MonsterRewards,store.ClearRewardEvents,store.CharacterManage(account.Id,resources.CharacterManage),1,0,0);
        var baseline = Reward();
        async Task EnterDungeon(NativeNetworkRecoverySelfTest.Client client)
        {
            await client.Login(account.Login);
            await client.Select();
            await client.Send(15,[]);
            await client.ReadUntil(0,27);
            using var dungeon = new PacketWriter();
            dungeon.U16(checked((ushort)NativeTutorial.DungeonIdFor(role.Job)));
            dungeon.Byte(0); dungeon.Byte(0); dungeon.Byte(0);
            await client.Send(16,dungeon.ToArray());
            await client.ReadUntil(0,29);
            await client.Send(37,new byte[8]);
            await client.ReadUntil(0,30);
        }
        await using (var client = await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,deadline.Token))
        {
            await EnterDungeon(client);
            using var statUse = new PacketWriter();
            statUse.U16(checked((ushort)statStock.DestinationSlot)); statUse.Byte(0);
            statUse.I32(1); statUse.I32(statPotion); statUse.I32(0);
            await client.Send(44,statUse.ToArray());
            Check((await client.ReadUntil(1,44)).Body[0] == 1, "CMD44 stat potion");
            clock.Advance(60000);
            var expired = new PacketReader((await client.ReadUntil(0,174)).Body);
            Check(expired.Byte()==1 && expired.I32()==statPotion && expired.I32()==0,
                "timer 118 sends the zero-duration stat effect at expiry");
            using var use = new PacketWriter();
            use.U16(checked((ushort)added.DestinationSlot)); use.Byte(0); use.I32(1); use.I32(potion); use.I32(0);
            await client.Send(44,use.ToArray());
            Check((await client.ReadUntil(1,44)).Body[0] == 1, "CMD44 first use");
            await client.Send(44,use.ToArray());
            var denied = (await client.ReadUntil(1,44)).Body;
            Check(denied[0] == 0 && denied[1] == 19 && Load().State.Items.Single(i=>i.ItemId==potion).Count == 1,
                "cooldown rejects second use without consumption");
        }
        clock.Advance(4000);
        async Task CheckSelection(int remaining)
        {
            await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,deadline.Token);
            await client.Login(account.Login);
            await client.Select();
            var reader = new PacketReader(client.Seen.Single(p=>p.Class==0 && p.Id==174).Body);
            Check(reader.Byte() == (remaining == 0 ? 0 : 1), "effect count on character selection");
            if (remaining > 0) Check(reader.I32()==potion && reader.I32()==remaining, "effect ID and remaining seconds");
            reader.EndWithCipherTail();
        }
        await CheckSelection(7);
        var active = Reward();
        uint extra = baseline.BaseAfterDeathPenalty / 2;
        Check(extra > 0 && active.Components[5] == extra && active.Total == baseline.Total + extra,
            "Lorien reward applies the fixture's half-base bonus after reconnect");
        clock.Advance(7000);
        Check(Reward().Total == baseline.Total, "effect expires at the boundary during a run");
        await CheckSelection(0);
        Check(Load().State.EffectItems.Length == 0 && Load().State.CoolTimeItems.Any(i => i.ItemId == potion),
            "expiry removes the effect independently of its cooldown");
        Console.WriteLine($"PASS single-player EXP potion {potion}, CMD44 use and retry, NOTI174 reconnect, Lorien +{extra} until PVF expiry");
        using (var db=new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder{DataSource=database}.ToString()))
        {
            db.Open();using var cmd=db.CreateCommand();
            cmd.CommandText="UPDATE character_world_state SET document=$state WHERE character_id=$id";
            var staged=Load().State with { ActiveQuests=[new(0,201,1)] };
            cmd.Parameters.AddWithValue("$state",System.Text.Json.JsonSerializer.Serialize(staged));
            cmd.Parameters.AddWithValue("$id",role.Id);
            Check(cmd.ExecuteNonQuery()==1,"stage the quest-material roll");
        }
        var mob=new TutorialMonster(1,1,0,100,0);
        int QuestRoll(NativePvfResources rules) => NativeQuestMonsterRewards.Apply(Load(),rules,run.Scene,mob,
            new NativeItemFactory(17,2),clock.GetUtcNow().ToUnixTimeSeconds()).Updates.Count;
        Check(QuestRoll(resources)==0,"quest material before potion");
        foreach(int id in new[]{2600018,8078})
        {
            var stock=store.PickupMonsterStackable(account.Id,role.Id,template,archive,
                NativeItemFactory.Standalone.CreateDefault(NativeItemCatalog.For(archive).Get(id),1,0));
            Check(stock.Error==0,"grant quest potion");
            await using(var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,deadline.Token))
            {
                await EnterDungeon(client);
                using var use=new PacketWriter();
                use.U16(checked((ushort)stock.DestinationSlot));use.Byte(0);use.I32(1);use.I32(id);use.I32(0);
                await client.Send(44,use.ToArray());
                var answer=(await client.ReadUntil(1,44)).Body;
                Check(answer[0]==1,$"CMD44 quest potion {id}, reply {Convert.ToHexString(answer)}");
            }
            await using var login=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,deadline.Token);
            await login.Login(account.Login);await login.Select();
            var notice=new PacketReader(login.Seen.Single(p=>p.Class==0 && p.Id==174).Body);
            int duration=NativeStackableUseCatalog.For(archive).Get(id).EffectDurationMilliseconds!.Value/1000;
            Check(notice.Byte()==1 && notice.I32()==id && notice.I32()==duration && Load().State.Items.All(i=>i.ItemId!=id),
                $"quest potion {id} consumed, timer restored");
            Check(QuestRoll(resources)==1,$"quest potion {id} applies changed PVF rate after reconnect");
            var awarded=store.AwardSoloMonsterKill(account.Id,role.Id,resources,run.Scene,mob,false);
            var item=awarded.QuestItems.Single(i=>i.ItemId==3080);
            Check(Load().State.Items.Single(i=>i.ItemId==3080).Count==item.Count,"quest reward persisted");
            if(id==8078)
            {
                replacements.Remove(alchemist);
                string next=Path.Combine(directory,"quest-rate.pvf");
                NativePvfFixture.Write(original,next,replacements);
                File.Move(next,path,true);
                using var changed=runtime.Acquire();
                Check(changed.Resources.Generation>resources.Generation && resources.ExpertJobs.QuestPotionBonus==30000
                    && changed.Resources.ExpertJobs.QuestPotionBonus==10000 && QuestRoll(changed.Resources)==0 && QuestRoll(resources)==1,
                    "active effect uses the new rate for fresh drops and the bound rate for an existing run");
                Console.WriteLine($"PASS quest potion PVF {archive.ContentHash} -> {changed.Resources.Archive.ContentHash}: same roll, rates 100% and 50%");
            }
            clock.Advance(duration*1000L);
            Check(QuestRoll(resources)==0,$"quest potion {id} expires at its PVF boundary");
            // Finish the active session's daily reset before the next fixture drop is inserted.
            await login.Send(439,[]);await login.ReadUntil(1,439);
            Check(Load().State.FatigueDayStartUtc==NativeChannelSchedule.Load(directory).DayStart(clock.GetUtcNow()),
                "advanced potion clock and online character have the same fatigue day");
        }
        Console.WriteLine("PASS both treasure hunter potions: CMD44, relog, quest drops at the revised PVF rate, inventory credit and expiry");
    }

    private static void Check(bool condition, string operation)
    {
        if (!condition) throw new InvalidDataException("Period experience potion: " + operation);
    }
}
