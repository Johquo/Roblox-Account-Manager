using Microsoft.Win32;
using Newtonsoft.Json.Linq;
using System.IO;

namespace RBX_Alt_Manager.Classes
{
    public static class ClientSettingsPatcher
    {
        public static void PatchSettings()
        {
            string CustomFN = AccountManager.General.Exists("CustomClientSettings") ? AccountManager.General.Get<string>("CustomClientSettings") : string.Empty;
            bool UseCustom = !string.IsNullOrEmpty(CustomFN) && File.Exists(CustomFN);
            bool UnlockFPS = AccountManager.General.Get<bool>("UnlockFPS");

            if (!UseCustom && !UnlockFPS) return; // nothing to patch, so don't look for Roblox or log errors

            DirectoryInfo VersionFolder = null;

            object RegistryValue = Registry.ClassesRoot.OpenSubKey(@"roblox\DefaultIcon")?.GetValue("");

            if (RegistryValue != null && RegistryValue is string RobloxPath)
                VersionFolder = Directory.GetParent(RobloxPath);

            if (VersionFolder == null || !VersionFolder.Exists) { Program.Logger.Error("Can't patch ClientAppSettings, folder doesn't exist"); return; }
            if (!VersionFolder.Name.StartsWith("version-")) { Program.Logger.Error($"Can't patch ClientAppSettings, folder doesn't start with 'version-': {VersionFolder.FullName}"); return; }
            if (!File.Exists(Path.Combine(VersionFolder.FullName, "RobloxPlayerBeta.exe")) && !File.Exists(Path.Combine(VersionFolder.FullName, "RobloxPlayerLauncher.exe"))) { Program.Logger.Error($"Can't patch ClientAppSettings, no Roblox player found in {VersionFolder.FullName}"); return; }

            DirectoryInfo SettingsFolder = new DirectoryInfo(Path.Combine(VersionFolder.FullName, "ClientSettings"));

            if (!SettingsFolder.Exists) SettingsFolder.Create();

            string SettingsFN = Path.Combine(SettingsFolder.FullName, "ClientAppSettings.json");

            if (UseCustom)
                File.Copy(CustomFN, SettingsFN, true);
            else
            {
                int TargetFPS = AccountManager.General.Exists("MaxFPSValue") ? AccountManager.General.Get<int>("MaxFPSValue") : 240;

                if (File.Exists(SettingsFN) && File.ReadAllText(SettingsFN).TryParseJson(out JObject Settings))
                {
                    Settings["DFIntTaskSchedulerTargetFps"] = TargetFPS;
                    File.WriteAllText(SettingsFN, Settings.ToString(Newtonsoft.Json.Formatting.None));
                }
                else
                    File.WriteAllText(SettingsFN, $"{{\"DFIntTaskSchedulerTargetFps\":{TargetFPS}}}");
            }
        }
    }
}