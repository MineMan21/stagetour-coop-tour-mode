using System;
using System.Collections.Generic;
using HarmonyLib;
using RebirthClient.Campaign;
using RebirthClient.Campaign.TourTimeline;
using RebirthClient.Common;
using RebirthClient.Gameplay;
using RebirthClient.Gameplay.Controllers;
using RebirthCommon.Info;
using RebirthCommon.Song;
using StageTourCoop.Logging;
using CampaignTour = RebirthClient.Common.Campaign.Tour;
using TourSongResult = RebirthClient.Common.Campaign.TourSongResult;
using GamePlayer = RebirthClient.Common.Players.Player;
using GameLocalPlayer = RebirthClient.Common.Players.LocalPlayer;
using PlayerContainer = RebirthClient.Common.Players.PlayerContainer;

namespace StageTourCoop.Patches;

/// <summary>
/// Phase 3: local co-op Tour gigs (approach A, BAND_MODEL.md §8).
///
/// Every hook here sits on a method the read-only loggers already hook without trouble,
/// so Phase 3 adds behaviour, not new detour targets. Each hook is wrapped so that an
/// exception runs the game's original code (solo behaviour) and is logged.
///
/// Rules (decided by the human, 2026-12-15):
/// - extra players may stay in the Tour instead of being kicked;
/// - every player plays at the Tour's difficulty; players 2-4 keep their own part (MVP);
/// - Quickplay no-fail style: a player whose meter hits zero is out for the rest of the song
///   (the meter can't refill); the Tour fails only when every player is out (0.3.2);
/// - the score added to the Tour is divided by the number of players;
/// - co-op never runs while the game is logged in (leaderboard safety, ground rule 2).
/// </summary>
internal static class CoopPatches
{
    public static readonly Type[] All =
    {
        typeof(Coop_KeepJoinedPlayers),
        typeof(Coop_SkipKickOnDialogClose),
        typeof(Coop_CampaignPlayerCheck),
        typeof(Coop_GigLaunch),
        typeof(Coop_PrepareSpawn),
        typeof(Coop_PlayerFailed),
        typeof(Coop_PlayerRecovered),
        typeof(Coop_SongEnd),
        typeof(Coop_TourScore),
        typeof(CoopExtras.Coop_TourEntry),
        typeof(CoopExtras.Coop_ChallengesTopLeft),
        typeof(CoopExtras.Coop_Achievements),
        typeof(CoopExtras.Coop_MeterClamp),
        typeof(CoopPartPicker.Coop_PartPickerOpen),
        typeof(CoopPartPicker.Coop_PartPickerClick),
        typeof(CoopPartPicker.Coop_PartPickerBack),
        typeof(CoopPartPicker.Coop_PartPickerClose),
    };

    // ------------------------------------------------------------ state

    /// <summary>True from a co-op gig launch until the Tour has taken its result.</summary>
    internal static bool GigActive;
    private static int _gigPlayers;
    private static readonly Dictionary<int, Instrument> SavedParts = new();
    /// <summary>Controllers that failed this song. They stay out until the song ends.</summary>
    private static readonly HashSet<IntPtr> OutPlayers = new();
    /// <summary>The out controllers in the order they failed (for the band-fail replay).</summary>
    private static readonly List<PlayerController> OutOrder = new();
    private static int _songEndControllers;
    private static readonly List<(int slot, GamePlayer player)> Hidden = new();

    private static int GigPlayerCount() => _songEndControllers > 0 ? _songEndControllers : _gigPlayers;

    private static void EndGig(string why)
    {
        if (GigActive) TourLog.Event("coop_gig_end", new() { ["why"] = why });
        GigActive = false;
        _gigPlayers = 0;
        _songEndControllers = 0;
        SavedParts.Clear();
        OutPlayers.Clear();
        OutOrder.Clear();
        CoopExtras.ResetOutMeters();
        CoopExtras.ForgetMerge();
    }

    /// <summary>
    /// Co-op is only allowed while the game is NOT logged in to its backend, so no co-op
    /// score can reach a leaderboard. If the login state can't be read, co-op is refused.
    /// </summary>
    internal static bool OnlineBlocksCoop(out string reason)
    {
        try
        {
            var server = GlobalVariables.GameServer;
            if (server == null) { reason = null; return false; }
            if (server.IsLoggedIn) { reason = "the game is logged in (co-op needs offline play)"; return true; }
            reason = null;
            return false;
        }
        catch (Exception e)
        {
            reason = $"could not read the login state ({e.GetType().Name})";
            return true;
        }
    }

