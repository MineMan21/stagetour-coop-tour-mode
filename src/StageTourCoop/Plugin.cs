using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using StageTourCoop.Logging;
using StageTourCoop.Patches;

namespace StageTourCoop;

[BepInPlugin(PluginInfo.GUID, PluginInfo.NAME, PluginInfo.VERSION)]
public class Plugin : BasePlugin
{
    internal static ManualLogSource Logger;

    internal static ConfigEntry<bool> Enabled;
    internal static ConfigEntry<bool> TourLoggerEnabled;
    internal static ConfigEntry<bool> WriteJsonFile;
    internal static ConfigEntry<bool> LogStateToConsole;
    internal static ConfigEntry<bool> TraceHooks;
    internal static ConfigEntry<bool> BandLoggerEnabled;
    internal static ConfigEntry<bool> CoopEnabled;
    internal static ConfigEntry<bool> CoopBandFailRule;
    internal static ConfigEntry<bool> CoopScoreDivideByPlayers;
    internal static ConfigEntry<bool> CoopChallengesTopLeft;
    internal static ConfigEntry<float> CoopChallengesOffsetX;
    internal static ConfigEntry<float> CoopChallengesOffsetY;
    internal static ConfigEntry<float> CoopChallengesScale;
    internal static ConfigEntry<bool> CoopAchievements;
    internal static ConfigEntry<bool> CoopOutMeterNoGain;
    internal static ConfigEntry<bool> CoopPartPicker;

    private Harmony _harmony;

