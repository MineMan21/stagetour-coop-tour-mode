using System;
using System.Collections.Generic;
using HarmonyLib;
using RebirthClient.Campaign;
using RebirthClient.Campaign.TourTimeline;
using RebirthClient.Common;
using RebirthClient.Gameplay;
using StageTourCoop.Logging;
using CampaignTour = RebirthClient.Common.Campaign.Tour;
using TourGameState = RebirthClient.Common.Campaign.TourGameState;
using TourSongResult = RebirthClient.Common.Campaign.TourSongResult;
using GamePlayer = RebirthClient.Common.Players.Player;
using RebirthCommon.Song;

namespace StageTourCoop.Patches;

/// <summary>
/// Phase 1 research hooks. Every patch here is read-only: prefixes return void
/// (never skip the original) and nothing writes game state. Keep HOOKS.md in sync.
/// </summary>
internal static class TourLoggerPatches
{
    /// <summary>Applied one by one by <see cref="Plugin"/>, so a single broken hook is skipped.</summary>
    public static readonly Type[] All =
    {
        typeof(Tour_SetCurrentSong),
        typeof(Tour_SetCurrentInstrument),
        typeof(Tour_NextGameState),
        typeof(Tour_FinishSong),
        typeof(Tour_FinishTour),
        typeof(TourTimelineMenu_StartSong),
        typeof(TourTimelineMenu_EnterSong),
        typeof(CampaignMenuManager_RemoveNewPlayer),
        typeof(GameplayManager_SpawnPlayers),
        typeof(GameplayManager_FinishSong),
    };

    private static void Guard(string name, Action body)
    {
        // The trace line is flushed to disk before any game state is read. If the game crashes
        // natively, the last trace line shows whether the hook was entered at all.
        TourLog.Trace(name);
        try { body(); }
        catch (Exception e) { Plugin.Logger.LogWarning($"[tour] hook {name} threw {e.GetType().Name}: {e.Message}"); }
    }

    private static IntPtr _lastTourPtr;
    private static object _lastSeed;

    /// <summary>
    /// Emits run_start the first time a hook sees a new Tour (new object or new seed).
    /// Replaces a hook on Tour.Initialize, which takes a non-blittable struct by ref (see HOOKS.md).
    /// </summary>
    private static void NoteRun(CampaignTour t, string seenBy)
    {
        try
        {
            if (t == null) return;
            var ptr = t.Pointer;
            var seed = StateDump.S(() => t._startingSeed);
            if (ptr == _lastTourPtr && Equals(seed, _lastSeed)) return;
            _lastTourPtr = ptr;
            _lastSeed = seed;
            TourLog.Event("run_start", new()
            {
                ["detected_by"] = seenBy,
                ["tour"] = StateDump.Tour(t),
                ["players"] = StateDump.Players(),
            });
        }
        catch (Exception e) { Plugin.Logger.LogWarning($"[tour] run_start detection threw {e.GetType().Name}: {e.Message}"); }
    }

    private static Dictionary<string, object> WithTour(Dictionary<string, object> d = null)
    {
        d ??= new Dictionary<string, object>();
        d["tour"] = StateDump.Tour(GlobalVariables.Tour);
        return d;
    }

    // ------------------------------------------------------------ Tour run lifecycle

    /// <summary>Node/song picked: the Tour stores the song, its crowd desires and boss mod.</summary>
    [HarmonyPatch(typeof(CampaignTour), nameof(CampaignTour.SetCurrentSong))]
    internal static class Tour_SetCurrentSong
    {
        private static void Postfix(CampaignTour __instance, SongEntry song) => Guard("Tour.SetCurrentSong", () =>
        {
            NoteRun(__instance, "Tour.SetCurrentSong");
            TourLog.Event("song_selected", new()
            {
                ["song"] = StateDump.Song(song),
                ["tour"] = StateDump.Tour(__instance),
            });
        });
    }

    /// <summary>Instrument picked for the gig (Tour stores a single instrument).</summary>
    [HarmonyPatch(typeof(CampaignTour), nameof(CampaignTour.SetCurrentInstrument))]
    internal static class Tour_SetCurrentInstrument
    {
        private static void Postfix(CampaignTour __instance) => Guard("Tour.SetCurrentInstrument", () =>
            TourLog.Event("instrument_selected", new()
            {
                ["current_instrument"] = StateDump.S(() => __instance._currentInstrument),
                ["players"] = StateDump.Players(),
            }));
    }

    /// <summary>Tour state machine step (Lounge, SongSelect, PostSong, Win, Fail). Covers rewards and shop between dumps.</summary>
    [HarmonyPatch(typeof(CampaignTour), nameof(CampaignTour.NextGameState))]
    internal static class Tour_NextGameState
    {
        private static void Prefix(CampaignTour __instance, out TourGameState __state)
        {
            __state = default;
            try { __state = __instance.GameState; } catch { /* logged as unknown below */ }
        }

