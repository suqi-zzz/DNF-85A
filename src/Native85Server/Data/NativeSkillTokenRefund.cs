using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed record NativeSkillTokenRefundResult(LoadedCharacter Loaded, byte Error, WorldSkill? Change = null,
    bool Special = false);

internal sealed partial class LocalStore
{
    internal NativeSkillTokenRefundResult RefundSkillWithItem(int accountId, int characterId, CharacterTemplate template,
        NativePvfArchive archive, SkillTokenRefundRequest request)
    {
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction();
            var loaded = LoadCharacter(db, transaction, accountId, characterId, template, archive);
            NativeSkillTokenRefundResult Reject(byte error) => new(loaded, error);
            // These are the native dispatcher's item identities, not configurable
            // quantities. The item definition, page and stack rules come from PVF.
            int refundItem = loaded.State.DungeonSkillData == null ? 2660294 : 2660295;
            if (request.ItemId != refundItem) return Reject(22);
            if (request.Amount == 0 || !loaded.State.MatchesSkillTree(request.Tree)) return Reject(19);
            var definition = NativeItemCatalog.For(archive).Get(request.ItemId);
            if (!definition.Stackable) throw new InvalidDataException("原生技能退款道具不再是堆叠物品。");
            var page = definition.StorageSlots(loaded.State.InventoryCapacity).Where(slot => slot >= 9).ToHashSet();
            // GetInvenData uses the first matching own-page stack, then quick
            // slots; an insufficient first match cannot be replaced by another.
            var material = loaded.State.Items.Where(item => item.Location == "main" && item.ItemId == request.ItemId && page.Contains(item.Slot))
                .OrderBy(item => item.Slot).FirstOrDefault()
                ?? loaded.State.Items.Where(item => item.Location == "main" && item.ItemId == request.ItemId && item.Slot is >= 3 and <= 8)
                    .OrderBy(item => item.Slot).FirstOrDefault();
            if (material == null || !material.Stackable || material.Count < request.Amount) return Reject(22);
            var planned = PlanSkillActions(loaded, archive, new(request.Tree, [new(request.Skill, 1, request.Amount)]));
            if (planned.Error != 0) return Reject(planned.RefundReason != 0 ? planned.RefundReason : planned.Error);
            var changed = planned.Changes.Single();
            var items = planned.Loaded.State.Items.Where(item => item != material).ToList();
            if (material.Count > request.Amount) items.Add(material with { Count = material.Count - request.Amount });
            var updated = planned.Loaded.State with { Items = items.ToArray() };
            ValidateWorldState(loaded.Character, updated);
            SaveWorldAndItems(db, transaction, characterId, updated); transaction.Commit();
            // The current reader's point-pool marker must describe the actual
            // refunded skill, not the numeric slot that happens to contain it.
            bool special = NativeSkillCatalog.For(archive).Get(loaded.Character.Job, request.Skill).Learning.Special;
            return new(planned.Loaded with { State = updated }, 0, changed, special);
        }
    }
}
