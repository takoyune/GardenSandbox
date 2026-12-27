using System.Collections.Concurrent;
using PrivateServer.Battle;
using PrivateServer.State;

namespace PrivateServer.Endpoints;

/// <summary>
/// Maps offline PvE battle, Maze exploration, and MG Battle (PvP) endpoints.
/// </summary>
public static class BattleMazeAndArenaEndpoints
{
    private sealed class ActiveMazeSession
    {
        public long MazeId { get; set; } = 1L;
        public long MazeLevelMasterId { get; set; } = 10001L;
        public long PartyId { get; set; }
        public int CurrentStep { get; set; } = 1;
        public int TotalSteps { get; set; } = 5;
        public int OreAmount { get; set; } = 100;
        public int Phase { get; set; } = 1; // 1=NoActiveMaze, 2=RouteSelection, 3=Battle, 4=RelicSelection
        public bool Active { get; set; }
        public List<(long Id, string Name, string Description, string AssetId, int Rarity)> OwnedRelics { get; } = new();
        public List<(long Id, string Name, string Description, string AssetId, int Rarity)> RelicChoices { get; set; } = new();
    }

    private static readonly ConcurrentDictionary<long, ActiveMazeSession> MazeSessions = new();

    public static IEndpointRouteBuilder MapBattleMazeAndArenaEndpoints(this IEndpointRouteBuilder app)
    {
        MapBattleEndpoints(app);
        MapMazeEndpoints(app);
        MapMgBattleEndpoints(app);
        return app;
    }

    private static void MapBattleEndpoints(IEndpointRouteBuilder app)
    {
        app.MapPost("/api/battle/start", async (HttpRequest req, SaveStore saveStore, ILoggerFactory loggerFactory) =>
        {
            object?[] body = await MsgPackResults.ReadBodyArrayAsync(req);
            long partyId = body.Length > 0 ? (MsgPackResults.ToNullableLong(body[0]) ?? 0L) : 0L;
            long questId = body.Length > 1 ? (MsgPackResults.ToNullableLong(body[1]) ?? 0L) : 0L;
            (object?[] result, object?[]? present) = ExecuteOfflineBattle(saveStore, includeMgResult: false, partyId: partyId, questId: questId, logger: loggerFactory.CreateLogger("PrivateServer.Battle"));
            return MsgPackResults.Ok(result, present: present);
        });

        app.MapPost("/api/battle/start-composite-tactic", (SaveStore saveStore) =>
            MsgPackResults.Ok(ExecuteOfflineBattle(saveStore, includeMgResult: false).Result));

        app.MapPost("/api/battle/start-total-war", (SaveStore saveStore) =>
            MsgPackResults.Ok(ExecuteOfflineBattle(saveStore, includeMgResult: false).Result));

        app.MapPost("/api/battle/start-debug", (SaveStore saveStore) =>
            MsgPackResults.Ok(ExecuteOfflineBattle(saveStore, includeMgResult: false).Result));

        app.MapPost("/api/battle/start-debug-json", (SaveStore saveStore) =>
            MsgPackResults.Ok(ExecuteOfflineBattle(saveStore, includeMgResult: false).Result));

        app.MapPost("/api/locations/{mLocationId:long}/viewChangeStage", (long mLocationId) =>
            MsgPackResults.Ok(MsgPackResults.Bool(true)));
    }

