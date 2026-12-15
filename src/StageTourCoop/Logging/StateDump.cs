using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RebirthCommon.Engine.Interfaces;
using RebirthCommon.Info;
using RebirthClient.Common;
using RebirthClient.Gameplay;
using RebirthClient.Gameplay.Controllers;
using RebirthCommon.Engine;
using RebirthCommon.Engine.Stats;
using RebirthCommon.Song;
using CampaignTour = RebirthClient.Common.Campaign.Tour;
using TourSongResult = RebirthClient.Common.Campaign.TourSongResult;
using GamePlayer = RebirthClient.Common.Players.Player;
using GameLocalPlayer = RebirthClient.Common.Players.LocalPlayer;
using PlayerContainer = RebirthClient.Common.Players.PlayerContainer;
using Il2CppList = Il2CppSystem.Collections.Generic;

namespace StageTourCoop.Logging;

/// <summary>
/// Read-only snapshots of game state as plain dictionaries for JSON.
/// Every read goes through <see cref="S"/> so one bad field (null, changed type,
/// stripped getter) shows up as an "&lt;err ...&gt;" string instead of an exception.
/// </summary>
internal static class StateDump
{
    /// <summary>Safe read. Enums are written by name, everything else as-is.</summary>
    public static object S(Func<object> read)
    {
        try
        {
            var v = read();
            return v is Enum e ? e.ToString() : v;
        }
        catch (Exception ex)
        {
            return $"<err {ex.GetType().Name}: {ex.Message}>";
        }
    }

    private static List<object> Each<T>(Il2CppList.List<T> list, Func<T, object> map)
    {
        var result = new List<object>();
        if (list == null) return result;
        for (int i = 0; i < list.Count; i++)
        {
            int index = i;
            result.Add(S(() => map(list[index])));
        }
        return result;
    }

    private static string TypeName(Il2CppSystem.Object o) => o == null ? null : o.GetIl2CppType().Name;

    private static object ActorInfo(Actor a) => a == null ? null : new Dictionary<string, object>
    {
        ["id"] = S(() => a.Id),
        ["type"] = S(() => TypeName(a)),
        ["active"] = S(() => a.IsActive),
    };

    // ---------------------------------------------------------------- Tour

    public static Dictionary<string, object> Tour(CampaignTour t)
    {
        if (t == null) return new() { ["tour"] = null };
        return new()
        {
            ["game_state"] = S(() => t.GameState),
            ["campaign_type"] = S(() => t.CampaignType),
            ["difficulty"] = S(() => t.Difficulty),
            ["tour_level"] = S(() => t.TourLevel),
            ["seed"] = S(() => t._startingSeed),
            ["current_instrument"] = S(() => t._currentInstrument),
            ["current_song"] = S(() => t.CurrentSong?.Id),
            ["boss_mod"] = S(() => ActorInfo(t.CurrentBossMod)),
            ["inspirations"] = S(() => Each(t.Inspirations, a => ActorInfo(a))),
            ["consumables"] = S(() => Each(t.Consumables, a => ActorInfo(a))),
            ["crowd_desires"] = S(() => Each(t.CrowdDesires, a => ActorInfo(a))),
            ["offered_songs"] = S(() => Each(t.OfferedSongsId, id => id)),
            ["song_results_count"] = S(() => t.SongResults?.Count),
            ["difficulty_score_multiplier"] = S(() => t.DifficultyScoreMultiplier),
            ["size_score_multiplier"] = S(() => t.SizeScoreMultiplier),
            ["stats"] = S(() => TourStatsInfo(t.Stats)),
            // The Tour's own single selection (ITour.GetInstrumentSelection). Compared with each
            // controller's selection to see whether gameplay uses the Tour's or the player's settings.
            ["instrument_selection"] = S(() => Selection(t.GetInstrumentSelection())),
        };
    }

    private static object TourStatsInfo(TourStats s) => s == null ? null : new Dictionary<string, object>
    {
        ["venue"] = S(() => s.Venue),
        ["round"] = S(() => s.Round),
        ["song_index"] = S(() => s.SongIndex),
        ["tour_size"] = S(() => s.TourSize),
        ["total_score"] = S(() => s.TotalScore),
        ["current_base_score"] = S(() => s.CurrentBaseScore),
        ["currency"] = S(() => s.Currency),
        ["currency_earned"] = S(() => s.CurrencyEarned),
        ["song_choice_count"] = S(() => s.SongChoiceCount),
        ["crowd_desire_count"] = S(() => s.CrowdDesireCount),
        ["goal_percentage_modifier"] = S(() => s.GoalPercentageModifier),
        ["highest_streak"] = S(() => s.HighestStreak),
    };