    internal static bool CoopAllowed(out string reason)
    {
        if (!Plugin.CoopEnabled.Value) { reason = "[Coop] Enabled = false"; return false; }
        if (OnlineBlocksCoop(out reason)) return false;
        reason = null;
        return true;
    }

    private static int ActivePlayers()
    {
        try { return GlobalVariables.Players?.ActivePlayerCount ?? 0; }
        catch { return 0; }
    }

    private static void Warn(string hook, Exception e) =>
        Plugin.Logger.LogWarning($"[coop] {hook} threw {e.GetType().Name}: {e.Message}. Falling back to the game's own behaviour.");

    /// <summary>Fallback to solo: remove every local player except slot 0.</summary>
    private static void RemoveExtraPlayers(string reason)
    {
        var c = GlobalVariables.Players;
        if (c == null) return;
        var removed = new List<object>();
        for (int i = 1; i < PlayerContainer.PLAYER_SLOTS; i++)
        {
            try
            {
                if (!c.TryGetPlayer(i, out GamePlayer p) || p == null) continue;
                var local = p.TryCast<GameLocalPlayer>();
                if (local == null) continue;
                removed.Add(StateDump.Player(p, i));
                c.RemoveLocalPlayer(local);
            }
            catch (Exception e) { Warn("RemoveExtraPlayers", e); }
        }
        TourLog.Event("coop_fallback_solo", new() { ["reason"] = reason, ["removed"] = removed });
    }

    // ------------------------------------------------------------ 1. joining

    /// <summary>
    /// The Tour menus kick every player after the first ("single player only").
    /// For co-op, skip the kick so players 2-4 stay joined.
    /// </summary>
    [HarmonyPatch(typeof(CampaignMenuManager), nameof(CampaignMenuManager.RemoveNewPlayer))]
    internal static class Coop_KeepJoinedPlayers
    {
        private static bool Prefix(GamePlayer player, int slot)
        {
            try
            {
                if (!CoopAllowed(out var reason))
                {
                    TourLog.Event("coop_join_refused", new() { ["slot"] = slot, ["reason"] = reason });
                    return true;
                }
                TourLog.Event("coop_player_kept", new()
                {
                    ["slot"] = slot,
                    ["player"] = StateDump.Player(player, slot),
                });
                return false;
            }
            catch (Exception e) { Warn("RemoveNewPlayer", e); return true; }
        }
    }

    /// <summary>
    /// The second Tour kick path (0.3.0 test): with 2 players already joined when the Tour menu
    /// opens, the game shows "single player only" without calling <c>RemoveNewPlayer</c> (most
    /// likely inlined into <c>CampaignMenuManager.OnEnable</c>) and removes the player when the
    /// dialog closes. Both paths remove the player in the same dialog-close closure, so skip it.
    /// The dialog itself still shows; dismissing it keeps the player.
    /// </summary>
    [HarmonyPatch(typeof(CampaignMenuManager.__c__DisplayClass16_0), nameof(CampaignMenuManager.__c__DisplayClass16_0._RemoveNewPlayer_b__0))]
    internal static class Coop_SkipKickOnDialogClose
    {
        private static bool Prefix(CampaignMenuManager.__c__DisplayClass16_0 __instance)
        {
            try
            {
                var player = StateDump.S(() => StateDump.Player(__instance.player, -1));
                if (!CoopAllowed(out var reason))
                {
                    TourLog.Event("coop_kick_allowed", new() { ["player"] = player, ["reason"] = reason });
                    return true;
                }
                TourLog.Event("coop_kick_skipped", new() { ["player"] = player });
                return false;
            }
            catch (Exception e) { Warn("RemoveNewPlayer dialog close", e); return true; }
        }
    }

    // ------------------------------------------------------------ 2. gig launch

