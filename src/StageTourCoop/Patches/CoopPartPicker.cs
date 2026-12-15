using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RebirthClient.Campaign.TourTimeline.SongSelection;
using RebirthClient.Common;
using RebirthCommon.Info;
using RebirthCommon.Song;
using StageTourCoop.Logging;
using GamePlayer = RebirthClient.Common.Players.Player;
using PlayerContainer = RebirthClient.Common.Players.PlayerContainer;

namespace StageTourCoop.Patches;

/// <summary>
/// Phase 4 step 1 (0.4.0): per-player part picker in the Tour's song picker (the human's design,
/// Phase 2 review): after the song is picked, the part list asks for "Player 1's part", then
/// "Player 2's part", and so on. Anyone can press the buttons (the human's choice; the Tour menus
/// already take input from every joined player).
///
/// How it works (SongSelectionSubMenu, RebirthClient.Campaign.TourTimeline.SongSelection):
/// <list type="bullet">
/// <item><c>ShowInstrumentList(SongEntry)</c> opens the part list. With 2+ players joined and co-op
/// allowed, the postfix starts a pick round and sets the list title to "Player 1's part"
/// (<c>LocalizeText.SetTextDirectly</c> on <c>_titleLocalizeText</c>).</item>
/// <item><c>OnInstrumentClicked(Instrument)</c> is the confirm (BAND_MODEL §5:
/// <c>OnInstrumentSelected</c> is only the highlighted entry). For every player but the last, the
/// prefix stores the part, moves the title on to the next player and skips the original, so the
/// list stays open. On the last click, players 2-4's picks are written to their profiles (the
/// gig launch, C2, snapshots profile parts and C3 restores them at spawn), and the original runs
/// with player 1's pick, which becomes the Tour's part.</item>
/// <item><c>ShowSongsList()</c> (back to the song list) and <c>OnDisable()</c> cancel a round.</item>
/// </list>
/// Off with <c>[Coop] PartPicker = false</c>: then players 2-4 play their profile's part (Phase 3).
/// </summary>
internal static class CoopPartPicker
{
    private static bool _active;
    private static readonly List<int> Slots = new();
    private static readonly Dictionary<int, Instrument> Picks = new();
    private static int _turn;
    private static string _titleKey;
    private static object _song;
    /// <summary>Set while the original is re-called with player 1's part.</summary>
    private static bool _passThrough;

    private static void Cancel(SongSelectionSubMenu menu, string why)
    {
        if (!_active) return;
        _active = false;
        RestoreTitle(menu);
        TourLog.Event("coop_part_picker_cancelled", new() { ["why"] = why, ["picked"] = PicksInfo() });
        Picks.Clear();
        Slots.Clear();
    }

    private static object PicksInfo()
    {
        var d = new Dictionary<string, object>();
        foreach (var kv in Picks) d[(kv.Key + 1).ToString()] = kv.Value.ToString();
        return d;
    }

    private static string PlayerName(int slot)
    {
        try
        {
            if (GlobalVariables.Players.TryGetPlayer(slot, out GamePlayer p)) return p?.Profile?.Name;
        }
        catch { /* name is cosmetic */ }
        return null;
    }

    private static void ShowTurn(SongSelectionSubMenu menu)
    {
        int slot = Slots[_turn];
        string text = $"Player {slot + 1}'s part";
        var name = PlayerName(slot);
        if (!string.IsNullOrEmpty(name)) text += $" ({name})";
        try { menu._titleLocalizeText?.SetTextDirectly(text); }
        catch (Exception e) { Plugin.Logger.LogWarning($"[coop] part picker title threw {e.GetType().Name}: {e.Message}"); }
    }

    private static void RestoreTitle(SongSelectionSubMenu menu)
    {
        try
        {
            if (menu != null && !string.IsNullOrEmpty(_titleKey)) menu._titleLocalizeText?.SetLocalizationKey(_titleKey);
        }
        catch (Exception e) { Plugin.Logger.LogWarning($"[coop] part picker title restore threw {e.GetType().Name}: {e.Message}"); }
    }