    private static void MapMazeEndpoints(IEndpointRouteBuilder app)
    {
        app.MapPost("/api/maze/combatPowers", (SaveStore saveStore) =>
        {
            SaveProfile profile = saveStore.GetProfile();
            object?[][] ratings = profile.Characters
                .Select(c => new object?[] { c.Id, c.CombatPower })
                .ToArray();
            return MsgPackResults.Ok(ratings);
        });

        app.MapGet("/api/maze/{mazeId:long}/clears", (long mazeId) =>
        {
            object?[][] clears =
            {
                new object?[] { 1, true, 100.0f },
            };
            return MsgPackResults.Ok(clears);
        });

        app.MapPost("/api/maze/{mazeId:long}", (long mazeId, SaveStore saveStore) =>
        {
            ActiveMazeSession session = MazeSessions.GetOrAdd(mazeId, _ => new ActiveMazeSession { MazeId = mazeId, MazeLevelMasterId = mazeId * 10000L + 1L });
            return MsgPackResults.Ok(BuildMazeState(saveStore, saveStore.GetProfile(), session, justFinished: false));
        });

        app.MapPost("/api/maze/{mazeId:long}/start", async (long mazeId, HttpRequest req, SaveStore saveStore) =>
        {
            object?[] body = await MsgPackResults.ReadBodyArrayAsync(req);
            long partyId = body.Length > 0 ? (MsgPackResults.ToNullableLong(body[0]) ?? 0L) : 0L;
            int levelNum = body.Length > 1 ? (MsgPackResults.ToNullableInt(body[1]) ?? 1) : 1;
            ActiveMazeSession session = new()
            {
                MazeId = mazeId,
                MazeLevelMasterId = mazeId * 10000L + Math.Max(1, levelNum),
                PartyId = partyId,
                CurrentStep = 1,
                TotalSteps = 5,
                OreAmount = 150,
                Phase = 2,
                Active = true,
            };
            MazeSessions[mazeId] = session;
            return MsgPackResults.Ok(BuildMazeState(saveStore, saveStore.GetProfile(), session, justFinished: false));
        });

        app.MapPost("/api/maze/{mazeId:long}/command", async (long mazeId, HttpRequest req, SaveStore saveStore) =>
        {
            object?[] body = await MsgPackResults.ReadBodyArrayAsync(req);
            object?[] cmd = body.Length > 0 ? MsgPackResults.ToArray(body[0]) : Array.Empty<object?>();
            int cmdTag = cmd.Length > 0 ? (MsgPackResults.ToNullableInt(cmd[0]) ?? 1) : 1;

            ActiveMazeSession session = MazeSessions.GetOrAdd(mazeId, _ => new ActiveMazeSession { MazeId = mazeId, MazeLevelMasterId = mazeId * 10000L + 1L, Phase = 2, Active = true });
            bool justFinished = false;

            // CancelExplorationCommand=6, RetrieveCommand=4 -> end active run cleanly
            if (cmdTag is 4 or 6)
            {
                session.Active = false;
                session.Phase = 1;
                justFinished = cmdTag == 4;
            }
            else if (cmdTag == 0) // SelectOptionCommand
            {
                int optionId = 1;
                if (cmd.Length > 1)
                {
                    object?[] cmdArgs = MsgPackResults.ToArray(cmd[1]);
                    if (cmdArgs.Length > 0 && MsgPackResults.ToNullableInt(cmdArgs[0]) is int parsedOpt)
                    {
                        optionId = parsedOpt;
                    }
                }

                if (session.Phase == 2)
                {
                    if (optionId == 1)
                    {
                        // Playable BattlePhaseData (Phase=3)
                        session.Phase = 3;
                    }
                    else
                    {
                        AdvanceMazeStep(session, ref justFinished);
                    }
                }
                else if (session.Phase == 4)
                {
                    int idx = Math.Clamp(optionId - 1, 0, Math.Max(0, session.RelicChoices.Count - 1));
                    if (idx < session.RelicChoices.Count)
                    {
                        session.OwnedRelics.Add(session.RelicChoices[idx]);
                    }
                    session.RelicChoices.Clear();
                    AdvanceMazeStep(session, ref justFinished);
                }
                else
                {
                    AdvanceMazeStep(session, ref justFinished);
                }
            }
            else if (cmdTag == 1) // GoNextCommand
            {
                if (session.Phase == 3)
                {
                    // After battle finishes -> offer Relic Selection (Phase=4)
                    session.RelicChoices = saveStore.PickMazeRelics(3).ToList();
                    session.Phase = 4;
                }
                else
                {
                    session.RelicChoices.Clear();
                    AdvanceMazeStep(session, ref justFinished);
                }
            }
            else if (cmdTag is 2 or 3) // Accept / Decline
            {
                session.RelicChoices.Clear();
                AdvanceMazeStep(session, ref justFinished);
            }

            return MsgPackResults.Ok(BuildMazeState(saveStore, saveStore.GetProfile(), session, justFinished));
        });

        app.MapPost("/api/maze/{mazeId:long}/query", (long mazeId) =>
        {
            // MazeQueryResult union [tag=0 SimulateRelicCraftQueryResult, payload]
            object?[] queryResult = { 0, new object?[] { 1, 1, 3, 25.0f } };
            return MsgPackResults.Ok(new object?[] { queryResult });
        });

        app.MapPost("/api/maze/{mazeId:long}/editAfflictions", (long mazeId) =>
            MsgPackResults.Ok(MsgPackResults.Bool(true)));
    }