    public static Dictionary<string, object> SongResult(TourSongResult r)
    {
        if (r == null) return new() { ["result"] = null };
        return new()
        {
            ["song_id"] = S(() => r.SongId),
            ["valid"] = S(() => r.IsValid()),
            ["currency_rewarded"] = S(() => r.CurrencyRewarded),
            ["stars_multiplier"] = S(() => r.StarsMultiplier),
            ["player_stats"] = S(() => PlayerResult(r.PlayerStats)),
        };
    }

    private static object PlayerResult(PlayerResultStats p) => p == null ? null : new Dictionary<string, object>
    {
        ["name"] = S(() => p.Name),
        ["slot"] = S(() => p.PlayerSlotIndex.ToString()),
        ["instrument"] = S(() => p.Instrument),
        ["difficulty"] = S(() => p.Difficulty),
        ["modifiers"] = S(() => p.Modifiers),
        ["score"] = S(() => p.Score),
        ["stars"] = S(() => p.Stars),
        ["accuracy"] = S(() => p.Accuracy),
        ["max_streak"] = S(() => p.MaxStreak),
        ["failed"] = S(() => p.Failed),
    };

    // ---------------------------------------------------------------- Players

    public static object Song(SongEntry e) => e == null ? null : S(() => e.Id);

    public static Dictionary<string, object> Players()
    {
        var c = GlobalVariables.Players;
        if (c == null) return new() { ["players"] = null };
        int slots = 0;
        var list = new List<object>();
        var info = new Dictionary<string, object>
        {
            ["player_slots"] = S(() => slots = PlayerContainer.PLAYER_SLOTS),
            ["active_player_count"] = S(() => c.ActivePlayerCount),
            ["slots"] = list,
        };
        for (int i = 0; i < Math.Min(slots, 16); i++)
        {
            int index = i;
            list.Add(S(() => c.TryGetPlayer(index, out GamePlayer p) ? Player(p, index) : null));
        }
        return info;
    }

    /// <summary>Pass index -1 when the caller doesn't know the slot; it is looked up.</summary>
    public static Dictionary<string, object> Player(GamePlayer p, int index)
    {
        if (p == null) return null;
        if (index < 0)
        {
            try { index = GlobalVariables.Players?.TryGetPlayerIndex(p) ?? -1; }
            catch { index = -1; }
        }
        return new()
        {
            ["index"] = index,
            ["kind"] = S(() => TypeName(p)),
            ["is_local"] = S(() => p.TryCast<GameLocalPlayer>() != null),
            ["name"] = S(() => p.Profile?.Name),
            // Native address of the Profile object: shows whether a player's profile object is
            // swapped (SwapPlayerProfile) or edited in place.
            ["profile_ptr"] = S(() => Ptr(p.Profile)),
            ["instrument"] = S(() => p.Profile?.Instrument),
            ["difficulty"] = S(() => p.Profile?.Difficulty),
            ["modifiers"] = S(() => p.Profile?.Modifiers),
            ["is_guest"] = S(() => p.Profile?.IsGuest),
            ["is_bot"] = S(() => p.Profile?.IsBot),
            ["ready"] = S(() => p.Ready),
            ["device"] = S(() => GlobalVariables.Input?.GetPlayerMainDevice(index)?.displayName),
            ["device_layout"] = S(() => GlobalVariables.Input?.GetPlayerMainDevice(index)?.layout),
        };
    }

    public static string Ptr(Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase o) =>
        o == null ? null : "0x" + o.Pointer.ToString("x");

    /// <summary>Slot index of the player whose profile is <paramref name="profile"/>, or null.</summary>
    public static object SlotOfProfile(RebirthClient.Common.Players.Profile profile)
    {
        var c = GlobalVariables.Players;
        if (c == null || profile == null) return null;
        for (int i = 0; i < PlayerContainer.PLAYER_SLOTS; i++)
        {
            if (c.TryGetPlayer(i, out GamePlayer p) && p?.Profile != null && p.Profile.Pointer == profile.Pointer)
                return i;
        }
        return null;
    }

