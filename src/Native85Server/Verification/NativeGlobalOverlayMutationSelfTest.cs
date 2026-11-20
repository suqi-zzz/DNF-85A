using System.Buffers.Binary;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

/// <summary>
/// Exercise real inventory/skill owners while GlobalTutorial's client preview
/// is active. All accounts, potion stocks and mutations belong to this test's
/// isolated database; no client process or runtime save participates.
/// </summary>
internal static class NativeGlobalOverlayMutationSelfTest
{
    internal static async Task Run(NativePvfArchive archive, string directory,
        IReadOnlyDictionary<byte, CharacterTemplate> templates, ChannelDefinition channel)
    {
        Directory.CreateDirectory(directory);
        string database = Path.Combine(directory, "native85.db");
        var store = new LocalStore(database);
        var globals = NativeGlobalTutorialCatalog.For(archive);
        var skills = NativeSkillCatalog.For(archive);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        using var log = new StringWriter();
        await using var host = new ServerHost(archive, directory, log,
            snapshotTempRootForTest: Path.Combine(directory, "pvf-snapshots"));

        foreach (var definition in globals.Definitions.Values.OrderBy(value => value.Job))
        {
            byte job = definition.Job;
            string login = $"overlay-wire-{job}";
            var account = store.Login(login, 20, 1);
            Check(store.Create(account, System.Text.Encoding.ASCII.GetBytes($"OverlayJ{job}"), templates[job]) == 0,
                $"job {job}: create isolated overlay fixture");
            var character = store.Characters(account.Id).Single();
            var original = Load();
            var inserted = LocalStore.InsertNativeItems(original.State, [(8474, 2)], NativeItemCatalog.For(archive));
            SavePotionFixture(database, character.Id, inserted.State, inserted.Changed);
            Check(store.SetTutorialFlag(account.Id, character.Id, 31).Changed,
                $"job {job}: persist explicit isolated introduction-complete flag");
            var prepared = Load();
            var potion = prepared.State.Items.Single(item => item.Location == "main" && item.ItemId == 8474);
            var active = prepared.State.Skills.First(skill => skills.Get(job, skill.Id).Active);
            byte extension = checked((byte)Enumerable.Range(198, 6)
                .First(slot => !prepared.State.Skills.Any(skill => skill.Slot == slot)));
            var weapon = prepared.State.Items.Single(item => item.Location == "equipment" && item.Slot == 11);
            await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, timeout.Token);
            try
            {
                await client.Login(login); await client.Select();
                await client.Send(15, []);
                await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_ENTER_SELECT_DUNGEON);

                // BuySkill's native check_state is exactly town state3.
                // An ordered response bounds the silence assertion even if
                // this owned skill would otherwise fail a learning rule.
                await CheckBuySkillSilent(client, active.Id, Load, job, "selection phase");
                using (var select = new PacketWriter())
                {
                    select.U16(checked((ushort)definition.DungeonId));
                    select.Byte(0); select.Byte(0); select.Byte(0);
                    await client.Send(16, select.ToArray());
                }
                await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_START_MAP);
                await client.Send(37, new byte[8]);
                Check((await client.ReadUntil(1, 37)).Body[0] == 1, $"job {job}: enter the real configured GlobalTutorial");
                await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_FINISH_LOADING);
                var entered = Load();

                int first = client.Seen.Count;
                await client.Send(28, [0, active.Slot, extension]);
                var movedSkill = await client.ReadUntil(1, 28);
                await Barrier(client);
                Check(movedSkill.Body.AsSpan(0, 4).SequenceEqual(new byte[]
                    { 1, unchecked((byte)entered.State.SkillTreeIndex), active.Slot, extension })
                    && Load().State.Skills.Single(skill => skill.Id == active.Id).Slot == extension,
                    $"job {job}: CMD28 uses the native slot delta and commits its real skill movement");
                NoFullRefresh(client.Seen.Skip(first), job, "CMD28 skill move");

                first = client.Seen.Count;
                await client.Send(19, Move(3, 11, checked((uint)weapon.ItemId), 0, -1));
                var removed = await client.ReadUntil(1, 19);
                await Barrier(client);
                Check(removed.Body.Length >= 11 && removed.Body[0] == 1,
                    $"job {job}: actual owned weapon can be unequipped through the native move ACK");
                short bagSlot = unchecked((short)BinaryPrimitives.ReadUInt16LittleEndian(removed.Body.AsSpan(9)));
                var afterUnequip = Load();
                Check(afterUnequip.State.Items.Any(item => item.Location == "main" && item.Slot == bagSlot
                        && item.ItemId == weapon.ItemId)
                    && !afterUnequip.State.Items.Any(item => item.Location == "equipment" && item.Slot == 11),
                    $"job {job}: weapon unequip owns exactly the real persisted source/destination");
                NoFullRefresh(client.Seen.Skip(first), job, "CMD19 unequip");

                // A temporary preview ID is not proof of owning a persistent
                // item. Keep the source-ID validation while removing only
                // the unrelated full refresh that would destroy the preview.
                first = client.Seen.Count;
                string beforeForeign = JsonSerializer.Serialize(afterUnequip);
                await client.Send(19, Move(0, bagSlot, uint.MaxValue, 3, 11));
                Check((await client.ReadUntil(1, 19)).Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 21 }),
                    $"job {job}: a non-owned preview item ID is rejected");
                await Barrier(client);
                Check(beforeForeign == JsonSerializer.Serialize(Load()), $"job {job}: foreign ID leaves the real save unchanged");
                NoFullRefresh(client.Seen.Skip(first), job, "rejected preview item");

                first = client.Seen.Count;
                await client.Send(19, Move(0, bagSlot, checked((uint)weapon.ItemId), 3, 11));
                Check((await client.ReadUntil(1, 19)).Body[0] == 1, $"job {job}: real weapon re-equip succeeds through its delta ACK");
                await Barrier(client);
                var reequipped = Load().State.Items.Single(item => item.Location == "equipment" && item.Slot == 11);
                Check(reequipped.ItemId == weapon.ItemId && reequipped.Durability == weapon.Durability
                    && !Load().State.Items.Any(item => item.Location == "main" && item.ItemId == weapon.ItemId),
                    $"job {job}: real weapon is restored without a temporary equipment grant");
                NoFullRefresh(client.Seen.Skip(first), job, "CMD19 re-equip");

                first = client.Seen.Count;
                using (var consume = new PacketWriter())
                {
                    consume.Byte(0); consume.Byte(1); consume.U16(0);
                    consume.U16(checked((ushort)potion.Slot)); consume.U32(8474); consume.I32(1); consume.I32(0);
                    await client.Send(18, consume.ToArray());
                }
                var consumed = await client.ReadUntil(1, 18);
                await Barrier(client);
                Check(consumed.Body.Length >= 11 && consumed.Body.AsSpan(0, 3).SequenceEqual(new byte[] { 1, 0, 1 })
                    && BinaryPrimitives.ReadUInt16LittleEndian(consumed.Body.AsSpan(3)) == potion.Slot
                    && BinaryPrimitives.ReadInt32LittleEndian(consumed.Body.AsSpan(5)) == 1
                    && Load().State.Items.Single(item => item.Location == "main" && item.Slot == potion.Slot).Count == potion.Count - 1,
                    $"job {job}: CMD18 decrements the actual fixture potion with its native per-slot ACK");
                NoFullRefresh(client.Seen.Skip(first), job, "CMD18 consumption");

                await CheckBuySkillSilent(client, active.Id, Load, job, "active GlobalTutorial");
                var after = Load();
                Check(JsonSerializer.Serialize(after.Character) == JsonSerializer.Serialize(entered.Character)
                    && after.State.Sp == entered.State.Sp && after.State.Sfp == entered.State.Sfp
                    && after.State.Experience == entered.State.Experience
                    && after.State.Skills.Single(skill => skill.Id == active.Id) == active with { Slot = extension },
                    $"job {job}: temporary level/advance and skill preview never persist over the real character");
            }
            catch (Exception error) when (error is IOException or InvalidDataException or OperationCanceledException)
            {
                throw new InvalidDataException($"Global overlay mutation selftest failed for job {job}; "
                    + $"packets={string.Join(',', client.Seen.Select(packet => $"{packet.Class}/{packet.Id}"))}; log={log}", error);
            }

            LoadedCharacter Load() => store.LoadCharacter(account.Id, character.Id, templates[job], archive);
        }
        Console.WriteLine("PASS encrypted GlobalTutorial skill/item mutation delta ACKs without preview-overwriting refresh, real inventory ownership and town-only learning for every PVF-configured job");
    }

    private static async Task CheckBuySkillSilent(NativeNetworkRecoverySelfTest.Client client, byte skill,
        Func<LoadedCharacter> load, byte job, string phase)
    {
        string before = JsonSerializer.Serialize(load());
        int first = client.Seen.Count;
        await client.Send(29, [0, 1, skill, 0, 1]);
        await Barrier(client);
        Check(!client.Seen.Skip(first).Any(packet => packet.Class == 1 && packet.Id == 29)
            && before == JsonSerializer.Serialize(load()), $"job {job}: CMD29 in {phase} is silent and cannot charge SP or mutate skills");
        NoFullRefresh(client.Seen.Skip(first), job, "blocked CMD29");
    }

    private static byte[] Move(byte sourceSpace, short sourceSlot, uint item, byte destinationSpace, short destinationSlot)
    {
        using var fields = new PacketWriter();
        fields.Byte(sourceSpace); fields.U16(unchecked((ushort)sourceSlot)); fields.U32(item); fields.I32(0);
        fields.Byte(destinationSpace); fields.U16(unchecked((ushort)destinationSlot)); fields.U32(0); fields.I32(0);
        fields.Byte(0); fields.Byte(0); return fields.ToArray();
    }

    private static void SavePotionFixture(string database, int character, WorldState state, IReadOnlyList<ItemGrant> changes)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString()); db.Open();
        using var transaction = db.BeginTransaction(); using var save = db.CreateCommand(); save.Transaction = transaction;
        save.CommandText = "UPDATE character_world_state SET document=$document WHERE character_id=$id";
        save.Parameters.AddWithValue("$id", character); save.Parameters.AddWithValue("$document", JsonSerializer.Serialize(state));
        Check(save.ExecuteNonQuery() == 1, "persist isolated potion state fixture");
        save.CommandText = "INSERT INTO character_items(character_id,location,slot,item_id,count) VALUES($id,'main',$slot,$item,$count) "
            + "ON CONFLICT(character_id,location,slot) DO UPDATE SET item_id=excluded.item_id,count=excluded.count";
        foreach (var change in changes)
        {
            save.Parameters.Clear(); save.Parameters.AddWithValue("$id", character);
            save.Parameters.AddWithValue("$slot", change.Slot); save.Parameters.AddWithValue("$item", change.ItemId);
            save.Parameters.AddWithValue("$count", state.Items.Single(item => item.Location == "main" && item.Slot == change.Slot).Count);
            Check(save.ExecuteNonQuery() == 1, "persist isolated potion row fixture");
        }
        transaction.Commit();
    }

    private static async Task Barrier(NativeNetworkRecoverySelfTest.Client client)
    { await client.Send(439, []); Check((await client.ReadUntil(1, 439)).Body[0] == 1, "same-session ordered response barrier"); }

    private static void NoFullRefresh(IEnumerable<NativePacket> packets, byte job, string operation)
        => Check(!packets.Any(packet => packet.Class == 0 && packet.Id is
            (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO or (ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LIST
            or (ushort)NotificationType.ENUM_NOTIPACKET_SKILLINFO), $"job {job}: {operation} does not overwrite client preview with a whole persistent state");

    private static void Check(bool value, string operation)
    { if (!value) throw new InvalidDataException("Native Global overlay mutation selftest failed: " + operation); }
}
