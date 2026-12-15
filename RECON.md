# RECON.md: Phase 0 findings

Source: `BepInEx/interop` decompiled with ilspycmd 9.1 (Assembly-CSharp, `RebirthClient.*`, `RebirthCommon.Package`, `RebirthApiClient.Core.Package`, PlasticBand, HIDrogen, Minis, SharpGameInput, CutsceneEngine, Validator.Runtime, Ninjadini.Console), plus a folder and plugin listing from the game machine. Game build as installed on 2026-12-14.

**Read every finding below as "the signature exists".** The interop DLLs hold wrapper stubs, not method bodies, so nothing here says *what a method does* or *who calls it*. Those parts are marked "unverified" and appear again in the open questions at the end.

## 0. Summary

1. **No anti-cheat** in the game folder or in the code. The metadata isn't encrypted (v39, normal magic), and names aren't obfuscated (48 placeholder names out of 56k members).
2. **Tour Mode is called "Campaign" in code.** Its state is `RebirthClient.Common.Campaign.Tour`, reachable through the static `GlobalVariables.Tour`.
3. **Tour gigs and Quickplay use the same gameplay scene and the same launch type.** Both use `GameplayParameters` (with `Type = GameplayType.Campaign` vs `Quickplay`) → `LoadingRoutineHelpers.EnqueueGameplayScene(...)` → `GameplayManager`. `GameplayManager` already supports multiple players and highways (`SpawnPlayers`, `_playerIndexDictionary`, `Band`, `PositionTracks`).
4. **Players aren't part of the launch parameters.** Gameplay spawns whoever is in the global `PlayerContainer` (`GlobalVariables.Players`). So the main blockers are probably the Tour menus removing extra players (`CampaignMenuManager.RemoveNewPlayer`) and Tour code that assumes one instrument (`Tour._currentInstrument`, `Tour.GetInstrumentSelection()`).
5. **Leaderboard upload is a live tracking stream** started from inside gameplay (`GameplayManager.StartPerformanceServer` → `PerformanceServerJson.StartServer` → `RebirthApiManager.StartStream` → `TrackModule.StartStream`). That gives us a single place to block it.

## 1. Anti-cheat and online stack (to avoid, not touch)

- **Anti-cheat: none found.**
  - No EasyAntiCheat, BattlEye or similar files in the game folder.
  - No `AntiCheat` identifiers anywhere in the decompiled code.
  - `EOSSDK-Win64-Shipping.dll` is present (Epic Online Services, which can host EAC), but there's no EAC folder or launcher.
  - `Validator.Runtime` is a Unity inspector-validation attribute library, not anti-tamper.
- **Platforms:** Steam (`Facepunch.Steamworks`), Epic Online Services, Xbox GDK (`Unity.Microsoft.GDK`, XCurl, libHttpClient).
- **The game's own backend ("Rebirth"):**
  - `RebirthApiClient.Core.*` has these modules: Account, Room, Friends, Leaderboard, Track, Replay, Analytics, Music, UserMetadata.
  - The Unity-side wrapper is `RebirthApiClient.Unity.RebirthApiManager` (`GlobalVariables.GameServer`). It has `EnterOfflineMode()` / `ExitOfflineMode()`.
  - Transport: QUIC (`quiche`, MsQuic interop), HTTP/2 (`YetAnotherHttpHandler`), MessagePack, NDJSON streams, Ed25519 signing (`Chaos.NaCl`).
- **Online multiplayer lives in `SocialManager`** (`RebirthClient.Common.Players.Network`, `GlobalVariables.Social`) and "Rooms". The mod shouldn't touch any of this.
- **Crash reporting:** Sentry. Expect our exceptions to show up in their Sentry if the mod crashes the game. That's another reason to keep patches defensive.

## 2. Local players

