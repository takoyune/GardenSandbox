using System.Text.Json;
using System.Text.Json.Nodes;
using PrivateServer.Battle;
using PrivateServer.Codec;

namespace PrivateServer.State;

/// <summary>
/// Thread-safe JSON persistence for the local private server profile (private_save.json).
/// </summary>
public sealed class SaveStore
{
    public const int UserObjectTag = 0;
    public const int EpisodeObjectTag = 7;
    public const int SceneBranchObjectTag = 11;
    public const int CurrencyObjectTag = 26;
    public const int CharacterObjectTag = 40;
    public const int CharacterBaseObjectTag = 119;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    private static readonly string[] SensitiveKeys =
    {
        "AccessToken",
        "Token",
        "RefreshToken",
        "GuestUpgradeToken",
        "GameAccountId",
        "DeviceId",
        "SasToken",
        "Authorization",
        "Bearer",
        "Secret",
        "Password",
    };

    private readonly string _savePath;
    private readonly object _sync = new();
    private readonly Dictionary<long, List<long>> _gachaDetailsByGachaId = new();
    private readonly Dictionary<long, int> _gachaRollCountByDetailId = new();
    private readonly Dictionary<long, List<(long CharacterMasterId, float Probability)>> _selectableWishByDetailId = new();
    private readonly Dictionary<long, (string Title, int EffectType)> _moduleGearMasters = new();
    private readonly List<(long EffectId, long GearMasterId, float EffectValue, int Rank)> _moduleGearEffects = new();
    private readonly Dictionary<long, (long EffectId, long GearMasterId, float EffectValue, int Rank)> _moduleGearEffectById = new();
    private readonly Dictionary<long, (long ExchangeMasterId, int ThingType, long ThingId, int ThingQuantity)> _exchangeThingsById = new();
    private readonly Dictionary<long, string> _mazeBackgroundById = new();
    private readonly Dictionary<int, string> _mazeRouteAssetByType = new();
    private readonly Dictionary<long, string> _charBaseNameById = new();
    private readonly Dictionary<long, (long BaseId, string CardTitle)> _charMasterInfoById = new();
    private readonly List<(long Id, string Name, string Description, string AssetId, int Rarity)> _mazeRelics = new();
    private readonly Dictionary<long, List<(int Order, long EffectMasterId, long ItemMasterId, bool IsLocked, string Title, int EffectType, float EffectValue, int Rank)>> _pendingModuleGears = new();
    private readonly Dictionary<long, long> _episodeChapterByEpisodeId = new();
    private readonly List<(long RouteAChapterId, long RouteBChapterId, string ChapterLabel, string RouteATitle, string RouteARouteName, string RouteBTitle, string RouteBRouteName)> _routePairs = new();
    private readonly Dictionary<long, (long RouteAChapterId, long RouteBSceneId)> _routeASceneToRouteBScene = new();
    private MasterBattleCatalog _battleCatalog = MasterBattleCatalog.FromObjects(Array.Empty<object?>());
    private HashSet<long> _validCharacterSkillMasterIds = new();
    private HashSet<long> _validSpotCharacterMasterIds = new();
    private HashSet<long> _validTalkMasterIds = new();
    private HashSet<long> _validSnsTimelineMasterIds = new();
    private SaveProfile _profile;

    public const int SnsPostBranchSelectionObjectTag = 92;
    public const int SnsTimelineObjectTag = 93;
    public const int TalkObjectTag = 96;

    public SaveStore(string savePath, string? masterDataPath = null)
    {
        if (string.IsNullOrWhiteSpace(savePath))
        {
            throw new ArgumentException("Save path must not be empty.", nameof(savePath));
        }

        _savePath = Path.GetFullPath(savePath);
        _profile = LoadOrSeed(masterDataPath);
    }

    /// <summary>
    /// Return a defensive copy of the current save profile.
    /// </summary>
    public SaveProfile GetProfile()
    {
        lock (_sync)
        {
            return _profile.Clone();
        }
    }

    /// <summary>
    /// Return read-only gacha detail IDs and wish-selectable characters hydrated from master_data.bin and SaveProfile.
    /// </summary>
    public (IReadOnlyList<long> DetailMasterIds, IReadOnlyList<(long CharacterMasterId, float Probability)> SelectableCharacters)
        GetGachaWishListLookup(long gachaMasterId)
    {
        lock (_sync)
        {
            List<long> detailIds = _gachaDetailsByGachaId.TryGetValue(gachaMasterId, out List<long>? foundDetails) && foundDetails.Count > 0
                ? new List<long>(foundDetails)
                : new List<long> { gachaMasterId * 10L + 1L };

            var selectable = new List<(long CharacterMasterId, float Probability)>();
            var seenChars = new HashSet<long>();
            foreach (long detailId in detailIds)
            {
                if (_selectableWishByDetailId.TryGetValue(detailId, out List<(long CharacterMasterId, float Probability)>? entries))
                {
                    foreach ((long charId, float prob) in entries)
                    {
                        if (seenChars.Add(charId))
                        {
                            selectable.Add((charId, prob));
                        }
                    }
                }
            }

            if (selectable.Count == 0 && _profile.Characters.Count > 0)
            {
                List<CharacterRecord> preferred = _profile.Characters.Where(c => c.Rarity >= 3).ToList();
                IReadOnlyList<CharacterRecord> source = preferred.Count > 0 ? preferred : _profile.Characters;
                float prob = 1.0f / source.Count;
                foreach (CharacterRecord ch in source.OrderBy(c => c.CharacterMasterId))
                {
                    if (seenChars.Add(ch.CharacterMasterId))
                    {
                        selectable.Add((ch.CharacterMasterId, prob));
                    }
                }
            }

            return (detailIds, selectable);
        }
    }

    /// <summary>
    /// Return expected pull count (1 or 10) for a GachaDetailMasterId, defaulting to 10.
    /// </summary>
    public int GetGachaRollCount(long gachaDetailMasterId)
    {
        lock (_sync)
        {
            return _gachaRollCountByDetailId.TryGetValue(gachaDetailMasterId, out int cnt) && cnt > 0
                ? cnt
                : 10;
        }
    }

    /// <summary>
    /// Apply a thread-safe mutation to the persisted <see cref="SaveProfile"/> and flush to disk.
    /// </summary>
    public T UpdateProfile<T>(Func<SaveProfile, T> mutator)
    {
        ArgumentNullException.ThrowIfNull(mutator);
        lock (_sync)
        {
            T result = mutator(_profile);
            SaveToDiskLocked();
            return result;
        }
    }

    /// <summary>
    /// Build the list of [tag, payload] IDataObject entries for GET /api/data/user.
    /// </summary>
    public List<object?[]> GetUserDataObjects()
    {
        lock (_sync)
        {
            UserProfile u = _profile.User;
            CurrencyProfile c = _profile.Currency;
            DateTimeOffset nowUtc = DateTimeOffset.UtcNow;

            var objects = new List<object?[]>(256);

            // User (tag 0): 13-element positional array
            AddTagged(objects, UserObjectTag,
                u.Id,
                u.Name,
                u.Comment,
                u.PlayerRank,
                u.RankPoint,
                u.VipRank,
                u.FriendMemoryMasterId,
                u.TrophyMasterId,
                u.Code,
                u.IsTutorialCompleted,
                u.TotalCombatPower,
                u.IsReceiveCircleInvitation,
                u.WorldMasterId);

            // Currency (tag 26): [UserId, Money, FreeGem]
            AddTagged(objects, CurrencyObjectTag, u.Id, c.Money, c.FreeGem);

            AppendCharacterAndStoryObjects(objects, nowUtc);
            AppendPartyObjects(objects);
            AppendHomeAndProgressionObjects(objects, u, nowUtc);
            AppendBaseAndMazeObjects(objects, u, nowUtc);
            AppendGachaShopAndMissionObjects(objects, u, nowUtc);

            return objects;
        }
    }