    [HarmonyPatch(typeof(SongSelectionSubMenu), nameof(SongSelectionSubMenu.ShowInstrumentList))]
    internal static class Coop_PartPickerOpen
    {
        private static void Postfix(SongSelectionSubMenu __instance, SongEntry song)
        {
            try
            {
                _active = false;
                Picks.Clear();
                Slots.Clear();
                if (!Plugin.CoopPartPicker.Value) return;
                var c = GlobalVariables.Players;
                if (c == null || c.ActivePlayerCount <= 1) return;
                if (!CoopPatches.CoopAllowed(out var reason))
                {
                    TourLog.Event("coop_part_picker_open", new() { ["started"] = false, ["reason"] = reason });
                    return;
                }
                for (int i = 0; i < PlayerContainer.PLAYER_SLOTS; i++)
                {
                    if (c.TryGetPlayer(i, out GamePlayer p) && p != null) Slots.Add(i);
                }
                if (Slots.Count <= 1 || Slots[0] != 0)
                {
                    TourLog.Event("coop_part_picker_open", new() { ["started"] = false, ["slots"] = Slots.ToList(), ["reason"] = "need player 1 and at least one more" });
                    Slots.Clear();
                    return;
                }
                _titleKey = StateDump.S(() => __instance._titleLocalizeText?._localizationKey) as string;
                _song = StateDump.Song(song);
                _turn = 0;
                _active = true;
                ShowTurn(__instance);
                TourLog.Event("coop_part_picker_open", new()
                {
                    ["started"] = true,
                    ["song"] = _song,
                    ["slots"] = Slots.Select(s => s + 1).ToList(),
                    ["title_key"] = _titleKey,
                });
            }
            catch (Exception e)
            {
                _active = false;
                Plugin.Logger.LogWarning($"[coop] part picker open threw {e.GetType().Name}: {e.Message}. The Tour's own part list is used.");
            }
        }
    }

    [HarmonyPatch(typeof(SongSelectionSubMenu), nameof(SongSelectionSubMenu.OnInstrumentClicked))]
    internal static class Coop_PartPickerClick
    {
        private static bool Prefix(SongSelectionSubMenu __instance, Instrument instrument)
        {
            if (_passThrough || !_active) return true;
            try
            {
                int slot = Slots[_turn];
                Picks[slot] = instrument;
                if (_turn < Slots.Count - 1)
                {
                    _turn++;
                    ShowTurn(__instance);
                    TourLog.Event("coop_part_picked", new() { ["player"] = slot + 1, ["part"] = instrument.ToString(), ["next_player"] = Slots[_turn] + 1 });
                    return false; // keep the list open for the next player
                }

                // Last player: write players 2-4's parts to their profiles, then confirm player 1's part.
                _active = false;
                var applied = new Dictionary<string, object>();
                var c = GlobalVariables.Players;
                foreach (var s in Slots.Where(s => s != 0))
                {
                    try
                    {
                        if (c.TryGetPlayer(s, out GamePlayer p) && p?.Profile != null)
                        {
                            p.Profile.Instrument = Picks[s];
                            applied[(s + 1).ToString()] = p.Profile.Instrument.ToString();
                        }
                        else applied[(s + 1).ToString()] = "player gone";
                    }
                    catch (Exception e) { applied[(s + 1).ToString()] = $"error: {e.GetType().Name}: {e.Message}"; }
                }
                var first = Picks[0];
                TourLog.Event("coop_parts_picked", new()
                {
                    ["song"] = _song,
                    ["picks"] = PicksInfo(),
                    ["profiles_set"] = applied,
                    ["tour_part"] = first.ToString(),
                });
                RestoreTitle(__instance);
                Picks.Clear();
                Slots.Clear();
                if (first == instrument) return true;

                // The button just pressed was the last player's; the Tour's part is player 1's.
                _passThrough = true;
                try { __instance.OnInstrumentClicked(first); }
                finally { _passThrough = false; }
                return false;
            }
            catch (Exception e)
            {
                _active = false;
                Plugin.Logger.LogWarning($"[coop] part picker click threw {e.GetType().Name}: {e.Message}. The Tour's own pick is used.");
                return true;
            }
        }
    }

    [HarmonyPatch(typeof(SongSelectionSubMenu), nameof(SongSelectionSubMenu.ShowSongsList))]
    internal static class Coop_PartPickerBack
    {
        private static void Prefix(SongSelectionSubMenu __instance)
        {
            try { Cancel(__instance, "back to the song list"); }
            catch { /* cosmetic */ }
        }
    }

    [HarmonyPatch(typeof(SongSelectionSubMenu), nameof(SongSelectionSubMenu.OnDisable))]
    internal static class Coop_PartPickerClose
    {
        private static void Prefix(SongSelectionSubMenu __instance)
        {
            try { Cancel(__instance, "song picker closed"); }
            catch { /* cosmetic */ }
        }
    }
}
