using System;
using System.Collections.Generic;
using HarmonyLib;
using RebirthClient.Common;
using RebirthClient.Gameplay;
using RebirthClient.Gameplay.Controllers;
using RebirthCommon.Engine;
using RebirthCommon.Engine.Stats;
using RebirthCommon.Info;
using StageTourCoop.Logging;
using GameInputManager = RebirthClient.Common.Input.InputManager;
using InputDevice = UnityEngine.InputSystem.InputDevice;
using GamePlayer = RebirthClient.Common.Players.Player;
using GameLocalPlayer = RebirthClient.Common.Players.LocalPlayer;
using PlayerContainer = RebirthClient.Common.Players.PlayerContainer;
using Profile = RebirthClient.Common.Players.Profile;
using DifficultySelectMenu = RebirthClient.Menu.DifficultySelect.DifficultySelect;
using SongSelectionSubMenu = RebirthClient.Campaign.TourTimeline.SongSelection.SongSelectionSubMenu;

namespace StageTourCoop.Patches;

/// <summary>
/// Phase 2 research hooks: local band play (join and leave, device assignment, per-player
/// settings, the band launch, fails and per-player results). Read-only like the Tour logger:
/// prefixes return void and nothing writes game state. Keep HOOKS.md in sync.
/// These are research hooks. Phase 3 is expected to keep only the few it needs.
/// </summary>
internal static class BandLoggerPatches
{
    public static readonly Type[] All =
    {
        typeof(InputManager_JoinPlayer),
        typeof(InputManager_RegisterPlayer),
        typeof(InputManager_UnregisterPlayer),
        typeof(PlayerContainer_RemoveLocalPlayer),
        typeof(PlayerContainer_SwapPlayerProfile),
        typeof(Profile_SetInstrument),
        typeof(Profile_SetDifficulty),
        typeof(Profile_SetModifiers),
        typeof(SongSelectionSubMenu_OnInstrumentSelected),
        typeof(DifficultySelect_StartGame),
        typeof(GameplayManager_DespawnPlayer),
        typeof(GameplayManager_OnPlayerFailed),
        typeof(GameplayManager_OnPlayerRecovered),
        typeof(GameplayManager_FailOutPlayer),
        typeof(GameplayManager_FailOutBand),
        typeof(GameplayManager_SaveReplayAndStats),
    };

    /// <summary>Set from config: add an IL2CPP stack trace to profile_changed events.</summary>
    internal static bool CaptureStacks = true;

    private static void Guard(string name, Action body)
    {
        TourLog.Trace(name);
        try { body(); }
        catch (Exception e) { Plugin.Logger.LogWarning($"[band] hook {name} threw {e.GetType().Name}: {e.Message}"); }
    }

    /// <summary>Cheap context for menu-side events. Event order in the log shows the rest.</summary>
    private static object Context() => new Dictionary<string, object>
    {
        ["tour_state"] = StateDump.S(() => GlobalVariables.Tour?.GameState),
        ["active_player_count"] = StateDump.S(() => GlobalVariables.Players?.ActivePlayerCount),
    };

    // ------------------------------------------------------------ Join, leave, devices

    /// <summary>A device asked to join (button press on an unassigned device).</summary>
    [HarmonyPatch(typeof(GameInputManager), nameof(GameInputManager.JoinPlayer))]
    internal static class InputManager_JoinPlayer
    {
        private static void Prefix(InputDevice device) => Guard("InputManager.JoinPlayer", () =>
            TourLog.Event("input_join_requested", new()
            {
                ["device"] = StateDump.Device(device),
                ["context"] = Context(),
                ["players_before"] = StateDump.Players(),
            }));
    }

    /// <summary>Device-to-player assignment.</summary>
    [HarmonyPatch(typeof(GameInputManager), nameof(GameInputManager.RegisterPlayer))]
    internal static class InputManager_RegisterPlayer
    {
        private static void Postfix(int playerIndex, GamePlayer player, InputDevice device) => Guard("InputManager.RegisterPlayer", () =>
            TourLog.Event("input_player_registered", new()
            {
                ["player_index"] = playerIndex,
                ["device"] = StateDump.Device(device),
                ["player"] = StateDump.Player(player, playerIndex),
                ["context"] = Context(),
                ["players"] = StateDump.Players(),
            }));
    }

    [HarmonyPatch(typeof(GameInputManager), nameof(GameInputManager.UnregisterPlayer))]
    internal static class InputManager_UnregisterPlayer
    {
        private static void Prefix(int playerIndex) => Guard("InputManager.UnregisterPlayer", () =>
            TourLog.Event("input_player_unregistered", new()
            {
                ["player_index"] = playerIndex,
                ["context"] = Context(),
                ["players_before"] = StateDump.Players(),
            }));
    }

