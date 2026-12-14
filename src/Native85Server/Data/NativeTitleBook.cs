using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed record BookTitle(int Category, int Slot, WorldItem Item);
internal sealed record TitleMove(int Space, int InventorySlot, int Item, int Category, int Slot)
{
    internal static TitleMove Read(byte[] body)
    {
        var r = new PacketReader(body);
        var move = new TitleMove(r.I32(),r.I32(),r.I32(),r.I32(),r.I32());
        r.EndWithCipherTail();
        return move;
    }
}

internal sealed class NativeTitleBook
{
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<NativePvfArchive,NativeTitleBook> Catalogs = new();
    internal static NativeTitleBook For(NativePvfArchive archive) => Catalogs.GetValue(archive, a => new(a));
    internal sealed record Element(int Title, int Condition, int[] Values);
    private static readonly int[] Limits = [70,140,50,100,40];
    private readonly List<Element>[] _tabs = [[],[],[],[],[]];
    private readonly List<(int Tab, int Start, int End, bool Locked)> _sections = [];
    private readonly Dictionary<(int Tab,int Start),NativeQuestMail> _completionMail = [];
    internal NativeQuestMail? SectionMail(int category,int slot,IReadOnlyDictionary<int,WorldAchievement> achievements)
    {
        var section = _sections.FirstOrDefault(s => s.Tab == category && slot >= s.Start && slot <= s.End);
        if (!_completionMail.TryGetValue((category,section.Start),out var mail)) return null;
        return _tabs[category].Skip(section.Start).Take(section.End-section.Start).All(element =>
            element.Title == -1 || element.Condition == -1 || achievements.GetValueOrDefault(element.Condition)?.Complete == true)
            ? mail : null;
    }
    internal static bool Valid(int tab,int slot) => (uint)tab < Limits.Length && (uint)slot < Limits[tab];
    internal Element? At(int tab,int slot) => Valid(tab,slot) && slot < _tabs[tab].Count ? _tabs[tab][slot] : null;
    internal bool Locked(int tab,int slot) => _sections.FirstOrDefault(s => s.Tab == tab && slot >= s.Start && slot <= s.End).Locked;
    internal (int Category, int Slot)? Find(int itemId)
    {
        for (int tab = 0; tab < _tabs.Length; tab++)
        {
            int slot = _tabs[tab].FindIndex(e => e.Values.Contains(itemId));
            if (slot >= 0 && Valid(tab,slot)) return (tab,slot);
        }
        return null;
    }

    internal WorldState Award(WorldState state, int id, NativePvfArchive archive)
    {
        if (Find(id) is not { } fit || !NativeItemCatalog.For(archive).Contains(id)) return state;
        var definition = NativeItemCatalog.For(archive).Get(id);
        if (definition.Stackable || definition.EquipmentSlot != 12) return state;
        var item = NativeItemFactory.Standalone.CreateDefault(definition,1,fit.Slot,addInfo:1);
        if (fit.Category == 4 && item.SealState != 0) return state;
        return state with { BookTitles = [..state.BookTitles.Where(e => e.Category != fit.Category || e.Slot != fit.Slot),
            new(fit.Category,fit.Slot,item)] };
    }
    internal NativeTitleBook(NativePvfArchive archive)
    {
        const string path = "etc/titlebook.etc";
        var t = archive.Tokens(path);
        int Next(ref int i) => ++i < t.Count ? t[i].ScanInt(path) : throw new InvalidDataException("称号簿条目截断。");
        int Tab(ref int i) => ++i < t.Count ? t[i].Text switch {
            "general" => 0, "specific" => 1, "pvp" => 2, "despair" => 3, "event" => 4,
            _ => throw new InvalidDataException("称号簿页签类型无效。") } : throw new InvalidDataException(path);
        for (int i = 0; i < t.Count; i++)
        {
            if (t[i].Type != 5) continue;
            if (t[i].Text == "[title collection info]")
            {
                int tab = Tab(ref i), count = Next(ref i);
                if (count < 0 || count > t.Count - i) throw new InvalidDataException("称号簿格数无效。");
                for (int n = 0; n < count; n++)
                {
                    Next(ref i);
                    int title = Next(ref i), condition = -1;
                    List<int> values = [];
                    if (title != -1)
                    {
                        condition = Next(ref i); int length = Next(ref i);
                        if (length < 0 || length > t.Count-i) throw new InvalidDataException("称号簿条件截断。");
                        for (int k = 0; k < length; k++) values.Add(Next(ref i));
                    }
                    _tabs[tab].Add(new(title,condition,values.ToArray()));
                }
            }
            else if (t[i].Text == "[section]")
            {
                int tab = Tab(ref i);
                bool locked = false;
                NativeQuestMail? mail = null;
                for (i++; i < t.Count && t[i].Text != "[/section]"; i++)
                {
                    if (t[i].Type != 5) continue;
                    if (t[i].Text == "[lock message]")
                    {
                        i++;
                        locked = !NativeScriptStrings.ReadText(archive,t,ref i,path).IsEmpty;
                    }
                    else if (t[i].Text == "[send postal]")
                    {
                        int end = i+1;
                        while (end < t.Count && t[end].Type != 5) end++;
                        mail ??= NativeAchievement.ReadMail(archive,path,t.Skip(i+1).Take(end-i-1).ToArray());
                    }
                    else if (t[i].Text == "[/reward type]")
                    {
                        int start = _sections.Count(s => s.Tab == tab) * 10, end = start + 10;
                        for (int slot = start; slot < end && slot < _tabs[tab].Count; slot++)
                            if (_tabs[tab][slot].Title == -1) end = slot;
                        _sections.Add((tab,start,end,locked)); locked = false;
                        if (mail != null) _completionMail.Add((tab,start),mail);
                        mail = null;
                    }
                }
            }
        }
    }
}

