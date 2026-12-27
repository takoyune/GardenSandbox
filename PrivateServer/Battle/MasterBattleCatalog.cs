using PrivateServer.Endpoints;

namespace PrivateServer.Battle;

/// <summary>
/// Real battle stats and metadata for a single ally or enemy unit.
/// </summary>
public sealed record BattleUnitSpec(
    long MasterId,
    long DataId,
    string Name,
    string BaseName,
    string AssetId,
    string ModelAssetId,
    int Team,
    int Position,
    int Level,
    int Rarity,
    int Attribute,
    int RoleType,
    int CombatPower,
    long MaxHp,
    long Atk,
    long Def,
    long Spd,
    float CritRate,
    string? ConfigurationJson,
    int Type);

/// <summary>
/// Stage specification resolved from master_data.bin (Mtag 71 -> 79 -> 77).
/// </summary>
public sealed record BattleStageSpec(
    long QuestId,
    string Name,
    long EnemyPartyId,
    int RecommendedPower,
    IReadOnlyList<BattleUnitSpec> Enemies,
    long LocationMasterId = 0L,
    int Sequence = 0,
    string BgmAssetId = "15",
    long ChapterMasterId = 0L);

/// <summary>
/// Indexes Mtag 53 (CharacterMaster), 71 (QuestMaster), 77 (EnemyMaster), and 79 (EnemyPartyMaster)
/// from master_data.bin so offline battles use real enemies and stats.
/// </summary>
public sealed class MasterBattleCatalog
{
    public sealed record CharStatRow(
        long CharacterMasterId,
        string CardTitle,
        int Attribute,
        int Rarity,
        string AssetId,
        long MinHp,
        long MaxHp,
        long MinAtk,
        long MaxAtk,
        long MinDef,
        long MaxDef,
        long MinSpd,
        long MaxSpd,
        float CritRate);

    private sealed record EnemyRow(
        long EnemyMasterId,
        string Name,
        int Rarity,
        int Attribute,
        long BaseHp,
        long HpGrowth,
        long BaseAtk,
        long AtkGrowth,
        long BaseDef,
        long DefGrowth,
        long BaseSpd,
        long SpdGrowth,
        float CritRate,
        string AssetId,
        string ModelAssetId,
        int CombatPower,
        int RoleType,
        string? ConfigurationJson);

    private sealed record QuestRow(long QuestId, string Name, long EnemyPartyId);

    private sealed record LocationNodeRow(long LocationMasterId, int Sequence, string BgmAssetId, long ChapterMasterId);

    private sealed record EnemyPartyRow(long PartyId, int Power, List<(long EnemyId, int Level)> Slots);

    private readonly Dictionary<long, CharStatRow> _chars = new();
    private readonly Dictionary<long, QuestRow> _quests = new();
    private readonly Dictionary<long, LocationNodeRow> _nodeByQuestId = new();
    private readonly Dictionary<long, LocationNodeRow> _nodeByEpisodeId = new();
    private readonly Dictionary<long, int> _maxSeqByLocationId = new();
    private readonly Dictionary<long, EnemyRow> _enemies = new();
    private readonly Dictionary<long, EnemyPartyRow> _enemyParties = new();

    public int QuestCount => _quests.Count;
    public int EnemyCount => _enemies.Count;

    public static MasterBattleCatalog FromObjects(IEnumerable<object?> objects)
    {
        var catalog = new MasterBattleCatalog();
        foreach (object? obj in objects)
        {
            object?[] pair = MsgPackResults.ToArray(obj);
            if (pair.Length < 2) continue;
            int? tag = MsgPackResults.ToNullableInt(pair[0]);
            object?[] row = MsgPackResults.ToArray(pair[1]);
            if (row.Length == 0) continue;

            switch (tag)
            {
                case 53:
                    catalog.IndexCharRow(row);
                    break;
                case 71:
                    catalog.IndexQuestRow(row);
                    break;
                case 73:
                    catalog.IndexLocationNodeRow(row);
                    break;
                case 77:
                    catalog.IndexEnemyRow(row);
                    break;
                case 79:
                    catalog.IndexEnemyPartyRow(row);
                    break;
            }
        }

        return catalog;
    }

    public CharStatRow? GetCharacterStats(long characterMasterId) =>
        _chars.TryGetValue(characterMasterId, out CharStatRow? row) ? row : null;

    public int GetMaxSequence(long locationId) =>
        _maxSeqByLocationId.TryGetValue(locationId, out int seq) ? seq : 0;

    public (long LocationMasterId, int Sequence)? GetLocationNodeForEpisode(long episodeId, long? locationId = null)
    {
        if (!_nodeByEpisodeId.TryGetValue(episodeId, out LocationNodeRow? node))
        {
            return null;
        }

        if (locationId is long lid && lid > 0 && node.LocationMasterId != lid)
        {
            return null;
        }

        return (node.LocationMasterId, node.Sequence);
    }