        private static void Postfix(CampaignTour __instance, TourGameState __state) => Guard("Tour.NextGameState", () =>
        {
            NoteRun(__instance, "Tour.NextGameState");
            TourLog.Event("tour_state_changed", new()
            {
                ["from"] = __state.ToString(),
                ["to"] = StateDump.S(() => __instance.GameState),
                ["tour"] = StateDump.Tour(__instance),
            });
        });
    }

    /// <summary>Gig result handed back to the Tour.</summary>
    [HarmonyPatch(typeof(CampaignTour), nameof(CampaignTour.FinishSong))]
    internal static class Tour_FinishSong
    {
        private static void Postfix(CampaignTour __instance, SongEntry entry, TourSongResult songResults) => Guard("Tour.FinishSong", () =>
            TourLog.Event("tour_song_finished", new()
            {
                ["song"] = StateDump.Song(entry),
                ["result"] = StateDump.SongResult(songResults),
                ["tour"] = StateDump.Tour(__instance),
            }));
    }

    /// <summary>Run end (win, fail or quit).</summary>
    [HarmonyPatch(typeof(CampaignTour), nameof(CampaignTour.FinishTour))]
    internal static class Tour_FinishTour
    {
        private static void Postfix(CampaignTour __instance) => Guard("Tour.FinishTour", () =>
            TourLog.Event("run_end", new()
            {
                ["final_score"] = StateDump.S(() => __instance.FinalScore),
                ["tour"] = StateDump.Tour(__instance),
            }));
    }

    // ------------------------------------------------------------ Tour menus

    /// <summary>Likely gig launch from the Tour timeline (RECON open question 4/5).</summary>
    [HarmonyPatch(typeof(TourTimelineMenu), nameof(TourTimelineMenu.StartSong))]
    internal static class TourTimelineMenu_StartSong
    {
        private static void Prefix() => Guard("TourTimelineMenu.StartSong", () =>
        {
            NoteRun(GlobalVariables.Tour, "TourTimelineMenu.StartSong");
            TourLog.Event("gig_launch_requested", WithTour(new() { ["players"] = StateDump.Players() }));
        });
    }

    /// <summary>Static launch helper; logged lightly to see whether and when it runs.</summary>
    [HarmonyPatch(typeof(TourTimelineMenu), nameof(TourTimelineMenu.EnterSong))]
    internal static class TourTimelineMenu_EnterSong
    {
        private static void Prefix() => Guard("TourTimelineMenu.EnterSong", () =>
            TourLog.Event("gig_enter_song", new()));
    }

    /// <summary>Suspected single-player enforcement in Tour menus (RECON open question 1).</summary>
    [HarmonyPatch(typeof(CampaignMenuManager), nameof(CampaignMenuManager.RemoveNewPlayer))]
    internal static class CampaignMenuManager_RemoveNewPlayer
    {
        private static void Prefix(GamePlayer player, int slot) => Guard("CampaignMenuManager.RemoveNewPlayer", () =>
            TourLog.Event("campaign_remove_new_player", new()
            {
                ["slot"] = slot,
                ["player"] = StateDump.Player(player, slot),
                ["players_before"] = StateDump.Players(),
            }));
    }

    // ------------------------------------------------------------ Gameplay (all modes)

    /// <summary>Highways spawned. Logged in every mode so Tour and Quickplay band sessions can be compared.</summary>
    [HarmonyPatch(typeof(GameplayManager), nameof(GameplayManager.SpawnPlayers))]
    internal static class GameplayManager_SpawnPlayers
    {
        private static void Postfix(GameplayManager __instance) => Guard("GameplayManager.SpawnPlayers", () =>
        {
            var data = new Dictionary<string, object>
            {
                ["gameplay"] = StateDump.Gameplay(__instance),
                ["players"] = StateDump.Players(),
            };
            if (StateDump.S(() => __instance.IsCampaignMode) is true) WithTour(data);
            TourLog.Event("gameplay_players_spawned", data);
        });
    }

    /// <summary>Song end, before the results screen. Band totals and per-controller selections.</summary>
    [HarmonyPatch(typeof(GameplayManager), nameof(GameplayManager.FinishSong))]
    internal static class GameplayManager_FinishSong
    {
        private static void Prefix(GameplayManager __instance) => Guard("GameplayManager.FinishSong", () =>
        {
            var data = new Dictionary<string, object> { ["gameplay"] = StateDump.Gameplay(__instance) };
            if (StateDump.S(() => __instance.IsCampaignMode) is true) WithTour(data);
            TourLog.Event("gameplay_song_end", data);
        });
    }
}
