using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Native85Server.Data;

internal sealed record NativeGlobalTutorialDefinition(byte Job, int DungeonId, string Resource);

/// <summary>
/// Archive-owned GlobalTutorial admission metadata. Temporary avatar, item and
/// skill overlays belong to separate owners and are never persisted here.
/// </summary>
internal sealed class NativeGlobalTutorialCatalog
{
    private const string Directory = "etc/globaltutorialinfo/";
    private const string ListPath = Directory + "characterlist.lst";
    private static readonly ConditionalWeakTable<NativePvfArchive, NativeGlobalTutorialCatalog> Catalogs = new();
    private static readonly HashSet<string> DataTags = new(StringComparer.Ordinal)
    {
        "[dialog]", "[avatar]", "[equipment]", "[skill]", "[passive skill]", "[tutorial notice]", "[item]"
    };
    private readonly NativePvfArchive _archive;
    internal IReadOnlyDictionary<byte, NativeGlobalTutorialDefinition> Definitions { get; }

    internal static NativeGlobalTutorialCatalog For(NativePvfArchive archive)
        => Catalogs.GetValue(archive, value => new(value));

    private NativeGlobalTutorialCatalog(NativePvfArchive archive)
    {
        _archive = archive;
        var definitions = new Dictionary<byte, NativeGlobalTutorialDefinition>();
        var list = archive.Tokens(ListPath);
        var resources = new List<string>();
        // GlobalScriptTutorial::loadScript gathers only STRING entries in
        // [list], then visits those resources in their declared order.
        for (int at = 0; at < list.Count; at++)
        {
            if (list[at].Type != 5 || list[at].Text != "[list]") continue;
            while (at + 1 < list.Count && list[at + 1].Type == 7)
            {
                string relative = list[++at].Text?.Replace('\\', '/')
                    ?? throw new InvalidDataException("GlobalTutorial list entry has no resource name.");
                if (relative.Length == 0 || relative.StartsWith('/') || relative.Split('/').Any(part => part is "." or ".."))
                    throw new InvalidDataException("GlobalTutorial list entry is not a native relative resource.");
                resources.Add(Directory + relative);
            }
        }
        foreach (string resource in resources)
        {
            var tokens = archive.Tokens(resource);
            byte? job = null;
            for (int at = 0; at < tokens.Count; at++)
            {
                if (tokens[at].Type != 5) continue;
                string tag = tokens[at].Text!;
                if (tag == "[dungeonindex]")
                {
                    // LoadDungeonIndex accepts ScanInt values until the
                    // section ends; the final value replaces earlier ones.
                    while (at + 1 < tokens.Count && tokens[at + 1].Type is 2 or 4)
                    {
                        var value = tokens[++at];
                        int dungeonId = value.Type == 2 ? value.Integer : unchecked((int)value.Float);
                        if (job == null) continue;
                        if (dungeonId == 0) { definitions.Remove(job.Value); continue; }
                        if (dungeonId < 0 || !NativeDungeonCatalog.For(archive).Index.ContainsKey(dungeonId))
                            throw new InvalidDataException($"GlobalTutorial {resource} references missing native dungeon {dungeonId}.");
                        definitions[job.Value] = new(job.Value, dungeonId, resource);
                    }
                    continue;
                }
                if (DataTags.Contains(tag))
                {
                    // These closed blocks contain client tutorial overlays.
                    // Skipping them retains the current job, just as each
                    // native Load* routine consumes its own closing tag.
                    string end = "[/" + tag[1..];
                    while (at + 1 < tokens.Count && !(tokens[at + 1].Type == 5 && tokens[at + 1].Text == end)) at++;
                    if (at + 1 >= tokens.Count)
                        throw new InvalidDataException($"GlobalTutorial {resource} has an unclosed {tag} section.");
                    at++;
                    continue;
                }
                if (tag == "[/dungeonindex]") continue;
                job = null;
                for (byte candidate = 0; candidate < NativeJobIds.Count; candidate++)
                    if (tag == NativeJobIds.TagFor(candidate)) { job = candidate; break; }
            }
        }
        Definitions = new System.Collections.ObjectModel.ReadOnlyDictionary<byte, NativeGlobalTutorialDefinition>(definitions);
    }

    internal bool TryGet(byte job, [NotNullWhen(true)] out NativeGlobalTutorialDefinition? definition)
        => Definitions.TryGetValue(job, out definition);

    internal bool IsDungeon(int dungeonId) => Definitions.Values.Any(value => value.DungeonId == dungeonId);

    internal TutorialScene LoadScene(byte job, NativeMapCatalog? maps = null)
    {
        if (!TryGet(job, out var tutorial))
            throw new InvalidDataException($"Native PVF does not configure a GlobalTutorial for job {job}.");
        var dungeon = NativeDungeonCatalog.For(_archive).Get(tutorial.DungeonId);
        var mazes = dungeon.Mazes.Where(maze => maze.QuestType == -1).ToArray();
        if (mazes.Length == 0)
            throw new InvalidDataException($"GlobalTutorial {tutorial.DungeonId} has no native ordinary maze.");
        var maze = mazes[Random.Shared.Next(mazes.Length)];
        maze.RequireCoordinateLayout();
        return NativeDungeonSceneLoader.Load(_archive, job, dungeon, maze,
            maze.Starts[Random.Shared.Next(maze.Starts.Count)], maze.Bosses[Random.Shared.Next(maze.Bosses.Count)], maps);
    }
}
