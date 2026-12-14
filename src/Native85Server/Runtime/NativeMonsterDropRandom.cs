using System.Runtime.CompilerServices;
using Native85Server.Data;

namespace Native85Server.Runtime;

/// <summary>A native CGenerateRandomNumber instance with its own CMTRand array.</summary>
internal sealed class NativeMonsterGeneratorRandom
{
    private readonly NativeMt19937[] _streams;
    internal int StreamCount => _streams.Length;

    internal NativeMonsterGeneratorRandom(int streamCount, uint firstSeed, uint seedStep = 1)
    {
        if (streamCount is < 1 or > 32) throw new ArgumentOutOfRangeException(nameof(streamCount));
        _streams = Enumerable.Range(0, streamCount)
            .Select(index => new NativeMt19937(unchecked(firstSeed + (uint)index * seedStep))).ToArray();
    }

    internal uint Draw(int stream, uint inclusiveLimit)
    {
        if ((uint)stream >= (uint)_streams.Length) throw new ArgumentOutOfRangeException(nameof(stream));
        return _streams[stream].NextInclusive(inclusiveLimit);
    }
}

internal sealed record NativeMonsterDropRandomSuite(
    NativeMonsterGeneratorRandom Normal,
    NativeMonsterGeneratorRandom Hell,
    NativeMonsterGeneratorRandom Extra,
    uint NextGeneratorSeed)
{
    // CMonsterDrop's base owner is constructed before its embedded 2-stream
    // hell and 3-stream extra owners; each advances the native global seed
    // increment independently. Rate-table and upgrade MT owners are separate.
    internal static NativeMonsterDropRandomSuite Create(uint seedAtNormalOwner)
    {
        var normal = new NativeMonsterGeneratorRandom(3, seedAtNormalOwner);
        var hell = new NativeMonsterGeneratorRandom(2, unchecked(seedAtNormalOwner + 3));
        var extra = new NativeMonsterGeneratorRandom(3, unchecked(seedAtNormalOwner + 5));
        return new(normal, hell, extra, unchecked(seedAtNormalOwner + 8));
    }

    internal static NativeMonsterGeneratorRandom CreateOtherOwner(int streamCount, uint seedAtOwner)
        => new(streamCount, seedAtOwner);

    internal static NativeMonsterGeneratorRandom CreateRepeatedSeedOwner(int streamCount, uint seed)
        => new(streamCount, seed, 0);
}

/// <summary>Archive-scoped CItemGeneratorMgr owners, including the distinct
/// object generator and the one shared dungeon-specific drop generator.</summary>
internal sealed class NativeItemGeneratorRandomOwners
{
    private static readonly ConditionalWeakTable<NativePvfArchive, NativeItemGeneratorRandomOwners> Owners = new();
    internal NativeMonsterDropRandomSuite Monster { get; }
    internal NativeMonsterDropRandomSuite Object { get; }
    internal NativeMonsterGeneratorRandom MonsterItemRate { get; }
    internal NativeMonsterGeneratorRandom HellItemRate { get; private init; } = null!;
    internal NativeMonsterGeneratorRandom HellRandomOption { get; private init; } = null!;
    internal NativeMonsterGeneratorRandom MonsterRandomOption { get; }
    internal NativeMonsterGeneratorRandom MonsterUpgrade { get; }
    internal NativeMonsterGeneratorRandom ObjectItemRate { get; }
    internal NativeMonsterGeneratorRandom ObjectRandomOption { get; }
    internal NativeMonsterGeneratorRandom ObjectUpgrade { get; }
    internal NativeMonsterGeneratorRandom World { get; }
    internal NativeMonsterGeneratorRandom PcWorld { get; private init; } = null!;
    internal NativeMonsterGeneratorRandom PcWorld2 { get; private init; } = null!;
    internal NativeMonsterGeneratorRandom Dungeon { get; }
    internal NativeRewardRandom ClearCards { get; }

    internal static NativeItemGeneratorRandomOwners For(NativePvfArchive archive)
        => Owners.GetValue(archive, _ => Create(unchecked((uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds())));

    internal static NativeItemGeneratorRandomOwners Create(uint normalOwnerSeed)
    {
        var monster = NativeMonsterDropRandomSuite.Create(normalOwnerSeed);
        var objectDrop = NativeMonsterDropRandomSuite.Create(monster.NextGeneratorSeed);
        uint clearRewardSeed = objectDrop.NextGeneratorSeed;
        return new(monster, objectDrop,
            NativeMonsterDropRandomSuite.CreateOtherOwner(1, unchecked(normalOwnerSeed + 0x101)),
            NativeMonsterDropRandomSuite.CreateRepeatedSeedOwner(13, unchecked(normalOwnerSeed + 0x201)),
            NativeMonsterDropRandomSuite.CreateOtherOwner(1, unchecked(normalOwnerSeed + 0x301)),
            NativeMonsterDropRandomSuite.CreateOtherOwner(1, unchecked(normalOwnerSeed + 0x401)),
            NativeMonsterDropRandomSuite.CreateRepeatedSeedOwner(13, unchecked(normalOwnerSeed + 0x501)),
            NativeMonsterDropRandomSuite.CreateOtherOwner(1, unchecked(normalOwnerSeed + 0x601)),
            NativeMonsterDropRandomSuite.CreateOtherOwner(2, unchecked(clearRewardSeed + 5)),
            NativeMonsterDropRandomSuite.CreateOtherOwner(2, unchecked(clearRewardSeed + 7)),
            new NativeRewardRandom(clearRewardSeed, normalOwnerSeed))
        {
            HellItemRate = NativeMonsterDropRandomSuite.CreateOtherOwner(1, normalOwnerSeed),
            PcWorld = NativeMonsterDropRandomSuite.CreateOtherOwner(2,unchecked(clearRewardSeed+9)),
            PcWorld2 = NativeMonsterDropRandomSuite.CreateOtherOwner(2,unchecked(clearRewardSeed+11)),
            HellRandomOption = NativeMonsterDropRandomSuite.CreateRepeatedSeedOwner(13, normalOwnerSeed)
        };
    }

    private NativeItemGeneratorRandomOwners(NativeMonsterDropRandomSuite monster,
        NativeMonsterDropRandomSuite objectDrop, NativeMonsterGeneratorRandom monsterItemRate,
        NativeMonsterGeneratorRandom monsterRandomOption, NativeMonsterGeneratorRandom monsterUpgrade,
        NativeMonsterGeneratorRandom objectItemRate, NativeMonsterGeneratorRandom objectRandomOption,
        NativeMonsterGeneratorRandom objectUpgrade, NativeMonsterGeneratorRandom world,
        NativeMonsterGeneratorRandom dungeon, NativeRewardRandom clearCards)
    {
        Monster = monster; Object = objectDrop;
        MonsterItemRate = monsterItemRate; MonsterRandomOption = monsterRandomOption;
        MonsterUpgrade = monsterUpgrade; ObjectItemRate = objectItemRate;
        ObjectRandomOption = objectRandomOption; ObjectUpgrade = objectUpgrade;
        World = world; Dungeon = dungeon;
        ClearCards = clearCards;
    }
}
