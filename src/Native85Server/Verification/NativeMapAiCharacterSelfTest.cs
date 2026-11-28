using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeMapAiCharacterSelfTest
{
    internal static void Run(NativePvfArchive archive, string directory)
    {
        const int floorOne = 11008, firstMap = 15130, actorId = 20426;
        const string actorFile = "aicharacter/priest/daneasopo/daneasopo.aic";
        void Verify(NativePvfArchive pvf, int expectedLevel)
        {
            var dungeon = NativeDungeonCatalog.For(pvf).Get(floorOne);
            var maze = dungeon.Mazes.Single();
            var scene = NativeDungeonSceneLoader.Load(pvf,0,dungeon,maze,maze.Starts.Single(),maze.Bosses.Single());
            var run = new TutorialRun(scene,1000,startMapForTest:firstMap);
            var actor = run.Current.Monsters.Single(p => p.Value.Id == actorId);
            if (actor.Value.Kind != 8 || actor.Value.Team != 100 || actor.Value.Level != expectedLevel ||
                actor.Value.SpawnOrder != 0 || actor.Value.RandomDropCount != 2 || actor.Value.SpecificDropCount != 0 ||
                run.Current.EnemiesRemaining != 1)
                throw new InvalidDataException("绝望之塔第一层固定 APC 的楼层数据错误。");
            var room = new PacketReader(WorldPackets.TutorialMap(scene,run.Current));
            room.Bytes(14);
            if (room.U16()!=firstMap || room.Byte()!=1 || room.U16()!=0 || room.I32()!=0 ||
                room.U16()!=actor.Key || room.I32()!=actorId || room.Byte()!=expectedLevel || room.Byte()!=8)
                throw new InvalidDataException("固定 APC 的入图记录与地图定义不一致。");
            run.FinishLoading();
            if (!run.TryKill(new(actor.Key,0,0,0,0,0,0,0),out _) || run.Current.EnemiesRemaining != 0)
                throw new InvalidDataException("固定 APC 未计入房间击杀。");
        }
        Verify(archive,70);
        var tokens=archive.Tokens(actorFile);
        int name=NativePvfSections.FindUnique(tokens,actorFile,"[minimum info]")+1;
        int level=name+(tokens[name].Type==9?2:1)+4;
        string path=Path.Combine(directory,"fixed-map-apc.pvf");
        NativePvfFixture.Write(archive,path,new Dictionary<string,byte[]> {
            [actorFile]=NativePvfFixture.ChangeToken(archive,actorFile,tokens[level],77)
        });
        using var changed=new NativePvfArchive(path);
        Verify(changed,77);
        Console.WriteLine("PASS first tower floor APC, assigned team, room packet, kill and PVF level replacement");
    }
}