    /// <summary>
    /// Decide whether this gig is co-op. Snapshot players 2-4's parts, because the Tour pushes
    /// its own selection onto players between StartSong and SpawnPlayers (BAND_MODEL §5).
    /// </summary>
    [HarmonyPatch(typeof(TourTimelineMenu), nameof(TourTimelineMenu.StartSong))]
    internal static class Coop_GigLaunch
    {
        private static void Prefix()
        {
            try
            {
                EndGig("new gig launch");
                int players = ActivePlayers();
                if (players <= 1) return;

                if (!CoopAllowed(out var reason))
                {
                    RemoveExtraPlayers(reason);
                    return;
                }

                var c = GlobalVariables.Players;
                for (int i = 1; i < PlayerContainer.PLAYER_SLOTS; i++)
                {
                    if (c.TryGetPlayer(i, out GamePlayer p) && p?.Profile != null)
                        SavedParts[i] = p.Profile.Instrument;
                }
                GigActive = true;
                _gigPlayers = players;
                TourLog.Event("coop_gig_start", new()
                {
                    ["players"] = StateDump.Players(),
                    ["saved_parts"] = SavedPartsInfo(),
                    ["tour_difficulty"] = StateDump.S(() => GlobalVariables.Tour?.Difficulty),
                    ["tour_part"] = StateDump.S(() => GlobalVariables.Tour?._currentInstrument),
                });
            }
            catch (Exception e)
            {
                Warn("TourTimelineMenu.StartSong", e);
                EndGig("error at launch");
                try { RemoveExtraPlayers("error at launch"); } catch { /* already logged */ }
            }
        }
    }

    private static object SavedPartsInfo()
    {
        var d = new Dictionary<string, object>();
        foreach (var kv in SavedParts) d[kv.Key.ToString()] = kv.Value.ToString();
        return d;
    }

    /// <summary>
    /// Hide players 2-4 from the game's player list (<c>PlayerContainer._players</c>) by writing the
    /// array slots directly: no events fire and nobody is unregistered. Restored by
    /// <see cref="RestoreHiddenPlayers"/>.
    /// </summary>
    private static void HideExtraPlayers(string where)
    {
        RestoreHiddenPlayers("before hiding again");
        var c = GlobalVariables.Players;
        var slots = c?._players;
        if (slots == null) return;
        var hidden = new List<int>();
        try
        {
            for (int i = 1; i < slots.Length; i++)
            {
                var p = slots[i];
                if (p == null) continue;
                Hidden.Add((i, p));
                slots[i] = null;
                hidden.Add(i);
            }
        }
        finally
        {
            TourLog.Event("coop_band_hidden", new() { ["where"] = where, ["slots"] = hidden });
        }
    }

    internal static void RestoreHiddenPlayers(string where)
    {
        if (Hidden.Count == 0) return;
        var restored = new List<int>();
        var conflicts = new List<int>();
        try
        {
            var slots = GlobalVariables.Players?._players;
            foreach (var (slot, player) in Hidden)
            {
                if (slots == null) break;
                if (slots[slot] == null) { slots[slot] = player; restored.Add(slot); }
                else conflicts.Add(slot);
            }
        }
        catch (Exception e) { Warn("RestoreHiddenPlayers", e); }
        finally
        {
            Hidden.Clear();
            TourLog.Event("coop_band_restored", new()
            {
                ["where"] = where,
                ["slots"] = restored,
                ["slot_taken_meanwhile"] = conflicts,
                ["active_player_count"] = ActivePlayers(),
            });
        }
    }

    /// <summary>
    /// The 0.3.0 test showed that <c>GameplayManager.Awake</c> refuses a Tour song with more than one
    /// player ("More than one player (0) was added during a campaign song!") before any highway
    /// spawns, and the game returns to the timeline. For a co-op gig, hide players 2-4 while Awake
    /// runs its check and put them back before <c>SpawnPlayers</c> (C3) or, at the latest, when Awake
    /// returns. Assumption to verify: the check reads the player list. If the error still shows, the
    /// <c>xref_dump</c> event lists what Awake calls.
    /// </summary>
    [HarmonyPatch(typeof(GameplayManager), nameof(GameplayManager.Awake))]
    internal static class Coop_CampaignPlayerCheck
    {
        private static void Prefix()
        {
            try
            {
                if (!GigActive || ActivePlayers() <= 1) return;
                HideExtraPlayers("GameplayManager.Awake");
            }
            catch (Exception e)
            {
                Warn("GameplayManager.Awake prefix", e);
                RestoreHiddenPlayers("error while hiding");
            }
        }