    private void AppendCharacterAndStoryObjects(List<object?[]> objects, DateTimeOffset nowUtc)
    {
        var defaultCostumeByBase = new Dictionary<long, long>();
        var emittedCharMasterIds = new HashSet<long>();
        foreach (CharacterRecord ch in _profile.Characters)
        {
            emittedCharMasterIds.Add(ch.CharacterMasterId);
            objects.Add(ToTaggedCharacter(ch));
            if (ch.CharacterBaseId > 0 && !defaultCostumeByBase.ContainsKey(ch.CharacterBaseId))
            {
                defaultCostumeByBase[ch.CharacterBaseId] = ch.CharacterMasterId;
            }
        }

        var emittedBases = new HashSet<long>();
        foreach (CharacterBaseRecord cb in _profile.CharacterBases)
        {
            emittedBases.Add(cb.CharacterBaseMasterId);
            long costumeId = cb.CostumeCharacterMasterId > 0
                ? cb.CostumeCharacterMasterId
                : (defaultCostumeByBase.TryGetValue(cb.CharacterBaseMasterId, out long fallbackCostume)
                    ? fallbackCostume
                    : 0L);
            objects.Add(ToTaggedCharacterBase(cb with { CostumeCharacterMasterId = costumeId }));
        }

        foreach (long baseId in _profile.UnlockedCharacterBaseIds)
        {
            if (emittedBases.Add(baseId))
            {
                long? defaultCostume = defaultCostumeByBase.TryGetValue(baseId, out long cid) ? cid : null;
                AddTagged(objects, CharacterBaseObjectTag, baseId, baseId, defaultCostume, null);
            }
        }

        HashSet<long> hiddenRouteChapters = BuildHiddenRouteChaptersLocked();
        foreach (EpisodeRecord ep in _profile.Episodes)
        {
            if (hiddenRouteChapters.Count > 0 &&
                _episodeChapterByEpisodeId.TryGetValue(ep.EpisodeMasterId, out long chId) &&
                hiddenRouteChapters.Contains(chId))
            {
                continue;
            }

            // Episode (tag 7): [Id, EpisodeMasterId, IsRead]
            AddTagged(objects, EpisodeObjectTag, ep.Id, ep.EpisodeMasterId, ep.IsRead);
        }

        foreach (SceneBranchRecord br in _profile.SceneBranches)
        {
            // SceneBranch (tag 11): [Id, SceneBranchMasterId, SceneBranchSelectionMasterId]
            AddTagged(objects, SceneBranchObjectTag, br.Id, br.BranchMasterId, br.SelectionId);
        }

        foreach (CharacterSkillRecord sk in _profile.CharacterSkills)
        {
            if (_validCharacterSkillMasterIds.Count > 0 && !_validCharacterSkillMasterIds.Contains(sk.CharacterSkillMasterId))
            {
                continue;
            }

            // CharacterSkill (tag 55): [Id, CharacterMasterId, CharacterSkillMasterId, Level]
            AddTagged(objects, 55, sk.Id, sk.CharacterMasterId, sk.CharacterSkillMasterId, sk.Level);
        }

        foreach (ModuleRecord mod in _profile.Modules)
        {
            // Module (tag 225): [Id, CharacterId, ModuleMasterId, Tier, Level]
            AddTagged(objects, 225, mod.Id, mod.CharacterId, mod.ModuleMasterId, mod.Tier, mod.Level);
        }

        foreach (ModuleGearRecord gear in _profile.ModuleGears)
        {
            // ModuleGear (tag 226): [Id, ModuleId, Order, IsLocked, ModuleGearEffectMasterId, ModuleGearItemMasterId]
            AddTagged(objects, 226, gear.Id, gear.ModuleId, gear.Order, gear.IsLocked, gear.ModuleGearEffectMasterId, gear.ModuleGearItemMasterId);
        }

        foreach (LocationClearRecord loc in _profile.Locations)
        {
            // Location (tag 75): [Id, LocationMasterId, ClearedSequence, LastViewedChangeStageSequence, SequenceUpdatedAt, DailyTryCount]
            AddTagged(objects, 75, loc.LocationMasterId, loc.LocationMasterId, loc.MaxSequence, loc.MaxSequence, nowUtc, 0);
        }

        var emittedMemIds = new HashSet<long>();
        foreach (long memId in _profile.UnlockedMemoryIds)
        {
            if (emittedMemIds.Add(memId))
            {
                // Memory (tag 38): [Id, MMemoryId, ReceivedAt]
                DateTimeOffset receivedAt = EpisodeAvailability.GetMemoryReceivedAt(memId, nowUtc);
                AddTagged(objects, 38, memId, memId, receivedAt);
            }
        }

        JpCollabOverlay.AppendSyntheticUserObjects(
            _profile.EnableJpCollabPreview,
            objects,
            emittedCharMasterIds,
            emittedBases,
            emittedMemIds,
            CharacterBaseObjectTag,
            nowUtc);
    }

    private void AppendPartyObjects(List<object?[]> objects)
    {
        foreach (PartyRecord party in _profile.Parties)
        {
            // Party (tag 68): [Id, Type, Order, Name]
            AddTagged(objects, 68, party.Id, party.Type, party.Order, party.Name);
        }

        foreach (PartyCharacterRecord pc in _profile.PartyCharacters)
        {
            // PartyCharacter (tag 69): 6-element [Id, PartyId, Position, null, CharacterId, TrialPartyCharacterMasterId]
            AddTagged(objects, 69, pc.Id, pc.PartyId, pc.Position, null, pc.CharacterId, pc.TrialPartyCharacterMasterId);
        }

        foreach (PartyMemoryRecord pm in _profile.PartyMemories)
        {
            // PartyMemory (tag 70): [Id, PartyId, Position, MemoryId]
            AddTagged(objects, 70, pm.Id, pm.PartyId, pm.Position, pm.MemoryId);
        }
    }

    private void AppendHomeAndProgressionObjects(List<object?[]> objects, UserProfile u, DateTimeOffset nowUtc)
    {
        UserThumbnailRecord thumb = _profile.UserThumbnail ?? new UserThumbnailRecord(u.Id, 8L, null, 10001L, null);
        AddTagged(objects, 1, thumb.Id, thumb.ThumbnailFrameMasterId, thumb.CharacterMasterId, thumb.MemoryMasterId, thumb.PlayerThumbnailMasterId); // UserThumbnail

        IReadOnlyList<long> bgIds = _profile.UnlockedHomeBackgroundIds.Count > 0
            ? _profile.UnlockedHomeBackgroundIds
            : new[] { 1L };
        foreach (long bgId in bgIds)
        {
            AddTagged(objects, 20, 10000L + bgId, bgId); // HomeBackground
        }

        IReadOnlyList<long> bgmIds = _profile.UnlockedHomeSoundtrackIds.Count > 0
            ? _profile.UnlockedHomeSoundtrackIds
            : new[] { 2L };
        foreach (long bgmId in bgmIds)
        {
            AddTagged(objects, 22, 10000L + bgmId, bgmId); // HomeSoundtrack
        }

        foreach (long ufId in _profile.UnlockedFunctionIds)
        {
            AddTagged(objects, 232, ufId, ufId, 2); // UnlockFunction (OpenViewed)
        }

        foreach (long uftId in _profile.UnlockFunctionTutorialIds)
        {
            AddTagged(objects, 269, 10000L + uftId, uftId); // UnlockFunctionTutorial
        }

        foreach (long egId in _profile.UnlockedEventGroupIds)
        {
            AddTagged(objects, 280, egId, egId, true); // EventGroup
        }

        foreach (long caId in _profile.UnlockedChapterActivateIds)
        {
            AddTagged(objects, 297, caId, caId); // ChapterActivate
        }

        if (_profile.HomeBackgroundSlots.Count > 0)
        {
            foreach (HomeBackgroundSlotRecord s in _profile.HomeBackgroundSlots)
            {
                objects.Add(ToTaggedHomeBackgroundSlot(s));
            }
        }
        else
        {
            long? firstCharMasterId = _profile.Characters.Count > 0 ? _profile.Characters[0].CharacterMasterId : null;
            for (int bgSlot = 1; bgSlot <= 10; bgSlot++)
            {
                bool isAdultSlot = bgSlot <= 5;
                AddTagged(objects, 3,
                    10010L + bgSlot, bgSlot, 1, 1L, firstCharMasterId,
                    null, null, null, null, null, isAdultSlot, null); // HomeBackgroundConfigurationSlot
            }
        }

        HomeSoundtrackConfigRecord bgmCfg = _profile.HomeSoundtrackConfig ?? new HomeSoundtrackConfigRecord(u.Id, 2L, false, Array.Empty<long>());
        AddTagged(objects, 4, bgmCfg.Id, bgmCfg.HomeSoundtrackMasterId, bgmCfg.IsRandom); // HomeSoundtrackConfiguration
        AddTagged(objects, 24, 13505L, 8); // ThumbnailFrame

        HomeBackgroundConfigRecord bgCfg = _profile.HomeBackgroundConfig ?? new HomeBackgroundConfigRecord(u.Id, false, 1);
        AddTagged(objects, 190, bgCfg.Id, bgCfg.IsRandom, bgCfg.LastViewSlotNumber); // HomeBackgroundConfiguration
        AddTagged(objects, 85, u.Id, 1); // Simulation

        LevelLinkStateRecord llState = _profile.LevelLinkState ?? new LevelLinkStateRecord(u.Id, 10, 200, 206, false);
        AddTagged(objects, 60, llState.Id, llState.MaxSlot, llState.MaxLevel, llState.UpperLevel, llState.IsLock); // LevelLink

        if (_profile.LevelLinkSlots.Count > 0)
        {
            foreach (LevelLinkSlotRecord slot in _profile.LevelLinkSlots)
            {
                AddTagged(objects, 62, slot.Id, slot.LevelLinkId, slot.CharacterMasterId, slot.FinishCoolTime, slot.Position);
                CharacterRecord? ch = _profile.Characters.FirstOrDefault(c => c.CharacterMasterId == slot.CharacterMasterId);
                AddTagged(objects, 140, 210000L + slot.Position, slot.CharacterMasterId, ch?.Level ?? 100);
            }
        }
        else
        {
            for (int llSlot = 0; llSlot < Math.Min(5, _profile.Characters.Count); llSlot++)
            {
                CharacterRecord llChar = _profile.Characters[llSlot];
                AddTagged(objects, 62, 200001L + llSlot, u.Id, llChar.CharacterMasterId, null, llSlot + 1); // LevelLinkSlot
                AddTagged(objects, 140, 210001L + llSlot, llChar.CharacterMasterId, llChar.Level); // LevelLinkSyncLevel
            }
        }

        AddTagged(objects, 267, u.Id, null); // SerialCodeStatus
        AddTagged(objects, 272, u.Id, 5, 1, true, null, false); // Account
        AddTagged(objects, 146, u.Id, new int[] { -1, -1, -1, -1, -1, -1, -1, -1 }); // Tutorial

        VipRankRecord vip = _profile.VipRank ?? new VipRankRecord(u.Id, u.VipRank, 0, nowUtc, null);
        AddTagged(objects, 181, vip.Id, vip.Rank, vip.Point, vip.RewardReceivableAt, vip.ProductPurchasableAt); // VipRank

        foreach (TrophyRecord tr in _profile.Trophies)
        {
            AddTagged(objects, 23, tr.Id, tr.TrophyMasterId, tr.IsNew); // Trophy
        }

        foreach (SdCharacterRecord sd in _profile.SdCharacters)
        {
            AddTagged(objects, 295, sd.Id, sd.SdCharacterMasterId, sd.IsNew); // SdCharacter
        }
    }

