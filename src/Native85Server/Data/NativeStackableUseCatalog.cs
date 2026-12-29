using System.Runtime.CompilerServices;

namespace Native85Server.Data;

internal enum NativeStackableRecoveryMode : byte
{
    Additive = 0,
    Percent = 1
}

internal enum NativeStackableRecoveryTarget : byte
{
    Self = 0,
    Other = 1
}

internal sealed record NativeStackableRecovery(
    NativeStackableRecoveryMode Mode,
    int Value,
    int Duration,
    NativeStackableRecoveryTarget Target);

internal enum LevelTicketQuests { None, CurrentEpicAndCommon, EpicThroughTarget }
internal sealed record NativeLevelTicket(int Maximum,int Range,int Mode,int ServerType,bool Action)
{
    internal LevelTicketQuests Quests { get; init; }
}

internal sealed record NativeStackableUseDefinition(
    int ItemId,
    string Resource,
    NativeStackableRecovery? HpRecovery,
    NativeStackableRecovery? MpRecovery,
    int CoolTimeMilliseconds,
    bool CoolTimeEnabled,
    bool EffectItemEnabled,
    int[] UsablePlaces,
    int[] TeleportVillages)
{
    internal bool AllowsGeneralServer { get; init; } = true;
    internal int? EffectDurationMilliseconds { get; init; }
    internal float ExperienceBonusRate { get; init; }
    internal bool EffectTimerEnabled { get; init; }
    internal bool HasStatChange { get; init; }
    internal bool IsApcPotion { get; init; }
    internal int DPoints { get; init; }
    internal int FatigueRecovery {get;init;}
    internal NativeLevelTicket? LevelTicket {get;init;}
    internal bool UsesActionPacket {get;init;}
}

/// <summary>Reads ordinary stackable recovery effects from the current native PVF generation.</summary>
internal sealed class NativeStackableUseCatalog
{
    private static readonly ConditionalWeakTable<NativePvfArchive, NativeStackableUseCatalog> Catalogs = new();
    internal const int TeleportPotionId = 2600014; // Dispatcher_Teleport::check_error
    private readonly NativePvfArchive _archive;
    private readonly IReadOnlyDictionary<int, string> _resources;
    private readonly Dictionary<int, NativeStackableUseDefinition> _definitions = [];
    private readonly object _gate = new();

    private NativeStackableUseCatalog(NativePvfArchive archive)
    {
        _archive = archive;
        _resources = NativeCharacterInitialData.Index(archive, "stackable/stackable.lst");
    }

    internal static NativeStackableUseCatalog For(NativePvfArchive archive) =>
        Catalogs.GetValue(archive, value => new(value));

    internal NativeStackableUseDefinition Get(int itemId)
    {
        lock (_gate)
        {
            if (_definitions.TryGetValue(itemId, out var cached)) return cached;
            if (!_resources.TryGetValue(itemId, out string? relative))
                throw new InvalidDataException($"物品 {itemId} 不属于原生 stackable.lst。");

            string resource = "stackable/" + relative.Replace('\\', '/');
            var tokens = _archive.Tokens(resource);
            var definition = Parse(tokens, itemId, resource);
            if(definition.LevelTicket is {Action:true} ticket)
            {
                string Text(string tag)
                {
                    int at=NativePvfSections.FindUnique(tokens,resource,tag)+1;
                    return System.Text.Encoding.GetEncoding(950).GetString(NativeScriptStrings.ReadText(_archive,tokens,ref at,resource).Span);
                }
                // Some enhanced vouchers share the localized name but only have an explain_<id> placeholder.
                string explanation=Text("[explain]");
                var quests=ticket.Mode==1 && explanation.Contains("史詩任務") && explanation.Contains("自動完成")
                    ? LevelTicketQuests.EpicThroughTarget
                    : ticket.Mode!=1 && ticket.Range==1 && Text("[name]")=="強化的1級升級券"
                        ? LevelTicketQuests.CurrentEpicAndCommon : LevelTicketQuests.None;
                definition=definition with {LevelTicket=ticket with {Quests=quests}};
            }
            // These event consumables encode their denomination only in the localized name.
            if (itemId is 690000428 or 690000461 or 690000462 or 690000658)
            {
                int at=NativePvfSections.FindUnique(tokens,resource,"[name]")+1;
                string name=System.Text.Encoding.GetEncoding(950).GetString(NativeScriptStrings.ReadText(_archive,tokens,ref at,resource).Span).TrimEnd('\0');
                if (!name.EndsWith("D點",StringComparison.Ordinal) ||
                    !int.TryParse(name.AsSpan(0,name.Length-2),System.Globalization.NumberStyles.None,
                        System.Globalization.CultureInfo.InvariantCulture,out int amount) || amount<=0)
                    throw new InvalidDataException($"D 点道具 {itemId} 未提供有效面额，资源 {resource}");
                definition=definition with {DPoints=amount};
            }
            _definitions.Add(itemId, definition);
            return definition;
        }
    }

    internal int ValidateAllDefinitions()
    {
        foreach (int itemId in _resources.Keys) _ = Get(itemId);
        return _definitions.Count;
    }

    internal float PeriodExperienceRate(WorldState state, long now)
    {
        // SetExpAffectItemEffect replaces the current multiplier. Do not add the rates together.
        foreach (var effect in state.EffectItems.Reverse())
        {
            if (effect.ExpireUtcSecond <= now || !_resources.ContainsKey(effect.ItemId)) continue;
            var definition = Get(effect.ItemId);
            if (definition.EffectItemEnabled && definition.ExperienceBonusRate > 0)
                return definition.ExperienceBonusRate;
        }
        return 0;
    }