    private static void MapMgBattleEndpoints(IEndpointRouteBuilder app)
    {
        app.MapPost("/api/mg-battle/decide-opponents", (SaveStore saveStore) =>
            MsgPackResults.Ok(BuildMgBattleOpponents(saveStore.GetProfile())));

        app.MapPost("/api/mg-battle/change-opponent", (long? uMgBattleOpponentId, int? opponentSelectType, SaveStore saveStore) =>
            MsgPackResults.Ok(BuildMgBattleOpponents(saveStore.GetProfile())));

        app.MapPost("/api/mg-battle/start", (long? uMgBattleOpponentId, SaveStore saveStore) =>
            MsgPackResults.Ok(ExecuteOfflineBattle(saveStore, includeMgResult: true).Result));

        app.MapPost("/api/mg-battle/change-event-entry", (bool? isEventEntryGranted) =>
            MsgPackResults.Ok(MsgPackResults.Bool(true)));
    }

    private static (object?[] Result, object?[]? Present) ExecuteOfflineBattle(SaveStore saveStore, bool includeMgResult, long partyId = 0L, long questId = 0L, ILogger? logger = null)
    {
        SaveProfile profile = saveStore.GetProfile();
        List<CharacterRecord> partyChars = ResolveMazePartyCharacters(profile, partyId);
        List<BattleUnitSpec> allies = BuildAllySpecs(saveStore, partyChars);
        BattleStageSpec? stage = questId > 0 ? saveStore.GetBattleStage(questId) : null;
        IReadOnlyList<BattleUnitSpec> enemies = stage?.Enemies ?? DefaultFallbackEnemies();
        int seed = questId > 0 ? unchecked((int)(questId ^ (partyId << 16))) : 1337;
        string bgm = stage?.BgmAssetId ?? "15";
        string fieldConfigJson = ResolveBattlefieldConfigJson(stage, includeMgResult);

        BattleSimulationResult sim = BattleSimulator.Simulate(allies, enemies, seed: seed, bgmAssetId: bgm, fieldConfigJson: fieldConfigJson);
        logger?.LogInformation(
            "[BattleStart] partyId={PartyId} questId={QuestId} stage={Stage} loc={LocId} seq={Seq} allies={Allies} enemies={Enemies} turns={Turns} events={Events} isWin={IsWin}",
            partyId,
            questId,
            stage?.Name ?? "fallback",
            stage?.LocationMasterId ?? 0L,
            stage?.Sequence ?? 0,
            allies.Count,
            enemies.Count,
            sim.TurnsPlayed,
            sim.Events.Length,
            sim.IsWin);

        object?[] rewards = Array.Empty<object?>();
        object?[]? present = null;
        if (sim.IsWin)
        {
            long advancedLocId = 0L;
            int advancedSeq = 0;
            saveStore.UpdateProfile(p =>
            {
                p.Currency.Money += 2500;
                p.User.RankPoint += 100;
                if (stage is not null && stage.LocationMasterId > 0 && stage.Sequence > 0)
                {
                    int idx = p.Locations.FindIndex(l => l.LocationMasterId == stage.LocationMasterId);
                    if (idx >= 0)
                    {
                        int nextSeq = Math.Max(p.Locations[idx].MaxSequence, stage.Sequence);
                        p.Locations[idx] = p.Locations[idx] with { MaxSequence = nextSeq };
                        advancedLocId = stage.LocationMasterId;
                        advancedSeq = nextSeq;
                    }
                    else
                    {
                        p.Locations.Add(new LocationClearRecord(stage.LocationMasterId, stage.Sequence));
                        advancedLocId = stage.LocationMasterId;
                        advancedSeq = stage.Sequence;
                    }
                }
                return true;
            });

            if (advancedLocId > 0)
            {
                object?[] locDto = { advancedLocId, advancedLocId, advancedSeq, advancedSeq + 1, new object?[] { DateTimeOffset.UtcNow.ToString("O"), 540 }, 0 };
                present = new object?[] { new object?[] { 75, locDto } };
            }

            rewards = new object?[]
            {
                MsgPackResults.ReceivedThing(5, 0L, 2500),
                MsgPackResults.ReceivedThing(7, 0L, 100),
            };
        }

        object?[] battleResult = { sim.IsWin, rewards };
        object?[]? mgResult = includeMgResult
            ? new object?[] { 1000, 1000, 500, 1500, 4000 }
            : null;

        object?[] result =
        {
            sim.Events,
            battleResult,
            null,
            true,
            null,
            mgResult,
            null,
        };
        return (result, present);
    }

