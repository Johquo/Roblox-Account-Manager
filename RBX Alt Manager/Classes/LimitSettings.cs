using System;

namespace RBX_Alt_Manager.Classes
{
    // Settings for limiting background Roblox windows, stored in the [PCLimits] section of RAMSettings.ini
    internal class LimitSettings
    {
        public bool LowPriority, Efficiency, CpuLimit, LowMemory, LowDisk, Boost, Shrink, Minimize, Away, Tighten,
            LowGraphics, FpsCaps, PauseLighting, SideLowGraphics;
        public int CoreLimit, CpuPercent = 15, TrimMode, AwayMinutes = 5, AltFps = 15, MainFps = 60, SideFps = 45, TextureQuality, SideSavers, Engine;

        public const string File = "RAMSettings.ini";

        public static LimitSettings Current = new LimitSettings();

        private static IniSection Section => AccountManager.IniSettings.Section("PCLimits");

        public static void Load()
        {
            LimitSettings Loaded = new LimitSettings();

            foreach (var Field in typeof(LimitSettings).GetFields())
            {
                if (Field.IsStatic || !Section.Exists(Field.Name)) continue;

                try { Field.SetValue(Loaded, Convert.ChangeType(Section.Get(Field.Name), Field.FieldType)); }
                catch (Exception x) { Program.Logger.Error($"Bad PCLimits value for {Field.Name}: {x.Message}"); }
            }

            Current = Loaded;
        }

        public void Save()
        {
            foreach (var Field in typeof(LimitSettings).GetFields())
                if (!Field.IsStatic)
                    Section.Set(Field.Name, Convert.ToString(Field.GetValue(this)));

            AccountManager.IniSettings.Save(File);
            Current = this;
        }

        public static LimitSettings MaxSavings() => new LimitSettings
        {
            LowPriority = true, Efficiency = true, CpuLimit = true, CpuPercent = 15, TrimMode = 1, LowMemory = true, LowDisk = true,
            Boost = true, Minimize = true, Tighten = true, LowGraphics = true, FpsCaps = true, AltFps = 10, SideLowGraphics = true
        };

        public static LimitSettings Balanced() => new LimitSettings { LowPriority = true, Efficiency = true, TrimMode = 1, LowMemory = true, Boost = true };
    }
}
