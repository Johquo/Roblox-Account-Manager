using Microsoft.Win32;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace RBX_Alt_Manager.Classes
{
    // Sets graphics flags and the frame rate cap right before an account launches.
    // Only flags on Roblox's local allowlist are used.
    internal static class LaunchGraphics
    {
        private static readonly string[] Managed = {
            "DFIntDebugFRMQualityLevelOverride", "DFFlagTextureQualityOverrideEnabled", "DFIntTextureQualityOverride",
            "FIntDebugForceMSAASamples", "FIntFRMMaxGrassDistance", "FIntFRMMinGrassDistance", "DFFlagDebugPauseVoxelizer",
            "FFlagDebugGraphicsPreferD3D11", "FFlagDebugGraphicsPreferVulkan", "FFlagDebugGraphicsPreferOpenGL" };

        public static void Apply(Account account)
        {
            LimitSettings S = LimitSettings.Current;
            string Type = account.GetField("PC_Type");
            bool Low = Type == "Side" ? S.SideLowGraphics : Type != "Main" && S.LowGraphics;

            ApplyFlags(S, Type, Low);
            ApplyFrameRate(S, Type);
        }

        private static void ApplyFlags(LimitSettings S, string Type, bool Low)
        {
            IniSection Section = AccountManager.IniSettings.Section("PCLimits");
            bool Pause = S.PauseLighting && Type != "Main";

            // Leave the settings file alone unless these options are, or have been, in use
            if (!Low && !Pause && S.Engine == 0 && !Section.Exists("WroteFlags")) return;

            foreach (string Folder in PlayerFolders())
            {
                string FileName = Path.Combine(Folder, "ClientSettings", "ClientAppSettings.json");

                JObject Flags = new JObject();

                if (File.Exists(FileName) && File.ReadAllText(FileName).TryParseJson(out JObject Existing)) Flags = Existing;

                foreach (string Name in Managed) Flags.Remove(Name);

                if (Low)
                {
                    Flags["DFIntDebugFRMQualityLevelOverride"] = 1;
                    Flags["DFFlagTextureQualityOverrideEnabled"] = "True";
                    Flags["DFIntTextureQualityOverride"] = S.TextureQuality;
                    Flags["FIntDebugForceMSAASamples"] = 1;
                    Flags["FIntFRMMaxGrassDistance"] = 0;
                    Flags["FIntFRMMinGrassDistance"] = 0;
                }

                if (Pause) Flags["DFFlagDebugPauseVoxelizer"] = "True";

                if (S.Engine == 1) Flags["FFlagDebugGraphicsPreferD3D11"] = "True";
                if (S.Engine == 2) Flags["FFlagDebugGraphicsPreferVulkan"] = "True";
                if (S.Engine == 3) Flags["FFlagDebugGraphicsPreferOpenGL"] = "True";

                Directory.CreateDirectory(Path.GetDirectoryName(FileName));
                File.WriteAllText(FileName, Flags.ToString(Newtonsoft.Json.Formatting.None));
            }

            Section.Set("WroteFlags", "true");
            AccountManager.IniSettings.Save(LimitSettings.File);
        }

        private static void ApplyFrameRate(LimitSettings S, string Type)
        {
            IniSection Section = AccountManager.IniSettings.Section("PCLimits");

            if (!S.FpsCaps && !Section.Exists("OriginalFPS")) return;

            string FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "GlobalBasicSettings_13.xml");

            if (!File.Exists(FileName)) { Program.Logger.Error($"Can't set frame rate cap, {FileName} not found"); return; }

            string Xml = File.ReadAllText(FileName);
            Regex Cap = new Regex("(<int name=\"FramerateCap\">)(-?\\d+)(</int>)");
            Match Current = Cap.Match(Xml);

            if (!Current.Success) { Program.Logger.Error("Can't set frame rate cap, set it once in Roblox's own settings first"); return; }

            if (S.FpsCaps && !Section.Exists("OriginalFPS")) Section.Set("OriginalFPS", Current.Groups[2].Value);

            string Value = !S.FpsCaps ? Section.Get("OriginalFPS")
                : (Type == "Main" ? S.MainFps : Type == "Side" ? S.SideFps : S.AltFps).ToString();

            File.WriteAllText(FileName, Cap.Replace(Xml, "${1}" + Value + "${3}", 1));

            if (!S.FpsCaps) Section.RemoveProperty("OriginalFPS");

            AccountManager.IniSettings.Save(LimitSettings.File);
        }

        private static IEnumerable<string> PlayerFolders()
        {
            HashSet<string> Found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            string[] Roots = {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "Versions"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Roblox", "Versions") };

            foreach (string Root in Roots)
                if (Directory.Exists(Root))
                    foreach (string Folder in Directory.GetDirectories(Root, "version-*"))
                        if (File.Exists(Path.Combine(Folder, "RobloxPlayerBeta.exe")))
                            Found.Add(Folder);

            // Also cover custom launchers that register themselves as the Roblox client
            if (Registry.ClassesRoot.OpenSubKey(@"roblox\DefaultIcon")?.GetValue("") is string PlayerPath
                && Directory.GetParent(PlayerPath) is DirectoryInfo Parent && File.Exists(Path.Combine(Parent.FullName, "RobloxPlayerBeta.exe")))
                Found.Add(Parent.FullName);

            return Found;
        }
    }
}