| Type | Signature | Notes |
|---|---|---|
| `RebirthClient.Common.GlobalVariables` (MonoSingleton) | `static PlayerContainer Players`, `static InputManager Input`, `static CampaignState Campaign`, `static Tour Tour`, `static LoadingManager LoadingManager`, `static RebirthApiManager GameServer` | Static entry point to all the game's systems |
| `RebirthClient.Common.Players.PlayerContainer` | `static int PLAYER_SLOTS`; `ActivePlayers`, `ActivePlayerCount`; `(int, LocalPlayer) AddLocalPlayer(Profile profile, InputDevice device)`; `void RemoveLocalPlayer(LocalPlayer)`; `int AllocatePlayerIndex()`, `void FreePlayerIndex(int)`; `bool TryGetPlayer(int, out Player)`, `int GetPlayerIndex(Player)`; events `OnPlayerAdded` / `OnPlayerRemoved` / `OnPlayerProfileChange` (`PlayerChangedAction(Player player, int slot)`) | The local band. Slot indexes are player indexes |
| `RebirthClient.Common.Players.Player` (base), `LocalPlayer`, `NetworkPlayer` | `Profile Profile`, `Guid NetworkId`, `bool Ready`, `LocalPlayer.SetReady(bool)` | |
| `RebirthClient.Common.Players.Profile` | `Instrument Instrument`, `Difficulty Difficulty`, `NoteModifier Modifiers`, `bool LeftyFlip`, `float TrackSpeed`, `bool IsGuest`, `bool IsBot`; `InstrumentSelection GetInstrumentSelection(NoteModifier globalModifiers)`; `static Profile CreateGuestProfile()` | **Instrument and difficulty are stored per player, on the profile** |
| `RebirthClient.Common.Input.InputManager` | `void JoinPlayer(InputDevice device)`; `void RegisterPlayer(int playerIndex, Player, InputDevice)`; `void UnregisterPlayer(int)`; `InputDevice GetPlayerMainDevice(int)`; `int FindPlayerForDevice(InputDevice)`; `Instrument[] GetSupportedInstruments(int playerIndex)`; `bool SupportsInstrument(int, Instrument)`; `void SetGameplayInputHandler(int playerIndex, GameMode, IGameplayInputHandler)`; `void SendMenuInput(int playerIndex, ...)`; consts `UI_PLAYER_INDEX`, `UNASSIGNED_PLAYER_INDEX`, `MISSING_PLAYER_INDEX` | Device → player mapping. **Menu input is already tagged with a player index**, which helps with Phase 4 voting |
| `RebirthClient.Menu.DifficultySelect.DifficultySelect` | `OnPlayerAdded(Player, int)`, `OnPlayerRemoved(Player, int)`, `OnPlayerDeviceChanged(Player, int)`, `StartGame()`, `StartGameAsync()` | Quickplay join, ready-up and launch screen |
| `RebirthClient.Menu.BandSetupScreen.*` | `BandSetupScreen`, `BandMemberTab`, `CosmeticPanel` | **Cosmetics only** (band characters, see `BandMembersData` below), not player join |
| `RebirthCommon.Info.Instrument` (byte enum) | FiveFretGuitar=0, FiveFretRhythm=2, FourLaneDrums=20, ProDrums=21, FourLanePad=30, FiveLanePad=31, Vocals=50, Harmony=51, Band=255 | |
| `RebirthCommon.Info.Difficulty` | Beginner, Easy, Medium, Hard, Expert, ExpertPlus | |
| `RebirthCommon.Info.InstrumentSelection` (struct) | `Instrument`, `Difficulty`, `NoteModifier Modifiers` | |

Input stack: Unity Input System + **PlasticBand** (layouts for guitar, drum and pad instruments) + HIDrogen (an extra HID backend, which has Linux imports) + Minis (MIDI) + SharpGameInput (Microsoft GameInput).

## 3. Multiple highways, HUD, score, fail

`RebirthClient.Gameplay.GameplayManager` (MonoBehaviour, gameplay scene):

- Players and highways:
  - Fields: `Dictionary<int, PlayerController> _playerIndexDictionary`, `List<PlayerController> _controllers`, `List<HighwayController> _highways`, `List<VocalsController> _vocalists`, `float _distanceBetweenHighways`, `RectTransform _playerHudContainer`, `Band _band`, `HashSet<Player> _playersAtSongStart`.
  - Methods: `void SpawnPlayers()`, `PlayerController SpawnPlayer(Player player, int playerIndex, NativeList<GameInput> trackerInputs)`, `void DespawnPlayer(Player, int)`, `void PositionTracks()`, `void OnPlayerAdded(Player, int)`, `void OnPlayerRemoved(Player, int)`, `void OnPlayerDeviceChanged(Player, int)`, `void ValidatePlayerState()`, `static bool HasActiveLocalPlayers()`.
