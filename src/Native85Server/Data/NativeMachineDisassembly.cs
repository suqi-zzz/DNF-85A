using Native85Server.Runtime;
using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed record MachineServiceResult(byte Error, LoadedCharacter? Customer = null, LoadedCharacter? Merchant = null,
    IReadOnlyList<ItemGrant>? Output = null, ExpertProgress Progress=ExpertProgress.None);

internal sealed partial class LocalStore
{
    internal MachineServiceResult UseDisjointMachine(LocalCharacter customer, LocalCharacter merchant,
        NativeDisassemblyRequest request, int fee, NativePvfResources resources)
    {
        lock (_gate)
        {
            using var db = Open();
            using var tx = db.BeginTransaction(deferred:false);
            bool self = customer.Id == merchant.Id;
            var seller = LoadCharacter(db,tx,merchant.AccountId,merchant.Id,resources.Templates[merchant.Job],resources.Archive);
            var buyer = self ? seller : LoadCharacter(db,tx,customer.AccountId,customer.Id,resources.Templates[customer.Job],resources.Archive);
            if (seller.State.ExpertJobType != 3) return new(19);
            if (!self && buyer.State.Money < fee) return new(21);
            if ((long)seller.State.Money+fee > resources.QuestRewards.MoneyLimit(seller.Character.Level)) return new(10);
            if (seller.State.DisjointEndurance <= 0) return new(189);
            var item = buyer.State.Items.FirstOrDefault(i=> i.Slot==request.Slot && i.Location == (request.Space == 3 ? "equipment" : "main"));
            if (request.Space is not (0 or 3) || item == null || item.Stackable || item.Count != 1) return new(17);
            if (item.UnlockAtUtc.HasValue) return new(213);
            var catalog = NativeItemCatalog.For(resources.Archive);
            var definition = catalog.Get(item.ItemId);
            if (definition.InventoryCategory != 1 || definition.AttachType == "[trade delete]") return new(17);
            if (definition.ImpossibleDisjoint) return new(19);
            int level = resources.ExpertJobs.Level(seller.Character.Level,seller.State.ExpertJobType,seller.State.ExpertJobExperience);
            var modifiers = NativeExpertEquipment.Equipped(seller,catalog,level);
            var rewards = resources.Machines.Generate(resources,definition,item,seller.State.DisjointGrade,self,modifiers.DisjointResultPercent);
            if (rewards == null) return new(item.Identified ? (byte)17 : (byte)211);
            var state = buyer.State with { Items = buyer.State.Items.Where(i=>i!=item).ToArray(),
                Money = self ? buyer.State.Money : buyer.State.Money-fee };
            if (!TryInsertPreparedItems(state,rewards,catalog,out var inserted)) return new(4);
            var machine = self ? inserted.State : seller.State with { Money = seller.State.Money+fee };
            var rules = resources.Machines;
            int Draw((int Lower,int Upper) range) => checked(range.Lower + NativeLibcRandom.Shared.GetRandInt(range.Upper-range.Lower+1));
            machine = machine with { DisjointEndurance = Math.Max(0,machine.DisjointEndurance-Draw(rules.Wear)) };
            int gained=Draw(rules.Experience);
            var progress=ExpertProgress.None;
            if(gained>0) machine=resources.ExpertJobs.AwardExperience(seller.Character,machine,gained,out progress);
            var customerState = self ? machine : inserted.State;
            ValidateWorldState(customer,customerState);
            SaveWorldAndItems(db,tx,customer.Id,customerState);
            if (!self) { ValidateWorldState(merchant,machine); SaveWorldDocument(db,tx,merchant.Id,machine); }
            tx.Commit();
            return new(0,buyer with { State=customerState },seller with { State=machine },inserted.Changed,progress);
        }
    }
}
