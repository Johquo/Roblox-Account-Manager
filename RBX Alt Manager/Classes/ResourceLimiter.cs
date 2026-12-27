using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace RBX_Alt_Manager.Classes
{
    // Limits Roblox windows you aren't playing, and lifts the limits when you switch to one
    internal static class ResourceLimiter
    {
        private const int StartupGraceSeconds = 60; // full speed while a window loads, so it doesn't disconnect

        private const uint NORMAL = 0x20, BELOW_NORMAL = 0x4000, ABOVE_NORMAL = 0x8000;

        private class Window
        {
            public DateTime FirstSeen = DateTime.Now, LastTrim = DateTime.MinValue;
            public string Tracker = string.Empty;
            public IntPtr Job, Handle;
            public bool Background, Resized;
            public RECT Original;
            public uint Priority = NORMAL;
            public ulong Affinity;
            public bool Efficiency, LowMemory, LowDisk;
            public int CpuPercent;
            public long RamMB;
        }

        private static readonly Dictionary<int, Window> Windows = new Dictionary<int, Window>();
        private static readonly HashSet<string> Failures = new HashSet<string>();
        private static readonly object Lock = new object();
        private static System.Timers.Timer Timer;
        private static int ActiveId, BusyCap;
        private static ulong LastIdle, LastTotal;
        private static DateTime LastBusyCheck = DateTime.MinValue;

        public static void Start()
        {
            LimitSettings.Load();

            Timer = new System.Timers.Timer(1000) { AutoReset = false };
            Timer.Elapsed += (s, e) =>
            {
                try { lock (Lock) { if (Timer != null) Tick(); } }
                catch (Exception x) { Program.Logger.Error($"Resource limits failed: {x}"); }
                finally { Timer?.Start(); }
            };
            Timer.Start();

            Application.ApplicationExit += (s, e) => Stop();
        }

        // Puts every window back to normal
        private static void Stop()
        {
            lock (Lock)
            {
                Timer?.Stop();
                Timer = null;

                foreach (var Pair in Windows)
                {
                    Set(Pair.Key, Pair.Value, new Window());
                    Restore(Pair.Value);
                    if (Pair.Value.Job != IntPtr.Zero) CloseHandle(Pair.Value.Job);
                }

                Windows.Clear();
            }
        }

        public static bool IsResized(int Id)
        {
            lock (Lock) return Windows.TryGetValue(Id, out Window W) && W.Resized;
        }

        // Trimmed or capped windows use little RAM on purpose
        public static bool IsTrimmed(int Id)
        {
            lock (Lock) return Windows.TryGetValue(Id, out Window W) && (W.LastTrim != DateTime.MinValue || W.RamMB > 0);
        }

        private static void Tick()
        {
            LimitSettings S = LimitSettings.Current;
            List<Account> Accounts = AccountManager.AccountsList.ToList();
            Process[] Processes = Process.GetProcessesByName("RobloxPlayerBeta");
            HashSet<int> Alive = new HashSet<int>(Processes.Select(x => x.Id));

            foreach (int Id in Windows.Keys.Where(x => !Alive.Contains(x)).ToList())
            {
                if (Windows[Id].Job != IntPtr.Zero) CloseHandle(Windows[Id].Job);
                Windows.Remove(Id);
            }

            GetWindowThreadProcessId(GetForegroundWindow(), out int Foreground);

            if (Alive.Contains(Foreground)) ActiveId = Foreground;

            bool Away = S.Away && IdleMinutes() >= S.AwayMinutes;

            UpdateBusyCap(S);

            foreach (Process process in Processes)
            {
                using (process)
                {
                    if (!Windows.TryGetValue(process.Id, out Window W)) Windows[process.Id] = W = new Window();

                    if (W.Tracker == string.Empty)
                    {
                        try
                        {
                            Match Tracker = Regex.Match(process.GetCommandLine(), @"\-b (\d+)");
                            if (Tracker.Success) W.Tracker = Tracker.Groups[1].Value;
                        }
                        catch { } // try again next tick
                    }

                    if ((DateTime.Now - W.FirstSeen).TotalSeconds < StartupGraceSeconds) continue;

                    Account account = Accounts.FirstOrDefault(x => x.BrowserTrackerID == W.Tracker);
                    string Type = account?.GetField("PC_Type") ?? string.Empty;
                    bool Active = process.Id == ActiveId && !Away;
                    // Main accounts are only limited while you're away from the PC
                    bool Background = !Active && (Type != "Main" || Away);
                    bool SidePriorityOnly = Type == "Side" && S.SideSavers == 1;
                    bool Full = Background && !SidePriorityOnly;

                    Window Target = new Window();

                    if (Active && S.Boost) Target.Priority = ABOVE_NORMAL;

                    if (Background && (S.LowPriority || account?.GetField("CPU_LowPriority") == "true")) Target.Priority = BELOW_NORMAL;

                    if (Background)
                    {
                        int Cores = 0;
                        long RamMB = 0;

                        int.TryParse(account?.GetField("CPU_Cores"), out Cores); // an account's own setting wins
                        if (Cores == 0 && Full) Cores = S.CoreLimit;

                        long.TryParse(account?.GetField("RAM_LimitMB"), out RamMB);

                        Target.Affinity = CoreMask(Cores, process.Id);
                        Target.RamMB = RamMB;
                    }

                    if (Full)
                    {
                        Target.Efficiency = S.Efficiency;
                        Target.LowMemory = S.LowMemory;
                        Target.LowDisk = S.LowDisk;
                        Target.CpuPercent = S.CpuLimit ? (S.Tighten ? BusyCap : S.CpuPercent) : 0;
                    }

                    Set(process.Id, W, Target);

                    bool WentBack = Full && !W.Background;

                    if (Full && ((S.TrimMode >= 1 && WentBack) || (S.TrimMode == 2 && (DateTime.Now - W.LastTrim).TotalMinutes >= 5)))
                    {
                        Use(process.Id, 0x0100 | 0x1000, "memory trim", h => EmptyWorkingSet(h));
                        W.LastTrim = DateTime.Now;
                    }

                    if (WentBack && process.MainWindowHandle != IntPtr.Zero)
                    {
                        W.Handle = process.MainWindowHandle;

                        if (S.Minimize)
                        {
                            W.Resized = true;
                            ShowWindowAsync(W.Handle, 7); // minimize without taking focus
                        }
                        else if (S.Shrink && GetWindowRect(W.Handle, out W.Original))
                        {
                            W.Resized = true;
                            SetWindowPos(W.Handle, IntPtr.Zero, 0, 0, 480, 270, 0x4016); // keep position and focus
                        }
                    }
                    else if (!Full) Restore(W);

                    W.Background = Full;
                }
            }
        }

        private static void Restore(Window W)
        {
            if (!W.Resized) return;

            int Width = W.Original.Right - W.Original.Left, Height = W.Original.Bottom - W.Original.Top;

            if (Width > 0 && Height > 0) SetWindowPos(W.Handle, IntPtr.Zero, 0, 0, Width, Height, 0x4016);

            W.Resized = false;
        }

        // Applies only what changed since the last tick, which also undoes limits that were turned off
        private static void Set(int Id, Window W, Window T)
        {
            const uint SetInfo = 0x0200;

            if (W.Priority != T.Priority && Use(Id, SetInfo, "priority", h => SetPriorityClass(h, T.Priority))) W.Priority = T.Priority;

            if (W.Affinity != T.Affinity)
            {
                ulong Mask = T.Affinity != 0 ? T.Affinity : CoreMask(0, 0, true);
                if (Use(Id, SetInfo, "cores", h => SetProcessAffinityMask(h, new UIntPtr(Mask)))) W.Affinity = T.Affinity;
            }

            if (W.Efficiency != T.Efficiency)
            {
                PowerThrottling State = new PowerThrottling { Version = 1, ControlMask = T.Efficiency ? 1u : 0u, StateMask = T.Efficiency ? 1u : 0u };
                if (Use(Id, SetInfo, "efficiency mode", h => SetProcessInformation(h, 4, ref State, Marshal.SizeOf(typeof(PowerThrottling))))) W.Efficiency = T.Efficiency;
            }

            if (W.LowMemory != T.LowMemory)
            {
                uint Priority = T.LowMemory ? 1u : 5u;
                if (Use(Id, SetInfo, "memory priority", h => SetProcessInformation(h, 0, ref Priority, sizeof(uint)))) W.LowMemory = T.LowMemory;
            }

            if (W.LowDisk != T.LowDisk)
            {
                int Priority = T.LowDisk ? 0 : 2;
                if (Use(Id, SetInfo, "disk priority", h => NtSetInformationProcess(h, 33, ref Priority, sizeof(int)) == 0)) W.LowDisk = T.LowDisk;
            }

            if (W.CpuPercent != T.CpuPercent && SetCpuCap(Id, W, T.CpuPercent)) W.CpuPercent = T.CpuPercent;

            if (W.RamMB != T.RamMB)
            {
                // Soft cap: memory over the limit goes to the page file. Flags 0xA remove the cap again.
                ulong Min = 20UL * 1024 * 1024, Max = (ulong)(T.RamMB > 0 ? T.RamMB : 8192) * 1024 * 1024;
                uint Flags = T.RamMB > 0 ? 0x6u : 0xAu;
                if (Use(Id, 0x0100, "RAM cap", h => SetProcessWorkingSetSizeEx(h, new UIntPtr(Min), new UIntPtr(Max), Flags))) W.RamMB = T.RamMB;
            }
        }

        private static bool SetCpuCap(int Id, Window W, int Percent)
        {
            if (W.Job == IntPtr.Zero)
            {
                IntPtr Job = CreateJobObject(IntPtr.Zero, null);

                if (!Use(Id, 0x0100 | 0x0001, "CPU limit", h => AssignProcessToJobObject(Job, h))) { CloseHandle(Job); return false; }

                W.Job = Job;
            }

            // 0x5 = enabled hard cap, in hundredths of a percent of the whole CPU
            CpuRate Rate = new CpuRate { Flags = Percent > 0 ? 0x5u : 0u, Value = (uint)(Percent * 100) };

            bool Success = SetInformationJobObject(W.Job, 15, ref Rate, Marshal.SizeOf(typeof(CpuRate)));
            int Error = Marshal.GetLastWin32Error();

            if (!Success && Failures.Add($"{Id} CPU rate"))
                Program.Logger.Info($"Couldn't set CPU limit of process {Id}, Windows error {Error}");

            return Success;
        }

        private static ulong CoreMask(int Cores, int Seed, bool All = false)
        {
            int Total = Math.Min(Environment.ProcessorCount, IntPtr.Size * 8);

            if (!All && (Cores <= 0 || Cores >= Total)) return 0;
            if (All) Cores = Total;

            ulong Mask = 0;

            for (int i = 0; i < Cores; i++)
                Mask |= 1UL << ((Seed / 4 + i) % Total); // spreads windows across different cores

            return Mask;
        }

        private static void UpdateBusyCap(LimitSettings S)
        {
            if (BusyCap <= 0 || BusyCap > S.CpuPercent) BusyCap = S.CpuPercent;

            if ((DateTime.Now - LastBusyCheck).TotalSeconds < 10) return;

            LastBusyCheck = DateTime.Now;

            if (!GetSystemTimes(out ulong Idle, out ulong Kernel, out ulong User)) return;

            ulong Total = Kernel + User; // kernel time includes idle time

            if (LastTotal != 0 && Total > LastTotal)
            {
                double Load = 1.0 - (double)(Idle - LastIdle) / (Total - LastTotal);

                if (Load > 0.85) BusyCap = Math.Max(Math.Min(6, S.CpuPercent), BusyCap - 3);
                else if (Load < 0.6) BusyCap = Math.Min(S.CpuPercent, BusyCap + 3);
            }

            LastIdle = Idle;
            LastTotal = Total;
        }

        private static double IdleMinutes()
        {
            LastInput Input = new LastInput { Size = (uint)Marshal.SizeOf(typeof(LastInput)) };

            return GetLastInputInfo(ref Input) ? unchecked((uint)Environment.TickCount - Input.Time) / 60000.0 : 0;
        }

        private static bool Use(int Id, uint Access, string Name, Func<IntPtr, bool> Action)
        {
            IntPtr Handle = OpenProcess(Access, false, Id);
            bool Success = Handle != IntPtr.Zero && Action(Handle);
            int Error = Marshal.GetLastWin32Error();

            if (Handle != IntPtr.Zero) CloseHandle(Handle);

            if (!Success && Failures.Add($"{Id} {Name}"))
                Program.Logger.Info($"Couldn't set {Name} of process {Id}, Windows error {Error}");

            return Success;
        }

        [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] private struct PowerThrottling { public uint Version, ControlMask, StateMask; }
        [StructLayout(LayoutKind.Sequential)] private struct CpuRate { public uint Flags, Value; }
        [StructLayout(LayoutKind.Sequential)] private struct LastInput { public uint Size, Time; }

        [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint Access, bool Inherit, int Id);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr Handle);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetPriorityClass(IntPtr Handle, uint Class);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetProcessAffinityMask(IntPtr Handle, UIntPtr Mask);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetProcessWorkingSetSizeEx(IntPtr Handle, UIntPtr Min, UIntPtr Max, uint Flags);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetProcessInformation(IntPtr Handle, int Class, ref PowerThrottling Info, int Size);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetProcessInformation(IntPtr Handle, int Class, ref uint Info, int Size);
        [DllImport("ntdll.dll")] private static extern int NtSetInformationProcess(IntPtr Handle, int Class, ref int Info, int Size);
        [DllImport("psapi.dll", SetLastError = true)] private static extern bool EmptyWorkingSet(IntPtr Handle);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateJobObject(IntPtr Security, string Name);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool AssignProcessToJobObject(IntPtr Job, IntPtr Process);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetInformationJobObject(IntPtr Job, int Class, ref CpuRate Info, int Size);
        [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out ulong Idle, out ulong Kernel, out ulong User);
        [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInput Input);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern int GetWindowThreadProcessId(IntPtr Window, out int Id);
        [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr Window, int Command);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr Window, out RECT Rect);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr Window, IntPtr After, int X, int Y, int Width, int Height, uint Flags);
    }
}
