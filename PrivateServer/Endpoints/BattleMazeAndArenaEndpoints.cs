using System.Collections.Concurrent;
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
        app.MapPost("/api/battle/start", (SaveStore saveStore) =>
            MsgPackResults.Ok(ExecuteOfflineBattle(saveStore, includeMgResult: false)));

        app.MapPost("/api/battle/start-composite-tactic", (SaveStore saveStore) =>
            MsgPackResults.Ok(ExecuteOfflineBattle(saveStore, includeMgResult: false)));

        app.MapPost("/api/battle/start-total-war", (SaveStore saveStore) =>
            MsgPackResults.Ok(ExecuteOfflineBattle(saveStore, includeMgResult: false)));

        app.MapPost("/api/battle/start-debug", (SaveStore saveStore) =>
            MsgPackResults.Ok(ExecuteOfflineBattle(saveStore, includeMgResult: false)));

        app.MapPost("/api/battle/start-debug-json", (SaveStore saveStore) =>
            MsgPackResults.Ok(ExecuteOfflineBattle(saveStore, includeMgResult: false)));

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
            MsgPackResults.Ok(ExecuteOfflineBattle(saveStore, includeMgResult: true)));

        app.MapPost("/api/mg-battle/change-event-entry", (bool? isEventEntryGranted) =>
            MsgPackResults.Ok(MsgPackResults.Bool(true)));
    }

    private static object?[] ExecuteOfflineBattle(SaveStore saveStore, bool includeMgResult)
    {
        saveStore.UpdateProfile(p =>
        {
            p.Currency.Money += 2500;
            p.User.RankPoint += 100;
            return true;
        });

        object?[] events =
        {
            new object?[] { 8, new object?[] { 120, 1 } }, // BattleEndedEvent(Tick=120, Outcome=Victory)
        };
        object?[] rewards =
        {
            MsgPackResults.ReceivedThing(5, 0L, 2500),
            MsgPackResults.ReceivedThing(7, 0L, 100),
        };
        object?[] battleResult = { true, rewards };
        object?[]? mgResult = includeMgResult
            ? new object?[] { 1000, 1000, 500, 1500, 4000 }
            : null;

        return new object?[]
        {
            events,
            battleResult,
            null,
            true,
            null,
            mgResult,
            null,
        };
    }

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
