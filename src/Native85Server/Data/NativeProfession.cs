namespace Native85Server.Data;

internal sealed partial class LocalStore
{
    internal (byte Error, LoadedCharacter? Owner) ServiceDisjointMachine(LocalCharacter role,NativePvfResources resources,bool upgrade)
    {
        lock (_gate)
        {
            using var db = Open(); using var tx = db.BeginTransaction(deferred:false);
            var owner = LoadCharacter(db,tx,role.AccountId,role.Id,resources.Templates[role.Job],resources.Archive);
            var state = owner.State;
            var rules = resources.ExpertJobs;
            int grade = state.DisjointGrade;
            if (state.ExpertJobType != 3 || (uint)grade >= rules.MachineRepairs.Count) return (19,null);
            var repair = rules.MachineRepairs[grade];
            int cost, endurance;
            if (upgrade)
            {
                grade++;
                if (grade >= rules.MachineRepairs.Count || grade >= rules.Level(role.Level,3,state.ExpertJobExperience)
                    || rules.RequiredCharacterLevel(grade+1) is not int minimum) return (19,null);
                if (role.Level < minimum) return (14,null);
                cost = grade < rules.MachineUpgrades.Count ? rules.MachineUpgrades[grade] : 0;
                if (cost <= 0 || state.Money < cost) return (22,null);
                endurance = rules.MachineRepairs[grade].Maximum;
            }
            else
            {
                int current = Math.Min(state.DisjointEndurance,repair.Maximum);
                cost = repair.FullRepair - (int)((long)current*repair.FullRepair/repair.Maximum);
                endurance = repair.Maximum;
                if (cost > state.Money)
                {
                    int unit = repair.FullRepair/repair.Maximum;
                    if (unit <= 0) return (22,null);
                    cost = state.Money - state.Money%unit;
                    endurance = current + cost/unit;
                }
                if (endurance <= 0) return (22,null);
            }
            var updated = state with { Money = state.Money-cost, DisjointGrade=grade, DisjointEndurance=endurance };
            ValidateWorldState(role,updated); SaveWorldDocument(db,tx,role.Id,updated); tx.Commit();
            return (0,owner with { State=updated });
        }
    }

    internal (byte Error, LoadedCharacter? Owner) GiveUpProfession(LocalCharacter role,NativePvfResources resources)
    {
        lock (_gate)
        {
            using var db = Open(); using var tx = db.BeginTransaction(deferred:false);
            var owner = LoadCharacter(db,tx,role.AccountId,role.Id,resources.Templates[role.Job],resources.Archive);
            var state = owner.State;
            int type = state.ExpertJobType;
            if (type == 0) return (8,null);
            var costs = resources.ExpertJobs.GiveupCosts(type);
            if (state.ExpertGiveups >= costs.Length) return (1,null);
            int cost = costs[state.ExpertGiveups];
            if (state.Money < cost) return (21,null);
            var clear = state.ClearedQuests.ToArray();
            foreach (int quest in resources.ExpertJobs.ClearQuests(type))
            {
                if ((uint)quest >= clear.Length || clear[quest] != 1) return (8,null);
                clear[quest] = 0;
            }
            var updated = NativeCharacterSkillGrants.For(resources.Archive).SetProfession(role,state,0) with
            { Money = state.Money-cost, ClearedQuests = clear, ExpertGiveups = (byte)Math.Min(state.ExpertGiveups+1,costs.Length-1) };
            ValidateWorldState(role,updated);
            SaveWorldDocument(db,tx,role.Id,updated);
            tx.Commit();
            return (0,owner with { State = updated });
        }
    }
}