    public IReadOnlyList<BattleUnitSpec> PickMazeEnemies(int floorLevel, bool isBoss, int seed)
    {
        if (_enemies.Count == 0)
        {
            return Array.Empty<BattleUnitSpec>();
        }

        var rng = new Random(seed);
        List<EnemyRow> pool = _enemies.Values
            .Where(e => !string.IsNullOrWhiteSpace(e.AssetId) && e.AssetId.StartsWith("e", StringComparison.OrdinalIgnoreCase))
            .Where(e => isBoss ? e.Rarity >= 4 : e.Rarity <= 3)
            .ToList();
        if (pool.Count == 0)
        {
            pool = _enemies.Values.ToList();
        }

        int count = isBoss ? 3 : 5;
        int lv = Math.Max(1, floorLevel);
        var result = new List<BattleUnitSpec>(count);
        for (int i = 0; i < count; i++)
        {
            EnemyRow e = pool[rng.Next(pool.Count)];
            long hp = Math.Max(300L, e.BaseHp + e.HpGrowth * (lv - 1));
            long atk = Math.Max(40L, e.BaseAtk + e.AtkGrowth * (lv - 1));
            long def = Math.Max(10L, e.BaseDef + e.DefGrowth * (lv - 1));
            long spd = Math.Max(100L, e.BaseSpd + e.SpdGrowth * (lv - 1));
            result.Add(new BattleUnitSpec(
                MasterId: e.EnemyMasterId,
                DataId: e.EnemyMasterId,
                Name: e.Name,
                BaseName: e.Name,
                AssetId: e.AssetId,
                ModelAssetId: e.ModelAssetId,
                Team: 2,
                Position: i + 1,
                Level: lv,
                Rarity: isBoss && i == 0 ? Math.Max(4, e.Rarity) : e.Rarity,
                Attribute: e.Attribute,
                RoleType: e.RoleType,
                CombatPower: Math.Max(1000, e.CombatPower),
                MaxHp: hp,
                Atk: atk,
                Def: def,
                Spd: spd,
                CritRate: e.CritRate > 0f ? e.CritRate : 0.12f,
                ConfigurationJson: e.ConfigurationJson,
                Type: 2));
        }

        return result;
    }

    public BattleStageSpec? GetStage(long questId)
    {
        if (!_quests.TryGetValue(questId, out QuestRow? quest) ||
            !_enemyParties.TryGetValue(quest.EnemyPartyId, out EnemyPartyRow? party))
        {
            return null;
        }

        var enemies = new List<BattleUnitSpec>(party.Slots.Count);
        for (int i = 0; i < party.Slots.Count; i++)
        {
            (long enemyId, int level) = party.Slots[i];
            if (!_enemies.TryGetValue(enemyId, out EnemyRow? e)) continue;
            int lv = Math.Max(1, level);
            long hp = Math.Max(100L, e.BaseHp + e.HpGrowth * (lv - 1));
            long atk = Math.Max(10L, e.BaseAtk + e.AtkGrowth * (lv - 1));
            long def = Math.Max(0L, e.BaseDef + e.DefGrowth * (lv - 1));
            long spd = Math.Max(1L, e.BaseSpd + e.SpdGrowth * (lv - 1));
            enemies.Add(new BattleUnitSpec(
                MasterId: e.EnemyMasterId,
                DataId: e.EnemyMasterId,
                Name: e.Name,
                BaseName: e.Name,
                AssetId: e.AssetId,
                ModelAssetId: e.ModelAssetId,
                Team: 2,
                Position: i + 1,
                Level: lv,
                Rarity: e.Rarity,
                Attribute: e.Attribute,
                RoleType: e.RoleType,
                CombatPower: Math.Max(1, e.CombatPower),
                MaxHp: hp,
                Atk: atk,
                Def: def,
                Spd: spd,
                CritRate: e.CritRate > 0f ? e.CritRate : 0.12f,
                ConfigurationJson: e.ConfigurationJson,
                Type: 2));
        }

        _nodeByQuestId.TryGetValue(quest.QuestId, out LocationNodeRow? node);
        return enemies.Count == 0
            ? null
            : new BattleStageSpec(
                quest.QuestId,
                quest.Name,
                quest.EnemyPartyId,
                party.Power,
                enemies,
                node?.LocationMasterId ?? 0L,
                node?.Sequence ?? 0,
                string.IsNullOrWhiteSpace(node?.BgmAssetId) ? "15" : node!.BgmAssetId,
                node?.ChapterMasterId ?? 0L);
    }

    private void IndexCharRow(object?[] row)
    {
        if (row.Length < 27) return;
        long? id = MsgPackResults.ToNullableLong(row[0]);
        if (id is null) return;
        _chars[id.Value] = new CharStatRow(
            CharacterMasterId: id.Value,
            CardTitle: row[3]?.ToString() ?? id.Value.ToString(),
            Attribute: MsgPackResults.ToNullableInt(row[5]) ?? 1,
            Rarity: MsgPackResults.ToNullableInt(row[6]) ?? 2,
            AssetId: row[8]?.ToString() ?? id.Value.ToString(),
            MinHp: MsgPackResults.ToNullableLong(row[18]) ?? 1000L,
            MaxHp: MsgPackResults.ToNullableLong(row[19]) ?? 10000L,
            MinAtk: MsgPackResults.ToNullableLong(row[20]) ?? 500L,
            MaxAtk: MsgPackResults.ToNullableLong(row[21]) ?? 5000L,
            MinDef: MsgPackResults.ToNullableLong(row[22]) ?? 200L,
            MaxDef: MsgPackResults.ToNullableLong(row[23]) ?? 2000L,
            MinSpd: MsgPackResults.ToNullableLong(row[24]) ?? 300L,
            MaxSpd: MsgPackResults.ToNullableLong(row[25]) ?? 600L,
            CritRate: ToFloat(row[26], 0.15f));
    }