    private static List<BattleUnitSpec> BuildAllySpecs(SaveStore saveStore, List<CharacterRecord> partyChars)
    {
        var specs = new List<BattleUnitSpec>(partyChars.Count);
        for (int i = 0; i < partyChars.Count; i++)
        {
            CharacterRecord c = partyChars[i];
            (string charName, string cardTitle) = saveStore.GetCharacterDisplay(c.CharacterMasterId);
            MasterBattleCatalog.CharStatRow? row = saveStore.GetCharacterBattleStats(c.CharacterMasterId);
            double ratio = Math.Clamp((c.Level - 1) / 199.0, 0.0, 1.0);
            long hp = row is null ? Math.Max(5000L, c.Level * 60L) : (long)Math.Round(row.MinHp + (row.MaxHp - row.MinHp) * ratio);
            long atk = row is null ? Math.Max(1000L, c.Level * 30L) : (long)Math.Round(row.MinAtk + (row.MaxAtk - row.MinAtk) * ratio);
            long def = row is null ? Math.Max(500L, c.Level * 15L) : (long)Math.Round(row.MinDef + (row.MaxDef - row.MinDef) * ratio);
            long spd = row is null ? 500L : (long)Math.Round(row.MinSpd + (row.MaxSpd - row.MinSpd) * ratio);

            specs.Add(new BattleUnitSpec(
                MasterId: c.CharacterMasterId,
                DataId: c.Id,
                Name: cardTitle,
                BaseName: charName,
                AssetId: row?.AssetId ?? c.CharacterMasterId.ToString(),
                ModelAssetId: row?.AssetId ?? c.CharacterMasterId.ToString(),
                Team: 1,
                Position: i + 1,
                Level: Math.Max(1, c.Level),
                Rarity: c.Rarity,
                Attribute: row?.Attribute ?? 1,
                RoleType: 1,
                CombatPower: Math.Max(1000, c.CombatPower),
                MaxHp: Math.Max(100L, hp),
                Atk: Math.Max(10L, atk),
                Def: Math.Max(0L, def),
                Spd: Math.Max(1L, spd),
                CritRate: row?.CritRate ?? 0.15f,
                ConfigurationJson: null,
                Type: 1));
        }

        return specs;
    }

    private static readonly string[] StoryFieldRotation =
    {
        "Maze",
        "TrainingGround",
        "CityDowntown",
        "Harbor",
        "Mountain",
        "CityDowntown_Cloudysky",
        "LOC_UnderGround",
        "MassDriver_Inside",
        "MassDriver_Top",
        "Harbor_Night",
        "Mountain_Night",
        "Iwafune",
        "Serenosia_General",
        "Mountain_Snow",
    };