    [HarmonyPatch(typeof(PlayerContainer), nameof(PlayerContainer.RemoveLocalPlayer))]
    internal static class PlayerContainer_RemoveLocalPlayer
    {
        private static void Prefix(GameLocalPlayer player) => Guard("PlayerContainer.RemoveLocalPlayer", () =>
            TourLog.Event("player_removed", new()
            {
                ["player"] = StateDump.Player(player, -1),
                ["context"] = Context(),
                ["players_before"] = StateDump.Players(),
            }));
    }

    /// <summary>A player's whole profile is replaced (profile pick, guest, or a Tour push).</summary>
    [HarmonyPatch(typeof(PlayerContainer), nameof(PlayerContainer.SwapPlayerProfile))]
    internal static class PlayerContainer_SwapPlayerProfile
    {
        private static void Prefix(GamePlayer player, Profile newProfile) => Guard("PlayerContainer.SwapPlayerProfile", () =>
            TourLog.Event("player_profile_swapped", new()
            {
                ["player"] = StateDump.Player(player, -1),
                ["new_profile"] = new Dictionary<string, object>
                {
                    ["name"] = StateDump.S(() => newProfile?.Name),
                    ["ptr"] = StateDump.S(() => StateDump.Ptr(newProfile)),
                    ["instrument"] = StateDump.S(() => newProfile?.Instrument),
                    ["difficulty"] = StateDump.S(() => newProfile?.Difficulty),
                    ["modifiers"] = StateDump.S(() => newProfile?.Modifiers),
                },
                ["context"] = Context(),
            }));
    }

    // ------------------------------------------------------------ Per-player settings
    //
    // Phase 1 saw the Tour push its difficulty, instrument and boss modifier onto the player
    // between TourTimelineMenu.StartSong and SpawnPlayers. These setters show when and,
    // if the IL2CPP stack trace works, from where. Only changes are logged.

    private static void ProfileChanged(string field, Profile profile, object from, object to)
    {
        var data = new Dictionary<string, object>
        {
            ["field"] = field,
            ["from"] = from?.ToString(),
            ["to"] = to?.ToString(),
            ["profile"] = StateDump.S(() => profile?.Name),
            ["profile_ptr"] = StateDump.S(() => StateDump.Ptr(profile)),
            ["slot"] = StateDump.S(() => StateDump.SlotOfProfile(profile)),
            ["context"] = Context(),
        };
        if (CaptureStacks)
        {
            TourLog.Trace("profile_changed:stack");
            data["stack"] = StateDump.Il2CppStack();
        }
        TourLog.Event("profile_changed", data);
    }

    [HarmonyPatch(typeof(Profile), nameof(Profile.Instrument), MethodType.Setter)]
    internal static class Profile_SetInstrument
    {
        private static void Prefix(Profile __instance, Instrument value)
        {
            // Setters can run often; trace and log only real changes.
            Instrument old;
            try { old = __instance.Instrument; } catch { return; }
            if (old != value) Guard("Profile.set_Instrument", () => ProfileChanged("instrument", __instance, old, value));
        }
    }

    [HarmonyPatch(typeof(Profile), nameof(Profile.Difficulty), MethodType.Setter)]
    internal static class Profile_SetDifficulty
    {
        private static void Prefix(Profile __instance, Difficulty value)
        {
            // Setters can run often; trace and log only real changes.
            Difficulty old;
            try { old = __instance.Difficulty; } catch { return; }
            if (old != value) Guard("Profile.set_Difficulty", () => ProfileChanged("difficulty", __instance, old, value));
        }
    }

    [HarmonyPatch(typeof(Profile), nameof(Profile.Modifiers), MethodType.Setter)]
    internal static class Profile_SetModifiers
    {
        private static void Prefix(Profile __instance, NoteModifier value)
        {
            // Setters can run often; trace and log only real changes.
            NoteModifier old;
            try { old = __instance.Modifiers; } catch { return; }
            if (old != value) Guard("Profile.set_Modifiers", () => ProfileChanged("modifiers", __instance, old, value));
        }
    }

    // ------------------------------------------------------------ Launch

    /// <summary>Tour: the player picks the instrument part for a song (one choice for the whole Tour gig).</summary>
    [HarmonyPatch(typeof(SongSelectionSubMenu), nameof(SongSelectionSubMenu.OnInstrumentSelected))]
    internal static class SongSelectionSubMenu_OnInstrumentSelected
    {
        private static void Prefix(Instrument instrument) => Guard("SongSelectionSubMenu.OnInstrumentSelected", () =>
            TourLog.Event("tour_instrument_picked", new()
            {
                ["instrument"] = instrument.ToString(),
                ["tour_current_instrument"] = StateDump.S(() => GlobalVariables.Tour?._currentInstrument),
                ["players"] = StateDump.Players(),
            }));
    }

