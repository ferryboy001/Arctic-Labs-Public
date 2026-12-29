using System;
using System.IO;
using UnityEngine;

namespace HearthstoneAccess
{
    // Where things live. Everything the mod writes is in <Hearthstone folder>/Accessibility (outside the app bundle,
    // writable, kept across game updates): its own files in Accessibility/HearthstoneAccess, and directly in
    // Accessibility what the app and the player look after too (the speech settings,
    // macos-speech.txt and friends, and the player's own wording).
    internal static class Paths
    {
        private static string s_root;

        // The folder holding Hearthstone.app (/Applications/Hearthstone), or Hearthstone.exe on Windows
        internal static string GameRoot
        {
            get
            {
                if (s_root != null)
                {
                    return s_root;
                }
                try
                {
                    var data = new DirectoryInfo(Application.dataPath);
                    if (Platform.OS.IsWindows)
                    {
                        // Windows: dataPath is <Hearthstone folder>\Hearthstone_Data
                        s_root = data.Parent?.FullName ?? Directory.GetCurrentDirectory();
                        return s_root;
                    }
                    var dir = data;
                    while (dir != null && !dir.Name.EndsWith(".app", StringComparison.OrdinalIgnoreCase))
                    {
                        dir = dir.Parent;
                    }
                    s_root = dir?.Parent?.FullName ?? Directory.GetCurrentDirectory();
                }
                catch (Exception)
                {
                    s_root = Directory.GetCurrentDirectory();
                }
                return s_root;
            }
        }

        internal static string Accessibility => Path.Combine(GameRoot, "Accessibility");

        internal static string ModFolder => Path.Combine(Accessibility, "HearthstoneAccess");

        private static readonly string SoloStoneData = FindSoloStoneData();

        private static string FindSoloStoneData()
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i + 1 < args.Length; i++)
                if (args[i] == "-hs-installer-root")
                    return Path.Combine(args[i + 1], "reports", "HearthstoneAccess");
            return null;
        }

        internal static bool IsSoloStone => SoloStoneData != null;

        internal static string DataFolder => SoloStoneData ?? ModFolder;

        internal static string Setting(string name) => Path.Combine(SoloStoneData ?? Accessibility, name);

        internal static string Log => Path.Combine(DataFolder, "HearthstoneAccess.log");
    }
}