    internal static NativeStackableUseDefinition Parse(IReadOnlyList<ScriptToken> tokens, int itemId, string resource)
    {
        NativeStackableRecovery? hp = null, mp = null;
        int cooldown = 0;
        bool maintainCooldown = false, maintainEffect = false;
        int? duration = null;
        float experienceRate = 0;
        bool effectTimer = false;
        bool hasStatChange = false;
        bool apcPotion = false;
        bool allowsGeneralServer = true;
        int fatigue=0;
        bool actionPacket=false;
        bool ticketAction=false;
        int? maximum=null,range=null,serverType=null;
        int mode=-1; // Omitted [levelup mode] adds levels. Mode 1 sets the destination.
        var places = new List<int>();
        int[] villages = [];
        for (int at = 0; at < tokens.Count;)
        {
            var header = tokens[at++];
            if (header.Type != 5) continue;
            int first = at;
            while (at < tokens.Count && tokens[at].Type != 5) at++;
            void Expect(int count)
            {
                if (at - first != count) throw new InvalidDataException($"物品 {itemId} 的字段数量无效：{resource} {header.Text}");
            }
            string Text(int index) => tokens[index] is { Type: 7, Text: string text } ? text
                : throw new InvalidDataException($"物品 {itemId} 的字符串无效：{resource} {header.Text}");
            int Number(int index) => tokens[index].ScanInt(resource);
            switch (header.Text)
            {
                case "[maximum level]":
                    Expect(1);maximum=Number(first);break;
                case "[levelup range]":
                    Expect(1);range=Number(first);break;
                case "[levelup mode]":
                    Expect(1);mode=Number(first);break;
                case "[usable game server type]":
                    Expect(1);serverType=Number(first);break;
                case "[action type]" when first<at && tokens[first].Text=="[level up ticket]":
                    Expect(1);ticketAction=true;break;
                case "[use action packet]":
                    Expect(1);actionPacket=Number(first)!=0;
                    break;
                case "[action type]" when first<at && tokens[first].Text=="[add fatigue]":
                    Expect(2);fatigue=Number(first+1);
                    if(fatigue is <=0 or >ushort.MaxValue) throw new InvalidDataException($"{resource} 无效疲劳恢复量 {fatigue}");
                    break;
                case "[cool time]":
                    Expect(1);
                    cooldown = Number(first);
                    break;
                case "[sub type]":
                    Expect(1);
                    apcPotion = Number(first)==2;
                    break;
                case "[cooltime maintenance]":
                case "[effect maintenance]":
                    bool isCooldown = header.Text == "[cooltime maintenance]";
                    Expect(isCooldown ? 3 : 4);
                    for (int i = first; i < at; i++) _ = Number(i);
                    bool enabled = Number(first + 2) != 0;
                    if (isCooldown) maintainCooldown = enabled;
                    else
                    {
                        maintainEffect = enabled;
                        effectTimer = Number(first + 3) != 0;
                    }
                    break;
                case "[stat change duration]":
                    Expect(2);
                    duration = Number(first);
                    _ = Text(first + 1);
                    break;
                case "[stat change]":
                    hasStatChange |= at > first;
                    break;
                case "[exp bonus rate]":
                    Expect(1);
                    experienceRate = tokens[first].ScanFloat(resource);
                    break;
                case "[action usable place]":
                    for (int i = first; i < at; i++)
                        places.Add(Text(i) switch
                        {
                            "[dungeon]" => 2, "[pvp]" => 3, "[seria room]" => 4, "[dont use assult]" => 5,
                            _ => 1 // getStackableActionUsablePlace defaults to village.
                        });
                    break;
                case "[action usable server type]":
                    allowsGeneralServer = at == first;
                    for (int i = first; i < at; i++)
                        allowsGeneralServer |= Text(i) is not ("[event server]" or "[starter server]");
                    break;
                case "[int data]" when itemId == TeleportPotionId:
                    villages = new int[at - first];
                    for (int i = first; i < at; i++) villages[i - first] = Number(i);
                    break;
                case "[hp recovery]":
                case "[mp recovery]":
                    Expect(4);
                    var recovery = new NativeStackableRecovery(
                        Text(first) == "+" ? NativeStackableRecoveryMode.Additive : NativeStackableRecoveryMode.Percent,
                        Number(first + 1), Number(first + 2),
                        Text(first + 3) == "myself" ? NativeStackableRecoveryTarget.Self : NativeStackableRecoveryTarget.Other);
                    if (header.Text == "[hp recovery]") hp = recovery; else mp = recovery;
                    break;
            }
        }
        NativeLevelTicket? ticket=null;
        // 0x91B6A0 routes legacy one-level vouchers through status items. They have no action tag.
        if(ticketAction || itemId is 8049 or 8267 or 8268 or 8270 or 8271 or 2675388 or 10000915 or
            690000097 or 690000432 or 690001053 or 690001071 or 690001540)
        {
            if(maximum is null or <=0 || ticketAction && (range is null or <=0 || serverType==null || mode is not (-1 or 1)))
                throw new InvalidDataException($"{resource} 升级券设置无效 max={maximum} range={range} server={serverType} mode={mode}");
            ticket=ticketAction ? new(maximum.Value,range!.Value,mode,serverType!.Value,true) : new(maximum.Value,1,-1,-1,false);
        }
        return new(itemId, resource, hp, mp, cooldown, maintainCooldown, maintainEffect, places.ToArray(), villages)
            { AllowsGeneralServer = allowsGeneralServer, EffectDurationMilliseconds = duration,
                FatigueRecovery=fatigue,UsesActionPacket=actionPacket,
                LevelTicket=ticket,
                ExperienceBonusRate = experienceRate, EffectTimerEnabled = effectTimer, HasStatChange = hasStatChange, IsApcPotion=apcPotion };
    }
}