    public static object Selection(InstrumentSelection sel) => new Dictionary<string, object>
    {
        ["instrument"] = S(() => sel.Instrument),
        ["difficulty"] = S(() => sel.Difficulty),
        ["modifiers"] = S(() => sel.Modifiers),
    };

    public static object Device(UnityEngine.InputSystem.InputDevice d) => d == null ? null : new Dictionary<string, object>
    {
        ["name"] = S(() => d.displayName),
        ["layout"] = S(() => d.layout),
        ["device_id"] = S(() => d.deviceId),
    };

    // ---------------------------------------------------------------- Generic

    /// <summary>
    /// Reads every public instance property declared on the object's interop wrapper type
    /// (primitives, enums and strings by value; known result types mapped; anything else by type name).
    /// Used for types the decompiler couldn't read (ResultStats), so no member names are guessed.
    /// </summary>
    public static Dictionary<string, object> Reflect(object o)
    {
        if (o == null) return null;
        var result = new Dictionary<string, object> { ["$type"] = o.GetType().FullName };
        var props = o.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
        foreach (var prop in props.OrderBy(x => x.Name))
        {
            if (prop.GetIndexParameters().Length > 0 || !prop.CanRead) continue;
            if (prop.Name.Contains("k__BackingField")) continue;
            var pi = prop;
            result[pi.Name] = S(() => ReflectValue(pi.GetValue(o)));
        }
        return result;
    }

    private static object ReflectValue(object v)
    {
        switch (v)
        {
            case null: return null;
            case string or bool or int or uint or long or ulong or short or ushort or byte or sbyte or float or double:
                return v;
            case Enum e: return e.ToString();
            case PlayerResultStats prs: return PlayerResult(prs);
            case Il2CppList.List<PlayerResultStats> list: return Each(list, x => PlayerResult(x));
            case Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<PlayerResultStats> arr:
                return Enumerable.Range(0, arr.Length).Select(i => S(() => PlayerResult(arr[i]))).ToList();
            default: return $"<{v.GetType().Name}>";
        }
    }

    /// <summary>
    /// Best-effort IL2CPP stack trace of the current call (the game's own frames, not ours).
    /// Looked up by reflection so the build doesn't depend on the type being present.
    /// </summary>
    public static string Il2CppStack()
    {
        try
        {
            var t = AppDomain.CurrentDomain.GetAssemblies()
                .Select(a => a.GetType("Il2CppSystem.Diagnostics.StackTrace", false))
                .FirstOrDefault(x => x != null);
            if (t == null) return "<no Il2CppSystem.Diagnostics.StackTrace>";
            var st = Activator.CreateInstance(t);
            return st?.ToString();
        }
        catch (Exception e)
        {
            return $"<err {e.GetType().Name}: {e.Message}>";
        }
    }

    // ---------------------------------------------------------------- Gameplay

    public static Dictionary<string, object> Gameplay(GameplayManager gm)
    {
        if (gm == null) return new() { ["gameplay"] = null };
        var controllers = new List<object>();
        var info = new Dictionary<string, object>
        {
            ["gameplay_type"] = S(() => gm.GameplayType),
            ["gameplay_mode"] = S(() => gm.GameplayMode),
            ["is_campaign"] = S(() => gm.IsCampaignMode),
            ["is_practice"] = S(() => gm.IsPracticeMode),
            ["song"] = S(() => Song(gm.SongEntry)),
            ["venue"] = S(() => gm._gameplayParameters.Venue),
            ["parameters"] = S(() => Parameters(gm)),
            ["speed_percent"] = S(() => gm.SongSpeedPercentage),
            ["global_modifiers"] = S(() => gm.GlobalModifiers),
            ["controller_count"] = S(() => gm._controllers?.Count),
            ["highway_count"] = S(() => gm._highways?.Count),
            ["player_index_dictionary_count"] = S(() => gm._playerIndexDictionary?.Count),
            ["band_engine_count"] = S(() => gm._band?._engines?.Count),
            ["performance_server_active"] = S(() => gm._performanceServerJson != null),
            ["player_fail_count"] = S(() => gm._playerFailCount),
            ["is_tour_failing_out"] = S(() => gm._isTourFailingOut),
            ["band"] = S(() => BandInfo(gm)),
            ["controllers"] = controllers,
        };
        var list = gm._controllers;
        if (list != null)
        {
            for (int i = 0; i < list.Count; i++)
            {
                int index = i;
                controllers.Add(S(() => Controller(gm, list[index])));
            }
        }
        return info;
    }