    private void AppendBaseAndMazeObjects(List<object?[]> objects, UserProfile u, DateTimeOffset nowUtc)
    {
        MiningStateRecord mining = _profile.MiningState ?? new MiningStateRecord(u.Id, 1L, 29, 2, 1, 8L, nowUtc);
        AddTagged(objects, 45, mining.Id, mining.CurrentLevel, mining.StartedAt); // MiningMinute
        AddTagged(objects, 230, mining.Id, mining.MiningMasterId, mining.CurrentLevel, mining.Point, mining.TodaySkipCount, mining.SdCharacterMasterId); // Mining

        foreach (ItemRecord item in _profile.Items)
        {
            AddTagged(objects, 18, item.Id, item.ItemMasterId, item.Stock, item.OverallStock); // Item
        }

        foreach (ActuatorRecord act in _profile.Actuators)
        {
            AddTagged(objects, 33, act.Id, act.ActuatorMasterId, act.Level); // Actuator
        }

        foreach (TypeEquipmentRecord eq in _profile.TypeEquipments)
        {
            AddTagged(objects, 196, eq.Id, eq.TypeEquipmentMasterId, eq.Level, eq.Progress, eq.Hp, eq.Attack, eq.Defense); // TypeEquipment
        }

        foreach (MiningBonusRecord mb in _profile.MiningBonuses)
        {
            AddTagged(objects, 47, mb.Id, mb.MiningBonusMasterId, mb.Level, mb.Progress, mb.BonusValue); // MiningBonus
        }

        foreach (MazeRecord maze in _profile.Mazes)
        {
            AddTagged(objects, 192, maze.Id, maze.MazeMasterId, maze.MaxClearedLevelMasterId, maze.CanReceiveDailyRewards, maze.MaxClearedThreatLevel); // Maze
        }

        foreach (MazeBonusRecord mb in _profile.MazeBonuses)
        {
            AddTagged(objects, 133, mb.Id, mb.MazeBonusMasterId, mb.Level, mb.Progress, mb.BonusValue, mb.BonusPercent); // MazeBonus
        }

        foreach (MazeMissionRecord mm in _profile.MazeMissions)
        {
            AddTagged(objects, 151, mm.Id, mm.MazeMissionMasterId, mm.CurrentCount); // MazeMission
        }

        foreach (VolunteerRecord vol in _profile.Volunteers)
        {
            AddTagged(objects, 36, vol.Id, vol.VolunteerMasterId, vol.CompletedCount, vol.StartedAt, vol.CharacterId1, vol.CharacterId2, vol.CharacterId3); // Volunteer
        }

        TacticRecord tactic = _profile.Tactic ?? new TacticRecord(u.Id, 15L, 1, 1);
        AddTagged(objects, 167, tactic.Id, tactic.TacticMasterId, tactic.CurrentGroupNumber, tactic.DrawCount); // Tactic

        IEnumerable<TacticCycleQuestRecord> cycleQuests = _profile.TacticCycleQuests.Count > 0
            ? _profile.TacticCycleQuests
            : new[] { new TacticCycleQuestRecord(900001L, tactic.TacticMasterId, 1, 1) };
        foreach (TacticCycleQuestRecord cq in cycleQuests)
        {
            AddTagged(objects, 176, cq.Id, cq.TacticMasterId, cq.GroupNumber, cq.TacticDrawFlag); // TacticCycleQuest
        }

        TacticDayResultRecord dayResult = _profile.TacticDayResult ?? new TacticDayResultRecord(u.Id, nowUtc, 1);
        AddTagged(objects, 168, dayResult.Id, dayResult.LastReceivedAt, dayResult.FirstDifficultSequence); // TacticDayResult

        foreach (SpotAreaOpenRecord sa in _profile.SpotAreaOpens)
        {
            AddTagged(objects, 202, sa.Id, sa.SpotAreaMasterId, sa.IsFirstView); // SpotAreaOpen
        }

        AddTagged(objects, 203, u.Id, _profile.SpotMeetingCharacterMasterIds.ToArray()); // SpotMeeting

        IEnumerable<SpotCharacterRecord> validSpotChars = _validSpotCharacterMasterIds.Count > 0
            ? _profile.SpotCharacters.Where(sc => _validSpotCharacterMasterIds.Contains(sc.SpotCharacterMasterId))
            : _profile.SpotCharacters;

        long[] dailySpotIds = validSpotChars.Take(5).Select(sc => sc.Id).ToArray();
        AddTagged(objects, 204, u.Id, 0, dailySpotIds); // SpotDaily

        foreach (SpotCharacterRecord sc in validSpotChars)
        {
            AddTagged(objects, 206, sc.Id, sc.SpotCharacterMasterId, sc.FirstReadAt); // SpotCharacter
        }
    }

    private void AppendGachaShopAndMissionObjects(List<object?[]> objects, UserProfile u, DateTimeOffset nowUtc)
    {
        foreach (GachaStepRecord gs in _profile.GachaSteps)
        {
            AddTagged(objects, 124, gs.Id, gs.GachaMasterId, gs.Step); // GachaStep
        }

        foreach (GachaWishRecord gw in _profile.GachaWishes)
        {
            // GachaWish (tag 125): 21 elements
            AddTagged(objects, 125,
                gw.Id, gw.GachaMasterId, gw.IsUnlocked,
                gw.Aggressive1, gw.Aggressive2, gw.Aggressive3, gw.Aggressive4,
                gw.Smart1, gw.Smart2, gw.Smart3, gw.Smart4,
                gw.Shy1, gw.Shy2, gw.Shy3, gw.Shy4,
                gw.Cute1, gw.Cute2, gw.Cute3, gw.Cute4,
                gw.Comical1, gw.Clever1);
        }

        foreach (GachaRecord g in _profile.Gachas)
        {
            AddTagged(objects, 207, g.Id, g.GachaDetailMasterId, g.RolledAt); // Gacha
        }

        foreach (ShopProductRecord sp in _profile.ShopProducts)
        {
            AddTagged(objects, 162, sp.Id, sp.ShopProductMasterId, sp.BoughtDate ?? DateTimeOffset.UnixEpoch, sp.BoughtCount); // ShopProduct
        }

        foreach (long viewedId in _profile.ViewedShopProductIds)
        {
            AddTagged(objects, 182, 10000L + viewedId, viewedId); // ViewedShopProduct
        }

        foreach (RegistrationLimitedShopProductRecord rl in _profile.RegistrationLimitedShopProducts)
        {
            AddTagged(objects, 283, rl.Id, rl.ShopProductMasterId, rl.StartDate, rl.EndDate); // RegistrationLimitedShopProduct
        }

        foreach (ExchangeThingRecord ex in _profile.ExchangeThings)
        {
            AddTagged(objects, 81, ex.Id, ex.ExchangeMasterId, ex.ExchangeThingMasterId, ex.Quantity); // ExchangeThing
        }

        foreach (MissionRecord m in _profile.Missions)
        {
            AddTagged(objects, 101,
                m.Id, m.MissionMasterId, m.CurrentStageId, m.CurrentCount,
                m.ClearedStageOrder, m.RewardReceivedStageOrder,
                m.IsCleared, m.IsRewardReceived, m.Category); // Mission
        }

        foreach (MissionPointRecord mp in _profile.MissionPoints)
        {
            AddTagged(objects, 102, mp.Id, mp.MissionPointMasterId, mp.Quantity); // MissionPoint
        }

        foreach (GradualMissionGroupRecord gm in _profile.GradualMissionGroups)
        {
            AddTagged(objects, 239, gm.Id, gm.GradualMissionGroupMasterId, gm.StartDate, gm.EndDate, gm.IsCompleted); // GradualMissionGroup
        }

        foreach (LoginBonusRecord lb in _profile.LoginBonuses)
        {
            AddTagged(objects, 117, lb.Id, lb.LoginBonusMasterId, lb.LoginCount, lb.Day, lb.CollectableDays?.ToArray(), lb.IsFinish, lb.EndAt); // LoginBonus
        }

        foreach (LoginBonusCollectionRecord lbc in _profile.LoginBonusCollections)
        {
            AddTagged(objects, 118, lbc.Id, lbc.LoginBonusMasterId, lbc.CollectedCount, lbc.AdditionalCount); // LoginBonusCollection
        }

        foreach (FlashRecord fl in _profile.Flashes)
        {
            AddTagged(objects, 180, fl.Id, fl.FlashMasterId, fl.CloseDateTime); // Flash
        }

        foreach (TalkRecord talk in _profile.Talks)
        {
            if (_validTalkMasterIds.Count > 0 && !_validTalkMasterIds.Contains(talk.TalkMasterId))
            {
                continue;
            }

            AddTagged(objects, TalkObjectTag, talk.Id, talk.TalkMasterId, talk.IsFinish); // Talk
        }

        foreach (SnsTimelineRecord tl in _profile.SnsTimelines)
        {
            if (_validSnsTimelineMasterIds.Count > 0 && !_validSnsTimelineMasterIds.Contains(tl.SnsTimelineMasterId))
            {
                continue;
            }

            AddTagged(objects, SnsTimelineObjectTag, tl.Id, tl.SnsTimelineMasterId, tl.Sequence, tl.IsFinished); // SnsTimeline
        }

        foreach (SnsPostBranchSelectionRecord sel in _profile.SnsPostBranchSelections)
        {
            AddTagged(objects, SnsPostBranchSelectionObjectTag, sel.Id, sel.SnsPostBranchMasterId, sel.SnsPostBranchSelectionMasterId); // SnsPostBranchSelection
        }
    }

