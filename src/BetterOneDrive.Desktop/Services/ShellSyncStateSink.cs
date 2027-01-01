using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using BetterOneDrive.Core.Services;
using BetterOneDrive.Core.Sync;

namespace BetterOneDrive.Desktop.Services;

/// <summary>
/// Records the latest sync state per local file for the optional Explorer icon overlay extension.
/// The state is kept in a small local JSON file under the application data directory; synced
/// folders and their files are never modified just to show an overlay icon.
/// </summary>
public sealed class ShellSyncStateSink : ISyncStateSink
{
    private static readonly object Sync = new();
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    public static string StateFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "BetterOneDrive",
        "shell-overlay.json");

    public void Mark(string localPath, string state)
    {
        if (string.IsNullOrWhiteSpace(localPath) || string.IsNullOrWhiteSpace(state))
        {
            return;
        }

        try
        {
            var fullPath = Path.GetFullPath(localPath);
            lock (Sync)
            {
                var map = Load();
                map[fullPath] = state;
                var directory = Path.GetDirectoryName(StateFile);
                if (!string.IsNullOrWhiteSpace(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                var temp = StateFile + ".tmp";
                File.WriteAllText(temp, JsonSerializer.Serialize(map, JsonOptions));
                File.Move(temp, StateFile, true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException
                                       or ArgumentException or JsonException)
        {
            AppLog.Info("Could not write the shell sync state: " + ex.GetType().Name);
        }
    }

    private static Dictionary<string, string> Load()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!File.Exists(StateFile))
            {
                return map;
            }

            var json = File.ReadAllText(StateFile);
            var loaded = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
            if (loaded is null)
            {
                return map;
            }

            foreach (var pair in loaded)
            {
                map[pair.Key] = pair.Value;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // A damaged state file is replaced on the next write.
        }

        return map;
    }
}