    /// <summary>The song config object every launch (Tour or Quickplay) goes through. It holds no player list.</summary>
    private static object Parameters(GameplayManager gm)
    {
        var p = gm._gameplayParameters;
        if (p == null) return null;
        return new Dictionary<string, object>
        {
            ["type"] = S(() => p.Type),
            ["mode"] = S(() => p.Mode),
            ["venue"] = S(() => p.Venue),
            ["song"] = S(() => Song(p.Song)),
            ["selection_song"] = S(() => Song(p.SongSelection?.Song)),
            ["selection_is_playlist"] = S(() => p.SongSelection?.IsPlaylist),
            ["selection_playlist_index"] = S(() => p.SongSelection?.PlaylistIndex),
            ["speed_percent"] = S(() => p.SpeedPercentage),
            ["global_modifiers"] = S(() => p.GlobalModifiers),
        };
    }

    private static object BandInfo(GameplayManager gm) => new Dictionary<string, object>
    {
        ["score"] = S(() => gm.BandScore),
        ["streak"] = S(() => gm.BandStreak),
        ["stars"] = S(() => gm.BandStars),
        ["health"] = S(() => gm.BandHealth),
        ["accuracy"] = S(() => gm.BandAccuracy),
        ["notes_hit"] = S(() => gm.BandNotesHit),
        ["total_notes"] = S(() => gm.BandTotalNotes),
        ["mode"] = S(() => gm._band?.Mode),
        ["players_failing"] = S(() => gm._band?._playersFailing),
        ["was_near_failure"] = S(() => gm._band?.WasNearFailure),
        // Band.SaveAllowance / DisableSaves: a possible switch for blocking stat saves in co-op (Phase 3).
        ["save_allowance"] = S(() => gm._band?.SaveAllowance),
        ["has_band_failed_previously"] = S(() => gm._hasBandFailedPreviously),
        ["party_failed"] = S(() => gm._partyFailed),
        ["local_band_fail_tracked"] = S(() => gm.IsLocalBandFailTracked),
    };

    public static object Controller(GameplayManager gm, PlayerController pc)
    {
        if (pc == null) return null;
        var p = pc.Player;
        return new Dictionary<string, object>
        {
            ["controller_type"] = S(() => TypeName(pc)),
            ["player_index"] = S(() => p == null ? (object)null : GlobalVariables.Players?.TryGetPlayerIndex(p)),
            ["player_name"] = S(() => p?.Profile?.Name),
            ["profile_instrument"] = S(() => p?.Profile?.Instrument),
            ["profile_difficulty"] = S(() => p?.Profile?.Difficulty),
            // What gameplay actually uses for this player. In Tour this may come from the
            // Tour (one instrument for everyone) instead of the player's profile.
            ["selection_instrument"] = S(() => gm.GetInstrumentSelection(p).Instrument),
            ["selection_difficulty"] = S(() => gm.GetInstrumentSelection(p).Difficulty),
            ["selection_modifiers"] = S(() => gm.GetInstrumentSelection(p).Modifiers),
            ["global_modifiers_for_player"] = S(() => gm.GetGlobalModifiers(p)),
            ["part"] = S(() => Selection(pc.Part)),
            ["is_stage_power_active"] = S(() => pc.IsStagePowerActive),
            ["engine"] = S(() => Engine(gm, pc.EngineControl)),
        };
    }

    /// <summary>Per-player engine numbers. Read-only calls; the star multiplier only in Tour.</summary>
    private static object Engine(GameplayManager gm, IEngineControl e)
    {
        if (e == null) return null;
        var info = new Dictionary<string, object>
        {
            ["type"] = S(() => TypeName(e.TryCast<Il2CppSystem.Object>())),
            ["base_score"] = S(() => e.BaseScore),
            ["note_index"] = S(() => e.NoteIndex),
            ["note_count"] = S(() => e.NoteCount),
            ["accuracy"] = S(() => e.GetAccuracy()),
            ["is_fc"] = S(() => e.IsFc()),
            ["judgement_score"] = S(() => e.GetJudgementScore().Score),
            ["judgement_max"] = S(() => e.GetJudgementScore().CompletedMaxScore),
        };
        if (S(() => gm.IsCampaignMode) is true)
            info["tour_star_multiplier"] = S(() => e.GetTourStarMultiplier());
        return info;
    }
}