    public static object?[] ToTaggedCharacter(CharacterRecord ch) => new object?[]
    {
        CharacterObjectTag,
        new object?[]
        {
            ch.Id,
            ch.CharacterMasterId,
            ch.Rarity,
            ch.Level,
            ch.AffectionLevel,
            ch.AffectionLevelPoint,
            ch.OperatingSystemLevel,
            ch.CombatPower,
            ch.ViewExSkillCharacterMasterId,
            ch.ViewCockpitCharacterMasterId,
        },
    };

    public static object?[] ToTaggedCharacterBase(CharacterBaseRecord cb) => new object?[]
    {
        CharacterBaseObjectTag,
        new object?[]
        {
            cb.Id,
            cb.CharacterBaseMasterId,
            cb.CostumeCharacterMasterId,
            cb.CostumeCharacterExtensionMasterId,
        },
    };

    public static object?[] ToTaggedHomeBackgroundSlot(HomeBackgroundSlotRecord s) => new object?[]
    {
        3,
        new object?[]
        {
            s.Id,
            s.Slot,
            s.Type,
            s.HomeBackgroundMasterId,
            s.CharacterMasterId1,
            s.CharacterMasterJson1,
            s.CharacterMasterId2,
            s.CharacterMasterJson2,
            s.MemoryMasterId,
            s.HomeScenarioMasterId,
            s.IsAdult,
            s.HomeIllustrationMasterId,
        },
    };

    private static void AddTagged(List<object?[]> objects, int tag, params object?[] payload)
    {
        objects.Add(new object?[] { tag, payload });
    }

    /// <summary>
    /// Mark an episode as read and persist the updated save file to disk.
    /// </summary>
    public EpisodeRecord MarkEpisodeRead(long episodeId, long? locationId = null)
    {
        return UpdateProfile(profile =>
        {
            int idx = profile.Episodes.FindIndex(e => e.EpisodeMasterId == episodeId || e.Id == episodeId);
            EpisodeRecord updated;
            if (idx >= 0)
            {
                EpisodeRecord existing = profile.Episodes[idx];
                updated = existing with
                {
                    IsRead = true,
                    LocationId = locationId ?? existing.LocationId,
                };
                profile.Episodes[idx] = updated;
            }
            else
            {
                updated = new EpisodeRecord(
                    Id: episodeId,
                    EpisodeMasterId: episodeId,
                    IsRead: true,
                    LocationId: locationId);
                profile.Episodes.Add(updated);
            }

            return updated;
        });
    }

    public IReadOnlyList<SceneBranchRecord> GetSceneBranches()
    {
        lock (_sync)
        {
            return _profile.SceneBranches.ToList();
        }
    }

    public IReadOnlyList<ChapterRoutePairDto> GetChapterRoutePairs()
    {
        lock (_sync)
        {
            return _routePairs
                .Select(p =>
                {
                    string key = p.RouteAChapterId.ToString();
                    string sel = _profile.ChapterRoutes.TryGetValue(key, out string? r) &&
                                 string.Equals(r, "B", StringComparison.OrdinalIgnoreCase)
                        ? "B"
                        : "A";
                    return new ChapterRoutePairDto(
                        p.RouteAChapterId,
                        p.RouteBChapterId,
                        p.ChapterLabel,
                        p.RouteATitle,
                        p.RouteARouteName,
                        p.RouteBTitle,
                        p.RouteBRouteName,
                        sel);
                })
                .ToList();
        }
    }

    public bool SetChapterRoute(long routeAChapterId, string route)
    {
        string normalized = string.Equals(route?.Trim(), "B", StringComparison.OrdinalIgnoreCase) ? "B" : "A";
        return UpdateProfile(profile =>
        {
            string key = routeAChapterId.ToString();
            if (normalized == "A")
            {
                profile.ChapterRoutes.Remove(key);
            }
            else
            {
                profile.ChapterRoutes[key] = "B";
            }

            return true;
        });
    }

    public long ResolveEffectiveSceneId(long requestedSceneId)
    {
        lock (_sync)
        {
            if (_routeASceneToRouteBScene.TryGetValue(requestedSceneId, out var mapping))
            {
                bool useB = _profile.ChapterRoutes.TryGetValue(mapping.RouteAChapterId.ToString(), out string? r) &&
                            string.Equals(r, "B", StringComparison.OrdinalIgnoreCase);
                if (useB)
                {
                    return mapping.RouteBSceneId;
                }
            }

            return requestedSceneId;
        }
    }

    public int ResetChapterRoutes()
    {
        return UpdateProfile(profile =>
        {
            int count = profile.ChapterRoutes.Count;
            profile.ChapterRoutes.Clear();
            return count;
        });
    }

    private HashSet<long> BuildHiddenRouteChaptersLocked()
    {
        var hidden = new HashSet<long>();
        foreach (var pair in _routePairs)
        {
            bool useB = _profile.ChapterRoutes.TryGetValue(pair.RouteAChapterId.ToString(), out string? r) &&
                        string.Equals(r, "B", StringComparison.OrdinalIgnoreCase);
            hidden.Add(useB ? pair.RouteAChapterId : pair.RouteBChapterId);
        }

        return hidden;
    }

    /// <summary>
    /// Persist or update a story dialogue choice (mirrors SceneBranch tag=11).
    /// </summary>
    public SceneBranchRecord SetSceneBranch(long sceneId, long branchMasterId, long selectionId)
    {
        return UpdateProfile(profile =>
        {
            int idx = profile.SceneBranches.FindIndex(b => b.BranchMasterId == branchMasterId);
            SceneBranchRecord updated;
            if (idx >= 0)
            {
                SceneBranchRecord existing = profile.SceneBranches[idx];
                updated = existing with
                {
                    SceneId = sceneId,
                    SelectionId = selectionId,
                };
                profile.SceneBranches[idx] = updated;
            }
            else
            {
                long nextId = profile.SceneBranches.Count == 0
                    ? 17_000_000L
                    : profile.SceneBranches.Max(b => b.Id) + 1;
                updated = new SceneBranchRecord(
                    Id: nextId,
                    SceneId: sceneId,
                    BranchMasterId: branchMasterId,
                    SelectionId: selectionId);
                profile.SceneBranches.Add(updated);
            }

            return updated;
        });
    }

