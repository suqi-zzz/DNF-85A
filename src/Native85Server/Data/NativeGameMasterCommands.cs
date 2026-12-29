using System.Globalization;

namespace Native85Server.Data;

internal enum NativeGmOperation
{
    StartMode = 1, Level = 2, Grow = 3, Item = 7,
    DirtyItem = 8, Avatar = 9, KillRoom = 10, AllKill = 11,
    AcceptQuest = 14, ReadyQuest = 15, PetExp = 16, PetFill = 17,
    EvolvePet = 18, Age = 25, PvpGrade = 26, Luck = 27,
    TroublemakerOn = 30, TroublemakerOff = 31, HelpRatio = 32, GuildExp = 33,
    Coin = 35, ExpertExp = 37, NpcFavor = 40, FavorTerm = 41,
    GuildLevel = 43, ShowSpeeds = 64, WearEquipment = 66, ConsumeFatigue = 67,
    SetFatigue = 68, GuildWarPoints = 71, ClearInventory = 72, ClearAvatars = 73,
    DeleteCargo = 78, ResetOtherverse = 79, ResetAltar = 87, MailItem = 88,
    PremiumDelete = 95, WarRoomList = 98, ResetGuildAttendance = 99, GuildFund = 101,
    TowerFloor = 114, Recipe = 116, DespairFloor = 118, BookProgress = 119,
    ResetAchievements = 120, ResetBook = 121, CompleteAchievement = 122, CompleteAchievements = 123,
    EquipPet = 133, UpgradeSuccess = 19, UpgradeFail = 20, Move = 21,
    ClearCooldowns = 39, StartEvent = 75, EndEvent = 76, AltarOpen = 86,
    Merchant = 90, LotteryPreview = 93, DropGear = 94, LotteryTrials = 125, SetRank = 138, Mission = 102, DailyMissions = 103,
    ClearMission = 104, ClearMissionKind = 105, ResetMissionList = 106, ClearCombo = 124, AddSkill = 136, AutoPass = 131, EpicLevels = 135, CardPreview = 113,
    BindPreview = 126, RandomGear = 112, InspectItem = 127, Location = 140, HelpList = 130, Hide = 5, Show = 6,
    Disband = 34, UseItems = 69, BlockLoading = 80, ShowIndex = 117, CharacterUnstuck = 61, ItemSkill = 115,
    UserWarPoints = 70, StartWarRoom = 97, SummonHell = 42, ItemSet = 137, SetHp = 29,
    DalePoints=44, WarStart=45, WarEnd=46, JoinSideA=47, JoinSideB=48, PowerUp=49, WarWins=50,
    InvasionStart=52, InvasionSuccess=53, InvasionFail=54, InvasionReset=55, Super=91,
    ChronicleFail=83,ChronicleSuccess=84,ChronicleReset=85,PcDay=36,PcRealm=141,GuildFeatured=100,
    KillEnemies=12,KillAllActors=13,ItemSeed=129,SummonMonster=77,SummonApc=89,MileageShop=142
}

internal sealed class NativeGameMasterCommands
{
    internal const string Resource = "clientonly/gmcmdmap.co";
    private readonly Dictionary<string, NativeGmOperation> _names = new(StringComparer.Ordinal);
    private readonly HashSet<(string Name, NativeGmOperation Operation)> _variants = [];
    internal IEnumerable<string> AvailableNames => _names.Keys.Concat(_variants.Select(v=>v.Name)).Distinct().Order(StringComparer.Ordinal);
    internal string? StartMode { get; private set; }
    internal string? KillRoom { get; private set; }