        private static void Postfix()
        {
            RestoreHiddenPlayers("after GameplayManager.Awake");
        }
    }

    /// <summary>
    /// Right before highways spawn: every player gets the Tour's difficulty, and players 2-4 get
    /// their own part back if the Tour overwrote it.
    /// </summary>
    [HarmonyPatch(typeof(GameplayManager), nameof(GameplayManager.SpawnPlayers))]
    internal static class Coop_PrepareSpawn
    {
        private static void Prefix(GameplayManager __instance)
        {
            // Always first, even when this isn't a co-op gig: players hidden in Awake must be back
            // before the game spawns highways.
            RestoreHiddenPlayers("before GameplayManager.SpawnPlayers");
            try
            {
                if (!GigActive) return;
                if (!__instance.IsCampaignMode) { EndGig("gameplay is not a Tour gig"); return; }

                var tour = GlobalVariables.Tour;
                var c = GlobalVariables.Players;
                if (tour == null || c == null) { EndGig("no Tour or players at spawn"); return; }
                OutPlayers.Clear(); // a new song (or a restart): everyone is back in
                OutOrder.Clear();
                CoopExtras.ResetOutMeters();

                var difficulty = tour.Difficulty;
                var changes = new List<object>();
                for (int i = 0; i < PlayerContainer.PLAYER_SLOTS; i++)
                {
                    if (!c.TryGetPlayer(i, out GamePlayer p) || p?.Profile == null) continue;
                    var profile = p.Profile;
                    var change = new Dictionary<string, object>
                    {
                        ["slot"] = i,
                        ["before_instrument"] = profile.Instrument.ToString(),
                        ["before_difficulty"] = profile.Difficulty.ToString(),
                    };
                    if (profile.Difficulty != difficulty) profile.Difficulty = difficulty;
                    if (i > 0 && SavedParts.TryGetValue(i, out var part) && profile.Instrument != part)
                        profile.Instrument = part;
                    change["instrument"] = profile.Instrument.ToString();
                    change["difficulty"] = profile.Difficulty.ToString();
                    changes.Add(change);
                }
                TourLog.Event("coop_spawn_prepared", new()
                {
                    ["tour_difficulty"] = difficulty.ToString(),
                    ["players"] = changes,
                    ["logged_in_check"] = OnlineBlocksCoop(out var r) ? r : "offline",
                });
            }
            catch (Exception e) { Warn("GameplayManager.SpawnPlayers", e); }
        }
    }

    // ------------------------------------------------------------ 3. fail rule

    private static int ControllerCount(GameplayManager gm)
    {
        try { return gm._controllers?.Count ?? 0; }
        catch { return 0; }
    }

    /// <summary>
    /// Fail rule in co-op Tour gigs (0.3.2, the human's rule): like Quickplay no-fail, a player
    /// whose meter hits zero is out for the rest of the song, and their meter can't be refilled.
    /// The game's own Tour handler (which starts the Tour fail-out at the first fail, BAND_MODEL
    /// §6) is skipped while at least one player is still in.
    ///
    /// When the last player is out (0.3.6): the 0.3.5 test showed that just running the game's
    /// handler for the last player does not fail the Tour. The game had seen only that one fail
    /// (<c>_playerFailCount</c> 1 of 2 controllers), and the song played on. So the game's handler
    /// is first replayed for every player who went out earlier, in order, then run for the last
    /// one. If the Tour still isn't failing out after that (<c>_isTourFailingOut</c>), the postfix
    /// calls <c>CheckBandFailed()</c>, and then the game's own Tour fail-out
    /// (<c>FailOutTourAsync()</c>, the path a solo Tour fail takes). Each step is logged.
    /// </summary>
    [HarmonyPatch(typeof(GameplayManager), nameof(GameplayManager.OnPlayerFailed))]
    internal static class Coop_PlayerFailed
    {
        /// <summary>Set while the game's handler is replayed for earlier fails: let it through untouched.</summary>
        private static bool _replaying;

