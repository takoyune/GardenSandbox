namespace PrivateServer.Battle;

/// <summary>
/// Deterministic simulation result containing the exact IBattleEngineEvent[] wire log.
/// </summary>
public sealed record BattleSimulationResult(
    object?[] Events,
    bool IsWin,
    int TurnsPlayed,
    long RemainingAllyHp,
    long RemainingEnemyHp);

/// <summary>
/// Pure, deterministic turn-based combat engine emitting MLGG IBattleEngineEvent arrays
/// matching extracted Api.dll Formatter::Serialize field orders.
/// </summary>
public static class BattleSimulator
{
    public const int OutcomeVictory = 1;
    public const int OutcomeDefeat = 2;
    private const long BasicSkillId = 1001L;

    private sealed class SimUnit
    {
        public required long PawnId { get; init; }
        public required BattleUnitSpec Spec { get; init; }
        public required long Hp { get; set; }
        public bool Alive => Hp > 0;
    }

    public static BattleSimulationResult Simulate(
        IReadOnlyList<BattleUnitSpec> allies,
        IReadOnlyList<BattleUnitSpec> enemies,
        int seed = 1337,
        int maxTurns = 30,
        string bgmAssetId = "15",
        string fieldConfigJson = "{\"FieldAssetId\":\"Simulation_General\",\"FieldVisualEffectsAssetIds\":[\"BattleDust\"]}")
    {
        var rng = new Random(seed);
        var units = new List<SimUnit>(allies.Count + enemies.Count);
        var pawns = new List<object?>(allies.Count + enemies.Count);
        var pawnSpawns = new List<object?>(allies.Count + enemies.Count);

        long nextPawnId = 1L;
        foreach (BattleUnitSpec spec in allies)
        {
            var unit = new SimUnit { PawnId = nextPawnId++, Spec = spec, Hp = Math.Max(1L, spec.MaxHp) };
            units.Add(unit);
            pawns.Add(BuildPawnMasterView(unit));
            pawnSpawns.Add(BuildPawnSpawnMasterView(unit.PawnId, unit.Spec.Team, waveNumber: 1));
        }

        foreach (BattleUnitSpec spec in enemies)
        {
            var unit = new SimUnit { PawnId = nextPawnId++, Spec = spec, Hp = Math.Max(1L, spec.MaxHp) };
            units.Add(unit);
            pawns.Add(BuildPawnMasterView(unit));
            pawnSpawns.Add(BuildPawnSpawnMasterView(unit.PawnId, unit.Spec.Team, waveNumber: 1));
        }

        object?[] masterDataView =
        {
            pawns.ToArray(),
            new object?[] { new object?[] { new object?[] { BasicSkillId }, "Attack", 1, 1, null } }, // SkillMasterView[5]
            Array.Empty<string>(),
            new object?[]
            {
                // SkillTargetGroupView[9]: [Id, CameraAssetId, MotionName, VfxAssetId, ShowExtraSkillVfx, SubsequentMotionName, MotionActionOverride, CutInAssetId, VoiceAssetId]
                new object?[] { new object?[] { BasicSkillId }, null, "Attack", null, false, null, null, null, null },
            },
            fieldConfigJson,
            Array.Empty<object?>(),
            bgmAssetId,
            1,
            pawnSpawns.ToArray(),
        };

        var events = new List<object?>();
        events.Add(new object?[] { 0, new object?[] { 1, masterDataView } }); // MasterDataUpdatedEvent (Tick=1)

        foreach (SimUnit u in units)
        {
            events.Add(new object?[] { 1, new object?[] { 2, BuildPawnView(u), null, "" } }); // PawnSpawnedEvent (Tick=2)
        }

        // Tag 15 emitted by live 1.0.81 server between PawnSpawned and WaveStarted
        events.Add(new object?[] { 15, new object?[] { 3 } });

        bool hasBoss = enemies.Any(e => e.Rarity >= 4);
        events.Add(new object?[] { 6, new object?[] { 4, 1, 1, hasBoss, 1 } }); // WaveStartedEvent team 1
        events.Add(new object?[] { 6, new object?[] { 4, 1, 1, hasBoss, 2 } }); // WaveStartedEvent team 2

        int tick = 10;
        int turnsPlayed = 0;

        for (int turn = 1; turn <= maxTurns; turn++)
        {
            if (!HasAlive(units, 1) || !HasAlive(units, 2)) break;
            turnsPlayed = turn;
            events.Add(new object?[] { 7, new object?[] { tick, turn, maxTurns } }); // TurnStartedEvent[3]
            tick += 5;

            List<SimUnit> order = units
                .Where(u => u.Alive)
                .OrderByDescending(u => u.Spec.Spd)
                .ThenBy(u => u.PawnId)
                .ToList();

            var acted = new List<long>(order.Count);

            for (int i = 0; i < order.Count; i++)
            {
                SimUnit actor = order[i];
                if (!actor.Alive) continue;

                int enemyTeam = actor.Spec.Team == 1 ? 2 : 1;
                List<SimUnit> targets = units.Where(u => u.Alive && u.Spec.Team == enemyTeam).ToList();
                if (targets.Count == 0) break;

                SimUnit target = targets[rng.Next(targets.Count)];
                object?[] currentPawnIdObj = { actor.PawnId };
                object?[] toAct = order.Skip(i).Where(u => u.Alive).Select(u => (object?)new object?[] { u.PawnId }).ToArray();
                object?[] actedObjs = acted.Select(id => (object?)new object?[] { id }).ToArray();

                events.Add(new object?[] { 4, new object?[] { tick, currentPawnIdObj, toAct, actedObjs } }); // ManeuverOrderUpdatedEvent
                object?[] actorView = BuildPawnView(actor);
                object?[] skillIdObj = { BasicSkillId };

                events.Add(new object?[] { 13, new object?[] { tick + 1, actorView, skillIdObj } }); // PawnPreparesSkillEvent
                events.Add(new object?[] { 5, new object?[] { tick + 3, actorView, skillIdObj, new object?[] { target.PawnId } } }); // PawnUsesSkillEvent

                bool isCrit = rng.NextDouble() < Math.Clamp(actor.Spec.CritRate, 0f, 1f);
                long dmg = ComputeDamage(actor.Spec.Atk, target.Spec.Def, isCrit, rng);
                target.Hp = Math.Max(0L, target.Hp - dmg);
                int flags = isCrit ? 1 : 0;

                object?[] targetAfterView = BuildPawnView(target);
                events.Add(new object?[]
                {
                    2, // PawnReceivedDamageEvent[9]
                    new object?[] { tick + 8, targetAfterView, dmg, flags, null, actorView, 1, 0L, null },
                });

                if (!target.Alive)
                {
                    events.Add(new object?[] { 3, new object?[] { tick + 9, targetAfterView } }); // PawnDiedEvent
                }

                acted.Add(actor.PawnId);
                tick += 15;
            }
        }

        long allyHp = units.Where(u => u.Spec.Team == 1).Sum(u => u.Hp);
        long enemyHp = units.Where(u => u.Spec.Team == 2).Sum(u => u.Hp);
        bool isWin = enemyHp == 0 || (allyHp > 0 && allyHp >= enemyHp);
        int outcome = isWin ? OutcomeVictory : OutcomeDefeat;

        events.Add(new object?[] { 8, new object?[] { tick + 10, outcome } }); // BattleEndedEvent
        return new BattleSimulationResult(events.ToArray(), isWin, turnsPlayed, allyHp, enemyHp);
    }

