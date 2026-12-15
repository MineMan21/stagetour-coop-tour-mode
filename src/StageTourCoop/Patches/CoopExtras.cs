using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using RebirthClient.Gameplay;
using RebirthClient.Gameplay.Controllers;
using RebirthClient.Common.Achievements;
using RebirthClient.Gameplay.HUD.Campaign;
using RebirthCommon.Engine;
using RebirthCommon.Engine.Common;
using RebirthCommon.Engine.Stats;
using RebirthCommon.Info;
using RebirthCommon.Song;
using StageTourCoop.Logging;
using UnityEngine;
using UnityEngine.UI;
using MainMenuScreen = RebirthClient.Menu.MainMenu.MainMenu;
using FlexLayout = Gilzoide.FlexUi.FlexLayout;
using FlexAlign = Gilzoide.FlexUi.Yoga.Align;
using FlexDirection = Gilzoide.FlexUi.Yoga.FlexDirection;
using FlexJustify = Gilzoide.FlexUi.Yoga.Justify;
using TourSongResult = RebirthClient.Common.Campaign.TourSongResult;

namespace StageTourCoop.Patches;

/// <summary>
/// Phase 3 step 4 (0.3.2): fixes from the first real co-op gig. Helpers are called from CoopPatches;
/// the hook classes here are listed in <see cref="CoopPatches.All"/>.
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

    // ------------------------------------------------------------ 1. fail rule: keep a failed player's meter at zero

    /// <summary>Health bars of players who are out this song. The ticker holds them at zero.</summary>
    private static readonly List<HealthBar> OutBars = new();
    private static int _clampCount;

    /// <summary>
    /// Mark a player's meter as locked at zero for the rest of the song. Finds the player's
    /// <c>HealthBar</c> through the engine config (<c>IEngineControl.GetConfig()</c>, a field of type
    /// HealthBar/BaseMeter) and hands it to <see cref="ClampOutMeters"/>, which zeroes the meter's
    /// ticks every frame (from a <c>GameplayManager.Update</c> postfix). 0.3.2 only set <c>HealthOnNoteHit</c>/<c>HealthOnNoteHitSp</c> to 0, and the
    /// meter still refilled (the game's note-hit gain doesn't come from those fields alone).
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
            info["ticks_at_fail"] = bar._TickAmount_k__BackingField;
            info["bonus_units_at_fail"] = bar._bonusUnits;
            info["has_failed_at_fail"] = bar._HasFailed_k__BackingField;
            info["band_failed_flag_at_fail"] = bar._bandFailed;
            if (!OutBars.Any(b => b.Pointer == bar.Pointer)) OutBars.Add(bar);
            bool noGain = Plugin.CoopOutMeterNoGain.Value;
            if (noGain) SetNoGainFlags(bar);
            info["meter_lock"] = noGain
                ? "meter failed flags set; meter also held at zero every frame"
                : "meter held at zero every frame";
        }
        catch (Exception e) { info["meter_lock"] = $"failed: {e.GetType().Name}: {e.Message}"; }
        return info;
    }

    /// <summary>Called every frame by <see cref="Coop_MeterClamp"/>: zero the meters of players who are out.</summary>
    public static void ClampOutMeters()
    {
        if (OutBars.Count == 0) return;
        if (!CoopPatches.GigActive) { OutBars.Clear(); return; }
        for (int i = OutBars.Count - 1; i >= 0; i--)
        {
            try
            {
                var bar = OutBars[i];
                // Interop field wrappers: plain memory writes at the field offsets, no native calls.
                if (Plugin.CoopOutMeterNoGain.Value) SetNoGainFlags(bar);
                if (bar._TickAmount_k__BackingField != 0 || bar._bonusUnits != 0)
                {
                    bar._TickAmount_k__BackingField = 0;
                    bar._bonusUnits = 0;
                    _clampCount++;
                }
            }
            catch (Exception e)
            {
                OutBars.RemoveAt(i);
                Plugin.Logger.LogWarning($"[coop] meter clamp threw {e.GetType().Name}: {e.Message}; dropped that meter.");
            }
        }
    }

    /// <summary>
    /// 0.3.5 test: the per-frame reset kept an out player's meter at zero, but it flickered up
    /// between resets (462 resets in one song): the game still added health on every note hit and
    /// the HUD showed it before the reset. <c>HealthBar</c> has its own "failed" state:
    /// <c>&lt;HasFailed&gt;k__BackingField</c> and <c>_bandFailed</c> (the one
    /// <c>SetBandFailed</c> sets when a Quickplay band fails). Setting both for a player who is out
    /// should make the game's own gain check refuse new health. Whether <c>CanGainHealth</c> reads
    /// these flags can only be seen in game: if it does, <c>meter_clamp_frames</c> at song end
    /// drops to (near) zero. <c>[Coop] OutMeterNoGain = false</c> turns this off.
    /// </summary>
    private static void SetNoGainFlags(HealthBar bar)
    {
        if (!bar._HasFailed_k__BackingField) bar._HasFailed_k__BackingField = true;
        if (!bar._bandFailed) bar._bandFailed = true;
    }

    /// <summary>Forget the locked meters (new song or end of gig). Returns how many frames had to zero a meter.</summary>
    public static int ResetOutMeters()
    {
        OutBars.Clear();
        int n = _clampCount;
        _clampCount = 0;
        return n;
    }

    /// <summary>How many frames have zeroed a meter so far this song.</summary>
    public static int ClampCount => _clampCount;

    /// <summary>
    /// Per-frame meter clamp. 0.3.4 used a plugin-owned MonoBehaviour for this, registered with
    /// Il2CppInterop's class injector; the game then crashed at boot (0.3.4 test). The class
    /// injector scans native code, like the xref scanner that crashed in 0.3.1. A postfix on the
    /// gameplay scene's own <c>Update</c> does the same job without injecting a type.
    /// </summary>
    [HarmonyPatch(typeof(GameplayManager), nameof(GameplayManager.Update))]
    internal static class Coop_MeterClamp
    {
        private static void Postfix()
        {
            try { ClampOutMeters(); }
            catch { /* never break the game loop */ }
        }
    }

    // ------------------------------------------------------------ 2. Tour result validity

    /// <summary>
    /// The 0.3.1 gig ended with <c>InvalidOperationException: An invalid tour song result was created!</c>
    /// in <c>Tour.FinishSong</c>: the Tour checks <c>TourSongResult.IsValid()</c> and expects one
    /// player's stats. If the result is invalid and its <c>ResultStats</c> holds more than one
    /// <c>PlayerResultStats</c>, merge them into one entry (slot 0's, with the band's summed score;
    /// failed only if everyone failed). Logs the shape of ResultStats so a wrong guess shows up.
    /// </summary>
    public static void MakeResultSinglePlayer(TourSongResult result, int players)
    {
        var info = new Dictionary<string, object>();
        _merge = null;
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
            foreach (var p in wrappers.Where(p => p.PropertyType == typeof(Il2CppReferenceArray<PlayerResultStats>)))
            {
                if (p.GetValue(stats) is not Il2CppReferenceArray<PlayerResultStats> arr || arr.Length <= 1) continue;
                var entries = Enumerable.Range(0, arr.Length).Select(i => arr[i]).ToList();
                var first = entries.FirstOrDefault(x => x != null);
                if (first == null) continue;
                var m = new Merge
                {
                    Stats = stats.Pointer, Property = p, Original = arr,
                    First = first, OriginalScore = first._Score_k__BackingField, OriginalFailed = first._Failed_k__BackingField,
                };
                foreach (var x in entries.Where(x => x != null))
                {
                    m.TotalScore += x._Score_k__BackingField;
                    m.AllFailed &= x._Failed_k__BackingField;
                }
                // 0.3.6: divide the band score here, so the Tour adds the divided score itself.
                // 0.3.5 divided TotalScore after the Tour had added the full score; the results
                // screen then showed PREVIOUS = total - performance, which wrapped around below
                // zero (18,446,744,073,709,433,907 on the first gig).
                int divisor = Plugin.CoopScoreDivideByPlayers.Value && players > 1 ? players : 1;
                m.TourScore = m.TotalScore / (ulong)divisor;
                info["band_score"] = m.TotalScore;
                info["score_for_tour"] = m.TourScore;
                info["divided_by"] = divisor;
                m.Merged = new Il2CppReferenceArray<PlayerResultStats>(1);
                m.Merged[0] = first;
                m.ApplyMerged(stats);
                _merge = m;
                changed.Add($"{p.Name}: {arr.Length} -> 1");
                break;
            }
            info["changed"] = changed;
            info["valid_after"] = result.IsValid();
        }
        catch (Exception e) { info["error"] = $"{e.GetType().Name}: {e.Message}"; }
        finally { TourLog.Event("coop_result_check", info); }
    }

    /// <summary>The last merge, so the band's per-player stats can be put back for code that needs them (achievements).</summary>
    private static Merge _merge;

    private sealed class Merge
    {
        public IntPtr Stats;
        public PropertyInfo Property;
        public Il2CppReferenceArray<PlayerResultStats> Original, Merged;
        public PlayerResultStats First;
        public ulong OriginalScore, TotalScore, TourScore;
        public bool OriginalFailed, AllFailed = true;

        public void ApplyMerged(Il2CppObjectBase stats)
        {
            First._Score_k__BackingField = TourScore;
            First._Failed_k__BackingField = AllFailed;
            Property.SetValue(stats, Merged);
        }

        public void ApplyOriginal(Il2CppObjectBase stats)
        {
            First._Score_k__BackingField = OriginalScore;
            First._Failed_k__BackingField = OriginalFailed;
            Property.SetValue(stats, Original);
        }
    }

    public static void ForgetMerge() => _merge = null;

    /// <summary>True when the last merge already put the divided band score into the result.</summary>
    public static bool ScoreDividedInResult => _merge != null;

    /// <summary>
    /// 0.3.2 test: with the merged (one-player) result, <c>AchievementManager.ApplyResultStats</c>, which
    /// <c>Tour.FinishSong</c> calls after the result check and the rewards, threw
    /// <c>IndexOutOfRangeException</c>. That aborted the rest of <c>FinishSong</c>: the rewards were
    /// given, but the Tour never moved on to the next gig. While achievements run, the band's real
    /// per-player stats are put back; the merged result is restored afterwards. If achievements still
    /// throw in a co-op gig, the error is logged and swallowed, so <c>FinishSong</c> can finish.
    /// <c>[Coop] Achievements = false</c> skips achievements in co-op gigs instead.
    /// </summary>
    [HarmonyPatch(typeof(AchievementManager), nameof(AchievementManager.ApplyResultStats))]
    internal static class Coop_Achievements
    {
        private static bool Prefix(ResultStats stats, out bool __state)
        {
            __state = false;
            try
            {
                if (!CoopPatches.GigActive) return true;
                if (!Plugin.CoopAchievements.Value)
                {
                    TourLog.Event("coop_achievements", new() { ["ran"] = false, ["why"] = "[Coop] Achievements = false" });
                    return false;
                }
                if (stats != null && _merge != null && _merge.Stats == stats.Pointer)
                {
                    _merge.ApplyOriginal(stats);
                    __state = true;
                }
            }
            catch (Exception e) { Plugin.Logger.LogWarning($"[coop] achievements prefix threw {e.GetType().Name}: {e.Message}"); }
            return true;
        }

        private static Exception Finalizer(Exception __exception, ResultStats stats, bool __state)
        {
            try
            {
                if (__state && stats != null && _merge != null) _merge.ApplyMerged(stats);
                if (!CoopPatches.GigActive) return __exception;
                TourLog.Event("coop_achievements", new()
                {
                    ["ran"] = true,
                    ["band_stats_restored"] = __state,
                    ["error"] = __exception == null ? null : $"{__exception.GetType().Name}: {__exception.Message}",
                    ["error_swallowed"] = __exception != null,
                });
                return null; // co-op gig: never let achievements stop the Tour from finishing the song
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning($"[coop] achievements finalizer threw {e.GetType().Name}: {e.Message}");
                return null;
            }
        }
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
        /// <summary>
        /// 0.3.5 test: the panel's corner was at the top left, but the challenge cards showed
        /// middle-left. The panel is 775 units tall and the cards appear centred in it, which looks
        /// like a layout group with middle alignment. If the panel has a <c>LayoutGroup</c>, align
        /// its children to the top left. Also log the panel's components and children, so the
        /// next test shows the real layout if this guess is wrong. 0.3.7: it's a <c>FlexLayout</c>
        /// (see below), not a LayoutGroup.
        /// </summary>
        private static Dictionary<string, object> AlignContentTop(RectTransform rt)
        {
            var info = new Dictionary<string, object>();
            try
            {
                var comps = rt.GetComponents<Component>();
                info["components"] = Enumerable.Range(0, comps.Length).Select(i => StateDump.S(() => comps[i].GetIl2CppType().Name)).ToList();
                var children = new List<object>();
                for (int i = 0; i < rt.childCount && i < 12; i++)
                {
                    var c = rt.GetChild(i).TryCast<RectTransform>();
                    if (c == null) continue;
                    children.Add($"{c.name} active={c.gameObject.activeSelf} anchorMin={c.anchorMin} anchorMax={c.anchorMax} pivot={c.pivot} pos={c.anchoredPosition} size={c.rect.size}");
                }
                info["children"] = children;

                // 0.3.7: the 0.3.6 test showed the panel has no Unity LayoutGroup; it uses
                // FlexLayout (Gilzoide.FlexUi, a Yoga flexbox port). Its main axis spacing is
                // JustifyContent, the cross axis AlignItems/AlignContent. The public setters update
                // the layout node and schedule a relayout. Only the axis that runs top to bottom
                // is changed, so the cards keep their width.
                var flex = rt.GetComponent<FlexLayout>();
                if (flex != null)
                {
                    var dir = flex._flexDirection;
                    info["layout_group"] = "FlexLayout";
                    info["flex_before"] = $"direction={dir} justify={flex._justifyContent} alignItems={flex._alignItems} alignContent={flex._alignContent}";
                    if (dir == FlexDirection.Column)
                    {
                        if (flex._justifyContent != FlexJustify.FlexStart) flex.JustifyContent = FlexJustify.FlexStart;
                    }
                    else if (dir == FlexDirection.ColumnReverse)
                    {
                        if (flex._justifyContent != FlexJustify.FlexEnd) flex.JustifyContent = FlexJustify.FlexEnd;
                    }
                    else // Row / RowReverse: top to bottom is the cross axis
                    {
                        if (flex._alignItems == FlexAlign.Center || flex._alignItems == FlexAlign.FlexEnd) flex.AlignItems = FlexAlign.FlexStart;
                        if (flex._alignContent != FlexAlign.FlexStart) flex.AlignContent = FlexAlign.FlexStart;
                    }
                    info["flex_after"] = $"direction={flex._flexDirection} justify={flex._justifyContent} alignItems={flex._alignItems} alignContent={flex._alignContent}";
                    return info;
                }

                var group = rt.GetComponent<LayoutGroup>();
                if (group == null) { info["layout_group"] = "none"; return info; }
                info["layout_group"] = group.GetIl2CppType().Name;
                info["alignment_before"] = group.childAlignment.ToString();
                group.childAlignment = TextAnchor.UpperLeft;
                info["alignment_after"] = group.childAlignment.ToString();
                LayoutRebuilder.MarkLayoutForRebuild(rt);
            }
            catch (Exception e) { info["error"] = $"{e.GetType().Name}: {e.Message}"; }
            return info;
        }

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
                // 0.3.2: the panel is stretched to its parent's height (anchors (1,0)-(1,1), height
                // = parent - 305). Re-anchoring it to a corner without fixing the size gave it a
                // negative height, and the challenges were unreadable. Keep its on-screen size.
                var size = rt.rect.size;
                var before = $"parent={rt.parent?.name} anchorMin={rt.anchorMin} anchorMax={rt.anchorMax} pivot={rt.pivot} pos={rt.anchoredPosition} size={size} scale={rt.lossyScale}";
                rt.SetParent(canvas.transform, true); // keep the world scale
                rt.anchorMin = new Vector2(0f, 1f);
                rt.anchorMax = new Vector2(0f, 1f);
                rt.pivot = new Vector2(0f, 1f);
                float scale = Mathf.Clamp(Plugin.CoopChallengesScale.Value, 0.25f, 4f);
                rt.localScale = rt.localScale * scale;
                rt.sizeDelta = size;
                rt.anchoredPosition = new Vector2(Plugin.CoopChallengesOffsetX.Value, -Plugin.CoopChallengesOffsetY.Value);
                TourLog.Event("coop_challenges_moved", new()
                {
                    ["moved"] = true,
                    ["before"] = before,
                    ["after"] = $"parent={rt.parent?.name} pos={rt.anchoredPosition} size={rt.rect.size} scale={rt.lossyScale}",
                    ["layout"] = AlignContentTop(rt),
                });
            }
            catch (Exception e) { Plugin.Logger.LogWarning($"[coop] moving the challenges panel threw {e.GetType().Name}: {e.Message}"); }
        }
    }
}