        private static bool Prefix(GameplayManager __instance, PlayerController controller, out bool __state)
        {
            __state = false;
            if (_replaying) return true;
            try
            {
                if (!GigActive || !Plugin.CoopBandFailRule.Value || controller == null) return true;
                int total = ControllerCount(__instance);
                if (total <= 1) return true;

                bool first = OutPlayers.Add(controller.Pointer);
                if (first) OutOrder.Add(controller);
                bool wholeBand = OutPlayers.Count >= total;
                var info = new Dictionary<string, object>
                {
                    ["player"] = StateDump.S(() => controller.Player?.Profile?.Name),
                    ["out"] = OutPlayers.Count,
                    ["controllers"] = total,
                    ["already_out"] = !first,
                };
                if (wholeBand)
                {
                    __state = true;
                    info["fail_count_before"] = StateDump.S(() => __instance._playerFailCount);
                    var replayed = new List<object>();
                    _replaying = true;
                    try
                    {
                        foreach (var c in OutOrder)
                        {
                            if (c == null || c.Pointer == controller.Pointer) continue;
                            try
                            {
                                __instance.OnPlayerFailed(c);
                                replayed.Add(StateDump.S(() => c.Player?.Profile?.Name));
                            }
                            catch (Exception e) { replayed.Add($"error: {e.GetType().Name}: {e.Message}"); }
                        }
                    }
                    finally { _replaying = false; }
                    info["replayed_earlier_fails"] = replayed;
                    info["fail_count_after_replay"] = StateDump.S(() => __instance._playerFailCount);
                    bool failingOut = StateDump.S(() => __instance._isTourFailingOut) is true;
                    info["tour_failing_out_after_replay"] = failingOut;
                    TourLog.Event("coop_band_failed", info);
                    // The Tour fail-out already started: don't start it a second time.
                    return !failingOut;
                }
                if (first)
                {
                    foreach (var kv in CoopExtras.LockMeter(controller)) info[kv.Key] = kv.Value;
                }
                TourLog.Event("coop_player_out", info);
                return false;
            }
            catch (Exception e) { Warn("GameplayManager.OnPlayerFailed", e); return true; }
        }

        private static void Postfix(GameplayManager __instance, bool __state)
        {
            if (!__state || _replaying) return;
            var info = new Dictionary<string, object>();
            try
            {
                info["fail_count"] = StateDump.S(() => __instance._playerFailCount);
                info["tour_failing_out"] = StateDump.S(() => __instance._isTourFailingOut);
                if (StateDump.S(() => __instance._isTourFailingOut) is true) { info["action"] = "none: the game is failing the Tour out"; return; }

                __instance.CheckBandFailed();
                info["after_check_band_failed"] = StateDump.S(() => __instance._isTourFailingOut);
                if (StateDump.S(() => __instance._isTourFailingOut) is true) { info["action"] = "CheckBandFailed"; return; }

                __instance.FailOutTourAsync();
                info["after_fail_out_tour"] = StateDump.S(() => __instance._isTourFailingOut);
                info["action"] = "FailOutTourAsync";
            }
            catch (Exception e) { info["error"] = $"{e.GetType().Name}: {e.Message}"; }
            finally { TourLog.Event("coop_band_fail_out", info); }
        }
    }

    /// <summary>
    /// A player who is out stays out: the game's recover handler is skipped for them, so a meter
    /// that refills anyway (if the meter lock didn't take) doesn't bring them back this song.
    /// </summary>
    [HarmonyPatch(typeof(GameplayManager), nameof(GameplayManager.OnPlayerRecovered))]
    internal static class Coop_PlayerRecovered
    {
        private static bool Prefix(PlayerController controller)
        {
            try
            {
                if (!GigActive || controller == null) return true;
                if (!OutPlayers.Contains(controller.Pointer)) return true;
                TourLog.Event("coop_recover_blocked", new()
                {
                    ["player"] = StateDump.S(() => controller.Player?.Profile?.Name),
                    ["out"] = OutPlayers.Count,
                });
                return false;
            }
            catch (Exception e) { Warn("GameplayManager.OnPlayerRecovered", e); return true; }
        }
    }

    // ------------------------------------------------------------ 4. results and score

