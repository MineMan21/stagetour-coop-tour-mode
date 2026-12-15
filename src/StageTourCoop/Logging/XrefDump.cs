using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RebirthClient.Campaign;
using RebirthClient.Gameplay;
using PlayerContainer = RebirthClient.Common.Players.PlayerContainer;

namespace StageTourCoop.Logging;

/// <summary>
/// Read-only research aid (Phase 3, 0.3.1). Uses Il2CppInterop's own xref scanner to list what a
/// game method calls ("calls") or which methods call it ("called_by"), in code order. It reads native
/// code and resolves call targets to interop methods; it patches nothing and reads no game state.
///
/// Reached through reflection so a missing or renamed scanner API only skips the dump.
/// Global (data) references are listed by address only: reading them could touch uninitialised
/// metadata.
/// </summary>
internal static class XrefDump
{
    private const int MaxEntries = 600;

    public static void Run()
    {
        try
        {
            var scanner = AppDomain.CurrentDomain.GetAssemblies()
                .Select(a => a.GetType("Il2CppInterop.Common.XrefScans.XrefScanner", false))
                .FirstOrDefault(t => t != null);
            if (scanner == null)
            {
                TourLog.Event("xref_dump", new() { ["error"] = "XrefScanner type not found" });
                return;
            }
            var xrefScan = scanner.GetMethod("XrefScan", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null, new[] { typeof(MethodBase) }, null);
            var usedBy = scanner.GetMethod("UsedBy", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null, new[] { typeof(MethodBase) }, null);
            long gameAssembly = GameAssemblyBase();

            var targets = new (string label, MethodBase method, MethodInfo how)[]
            {
                ("GameplayManager.Awake calls", AccessTools.Method(typeof(GameplayManager), nameof(GameplayManager.Awake)), xrefScan),
                ("CampaignMenuManager.OnEnable calls", AccessTools.Method(typeof(CampaignMenuManager), nameof(CampaignMenuManager.OnEnable)), xrefScan),
                ("CampaignMenuManager.RemoveNewPlayer calls", AccessTools.Method(typeof(CampaignMenuManager), nameof(CampaignMenuManager.RemoveNewPlayer)), xrefScan),
                ("PlayerContainer.RemoveLocalPlayer called_by", AccessTools.Method(typeof(PlayerContainer), nameof(PlayerContainer.RemoveLocalPlayer)), usedBy),
                ("GameplayManager.SpawnPlayers called_by", AccessTools.Method(typeof(GameplayManager), nameof(GameplayManager.SpawnPlayers)), usedBy),
                ("GameplayManager.OnPlayerAdded called_by", AccessTools.Method(typeof(GameplayManager), nameof(GameplayManager.OnPlayerAdded)), usedBy),
            };

            foreach (var (label, method, how) in targets)
            {
                var data = new Dictionary<string, object> { ["what"] = label };
                try
                {
                    if (method == null || how == null) { data["error"] = "method or scanner API not found"; }
                    else data["entries"] = Scan(how, method, gameAssembly);
                }
                catch (Exception e) { data["error"] = $"{e.GetType().Name}: {e.InnerException?.Message ?? e.Message}"; }
                TourLog.Event("xref_dump", data);
            }
        }
        catch (Exception e)
        {
            Plugin.Logger.LogWarning($"Xref dump failed: {e.GetType().Name}: {e.Message}");
        }
    }

    private static List<string> Scan(MethodInfo how, MethodBase method, long gameAssembly)
    {
        var list = new List<string>();
        if (how.Invoke(null, new object[] { method }) is not IEnumerable results) return list;
        foreach (var x in results)
        {
            if (list.Count >= MaxEntries) { list.Add("... truncated"); break; }
            var t = x.GetType();
            string kind = t.GetField("Type")?.GetValue(x)?.ToString() ?? "?";
            long pointer = ToLong(t.GetField("Pointer")?.GetValue(x));
            long foundAt = ToLong(t.GetField("FoundAt")?.GetValue(x));
            string at = gameAssembly != 0 && foundAt != 0 ? $"+0x{foundAt - gameAssembly:x}" : $"0x{foundAt:x}";
            string target = null;
            if (kind != "Global")
            {
                try
                {
                    var resolved = t.GetMethod("TryResolve", Type.EmptyTypes)?.Invoke(x, null) as MethodBase;
                    if (resolved != null) target = $"{resolved.DeclaringType?.FullName}.{resolved.Name}";
                }
                catch { /* unresolved */ }
            }
            target ??= gameAssembly != 0 && pointer != 0 ? $"rva 0x{pointer - gameAssembly:x}" : $"0x{pointer:x}";
            list.Add($"{at} {kind} {target}");
        }
        return list;
    }

    private static long ToLong(object v) => v switch
    {
        IntPtr p => p.ToInt64(),
        long l => l,
        _ => 0,
    };

    private static long GameAssemblyBase()
    {
        try
        {
            foreach (ProcessModule m in Process.GetCurrentProcess().Modules)
                if (m.ModuleName != null && m.ModuleName.StartsWith("GameAssembly", StringComparison.OrdinalIgnoreCase))
                    return m.BaseAddress.ToInt64();
        }
        catch { /* best effort */ }
        return 0;
    }
}