- Mode:
  - Fields and properties: `GameplayParameters _gameplayParameters`, `GameplayType GameplayType`, `bool IsCampaignMode`, `bool IsPracticeMode`.
  - Per-player helpers: `InstrumentSelection GetInstrumentSelection(Player)`, `NoteModifier GetModifiers(Player)`, `NoteModifier GetGlobalModifiers(Player)`.
- Band totals: `BandScore`, `BandStreak`, `BandAccuracy`, `BandHealth`, `BandStars`, `BandNotesHit`, `BandTotalNotes`.
- Fail:
  - Methods: `OnPlayerFailed(PlayerController)`, `OnPlayerRecovered(PlayerController)`, `CheckBandFailed()`, `FailOut()`, `FailOut(LocalPlayer)`, `UniTaskVoid FailOutTourAsync()`.
  - Members: `static float TOUR_FAIL_OUT_SECONDS`, `event Action TourFailedOut`, `bool _isTourFailingOut`, `int _playerFailCount`, `bool IsLocalBandFailTracked`.
- End and quit: `void FinishSong()`, `void SaveReplayAndStats(ResultStats)`, `void QuitSong(bool forceUnloadCampaign = false)`, `void LeaveTourForParty()`.

The other gameplay classes:

- **Controllers:** `PlayerController` (base, `Initialize(GameplayManager, Player, Chart, bool isReplay, NativeList<GameInput>)`, `OnFail` / `OnRecover`) → `HighwayController` → `FiveFretController`, `FourLaneDrumsController`, `PadController`. `VocalsController` derives from `PlayerController` directly.
- **HUD** (`RebirthClient.Gameplay.HUD`): `PlayersDisplay.UpdatePlayersDisplayed(int playerCount)`, `ScoreDisplay`, `StarDisplay`, `TourModeStarDisplay`, `CrowdMeter`. The Tour-only HUD is in `RebirthClient.Gameplay.HUD.Campaign`: `CrowdDesireProgressView`, `BossItemView`, `ItemActorView`.
- **Band engine** (`RebirthCommon.Engine.Band`): `Band(GameplayMode)`, `AddEngine(IEngineControl)`, `RemoveEngine(IEngineControl)`, `Update(Microseconds)`, `ResultStats CreateResultStats()`, `OnPlayerFail(Microseconds)`, `OnPlayerRecovered(Microseconds)`, `DisableSaves()`, `StatSaveAllowance SaveAllowance`. Totals: `TotalScore`, `TotalStreak`, `BandHealth`, `BandStars`.
- **Per-player engine** (`RebirthCommon.Engine.Interfaces.IEngineControl`): `float GetTourStarMultiplier()`, `PlayerResultStats CreatePlayerResultStats()`, `EngineStats GetStats()`, `EndSong()`.
- **Per-player results** (`RebirthCommon.Engine.Stats.PlayerResultStats`): `Nullable<int> PlayerSlotIndex`, `Instrument`, `Difficulty`, `ulong Score`, `float Stars`, `bool Failed`, `int MaxStreak`, etc.

## 4. Tour run state

