using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

namespace Native85Server.Data;

internal sealed class NativeMapAiCharacters
{
    private static readonly ConditionalWeakTable<NativePvfArchive,NativeMapAiCharacters> Catalogs = new();
    private readonly NativePvfArchive _archive;
    private readonly IReadOnlyDictionary<int,string> _index;
    private readonly ConcurrentDictionary<int,byte> _levels = new();
    private NativeMapAiCharacters(NativePvfArchive archive)
    {
        _archive = archive;
        _index = NativeCharacterInitialData.Index(archive,"aicharacter/aicharacter.lst");
    }
    internal static NativeMapAiCharacters For(NativePvfArchive archive) =>
        Catalogs.GetValue(archive, value => new(value));
    internal byte Level(int id) => _levels.GetOrAdd(id, ReadLevel);
    internal bool Contains(int id)=>_index.ContainsKey(id);
    private byte ReadLevel(int id)
    {
        if (!_index.TryGetValue(id,out var script)) throw new InvalidDataException($"地图 APC 缺少索引 {id}。");
        string file = "aicharacter/" + script;
        var tokens = _archive.Tokens(file);
        int at = NativePvfSections.FindUnique(tokens,file,"[minimum info]") + 1;
        // The native string scanner accepts a literal name or an n_string.lst reference.
        if (at < tokens.Count && tokens[at].Type == 9 && at+1 < tokens.Count && tokens[at+1].Type == 10) at += 2;
        else if (at < tokens.Count && tokens[at].Type is 6 or 7 or 8) at++;
        else throw new InvalidDataException($"APC 名称记录无效：{file}");
        if (at+4 >= tokens.Count) throw new InvalidDataException($"APC 等级记录截断：{file}");
        for (int i = 0; i < 4; i++) _ = tokens[at++].ScanInt(file);
        return checked((byte)tokens[at].ScanInt(file));
    }
    internal List<TutorialMonster> Read(IReadOnlyList<ScriptToken> tokens, int start, string map, out int end)
    {
        var actors = new List<TutorialMonster>();
        int at = start;
        int Number() => at < tokens.Count ? tokens[at++].ScanInt(map) : throw new InvalidDataException(map);
        string Word() => at < tokens.Count && tokens[at++].Text is { } text ? text : throw new InvalidDataException(map);
        while (at < tokens.Count && tokens[at].Type is 2 or 3 or 4)
        {
            int id = Number();
            for (int i = 0; i < 3; i++) _ = Number();
            byte team = Word() switch { "[character]" => 0, "[monster]" => 100, "[neutral]" => 200, _ => throw new InvalidDataException(map) };
            string rank = at < tokens.Count && tokens[at].Type == 7 ? Word() : "[normal]";
            if (rank == "[NPC]") { _ = Number(); rank = Word(); }
            byte kind = rank switch { "[normal]" => 5, "[champion]" => 6, "[super champion]" => 7,
                "[boss]" => 8, _ => throw new InvalidDataException(map) };
            if (kind is 6 or 7)
            {
                int features = Number();
                for (int i=0; i<features; i++) _ = Word();
            }
            byte random = checked((byte)Number()), specific = checked((byte)Number());
            if(!Contains(id))
            {
                // CBattle_Field::add_monster_APC_AI skips unknown rows before assigning a sequence.
                Console.Error.WriteLine($"APC_MAP unknown id={id} map={map} rowEnd={at}");
                continue;
            }
            actors.Add(new(id,Level(id),kind,team,actors.Count,specific,random));
        }
        if (at >= tokens.Count || tokens[at].Text != "[/ai character]") throw new InvalidDataException($"地图 APC 段未闭合：{map}");
        end = at;
        return actors;
    }
}
