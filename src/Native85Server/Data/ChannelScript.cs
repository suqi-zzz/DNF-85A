using System.Globalization;
using System.Text;

namespace Native85Server.Data;

internal static class ChannelScript
{
    internal static byte[] Export(NativePvfArchive archive, int? serverGroup = null)
    {
        var tokens = archive.Tokens("etc/channel_info.etc");
        var text = new StringBuilder();
        int at = 0;
        while (at < tokens.Count)
        {
            var token = tokens[at++];
            if (token.Type != 5) throw new InvalidDataException("频道脚本缺少段落标签。");
            if (token.Text == "[server]" && at >= tokens.Count)
                throw new InvalidDataException("频道脚本缺少大区编号。");
            int group = token.Text == "[server]" ? tokens[at++].ScanInt("etc/channel_info.etc [server]") : 0;
            if (token.Text == "[server]" && serverGroup.HasValue && group != serverGroup.Value)
            {
                while (at < tokens.Count && tokens[at].Type != 5) at++;
                if (at < tokens.Count && tokens[at].Text == "[/server]") at++;
                continue;
            }
            text.AppendLine().AppendLine(token.Text);
            if (token.Text == "[server]")
            {
                text.AppendLine(group.ToString(CultureInfo.InvariantCulture));
                while (at < tokens.Count && tokens[at].Type != 5)
                {
                    var channel = ChannelCatalog.ReadRow(tokens, ref at, group, out int? table);
                    AppendRow(text, channel, table);
                }
            }
            else
            {
                while (at < tokens.Count && tokens[at].Type != 5)
                {
                    token = tokens[at++];
                    if (token.Type == 9)
                    {
                        if (at >= tokens.Count || tokens[at].Type != 10) throw new InvalidDataException("本地化引用被截断。");
                        text.Append('`').Append('<').Append(token.Integer).Append("::")
                            .Append(tokens[at++].Text).AppendLine(">`");
                    }
                    else if (token.Type == 7) text.Append('`').Append(token.Text).AppendLine("`");
                    else text.AppendLine(token.Integer.ToString(CultureInfo.InvariantCulture));
                }
            }
        }
        // Literal names use the Taiwan client's narrow-string code page (0x1432B80).
        return Encoding.GetEncoding(950).GetBytes(text.ToString().Replace("\r\n", "\n"));
    }

    internal static void AppendRow(StringBuilder text, ChannelDefinition channel, int? table)
    {
        text.Append(channel.ChannelId).Append("\t`");
        if (table.HasValue) text.Append('<').Append(table.Value).Append("::");
        text.Append(channel.NameKey);
        if (table.HasValue) text.Append('>');
        text.Append("`\t").Append(channel.Environment).Append("\t`")
            .Append(channel.DungeonGroup).Append("`\t").Append(channel.ExperienceBonus);
        foreach (float modifier in channel.Modifiers)
            text.Append('\t').Append(modifier.ToString("0.0######", CultureInfo.InvariantCulture));
        // This client's text importer consumes an additional
        // description string after ten floats (0x4647A7).
        text.Append("\t``\n");
    }
}