    /// <summary>
    /// Reset saved story dialogue choice(s) so the player can pick a different route on replay.
    /// </summary>
    public int ResetSceneBranches(long? sceneId = null, long? branchMasterId = null)
    {
        return UpdateProfile(profile =>
        {
            if (branchMasterId is long bId)
            {
                return profile.SceneBranches.RemoveAll(b => b.BranchMasterId == bId);
            }

            if (sceneId is long sId)
            {
                return profile.SceneBranches.RemoveAll(b => b.SceneId == sId);
            }

            int count = profile.SceneBranches.Count;
            profile.SceneBranches.Clear();
            return count;
        });
    }

    private SaveProfile LoadOrSeed(string? masterDataPath)
    {
        lock (_sync)
        {
            MasterDataPackage? masterPkg = null;
            if (masterDataPath is not null && File.Exists(masterDataPath))
            {
                masterPkg = ApiEnvelope.DecodeMasterDataFile(masterDataPath);
                IndexGachaMasterLookupLocked(masterPkg.Objects);
                _battleCatalog = MasterBattleCatalog.FromObjects(masterPkg.Objects);
                _validCharacterSkillMasterIds = UnlockAllBuilder.CollectValidCharacterSkillIds(masterPkg.Objects);
                _validSpotCharacterMasterIds = UnlockAllBuilder.CollectValidSpotCharacterIds(masterPkg.Objects);
                _validTalkMasterIds = UnlockAllBuilder.CollectValidTalkIds(masterPkg.Objects);
                _validSnsTimelineMasterIds = UnlockAllBuilder.CollectValidSnsTimelineIds(masterPkg.Objects);
            }

            if (File.Exists(_savePath))
            {
                string rawJson = File.ReadAllText(_savePath);
                bool modified;
                SaveProfile loaded = LoadAndSanitizeSnapshot(rawJson, out modified);

                if (masterPkg is not null &&
                    (NeedsMasterHydration(loaded) ||
                     loaded.Items.Any(i => i.Stock <= 999_999L) ||
                     loaded.User.PlayerRank == 50 ||
                     !string.Equals(loaded.MasterDataVersion, masterPkg.Version, StringComparison.Ordinal)))
                {
                    loaded.MasterDataVersion = masterPkg.Version;
                    UnlockAllBuilder.PopulateFromObjects(loaded, masterPkg.Objects);
                    modified = true;
                }
                else if (NeedsFallbackHydration(loaded))
                {
                    UnlockAllBuilder.PopulateFromObjects(loaded, Array.Empty<object?>());
                    modified = true;
                }

                if (_validCharacterSkillMasterIds.Count > 0 &&
                    loaded.CharacterSkills.RemoveAll(s => !_validCharacterSkillMasterIds.Contains(s.CharacterSkillMasterId)) > 0)
                {
                    modified = true;
                }

                if (_validSpotCharacterMasterIds.Count > 0 &&
                    loaded.SpotCharacters.RemoveAll(s => !_validSpotCharacterMasterIds.Contains(s.SpotCharacterMasterId)) > 0)
                {
                    modified = true;
                }

                if (loaded.UnlockFunctionTutorialIds.Count == 0)
                {
                    loaded.UnlockFunctionTutorialIds.AddRange(new[] { 1L, 3L });
                    modified = true;
                }

                _profile = loaded;
                if (modified)
                {
                    SaveToDiskLocked();
                }

                return _profile;
            }

            SaveProfile seeded = SaveProfile.CreateSyntheticDefault();
            if (masterPkg is not null)
            {
                seeded.MasterDataVersion = masterPkg.Version;
                UnlockAllBuilder.PopulateFromObjects(seeded, masterPkg.Objects);
            }
            else
            {
                UnlockAllBuilder.PopulateFromObjects(seeded, Array.Empty<object?>());
            }

            if (seeded.UnlockFunctionTutorialIds.Count == 0)
            {
                seeded.UnlockFunctionTutorialIds.AddRange(new[] { 1L, 3L });
            }

            _profile = seeded;
            SaveToDiskLocked();
            return _profile;
        }
    }

    private void IndexGachaMasterLookupLocked(IReadOnlyList<object?> masterObjects)
    {
        _episodeChapterByEpisodeId.Clear();
        _routePairs.Clear();
        _routeASceneToRouteBScene.Clear();
        var routeChaptersByGroupOrder = new Dictionary<(long GroupId, int Order), List<(long ChapterId, string Label, string Title, string RouteName)>>();
        var episodesByChapter = new Dictionary<long, List<(int Order, long EpisodeId)>>();
        var scenesByEpisode = new Dictionary<long, List<long>>();

        foreach (object? entry in masterObjects)
        {
            if (entry is not System.Collections.IList pair || pair.Count < 2 || pair[0] is null || pair[1] is not System.Collections.IList row)
            {
                continue;
            }

            int tag = Convert.ToInt32(pair[0]);
            if (tag == UnlockAllBuilder.MasterGachaDetailTag && row.Count >= 2 && row[0] is not null && row[1] is not null)
            {
                long detailId = Convert.ToInt64(row[0]);
                long gachaId = Convert.ToInt64(row[1]);
                if (!_gachaDetailsByGachaId.TryGetValue(gachaId, out List<long>? details))
                {
                    details = new List<long>();
                    _gachaDetailsByGachaId[gachaId] = details;
                }
                if (!details.Contains(detailId))
                {
                    details.Add(detailId);
                }
                if (row.Count >= 5 && row[4] is not null)
                {
                    _gachaRollCountByDetailId[detailId] = Math.Clamp(Convert.ToInt32(row[4]), 1, 10);
                }
            }
            else if (tag == 222 && row.Count >= 3 && row[0] is not null)
            {
                long gearMasterId = Convert.ToInt64(row[0]);
                string title = row[1]?.ToString() ?? "Gear";
                int effectType = row[2] is not null ? Convert.ToInt32(row[2]) : 1;
                _moduleGearMasters[gearMasterId] = (title, effectType);
            }
            else if (tag == 223 && row.Count >= 4 && row[0] is not null && row[1] is not null)
            {
                long effectId = Convert.ToInt64(row[0]);
                long gearMasterId = Convert.ToInt64(row[1]);
                float effectValue = row[2] is not null ? Convert.ToSingle(row[2]) : 0f;
                int rank = row[3] is not null ? Convert.ToInt32(row[3]) : 1;
                var entryTuple = (effectId, gearMasterId, effectValue, rank);
                _moduleGearEffects.Add(entryTuple);
                _moduleGearEffectById[effectId] = entryTuple;
            }
            else if (tag == UnlockAllBuilder.MasterCharacterBaseTag && row.Count >= 2 && row[0] is not null)
            {
                long baseId = Convert.ToInt64(row[0]);
                string? name = row[1]?.ToString();
                if (!string.IsNullOrWhiteSpace(name))
                {
                    _charBaseNameById[baseId] = name;
                }
            }
            else if (tag == UnlockAllBuilder.MasterCharacterTag && row.Count >= 4 && row[0] is not null && row[1] is not null)
            {
                long charMasterId = Convert.ToInt64(row[0]);
                long baseId = Convert.ToInt64(row[1]);
                string title = row[3]?.ToString() ?? string.Empty;
                _charMasterInfoById[charMasterId] = (baseId, title);
            }
            else if (tag == 173 && row.Count >= 5 && row[0] is not null)
            {
                long relicId = Convert.ToInt64(row[0]);
                int rarity = row[4] is not null ? Convert.ToInt32(row[4]) : 1;
                string name = ReadLocalizedDictValue(row[1], rarity) ?? $"Relic {relicId}";
                string desc = ReadLocalizedDictValue(row[2], rarity) ?? "Boosts squad stats.";
                string assetId = ReadLocalizedDictValue(row[3], rarity) ?? relicId.ToString();
                _mazeRelics.Add((relicId, name, desc, assetId, rarity));
            }
            else if (tag == UnlockAllBuilder.MasterMazeTag && row.Count >= 2 && row[0] is not null)
            {
                long mazeId = Convert.ToInt64(row[0]);
                string? bg = row[1]?.ToString();
                if (!string.IsNullOrWhiteSpace(bg))
                {
                    _mazeBackgroundById[mazeId] = bg;
                }
            }
            else if (tag == 191 && row.Count >= 4 && row[1] is not null)
            {
                int routeType = Convert.ToInt32(row[1]);
                string? assetId = row[3]?.ToString();
                if (!string.IsNullOrWhiteSpace(assetId) && !_mazeRouteAssetByType.ContainsKey(routeType))
                {
                    _mazeRouteAssetByType[routeType] = assetId;
                }
            }
            else if (tag == UnlockAllBuilder.MasterExchangeThingTag && row.Count >= 16 && row[0] is not null && row[1] is not null)
            {
                long exThingId = Convert.ToInt64(row[0]);
                long exMasterId = Convert.ToInt64(row[1]);
                int thingType = row[13] is not null ? Convert.ToInt32(row[13]) : 1;
                long rewardThingId = row[14] is not null ? Convert.ToInt64(row[14]) : 10001L;
                int thingQty = row[15] is not null ? Math.Max(1, Convert.ToInt32(row[15])) : 1;
                _exchangeThingsById[exThingId] = (exMasterId, thingType, rewardThingId, thingQty);
            }
            else if (tag == 8 && row.Count >= 2 && row[0] is not null && row[1] is not null)
            {
                long epId = Convert.ToInt64(row[0]);
                long chId = Convert.ToInt64(row[1]);
                int epOrder = row.Count >= 5 && row[4] is not null ? Convert.ToInt32(row[4]) : 0;
                _episodeChapterByEpisodeId[epId] = chId;
                if (!episodesByChapter.TryGetValue(chId, out var chEps))
                {
                    chEps = new List<(int, long)>();
                    episodesByChapter[chId] = chEps;
                }
                chEps.Add((epOrder, epId));
            }
            else if (tag == 13 && row.Count >= 2 && row[0] is not null && row[1] is not null)
            {
                long sceneId = Convert.ToInt64(row[0]);
                long epId = Convert.ToInt64(row[1]);
                if (!scenesByEpisode.TryGetValue(epId, out var sList))
                {
                    sList = new List<long>();
                    scenesByEpisode[epId] = sList;
                }
                sList.Add(sceneId);
            }
            else if (tag == 16 && row.Count >= 9 && row[0] is not null && row[3] is not null && row[7] is not null)
            {
                string routeName = row[8]?.ToString()?.Trim() ?? string.Empty;
                if (!string.IsNullOrEmpty(routeName))
                {
                    long chId = Convert.ToInt64(row[0]);
                    int order = Convert.ToInt32(row[3]);
                    long groupId = Convert.ToInt64(row[7]);
                    string label = row[1]?.ToString()?.Trim() ?? $"Chapter {chId}";
                    string title = row[2]?.ToString()?.Trim() ?? string.Empty;
                    var key = (groupId, order);
                    if (!routeChaptersByGroupOrder.TryGetValue(key, out var list))
                    {
                        list = new List<(long, string, string, string)>();
                        routeChaptersByGroupOrder[key] = list;
                    }
                    list.Add((chId, label, title, routeName));
                }
            }
            else if (tag == 149 && row.Count >= 3 && row[1] is not null && row[2] is System.Collections.IList boxes)
            {
                long detailId = Convert.ToInt64(row[1]);
                var list = new List<(long, float)>();
                foreach (object? boxObj in boxes)
                {
                    if (boxObj is System.Collections.IList box && box.Count >= 4 && box[3] is System.Collections.IList things)
                    {
                        foreach (object? thingObj in things)
                        {
                            if (thingObj is System.Collections.IList thing && thing.Count >= 5 &&
                                thing[0] is not null && Convert.ToInt32(thing[0]) == 2 &&
                                thing[1] is not null && thing[4] is not null && Convert.ToBoolean(thing[4]))
                            {
                                long charId = Convert.ToInt64(thing[1]);
                                float prob = thing[3] is not null ? Convert.ToSingle(thing[3]) : 0.01f;
                                list.Add((charId, prob));
                            }
                        }
                    }
                }
                if (list.Count > 0)
                {
                    _selectableWishByDetailId[detailId] = list;
                }
            }
        }

        foreach (var entry in routeChaptersByGroupOrder.OrderBy(k => k.Key.GroupId).ThenBy(k => k.Key.Order))
        {
            List<(long ChapterId, string Label, string Title, string RouteName)> items =
                entry.Value.OrderBy(x => x.ChapterId).ToList();
            if (items.Count >= 2)
            {
                long routeACh = items[0].ChapterId;
                long routeBCh = items[1].ChapterId;
                _routePairs.Add((
                    routeACh,
                    routeBCh,
                    items[0].Label,
                    items[0].Title,
                    items[0].RouteName,
                    items[1].Title,
                    items[1].RouteName));

                if (episodesByChapter.TryGetValue(routeACh, out var epsA) &&
                    episodesByChapter.TryGetValue(routeBCh, out var epsB))
                {
                    var sortedA = epsA.OrderBy(x => x.Order).ThenBy(x => x.EpisodeId).ToList();
                    var sortedB = epsB.OrderBy(x => x.Order).ThenBy(x => x.EpisodeId).ToList();
                    int pairCount = Math.Min(sortedA.Count, sortedB.Count);
                    for (int i = 0; i < pairCount; i++)
                    {
                        if (scenesByEpisode.TryGetValue(sortedA[i].EpisodeId, out var scA) &&
                            scenesByEpisode.TryGetValue(sortedB[i].EpisodeId, out var scB))
                        {
                            var sA = scA.OrderBy(id => id).ToList();
                            var sB = scB.OrderBy(id => id).ToList();
                            int scCount = Math.Min(sA.Count, sB.Count);
                            for (int j = 0; j < scCount; j++)
                            {
                                _routeASceneToRouteBScene[sA[j]] = (routeACh, sB[j]);
                            }
                        }
                    }
                }
            }
        }
    }