    /// <summary>
    /// Song end: remember how many players actually played (for the score division), and
    /// check that no score-upload stream is running in a co-op gig.
    /// </summary>
    [HarmonyPatch(typeof(GameplayManager), nameof(GameplayManager.FinishSong))]
    internal static class Coop_SongEnd
    {
        private static void Prefix(GameplayManager __instance)
        {
            try
            {
                if (!GigActive) return;
                _songEndControllers = ControllerCount(__instance);
                bool stream = StateDump.S(() => __instance._performanceServerJson != null) is true;
                bool loggedIn = OnlineBlocksCoop(out var why);
                TourLog.Event("coop_song_end", new()
                {
                    ["controllers"] = _songEndControllers,
                    ["band_score"] = StateDump.S(() => __instance.BandScore),
                    ["upload_stream_active"] = stream,
                    ["players_out"] = OutPlayers.Count,
                    ["meter_clamp_frames"] = CoopExtras.ClampCount,
                    ["login_check"] = loggedIn ? why : "offline",
                });
                if (stream || loggedIn)
                {
                    // Should be impossible: co-op is refused while logged in. If the game logged in
                    // mid-gig anyway, cancel its own score stream so nothing is submitted.
                    Plugin.Logger.LogError("[coop] A score-upload stream or login was found in a co-op gig. Cancelling the game's performance stream.");
                    if (stream) __instance.CancelPerformanceServer("local co-op mod: co-op scores are never submitted");
                }
            }
            catch (Exception e) { Warn("GameplayManager.FinishSong", e); }
        }
    }

    /// <summary>
    /// Score into the Tour: whatever the Tour adds to TotalScore for a co-op gig is divided by
    /// the number of players (the human's rule: band score ÷ players).
    /// </summary>
    [HarmonyPatch(typeof(CampaignTour), nameof(CampaignTour.FinishSong))]
    internal static class Coop_TourScore
    {
        private static void Prefix(CampaignTour __instance, TourSongResult songResults, out ulong __state)
        {
            __state = 0;
            try
            {
                if (!GigActive) return;
                __state = __instance.Stats.TotalScore;
                // 0.3.1: the Tour rejected the band's result ("An invalid tour song result was created!").
                if (songResults != null) CoopExtras.MakeResultSinglePlayer(songResults, GigPlayerCount());
            }
            catch (Exception e) { Warn("Tour.FinishSong prefix", e); }
        }

        private static void Postfix(CampaignTour __instance, SongEntry entry, TourSongResult songResults, ulong __state)
        {
            try
            {
                if (!GigActive) return;
                int players = GigPlayerCount();
                var stats = __instance.Stats;
                ulong after = stats.TotalScore;
                ulong added = after >= __state ? after - __state : 0;
                ulong scaled = added;
                bool inResult = CoopExtras.ScoreDividedInResult;
                // Normally the merged result already carries the divided score (0.3.6). Only if
                // no merge happened, divide what the Tour added, as 0.3.5 did.
                if (!inResult && Plugin.CoopScoreDivideByPlayers.Value && players > 1)
                {
                    scaled = added / (ulong)players;
                    stats.TotalScore = __state + scaled;
                }
                TourLog.Event("coop_score_applied", new()
                {
                    ["song"] = StateDump.Song(entry),
                    ["players"] = players,
                    ["divided_in_result"] = inResult,
                    ["total_before"] = __state,
                    ["added_by_game"] = added,
                    ["added_after_scaling"] = scaled,
                    ["total_now"] = StateDump.S(() => stats.TotalScore),
                    ["result_player_stats_score"] = StateDump.S(() => songResults?.PlayerStats?._Score_k__BackingField),
                    ["result_failed"] = StateDump.S(() => songResults?.PlayerStats?._Failed_k__BackingField),
                    ["game_state"] = StateDump.S(() => __instance.GameState),
                });
            }
            catch (Exception e) { Warn("Tour.FinishSong postfix", e); }
            finally { EndGig("Tour took the gig result"); }
        }

        /// <summary>If <c>Tour.FinishSong</c> throws, the postfix never runs: end the co-op gig state anyway, and log it. The exception is passed on unchanged.</summary>
        private static Exception Finalizer(Exception __exception)
        {
            if (__exception != null && GigActive)
            {
                TourLog.Event("coop_tour_finish_error", new() { ["error"] = $"{__exception.GetType().Name}: {__exception.Message}" });
                EndGig("Tour.FinishSong threw");
            }
            return __exception;
        }
    }
}