    internal static NativeGameMasterCommands Load(NativePvfArchive archive)
    {
        var catalog = new NativeGameMasterCommands();
        if (archive.ResolveServerScript(Resource) == null) return catalog;
        var tokens = archive.Tokens(Resource);
        var ids = new HashSet<int>();
        for (int i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].Type != 5 || tokens[i].Text != "[command]") continue;
            if (++i >= tokens.Count) throw new InvalidDataException($"GM 命令缺少编号：{Resource}");
            int id = tokens[i].ScanInt(Resource);
            if (!Enum.IsDefined((NativeGmOperation)id)) continue;
            if (i + 4 >= tokens.Count || tokens[i + 1].Type != 7 || tokens[i + 2].Type != 7
                || tokens[i + 3].Type != 7 || tokens[i + 4].Type != 7)
                throw new InvalidDataException($"GM 命令 {id} 的分类、名称、命令或说明缺失。");
            string? literal = tokens[i + 3].Text;
            var op = (NativeGmOperation)id;
            if (literal == null || System.Text.Encoding.UTF8.GetByteCount(literal) > 255 || !ids.Add(id))
                throw new InvalidDataException($"GM 命令 {id} 的文本或编号无效。");
            if (op == NativeGmOperation.CharacterUnstuck)
                literal = System.Text.Encoding.GetEncoding(949).GetString(archive.StringBytes(tokens[i+3].Raw)).TrimEnd('\0');
            string[] forms = op is NativeGmOperation.ClearInventory or NativeGmOperation.ClearAvatars
                ? literal.Split('\t') : op==NativeGmOperation.MileageShop ? literal.Split(',',StringSplitOptions.TrimEntries) : [literal];
            string name = "";
            foreach (string form in forms)
            {
                if (!form.StartsWith("//", StringComparison.Ordinal) || form.Length <= 2 || form.Any(char.IsControl))
                    throw new InvalidDataException($"GM 命令 {id} 的文本无效。");
                name = form[2..].Trim();
                if(op==NativeGmOperation.PcDay && name.EndsWith(" -1",StringComparison.Ordinal))
                    catalog._names.Add(name[..^1]+" 1",op);
                if(op==NativeGmOperation.PcRealm && name.EndsWith(" on",StringComparison.Ordinal))
                    catalog._names.Add(name[..^2]+"off",op);
                if(op==NativeGmOperation.PowerUp)
                {
                    if(!name.EndsWith(" up/down",StringComparison.Ordinal)) throw new InvalidDataException(Resource+" power up/down");
                    catalog._names.Add(name[..^5],op);
                    catalog._names.Add(name[..^7]+"down",op);
                    continue;
                }
                if (op is NativeGmOperation.LotteryPreview or NativeGmOperation.LotteryTrials or NativeGmOperation.SetRank
                    or NativeGmOperation.CardPreview or NativeGmOperation.BindPreview or NativeGmOperation.InspectItem)
                {
                    // The client lists optional arguments and aliases in the same PVF string.
                    int end = name.IndexOfAny([' ', '(']);
                    int aliasStart = name.IndexOf("(//", StringComparison.Ordinal);
                    int aliasEnd = aliasStart < 0 ? -1 : name.IndexOf(')', aliasStart);
                    if (end <= 0 || aliasEnd <= aliasStart + 3)
                        throw new InvalidDataException($"GM 命令 {id} 的名称或别名无效：{Resource}");
                    string aliasName = name[(aliasStart + 3)..aliasEnd];
                    name = name[..end];
                    if (!catalog._variants.Add((aliasName, op)) || !catalog._variants.Add((name, op)))
                        throw new InvalidDataException($"GM 命令 {id} 的重载重复：{Resource}");
                    continue;
                }
                if (op == NativeGmOperation.AddSkill)
                {
                    int paramsStart = name.IndexOf(" (", StringComparison.Ordinal);
                    if (paramsStart <= 0) throw new InvalidDataException(Resource+" add skill");
                    name = name[..paramsStart];
                }
                for (int arg = 0; arg < (op is NativeGmOperation.DropGear or NativeGmOperation.AddSkill ? 0 : ArgumentCount(op)); arg++)
                {
                    int argument = name.LastIndexOf(' ');
                    if (argument <= 0) throw new InvalidDataException($"GM 命令 {id} 缺少参数占位：{Resource}");
                    name = name[..argument].TrimEnd();
                }
                if (op == NativeGmOperation.PremiumDelete && name.IndexOf(" (//", StringComparison.Ordinal) is int alias && alias >= 0)
                {
                    if (!name.EndsWith(')') || name.Length <= alias + 5 || !catalog._names.TryAdd(name[(alias + 4)..^1], op))
                        throw new InvalidDataException($"GM 命令 {id} 的别名无效：{Resource}");
                    name = name[..alias];
                }
                if (!catalog._names.TryAdd(name, op))
                    throw new InvalidDataException($"GM 命令 {id} 的文本重复：{Resource}");
            }
            if (op == NativeGmOperation.StartMode) catalog.StartMode = name;
            if (op == NativeGmOperation.KillRoom) catalog.KillRoom = name;
        }
        return catalog;
    }

    // VM 0x8378AC0 forwards these commands, but the numeric registration table
    // at 0x8374920 has no target. The caller at 0x83789C0 then returns without an ACK.
    internal static int? MissingNativeHandler(string input) => input.Split(' ', StringSplitOptions.RemoveEmptyEntries) switch
    {
        ["dirty", ..] => 31, ["sumhell", ..] => 21, ["sdale", ..] => 28,
        ["guildfund", ..] => 65, ["guilddebug", ..] => 66, ["durable", ..] => 41,
        ["mailitem", ..] => 61, ["delguild", ..] => 44, ["power", "win", ..] => 43,
        ["rec", "start", ..] => 18, ["rec", "stop", ..] => 19, ["rec", "run", ..] => 20,
        ["cli" or "checklottoitem", "ven", ..] => 77, ["cli" or "checklottoitem", ..] => 76,
        ["cbind" or "checkbind", ..] => 78,
        ["tb", "reset", ..] => 93, ["tb", "adjust", ..] => 94, ["tb", "no", ..] => 95,
        ["ac" or "achieve", "reset", ..] => 96, ["ac" or "achieve", "report", ..] => 97,
        ["ac" or "achieve", "clear", ..] => 98, ["ac" or "achieve", "all", ..] => 99,
        ["ac" or "achieve", "no", ..] => 100,
        _ => null
    };

    private static int ArgumentCount(NativeGmOperation op) => op switch
    {
        NativeGmOperation.Super or NativeGmOperation.ItemSeed or NativeGmOperation.SummonMonster=>2,
        NativeGmOperation.SummonApc=>1,
        NativeGmOperation.InvasionStart or NativeGmOperation.DalePoints or NativeGmOperation.WarWins => 1,
        NativeGmOperation.RandomGear => 4,
        NativeGmOperation.Avatar or NativeGmOperation.Move => 3,
        NativeGmOperation.ItemSkill or NativeGmOperation.UseItems or NativeGmOperation.EpicLevels or NativeGmOperation.AddSkill or NativeGmOperation.Mission or NativeGmOperation.EvolvePet or NativeGmOperation.NpcFavor or NativeGmOperation.FavorTerm or NativeGmOperation.Grow or NativeGmOperation.BookProgress or NativeGmOperation.WearEquipment => 2,
        NativeGmOperation.SetHp or NativeGmOperation.ItemSet or NativeGmOperation.SummonHell or NativeGmOperation.UserWarPoints or NativeGmOperation.ClearMission or NativeGmOperation.ClearMissionKind or NativeGmOperation.StartEvent or NativeGmOperation.EndEvent or NativeGmOperation.AltarOpen or NativeGmOperation.Merchant or NativeGmOperation.DropGear
            or NativeGmOperation.TowerFloor or NativeGmOperation.EquipPet or NativeGmOperation.DespairFloor or NativeGmOperation.CompleteAchievement or NativeGmOperation.Recipe or NativeGmOperation.GuildWarPoints or NativeGmOperation.Age or NativeGmOperation.PvpGrade
            or NativeGmOperation.PetFill or NativeGmOperation.PetExp or NativeGmOperation.Luck or NativeGmOperation.ExpertExp
            or NativeGmOperation.GuildFund or NativeGmOperation.GuildExp or NativeGmOperation.DirtyItem or NativeGmOperation.Level or NativeGmOperation.Item or NativeGmOperation.MailItem or NativeGmOperation.AcceptQuest or NativeGmOperation.ReadyQuest or NativeGmOperation.HelpRatio or NativeGmOperation.Coin
            or NativeGmOperation.SetFatigue or NativeGmOperation.ConsumeFatigue => 1,
        _ => 0
    };

    internal bool TryParse(string input, out NativeGmOperation op, out int amount, out int second, out int third)
        => TryParse(input,out op,out amount,out second,out third,out _);

    internal bool TrySuper(string input,byte job,NativePvfArchive archive,out int level,out int grow,out int awake)
    {
        level=grow=awake=0;
        var words=input.Split(' ',3,StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
        if(words.Length!=3 || !_names.TryGetValue(words[0],out var op) || op!=NativeGmOperation.Super ||
            !int.TryParse(words[1],NumberStyles.None,CultureInfo.InvariantCulture,out level) || level is <45 or >70) return false;
        string path="character/"+NativeCharacterInitialData.Index(archive,"character/character.lst")[job];
        var records=archive.Tokens(path);int current=0;
        var names=NativeScriptStrings.For(archive);
        var encoding=System.Text.Encoding.GetEncoding(950);
        for(int i=0;i<records.Count;i++)
        {
            if(records[i] is not {Type:5,Text:{ } tag}) continue;
            if(tag is "[growtype 1]" or "[growtype 2]" or "[growtype 3]" or "[growtype 4]" or "[growtype 5]" or "[growtype 6]")
                current=tag[^2]-'1';
            if(tag is not ("[growtype name]" or "[awakening name]")) continue;
            int ordinal=0;
            while(i+1<records.Count && records[i+1].Type!=5)
            {
                if(i+2>=records.Count || records[i+1].Type!=9 || records[i+2].Type!=10) throw new InvalidDataException(path+" "+tag);
                int table=records[++i].Integer;
                string name=encoding.GetString(names.Lookup(table,archive.StringBytes(records[++i].Raw),true).Span).TrimEnd('\0');
                int branch=tag=="[growtype name]"?ordinal:current;
                int stage=tag=="[growtype name]"?0:ordinal+1;
                ordinal++;
                if(!NativeCharacterSkillGrants.For(archive).HasGrowthStage(job,branch,stage)) continue;
                if(words[2]!=name && (!OperatingSystem.IsWindows() || words[2]!=Microsoft.VisualBasic.Strings.StrConv(name,Microsoft.VisualBasic.VbStrConv.SimplifiedChinese,0x804))) continue;
                grow=branch;awake=stage;return true;
            }
        }
        return false;
    }

    internal bool TryParse(string input, out NativeGmOperation op, out int amount, out int second, out int third, out NativeOptionField[] options)
    {
        options = [];
        string[] words = input.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        amount = second = third = 0;
        op = default;
        if (words.Length > 0)
        {
            if(_names.TryGetValue(words[0],out op) && op==NativeGmOperation.RandomGear)
            {
                if(words.Length is not (4 or 6 or 8) || !int.TryParse(words[1],NumberStyles.None,CultureInfo.InvariantCulture,out amount)) return false;
                options=new NativeOptionField[(words.Length-2)/2];
                for(int i=0;i<options.Length;i++)
                {
                    string value=words[3+2*i];
                    if(!byte.TryParse(words[2+2*i],NumberStyles.None,CultureInfo.InvariantCulture,out byte field) || field==0 ||
                        !byte.TryParse(value.EndsWith('%') ? value[..^1] : value,NumberStyles.None,CultureInfo.InvariantCulture,out byte percent) || percent>100 ||
                        options.Take(i).Any(f=>f.Index==field)) return false;
                    options[i]=new(field,percent,percent);
                }
                return true;
            }
            if(_names.TryGetValue(words[0],out op) && op==NativeGmOperation.EpicLevels)
            {
                amount=second=-1;
                return words.Length<=3 && (words.Length==1 || int.TryParse(words[1],NumberStyles.None,CultureInfo.InvariantCulture,out amount))
                    && (words.Length<3 || int.TryParse(words[2],NumberStyles.None,CultureInfo.InvariantCulture,out second));
            }
            if (_variants.Contains((words[0], NativeGmOperation.InspectItem)))
            {
                op=NativeGmOperation.InspectItem;
                return words.Length is 1 or 2 && (words.Length==1 || int.TryParse(words[1],NumberStyles.None,CultureInfo.InvariantCulture,out amount));
            }
            if (_variants.Contains((words[0], NativeGmOperation.CardPreview)))
            {
                op=NativeGmOperation.CardPreview;
                return words.Length==3 && int.TryParse(words[1],NumberStyles.None,CultureInfo.InvariantCulture,out amount)
                    && int.TryParse(words[2],NumberStyles.None,CultureInfo.InvariantCulture,out second);
            }
            if (_variants.Contains((words[0], NativeGmOperation.BindPreview))) {op=NativeGmOperation.BindPreview; return words.Length==1;}

            if (_variants.Contains((words[0], NativeGmOperation.SetRank)))
            {
                op = NativeGmOperation.SetRank;
                if (words.Length == 1) { amount = 100; return true; }
                if (words.Length == 2 && words[1] == "off") { amount = -1; return true; }
                return words.Length == 2 && int.TryParse(words[1], NumberStyles.None, CultureInfo.InvariantCulture, out amount) && amount <= 100;
            }
            op = words.Length == 2 ? NativeGmOperation.LotteryPreview : NativeGmOperation.LotteryTrials;
            if (_variants.Contains((words[0], op)))
                return words.Length is 2 or 3 && int.TryParse(words[1], NumberStyles.None, CultureInfo.InvariantCulture, out amount)
                    && (words.Length == 2 || int.TryParse(words[2], NumberStyles.None, CultureInfo.InvariantCulture, out second));
        }
        for (int length = words.Length; length > 0 && words.Length - length <= 4; length--)
        {
            if (!_names.TryGetValue(string.Join(" ", words, 0, length), out op)) continue;
            if(op==NativeGmOperation.Super) return false; // Job names are resolved against the selected character's PVF.
            if(op==NativeGmOperation.PowerUp) { amount=words[length-1]=="up"?1:0; return length==words.Length; }
            if(op==NativeGmOperation.PcRealm) { amount=words[length-1]=="on"?1:0; return length==words.Length; }
            if(op==NativeGmOperation.StartEvent)
            {
                int args=words.Length-length;
                if(args is <1 or >3 || !int.TryParse(words[length],NumberStyles.None,CultureInfo.InvariantCulture,out amount)) return false;
                if(amount==8 && args==1) second=100; // CPCRoomBurningEvent::StartEvent() without Word_Param.
                return (args<2 || int.TryParse(words[length+1],NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out second))
                    && (amount is not (8 or 24) || second is >=0 and <=ushort.MaxValue)
                    && (args<3 || int.TryParse(words[length+2],NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out third));
            }
            if (op == NativeGmOperation.AddSkill && words.Length-length==2 && words[length]=="all")
            {
                amount=-1;
                return int.TryParse(words[length+1],NumberStyles.None,CultureInfo.InvariantCulture,out second);
            }
            int count = ArgumentCount(op);
            if (op==NativeGmOperation.EvolvePet && words.Length==length) return true;
            if (count != words.Length - length) return false;
            var style = op is NativeGmOperation.Level or NativeGmOperation.NpcFavor or NativeGmOperation.FavorTerm
                ? NumberStyles.AllowLeadingSign : NumberStyles.None;
            return (count == 0 || int.TryParse(words[length], style, CultureInfo.InvariantCulture, out amount))
                && (op!=NativeGmOperation.EvolvePet || amount>0)
                && (count < 2 || int.TryParse(words[length + 1], style, CultureInfo.InvariantCulture, out second))
                && (count < 3 || int.TryParse(words[length + 2], style, CultureInfo.InvariantCulture, out third));
        }
        return false;
    }
}
