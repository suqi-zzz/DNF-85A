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
            if (token.Text == "[server]" && (at >= tokens.Count || tokens[at].Type != 2))
                throw new InvalidDataException("频道脚本缺少大区编号。");
            if (token.Text == "[server]" && serverGroup.HasValue && tokens[at].Integer != serverGroup.Value)
            {
                at++;
                while (at < tokens.Count && tokens[at].Type != 5) at++;
                if (at < tokens.Count && tokens[at].Text == "[/server]") at++;
                continue;
            }
            text.AppendLine().AppendLine(token.Text);
            if (token.Text == "[server]")
            {
                text.AppendLine(tokens[at++].Integer.ToString(CultureInfo.InvariantCulture));
                while (at < tokens.Count && tokens[at].Type != 5)
                {
                    if (tokens.Count - at < 16) throw new InvalidDataException("频道行被截断。");
                    text.Append(tokens[at].Integer).Append('\t')
                        .Append('`').Append('<').Append(tokens[at + 1].Integer).Append("::")
                        .Append(tokens[at + 2].Text).Append(">`\t")
                        .Append(tokens[at + 3].Integer).Append("\t`")
                        .Append(tokens[at + 4].Text).Append("`\t").Append(tokens[at + 5].Integer);
                    for (int i = 6; i < 16; i++)
                        text.Append('\t').Append(tokens[at + i].Float.ToString("0.0######", CultureInfo.InvariantCulture));
                    // This client's text importer consumes an additional
                    // description string after ten floats (0x4647A7).
                    text.AppendLine("\t``");
                    at += 16;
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
        return Encoding.UTF8.GetBytes(text.ToString().Replace("\r\n", "\n"));
    }
}
