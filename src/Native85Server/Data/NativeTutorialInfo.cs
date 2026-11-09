namespace Native85Server.Data;

internal sealed record NativeTutorialSay(int Trigger, uint StringType, string TextKey);

/// <summary>
/// Character tutorial dialogue metadata owned by the native PVF.  The dungeon
/// scripts contain the room graph and actors; the first-run dialogue table is
/// a separate etc/tutorialinfo.etc script.  Keep the two inputs separate so a
/// quest [dialog] record is never fabricated as a tutorial event.
/// </summary>
internal sealed class NativeTutorialInfo
{
    private readonly IReadOnlyList<NativeTutorialSay> _says;
    private NativeTutorialInfo(byte job, IReadOnlyList<NativeTutorialSay> says)
    {
        Job = job;
        _says = says;
    }

    internal byte Job { get; }
    internal IReadOnlyList<NativeTutorialSay> Says => _says;

    internal static NativeTutorialInfo Load(NativePvfArchive archive, byte job)
    {
        // Native [at swordman] is the female-slayer first-run branch.  It is
        // deliberately selected by the PVF section name, not by quest ID.
        if (job != 11)
            throw new InvalidDataException("Native first-run tutorial dialogue is not defined for this job.");

        var tokens = archive.Tokens("etc/tutorialinfo.etc");
        const string section = "[at swordman]";
        int sectionAt = tokens
            .Select((token, index) => (token, index))
            .Where(item => item.token.Type == 5 && item.token.Text == section)
            .Select(item => item.index)
            .SingleOrDefault(-1);
        if (sectionAt < 0)
            throw new InvalidDataException("原生 PVF 缺少女剑教程 [at swordman] 对话段。");

        var says = new List<NativeTutorialSay>();
        for (int i = sectionAt + 1; i < tokens.Count &&
             !(tokens[i].Type == 5 && tokens[i].Text != "[say]");)
        {
            if (tokens[i].Type != 5 || tokens[i].Text != "[say]")
            {
                i++;
                continue;
            }

            if (i + 3 >= tokens.Count || tokens[i + 1].Type != 2
                || tokens[i + 2].Type != 9 || tokens[i + 3].Type != 10
                || tokens[i + 3].Text is null)
                throw new InvalidDataException("原生女剑教程 [say] 记录截断。");

            says.Add(new NativeTutorialSay(
                tokens[i + 1].Integer,
                tokens[i + 2].Raw,
                tokens[i + 3].Text!));
            i += 4;
        }

        if (says.Count == 0)
            throw new InvalidDataException("原生女剑教程 [at swordman] 没有对话记录。");
        return new NativeTutorialInfo(job, says);
    }
}