    private static bool NeedsMasterHydration(SaveProfile p) =>
        p.Characters.Count == 0 ||
        p.Locations.Count == 0 ||
        p.UnlockedFunctionIds.Count == 0 ||
        p.Mazes.Count == 0 ||
        p.Parties.Count < UnlockAllBuilder.StandardPartySlots.Length ||
        p.Items.Count == 0 ||
        p.Tactic is null ||
        p.TacticCycleQuests.Count == 0 ||
        p.TacticDayResult is null ||
        p.VipRank is null ||
        p.GachaSteps.Count == 0 ||
        p.GachaWishes.Count == 0 ||
        p.ShopProducts.Count == 0 ||
        p.Missions.Count == 0 ||
        p.Talks.Count == 0 ||
        p.SnsTimelines.Count == 0 ||
        p.SnsPostBranchSelections.Count == 0;

    private static bool NeedsFallbackHydration(SaveProfile p) =>
        p.Parties.Count < UnlockAllBuilder.StandardPartySlots.Length ||
        p.Items.Count == 0 ||
        p.Tactic is null ||
        p.TacticCycleQuests.Count == 0 ||
        p.TacticDayResult is null ||
        p.VipRank is null ||
        p.GachaWishes.Count == 0 ||
        p.GachaSteps.Count == 0 ||
        p.Gachas.Count == 0 ||
        p.ShopProducts.Count == 0 ||
        p.Missions.Count == 0 ||
        p.Mazes.Count == 0;

    private static SaveProfile LoadAndSanitizeSnapshot(string rawJson, out bool modified)
    {
        modified = false;
        JsonNode? root = JsonNode.Parse(rawJson);
        if (root is JsonObject obj && StripSensitiveProperties(obj))
        {
            modified = true;
        }

        SaveProfile profile = (root is not null ? root.Deserialize<SaveProfile>(JsonOptions) : null)
            ?? SaveProfile.CreateSyntheticDefault();

        EnsureListsInitialized(profile);

        if (profile.User.Id != UserProfile.SyntheticUserId)
        {
            profile.User.Id = UserProfile.SyntheticUserId;
            modified = true;
        }

        if (!string.Equals(profile.User.Code, UserProfile.SyntheticUserCode, StringComparison.Ordinal))
        {
            profile.User.Code = UserProfile.SyntheticUserCode;
            modified = true;
        }

        if (string.IsNullOrWhiteSpace(profile.User.Name))
        {
            profile.User.Name = "Commander";
            modified = true;
        }

        if (profile.User.WorldMasterId <= 0)
        {
            profile.User.WorldMasterId = 2L;
            modified = true;
        }

        return profile;
    }

