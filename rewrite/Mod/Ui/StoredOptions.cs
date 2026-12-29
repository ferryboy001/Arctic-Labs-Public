using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace HearthstoneAccess
{
    // The mod's own options that Hearthstone Access kept in the game's options (game speed, speech in the background,
    // battle logs...). The clean game doesn't know them, so they're in
    // Accessibility/HearthstoneAccess/classic-options.txt; the first time, what the official mod had stored in
    // options.txt is carried over.
    internal static class StoredOptions
    {
        private static Dictionary<string, string> s_values;

        // The name is an old one: players' options are in it
        private static string FilePath => Path.Combine(Paths.DataFolder, "classic-options.txt");

        private static readonly Dictionary<string, string> s_optionsTxtKeys = new Dictionary<string, string>
        {
            { "ACCESSIBILITY_GAME_SPEED", "accessibilityGameSpeed" },
            { "ACCESSIBILITY_BACKGROUND_SPEECH", "accessibilityBackgroundSpeech" },
            { "ACCESSIBILITY_SAVE_BATTLE_LOGS", "accessibilitySaveBattleLogs" },
            { "ACCESSIBILITY_AUTO_ATTACK_SPEED", "accessibilityAutoAttackSpeed" },
            { "ACCESSIBILITY_BATTLEGROUNDS_NARRATE_ATTACKS", "accessibilityBattlegroundsNarrateAttacks" },
        };

        private static Dictionary<string, string> ReadPairs(string path)
        {
            var pairs = new Dictionary<string, string>();
            foreach (var line in File.ReadAllLines(path))
            {
                int eq = line.IndexOf('=');
                if (eq > 0)
                {
                    pairs[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
                }
            }
            return pairs;
        }

        private static void Load()
        {
            if (s_values != null)
            {
                return;
            }
            s_values = new Dictionary<string, string>();
            try
            {
                if (File.Exists(FilePath))
                {
                    s_values = ReadPairs(FilePath);
                    return;
                }
                // Let the game resolve the current profile's options on both Windows and Mac.
                var optionsTxt = LocalOptions.OptionsPath;
                if (File.Exists(optionsTxt))
                {
                    var official = ReadPairs(optionsTxt);
                    foreach (var pair in s_optionsTxtKeys)
                    {
                        if (official.TryGetValue(pair.Value, out var value))
                        {
                            s_values[pair.Key] = value;
                        }
                    }
                    Save();
                    ModLog.Info($"stored options carried over from options.txt: {s_values.Count}");
                }
            }
            catch (Exception e)
            {
                ModLog.Error("stored options: " + e.Message);
            }
        }

        private static void Save()
        {
            try
            {
                Directory.CreateDirectory(Paths.DataFolder);
                var lines = new List<string>();
                foreach (var pair in s_values)
                {
                    lines.Add(pair.Key + "=" + pair.Value);
                }
                File.WriteAllText(FilePath, string.Join("\n", lines.ToArray()) + "\n");
            }
            catch (Exception e)
            {
                ModLog.Error("stored options: couldn't save: " + e.Message);
            }
        }

        internal static bool GetBool(string key, bool otherwise)
        {
            Load();
            return s_values.TryGetValue(key, out var text) && bool.TryParse(text, out var value) ? value : otherwise;
        }

        internal static int GetInt(string key, int otherwise)
        {
            Load();
            return s_values.TryGetValue(key, out var text) && int.TryParse(text, out var value) ? value : otherwise;
        }

        internal static float GetFloat(string key, float otherwise)
        {
            Load();
            return s_values.TryGetValue(key, out var text) && float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : otherwise;
        }

        internal static void Set(string key, object value)
        {
            Load();
            s_values[key] = Convert.ToString(value, CultureInfo.InvariantCulture);
            Save();
        }
    }
}