internal sealed partial class LocalStore
{
    internal LoadedCharacter? SetCloneTitle(LocalCharacter role, NativePvfResources settings,int item)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred:false);
        var owner = LoadCharacter(db,tx,role.AccountId,role.Id,settings.Templates[role.Job],settings.Archive);
        if (item != 0 && (owner.State.CloneTitle == item ||
            owner.State.Items.Any(i=>i.Location=="equipment" && i.Slot==12 && i.ItemId==item))) return null;
        var state = owner.State with { CloneTitle = item };
        if (item != 0 && state.VisibleCloneTitle(settings.Archive) != item) return null;
        SaveWorldDocument(db,tx,role.Id,state);
        tx.Commit();
        return owner with {State=state};
    }

    internal (byte Error, int Slot, LoadedCharacter? Owner) MoveTitle(LocalCharacter role, NativePvfResources settings,
        TitleMove request, bool put)
    {
        if (!NativeTitleBook.Valid(request.Category,request.Slot)) return (3,0,null);
        string? location = request.Space switch { 0 => "main", 3 or 18 => "equipment", _ => null };
        if (location == null || request.Item == 0) return (2,0,null);
        lock (_gate)
        {
            using var db = Open(); using var tx = db.BeginTransaction(deferred:false);
            var owner = LoadCharacter(db,tx,role.AccountId,role.Id,settings.Templates[role.Job],settings.Archive);
            var items = owner.State.Items.ToList();
            var book = owner.State.BookTitles.ToList();
            int previous = book.FindIndex(b => b.Category == request.Category && b.Slot == request.Slot);
            int output = request.InventorySlot;
            var element = settings.TitleBook.At(request.Category,request.Slot);
            var catalog = NativeItemCatalog.For(settings.Archive);
            if (put)
            {
                var item = items.SingleOrDefault(i => i.Location == location && i.Slot == output);
                if (item == null || item.ItemId != request.Item || item.Stackable || catalog.Get(item.ItemId).EquipmentSlot != 12) return (2,0,null);
                if (settings.TitleBook.Locked(request.Category,request.Slot)) return (12,0,null);
                if (role.Level <= 9) return (8,0,null);
                if (request.Category == 3 && role.Level <= 69) return (9,0,null);
                if (element == null || element.Condition != -1 && !element.Values.Contains(item.ItemId) ||
                    request.Category == 4 && item.SealState != 0) return (2,0,null);
                items.Remove(item);
                if (previous >= 0)
                {
                    var prior = book[previous].Item;
                    if (location == "equipment" && !catalog.Get(prior.ItemId).CanEquip(role,output,owner.State)) return (6,0,null);
                    items.Add(prior with { Location = location, Slot = output });
                    book.RemoveAt(previous);
                }
                book.Add(new(request.Category,request.Slot,item));
            }
            else
            {
                if (previous < 0 || book[previous].Item.ItemId != request.Item) return (2,0,null);
                var item = book[previous].Item;
                var def = catalog.Get(item.ItemId);
                if (location == "main")
                {
                    if (element?.Condition != -1) return (5,0,null);
                    if (!TryInsertPreparedItems(owner.State,[item],catalog,out var inserted)) return (11,0,null);
                    items = inserted.State.Items.ToList(); output = inserted.Changed.Single().Slot;
                }
                else
                {
                    if (output != 12 || items.Any(i => i.Location == location && i.Slot == output)) return (7,0,null);
                    if (!def.CanEquip(role,output,owner.State)) return (6,0,null);
                    if (item.SealState != 0 && !item.Identified) return (1,0,null);
                    items.Add(item with { Location = location, Slot = output, SealState = 0 });
                }
                book.RemoveAt(previous);
            }
            var state = owner.State with { Items = items.ToArray(), BookTitles = book.ToArray() };
            ValidateWorldState(role,state);
            SaveWorldAndItems(db,tx,role.Id,state);
            tx.Commit();
            return (0,output,owner with { State = state });
        }
    }
}
