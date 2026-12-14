using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed class NativeAincradRewards
{
    private readonly NativeItemDefinition _ticket;
    internal int FirstClear {get;}

    internal NativeAincradRewards(NativePvfArchive archive)
    {
        const string file="etc/sao_clearreward.etc";
        var tokens=archive.Tokens(file);
        var catalog=NativeItemCatalog.For(archive);
        NativeItemDefinition Reward(string tag)
        {
            int at=NativePvfSections.FindUnique(tokens,file,tag)+1;
            if(at>=tokens.Count) throw new InvalidDataException($"{file} 缺少 {tag} 物品号");
            var item=catalog.Get(tokens[at].ScanInt(file));
            if(!item.Stackable) throw new InvalidDataException($"{file} {tag} 物品 {item.Id} 不可堆叠");
            return item;
        }
        _ticket=Reward("[SAO lower card lottery ticket]");
        FirstClear=Reward("[SAO first clear reward]").Id;
    }

    // Paired df_game_r 0x8568790 uses get_rand_int for both rows and the normal gold commission.
    internal NativeDungeonMemberPreparation Cards(LocalCharacter role,NativeClearExperienceResult experience,int fee)
    {
        NativeCardReward Draw(int limit,int minimum)=>new(0,NativeItemFactory.Standalone.CreateDefault(
            _ticket,NativeLibcRandom.Shared.GetRandInt(limit)+minimum,0));
        return new(role.AccountId,role.Id,experience,Draw(4,1),null,Draw(5,2),0,fee,0,new(false,false),false);
    }
}
