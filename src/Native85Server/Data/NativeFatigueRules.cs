namespace Native85Server.Data;

internal sealed class NativeFatigueBattery
{
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<NativePvfArchive,NativeFatigueBattery> Cache=new();
    internal static NativeFatigueBattery For(NativePvfArchive archive)=>Cache.GetValue(archive,a=>new(a));
    private readonly int _cap,_divisor,_minimum,_moneyLevel,_threshold,_cost,_gain;
    private readonly float _weight;
    private readonly ushort[] _limits;

    private NativeFatigueBattery(NativePvfArchive archive)
    {
        const string file="etc/serverparameter.etc";
        var tokens=archive.Tokens(file);
        int At(string tag)=>NativePvfSections.FindUnique(tokens,file,tag)+1;
        int Number(string tag)=>tokens[At(tag)].ScanInt(file);
        _cap=Number("[limit fatigue battery charging amount]");
        _divisor=Number("[character level fatigue battery constance]");
        _minimum=Number("[limit fatigue battery level]");
        _moneyLevel=Number("[fatigue battery level for money active]");
        _threshold=Number("[min fatigue battery per buff active]");
        _cost=Number("[fatigue battery per grownup buff active]");
        _gain=Number("[grownup buff per fatigue battery active]");
        _weight=tokens[At("[end level fatigue battery weight]")].ScanFloat(file);
        _limits=tokens.Skip(At("[limit grownup buff cnt fatigue battery]")).TakeWhile(t=>t.Type!=5)
            .Select(t=>checked((ushort)t.ScanInt(file))).ToArray();
        if(_cap is <1 or >short.MaxValue || _divisor<=0 || _minimum<1 || _moneyLevel<=_minimum ||
            _threshold<=0 || _cost<=0 || _gain<=0 || !float.IsFinite(_weight) || _weight<0 || _limits.Length<_moneyLevel-1)
            throw new InvalidDataException($"{file} 蓄电池参数无效，等级 {_minimum}–{_moneyLevel}，上限表 {_limits.Length} 项");
    }

    internal WorldState Charge(Microsoft.Data.Sqlite.SqliteConnection db,Microsoft.Data.Sqlite.SqliteTransaction tx,
        LocalCharacter role,WorldState state,long offlineDays)
    {
        if(role.Level<_minimum || role.Level==_moneyLevel) return state;
        using var cmd=db.CreateCommand();cmd.Transaction=tx;
        // 0x865ADA0 counts exactly level 70 characters independently of the configured cash activation level.
        cmd.CommandText="SELECT count(*) FROM characters WHERE account_id=$account AND slot>=0 AND level=70";
        cmd.Parameters.AddWithValue("$account",role.AccountId);
        int special=Convert.ToInt32(cmd.ExecuteScalar());
        long unused=Math.Max(0,WorldState.DefaultMaximumFatigue-state.UsedFatigue)+offlineDays*WorldState.DefaultMaximumFatigue;
        long scaled=unused*role.Level/_divisor;
        int charge=(int)Math.Min(_cap,state.BatteryCharge+Math.Truncate(scaled*(1.0+special*(double)_weight)));
        if(role.Level>_moneyLevel || charge<_threshold) return state with {BatteryCharge=(ushort)charge};
        int buff=Math.Min(_limits[role.Level-1],checked(state.GrowthBuff+charge*_gain/_cost));
        return state with {BatteryCharge=0,GrowthBuff=(ushort)buff};
    }
}

internal sealed class NativeFatigueRules
{
    private readonly List<(ushort Threshold, uint BonusPercent, ushort Refill)> _burning = [];
    internal required NativeInGameEvents Events { get; init; }
    internal ushort WeekendBonus { get; private set; }

    internal static NativeFatigueRules Load(NativePvfArchive archive)
    {
        const string resource = "etc/serverparameter.etc";
        var tokens = archive.Tokens(resource);
        var rules = new NativeFatigueRules { Events = new(archive) };
        for (int i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].Type != 5) continue;
            if (tokens[i].Text == "[weekend bonus fatigue]")
            {
                if (++i >= tokens.Count) throw new InvalidDataException("Missing weekend bonus fatigue value.");
                rules.WeekendBonus = unchecked((ushort)tokens[i].ScanInt(resource));
            }
            else if (tokens[i].Text == "[burning fatigue event param]")
            {
                while (i + 1 < tokens.Count && tokens[i + 1].Type != 5)
                {
                    if (i + 10 >= tokens.Count) throw new InvalidDataException("燃烧疲劳活动配置缺少字段。");
                    ushort threshold = unchecked((ushort)tokens[++i].ScanInt(resource));
                    uint bonus = unchecked((uint)tokens[++i].ScanInt(resource));
                    ushort refill = unchecked((ushort)tokens[++i].ScanInt(resource));
                    _ = tokens[++i].ScanFloat(resource);
                    for (int n = 0; n < 6; n++) _ = tokens[++i].ScanInt(resource);
                    rules._burning.Add((threshold, bonus, refill));
                }
            }
        }
        return rules;
    }

    internal uint BurningBonus(ushort used)
    {
        for (int i = 1; i < _burning.Count; i++)
            if (used < _burning[i].Threshold) return _burning[i - 1].BonusPercent;
        return 0;
    }

    internal ushort BurningRefill(ushort used, ushort charged)
    {
        for (int i = 1; i < _burning.Count; i++)
            if (_burning[i].Threshold <= used && _burning[i].Threshold > used - charged) return _burning[i].Refill;
        return 0;
    }

    internal ushort Maximum(int factor, bool weekendEvent) =>
        unchecked((ushort)(WorldState.DefaultMaximumFatigue * factor / 100 + (weekendEvent ? WeekendBonus : 0)));
}