    private void IndexQuestRow(object?[] row)
    {
        if (row.Length < 3) return;
        long? questId = MsgPackResults.ToNullableLong(row[0]);
        long? partyId = MsgPackResults.ToNullableLong(row[2]);
        if (questId is null || partyId is null) return;
        _quests[questId.Value] = new QuestRow(questId.Value, row[1]?.ToString() ?? questId.Value.ToString(), partyId.Value);
    }

    private void IndexLocationNodeRow(object?[] row)
    {
        if (row.Length < 10) return;
        long? locationId = MsgPackResults.ToNullableLong(row[1]);
        int? sequence = MsgPackResults.ToNullableInt(row[3]);
        long? chapterId = MsgPackResults.ToNullableLong(row[8]);
        long? questId = MsgPackResults.ToNullableLong(row[9]);
        long? episodeId = row.Length > 10 ? MsgPackResults.ToNullableLong(row[10]) : null;
        if (locationId is null || sequence is null) return;
        string bgm = row.Length > 24 && !string.IsNullOrWhiteSpace(row[24]?.ToString())
            ? row[24]!.ToString()!
            : "15";
        var node = new LocationNodeRow(locationId.Value, sequence.Value, bgm, chapterId ?? 0L);
        if (!_maxSeqByLocationId.TryGetValue(locationId.Value, out int curMax) || sequence.Value > curMax)
        {
            _maxSeqByLocationId[locationId.Value] = sequence.Value;
        }
        if (questId is long qid && qid > 0)
        {
            _nodeByQuestId[qid] = node;
        }

        if (episodeId is long eid && eid > 0)
        {
            _nodeByEpisodeId[eid] = node;
        }
    }

    private void IndexEnemyRow(object?[] row)
    {
        if (row.Length < 28) return;
        long? id = MsgPackResults.ToNullableLong(row[0]);
        if (id is null) return;
        _enemies[id.Value] = new EnemyRow(
            EnemyMasterId: id.Value,
            Name: row[1]?.ToString() ?? $"Enemy {id.Value}",
            Rarity: MsgPackResults.ToNullableInt(row[2]) ?? 1,
            Attribute: MsgPackResults.ToNullableInt(row[3]) ?? 1,
            BaseHp: MsgPackResults.ToNullableLong(row[17]) ?? 500L,
            HpGrowth: MsgPackResults.ToNullableLong(row[18]) ?? 0L,
            BaseAtk: MsgPackResults.ToNullableLong(row[19]) ?? 200L,
            AtkGrowth: MsgPackResults.ToNullableLong(row[20]) ?? 0L,
            BaseDef: MsgPackResults.ToNullableLong(row[21]) ?? 100L,
            DefGrowth: MsgPackResults.ToNullableLong(row[22]) ?? 0L,
            BaseSpd: MsgPackResults.ToNullableLong(row[23]) ?? 200L,
            SpdGrowth: MsgPackResults.ToNullableLong(row[24]) ?? 0L,
            CritRate: ToFloat(row[25], 0.12f),
            AssetId: row[26]?.ToString() ?? "e112103",
            ModelAssetId: row[27]?.ToString() ?? "e112103",
            CombatPower: row.Length > 28 ? (MsgPackResults.ToNullableInt(row[28]) ?? 1000) : 1000,
            RoleType: row.Length > 29 ? (MsgPackResults.ToNullableInt(row[29]) ?? 1) : 1,
            ConfigurationJson: row.Length > 31 ? row[31]?.ToString() : null);
    }

    private void IndexEnemyPartyRow(object?[] row)
    {
        if (row.Length < 4) return;
        long? partyId = MsgPackResults.ToNullableLong(row[0]);
        if (partyId is null) return;
        int power = MsgPackResults.ToNullableInt(row[1]) ?? 0;
        var slots = new List<(long EnemyId, int Level)>();
        for (int i = 2; i + 1 < row.Length; i += 2)
        {
            long? eid = MsgPackResults.ToNullableLong(row[i]);
            int? lv = MsgPackResults.ToNullableInt(row[i + 1]);
            if (eid is long id && id > 0)
            {
                slots.Add((id, lv ?? 1));
            }
        }

        _enemyParties[partyId.Value] = new EnemyPartyRow(partyId.Value, power, slots);
    }

    private static float ToFloat(object? value, float fallback) => value switch
    {
        float f => f,
        double d => (float)d,
        int i => i,
        long l => l,
        _ => fallback,
    };
}
