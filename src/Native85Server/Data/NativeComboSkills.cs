using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed record ComboChain(ushort Container,ushort[] Commands);
internal sealed record ComboEdit(byte Tree,ComboChain[] Chains)
{
    internal static ComboEdit Read(byte[] body)
    {
        var reader=new PacketReader(body);
        byte tree=reader.Byte(),count=reader.Byte();
        if(count>6) throw new InvalidDataException("组合技能栏数量超出六栏。");
        var chains=new ComboChain[count];
        for(int i=0;i<count;i++)
        {
            ushort id=reader.U16(); byte size=reader.Byte();
            if(size>6) throw new InvalidDataException("每栏最多六个组合技能。");
            var commands=new ushort[size];
            for(int k=0;k<size;k++) commands[k]=reader.U16();
            chains[i]=new(id,commands);
        }
        reader.EndWithCipherTail();
        return new(tree,chains);
    }
}

internal static class NativeComboSkills
{
    // CUser::sendComboSkillList and CDataManager::is_combo_skill_index use job 9.
    internal const int Job=9;
    private static ushort[] Containers(CharacterTemplate template)
    {
        if(template.Job!=Job || template.Skills.Count<6) throw new InvalidDataException("PVF 缺少黑暗武士初始组合栏。");
        return template.Skills.Take(6).Select(s=>(ushort)s.Id).Order().ToArray();
    }

    private static ComboChain[] Normalize(CharacterTemplate template,IEnumerable<ComboChain> rows,IEnumerable<ushort> remove)
    {
        var keys=Containers(template);
        var excluded=keys.Concat(remove).Where(id=>id!=0).ToHashSet();
        var byId=new Dictionary<ushort,ushort[]>();
        foreach(var row in rows) byId.TryAdd(row.Container,row.Commands);
        return keys.Select(id=>
        {
            ushort[] commands=new ushort[6];
            if(byId.TryGetValue(id,out var original))
            {
                // Preserve empty positions; erase forbidden commands by shifting later slots left.
                var normalized=original.Take(6).Where(value=>!excluded.Contains(value)).ToArray();
                normalized.CopyTo(commands,0);
            }
            return new ComboChain(id,commands);
        }).ToArray();
    }

    internal static WorldState Set(WorldState state,CharacterTemplate template,ComboEdit edit)
    {
        var current=state.ComboTrees.ToDictionary();
        if(edit.Chains.Any(chain=>Containers(template).Contains(chain.Container)))
            current[edit.Tree]=Normalize(template,edit.Chains,[]);
        return state with {ComboTrees=current};
    }

    internal static WorldState RemoveExtensionDuplicates(WorldState state,CharacterTemplate template)
    {
        if(template.Job!=Job || state.ComboTrees.Count==0) return state;
        var trees=state.ComboTrees.ToDictionary();
        foreach(var (tree,chains) in state.ComboTrees)
        {
            var onBar=state.GetSkillTree(tree).Skills.Where(s=>s.Slot>=198).Select(s=>(ushort)s.Id);
            trees[tree]=Normalize(template,chains,onBar);
        }
        return state with { ComboTrees=trees };
    }

    internal static byte[] Packet(WorldState state,CharacterTemplate template,bool initialize)
    {
        using var w=new PacketWriter();
        w.Byte(initialize ? (byte)1 : (byte)0); w.Byte(2);
        for(byte tree=0;tree<2;tree++)
        {
            var skills=state.GetSkillTree(tree).Skills.Where(s=>s.Slot>=198).Select(s=>(ushort)s.Id);
            var chains=Normalize(template,state.ComboTrees.GetValueOrDefault(tree) ?? [],skills);
            w.Byte(tree); w.Byte((byte)chains.Length);
            foreach(var row in chains)
            {
                w.U16(row.Container); w.Byte((byte)row.Commands.Length);
                foreach(ushort id in row.Commands) w.U16(id);
            }
        }
        return w.ToArray();
    }
}

internal sealed partial class LocalStore
{
    internal LoadedCharacter UpdateCombos(LocalCharacter role,NativePvfResources resources,ComboEdit edit,bool resetExtension)
    {
        if(role.Job!=NativeComboSkills.Job || edit.Tree>1) throw new InvalidDataException("组合技能职业或技能树不匹配。");
        using var db=Open(); using var tx=db.BeginTransaction(deferred:false);
        var template=resources.Templates[role.Job];
        var owner=LoadCharacter(db,tx,role.AccountId,role.Id,template,resources.Archive);
        var state=owner.State;
        if(resetExtension)
        {
            var tree=state.GetSkillTree(edit.Tree);
            var slots=tree.Skills.ToDictionary(s=>(int)s.Slot);
            foreach(var skill in tree.Skills.Where(s=>s.Slot>=198).OrderBy(s=>s.Slot))
            {
                var definition=resources.Skills.Find(role.Job,skill.Id);
                if(definition==null) continue;
                var existing=slots.Values.FirstOrDefault(s=>s.Slot<198 && s.Id==skill.Id);
                int to=existing?.Slot ?? definition.FindFreeSlot(role.Job,slots.Keys.ToHashSet());
                if(to is <6 or >197) continue;
                if(existing==null || existing.Level<skill.Level) slots[to]=skill with { Slot=(byte)to };
                slots.Remove(skill.Slot);
            }
            tree=tree with {Skills=slots.Values.OrderBy(s=>s.Slot).ToArray()};
            state=state.MatchesSkillTree(edit.Tree) ? state with {Skills=tree.Skills} : state with {InactiveSkillTree=tree};
        }
        else state=NativeComboSkills.Set(state,template,edit);
        ValidateWorldState(role,state);
        SaveWorldDocument(db,tx,role.Id,state);
        tx.Commit();
        return owner with {State=state};
    }
}
