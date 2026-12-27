using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace RBX_Alt_Manager.Classes
{
    internal static class LimitForms
    {
        private static Form NewForm(string Title) => new Form
        {
            Text = Title, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterScreen, MaximizeBox = false, MinimizeBox = false, Padding = new Padding(10)
        };

        private static TableLayoutPanel NewTable() => new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Dock = DockStyle.Fill };

        private static void Header(TableLayoutPanel Table, string Text)
        {
            Label L = new Label { Text = Text, AutoSize = true, Margin = new Padding(3, 10, 3, 3), Font = new Font(SystemFonts.MessageBoxFont, FontStyle.Bold) };
            Table.Controls.Add(L);
            Table.SetColumnSpan(L, 2);
        }

        private static CheckBox Check(TableLayoutPanel Table, string Text, bool Value)
        {
            CheckBox Box = new CheckBox { Text = Text, Checked = Value, AutoSize = true };
            Table.Controls.Add(Box);
            Table.SetColumnSpan(Box, 2);
            return Box;
        }

        private static NumericUpDown Number(TableLayoutPanel Table, string Text, int Value, int Min, int Max)
        {
            NumericUpDown Box = new NumericUpDown { Minimum = Min, Maximum = Max, Width = 90 };
            Box.Value = Math.Max(Min, Math.Min(Max, Value));
            Table.Controls.Add(new Label { Text = Text, AutoSize = true, Anchor = AnchorStyles.Left });
            Table.Controls.Add(Box);
            return Box;
        }

        private static ComboBox Choice(TableLayoutPanel Table, string Text, int Value, params string[] Items)
        {
            ComboBox Box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170 };
            Box.Items.AddRange(Items);
            Box.SelectedIndex = Math.Max(0, Math.Min(Items.Length - 1, Value));
            Table.Controls.Add(new Label { Text = Text, AutoSize = true, Anchor = AnchorStyles.Left });
            Table.Controls.Add(Box);
            return Box;
        }

        public static void ShowGlobal()
        {
            LimitSettings Next = LimitSettings.Current;

            // Choosing a preset closes the form and reopens it with those values
            while (Next != null) Next = ShowGlobal(Next);
        }

        private static LimitSettings ShowGlobal(LimitSettings S)
        {
            using (Form Dialog = NewForm("PC limits"))
            {
                LimitSettings Preset = null;
                FlowLayoutPanel Columns = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
                TableLayoutPanel L = NewTable(), R = NewTable();

                Header(L, "Windows you aren't playing");
                CheckBox LowPriority = Check(L, "Lower CPU priority", S.LowPriority);
                NumericUpDown CoreLimit = Number(L, "CPU cores (0 = all)", S.CoreLimit, 0, Environment.ProcessorCount);
                CheckBox Efficiency = Check(L, "Efficiency mode", S.Efficiency);
                CheckBox CpuLimit = Check(L, "Limit CPU", S.CpuLimit);
                NumericUpDown CpuPercent = Number(L, "% of total CPU each", S.CpuPercent, 1, 100);
                CheckBox Tighten = Check(L, "Tighten CPU limit when PC is busy", S.Tighten);
                ComboBox TrimMode = Choice(L, "Trim RAM", S.TrimMode, "Never", "When it goes to background", "Also every 5 minutes");
                CheckBox LowMemory = Check(L, "Low memory priority", S.LowMemory);
                CheckBox LowDisk = Check(L, "Low disk priority", S.LowDisk);
                CheckBox Minimize = Check(L, "Minimize them", S.Minimize);
                CheckBox Shrink = Check(L, "Shrink to 480x270 (if not minimizing)", S.Shrink);
                Header(L, "Window you're playing");
                CheckBox Boost = Check(L, "Boost priority", S.Boost);
                CheckBox Away = Check(L, "Limit everything when I'm away", S.Away);
                NumericUpDown AwayMinutes = Number(L, "Minutes without input", S.AwayMinutes, 1, 240);

                Header(R, "Graphics (applies at next launch)");
                CheckBox LowGraphics = Check(R, "Low graphics for alts", S.LowGraphics);
                ComboBox Texture = Choice(R, "Low texture level", S.TextureQuality, "Lowest", "Medium", "High");
                CheckBox FpsCaps = Check(R, "Frame rate caps", S.FpsCaps);
                NumericUpDown AltFps = Number(R, "Alt FPS", S.AltFps, 1, 240);
                NumericUpDown MainFps = Number(R, "Main FPS", S.MainFps, 15, 240);
                CheckBox PauseLighting = Check(R, "Pause lighting updates (can look dark)", S.PauseLighting);
                ComboBox Engine = Choice(R, "Graphics engine", S.Engine, "Roblox default", "Direct3D 11", "Vulkan", "OpenGL");
                Header(R, "Side characters");
                NumericUpDown SideFps = Number(R, "Side FPS", S.SideFps, 1, 240);
                CheckBox SideLowGraphics = Check(R, "Low graphics", S.SideLowGraphics);
                ComboBox SideSavers = Choice(R, "Savers", S.SideSavers, "Full (like alts)", "Priority and cores only");

                Header(R, "Presets");
                foreach (var Option in new (string, Func<LimitSettings>)[] { ("Max savings", LimitSettings.MaxSavings), ("Balanced", LimitSettings.Balanced), ("Off", () => new LimitSettings()) })
                {
                    Button B = new Button { Text = Option.Item1, AutoSize = true };
                    B.Click += (s, e) => { Preset = Option.Item2(); Dialog.DialogResult = DialogResult.Retry; };
                    R.Controls.Add(B);
                }

                Button Save = new Button { Text = "Save", AutoSize = true, DialogResult = DialogResult.OK, Margin = new Padding(3, 20, 3, 3) };
                R.Controls.Add(Save);

                Columns.Controls.AddRange(new Control[] { L, R });
                Dialog.Controls.Add(Columns);
                Dialog.AcceptButton = Save;

                DialogResult Result = Dialog.ShowDialog();

                if (Result == DialogResult.Retry) return Preset;
                if (Result != DialogResult.OK) return null;

                new LimitSettings
                {
                    LowPriority = LowPriority.Checked, CoreLimit = (int)CoreLimit.Value, Efficiency = Efficiency.Checked,
                    CpuLimit = CpuLimit.Checked, CpuPercent = (int)CpuPercent.Value, Tighten = Tighten.Checked, TrimMode = TrimMode.SelectedIndex,
                    LowMemory = LowMemory.Checked, LowDisk = LowDisk.Checked, Minimize = Minimize.Checked, Shrink = Shrink.Checked,
                    Boost = Boost.Checked, Away = Away.Checked, AwayMinutes = (int)AwayMinutes.Value,
                    LowGraphics = LowGraphics.Checked, TextureQuality = Texture.SelectedIndex, FpsCaps = FpsCaps.Checked,
                    AltFps = (int)AltFps.Value, MainFps = (int)MainFps.Value, PauseLighting = PauseLighting.Checked, Engine = Engine.SelectedIndex,
                    SideFps = (int)SideFps.Value, SideLowGraphics = SideLowGraphics.Checked, SideSavers = SideSavers.SelectedIndex
                }.Save();

                return null;
            }
        }

        public static void ShowAccounts(IList<Account> Accounts)
        {
            if (Accounts.Count == 0) return;

            Account First = Accounts[0];
            int.TryParse(First.GetField("CPU_Cores"), out int Cores);
            int.TryParse(First.GetField("RAM_LimitMB"), out int Ram);
            string Type = First.GetField("PC_Type");

            using (Form Dialog = NewForm($"Account limits ({Accounts.Count} selected)"))
            {
                TableLayoutPanel Table = NewTable();
                ComboBox TypeBox = Choice(Table, "Account type", Type == "Main" ? 2 : Type == "Side" ? 1 : 0, "Alt", "Side character", "Main");
                NumericUpDown CoresBox = Number(Table, "CPU cores (0 = use PC limits)", Cores, 0, Environment.ProcessorCount);
                NumericUpDown RamBox = Number(Table, "RAM cap in MB (0 = none)", Ram, 0, 65536);
                CheckBox Low = Check(Table, "Always lower CPU priority in background", First.GetField("CPU_LowPriority") == "true");
                Button Save = new Button { Text = "Save", DialogResult = DialogResult.OK };
                Table.Controls.Add(Save);
                Dialog.Controls.Add(Table);
                Dialog.AcceptButton = Save;

                if (Dialog.ShowDialog() != DialogResult.OK) return;

                foreach (Account account in Accounts)
                {
                    SetOrRemove(account, "PC_Type", TypeBox.SelectedIndex == 2 ? "Main" : TypeBox.SelectedIndex == 1 ? "Side" : null);
                    SetOrRemove(account, "CPU_Cores", CoresBox.Value > 0 ? ((int)CoresBox.Value).ToString() : null);
                    SetOrRemove(account, "RAM_LimitMB", RamBox.Value > 0 ? ((int)Math.Max(512, RamBox.Value)).ToString() : null);
                    SetOrRemove(account, "CPU_LowPriority", Low.Checked ? "true" : null);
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
