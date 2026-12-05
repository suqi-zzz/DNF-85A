using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed record NativeExpertEquipment(float Material, float Chance, float ExtraExperienceChance, int ExtraExperience,
    float ResultChance,float ResultPercent,float DisjointResultPercent)
{
    internal static NativeExpertEquipment Equipped(LoadedCharacter owner, NativeItemCatalog items, int level)
    {
        float material = 0, chance = 0, expChance = 0, resultChance = 0, resultPercent = 0;
        float disjointResultPercent = 0;
        int exp = 0, job = owner.State.ExpertJobType;
        if (job != 0)
        {
            foreach (var item in owner.State.Items.Where(i => i.Location == "equipment" && i.Slot is >= 11 and <= 22).OrderBy(i => i.Slot))
            {
                var definition = items.Get(item.ItemId);
                if (definition.ExpertModifiers is not { } value || !definition.UsableByProfession(job,level)) continue;
                material += value.Material; chance += value.Chance; expChance += value.ExtraExperienceChance;
                exp = checked(exp + value.ExtraExperience);
                resultChance += value.ResultChance; resultPercent += value.ResultPercent;
                disjointResultPercent += value.DisjointResultPercent;
            }
        }
        return new(material,chance,expChance,exp,resultChance,resultPercent,disjointResultPercent);
    }

    internal (int Id,int Count)[] AdjustMaterials((int Id,int Count)[] costs)
    {
        float factor = Material/100f;
        return costs.Select(row => {
            int count = checked(row.Count + (int)(row.Count * factor));
            if (count < 0) throw new InvalidDataException("副职业装备修正后的材料数量为负数。");
            return (row.Id,count == 0 ? 1 : count);
        }).ToArray();
    }

    internal int SuccessRate(ExpertCompoundRate rate) => checked(rate.Chance + (int)Chance);
    internal int? Draw(ExpertCompoundRate rate)
    {
        var random = NativeLibcRandom.Shared;
        if (SuccessRate(rate) <= random.GetRandInt(100)) return null;
        int exp = checked(rate.MinimumExp + random.GetRandInt(checked(rate.MaximumExp-rate.MinimumExp+1)));
        if (ExtraExperienceChance > random.GetRandInt(100)) exp = checked(exp + ExtraExperience);
        return exp;
    }
}