    private static bool HasAlive(List<SimUnit> units, int team) =>
        units.Any(u => u.Alive && u.Spec.Team == team);

    private static long ComputeDamage(long atk, long def, bool isCrit, Random rng)
    {
        double baseDmg = Math.Max(1.0, atk - def * 0.45);
        double variance = 0.90 + rng.NextDouble() * 0.20;
        double critMult = isCrit ? 1.50 : 1.00;
        return Math.Max(1L, (long)Math.Round(baseDmg * variance * critMult));
    }

    // PawnMasterView (arrayLen = 19)
    private static object?[] BuildPawnMasterView(SimUnit u) =>
        new object?[]
        {
            new object?[] { u.PawnId },
            new object?[] { u.Spec.Team, u.Spec.MasterId },
            u.Spec.Name,
            u.Spec.AssetId,
            u.Spec.Attribute,
            u.Spec.ModelAssetId,
            u.Spec.Team == 1 ? u.Spec.AssetId : null,
            new object?[] { u.Spec.Team, u.Spec.DataId },
            u.Spec.Level,
            0,
            u.Spec.ConfigurationJson,
            u.Spec.Type,
            u.Spec.Rarity,
            u.Spec.CombatPower,
            new object?[] { u.Spec.MaxHp, u.Spec.Atk, u.Spec.Def, u.Spec.Spd, u.Spec.CritRate },
            u.Spec.RoleType,
            u.Spec.BaseName,
            null,
            null,
        };

    // PawnSpawnMasterView (live 1.0.81 wire len = 4: [PawnId, Team, null, WaveNumber])
    private static object?[] BuildPawnSpawnMasterView(long pawnId, int team, int waveNumber) =>
        new object?[] { new object?[] { pawnId }, team, null, waveNumber };

    // PawnView (live 1.0.81 wire len = 11: Id, Team, Status[15], Location[3], Buffs, Debuffs, 5x null)
    private static object?[] BuildPawnView(SimUnit u)
    {
        // Valid 2x3 formation grid: pos 1..3 -> (row 1, col 1..3), pos 4..5 -> (row 2, col 1..2)
        int pos = Math.Max(1, u.Spec.Position);
        int row = pos <= 3 ? 1 : 2;
        int col = pos <= 3 ? pos : pos - 3;
        return new object?[]
        {
            new object?[] { u.PawnId },
            u.Spec.Team,
            new object?[] { u.Hp, u.Spec.MaxHp, 1, 1, 1, 1, 0.0f, 0, u.Spec.Atk, u.Spec.Def, u.Spec.Spd, u.Spec.CritRate, 0, 0, 0 },
            new object?[] { u.Spec.Team, row, col },
            0,
            0,
            null,
            null,
            null,
            null,
            null,
        };
    }
}