    private static void EnsureListsInitialized(SaveProfile profile)
    {
        profile.User ??= new UserProfile();
        profile.Currency ??= new CurrencyProfile();
        profile.Characters ??= new List<CharacterRecord>();
        profile.Episodes ??= new List<EpisodeRecord>();
        profile.SceneBranches ??= new List<SceneBranchRecord>();
        profile.ChapterRoutes ??= new Dictionary<string, string>();
        profile.UnlockedCharacterBaseIds ??= new List<long>();
        profile.Locations ??= new List<LocationClearRecord>();
        profile.UnlockedFunctionIds ??= new List<long>();
        profile.UnlockedMemoryIds ??= new List<long>();
        profile.UnlockedHomeBackgroundIds ??= new List<long>();
        profile.UnlockedHomeSoundtrackIds ??= new List<long>();
        profile.UnlockedEventGroupIds ??= new List<long>();
        profile.UnlockedChapterActivateIds ??= new List<long>();
        profile.UnlockedMazeIds ??= new List<long>();
        profile.Mazes ??= new List<MazeRecord>();
        profile.Parties ??= new List<PartyRecord>();
        profile.PartyCharacters ??= new List<PartyCharacterRecord>();
        profile.PartyMemories ??= new List<PartyMemoryRecord>();
        profile.Items ??= new List<ItemRecord>();
        profile.Actuators ??= new List<ActuatorRecord>();
        profile.CharacterSkills ??= new List<CharacterSkillRecord>();
        profile.Modules ??= new List<ModuleRecord>();
        profile.ModuleGears ??= new List<ModuleGearRecord>();
        profile.TypeEquipments ??= new List<TypeEquipmentRecord>();
        profile.MiningBonuses ??= new List<MiningBonusRecord>();
        profile.MazeBonuses ??= new List<MazeBonusRecord>();
        profile.MazeMissions ??= new List<MazeMissionRecord>();
        profile.Missions ??= new List<MissionRecord>();
        profile.MissionPoints ??= new List<MissionPointRecord>();
        profile.GradualMissionGroups ??= new List<GradualMissionGroupRecord>();
        profile.Volunteers ??= new List<VolunteerRecord>();
        profile.GachaSteps ??= new List<GachaStepRecord>();
        profile.GachaWishes ??= new List<GachaWishRecord>();
        profile.Gachas ??= new List<GachaRecord>();
        profile.ShopProducts ??= new List<ShopProductRecord>();
        profile.ViewedShopProductIds ??= new List<long>();
        profile.RegistrationLimitedShopProducts ??= new List<RegistrationLimitedShopProductRecord>();
        profile.ExchangeThings ??= new List<ExchangeThingRecord>();
        profile.LoginBonuses ??= new List<LoginBonusRecord>();
        profile.LoginBonusCollections ??= new List<LoginBonusCollectionRecord>();
        profile.Flashes ??= new List<FlashRecord>();
        profile.TacticCycleQuests ??= new List<TacticCycleQuestRecord>();
        profile.SpotAreaOpens ??= new List<SpotAreaOpenRecord>();
        profile.SpotMeetingCharacterMasterIds ??= new List<long>();
        profile.SpotCharacters ??= new List<SpotCharacterRecord>();
        profile.Trophies ??= new List<TrophyRecord>();
        profile.SdCharacters ??= new List<SdCharacterRecord>();
        profile.UnlockFunctionTutorialIds ??= new List<long>();
        profile.HomeBackgroundSlots ??= new List<HomeBackgroundSlotRecord>();
        profile.LevelLinkSlots ??= new List<LevelLinkSlotRecord>();
        profile.CharacterBases ??= new List<CharacterBaseRecord>();
    }

    private static bool StripSensitiveProperties(JsonNode node)
    {
        bool stripped = false;
        if (node is JsonObject obj)
        {
            foreach (string key in obj.Select(kv => kv.Key).ToList())
            {
                if (SensitiveKeys.Any(sk => string.Equals(sk, key, StringComparison.OrdinalIgnoreCase)))
                {
                    obj.Remove(key);
                    stripped = true;
                    continue;
                }

                if (obj[key] is JsonNode child && StripSensitiveProperties(child))
                {
                    stripped = true;
                }
            }
        }
        else if (node is JsonArray arr)
        {
            foreach (JsonNode? item in arr)
            {
                if (item is not null && StripSensitiveProperties(item))
                {
                    stripped = true;
                }
            }
        }

        return stripped;
    }

    public object?[] RollModuleGears(long moduleId, long moduleGearItemMasterId, IReadOnlyCollection<long>? lockGearIds)
    {
        lock (_sync)
        {
            HashSet<long>? lockSet = lockGearIds is not null ? new HashSet<long>(lockGearIds) : null;
            bool lockChanged = false;
            var existingByOrder = new Dictionary<int, ModuleGearRecord>();

            for (int i = 0; i < _profile.ModuleGears.Count; i++)
            {
                ModuleGearRecord g = _profile.ModuleGears[i];
                if (g.ModuleId != moduleId)
                {
                    continue;
                }

                if (lockSet is not null)
                {
                    bool shouldLock = lockSet.Contains(g.Id);
                    if (g.IsLocked != shouldLock)
                    {
                        g = g with { IsLocked = shouldLock };
                        _profile.ModuleGears[i] = g;
                        lockChanged = true;
                    }
                }

                existingByOrder[g.Order] = g;
            }

            if (lockChanged)
            {
                SaveToDiskLocked();
            }

            var pending = new List<(int Order, long EffectMasterId, long ItemMasterId, bool IsLocked, string Title, int EffectType, float EffectValue, int Rank)>(3);
            var results = new object?[3];
            long fallbackEffectId = _moduleGearEffects.Count > 0 ? _moduleGearEffects[0].EffectId : 1L;

            for (int order = 1; order <= 3; order++)
            {
                if (existingByOrder.TryGetValue(order, out ModuleGearRecord? existing) && existing.IsLocked)
                {
                    (string title, int effectType, float effectValue, int rank) = DescribeGearEffect(existing.ModuleGearEffectMasterId, order);
                    pending.Add((order, existing.ModuleGearEffectMasterId, existing.ModuleGearItemMasterId, true, title, effectType, effectValue, rank));
                    results[order - 1] = new object?[] { order, title, effectType, effectValue, rank };
                    continue;
                }

                long effectId = fallbackEffectId;
                if (_moduleGearEffects.Count > 0)
                {
                    int pick = Random.Shared.Next(_moduleGearEffects.Count);
                    effectId = _moduleGearEffects[pick].EffectId;
                }
                else
                {
                    effectId = order;
                }

                (string newTitle, int newEffectType, float newEffectValue, int newRank) = DescribeGearEffect(effectId, order);
                pending.Add((order, effectId, moduleGearItemMasterId, false, newTitle, newEffectType, newEffectValue, newRank));
                results[order - 1] = new object?[] { order, newTitle, newEffectType, newEffectValue, newRank };
            }

            _pendingModuleGears[moduleId] = pending;
            return results;
        }
    }

    public object?[] AcceptModuleGears(long moduleId)
    {
        lock (_sync)
        {
            if (!_pendingModuleGears.TryGetValue(moduleId, out var pending) || pending.Count == 0)
            {
                return Array.Empty<object?>();
            }

            long nextId = _profile.ModuleGears.Count > 0 ? _profile.ModuleGears.Max(g => g.Id) + 1 : 300001L;
            var present = new List<object?>(pending.Count);

            foreach (var entry in pending)
            {
                int idx = _profile.ModuleGears.FindIndex(g => g.ModuleId == moduleId && g.Order == entry.Order);
                ModuleGearRecord updated;
                if (idx >= 0)
                {
                    ModuleGearRecord existing = _profile.ModuleGears[idx];
                    updated = existing with
                    {
                        IsLocked = entry.IsLocked,
                        ModuleGearEffectMasterId = entry.EffectMasterId,
                        ModuleGearItemMasterId = entry.ItemMasterId,
                    };
                    _profile.ModuleGears[idx] = updated;
                }
                else
                {
                    updated = new ModuleGearRecord(nextId++, moduleId, entry.Order, entry.IsLocked, entry.EffectMasterId, entry.ItemMasterId);
                    _profile.ModuleGears.Add(updated);
                }

                present.Add(new object?[]
                {
                    226,
                    new object?[]
                    {
                        updated.Id,
                        updated.ModuleId,
                        updated.Order,
                        updated.IsLocked,
                        updated.ModuleGearEffectMasterId,
                        updated.ModuleGearItemMasterId,
                    },
                });
            }

            _pendingModuleGears.Remove(moduleId);
            SaveToDiskLocked();
            return present.ToArray();
        }
    }

    private (string Title, int EffectType, float EffectValue, int Rank) DescribeGearEffect(long effectMasterId, int order)
    {
        if (_moduleGearEffectById.TryGetValue(effectMasterId, out var eff))
        {
            if (_moduleGearMasters.TryGetValue(eff.GearMasterId, out var master))
            {
                return (master.Title, master.EffectType, eff.EffectValue, eff.Rank);
            }

            return ($"Gear {eff.GearMasterId}", 1, eff.EffectValue, eff.Rank);
        }

        return order switch
        {
            1 => ("ATK Boost", 1, 120.0f, 3),
            2 => ("CRIT Rate", 2, 4.5f, 3),
            _ => ("HP Boost", 3, 450.0f, 2),
        };
    }

    public (string CharName, string CardTitle) GetCharacterDisplay(long charMasterId)
    {
        if (_charMasterInfoById.TryGetValue(charMasterId, out var info))
        {
            string charName = _charBaseNameById.TryGetValue(info.BaseId, out string? n) ? n : $"Unit {charMasterId}";
            return (charName, string.IsNullOrWhiteSpace(info.CardTitle) ? charName : info.CardTitle);
        }

        return ($"Unit {charMasterId}", $"Unit {charMasterId}");
    }

    public BattleStageSpec? GetBattleStage(long questId) => _battleCatalog.GetStage(questId);

    public MasterBattleCatalog.CharStatRow? GetCharacterBattleStats(long charMasterId) =>
        _battleCatalog.GetCharacterStats(charMasterId);