    private static string ResolveBattlefieldConfigJson(BattleStageSpec? stage, bool includeMgResult)
    {
        if (includeMgResult)
        {
            return "{\"FieldAssetId\":\"Coliseum\",\"FieldVisualEffectsAssetIds\":[\"BattleDust\"]}";
        }

        if (stage is null)
        {
            return "{\"FieldAssetId\":\"Simulation_General\",\"FieldVisualEffectsAssetIds\":[\"BattleDust\"]}";
        }

        // Simulation attribute towers (11001..11005)
        string field = stage.LocationMasterId switch
        {
            11001L => "Simulation_General",
            11002L => "Simulation_Aggressive",
            11003L => "Simulation_Cute",
            11004L => "Simulation_Smart",
            11005L => "Simulation",
            10001L or 10002L => stage.ChapterMasterId == 100001L
                ? "Maze"
                : StoryFieldRotation[(int)(Math.Abs(stage.ChapterMasterId) % StoryFieldRotation.Length)],
            _ => "Simulation_General",
        };

        string vfx = field.StartsWith("Maze", StringComparison.Ordinal)
            ? "[\"BattleSmoke\",\"BattleDust\"]"
            : "[\"BattleDust\"]";
        return $"{{\"FieldAssetId\":\"{field}\",\"FieldVisualEffectsAssetIds\":{vfx}}}";
    }

    private static BattleUnitSpec[] DefaultFallbackEnemies() =>
        new[]
        {
            new BattleUnitSpec(
                MasterId: 112130152L,
                DataId: 112130152L,
                Name: "Zakkera",
                BaseName: "Zakkera",
                AssetId: "e112103",
                ModelAssetId: "e112103",
                Team: 2,
                Position: 1,
                Level: 1,
                Rarity: 1,
                Attribute: 3,
                RoleType: 2,
                CombatPower: 2548,
                MaxHp: 400L,
                Atk: 300L,
                Def: 250L,
                Spd: 228L,
                CritRate: 0.12f,
                ConfigurationJson: "{\"MecanimScale\":1.28}",
                Type: 1),
        };

    private static void AdvanceMazeStep(ActiveMazeSession session, ref bool justFinished)
    {
        if (session.CurrentStep >= session.TotalSteps)
        {
            session.Active = false;
            session.Phase = 1;
            justFinished = true;
        }
        else
        {
            session.CurrentStep++;
            session.OreAmount += 50;
            session.Phase = 2;
        }
    }

    private static object?[] BuildMazeState(SaveStore saveStore, SaveProfile profile, ActiveMazeSession session, bool justFinished)
    {
        int phase = session.Active ? session.Phase : 1; // 1=NoActiveMaze, 2=RouteSelection, 3=Battle, 4=RelicSelection
        int battleRouteType = session.CurrentStep >= session.TotalSteps ? 3 : 1;
        string battleAsset = battleRouteType == 3 ? "boss" : "battle";
        string restAsset = "rest";
        string bgAsset = session.MazeId == 1L ? "60020" : saveStore.GetMazeBackgroundAssetId(session.MazeId);
        List<CharacterRecord> partyChars = ResolveMazePartyCharacters(profile, session.PartyId);

        object?[] phaseData = phase switch
        {
            3 => new object?[]
            {
                3, // BattlePhaseData: [Events, IsSuccess, DebugData, ExceptionMessage]
                new object?[]
                {
                    BuildOfflineBattleEvents(saveStore, partyChars),
                    true,
                    null,
                    null,
                },
            },
            4 => new object?[]
            {
                4, // RelicSelectionPhaseData: [Options]
                new object?[]
                {
                    session.RelicChoices
                        .Select((r, i) => new object?[] { i + 1, r.Name, r.AssetId, r.Description, r.Rarity, 1 })
                        .ToArray(),
                },
            },
            2 => new object?[]
            {
                2, // RouteSelectionPhaseData: [Options, Steps]
                new object?[]
                {
                    new object?[]
                    {
                        new object?[] { 1, battleRouteType, battleAsset, battleRouteType == 3 ? "Boss Battle" : "Battle", Array.Empty<object?>(), null, Array.Empty<object?>(), Array.Empty<long>() },
                        new object?[] { 2, 7, restAsset, "Rest", Array.Empty<object?>(), null, Array.Empty<object?>(), Array.Empty<long>() },
                    },
                    new object?[]
                    {
                        new object?[]
                        {
                            new object?[]
                            {
                                new object?[] { battleRouteType, battleAsset, battleRouteType == 3 ? "Boss Battle" : "Battle", true },
                            },
                        },
                    },
                },
            },
            _ => new object?[]
            {
                1, // NoActiveMazePhaseData
                new object?[] { false, Array.Empty<object?>(), Array.Empty<object?>(), Array.Empty<object?>(), justFinished },
            },
        };

