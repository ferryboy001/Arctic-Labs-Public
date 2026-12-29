using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using HearthstoneAccess.Core;

namespace HearthstoneAccess.Platform
{
    // Windows speech: the running screen reader (NVDA, JAWS and others) through Tolk, or the Windows voice when
    // none is running. Tolk.dll and its helpers (nvdaControllerClient64.dll, SAAPI64.dll) are installed with the mod in
    // Accessibility\HearthstoneAccess, outside the game's own folders, so a game update or a Battle.net repair never
    // removes them. MacSpeech hands every call here on Windows.
    //
    // Tolk only knows the default Windows voice. Once the player has changed the voice, its speed, its volume or its
    // pitch in the mod options (Speech), the Windows voice is spoken to directly instead (WindowsVoice). If the chosen
    // voice goes wrong, the default one talks with the same settings, and if that does too, Tolk's as before.
    internal static class WindowsSpeech
    {
        private const string Tolk = "Tolk.dll";
        private static readonly string[] s_helpers = { "nvdaControllerClient64.dll", "SAAPI64.dll" };

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetDllDirectoryW(string path);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibraryW(string path);

        [DllImport(Tolk)]
        private static extern void Tolk_Load();

        [DllImport(Tolk)]
        private static extern void Tolk_Unload();

        [DllImport(Tolk)]
        private static extern void Tolk_TrySAPI([MarshalAs(UnmanagedType.I1)] bool trySapi);

        [DllImport(Tolk)]
        private static extern void Tolk_PreferSAPI([MarshalAs(UnmanagedType.I1)] bool preferSapi);

        [DllImport(Tolk)]
        private static extern IntPtr Tolk_DetectScreenReader();

        [DllImport(Tolk, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.I1)]
        private static extern bool Tolk_Output(string text, [MarshalAs(UnmanagedType.I1)] bool interrupt);

        [DllImport(Tolk)]
        [return: MarshalAs(UnmanagedType.I1)]
        private static extern bool Tolk_Silence();

        // NVDA's own check, for the log (0: running)
        [DllImport("nvdaControllerClient64.dll")]
        private static extern int nvdaController_testIfRunning();

        private static bool s_loaded, s_failed, s_preferSapi;
        private static DateTime s_nextLookAgain = DateTime.MinValue;

        private static readonly VoiceSettings s_voice = new VoiceSettings("windows-voice", withSpeed: true);
        // For this session, or until the player changes a setting: the chosen voice can't be used, so the default one
        // talks; the settings can't be used at all, so Tolk does
        private static bool s_voiceFailed, s_settingsFailed;
        // A voice that can't be loaded is only found out when it should have spoken. Until it has, what it was given is
        // kept, to be said by another one. Just chosen in the mod options: what was in use before, too.
        private static bool s_voiceProven, s_justChosen;
        private static readonly List<string> s_unproven = new List<string>();
        private static DateTime s_unprovenSince, s_lastGiven;
        private static Voice s_chosen;
        private static string s_voiceBefore;

        private static string PreferSapiSetting => Paths.Setting("windows-use-windows-voice.txt");

        internal static void Load()
        {
            if (s_loaded || s_failed)
            {
                return;
            }
            try
            {
                // Tolk loads the screen readers' helper DLLs by name: let Windows look in the mod's folder first. And load
                // them here already: when Tolk's own first look doesn't find them, the first messages come from the
                // Windows voice instead of NVDA.
                SetDllDirectoryW(Paths.ModFolder);
                foreach (var helper in s_helpers)
                {
                    if (LoadLibraryW(Path.Combine(Paths.ModFolder, helper)) == IntPtr.Zero)
                    {
                        ModLog.Info($"WindowsSpeech: couldn't load {helper} (error {Marshal.GetLastWin32Error()})");
                    }
                }
                if (LoadLibraryW(Path.Combine(Paths.ModFolder, Tolk)) == IntPtr.Zero)
                {
                    throw new DllNotFoundException($"{Tolk} isn't in {Paths.ModFolder} (error {Marshal.GetLastWin32Error()})");
                }
                Tolk_Load();
                Tolk_TrySAPI(true);
                s_preferSapi = File.Exists(PreferSapiSetting);
                Tolk_PreferSAPI(s_preferSapi);
                s_voice.Load();
                s_loaded = true;
                ModLog.Info($"WindowsSpeech loaded ({Entry.Name} {Entry.Version}). Speaking with: {ScreenReaderName() ?? "nothing"}. {NvdaCheck()}. Hearthstone folder: {Paths.GameRoot}");
            }
            catch (Exception e)
            {
                s_failed = true;
                ModLog.Error("WindowsSpeech: couldn't load Tolk, so the mod can't speak: " + e);
            }
        }

