namespace Native85Server.Data;

internal sealed record NativeTutorialSay(int Trigger, uint StringType, string TextKey);

/// <summary>
/// Character tutorial dialogue metadata owned by the native PVF.  The dungeon
/// scripts contain the room graph and actors; the first-run dialogue table is
/// a separate etc/tutorialinfo.etc script.  Keep the two inputs separate so a
/// quest [dialog] record is never fabricated as a tutorial event.
///
/// The table holds one section per playable class. Three of the sections are
/// spelled differently from the quest scripts: the tutorial table writes
/// <c>[atgunner]</c>/<c>[atfighter]</c>/<c>[atmage]</c> without the space that
/// <c>n_quest</c> uses for <c>[at gunner]</c>/<c>[at fighter]</c>/<c>[at mage]</c>.
/// The names below are the tutorial table's own spellings, keyed by the same
/// job IDs as <see cref="NativeJobIds"/>.
/// </summary>
internal sealed class NativeTutorialInfo
{
    // Indexed by NativeJobIds value; these are etc/tutorialinfo.etc section
    // names, not quest [target character] tags.
    private static readonly string[] SectionNames =
    [
        "[swordman]", "[fighter]", "[gunner]", "[mage]", "[priest]",
        "[atgunner]", "[thief]", "[atfighter]", "[atmage]",
        "[demonic swordman]", "[creator mage]", "[at swordman]"
    ];

    private readonly IReadOnlyList<NativeTutorialSay> _says;
    private NativeTutorialInfo(byte job, IReadOnlyList<NativeTutorialSay> says)
    {
        Job = job;
        _says = says;
    }

    internal byte Job { get; }
    internal IReadOnlyList<NativeTutorialSay> Says => _says;

    internal static string SectionNameFor(byte job) => job < SectionNames.Length
        ? SectionNames[job]
        : throw new InvalidDataException($"原生教程对话表没有职业 {job} 的段落。");

    internal static NativeTutorialInfo Load(NativePvfArchive archive, byte job)
    {
        if (job >= SectionNames.Length)
            throw new InvalidDataException($"原生教程对话表没有职业 {job} 的段落。");
        string section = SectionNames[job];

        var tokens = archive.Tokens("etc/tutorialinfo.etc");
        int sectionAt = tokens
            .Select((token, index) => (token, index))
            .Where(item => item.token.Type == 5 && item.token.Text == section)
            .Select(item => item.index)
            .SingleOrDefault(-1);
        if (sectionAt < 0)
            throw new InvalidDataException($"原生 PVF 缺少教程对话段 {section}。");

        var says = new List<NativeTutorialSay>();
        for (int i = sectionAt + 1; i < tokens.Count;)
        {
            // A different tag ends this class's dialogue block. [say] entries
            // are the only rows collected; anything else here is section
            // metadata the native reader ignores.
            if (tokens[i].Type == 5 && tokens[i].Text != "[say]") break;
            if (tokens[i].Type != 5 || tokens[i].Text != "[say]")
            {
                i++;
                continue;
            }

            if (i + 3 >= tokens.Count || tokens[i + 1].Type != 2
                || tokens[i + 2].Type != 9 || tokens[i + 3].Type != 10
                || tokens[i + 3].Text is null)
                throw new InvalidDataException($"原生教程 {section} 的 [say] 记录截断。");

            says.Add(new NativeTutorialSay(
                tokens[i + 1].Integer,
                tokens[i + 2].Raw,
                tokens[i + 3].Text!));
            i += 4;
        }

        if (says.Count == 0)
            throw new InvalidDataException($"原生教程 {section} 没有对话记录。");
        return new NativeTutorialInfo(job, says);
    }
}