| Type | Key members |
|---|---|
| `RebirthClient.Common.Campaign.CampaignState` (`GlobalVariables.Campaign`) | `CampaignType Type`; `Tour Tour`; `UniTask StartNewTourInCurrentSave(TourParameters)`; `UniTask LoadTourFromCurrentSave()`; `UniTask SaveActiveTour()`; `UniTask FinishActiveTour()`; `void UnloadActiveTour()`; `static void StartTourActivity(Tour)`; `static void EndTourActivity(Tour, ActivityOutcome)`; save slots (`CAMPAIGN_SAVE_COUNT`, `SelectedSaveSlot`) |
| `RebirthClient.Common.Campaign.Tour` (`GlobalVariables.Tour`) | **State:** `uint _startingSeed`; per-scope RNG index dictionaries; `TourGameState GameState`; `TourStats Stats`; `Difficulty Difficulty`; `TourLevel TourLevel`; `SongEntry CurrentSong`; `CampaignTrackData CurrentSongCampaignData`; `BossMod CurrentBossMod`; `List<Inspiration> Inspirations` (powers); `List<Consumable> Consumables` (items); `List<CrowdDesire> CrowdDesires` (crowd demands); `ShopContainer InspirationShop` / `ConsumableShop`; `List<TourSongResult> SongResults`; `List<string> OfferedSongsId`; **`Instrument _currentInstrument`**; `float DifficultyScoreMultiplier`, `SizeScoreMultiplier`; `ulong FinalScore` |
| | **Transitions:** `Initialize(ref TourParameters)`, `SetCurrentSong(SongEntry, CampaignTrackData, IEnumerable<CrowdDesire>, BossMod)`, `SetCurrentInstrument(Instrument)`, `FinishSong(SongEntry, TourSongResult)`, `ApplyPostSongProgression(SongEntry, TourSongResult, int desiresCompleted)`, `NextGameState()`, `FinishTour()`, `ApplyPostTourProgression(int)` |
| | **Single-player assumptions:** `virtual InstrumentSelection GetInstrumentSelection()` (no player argument), `bool IsLaneAvailable(GuitarLane)`, `bool IsLeftyFlipEnabled()`, `float GetExpectedSongScore()`, `NoteModifier GetBossModModifiers()` |
| `TourGameState` (byte enum) | Lounge=1, SongSelect, PostSong, Win, Fail |
| `TourParameters` (struct) | `uint Seed`, `Difficulty Difficulty`, `InspirationDefinition StartingInspiration`, `InspirationLevelDefinition InspirationLevel` |
| `TourStats` (RebirthCommon.Engine) | `Venue`, `Round`, `SongIndex`, `TourSize`, `TotalScore`, `Currency`, `CurrentBaseScore`, `SongChoiceCount`, `CrowdDesireCount`, `GoalPercentageModifier`, bonus capacities and more |
| `TourSongResult` | `string SongId`, `ResultStats Stats`, `PlayerResultStats PlayerStats` (**singular**), `float StarsMultiplier`, `CurrencyRewarded`; `PopulateRewards(int songIndex, int tourSize, Difficulty, int baseSongScore, float multiplier)` |
| `TourResult` (struct) | `bool DidWin`, `ulong TotalScore`, `int Currency`, `byte Venue`, inspirations and consumables |
| `CampaignType` | Shred (guitar), Beats (drums), Gamepad. The menu only has `EnterShredCampaign()` / `EnterGamepadCampaign()` |
| `CampaignSave` | Per-save unlocks, `BandMembersData` (**cosmetic** band characters: guitarist, bassist, drummer, vocalist personas), `TourHistory` |
| `TourSongSelector` (static) | `GetIntensity(settings, SongEntry, IReadOnlyList<Instrument> instruments, Difficulty)` takes a list of instruments, so multi-instrument song picking may already be supported |

**Tour vocabulary:** "Inspirations" are the passive powers (43 `Inspire*` classes, e.g. `InspireStreakGuard`, `InspireHelpingHand`). "Consumables" are items (`GreenCharm`, `BossModifier`, …). "Crowd Desires" are the crowd-demand goals. "Boss Mods" are boss-gig modifiers. "Effect pedals" track currency changes. The brief's "Signature Sound" wasn't found under that name; the closest candidates are `InspirationLevelDefinition` and the `StartingInspiration` (open question 9).

**How powers hook in:** every power and item derives from `RebirthCommon.Engine.Actor`, which has **per-engine** hooks: `OnSongStart(EngineConfig, ref EngineState)`, `OnGuitarNoteHit`, `OnDrumNoteHit`, `OnPadNoteHit`, `GetMultiplier`, `GetScoreFor*NoteHit`, `CanBreakStreak`, `OnStreakBreak`, `CanLoseHealth`, `GetTourStarsMultiplier`, `OnSongEnd`, … Actors are stateful objects owned by `Tour`. With several engines, it's unknown whether every engine runs the same actor instances (shared counters get advanced by everyone) or only one engine does (open question 6).

## 5. Gig launch from Tour, and result handling

**Tour screens** (scene side, `RebirthClient.Campaign.*`):

- `CampaignMenu.EnterShredCampaign()` / `EnterGamepadCampaign()`; field `GameObject _connectPlayerWarning`; `Update()`.
- `NewTourMenu.ConfirmTourStart()` → `UniTaskVoid StartTourAsync()` (the tour setup steps: difficulty, size, starting inspiration).
- `CampaignMenuManager.SetToGameStatePage(bool)`, `OpenPage(PageConfig, bool)`, **`RemoveNewPlayer(Player player, int slot)`**, `OnPlayerRemoved(Player, int)`.
  - **`RemoveNewPlayer` is very likely where Tour enforces single-player** by removing anyone who joins. Unverified (open question 2).