        internal static void Unload()
        {
            if (!s_loaded)
            {
                return;
            }
            WindowsVoice.Stop();
            try
            {
                Tolk_Unload();
            }
            catch (Exception)
            {
                // Shutting down anyway
            }
            s_loaded = false;
        }

        private static string NvdaCheck()
        {
            try
            {
                int result = nvdaController_testIfRunning();
                return result == 0 ? "NVDA answers" : $"NVDA doesn't answer (error {result})";
            }
            catch (Exception e)
            {
                return "NVDA's helper couldn't be used: " + e.GetType().Name;
            }
        }

        // Tolk keeps the first voice it finds, and the Windows voice is always there: if the screen reader isn't
        // answering then (started after the game, or busy while it started), the mod would stay on the Windows voice.
        // While it's on the Windows voice and the player hasn't chosen it, Tolk looks again, at most every 5 seconds.
        // Only when nothing is being said, or a key has just stopped it: this ends whatever Tolk's Windows voice says.
        private static void LookForScreenReaderAgain()
        {
            if (s_preferSapi || DateTime.UtcNow < s_nextLookAgain || !IsUsingSystemVoice())
            {
                return;
            }
            s_nextLookAgain = DateTime.UtcNow.AddSeconds(5);
            try
            {
                Tolk_Unload();
                Tolk_Load();
                Tolk_TrySAPI(true);
                Tolk_PreferSAPI(false);
                var now = ScreenReaderName();
                if (!IsSystemVoice(now))
                {
                    ModLog.Info($"WindowsSpeech: now speaking with {now}");
                    SilenceVoice();
                }
            }
            catch (Exception e)
            {
                ModLog.Error("WindowsSpeech: looking for the screen reader again failed: " + e.Message);
            }
        }

        internal static bool Output(string text, bool interrupt)
        {
            Load();
            if (!s_loaded)
            {
                return false;
            }
            if (interrupt)
            {
                LookForScreenReaderAgain();
            }
            text = Phrases.ApplySwaps(text); // the player's word swaps (Change what the mod says)
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }
            if (s_voice.AnyChanged && IsUsingSystemVoice() && SpeakWithSettings(text, interrupt))
            {
                return true;
            }
            try
            {
                return Tolk_Output(text, interrupt);
            }
            catch (Exception e)
            {
                ModLog.Error("WindowsSpeech: speaking failed: " + e.Message);
                return false;
            }
        }

        // The Windows voice as the player set it. False when it can't: Tolk's says it then.
        private static bool SpeakWithSettings(string text, bool interrupt)
        {
            for (int attempt = 1; !s_settingsFailed; attempt++)
            {
                try
                {
                    WindowsVoice.Speak(text, interrupt, VoiceToUse, s_voice);
                    if (!s_voiceProven)
                    {
                        if (interrupt)
                        {
                            s_unproven.Clear();
                        }
                        s_lastGiven = DateTime.UtcNow;
                        if (s_unproven.Count == 0)
                        {
                            s_unprovenSince = s_lastGiven;
                        }
                        s_unproven.Add(text);
                    }
                    return true;
                }
                catch (Exception e)
                {
                    ModLog.Error($"WindowsSpeech: the Windows voice {VoiceToUse ?? "(default)"} failed (attempt {attempt}): {e.Message}");
                    if (attempt % 2 == 0)
                    {
                        VoiceFailed();
                    }
                    else
                    {
                        // Once more with a fresh one: it may have lost the sound device it was made for
                        WindowsVoice.Stop();
                    }
                }
            }
            return false;
        }