        object?[][] mazeChars = partyChars
            .Select((c, idx) => new object?[]
            {
                c.Id,
                c.Id,
                c.CharacterMasterId,
                idx + 1,
                100,
                100,
                c.Level,
                false,
                false,
                c.Rarity,
                Array.Empty<int>(),
                c.AffectionLevel,
                Array.Empty<object?>(),
            })
            .ToArray();

        return new object?[]
        {
            session.MazeLevelMasterId,
            phase,
            phaseData,
            session.OreAmount,
            bgAsset,
            "10016",
            new object?[] { 0L, 0L, 0L, 0L, 0.0f },
            new object?[] { 0L, 0L, 0L, 0L, 0.0f },
            mazeChars,
            Array.Empty<object?>(), // Memories
            session.OwnedRelics
                .Select((r, i) => new object?[] { (long)(i + 1), r.Id, r.Name, r.Description, r.AssetId, r.Rarity, 1, 0 })
                .ToArray(),
            new object?[] { session.CurrentStep, session.TotalSteps }, // MazeProgress
            Array.Empty<object?>(), // Items
            Array.Empty<object?>(), // MazeNotifications
        };
    }

    private static List<CharacterRecord> ResolveMazePartyCharacters(SaveProfile profile, long partyId)
    {
        var result = new List<CharacterRecord>(5);
        long targetPartyId = partyId;
        if (targetPartyId <= 0)
        {
            PartyRecord? mazeParty = profile.Parties.FirstOrDefault(p => p.Type == 14) ?? profile.Parties.FirstOrDefault();
            if (mazeParty is not null)
            {
                targetPartyId = mazeParty.Id;
            }
        }

        if (targetPartyId > 0)
        {
            foreach (PartyCharacterRecord slot in profile.PartyCharacters
                .Where(pc => pc.PartyId == targetPartyId && pc.CharacterId is long)
                .OrderBy(pc => pc.Position))
            {
                CharacterRecord? ch = profile.Characters.FirstOrDefault(c => c.Id == slot.CharacterId || c.CharacterMasterId == slot.CharacterId);
                if (ch is not null)
                {
                    result.Add(ch);
                }
            }
        }

        if (result.Count == 0)
        {
            result.AddRange(profile.Characters.Take(5));
        }

        return result.Take(5).ToList();
    }

    private static object?[] BuildOfflineBattleEvents(SaveStore saveStore, List<CharacterRecord> partyChars)
    {
        var events = new List<object?>();
        var pawns = new List<object?>();
        var pawnSpawns = new List<object?>();
        var playerViews = new List<object?>();

        for (int i = 0; i < partyChars.Count; i++)
        {
            CharacterRecord c = partyChars[i];
            long pawnId = i + 1;
            int pos = i + 1;
            (string charName, string cardTitle) = saveStore.GetCharacterDisplay(c.CharacterMasterId);
            long hp = Math.Max(5000L, c.Level * 60L);
            long atk = Math.Max(1000L, c.Level * 30L);
            long def = Math.Max(500L, c.Level * 15L);
            long spd = 500L;

            pawns.Add(new object?[]
            {
                new object?[] { pawnId },
                new object?[] { 1, c.CharacterMasterId },
                cardTitle,
                c.CharacterMasterId.ToString(),
                1,
                c.CharacterMasterId.ToString(),
                null,
                new object?[] { 1, c.Id },
                c.Level,
                0,
                null,
                c.Rarity,
                5,
                Math.Max(1000, c.CombatPower),
                new object?[] { hp, atk, def, spd, 0.15f },
                1,
                charName,
                null,
                null,
            });
            pawnSpawns.Add(new object?[] { new object?[] { pawnId }, 1, null, 1 });
            playerViews.Add(MakePawnView(pawnId, 1, pos, hp, hp, atk, def, spd, 0.15f));
        }