- `TourTimelineMenu`:
  - `StartNextState()`, **`StartSong()`**, **`static EnterSong()`**, `SaveAndExit()`, `SetShopMode(int)`, `InitializeAfterSongSelection()`.
  - `StartSong()` / `EnterSong()` is the **likely gig launch** (unverified).
- `SongSelectionSubMenu`:
  - `ShowSongsList()`, `ShowInstrumentList(SongEntry)`, **`OnInstrumentSelected(Instrument)`** (one instrument for the gig), `static GetCandidates(Tour, TourSongSelectionDefinition)`.
  - It calls the instrument-list version of `GetIntensity`, which matters for co-op song picking.
- `LoungeMenu.StartNextSong()`.

**Shared launch path:**

- `RebirthClient.Common.Loading.GameplayParameters` (struct): `GameplayType Type`, `GameplayMode Mode`, `VenueIndex Venue`, `SongSelection SongSelection`, `int SpeedPercentage`, `NoteModifier GlobalModifiers`, `SongEntry Song`. **There are no players in it.**
- `static LoadingRoutineHelpers.EnqueueGameplayScene(this List<ILoadingRoutine>, GameplayParameters)`, plus `EnqueueMenuScene`, `EnqueueUnloadCampaign`.
- `LoadGameplayParametersRoutine(GameplayParameters)`.
- `MenuStateManager.QueueDifficultySelect(GameplayParameters)`, `QueueMusicLibrary(GameplayParameters)`, and the static field `_savedGameplayParameters`.
- `GameplayType` enum: Quickplay, Practice, **Campaign**, Karaoke. `GameplayMode` enum: Standard, Judgements.

**Results:**

- `GameplayManager.FinishSong()` → `Band.CreateResultStats()` → `Results.StartAsync(ResultStats)` / `ApplyFinalResultStats(ResultStats)` / `SetBandScoreText(ResultStats, ulong bandScore)` → `Tour.FinishSong(SongEntry, TourSongResult)`.
  - **Who calls `Tour.FinishSong`, and from which screen, is unknown** (open question 4).
  - `GameplayManager` has a `_campaignPage` / `_campaignPanelMenu`, which suggests Tour has its own post-song panel rather than the Quickplay `Results`.
- `TourResultsScreen` (end of the whole run): `ContinueTour()`, `ReturnToTourMenu()`, `SaveAndQuit()`, `ExitTourAsync(bool finishTour, PageConfig)`.
- Reward maths: `RebirthClient.Common.Campaign.SongEconomy.SongRewardCalculator`, `ScoreMilestone`, `StarProgress`. These are where Phase 5's score scaling for band size will hook in.

## 6. Quickplay band launch, and whether Tour shares it

- The Quickplay flow is music library → `DifficultySelect` (players join, pick instrument and difficulty, ready up) → `DifficultySelect.StartGame()` → `EnqueueGameplayScene(GameplayParameters{Type=Quickplay})`.
- **Same gameplay scene and config type as Tour: yes.** Both use `GameplayParameters` and `GameplayManager`; `GameplayManager.IsCampaignMode` switches on `GameplayType.Campaign`.
- **Integration seam (hypothesis for Phase 2 to confirm):** Tour already uses the multi-player-capable gameplay scene. The minimum change might be:
  1. Let players 2 to 4 stay in `PlayerContainer` during Tour (neutralise `CampaignMenuManager.RemoveNewPlayer`).
  2. Make `GameplayManager.GetInstrumentSelection(Player)` return each player's own `Profile` selection instead of `Tour.GetInstrumentSelection()` in campaign mode.
  3. Make sure Tour reads the **band** result (`ResultStats`) rather than a single `PlayerStats`.

## 7. Leaderboard and score upload

- **Upload path:**
  - `GameplayManager.StartPerformanceServer(List<TrackingPlayerMetadata> players)` → `static PerformanceServerJson.StartServer(players, inputs, TimeSpan maxTimeout, CancellationToken)` → `RebirthApiManager.StartStream(TrackingStreamHeader, PerformanceLog, …)` → `TrackModule.StartStream(...)`.
  - The client streams inputs and stats while playing (`TrackingStreamSession.SendInputsAsync`, `SendStatsAsync`, `SendMetadataAsync`).
  - At the end it calls `GameplayManager.EndPerformanceServer(Dictionary<string, PlayerReplayStats>)` → `PerformanceServerJson.EndReplay(songId, chartHash, engineVersion, speedPercent, GameplayMode, endTime, stats, …)` → `PerformanceEndResponse`.
  - `GameplayManager.CancelPerformanceServer(string reason)` also exists.
