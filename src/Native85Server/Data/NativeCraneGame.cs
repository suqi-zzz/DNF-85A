using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed record CranePrize(int Item, short Count, int Chance);

internal sealed class NativeCraneGame
{
    internal readonly List<CranePrize> Prizes = [];
    internal int Cost { get; }
    internal bool Direct { get; }
    internal int Money { get; }
    internal byte Days { get; }
    internal byte[] Sender { get; } = [];
    internal byte[] Text { get; } = [];
    internal readonly Dictionary<int,(int Item,int Count)> JobItems = [];

    internal NativeCraneGame(NativePvfArchive archive)
    {
        const string path = "etc/craneminigameitem.etc";
        var tokens = archive.Tokens(path);
        int at = 0, item = 0, chance = 0;
        short count = -1;
        int Number() => at < tokens.Count ? tokens[at++].ScanInt(path) : throw new InvalidDataException(path);
        byte[] Message(int length)
        {
            if (at >= tokens.Count || tokens[at].Type != 7) throw new InvalidDataException(path);
            var key = archive.StringBytes(tokens[at++].Raw);
            var message = NativeScriptStrings.For(archive).Lookup(4,key.AsSpan().TrimEnd((byte)0),false);
            return message[..Math.Min(length,message.Length)].ToArray();
        }
        while (at < tokens.Count)
        {
            if (tokens[at++] is not {Type:5, Text:{ } tag}) continue;
            switch (tag)
            {
                case "[material]": Number(); Cost = Number(); break;
                case "[item]": item = Number(); count = -1; chance = 0; break;
                case "[cnt]": count = checked((short)Number()); break;
                case "[pickRatio]": chance = Number(); break;
                case "[/item]": Prizes.Add(new(item,count,chance)); break;
                case "[inven]": Direct = Number() != 0; break;
                case "[detail]":
                    Number(); Number(); Money = Number();
                    int days = Number();
                    Days = days is >= 0 and <= 15 ? (byte)days : (byte)0;
                    Sender = Message(29); Text = Message(255);
                    break;
                case "[job]":
                    while (at < tokens.Count && tokens[at++] is { Type:5, Text:{ } jobTag } && jobTag != "[/job]")
                    {
                        int job = NativeJobIds.FromItemTag(jobTag.Replace("atgunner","at gunner").Replace("atfighter","at fighter"));
                        var pair = (Number(),Number());
                        if (job < NativeJobIds.Count) JobItems.TryAdd(job,pair);
                    }
                    break;
            }
        }
        if (Cost <= 0) throw new InvalidDataException(path + " [material]");
    }
}

internal sealed partial class LocalStore
{
    internal (LoadedCharacter? Owner, byte Error, int Remaining) StartCrane(LocalCharacter role,
        NativePvfResources settings, short slot)
    {
        using var db = Open(); using var tx = db.BeginTransaction(deferred:false);
        var owner = LoadCharacter(db,tx,role.AccountId,role.Id,settings.Templates[role.Job],settings.Archive);
        var ticket = owner.State.Items.SingleOrDefault(row => row.Location == "main" && row.Slot == slot);
        if (ticket?.ItemId != NativeNpcShopCatalog.For(settings.Archive).CraneProduct || !ticket.Stackable)
            return (null,17,0);
        int remaining = ticket.Count - settings.CraneGame.Cost;
        if (ticket.UnlockAtUtc.HasValue || remaining < 0) return (null,22,0);
        var state = owner.State with { Items = owner.State.Items.Where(row => row != ticket || remaining > 0)
            .Select(row => row == ticket ? row with { Count = remaining } : row).ToArray() };
        SaveWorldAndItems(db,tx,role.Id,state);
        tx.Commit();
        return (owner with { State = state },0,remaining);
    }

    internal (LoadedCharacter? Owner,byte Error,short Count,bool Mail,int[] Slots) PickCrane(
        LocalCharacter role,NativePvfResources settings,short index,int itemId,bool trading)
    {
        var rules = settings.CraneGame;
        if ((uint)index >= rules.Prizes.Count || rules.Prizes[index].Item != itemId ||
            NativeLibcRandom.Shared.GetRandInt(100) > rules.Prizes[index].Chance) return (null,190,0,false,[]);
        var prize = rules.Prizes[index];
        if (prize.Count < 0) return (null,21,0,false,[]);
        var (id,count) = rules.JobItems.GetValueOrDefault(role.Job,(itemId,(int)prize.Count));
        if (count == 0) count = 1;
        using var db = Open(); using var tx = db.BeginTransaction(deferred:false);
        var owner = LoadCharacter(db,tx,role.AccountId,role.Id,settings.Templates[role.Job],settings.Archive);
        var state = owner.State;
        int[] slots = [];
        WorldItem? attachment = null;
        if (rules.Money <= 0)
        {
            var catalog = NativeItemCatalog.For(settings.Archive);
            if (!catalog.Contains(id)) return (null,17,0,false,[]);
            var definition = catalog.Get(id);
            WorldItem CreatePrize() => NativeItemFactory.Standalone.CreateDefaultForInventoryAttempt(definition,definition.Stackable ? count : 1);
            var reward = CreatePrize();
            if (rules.Direct && !trading && TryInsertPreparedItems(state,[reward],catalog,out var inserted))
            {
                state = inserted.State;
                slots = inserted.Changed.Select(i => i.Slot).ToArray();
                SaveWorldAndItems(db,tx,role.Id,state);
            }
            // MakeSystemMultiMailPostal creates the posted item from its prototype after the inventory attempt.
            else attachment = CreatePrize() with { Location = "mail" };
        }
        bool mail = attachment != null || rules.Money > 0;
        if (mail)
        {
            var now = _clock.GetUtcNow();
            InsertMail(db,tx,role.Id,0,rules.Sender,rules.Text,Math.Max(0,rules.Money),attachment,
                now.ToUnixTimeSeconds(),rules.Days == 0 ? MailExpiration(now) : now.AddDays(rules.Days).ToUnixTimeSeconds());
        }
        tx.Commit();
        return (owner with { State = state },0,prize.Count,mail,slots);
    }
}
