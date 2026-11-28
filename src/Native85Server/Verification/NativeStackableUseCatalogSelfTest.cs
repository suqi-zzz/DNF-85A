using Native85Server.Data;

namespace Native85Server.Verification;

internal static class NativeStackableUseCatalogSelfTest
{
    internal static void Run(NativePvfArchive archive)
    {
        var catalog = NativeStackableUseCatalog.For(archive);
        int parsedDefinitions = catalog.ValidateAllDefinitions();
        Check(parsedDefinitions > 20000,
            "all native stackable PVF definitions parse recovery, cooldown and usable-place data");
        var tutorialPotion = catalog.Get(8474);
        Check(tutorialPotion.Resource == "stackable/tutorial/tutorial_8474.stk"
            && tutorialPotion.HpRecovery == new NativeStackableRecovery(
                NativeStackableRecoveryMode.Additive, 300, 1000, NativeStackableRecoveryTarget.Self)
            && tutorialPotion.MpRecovery == null && !tutorialPotion.CoolTimeEnabled
            && tutorialPotion.CoolTimeMilliseconds == 10000,
            "native tutorial HP potion reads recovery and keeps its disabled server cooldown distinct from its client delay");

        var maintainedItem = catalog.Get(2600027);
        Check(maintainedItem.Resource == "stackable/professional/potion/protection_god.stk"
            && maintainedItem.CoolTimeEnabled && !maintainedItem.EffectItemEnabled
            && maintainedItem.CoolTimeMilliseconds == 1800000,
            "native maintenance-only item reads its 30-minute server cooldown from PVF");
        Check(catalog.Get(1148).EffectItemEnabled,
            "effect-maintenance items remain distinct from cooldown-only stackables");
        Check(NativeItemCatalog.For(archive).Get(1143).StackableType == "[unlimited waste]"
            && !NativeItemCatalog.For(archive).Get(1143).ConsumesOnUse,
            "native unlimited-waste subtype keeps use_item's no-decrement rule");

        var percentageFood = catalog.Get(1083);
        Check(percentageFood.HpRecovery == new NativeStackableRecovery(
                NativeStackableRecoveryMode.Percent, 15, 1000, NativeStackableRecoveryTarget.Self)
            && percentageFood.MpRecovery == null,
            "native percentage recovery keeps its PVF mode and value separate from additive recovery");

        var effectItem = NativeCharacterInitialData.Index(archive, "stackable/stackable.lst").Keys
            .Select(catalog.Get).FirstOrDefault(definition => definition.EffectItemEnabled);
        Check(effectItem != null,
            "PVF catalog distinguishes service-owned effect-maintenance items for the unsupported timer owner");

        IReadOnlyList<ScriptToken> Block(string mode = "+", byte valueType = 2,
            string target = "myself", bool truncate = false, bool extra = false)
        {
            var tokens = new List<ScriptToken>
            {
                new(5, 0, "[hp recovery]"), new(7, 0, mode),
                new(valueType, 25, null), new(2, 1000, null)
            };
            if (!truncate) tokens.Add(new(7, 0, target));
            tokens.Add(extra ? new(2, 1, null) : new(5, 0, "[stack limit]"));
            return tokens;
        }

        var valid = NativeStackableUseCatalog.Parse(Block(), 999, "synthetic-valid.stk").HpRecovery;
        Check(valid == new NativeStackableRecovery(NativeStackableRecoveryMode.Additive, 25, 1000,
                NativeStackableRecoveryTarget.Self),
            "well-formed synthetic recovery fields retain native order and meanings");
        var alternative = NativeStackableUseCatalog.Parse(Block(mode: "%", target: "party"), 999, "alternative.stk");
        Check(alternative.HpRecovery is { Mode: NativeStackableRecoveryMode.Percent, Target: NativeStackableRecoveryTarget.Other },
            "the two native selectors preserve the alternate recovery fields");
        Check(Rejected(Block(valueType: 7)) && Rejected(Block(truncate: true)) && Rejected(Block(extra: true)),
            "non-numeric values, truncation and trailing fields are rejected");
        Console.WriteLine($"PASS 原生堆叠物品恢复 PVF reader 全量 {parsedDefinitions} 项与严格块校验");
    }

    private static bool Rejected(IReadOnlyList<ScriptToken> tokens)
    {
        try
        {
            _ = NativeStackableUseCatalog.Parse(tokens, 999, "synthetic-invalid.stk");
            return false;
        }
        catch (InvalidDataException) { return true; }
    }

    private static void Check(bool value, string operation)
    {
        if (!value) throw new InvalidDataException("Native stackable-use catalog selftest failed: " + operation);
    }
}