- **Rankings are computed server-side from the replay stream.** `LeaderboardModule` only *reads* (`GetScorePage`, `GetBandScorePage`, …).
- **Older room-based replay API:** `RebirthApiManager.StartReplay(partyId, songId, speed, players)` / `EndReplay(serverId, stats)`, probably for online parties.
- **Analytics** (not a leaderboard, but also upload): `GameplayAnalyticsReporter.TrySubmit(controllers, GameplayParameters, ResultStats)` → `RebirthApiManager.SubmitGameplayAnalytics(...)`.
- **Proposed block point for co-op Tour runs:** a prefix on `GameplayManager.StartPerformanceServer` that returns a completed `UniTask` without starting the stream, and makes `EndPerformanceServer` a no-op. This is one choke point inside the gameplay scene. Backup layer: a prefix on `RebirthApiManager.StartStream`. Whether Tour gigs stream at all today is unknown (open question 7).

## 8. Gaps in the decompile

- `RebirthCommon.Package` decompiled only partly: 363 files. **`ResultStats` and `BaseHitLogic` are missing.** Recover them with a per-type decompile; the commands are in PROGRESS.md.
- `HIDrogen/CustomInputBackend` and `Minis.Backend/CustomInputBackend` failed with the same decompiler bug (low priority).
- There's no call graph. Interop stubs don't show callers. Cpp2IL's ISIL output, or Ghidra with metadata v39 symbols, could supply one if we need it. For now, runtime logging (Phase 1) is the plan.

## 9. Open questions for UnityExplorer

Check these in-game with UnityExplorer. Under *Object Search* → *Class* or *Singleton*, type the full class name; static fields show up when you inspect the class itself.

1. **Single-player enforcement.** In Tour (on the Tour timeline screen), plug in or press a button on a second controller.
   - Does a player join and then disappear right away?
   - With a Harmony log later, we'll confirm `CampaignMenuManager.RemoveNewPlayer` fires. For now, note what you see on screen.
   - Also: what does the `_connectPlayerWarning` object on `CampaignMenu` say when it's active?
2. **`PlayerContainer` contents.** On the Tour timeline, inspect `RebirthClient.Common.GlobalVariables` → static `Players`. Report `ActivePlayerCount`, and the value of the static `PlayerContainer.PLAYER_SLOTS`.
3. **Tour instrument and difficulty.** Inspect `GlobalVariables.Tour`. After you pick an instrument for a gig, report `_currentInstrument`, `Difficulty` and `GameState`.
4. **Post-song path in Tour.** After finishing a Tour gig, which screen appears: the normal Quickplay results screen (`RebirthClient.Results.Scripts.Results`) or a campaign panel? Search for live objects of both types while it's showing.
5. **`GameplayParameters` in a Tour gig.** During a Tour song, find the live `RebirthClient.Gameplay.GameplayManager` object and report `_gameplayParameters` (Type, Mode, Venue, GlobalModifiers) and `IsCampaignMode`.
6. **Powers per engine.** During a Tour song, find the live `GameplayManager` → `_band` → `_engines`. How many engines are there with one player? Then expand an engine. Does it hold a list of actors or inspirations, and is it the same object as in `GlobalVariables.Tour.Inspirations`?
7. **Does Tour upload scores?** During a Tour song, check `GameplayManager._performanceServerJson`. Is it null or set? Do the same in a Quickplay song for comparison.
8. **Quickplay band with 2 local players.** Start a Quickplay song with two local players (e.g. guitar + gamepad). During the song, report `GameplayManager._controllers` count, `_playerIndexDictionary` keys, and `_band._engines` count.
9. **"Signature Sound".** Where does the game show this in Tour? A screenshot of the screen that mentions it would help map it to code (candidates: `StartingInspiration`, `InspirationLevelDefinition`).
10. **Proton input.** In Quickplay's difficulty select, can two devices join as separate players (e.g. a guitar and a gamepad)? If not, note which ones fail. Check Steam Input before we patch anything.