    public override void Load()
    {
        Logger = Log;

        Enabled = Config.Bind("General", "Enabled", true,
            "Master switch. When false the mod applies no patches at all.");
        TourLoggerEnabled = Config.Bind("Logging", "TourLogger", true,
            "Phase 1 research logger: records Tour and gameplay transitions. Read-only; it changes no game behaviour.");
        WriteJsonFile = Config.Bind("Logging", "WriteJsonFile", true,
            "Also write every logged event as one JSON line to BepInEx/StageTourCoop/logs/.");
        LogStateToConsole = Config.Bind("Logging", "LogStateToBepInExLog", true,
            "Write the full state dump of each event to the BepInEx log (LogOutput.log), not just the event name.");

        TraceHooks = Config.Bind("Logging", "TraceHooks", true,
            "Write a short line to the JSON log file each time a hook is entered, before any game state is read. Helps locate native crashes.");

        BandLoggerEnabled = Config.Bind("Logging", "BandLogger", false,
            "Phase 2 research logger: join/leave, device assignment, per-player settings, band launch, fails and per-player results. Read-only. Needs TourLogger = true. Off by default since 0.3.3: with it on, the game crashed at boot while loading profiles (PROGRESS Phase 3 step 6).");

        CoopEnabled = Config.Bind("Coop", "Enabled", true,
            "Phase 3: let 2-4 local players play Tour gigs together. Only works while the game is offline (not logged in), so co-op scores can never reach a leaderboard.");
        CoopBandFailRule = Config.Bind("Coop", "BandFailRule", true,
            "Co-op fail rule (like Quickplay no-fail): a player whose meter hits zero is out for the rest of the song and their meter can't refill; the gig is lost only when every player is out. When false, the Tour's own rule applies (one fail ends the gig).");
        CoopScoreDivideByPlayers = Config.Bind("Coop", "ScoreDivideByPlayers", true,
            "Divide the score a co-op gig adds to the Tour by the number of players, so co-op isn't stronger than solo.");
        CoopChallengesTopLeft = Config.Bind("Coop", "ChallengesTopLeft", true,
            "In co-op gigs, move the challenges (crowd desire) panel to the top-left corner so it doesn't cover the outer highways.");
        CoopChallengesOffsetX = Config.Bind("Coop", "ChallengesOffsetX", 40f,
            "Distance of the challenges panel from the left edge of the screen, in canvas units.");
        CoopChallengesOffsetY = Config.Bind("Coop", "ChallengesOffsetY", 40f,
            "Distance of the challenges panel from the top edge of the screen, in canvas units.");
        CoopChallengesScale = Config.Bind("Coop", "ChallengesScale", 1f,
            "Size of the challenges panel in co-op gigs (1 = the game's own size; 0.25 to 4).");
        CoopAchievements = Config.Bind("Coop", "Achievements", true,
            "Let the game process achievements after a co-op gig (with every player's stats). False skips achievements in co-op gigs.");
        CoopPartPicker = Config.Bind("Coop", "PartPicker", true,
            "With 2+ players, the Tour's part list asks for each player's part in turn (\"Player 1's part\", \"Player 2's part\", ...). False: players 2-4 play the part set in their profile.");
        CoopOutMeterNoGain = Config.Bind("Coop", "OutMeterNoGain", true,
            "For a player who is out, also set their meter's own 'failed' flags, so the game shouldn't refill it at all (0.3.6, untested). False keeps only the per-frame reset to zero, which can flicker.");

        Log.LogInfo($"{PluginInfo.NAME} {PluginInfo.VERSION} loading");
        if (!Enabled.Value)
        {
            Log.LogInfo("Disabled in config; no patches applied.");
            return;
        }

        _harmony = new Harmony(PluginInfo.GUID);

        if (TourLoggerEnabled.Value)
        {
            TourLog.Open(WriteJsonFile.Value, LogStateToConsole.Value);
            TourLog.TraceEnabled = TraceHooks.Value;
            int ok = 0, failed = 0, skipped = 0;
            ApplyHooks(TourLoggerPatches.All, "Tour logger", ref ok, ref failed, ref skipped);
            if (BandLoggerEnabled.Value)
            {
                ApplyHooks(BandLoggerPatches.All, "Band logger", ref ok, ref failed, ref skipped);
            }
            Log.LogInfo($"Loggers: {ok} hooks applied, {failed} failed, {skipped} off in config.");
            TourLog.Event("plugin_loaded", new() { ["hooks_ok"] = ok, ["hooks_failed"] = failed, ["hooks_off"] = skipped, ["version"] = PluginInfo.VERSION, ["band_logger"] = BandLoggerEnabled.Value });
        }
        else
        {
            Log.LogInfo("Tour logger disabled in config.");
        }

        if (CoopEnabled.Value)
        {
            int ok = 0, failed = 0, skipped = 0;
            ApplyHooks(CoopPatches.All, "Co-op", ref ok, ref failed, ref skipped);
            Log.LogInfo($"Co-op: {ok} hooks applied, {failed} failed, {skipped} off in config.");
            TourLog.Event("coop_loaded", new() { ["hooks_ok"] = ok, ["hooks_failed"] = failed, ["hooks_off"] = skipped, ["band_fail_rule"] = CoopBandFailRule.Value, ["score_divide_by_players"] = CoopScoreDivideByPlayers.Value, ["challenges_top_left"] = CoopChallengesTopLeft.Value });
        }
        else
        {
            Log.LogInfo("Co-op disabled in config ([Coop] Enabled = false); Tour stays single player.");
        }
    }

    /// <summary>Hooks that ship switched off because they crashed the game in a test. Only affects new config files.</summary>
    private static readonly HashSet<Type> DefaultOffHooks = new() { typeof(CoopExtras.Coop_TourEntry) };

    private void ApplyHooks(Type[] patches, string group, ref int ok, ref int failed, ref int skipped)
    {
        foreach (var patch in patches)
        {
            // One switch per hook, so a hook that crashes the game can be turned off without a rebuild.
            bool defaultOn = !DefaultOffHooks.Contains(patch);
            var on = Config.Bind("Hooks", patch.Name, defaultOn,
                $"Apply this {group} hook. See HOOKS.md for what it does." + (defaultOn ? "" : " Off by default: known to crash the game (see HOOKS.md)."));
            if (!on.Value)
            {
                skipped++;
                Log.LogInfo($"Hook {patch.Name} is off in config.");
                continue;
            }

            // Patch each hook on its own so one missing method (after a game update)
            // disables only that hook, not the whole plugin.
            try
            {
                // Flushed to the JSON log before patching, so a native crash while patching names the hook.
                TourLog.Trace("apply " + patch.Name);
                _harmony.CreateClassProcessor(patch).Patch();
                ok++;
            }
            catch (Exception e)
            {
                failed++;
                Log.LogError($"Hook {patch.Name} failed to apply and is disabled: {e.GetType().Name}: {e.Message}");
            }
        }
    }
}
