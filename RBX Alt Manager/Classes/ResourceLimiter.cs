using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace RBX_Alt_Manager.Classes
{
    // Per-account CPU and RAM limits, stored in Account.Fields
    internal static class ResourceLimiter
    {
        private const string CoresField = "CPU_Cores";
        private const string PriorityField = "CPU_LowPriority";
        private const string RamField = "RAM_LimitMB";

        private const uint PROCESS_SET_QUOTA = 0x0100;
        private const uint PROCESS_SET_INFORMATION = 0x0200;
        private const uint BELOW_NORMAL_PRIORITY_CLASS = 0x4000;
        private const uint QUOTA_LIMITS_HARDWS_MIN_DISABLE = 0x2;
        private const uint QUOTA_LIMITS_HARDWS_MAX_ENABLE = 0x4;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint Access, bool InheritHandle, int ProcessId);
        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr Handle);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetPriorityClass(IntPtr Handle, uint PriorityClass);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetProcessAffinityMask(IntPtr Handle, UIntPtr Mask);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetProcessWorkingSetSizeEx(IntPtr Handle, UIntPtr Min, UIntPtr Max, uint Flags);

        private static System.Timers.Timer Timer;
        private static readonly HashSet<string> Logged = new HashSet<string>();

        public static void Start()
        {
            Timer = new System.Timers.Timer(5000) { AutoReset = false };
            Timer.Elapsed += (s, e) =>
            {
                try { Apply(); }
                catch (Exception x) { Program.Logger.Error($"Resource limits failed: {x}"); }
                finally { Timer.Start(); }
            };
            Timer.Start();
        }

        private static bool HasLimits(Account account) =>
            account.GetField(CoresField) != string.Empty || account.GetField(PriorityField) != string.Empty || account.GetField(RamField) != string.Empty;

        private static void Apply()
        {
            List<Account> Limited = AccountManager.AccountsList.ToList().Where(HasLimits).ToList();

            if (Limited.Count == 0) return;

            foreach (Process process in Process.GetProcessesByName("RobloxPlayerBeta"))
            {
                try
                {
                    Match Tracker = Regex.Match(process.GetCommandLine(), @"\-b (\d+)");

                    if (!Tracker.Success) continue;

                    Account account = Limited.FirstOrDefault(x => x.BrowserTrackerID == Tracker.Groups[1].Value);

                    if (account != null) ApplyTo(process.Id, account);
                }
                catch (Exception x) { LogOnce($"{process.Id}", $"Couldn't limit process {process.Id}: {x.Message}"); }
                finally { process.Dispose(); }
            }
        }

        private static void ApplyTo(int Id, Account account)
        {
            if (account.GetField(PriorityField) == "true")
                Set(Id, PROCESS_SET_INFORMATION, "priority", h => SetPriorityClass(h, BELOW_NORMAL_PRIORITY_CLASS));

            int Total = Math.Min(Environment.ProcessorCount, IntPtr.Size * 8);

            if (int.TryParse(account.GetField(CoresField), out int Cores) && Cores > 0 && Cores < Total)
            {
                ulong Mask = 0;
                int First = (int)(Math.Abs(account.UserID) % Total); // spreads accounts across different cores

                for (int i = 0; i < Cores; i++)
                    Mask |= 1UL << ((First + i) % Total);

                Set(Id, PROCESS_SET_INFORMATION, "cores", h => SetProcessAffinityMask(h, new UIntPtr(Mask)));
            }

            if (long.TryParse(account.GetField(RamField), out long MB) && MB > 0)
                Set(Id, PROCESS_SET_QUOTA, "memory", h => SetProcessWorkingSetSizeEx(h, new UIntPtr(20UL * 1024 * 1024), new UIntPtr((ulong)MB * 1024 * 1024), QUOTA_LIMITS_HARDWS_MIN_DISABLE | QUOTA_LIMITS_HARDWS_MAX_ENABLE));
        }

        private static void Set(int Id, uint Access, string Name, Func<IntPtr, bool> Action)
        {
            IntPtr Handle = OpenProcess(Access, false, Id);
            bool Success = Handle != IntPtr.Zero && Action(Handle);
            int Error = Marshal.GetLastWin32Error();

            if (Handle != IntPtr.Zero) CloseHandle(Handle);

            LogOnce($"{Id} {Name} {Success}", Success ? $"Limited {Name} of process {Id}" : $"Couldn't limit {Name} of process {Id}, Windows error {Error}");
        }

        private static void LogOnce(string Key, string Message)
        {
            if (Logged.Add(Key)) Program.Logger.Info(Message);
        }

        public static void ShowDialog(IList<Account> Accounts)
        {
            if (Accounts.Count == 0) return;

            Account First = Accounts[0];
            int.TryParse(First.GetField(CoresField), out int Cores);
            int.TryParse(First.GetField(RamField), out int MB);

            using (Form Dialog = new Form { Text = $"Resource limits ({Accounts.Count} selected)", ClientSize = new Size(290, 150), FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MaximizeBox = false, MinimizeBox = false })
            {
                NumericUpDown CoresBox = new NumericUpDown { Left = 190, Top = 12, Width = 85, Maximum = Environment.ProcessorCount };
                NumericUpDown RamBox = new NumericUpDown { Left = 190, Top = 44, Width = 85, Maximum = 65536, Increment = 256 };
                CheckBox Low = new CheckBox { Left = 12, Top = 76, Width = 260, Text = "Lower CPU priority", Checked = First.GetField(PriorityField) == "true" };
                Button Save = new Button { Left = 200, Top = 112, Text = "Save", DialogResult = DialogResult.OK };

                CoresBox.Value = Math.Max(0, Math.Min(Cores, (int)CoresBox.Maximum));
                RamBox.Value = Math.Max(0, Math.Min(MB, (int)RamBox.Maximum));

                Dialog.Controls.AddRange(new Control[] {
                    new Label { Left = 12, Top = 14, Width = 170, Text = "CPU cores (0 = no limit)" }, CoresBox,
                    new Label { Left = 12, Top = 46, Width = 170, Text = "RAM in MB (0 = no limit)" }, RamBox,
                    Low, Save });
                Dialog.AcceptButton = Save;

                if (Dialog.ShowDialog() != DialogResult.OK) return;

                foreach (Account account in Accounts)
                {
                    SetOrRemove(account, CoresField, CoresBox.Value > 0 ? ((int)CoresBox.Value).ToString() : null);
                    SetOrRemove(account, RamField, RamBox.Value > 0 ? ((int)Math.Max(512, RamBox.Value)).ToString() : null);
                    SetOrRemove(account, PriorityField, Low.Checked ? "true" : null);
                }
            }
        }

        private static void SetOrRemove(Account account, string Name, string Value)
        {
            if (Value == null) account.RemoveField(Name);
            else account.SetField(Name, Value);
        }
    }
}
