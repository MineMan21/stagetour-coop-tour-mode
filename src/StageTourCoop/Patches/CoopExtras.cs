using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using RebirthClient.Gameplay;
using RebirthClient.Gameplay.Controllers;
using RebirthClient.Gameplay.HUD.Campaign;
using RebirthCommon.Engine;
using RebirthCommon.Engine.Common;
using RebirthCommon.Engine.Stats;
using StageTourCoop.Logging;
using UnityEngine;
using MainMenuScreen = RebirthClient.Menu.MainMenu.MainMenu;
using TourSongResult = RebirthClient.Common.Campaign.TourSongResult;
using Il2CppGeneric = Il2CppSystem.Collections.Generic;

namespace StageTourCoop.Patches;

/// <summary>
/// Phase 3 step 4 (0.3.2): fixes from the first real co-op gig. Helpers are called from CoopPatches;
/// the two hook classes here are listed in <see cref="CoopPatches.All"/>.
///
/// Reflection rule (0.2.0 crash): only touch interop <b>field</b> wrappers (a property that has a
/// matching static <c>NativeFieldInfoPtr_&lt;name&gt;</c>). Those read or write memory at a field
/// offset. Never invoke arbitrary native getters by reflection.
/// </summary>
internal static class CoopExtras
{
    // ------------------------------------------------------------ interop field reflection