        private static string VoiceToUse => s_voiceFailed ? null : s_voice.VoiceId;

        // Every frame: whether a voice that hasn't been heard yet could say what it was given
        internal static void Update()
        {
            // Not in the first moment, when it may still say it's done with the message before
            if (s_unproven.Count == 0 || (DateTime.UtcNow - s_lastGiven).TotalSeconds < 0.4)
            {
                return;
            }
            try
            {
                if (!WindowsVoice.IsDone(out int problem))
                {
                    // Still speaking, unless it has taken far longer than the slowest voice needs: then it hangs
                    int characters = 0;
                    foreach (var text in s_unproven)
                    {
                        characters += text.Length;
                    }
                    if ((DateTime.UtcNow - s_unprovenSince).TotalSeconds < 10 + characters / 4.0)
                    {
                        return;
                    }
                    problem = -1;
                }
                if (problem == 0)
                {
                    s_voiceProven = true;
                    s_justChosen = false;
                    s_unproven.Clear();
                    return;
                }
                ModLog.Error($"WindowsSpeech: the Windows voice {VoiceToUse ?? "(default)"} {(problem == -1 ? "never finished" : $"couldn't speak (0x{problem:X8})")}");
            }
            catch (Exception e)
            {
                ModLog.Error("WindowsSpeech: watching the Windows voice failed: " + e.Message);
            }
            var unsaid = new List<string>(s_unproven);
            bool wasJustChosen = s_justChosen;
            VoiceFailed();
            if (wasJustChosen)
            {
                SetVoice(s_voiceBefore);
                Output(VoiceSettings.DescribeFailure(s_chosen?.Name ?? VoiceSettings.DescribeDefault(null)), true);
                return;
            }
            foreach (var text in unsaid)
            {
                Output(text, false);
            }
        }

        // The next one down talks from here on: the chosen voice, the default one, Tolk's
        private static void VoiceFailed()
        {
            if (VoiceToUse != null)
            {
                s_voiceFailed = true;
            }
            else
            {
                s_settingsFailed = true;
            }
            s_justChosen = s_voiceProven = false;
            s_unproven.Clear();
            WindowsVoice.Stop();
        }

        // Its settings are given another go when the player changes one
        private static void TryVoiceAgain()
        {
            s_voiceFailed = s_settingsFailed = s_voiceProven = s_justChosen = false;
            s_unproven.Clear();
        }

        private static void SetVoice(string id)
        {
            s_voice.SetVoice(id);
            TryVoiceAgain();
        }

        private static void SilenceVoice()
        {
            s_unproven.Clear(); // cut off before it was heard: the next message shows whether it works
            WindowsVoice.Silence();
        }

        // ---- The voice's own settings, for the mod options (Speech)

        internal static bool UsesOwnVoice
        {
            get
            {
                Load();
                return s_loaded && IsUsingSystemVoice();
            }
        }

        internal static List<Voice> Voices()
        {
            var voices = WindowsVoice.Voices();
            ModLog.Info($"WindowsSpeech: {voices.Count} Windows voices listed");
            return voices;
        }

        internal static Voice VoiceInUse()
        {
            try
            {
                WindowsVoice.Use(VoiceToUse);
                return WindowsVoice.InUse();
            }
            catch (Exception e)
            {
                ModLog.Error("WindowsSpeech: couldn't tell which voice is in use: " + e.Message);
                return null;
            }
        }

        // null: the default voice. It says its name itself. A voice that can't be used changes nothing.
        internal static void ChooseVoice(Voice voice)
        {
            Interrupt();
            try
            {
                WindowsVoice.Use(voice?.Id);
            }
            catch (Exception e)
            {
                ModLog.Error($"WindowsSpeech: the voice {voice?.Id ?? "(default)"} can't be used: {e.Message}");
                Output(VoiceSettings.DescribeFailure(voice?.Name ?? VoiceSettings.DescribeDefault(null)), true);
                return;
            }
            s_voiceBefore = s_voice.VoiceId;
            s_chosen = voice;
            SetVoice(voice?.Id);
            s_justChosen = true;
            ModLog.Info($"WindowsSpeech: the voice is now {voice?.Id ?? "the default one"}");
            Output(voice?.Name ?? VoiceSettings.DescribeDefault(VoiceInUse()?.Name), true);
        }

        internal static string DescribeSpeed() => s_voice.DescribeSpeed();

        internal static string DescribeVolume() => s_voice.DescribeVolume();

        internal static string DescribePitch() => s_voice.DescribePitch();

        internal static string ChangeSpeed(int steps)
        {
            TryVoiceAgain();
            return s_voice.ChangeSpeed(steps);
        }

        internal static string ChangeVolume(int steps)
        {
            TryVoiceAgain();
            return s_voice.ChangeVolume(steps);
        }

        internal static string ChangePitch(int steps)
        {
            TryVoiceAgain();
            return s_voice.ChangePitch(steps);
        }

        internal static string ResetVoice()
        {
            TryVoiceAgain();
            return s_voice.Reset();
        }

        internal static void Interrupt()
        {
            if (!s_loaded)
            {
                return;
            }
            try
            {
                SilenceVoice();
                Tolk_Silence();
            }
            catch (Exception e)
            {
                ModLog.Error("WindowsSpeech: interrupt failed: " + e.Message);
            }
            LookForScreenReaderAgain();
        }

        // The name of Tolk's active screen reader or Windows speech engine, or null.
        internal static string ScreenReaderName()
        {
            if (!s_loaded)
            {
                return null;
            }
            try
            {
                var name = Tolk_DetectScreenReader();
                return name == IntPtr.Zero ? null : Marshal.PtrToStringUni(name);
            }
            catch (Exception)
            {
                return null;
            }
        }

        internal static bool IsUsingSystemVoice()
        {
            return IsSystemVoice(ScreenReaderName());
        }

        private static bool IsSystemVoice(string name)
        {
            return name == null || name == "SAPI" || name == "OneCore";
        }

        // For the mod options menu
        internal static string DescribeSpeech()
        {
            Load();
            if (!s_loaded)
            {
                return Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_SPEECH_NOT_WORKING_WINDOWS", "Speech: not working (Tolk.dll couldn't be loaded)");
            }
            if (IsUsingSystemVoice())
            {
                return s_preferSapi ? Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_SPEECH_WINDOWS_VOICE_PREFERRED", "Speech: Windows voice (Enter switches to your screen reader)") : Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_SPEECH_WINDOWS_VOICE_NO_READER", "Speech: Windows voice (no screen reader is running)");
            }
            return Text.Get("ACCESSIBILITY_REWRITE_OPTIONS_SPEECH_SCREEN_READER", "Speech: {0} (Enter switches to the Windows voice)", ScreenReaderName());
        }

        internal static void SwitchVoice()
        {
            Load();
            if (!s_loaded)
            {
                return;
            }
            s_preferSapi = !s_preferSapi;
            try
            {
                if (s_preferSapi)
                {
                    File.WriteAllText(PreferSapiSetting, "1\n");
                }
                else if (File.Exists(PreferSapiSetting))
                {
                    File.Delete(PreferSapiSetting);
                }
            }
            catch (Exception e)
            {
                ModLog.Error("WindowsSpeech: couldn't save the voice setting: " + e.Message);
            }
            SilenceVoice();
            Tolk_PreferSAPI(s_preferSapi);
            Output(IsUsingSystemVoice() ? Text.Get("ACCESSIBILITY_REWRITE_SPEECH_WINDOWS_VOICE", "Windows voice") : ScreenReaderName(), true);
        }
    }
}
