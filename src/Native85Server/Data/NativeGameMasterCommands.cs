namespace Native85Server.Data;

internal sealed record NativeGameMasterCommands(string? StartMode, string? KillRoom)
{
    internal const string Resource = "clientonly/gmcmdmap.co";

    internal static NativeGameMasterCommands Load(NativePvfArchive archive)
    {
        if (archive.ResolveServerScript(Resource) == null) return new(null, null);
        var tokens = archive.Tokens(Resource);
        string? start = null, kill = null;
        for (int i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].Type != 5 || tokens[i].Text != "[command]") continue;
            if (++i >= tokens.Count) throw new InvalidDataException($"GM 命令缺少编号：{Resource}");
            int id = tokens[i].ScanInt(Resource);
            if (id is not (1 or 10)) continue;
            if (i + 4 >= tokens.Count || tokens[i + 1].Type != 7 || tokens[i + 2].Type != 7
                || tokens[i + 3].Type != 7 || tokens[i + 4].Type != 7)
                throw new InvalidDataException($"GM 命令 {id} 的分类、名称、命令或说明缺失。");
            string? literal = tokens[i + 3].Text;
            if (literal == null || !literal.StartsWith("//", StringComparison.Ordinal) || literal.Length <= 2
                || System.Text.Encoding.UTF8.GetByteCount(literal) > 255 || literal.Any(char.IsControl))
                throw new InvalidDataException($"GM 命令 {id} 的文本无效。");
            if (id == 1) start = literal[2..]; else kill = literal[2..];
        }
        if (start != null && start == kill) throw new InvalidDataException("GM 模式与清房命令文本重复。");
        return new(start, kill);
    }
}
