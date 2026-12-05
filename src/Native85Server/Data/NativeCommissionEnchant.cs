using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed record EnchantResult(byte Error, int Rate = 0, bool Success = false,
    LoadedCharacter? Artisan = null, LoadedCharacter? Customer = null, byte[]? Report = null, ExpertProgress Progress=ExpertProgress.None);

internal sealed partial class LocalStore
{
    internal EnchantResult CommissionEnchant(LocalCharacter artisan, LocalCharacter customer, int fee, bool customerCard,
        WorldItem? offeredGear, WorldItem? offeredCard, int recipeId, NativePvfResources resources, bool commit)
    {
        bool self = artisan.Id == customer.Id;
        lock (_gate)
        {
            using var db = Open(); using var tx = db.BeginTransaction(deferred:!commit);
            LoadedCharacter Read(LocalCharacter role) => LoadCharacter(db,tx,role.AccountId,role.Id,resources.Templates[role.Job],resources.Archive);
            var crafter = Read(artisan);
            var client = self ? crafter : Read(customer);
            var items = NativeItemCatalog.For(resources.Archive);
            if (crafter.State.ExpertJobType != 1 || !items.Contains(recipeId)) return new(17);
            var recipeItem = items.Get(recipeId);
            var learned = resources.ExpertJobs.Recipe(1,recipeId);
            if (recipeItem.StackableType != "[recipe]" || learned == null ||
                !crafter.State.LearnedRecipeSlots.Contains(learned.Index)) return new(17);
            if (offeredGear == null) return new(21);
            var gear = client.State.Items.SingleOrDefault(i => i.Location == "main" && i.Slot == offeredGear.Slot);
            if (gear != offeredGear || gear.Stackable || resources.RentalEquipment.Contains(gear.ItemId)) return new(17);
            var equipment = items.Get(gear.ItemId);
            if (equipment.EquipmentSlot is < 11 or > 22 || equipment.UsableWorldMask != recipeItem.UsableWorldMask) return new(17);
            var recipe = NativeRecipe.Read(resources.Archive,recipeItem);
            int cardId = recipe.EnchantMaterials.Select(m => m.Id).FirstOrDefault(id => items.Contains(id) && items.Get(id).IsEnchantCard);
            if (cardId == 0) return new(17);
            var holder = customerCard ? client : crafter;
            var card = self ? holder.State.Items.Where(i => i.Location == "main" && i.ItemId == cardId).MinBy(i => i.Slot)
                : holder.State.Items.SingleOrDefault(i => i.Location == "main" && i.Slot == offeredCard?.Slot);
            if (card == null || !self && (offeredCard == null || card.ItemId != offeredCard.ItemId) || card.ItemId != cardId) return new(17);
            if (!items.Get(cardId).CardEquipmentTypes.Contains(equipment.EquipmentType)) return new(23);
            int level = resources.ExpertJobs.Level(artisan.Level,1,crafter.State.ExpertJobExperience);
            var rate = resources.ExpertJobs.Rate(1,learned.Level-level);
            if (rate == null) return new(23);
            var bonuses = NativeExpertEquipment.Equipped(crafter,items,level);
            if (!commit) return new(0,Math.Min(100,bonuses.SuccessRate(rate)));
            if (client.State.Money < fee || (long)crafter.State.Money+fee > resources.QuestRewards.MoneyLimit(artisan.Level)) return new(17);
            var materials = recipe.EnchantMaterials.Where(m => !customerCard || !items.Get(m.Id).IsEnchantCard).ToArray();
            if (materials.Length == 0) return new(21);
            var required = ScaleQuestItemPairs(bonuses.AdjustMaterials(materials),1);
            if (!HasNativeEventItems(crafter.State,required,items)) return new(21);
            var removed = RemoveNativeEventItems(crafter.State,required,items);
            if (!removed.Complete || removed.Removed.Count > byte.MaxValue) return new(21);
            int? gained = bonuses.Draw(rate);
            bool success = gained.HasValue;
            var progress=ExpertProgress.None;
            var crafterState = removed.State with { Money = checked(removed.State.Money+fee) };
            if(gained.HasValue) crafterState=resources.ExpertJobs.AwardExperience(crafter.Character,crafterState,gained.Value,out progress);
            var customerState = self ? crafterState : client.State with { Money = client.State.Money-fee };
            if (success || customerCard)
            {
                var received = customerState.Items.Where(i => !customerCard || i != card || card.Count > 1)
                    .Select(i => success && i == gear ? i with { Enchantment = cardId } :
                        customerCard && i == card ? i with { Count = i.Count-1 } : i).ToArray();
                customerState = customerState with { Items = received };
            }
            if (self) crafterState = customerState;
            ValidateWorldState(artisan,crafterState); SaveWorldAndItems(db,tx,artisan.Id,crafterState);
            if (!self) { ValidateWorldState(customer,customerState); SaveWorldAndItems(db,tx,customer.Id,customerState); }
            using var w = new PacketWriter();
            w.Byte(1); w.Byte(self ? (byte)0 : (byte)1); w.Byte(success ? (byte)1 : (byte)0);
            w.I32(crafterState.ExpertJobExperience); w.I32(crafterState.Money); w.Byte((byte)removed.Removed.Count);
            foreach (var cost in removed.Removed) { w.Byte(cost.Space); w.U16(checked((ushort)cost.Slot)); w.I32(cost.Count); }
            tx.Commit();
            return new(0,rate.Chance,success,crafter with { State=crafterState },client with { State=customerState },w.ToArray(),progress);
        }
    }
}
