using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using BepInEx;

namespace StageTourCoop.Logging;

/// <summary>
/// Writes logger events to the BepInEx log and, optionally, as JSON lines to
/// BepInEx/StageTourCoop/logs/tour-&lt;timestamp&gt;.jsonl (one file per game session).
/// Never throws: logging must not break the game.
/// </summary>
internal static class TourLog
{
    private static StreamWriter _file;
    private static bool _toConsole;
    private static long _seq;
    private static readonly object Lock = new();

    private static readonly JsonSerializerOptions Json = new()
    {
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        WriteIndented = false,
    };

    public static string FilePath { get; private set; }

    public static void Open(bool writeFile, bool toConsole)
    {
        _toConsole = toConsole;
        if (!writeFile) return;
        try
        {
            var dir = Path.Combine(Paths.BepInExRootPath, "StageTourCoop", "logs");
            Directory.CreateDirectory(dir);
            FilePath = Path.Combine(dir, $"tour-{DateTime.Now:yyyyMMdd-HHmmss}.jsonl");
            _file = new StreamWriter(FilePath, append: false) { AutoFlush = true };
            Plugin.Logger.LogInfo($"Tour logger writing to {FilePath}");
        }
        catch (Exception e)
        {
            Plugin.Logger.LogError($"Could not open the JSON log file: {e.Message}");
            _file = null;
        }
    }

    public static bool TraceEnabled { get; set; } = true;

    /// <summary>
    /// Crash breadcrumb: one short line in the JSON file (flushed immediately) when a hook is entered,
    /// before any game state is read. Not sent to the BepInEx log, to keep it readable.
    /// </summary>
    public static void Trace(string hook)
    {
        if (!TraceEnabled) return;
        try
        {
            string line = $"{{\"time\":\"{DateTime.Now:HH:mm:ss.fff}\",\"trace\":\"{hook}\"}}";
            lock (Lock) _file?.WriteLine(line);
        }
        catch { /* never break the game */ }
    }

    public static void Event(string name, Dictionary<string, object> data)
    {
        try
        {
            var entry = new Dictionary<string, object>
            {
                ["seq"] = System.Threading.Interlocked.Increment(ref _seq),
                ["time"] = DateTime.Now.ToString("HH:mm:ss.fff"),
                ["event"] = name,
                ["data"] = data,
            };
            string line = JsonSerializer.Serialize(entry, Json);
            Plugin.Logger.LogInfo(_toConsole ? $"[tour] {line}" : $"[tour] #{entry["seq"]} {name}");
            lock (Lock) _file?.WriteLine(line);
        }
        catch (Exception e)
        {
            Plugin.Logger.LogWarning($"[tour] failed to log {name}: {e.GetType().Name}: {e.Message}");
        }
    }
}