    /// <summary>Quickplay band launch: everyone readied up on the difficulty-select screen.</summary>
    [HarmonyPatch(typeof(DifficultySelectMenu), nameof(DifficultySelectMenu.StartGame))]
    internal static class DifficultySelect_StartGame
    {
        private static void Prefix() => Guard("DifficultySelect.StartGame", () =>
            TourLog.Event("band_launch_requested", new()
            {
                ["players"] = StateDump.Players(),
                ["context"] = Context(),
            }));
    }

    // ------------------------------------------------------------ Gameplay: highways, fails, results

    [HarmonyPatch(typeof(GameplayManager), nameof(GameplayManager.DespawnPlayer))]
    internal static class GameplayManager_DespawnPlayer
    {
        private static void Prefix(GameplayManager __instance, GamePlayer player, int playerIndex) => Guard("GameplayManager.DespawnPlayer", () =>
            TourLog.Event("gameplay_player_despawned", new()
            {
                ["player_index"] = playerIndex,
                ["player"] = StateDump.Player(player, playerIndex),
                ["controller_count_before"] = StateDump.S(() => __instance._controllers?.Count),
            }));
    }

    private static void PlayerFailEvent(string name, GameplayManager gm, PlayerController pc) =>
        TourLog.Event(name, new()
        {
            ["controller"] = StateDump.S(() => StateDump.Controller(gm, pc)),
            ["player_fail_count"] = StateDump.S(() => gm._playerFailCount),
            ["band_players_failing"] = StateDump.S(() => gm._band?._playersFailing),
            ["band_health"] = StateDump.S(() => gm.BandHealth),
            ["controller_count"] = StateDump.S(() => gm._controllers?.Count),
            ["is_campaign"] = StateDump.S(() => gm.IsCampaignMode),
            ["is_tour_failing_out"] = StateDump.S(() => gm._isTourFailingOut),
        });

    /// <summary>One player's health ran out.</summary>
    [HarmonyPatch(typeof(GameplayManager), nameof(GameplayManager.OnPlayerFailed))]
    internal static class GameplayManager_OnPlayerFailed
    {
        private static void Postfix(GameplayManager __instance, PlayerController controller) => Guard("GameplayManager.OnPlayerFailed", () =>
            PlayerFailEvent("gameplay_player_failed", __instance, controller));
    }

    [HarmonyPatch(typeof(GameplayManager), nameof(GameplayManager.OnPlayerRecovered))]
    internal static class GameplayManager_OnPlayerRecovered
    {
        private static void Postfix(GameplayManager __instance, PlayerController controller) => Guard("GameplayManager.OnPlayerRecovered", () =>
            PlayerFailEvent("gameplay_player_recovered", __instance, controller));
    }

    /// <summary>Fail-out of a single local player.</summary>
    [HarmonyPatch(typeof(GameplayManager), nameof(GameplayManager.FailOut), new[] { typeof(GameLocalPlayer) })]
    internal static class GameplayManager_FailOutPlayer
    {
        private static void Prefix(GameplayManager __instance, GameLocalPlayer localPlayer) => Guard("GameplayManager.FailOut(LocalPlayer)", () =>
            TourLog.Event("gameplay_fail_out_player", new()
            {
                ["player"] = StateDump.Player(localPlayer, -1),
                ["gameplay"] = StateDump.Gameplay(__instance),
            }));
    }

    /// <summary>Fail-out of the whole song/band.</summary>
    [HarmonyPatch(typeof(GameplayManager), nameof(GameplayManager.FailOut), new Type[0])]
    internal static class GameplayManager_FailOutBand
    {
        private static void Prefix(GameplayManager __instance) => Guard("GameplayManager.FailOut()", () =>
            TourLog.Event("gameplay_fail_out", new() { ["gameplay"] = StateDump.Gameplay(__instance) }));
    }

    /// <summary>
    /// The game's own result object at song end, with per-player stats. ResultStats couldn't be
    /// decompiled, so its properties are read by reflection on the interop wrapper.
    /// </summary>
    [HarmonyPatch(typeof(GameplayManager), nameof(GameplayManager.SaveReplayAndStats))]
    internal static class GameplayManager_SaveReplayAndStats
    {
        private static void Prefix(GameplayManager __instance, ResultStats resultStats) => Guard("GameplayManager.SaveReplayAndStats", () =>
            TourLog.Event("gameplay_result_stats", new()
            {
                ["result_stats"] = StateDump.S(() => StateDump.Reflect(resultStats)),
                ["is_campaign"] = StateDump.S(() => __instance.IsCampaignMode),
                ["save_allowance"] = StateDump.S(() => __instance._band?.SaveAllowance),
            }));
    }
}