    public (long LocationMasterId, int MaxSequence)? AdvanceLocationForEpisode(long episodeId, long? locationId = null)
    {
        var node = _battleCatalog.GetLocationNodeForEpisode(episodeId, locationId);
        if (node is null) return null;
        int finalSeq = node.Value.Sequence;
        UpdateProfile(p =>
        {
            int idx = p.Locations.FindIndex(l => l.LocationMasterId == node.Value.LocationMasterId);
            if (idx >= 0)
            {
                finalSeq = Math.Max(p.Locations[idx].MaxSequence, node.Value.Sequence);
                p.Locations[idx] = p.Locations[idx] with { MaxSequence = finalSeq };
            }
            else
            {
                p.Locations.Add(new LocationClearRecord(node.Value.LocationMasterId, node.Value.Sequence));
            }
            return true;
        });
        return (node.Value.LocationMasterId, finalSeq);
    }

    public (int NormalSeq, int NormalMax, int HardSeq, int HardMax) GetMainQuestProgress()
    {
        lock (_sync)
        {
            int normalSeq = _profile.Locations.FirstOrDefault(l => l.LocationMasterId == 10001L)?.MaxSequence ?? 0;
            int hardSeq = _profile.Locations.FirstOrDefault(l => l.LocationMasterId == 10002L)?.MaxSequence ?? 0;
            int normalMax = Math.Max(_battleCatalog.GetMaxSequence(10001L), normalSeq);
            int hardMax = Math.Max(_battleCatalog.GetMaxSequence(10002L), hardSeq);
            return (normalSeq, normalMax, hardSeq, hardMax);
        }
    }

    public void SetMainQuestSequences(int? normalSeq, int? hardSeq)
    {
        UpdateProfile(p =>
        {
            if (normalSeq is int nSeq)
            {
                int clamped = Math.Max(0, nSeq);
                int idx = p.Locations.FindIndex(l => l.LocationMasterId == 10001L);
                if (idx >= 0) p.Locations[idx] = p.Locations[idx] with { MaxSequence = clamped };
                else p.Locations.Add(new LocationClearRecord(10001L, clamped));
            }

            if (hardSeq is int hSeq)
            {
                int clamped = Math.Max(0, hSeq);
                int idx = p.Locations.FindIndex(l => l.LocationMasterId == 10002L);
                if (idx >= 0) p.Locations[idx] = p.Locations[idx] with { MaxSequence = clamped };
                else p.Locations.Add(new LocationClearRecord(10002L, clamped));
            }

            return true;
        });
    }

    public IReadOnlyList<(long Id, string Name, string Description, string AssetId, int Rarity)> PickMazeRelics(int count)
    {
        if (_mazeRelics.Count == 0)
        {
            return new[]
            {
                (1001L, "Vital Core", "All allies recover 4% HP at battle start.", "1001", 2),
                (1002L, "Strike Core", "Increases all allies' ATK.", "1002", 2),
                (1003L, "Guard Core", "Increases all allies' DEF.", "1003", 2),
            };
        }

        var picked = new List<(long Id, string Name, string Description, string AssetId, int Rarity)>(count);
        for (int i = 0; i < count; i++)
        {
            picked.Add(_mazeRelics[Random.Shared.Next(_mazeRelics.Count)]);
        }
        return picked;
    }

    private static string? ReadLocalizedDictValue(object? dictObj, int preferredKey)
    {
        if (dictObj is not System.Collections.IDictionary dict || dict.Count == 0)
        {
            return null;
        }

        foreach (System.Collections.DictionaryEntry entry in dict)
        {
            if (entry.Key is not null && Convert.ToInt32(entry.Key) == preferredKey)
            {
                return entry.Value?.ToString();
            }
        }

        foreach (System.Collections.DictionaryEntry entry in dict)
        {
            return entry.Value?.ToString();
        }

        return null;
    }

    public string GetMazeBackgroundAssetId(long mazeId) =>
        _mazeBackgroundById.TryGetValue(mazeId, out string? bg) ? bg : "60010";

    public string GetMazeRouteAssetId(int routeType, string fallback = "101") =>
        _mazeRouteAssetByType.TryGetValue(routeType, out string? asset) ? asset : fallback;

    public bool TryGetExchangeThingMaster(
        long exchangeThingMasterId,
        out long exchangeMasterId,
        out int thingType,
        out long thingId,
        out int thingQuantity)
    {
        if (_exchangeThingsById.TryGetValue(exchangeThingMasterId, out var info))
        {
            exchangeMasterId = info.ExchangeMasterId;
            thingType = info.ThingType;
            thingId = info.ThingId;
            thingQuantity = info.ThingQuantity;
            return true;
        }

        exchangeMasterId = exchangeThingMasterId / 10L;
        thingType = 1;
        thingId = 10001L;
        thingQuantity = 1;
        return false;
    }

    public SnsPostBranchSelectionRecord SetSnsBranchSelection(long branchId, long selectionId)
    {
        lock (_sync)
        {
            int idx = _profile.SnsPostBranchSelections.FindIndex(b => b.SnsPostBranchMasterId == branchId);
            SnsPostBranchSelectionRecord updated;
            if (idx >= 0)
            {
                updated = _profile.SnsPostBranchSelections[idx] with { SnsPostBranchSelectionMasterId = selectionId };
                _profile.SnsPostBranchSelections[idx] = updated;
            }
            else
            {
                updated = new SnsPostBranchSelectionRecord(branchId, branchId, selectionId);
                _profile.SnsPostBranchSelections.Add(updated);
            }

            SaveToDiskLocked();
            return updated;
        }
    }

    public SnsTimelineRecord MarkSnsTimelineRead(long timelineMasterId)
    {
        lock (_sync)
        {
            int idx = _profile.SnsTimelines.FindIndex(t => t.SnsTimelineMasterId == timelineMasterId);
            SnsTimelineRecord updated;
            if (idx >= 0)
            {
                updated = _profile.SnsTimelines[idx] with { IsFinished = true };
                _profile.SnsTimelines[idx] = updated;
            }
            else
            {
                updated = new SnsTimelineRecord(timelineMasterId, timelineMasterId, Sequence: 1, IsFinished: true);
                _profile.SnsTimelines.Add(updated);
            }

            SaveToDiskLocked();
            return updated;
        }
    }

    public TalkRecord MarkTalkFinished(long talkMasterId)
    {
        lock (_sync)
        {
            int idx = _profile.Talks.FindIndex(t => t.TalkMasterId == talkMasterId);
            TalkRecord updated;
            if (idx >= 0)
            {
                updated = _profile.Talks[idx] with { IsFinish = true };
                _profile.Talks[idx] = updated;
            }
            else
            {
                updated = new TalkRecord(talkMasterId, talkMasterId, IsFinish: true);
                _profile.Talks.Add(updated);
            }

            SaveToDiskLocked();
            return updated;
        }
    }

    private void SaveToDiskLocked()
    {
        string json = JsonSerializer.Serialize(_profile, JsonOptions);
        IoHelpers.WriteTextAtomic(_savePath, json);
    }

    public bool IsJpCollabPreviewEnabled()
    {
        lock (_sync)
        {
            return _profile.EnableJpCollabPreview;
        }
    }

    public bool SetJpCollabPreviewEnabled(bool enabled)
    {
        lock (_sync)
        {
            _profile.EnableJpCollabPreview = enabled;
            SaveToDiskLocked();
            return _profile.EnableJpCollabPreview;
        }
    }

    public bool IsDisableMosaicEnabled()
    {
        lock (_sync)
        {
            return _profile.DisableMosaic;
        }
    }

    public bool SetDisableMosaicEnabled(bool enabled)
    {
        lock (_sync)
        {
            _profile.DisableMosaic = enabled;
            SaveToDiskLocked();
            return _profile.DisableMosaic;
        }
    }

    public IReadOnlyDictionary<long, string> GetEventReruns()
    {
        lock (_sync)
        {
            return new Dictionary<long, string>(_profile.EventReruns);
        }
    }

    public string? SetEventRerun(long eventId, DateTimeOffset? startUtc)
    {
        lock (_sync)
        {
            if (startUtc is DateTimeOffset ts)
            {
                string iso = ts.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss+00:00", System.Globalization.CultureInfo.InvariantCulture);
                _profile.EventReruns[eventId] = iso;
                SaveToDiskLocked();
                return iso;
            }

            _profile.EventReruns.Remove(eventId);
            SaveToDiskLocked();
            return null;
        }
    }

    public void ClearEventReruns()
    {
        lock (_sync)
        {
            _profile.EventReruns.Clear();
            SaveToDiskLocked();
        }
    }

    public int ResetLocationSequences(IReadOnlyCollection<long> locationIds)
    {
        if (locationIds.Count == 0)
        {
            return 0;
        }

        int updated = 0;
        UpdateProfile(p =>
        {
            foreach (long locId in locationIds)
            {
                int idx = p.Locations.FindIndex(l => l.LocationMasterId == locId);
                if (idx >= 0)
                {
                    p.Locations[idx] = p.Locations[idx] with { MaxSequence = 0 };
                    updated++;
                }
            }

            return updated > 0;
        });
        return updated;
    }
}
