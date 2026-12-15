using System;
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
    internal static ConfigEntry<bool> ProfileChangeStacks;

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

        BandLoggerEnabled = Config.Bind("Logging", "BandLogger", true,
            "Phase 2 research logger: join/leave, device assignment, per-player settings, band launch, fails and per-player results. Read-only. Needs TourLogger = true.");
        ProfileChangeStacks = Config.Bind("Logging", "ProfileChangeStacks", true,
            "Add the game's IL2CPP stack trace to each profile_changed event, to find where the Tour pushes its settings onto players. Turn off if it crashes or is too slow.");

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
                BandLoggerPatches.CaptureStacks = ProfileChangeStacks.Value;
                ApplyHooks(BandLoggerPatches.All, "Band logger", ref ok, ref failed, ref skipped);
            }
            Log.LogInfo($"Loggers: {ok} hooks applied, {failed} failed, {skipped} off in config.");
            TourLog.Event("plugin_loaded", new() { ["hooks_ok"] = ok, ["hooks_failed"] = failed, ["hooks_off"] = skipped, ["version"] = PluginInfo.VERSION, ["band_logger"] = BandLoggerEnabled.Value });
        }
        else
        {
            Log.LogInfo("Tour logger disabled in config.");
        }
    }

    private void ApplyHooks(Type[] patches, string group, ref int ok, ref int failed, ref int skipped)
    {
        foreach (var patch in patches)
        {
            // One switch per hook, so a hook that crashes the game can be turned off without a rebuild.
            var on = Config.Bind("Hooks", patch.Name, true,
                $"Apply this {group} hook. See HOOKS.md for what it does.");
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
