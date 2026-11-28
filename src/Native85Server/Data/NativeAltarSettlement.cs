using Microsoft.Data.Sqlite;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed record AltarAchievement(int Id, int Difficulty, int Count, string MailTitle,
    string MailBody, NativeAltarPrize[] Prizes);
internal sealed class NativeAltarAchievements
{
    internal IReadOnlyList<AltarAchievement> Entries { get; }
    internal NativeAltarAchievements(NativePvfArchive archive)
    {
        const string path = "etc/advancealtar/advancealtarachievementreward.etc";
        var tokens = archive.Tokens(path);
        var rules = new SortedDictionary<int,AltarAchievement>();
        int id = 0, difficulty = -1, count = 0;
        string? title = null, body = null;
        var prizes = new List<NativeAltarPrize>();
        for (int i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].Type != 5) continue;
            switch (tokens[i].Text)
            {
                case "[reward data]":
                    id = count = 0; difficulty = -1; title = body = null; prizes.Clear();
                    break;
                case "[type]": id = tokens[++i].ScanInt(path); break;
                case "[stage difficulty]":
                    difficulty = tokens[++i].Text switch { "easy" => 0, "medium" => 1, "hard" => 2, _ => throw new InvalidDataException(path) };
                    break;
                case "[stage clear count]": count = tokens[++i].ScanInt(path); break;
                case "[postal title]": title = tokens[++i].Text; break;
                case "[postal letter]": body = tokens[++i].Text; break;
                case "[reward item]":
                    while (++i < tokens.Count && tokens[i].Type == 7)
                    {
                        string? kind = tokens[i].Text;
                        if (kind is not ("normal" or "event") || i + 2 >= tokens.Count)
                            throw new InvalidDataException(path);
                        int item = tokens[++i].ScanInt(path), quantity = tokens[++i].ScanInt(path);
                        if (item <= 0 || quantity <= 0) throw new InvalidDataException(path);
                        prizes.Add(new(item, quantity, kind == "event"));
                    }
                    if (i >= tokens.Count || tokens[i].Text != "[/reward item]") throw new InvalidDataException(path);
                    break;
                case "[/reward data]":
                    if (id <= 0 || difficulty < 0 || count <= 0 || title == null || body == null)
                        throw new InvalidDataException(path);
                    rules.TryAdd(id,new(id,difficulty,count,title,body,prizes.ToArray())); break;
            }
        }
        Entries = rules.Values.ToArray();
    }
}

internal sealed partial class LocalStore
{
    internal (LoadedCharacter Owner,byte[] Notice,bool Mail) ClearNormalAltar(LocalCharacter role, NativeAltarRun run, NativePvfResources resources)
    {
        lock (_gate)
        {
            using var db = Open(); using var tx = db.BeginTransaction(deferred:false);
            var owner = LoadCharacter(db,tx,role.AccountId,role.Id,resources.Templates[role.Job],resources.Archive);
            var data = owner.State.Altar;
            if (data == null || !data.StageStars.TryGetValue(run.Stage,out int previous) || data.FreeTickets <= 0)
                throw new InvalidDataException("祭坛结算缺少关卡进度或门票。");
            var stage = resources.AltarStages.Stages[run.Stage];
            var stars = new Dictionary<int,int>(data.StageStars);
            int awarded = 0;
            if (previous < run.Difficulty)
            {
                stars[stage.Id] = previous + 1;
                awarded = 3 - run.Difficulty;
            }
            bool unlocked = false;
            for (var next = stage.Next; next != 0 && stars.TryAdd(next,-1);)
            {
                unlocked = true;
                var successor = resources.AltarStages.Stages[next];
                if (!successor.Survival) break;
                next = successor.Next;
            }
            var achievements = new Dictionary<int,bool>(data.Achievements);
            var added = new List<int>();
            for (int difficulty = 0; difficulty <= 2; difficulty++)
            {
                int count = stars.Values.Count(s => s >= difficulty);
                var entry = resources.AltarAchievements.Entries.FirstOrDefault(e => e.Difficulty == difficulty && e.Count == count);
                if (entry != null && achievements.TryAdd(entry.Id,false)) added.Add(entry.Id);
            }
            var nextData = data with { EarnedStars = checked(data.EarnedStars + awarded), AvailableStars = checked(data.AvailableStars + awarded),
                StageStars = stars, Achievements = achievements, UnlockEffect = unlocked || data.UnlockEffect, FreeTickets = data.FreeTickets - 1 };
            if (previous == -1) nextData = resources.AltarShop.Unlock(nextData,stage.Id);
            var newlyBought = nextData.Purchases.Skip(data.Purchases.Length).ToArray();
            var now = _clock.GetUtcNow();
            bool eventActive = LoadEventParameter(db,tx,119,now.ToUnixTimeSeconds()).HasValue;
            var rewards = stage.Rewards[run.Difficulty].Where(p => !p.EventOnly || eventActive).ToArray();
            foreach (var group in rewards.GroupBy(p => p.EventOnly))
                PostAltarMail(db,tx,role.Id,resources.Archive,now,group.Key ? "chn_game_server_msg_86" : "chn_game_server_msg_88",
                    group.Key ? "chn_game_server_msg_87" : "chn_game_server_msg_89",group);
            var state = owner.State with { Altar = nextData };
            using var w = new PacketWriter();
            w.I32(0); w.I32(0); w.I32(0); w.Byte(0); w.I32(stage.Id); w.I32(run.Difficulty); w.I32(awarded); w.Zeros(3);
            w.I32(rewards.Length);
            foreach (var reward in rewards) { w.I32(reward.EventOnly ? 1 : 0); w.I32(reward.Item); w.I32(reward.Count); }
            w.I32(newlyBought.Length);
            foreach (var row in newlyBought) { w.I32(row.Type); w.I32(row.Id); w.U16((ushort)row.Level); w.U16((ushort)row.Price); }
            w.I32(added.Count);
            foreach (int id in added.Order()) { w.I32(id); w.Byte(0); }
            SaveWorldDocument(db,tx,role.Id,state);
            tx.Commit();
            return (owner with { State = state },w.ToArray(),rewards.Length != 0);
        }
    }