    private static IEnumerable<PropertyInfo> FieldWrappers(Type t)
    {
        for (var type = t; type != null && type != typeof(Il2CppObjectBase); type = type.BaseType)
        {
            foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                if (type.GetField("NativeFieldInfoPtr_" + p.Name, BindingFlags.NonPublic | BindingFlags.Static) != null)
                    yield return p;
            }
        }
    }

    private static bool IsPlayerStatsCollection(Type t) =>
        t.IsGenericType && t.GetGenericArguments().Contains(typeof(PlayerResultStats));

    // ------------------------------------------------------------ 1. fail rule: lock a failed player's meter

    /// <summary>
    /// Best effort: stop a failed player's energy meter from refilling by setting the health their
    /// note hits give to 0. Finds the player's <c>HealthBar</c> through the engine config
    /// (<c>IEngineControl.GetConfig()</c>, a field of type HealthBar/BaseMeter). Logs what it did.
    /// </summary>
    public static Dictionary<string, object> LockMeter(PlayerController controller)
    {
        var info = new Dictionary<string, object>();
        try
        {
            var config = controller?.EngineControl?.GetConfig();
            if (config == null) { info["meter_lock"] = "no engine config"; return info; }
            HealthBar bar = null;
            foreach (var p in FieldWrappers(config.GetType()))
            {
                if (!typeof(BaseMeter).IsAssignableFrom(p.PropertyType)) continue;
                if (p.GetValue(config) is Il2CppObjectBase o) bar = o.TryCast<HealthBar>();
                if (bar != null) { info["meter_field"] = p.Name; break; }
            }
            if (bar == null)
            {
                info["meter_lock"] = "no HealthBar field on " + config.GetType().Name;
                info["config_fields"] = FieldWrappers(config.GetType()).Select(p => $"{p.Name}:{p.PropertyType.Name}").ToList();
                return info;
            }
            info["health_on_hit_before"] = bar.HealthOnNoteHit;
            info["health_on_hit_sp_before"] = bar.HealthOnNoteHitSp;
            bar.HealthOnNoteHit = 0;
            bar.HealthOnNoteHitSp = 0;
            info["meter_lock"] = "note hits give no health";
        }
        catch (Exception e) { info["meter_lock"] = $"failed: {e.GetType().Name}: {e.Message}"; }
        return info;
    }

    // ------------------------------------------------------------ 2. Tour result validity

    /// <summary>
    /// The 0.3.1 gig ended with <c>InvalidOperationException: An invalid tour song result was created!</c>
    /// in <c>Tour.FinishSong</c>: the Tour checks <c>TourSongResult.IsValid()</c> and expects one
    /// player's stats. If the result is invalid and its <c>ResultStats</c> holds more than one
    /// <c>PlayerResultStats</c>, merge them into one entry (slot 0's, with the band's summed score;
    /// failed only if everyone failed). Logs the shape of ResultStats so a wrong guess shows up.
    /// </summary>
    public static void MakeResultSinglePlayer(TourSongResult result)
    {
        var info = new Dictionary<string, object>();
        try
        {
            bool before = result.IsValid();
            info["valid_before"] = before;
            var stats = result._Stats_k__BackingField;
            if (stats == null) { info["error"] = "no ResultStats"; return; }
            var wrappers = FieldWrappers(stats.GetType()).ToList();
            info["result_stats_fields"] = wrappers.Select(p => $"{p.Name}:{p.PropertyType.Name}").ToList();
            if (before) return;

            var changed = new List<string>();
            foreach (var p in wrappers.Where(p => IsPlayerStatsCollection(p.PropertyType)))
            {
                var value = p.GetValue(stats);
                if (value is Il2CppReferenceArray<PlayerResultStats> arr && arr.Length > 1)
                {
                    var merged = Merge(Enumerable.Range(0, arr.Length).Select(i => arr[i]).ToList());
                    var one = new Il2CppReferenceArray<PlayerResultStats>(1);
                    one[0] = merged;
                    p.SetValue(stats, one);
                    changed.Add($"{p.Name}: {arr.Length} -> 1");
                }
                else if (value is Il2CppGeneric.List<PlayerResultStats> list && list.Count > 1)
                {
                    var all = new List<PlayerResultStats>();
                    for (int i = 0; i < list.Count; i++) all.Add(list[i]);
                    var merged = Merge(all);
                    var one = new Il2CppGeneric.List<PlayerResultStats>();
                    one.Add(merged);
                    p.SetValue(stats, one);
                    changed.Add($"{p.Name}: {all.Count} -> 1");
                }
                else info[p.Name] = value == null ? "null" : "not changed";
            }
            info["changed"] = changed;
            info["valid_after"] = result.IsValid();
        }
        catch (Exception e) { info["error"] = $"{e.GetType().Name}: {e.Message}"; }
        finally { TourLog.Event("coop_result_check", info); }
    }

    private static PlayerResultStats Merge(List<PlayerResultStats> players)
    {
        var first = players.FirstOrDefault(p => p != null);
        if (first == null) return null;
        ulong total = 0;
        bool allFailed = true;
        foreach (var p in players.Where(p => p != null))
        {
            total += p._Score_k__BackingField;
            allFailed &= p._Failed_k__BackingField;
        }
        first._Score_k__BackingField = total;
        first._Failed_k__BackingField = allFailed;
        return first;
    }

    // ------------------------------------------------------------ 3. entering the Tour with players joined

    /// <summary>
    /// The main menu won't open the Tour with more than one player joined ("single player only"
    /// dialog, then players 2-4 are removed). <c>MainMenu.IsInSingleMode()</c> is the check its Tour
    /// entry uses (CallerCount 2: <c>ShowCampaignSubMenu</c> / <c>EnterCampaign</c>). While co-op is
    /// allowed, report single mode. The original value is logged, so a wrong guess shows up.
    /// </summary>
    [HarmonyPatch(typeof(MainMenuScreen), nameof(MainMenuScreen.IsInSingleMode))]
    internal static class Coop_TourEntry
    {
        private static void Postfix(ref bool __result)
        {
            try
            {
                bool original = __result;
                if (!CoopPatches.CoopAllowed(out var reason))
                {
                    TourLog.Event("coop_tour_entry", new() { ["single_mode"] = original, ["changed"] = false, ["reason"] = reason });
                    return;
                }
                __result = true;
                TourLog.Event("coop_tour_entry", new() { ["single_mode"] = original, ["changed"] = !original, ["players"] = StateDump.Players() });
            }
            catch (Exception e) { Plugin.Logger.LogWarning($"[coop] MainMenu.IsInSingleMode threw {e.GetType().Name}: {e.Message}"); }
        }
    }

    // ------------------------------------------------------------ 4. challenges HUD position

    /// <summary>
    /// The crowd desire ("challenges") panel sits at the side of the screen and covers outer
    /// highways in co-op. In a co-op gig, move it to the top-left corner of the screen: reparent it
    /// to the root canvas (out of any layout group) and anchor it top-left.
    /// </summary>
    [HarmonyPatch(typeof(CrowdDesireProgressContainer), nameof(CrowdDesireProgressContainer.GameplayStart))]
    internal static class Coop_ChallengesTopLeft
    {
        private static void Postfix(CrowdDesireProgressContainer __instance)
        {
            try
            {
                if (!CoopPatches.GigActive || !Plugin.CoopChallengesTopLeft.Value) return;
                var rt = __instance.GetComponent<RectTransform>();
                var canvas = __instance.GetComponentInParent<Canvas>()?.rootCanvas;
                if (rt == null || canvas == null)
                {
                    TourLog.Event("coop_challenges_moved", new() { ["moved"] = false, ["why"] = rt == null ? "no RectTransform" : "no canvas" });
                    return;
                }
                var before = $"parent={rt.parent?.name} anchorMin={rt.anchorMin} anchorMax={rt.anchorMax} pivot={rt.pivot} pos={rt.anchoredPosition}";
                rt.SetParent(canvas.transform, false);
                rt.anchorMin = new Vector2(0f, 1f);
                rt.anchorMax = new Vector2(0f, 1f);
                rt.pivot = new Vector2(0f, 1f);
                rt.anchoredPosition = new Vector2(Plugin.CoopChallengesOffsetX.Value, -Plugin.CoopChallengesOffsetY.Value);
                TourLog.Event("coop_challenges_moved", new()
                {
                    ["moved"] = true,
                    ["before"] = before,
                    ["after"] = $"parent={rt.parent?.name} pos={rt.anchoredPosition} size={rt.rect.size}",
                });
            }
            catch (Exception e) { Plugin.Logger.LogWarning($"[coop] moving the challenges panel threw {e.GetType().Name}: {e.Message}"); }
        }
    }
}
