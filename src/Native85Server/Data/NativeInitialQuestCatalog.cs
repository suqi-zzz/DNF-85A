using System.Runtime.CompilerServices;

namespace Native85Server.Data;

/// <summary>
/// The class's first-run quest, derived from the native quest scripts instead
/// of a hardcoded ID table.
///
/// The PVF expresses "first quest of this class" only through quest fields, so
/// the selection is a filter, never an ID list:
///   * grade <c>[common unique]</c>,
///   * level band 1..99, the native introduction band,
///   * <c>[type] = [meet npc]</c> so the quest is handed out face to face,
///   * no <c>[pre required quest]</c>, because nothing precedes the first quest,
///   * normal NPC exposure (<c>[exposed by npc]</c> not zero) and quest type 3,
///   * no <c>[job change quest]</c> / <c>[creature kind]</c> /
///     <c>[creature level]</c>, which mark growth and awakening chains,
///   * a class target (or the <c>[all]</c> wildcard) that covers the job.
/// Event, mobile, PVP, title and urgent trees are excluded by resource
/// directory because they are timed content, not character introduction.
///
/// The filter is applied per job and a job that does not resolve to exactly
/// one quest fails the load. Guessing an ID here would silently hand a class
/// the wrong opening quest, so ambiguity is an error rather than a fallback.
/// </summary>
internal sealed class NativeInitialQuestCatalog
{
    private static readonly ConditionalWeakTable<NativeQuestCatalog, NativeInitialQuestCatalog> Catalogs = new();

    private static readonly string[] ExcludedResourcePrefixes =
        ["Event/", "Mobile/", "PVP/", "Title/", "urgent/", "Expertjob/", "Epicjob/"];

    private readonly IReadOnlyDictionary<int, int> _byJob;
    private NativeInitialQuestCatalog(IReadOnlyDictionary<int, int> byJob) => _byJob = byJob;

    internal static NativeInitialQuestCatalog For(NativeQuestCatalog quests) =>
        Catalogs.GetValue(quests, Build);

    internal int? ForJob(int job) => _byJob.TryGetValue(job, out int id) ? id : null;

    private static NativeInitialQuestCatalog Build(NativeQuestCatalog quests)
    {
        var candidates = new Dictionary<int, List<int>>();
        for (int job = 0; job < NativeJobIds.Count; job++) candidates[job] = [];

        foreach (var quest in quests.Quests.Values)
        {
            if (!IsCandidate(quest)) continue;
            foreach (var target in quest.Targets)
            {
                if (target.GrowType != -1 || target.Awakening != -1) continue;
                if (target.Job == NativeJobIds.AllTag)
                    // The [all] wildcard covers every playable class; the
                    // uniqueness check below rejects it if it collides.
                    for (int job = 0; job < NativeJobIds.Count; job++) candidates[job].Add(quest.Id);
                else if (target.Job >= 0 && target.Job < NativeJobIds.Count)
                    candidates[target.Job].Add(quest.Id);
            }
        }

        var byJob = new Dictionary<int, int>();
        foreach (var (job, ids) in candidates)
        {
            var distinct = ids.Distinct().Order().ToArray();
            if (distinct.Length == 0)
                throw new InvalidDataException($"原生 PVF 没有职业 {NativeJobIds.TagFor(job)} 的首个任务。");
            if (distinct.Length > 1)
                throw new InvalidDataException(
                    $"原生 PVF 职业 {NativeJobIds.TagFor(job)} 的首个任务不唯一：{string.Join(',', distinct)}。");
            byJob[job] = distinct[0];
        }
        return new(byJob);
    }

    private static bool IsCandidate(NativeQuestDefinition quest)
    {
        if (quest.Grade != 5 || quest.Event) return false;                      // permanent [common unique]
        if (quest.MinimumLevel != 1 || quest.MaximumLevel != 99) return false;
        if (quest.TriggerType != "[meet npc]") return false;
        if (quest.QuestType != 3 || !quest.Exposed) return false;
        if (quest.PvpRank > 0 || quest.RequiresExternalEligibility || quest.RequiresExpertJob) return false;
        if (quest.Prerequisites.Length != 0) return false;
        if (quest.Targets.Length == 0) return false;
        if (quest.IsClassAdvance) return false;
        return !ExcludedResourcePrefixes.Any(prefix =>
            quest.Resource.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
    }
}
