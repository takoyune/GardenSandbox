using PrivateServer.Battle;
using Xunit;

namespace PrivateServer.Tests;

public sealed class BattleSimulatorTests
{
    private static BattleUnitSpec MakeUnit(long id, int team, int pos, long hp, long atk, long def, long spd, int rarity = 3) =>
        new(
            MasterId: id,
            DataId: id,
            Name: $"Unit{id}",
            BaseName: $"Unit{id}",
            AssetId: team == 1 ? id.ToString() : "e112103",
            ModelAssetId: team == 1 ? id.ToString() : "e112103",
            Team: team,
            Position: pos,
            Level: 10,
            Rarity: rarity,
            Attribute: 3,
            RoleType: 1,
            CombatPower: 5000,
            MaxHp: hp,
            Atk: atk,
            Def: def,
            Spd: spd,
            CritRate: 0.15f,
            ConfigurationJson: null,
            Type: 1);

    [Fact]
    public void Simulate_IsDeterministic_ForSameSeed()
    {
        BattleUnitSpec[] allies = { MakeUnit(100201, 1, 1, 2000, 600, 200, 400) };
        BattleUnitSpec[] enemies = { MakeUnit(112130152, 2, 1, 1800, 400, 150, 250, rarity: 1) };

        BattleSimulationResult a = BattleSimulator.Simulate(allies, enemies, seed: 42);
        BattleSimulationResult b = BattleSimulator.Simulate(allies, enemies, seed: 42);

        Assert.Equal(a.IsWin, b.IsWin);
        Assert.Equal(a.TurnsPlayed, b.TurnsPlayed);
        Assert.Equal(a.RemainingAllyHp, b.RemainingAllyHp);
        Assert.Equal(a.RemainingEnemyHp, b.RemainingEnemyHp);
        Assert.Equal(a.Events.Length, b.Events.Length);
    }

    [Fact]
    public void Simulate_EmitsSchemaExactEventArrayLengths_AndEndsWithBattleEnded()
    {
        BattleUnitSpec[] allies = { MakeUnit(100201, 1, 1, 3000, 900, 200, 500) };
        BattleUnitSpec[] enemies = { MakeUnit(112130152, 2, 1, 400, 100, 50, 200, rarity: 1) };

        BattleSimulationResult res = BattleSimulator.Simulate(allies, enemies, seed: 123);

        Assert.True(res.IsWin);
        Assert.True(res.TurnsPlayed >= 1);

        // First event = MasterDataUpdatedEvent [0, [0, MasterDataView[9]]]
        object?[] first = Assert.IsType<object?[]>(res.Events[0]);
        Assert.Equal(0, first[0]);
        object?[] mdPayload = Assert.IsType<object?[]>(first[1]);
        object?[] mdView = Assert.IsType<object?[]>(mdPayload[1]);
        Assert.Equal(9, mdView.Length);

        object?[] pawns = Assert.IsType<object?[]>(mdView[0]);
        Assert.Equal(19, Assert.IsType<object?[]>(pawns[0]).Length); // PawnMasterView[19]

        object?[] skills = Assert.IsType<object?[]>(mdView[1]);
        Assert.Equal(5, Assert.IsType<object?[]>(skills[0]).Length); // SkillMasterView[5]

        object?[] spawns = Assert.IsType<object?[]>(mdView[8]);
        Assert.Equal(3, Assert.IsType<object?[]>(spawns[0]).Length); // PawnSpawnMasterView[3]

        // PawnSpawnedEvent -> PawnView[8]
        object?[] spawned = Assert.IsType<object?[]>(res.Events[1]);
        Assert.Equal(1, spawned[0]);
        object?[] spawnPayload = Assert.IsType<object?[]>(spawned[1]);
        Assert.Equal(8, Assert.IsType<object?[]>(spawnPayload[1]).Length);

        // Contains TurnStartedEvent[3], PawnsAreTargetedEvent[7], PawnUsesSkillEvent, PawnReceivedDamageEvent[9], PawnDiedEvent
        int[] tags = res.Events.Select(e => (int)((object?[])e!)[0]!).ToArray();
        Assert.Contains(6, tags); // WaveStarted
        Assert.Contains(7, tags); // TurnStarted
        Assert.Contains(4, tags); // ManeuverOrderUpdated
        Assert.Contains(13, tags); // PawnPreparesSkill
        Assert.Contains(14, tags); // PawnsAreTargeted
        Assert.Contains(5, tags); // PawnUsesSkill
        Assert.Contains(2, tags); // PawnReceivedDamage
        Assert.Contains(3, tags); // PawnDied
        Assert.Equal(8, tags[^1]); // BattleEnded last

        object?[] turnEv = res.Events.Cast<object?[]>().First(e => (int)e[0]! == 7);
        Assert.Equal(3, Assert.IsType<object?[]>(turnEv[1]).Length);

        object?[] targetEv = res.Events.Cast<object?[]>().First(e => (int)e[0]! == 14);
        object?[] tPayload = Assert.IsType<object?[]>(targetEv[1]);
        Assert.Equal(7, tPayload.Length);
        object?[] targets = Assert.IsType<object?[]>(tPayload[2]);
        object?[] interceptorPair = Assert.IsType<object?[]>(targets[0]);
        Assert.Equal(2, interceptorPair.Length); // PawnViewAndInterceptor[2]
        Assert.Equal(8, Assert.IsType<object?[]>(interceptorPair[0]).Length); // PawnView[8]
        Assert.Single(Assert.IsType<object?[]>(tPayload[3])); // SkillTargetGroupId[1]

        object?[] maneuverEv = res.Events.Cast<object?[]>().First(e => (int)e[0]! == 4);
        object?[] mPayload = Assert.IsType<object?[]>(maneuverEv[1]);
        Assert.Single(Assert.IsType<object?[]>(mPayload[1])); // CurrentPawnId = PawnId[1]
        object?[] pawnsToAct = Assert.IsType<object?[]>(mPayload[2]);
        Assert.All(pawnsToAct, item => Assert.Single(Assert.IsType<object?[]>(item))); // PawnId[]
    }

    [Fact]
    public void Simulate_ReturnsDefeat_WhenEnemyOverwhelmsAlly()
    {
        BattleUnitSpec[] allies = { MakeUnit(100201, 1, 1, 100, 10, 0, 100) };
        BattleUnitSpec[] enemies = { MakeUnit(169131405, 2, 1, 50000, 5000, 1000, 900, rarity: 5) };

        BattleSimulationResult res = BattleSimulator.Simulate(allies, enemies, seed: 7);

        Assert.False(res.IsWin);
        Assert.Equal(0L, res.RemainingAllyHp);
        object?[] last = Assert.IsType<object?[]>(res.Events[^1]);
        object?[] payload = Assert.IsType<object?[]>(last[1]);
        Assert.Equal(BattleSimulator.OutcomeDefeat, payload[1]);
    }
}
