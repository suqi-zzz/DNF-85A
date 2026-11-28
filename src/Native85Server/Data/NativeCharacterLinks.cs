using Native85Server.Protocol;

namespace Native85Server.Data;

internal readonly record struct CharacterLinkRequest(byte First, byte Second, byte FirstGrowth, byte SecondGrowth)
{
    internal static CharacterLinkRequest Read(byte[] body, bool connect)
    {
        var r = new PacketReader(body);
        byte first = r.Byte(), second = r.Byte();
        var result = new CharacterLinkRequest(first, second, connect ? r.Byte() : (byte)0, connect ? r.Byte() : (byte)0);
        r.EndWithCipherTail();
        return result;
    }
}

internal sealed class NativeCharacterLinkRules
{
    private readonly (int Min, int Max) _first, _second;
    internal NativeCharacterLinkRules(NativePvfArchive archive)
    {
        const string path = "etc/characlinksystem.etc";
        var tokens = archive.Tokens(path);
        (int, int) Range(string tag)
        {
            int start = NativePvfSections.FindUnique(tokens, path, tag) + 1;
            if (start + 7 >= tokens.Count || tokens[start + 7].Text != "[/" + tag[1..])
                throw new InvalidDataException($"角色连接等级记录不完整：{tag}");
            int min = tokens[start].ScanInt(path), max = tokens[start + 3].ScanInt(path);
            if (min < 0 || max < min) throw new InvalidDataException($"角色连接等级区间错误：{tag}");
            return (min, max);
        }
        _first = Range("[1st link character info]");
        _second = Range("[2nd link character info]");
    }
    internal bool Allows(int first, int second) =>
        first >= _first.Min && first <= _first.Max && second >= _second.Min && second <= _second.Max;
}

internal sealed partial class LocalStore
{
    internal bool SetCharacterLink(int account, IReadOnlyList<LocalCharacter> displayed, CharacterLinkRequest request,
        bool connect, NativeCharacterLinkRules rules)
    {
        lock (_gate)
        {
            using var db = Open();
            using var tx = db.BeginTransaction(deferred: false);
            var current = Characters(db, tx, account);
            int firstSlot = request.First, secondSlot = request.Second;
            if (!current.Select(c => c.Id).SequenceEqual(displayed.Select(c => c.Id)) || firstSlot == secondSlot ||
                firstSlot >= current.Count || secondSlot >= current.Count) return false;
            var first = current[firstSlot];
            var second = current[secondSlot];
            if (connect && (!rules.Allows(first.Level, second.Level) || first.GrowType != request.FirstGrowth ||
                second.GrowType != request.SecondGrowth)) return false;
            if (first.LinkedCharacter == second.Id && second.LinkedCharacter == first.Id)
            {
                if (connect) return true;
            }
            else if (!connect || first.LinkedCharacter != 0 || second.LinkedCharacter != 0) return false;
            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            cmd.Parameters.AddWithValue("$a", first.Id);
            cmd.Parameters.AddWithValue("$b", second.Id);
            cmd.CommandText = connect
                ? "INSERT INTO character_links(character_id,partner) VALUES($a,$b),($b,$a)"
                : "DELETE FROM character_links WHERE (character_id=$a AND partner=$b) OR (character_id=$b AND partner=$a)";
            if (cmd.ExecuteNonQuery() != 2) return false;
            tx.Commit();
            return true;
        }
    }
}