    internal (LoadedCharacter? Owner, int Error, NativeAltarPrize[] Prizes, bool Mail) ClaimAltarAchievement(
        LocalCharacter role, NativePvfResources resources, int id)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred:false);
        var owner = LoadCharacter(db,tx,role.AccountId,role.Id,resources.Templates[role.Job],resources.Archive);
        if (owner.State.Altar is not { } altar || !altar.Achievements.TryGetValue(id,out bool claimed))
            return (null,2,[],false);
        var rule = resources.AltarAchievements.Entries.FirstOrDefault(entry => entry.Id == id);
        if (claimed || rule == null) return (null,3,[],false);
        var now = _clock.GetUtcNow();
        bool eventActive = LoadEventParameter(db,tx,119,now.ToUnixTimeSeconds()).HasValue;
        bool mail = false;
        foreach (var group in rule.Prizes.Where(p => !p.EventOnly || eventActive).GroupBy(p => p.EventOnly))
        {
            PostAltarMail(db,tx,role.Id,resources.Archive,now,group.Key ? "chn_game_server_msg_86" : rule.MailTitle,
                rule.MailBody,group);
            mail = true;
        }
        var received = new Dictionary<int,bool>(altar.Achievements) { [id] = true };
        var state = owner.State with { Altar = altar with { Achievements = received } };
        SaveWorldDocument(db,tx,role.Id,state);
        tx.Commit();
        return (owner with { State = state },0,rule.Prizes,mail);
    }

    private static void PostAltarMail(SqliteConnection db, SqliteTransaction tx, int character, NativePvfArchive archive,
        DateTimeOffset now, string titleKey, string bodyKey, IEnumerable<NativeAltarPrize> prizes)
    {
        var strings = NativeScriptStrings.For(archive);
        var title = strings.Lookup(4,System.Text.Encoding.GetEncoding(950).GetBytes(titleKey),false);
        var body = strings.Lookup(4,System.Text.Encoding.GetEncoding(950).GetBytes(bodyKey),false);
        byte[] sender = title[..Math.Min(title.Length,29)].ToArray(), message = body[..Math.Min(body.Length,255)].ToArray();
        var catalog = NativeItemCatalog.For(archive);
        int letter = 0;
        foreach (var prize in prizes.Take(10))
        {
            var def = catalog.Get(prize.Item);
            var item = NativeItemFactory.Standalone.CreateDefault(def,def.Stackable ? prize.Count : 1,0,prize.Count)
                with { Location = def.IsSupportedCreatureSupply ? "creature" : "mail" };
            int postal = InsertMail(db,tx,character,0,sender,letter == 0 ? message : [],0,item,now.ToUnixTimeSeconds(),now.AddDays(15).ToUnixTimeSeconds());
            if (letter == 0) { letter = postal; continue; }
            using var link = db.CreateCommand(); link.Transaction = tx;
            link.CommandText = "INSERT INTO native_mail_package_letters(postal_id,letter_id) VALUES($postal,$letter); UPDATE native_mail SET letter_state=0 WHERE id=$postal";
            link.Parameters.AddWithValue("$postal",postal); link.Parameters.AddWithValue("$letter",letter); link.ExecuteNonQuery();
        }
    }
}