        long enemyPawnId = 6L;
        long enemyMaxHp = 3000L;
        pawns.Add(new object?[]
        {
            new object?[] { enemyPawnId },
            new object?[] { 2, 102140201L },
            "Nyokanyoka",
            "e102104",
            4,
            "e102104",
            null,
            new object?[] { 2, 10214020113L },
            1,
            0,
            "{\"MecanimScale\":2.06}",
            1,
            1,
            3391,
            new object?[] { enemyMaxHp, 470L, 95L, 341L, 0.12f },
            1,
            null,
            null,
            null,
        });
        pawnSpawns.Add(new object?[] { new object?[] { enemyPawnId }, 1, null, 1 });

        object?[] masterDataView =
        {
            pawns.ToArray(),
            new object?[] { new object?[] { new object?[] { 1001L }, "Attack", 1, 1, null } },
            Array.Empty<string>(),
            Array.Empty<object?>(),
            "{\"FieldAssetId\":\"Maze\",\"FieldVisualEffectsAssetIds\":[\"BattleSmoke\",\"BattleDust\"]}",
            Array.Empty<object?>(),
            "10016",
            1,
            pawnSpawns.ToArray(),
        };

        events.Add(new object?[] { 0, new object?[] { 0, masterDataView } });
        foreach (object? pv in playerViews)
        {
            events.Add(new object?[] { 1, new object?[] { 2, pv, null, "" } });
        }

        object?[] enemyAliveView = MakePawnView(enemyPawnId, 2, 1, enemyMaxHp, enemyMaxHp, 470L, 95L, 341L, 0.12f);
        events.Add(new object?[] { 1, new object?[] { 2, enemyAliveView, null, "" } });
        events.Add(new object?[] { 6, new object?[] { 4, 1, 1, false, 1 } });
        events.Add(new object?[] { 6, new object?[] { 4, 1, 1, false, 2 } });
        events.Add(new object?[] { 7, new object?[] { 10, 1, 10 } });

        int tick = 15;
        if (playerViews.Count > 0)
        {
            events.Add(new object?[] { 5, new object?[] { tick, playerViews[0], new object?[] { 1001L }, new object?[] { enemyPawnId } } });
            object?[] enemyDeadView = MakePawnView(enemyPawnId, 2, 1, 0L, enemyMaxHp, 470L, 95L, 341L, 0.12f);
            events.Add(new object?[] { 2, new object?[] { tick + 10, enemyDeadView, enemyMaxHp, 0, null, playerViews[0], 1, null, null } });
            events.Add(new object?[] { 3, new object?[] { tick + 10, enemyDeadView } });
            tick += 20;
        }

        events.Add(new object?[] { 8, new object?[] { tick + 15, 1 } });
        return events.ToArray();
    }

    private static object?[] MakePawnView(long pawnId, int team, int pos, long hp, long maxHp, long atk, long def, long spd, float crit) =>
        new object?[]
        {
            new object?[] { pawnId },
            team,
            new object?[] { hp, maxHp, 0, 0, 0, 0, 0.0f, 0, atk, def, spd, crit, 0, 0, 0 },
            new object?[] { team, 1, pos },
            0,
            0,
            null,
            null,
            null,
            null,
            null,
        };

    private static object?[] BuildMgBattleOpponents(SaveProfile profile)
    {
        long leadCharMasterId = profile.Characters.Count > 0 ? profile.Characters[0].CharacterMasterId : 100201L;
        var parties = new object?[3];
        for (int i = 0; i < 3; i++)
        {
            long oppId = 900100L + i;
            object?[] opp =
            {
                oppId,
                1L,
                leadCharMasterId,
                profile.User.TrophyMasterId,
                0, // None
                1200 + i * 150,
                $"SimOpponent{i + 1}",
                1,
                50,
            };

            object?[][] oppChars = profile.Characters
                .Take(5)
                .Select((c, slot) => new object?[] { c.CharacterMasterId, slot + 1, c.Level, c.Rarity, c.CombatPower })
                .ToArray();

            parties[i] = new object?[] { opp, oppChars };
        }

        return new object?[] { parties };
    }
}
