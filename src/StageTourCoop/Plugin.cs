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
            foreach (var patch in TourLoggerPatches.All)
            {
                // One switch per hook, so a hook that crashes the game can be turned off without a rebuild.
                var on = Config.Bind("Hooks", patch.Name, true,
                    "Apply this Tour logger hook. See HOOKS.md for what it does.");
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
            Log.LogInfo($"Tour logger: {ok} hooks applied, {failed} failed, {skipped} off in config.");
            TourLog.Event("plugin_loaded", new() { ["hooks_ok"] = ok, ["hooks_failed"] = failed, ["hooks_off"] = skipped, ["version"] = PluginInfo.VERSION });
        }
        else
        {
            Log.LogInfo("Tour logger disabled in config.");
        }
    }
}
