using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CnC3ModLoader;

internal sealed class MainForm : Form
{
    private const string DefaultLeaf = "Command and Conquer 3 Tiberium Wars";
    private const string KanesWrathLeaf = "Command & Conquer 3 Kane's Wrath";

    private readonly TextBox _gameDirBox;
    private readonly ComboBox _leafBox;
    private readonly Label _pathStatusLabel;
    private readonly ListView _modList;
    private readonly Label _hintLabel;
    private readonly Label _mapStatusLabel;
    private readonly CheckBox _mapRoamingCheck;
    private readonly CheckBox _windowedCheck;
    private readonly CheckBox _mcvHotkeyCheck;
    private readonly ComboBox _resCombo;
    private readonly ComboBox _langCombo;
    private readonly Button _vanillaBtn;
    private readonly Button _kwBtn;
    private readonly Button _enableMapButton;
    private readonly Button _disableMapButton;
    private readonly GroupBox _pathGroup, _modGroup, _mapGroup, _logGroup;
    private readonly Button _browseBtn, _detectBtn, _launchBtn, _uiBtn, _openBtn, _refreshBtn;
    private readonly Label _gameDirLabel, _leafLabel, _resLabel, _resHintLabel, _mapHintLabel;
    private readonly TextBox _logBox;
    private McvHotkeyInjector? _mcvInjector;

    private string GameDir => _gameDirBox.Text.Trim().TrimEnd('\\');
    private string GameExe => Path.Combine(GameDir, "CNC3.exe");
    private string GameModsDir => Path.Combine(GameDir, "mods");
    private string UserDocs => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    private string UserRoaming => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    private string Leaf => string.IsNullOrWhiteSpace(_leafBox.Text) ? DefaultLeaf : _leafBox.Text.Trim();
    private string CModsDir => Path.Combine(UserDocs, Leaf, "Mods");
    private string CRoamingMapsDir => Path.Combine(UserRoaming, Leaf, "Maps");
    private string GameMapsDir => Path.Combine(GameDir, "Maps");

    public MainForm()
    {
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = true;
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(880, 782);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Microsoft YaHei UI", 9F);

        _gameDirBox = new TextBox { Location = new Point(100, 30), Size = new Size(660, 24) };
        _leafBox = new ComboBox { Location = new Point(100, 66), Size = new Size(660, 24), DropDownStyle = ComboBoxStyle.DropDown };
        _pathStatusLabel = new Label { Location = new Point(24, 94), Size = new Size(700, 20), AutoEllipsis = true, ForeColor = Color.DimGray };
        _langCombo = new ComboBox { Location = new Point(770, 91), Size = new Size(80, 24), DropDownStyle = ComboBoxStyle.DropDownList };
        _langCombo.Items.AddRange(new object[] { "中文", "English" });
        _langCombo.SelectedIndex = 0;
        _langCombo.SelectedIndexChanged += (_, _) => { Lang.Set(_langCombo.SelectedIndex == 1 ? "en" : "zh"); ApplyLanguage(); SaveSettings(); };

        _pathGroup = new GroupBox { Location = new Point(12, 12), Size = new Size(856, 116) };
        _gameDirLabel = new Label { Location = new Point(24, 33), AutoSize = true };
        _pathGroup.Controls.Add(_gameDirLabel);
        _pathGroup.Controls.Add(_gameDirBox);
        _browseBtn = new Button { Location = new Point(770, 29), Size = new Size(84, 26) };
        _browseBtn.Click += (_, _) => BrowseGameDir();
        _pathGroup.Controls.Add(_browseBtn);
        _leafLabel = new Label { Location = new Point(24, 69), AutoSize = true };
        _pathGroup.Controls.Add(_leafLabel);
        _pathGroup.Controls.Add(_leafBox);
        _detectBtn = new Button { Location = new Point(770, 65), Size = new Size(84, 26) };
        _detectBtn.Click += (_, _) => DetectUserDataDir();
        _pathGroup.Controls.Add(_detectBtn);
        _pathGroup.Controls.Add(_pathStatusLabel);
        _pathGroup.Controls.Add(_langCombo);

        _modList = new ListView
        {
            Location = new Point(24, 26),
            Size = new Size(828, 190),
            View = View.Details,
            FullRowSelect = true,
            GridLines = false,
            HideSelection = false
        };
        _modList.Columns.Add("MOD 名称", 220);
        _modList.Columns.Add("mod-game", 78);
        _modList.Columns.Add("BIG 数", 65);
        _modList.Columns.Add("总大小", 95);
        _modList.Columns.Add("skudef 文件", 250);
        _modList.DoubleClick += (_, _) => LaunchSelectedMod();

        _hintLabel = new Label { Location = new Point(560, 234), Size = new Size(290, 26), ForeColor = Color.DimGray, TextAlign = ContentAlignment.MiddleLeft };

        _modGroup = new GroupBox { Location = new Point(12, 138), Size = new Size(856, 380) };
        _modGroup.Controls.Add(_modList);
        _launchBtn = new Button { Location = new Point(24, 228), Size = new Size(150, 32), BackColor = Color.SteelBlue, ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
        _launchBtn.Click += (_, _) => LaunchSelectedMod();
        _modGroup.Controls.Add(_launchBtn);
        _uiBtn = new Button { Location = new Point(184, 228), Size = new Size(118, 32) };
        _uiBtn.Click += (_, _) => LaunchControlPanel();
        _modGroup.Controls.Add(_uiBtn);
        _openBtn = new Button { Location = new Point(312, 228), Size = new Size(125, 32) };
        _openBtn.Click += (_, _) => OpenFolder(GameModsDir);
        _modGroup.Controls.Add(_openBtn);
        _refreshBtn = new Button { Location = new Point(447, 228), Size = new Size(80, 32) };
        _refreshBtn.Click += (_, _) => RefreshAll();
        _modGroup.Controls.Add(_refreshBtn);
        _modGroup.Controls.Add(_hintLabel);

        _vanillaBtn = new Button { Location = new Point(24, 264), Size = new Size(130, 30) };
        _vanillaBtn.Click += (_, _) => LaunchVanilla(false);
        _modGroup.Controls.Add(_vanillaBtn);
        _kwBtn = new Button { Location = new Point(164, 264), Size = new Size(130, 30) };
        _kwBtn.Click += (_, _) => LaunchVanilla(true);
        _modGroup.Controls.Add(_kwBtn);
        _resLabel = new Label { Location = new Point(310, 270), AutoSize = true };
        _modGroup.Controls.Add(_resLabel);
        _resCombo = new ComboBox { Location = new Point(372, 265), Size = new Size(170, 26), DropDownStyle = ComboBoxStyle.DropDownList };
        _resCombo.Items.AddRange(new object[]
        {
            "保持当前", "1280 x 720", "1600 x 900", "1920 x 1080", "2560 x 1440", "3840 x 2160"
        });
        _resCombo.SelectedIndex = 0;
        _resCombo.SelectedIndexChanged += (_, _) => SaveSettings();
        _modGroup.Controls.Add(_resCombo);
        _resHintLabel = new Label { Location = new Point(554, 270), Size = new Size(290, 24), ForeColor = Color.DimGray };
        _modGroup.Controls.Add(_resHintLabel);

        _windowedCheck = new CheckBox
        {
            Location = new Point(24, 302),
            Size = new Size(820, 24),
            AutoSize = true,
            Checked = true
        };
        _windowedCheck.CheckedChanged += (_, _) => SaveSettings();
        _modGroup.Controls.Add(_windowedCheck);

        _mcvHotkeyCheck = new CheckBox
        {
            Location = new Point(24, 330),
            Size = new Size(820, 42),
            AutoSize = false,
            Checked = true
        };
        _mcvHotkeyCheck.CheckedChanged += (_, _) => SaveSettings();
        _modGroup.Controls.Add(_mcvHotkeyCheck);

        _mapStatusLabel = new Label { Location = new Point(24, 52), Size = new Size(830, 22), AutoEllipsis = true };
        _mapRoamingCheck = new CheckBox { Location = new Point(24, 80), Size = new Size(470, 24), AutoSize = true };
        _enableMapButton = new Button { Location = new Point(600, 78), Size = new Size(128, 32) };
        _enableMapButton.Click += (_, _) => ToggleMapping(true);
        _disableMapButton = new Button { Location = new Point(730, 78), Size = new Size(128, 32) };
        _disableMapButton.Click += (_, _) => ToggleMapping(false);

        _mapGroup = new GroupBox { Location = new Point(12, 528), Size = new Size(856, 138) };
        _mapHintLabel = new Label { Location = new Point(24, 24), Size = new Size(830, 24), ForeColor = Color.DimGray };
        _mapGroup.Controls.Add(_mapHintLabel);
        _mapGroup.Controls.Add(_mapStatusLabel);
        _mapGroup.Controls.Add(_mapRoamingCheck);
        _mapGroup.Controls.Add(_enableMapButton);
        _mapGroup.Controls.Add(_disableMapButton);

        _logBox = new TextBox
        {
            Location = new Point(24, 24),
            Size = new Size(828, 56),
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BackColor = SystemColors.ControlLightLight
        };
        _logGroup = new GroupBox { Location = new Point(12, 676), Size = new Size(856, 94) };
        _logGroup.Controls.Add(_logBox);

        Controls.Add(_pathGroup);
        Controls.Add(_modGroup);
        Controls.Add(_mapGroup);
        Controls.Add(_logGroup);

        FormClosing += (_, _) => { SaveSettings(); WindowBorderless.Shutdown(); };
        InitPaths();
        LoadSettings();
        ApplyLanguage();
        RefreshAll();
        AppendLog(Lang.T("initLeaf"));
        AppendLog(Lang.T("initReady"));
        AppendLog(_windowedCheck.Checked ? Lang.T("initBorderlessOn") : Lang.T("initBorderlessOff"));
        AppendLog(_mcvHotkeyCheck.Checked ? Lang.T("initHotkeyOn") : Lang.T("initHotkeyOff"));
    }

    private void ApplyLanguage()
    {
        Text = Lang.T("title");
        _pathGroup.Text = Lang.T("paths");
        _gameDirLabel.Text = Lang.T("gameDir");
        _browseBtn.Text = Lang.T("browse");
        _leafLabel.Text = Lang.T("userData");
        _detectBtn.Text = Lang.T("detect");

        _modGroup.Text = Lang.T("modGroup");
        _modList.Columns[0].Text = Lang.T("colName");
        _modList.Columns[2].Text = Lang.T("colBigs");
        _modList.Columns[3].Text = Lang.T("colSize");
        _modList.Columns[4].Text = Lang.T("colSku");
        _launchBtn.Text = Lang.T("launchMod");
        _uiBtn.Text = Lang.T("uiPanel");
        _openBtn.Text = Lang.T("openMods");
        _refreshBtn.Text = Lang.T("refresh");
        _vanillaBtn.Text = Lang.T("launchVanilla");
        _kwBtn.Text = Lang.T("launchKW");
        _resLabel.Text = Lang.T("resolution");
        _resCombo.Items[0] = Lang.T("resKeep");
        _resCombo.SelectedIndex = _resCombo.SelectedIndex < 0 ? 0 : _resCombo.SelectedIndex;
        _resHintLabel.Text = Lang.T("resHint");
        _windowedCheck.Text = Lang.T("borderless");
        _mcvHotkeyCheck.Text = Lang.T("mcvHotkey");

        _mapGroup.Text = Lang.T("mapGroup");
        _mapHintLabel.Text = Lang.T("mapHint");
        _mapRoamingCheck.Text = Lang.T("mapRoaming");
        _enableMapButton.Text = Lang.T("enableMap");
        _disableMapButton.Text = Lang.T("disableMap");
        _logGroup.Text = Lang.T("logGroup");
        RefreshStatusLabels();
    }

    private static string SettingsFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "CnC3ModLoader", "settings.ini");

    private void LoadSettings()
    {
        try
        {
            if (!File.Exists(SettingsFile)) return;
            foreach (var line in File.ReadAllLines(SettingsFile))
            {
                if (line.StartsWith("Borderless=", StringComparison.OrdinalIgnoreCase))
                    _windowedCheck.Checked = line.Substring("Borderless=".Length).Trim() == "1";
                else if (line.StartsWith("McvHotkey=", StringComparison.OrdinalIgnoreCase))
                    _mcvHotkeyCheck.Checked = line.Substring("McvHotkey=".Length).Trim() == "1";
                else if (line.StartsWith("GameDir=", StringComparison.OrdinalIgnoreCase))
                {
                    string val = line.Substring("GameDir=".Length).Trim();
                    if (!string.IsNullOrWhiteSpace(val)) _gameDirBox.Text = val;
                }
                else if (line.StartsWith("Resolution=", StringComparison.OrdinalIgnoreCase))
                {
                    string val = line.Substring("Resolution=".Length).Trim();
                    int idx = _resCombo.Items.IndexOf(val);
                    if (idx >= 0) _resCombo.SelectedIndex = idx;
                    else if (val == "Keep current" || val == "保持当前") _resCombo.SelectedIndex = 0;
                }
                else if (line.StartsWith("Lang=", StringComparison.OrdinalIgnoreCase))
                {
                    string val = line.Substring("Lang=".Length).Trim();
                    Lang.Set(val);
                    _langCombo.SelectedIndex = val == "en" ? 1 : 0;
                }
            }
        }
        catch { /* 设置读取失败时保持默认 */ }
    }

    private void SaveSettings()
    {
        try
        {
            string? dir = Path.GetDirectoryName(SettingsFile);
            if (dir != null) Directory.CreateDirectory(dir);
            string res = _resCombo.SelectedIndex <= 0
                ? (Lang.Current == "en" ? "Keep current" : "保持当前")
                : _resCombo.SelectedItem?.ToString() ?? "Keep current";
            File.WriteAllText(SettingsFile,
                "Borderless=" + (_windowedCheck.Checked ? "1" : "0") + "\n" +
                "McvHotkey=" + (_mcvHotkeyCheck.Checked ? "1" : "0") + "\n" +
                "GameDir=" + GameDir + "\n" +
                "Resolution=" + res + "\n" +
                "Lang=" + Lang.Current + "\n");
        }
        catch { /* 设置保存失败不影响主功能 */ }
    }

    private static string DetectGameDir()
    {
        string? custom = Environment.GetEnvironmentVariable("CNC3_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(custom) && File.Exists(Path.Combine(custom.Trim(), "CNC3.exe")))
            return custom.Trim();

        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
            using var key = baseKey.OpenSubKey(@"SOFTWARE\Electronic Arts\Electronic Arts\Command and Conquer 3");
            if (key != null)
            {
                foreach (string name in new[] { "InstallDir", "InstallPath", "GameDir", "Path" })
                {
                    string? val = key.GetValue(name) as string;
                    if (!string.IsNullOrWhiteSpace(val) && File.Exists(Path.Combine(val.Trim(), "CNC3.exe")))
                        return val.Trim();
                }
            }
        }
        catch { }

        var candidates = new List<string>
        {
            @"C:\Program Files (x86)\Electronic Arts\Command & Conquer 3",
            @"C:\Program Files\Electronic Arts\Command & Conquer 3",
            @"C:\Program Files (x86)\Command & Conquer 3",
            @"C:\Program Files\Command & Conquer 3"
        };
        try
        {
            foreach (string drive in Directory.GetLogicalDrives())
            {
                string root = drive.TrimEnd('\\');
                candidates.Add(root + @"\Command & Conquer 3");
                candidates.Add(root + @"\Games\Command & Conquer 3");
                candidates.Add(root + @"\RedAlert\Command & Conquer 3");
            }
        }
        catch { }

        foreach (string dir in candidates)
            if (File.Exists(Path.Combine(dir, "CNC3.exe"))) return dir;

        return "";
    }

    private void InitPaths()
    {
        _gameDirBox.Text = DetectGameDir();
        _leafBox.Items.Clear();
        _leafBox.Items.Add(DefaultLeaf);
        _leafBox.Items.Add(KanesWrathLeaf);
        string? regLeaf = ReadRegistryLeaf("Command and Conquer 3");
        if (!string.IsNullOrWhiteSpace(regLeaf) &&
            !string.Equals(regLeaf, DefaultLeaf, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(regLeaf, KanesWrathLeaf, StringComparison.OrdinalIgnoreCase))
        {
            _leafBox.Items.Add(regLeaf);
        }
        _leafBox.SelectedItem = DefaultLeaf;
        _leafBox.SelectedIndexChanged += (_, _) => RefreshAll();
        _gameDirBox.TextChanged += (_, _) => RefreshAll();
    }

    private static string? ReadRegistryLeaf(string gameName)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
            using var key = baseKey.OpenSubKey(@"SOFTWARE\Electronic Arts\Electronic Arts\" + gameName);
            return key?.GetValue("UserDataLeafName") as string;
        }
        catch { return null; }
    }

    private void BrowseGameDir()
    {
        using var dlg = new FolderBrowserDialog { Description = Lang.T("gameDir"), SelectedPath = GameDir };
        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            _gameDirBox.Text = dlg.SelectedPath;
            RefreshAll();
        }
    }

    private void DetectUserDataDir()
    {
        bool isKanesWrathExe = File.Exists(Path.Combine(GameDir, "cnc3ep1.exe")) && !File.Exists(GameExe);
        string target = isKanesWrathExe ? KanesWrathLeaf : DefaultLeaf;
        _leafBox.SelectedItem = target;
        RefreshAll();
        AppendLog($"{(isKanesWrathExe ? "cnc3ep1.exe" : "CNC3.exe")} -> {target}");
    }

    private void RefreshAll()
    {
        bool exeOk = File.Exists(GameExe);
        var mods = ModScanner.Scan(GameDir, GameModsDir);
        _pathStatusLabel.Text = Lang.T("pathStatus", exeOk ? Lang.T("found") : Lang.T("missing"), mods.Count, CModsDir);

        _modList.BeginUpdate();
        _modList.Items.Clear();
        foreach (var m in mods)
        {
            var item = new ListViewItem(m.DisplayName) { Tag = m };
            item.SubItems.Add(m.ModGameVersion);
            item.SubItems.Add(m.BigCount.ToString());
            item.SubItems.Add(m.SizeText);
            item.SubItems.Add(m.SkuDefName);
            _modList.Items.Add(item);
        }
        _modList.EndUpdate();

        _hintLabel.Text = mods.Count == 0 && Directory.Exists(GameModsDir) ? Lang.T("noSkudef") : "";
        _kwBtn.Enabled = File.Exists(Path.Combine(GameDir, "cnc3ep1.exe"));
        RefreshStatusLabels();
    }

    private void RefreshStatusLabels()
    {
        bool cLinked = JunctionManager.IsJunction(CModsDir);
        bool roamingLinked = JunctionManager.IsJunction(CRoamingMapsDir);
        string left = cLinked ? Lang.T("mapEnabled", JunctionManager.GetLinkTarget(CModsDir) ?? "") : Lang.T("mapDisabled");
        string right = roamingLinked ? Lang.T("mapRoamingOn") : "";
        _mapStatusLabel.Text = Lang.T("mapStatus", left, right);
        _enableMapButton.Enabled = !cLinked;
        _disableMapButton.Enabled = cLinked || roamingLinked;
    }

    private bool EnsureGameExe()
    {
        if (File.Exists(GameExe)) return true;
        MessageBox.Show(this, Lang.T("errExe", GameExe), Lang.T("errTitle"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        return false;
    }

    private void LaunchSelectedMod()
    {
        if (!EnsureGameExe()) return;
        if (_modList.SelectedItems.Count == 0)
        {
            MessageBox.Show(this, Lang.T("errSelectMod"), Lang.T("hintTitle"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (_modList.SelectedItems[0].Tag is not ModEntry mod) return;
        if (!File.Exists(mod.SkuDefPath))
        {
            MessageBox.Show(this, Lang.T("errSku", mod.SkuDefPath), Lang.T("errTitle2"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        try
        {
            ApplyResolution(DefaultLeaf);
            var psi = new ProcessStartInfo(GameExe)
            {
                WorkingDirectory = GameDir,
                UseShellExecute = false
            };
            if (_windowedCheck.Checked)
                psi.ArgumentList.Add("-win");
            psi.ArgumentList.Add("-modconfig");
            psi.ArgumentList.Add(mod.SkuDefPath);
            var game = Process.Start(psi);
            AppendLog(Lang.T("launchLog", mod.DisplayName, mod.SkuDefName,
                _windowedCheck.Checked ? Lang.T("borderlessTag") : ""));
            if (_mcvHotkeyCheck.Checked && game != null)
                _ = StartMcvHotkeyAsync(game);
            if (_windowedCheck.Checked)
                WindowBorderless.ApplyAsync(AppendLog);
        }
        catch (Exception ex)
        {
            AppendLog(Lang.T("launchFail", ex.Message));
            MessageBox.Show(this, Lang.T("launchFail", ex.Message), Lang.T("errTitle2"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ApplyResolution(string leaf)
    {
        if (_resCombo.SelectedIndex <= 0) return;
        string sel = _resCombo.SelectedItem?.ToString() ?? "";
        string[] parts = sel.Split(new[] { 'x', 'X' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2 ||
            !int.TryParse(parts[0].Trim(), out int w) ||
            !int.TryParse(parts[1].Trim(), out int h))
            return;

        string profiles = Path.Combine(UserRoaming, leaf, "Profiles");
        if (!Directory.Exists(profiles))
        {
            AppendLog(Lang.T("resNoProfiles", profiles));
            return;
        }
        int changed = 0;
        foreach (string file in Directory.GetFiles(profiles, "Options.ini", SearchOption.AllDirectories))
        {
            try
            {
                string[] lines = File.ReadAllLines(file);
                bool found = false;
                for (int i = 0; i < lines.Length; i++)
                {
                    string t = lines[i].TrimStart();
                    if (t.StartsWith("Resolution", StringComparison.OrdinalIgnoreCase) && t.Contains("="))
                    {
                        lines[i] = $"Resolution = {w} {h}";
                        found = true;
                        break;
                    }
                }
                if (!found) lines = lines.Concat(new[] { $"Resolution = {w} {h}" }).ToArray();
                File.WriteAllLines(file, lines);
                changed++;
            }
            catch (Exception ex)
            {
                AppendLog(Lang.T("resWriteFail", file, ex.Message));
            }
        }
        AppendLog(Lang.T("resOk", leaf, w, h, changed));
    }

    private void LaunchVanilla(bool kanesWrath)
    {
        string exe = kanesWrath ? Path.Combine(GameDir, "cnc3ep1.exe") : GameExe;
        if (!File.Exists(exe))
        {
            MessageBox.Show(this, Lang.T("errExe", exe), Lang.T("errTitle"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        try
        {
            ApplyResolution(kanesWrath ? KanesWrathLeaf : DefaultLeaf);
            var psi = new ProcessStartInfo(exe)
            {
                WorkingDirectory = GameDir,
                UseShellExecute = false
            };
            if (_windowedCheck.Checked)
                psi.ArgumentList.Add("-win");
            var game = Process.Start(psi);
            AppendLog(Lang.T("launchVanillaLog",
                kanesWrath ? Lang.T("vanillaKW") : Lang.T("vanillaCnc3"),
                _windowedCheck.Checked ? Lang.T("borderlessTag") : ""));
            if (_windowedCheck.Checked)
                WindowBorderless.ApplyAsync(AppendLog);
            if (!kanesWrath && _mcvHotkeyCheck.Checked && game != null)
                _ = StartMcvHotkeyAsync(game);
            else if (kanesWrath && _mcvHotkeyCheck.Checked)
                AppendLog(Lang.T("mcvKwSkip"));
        }
        catch (Exception ex)
        {
            AppendLog(Lang.T("launchFail", ex.Message));
            MessageBox.Show(this, Lang.T("launchFail", ex.Message), Lang.T("errTitle2"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static async Task<int?> WaitForGameDataPidAsync(Process launcher)
    {
        DateTime started = launcher.StartTime.AddSeconds(-2);
        for (int i = 0; i < 120; i++)
        {
            try
            {
                foreach (var p in Process.GetProcessesByName("cnc3game.dat"))
                {
                    try { if (p.StartTime >= started) return p.Id; }
                    catch { }
                    finally { p.Dispose(); }
                }
            }
            catch { }
            await Task.Delay(250);
        }
        return null;
    }

    private async Task StartMcvHotkeyAsync(Process launcher)
    {
        try
        {
            int? pid = await WaitForGameDataPidAsync(launcher);
            if (pid == null)
            {
                AppendLog(Lang.T("mcvWaitTimeout"));
                return;
            }
            var injector = new McvHotkeyInjector(AppendLog);
            _mcvInjector = injector;
            injector.Install(pid.Value);
            AppendLog(Lang.T("mcvReady"));
        }
        catch (Exception ex)
        {
            AppendLog(Lang.T("mcvFail", ex.Message));
        }
    }

    private void LaunchControlPanel()
    {
        if (!EnsureGameExe()) return;
        try
        {
            var psi = new ProcessStartInfo(GameExe)
            {
                WorkingDirectory = GameDir,
                Arguments = "-ui",
                UseShellExecute = false
            };
            Process.Start(psi);
            AppendLog(Lang.T("launchUiLog"));
        }
        catch (Exception ex)
        {
            AppendLog(Lang.T("launchFailUi", ex.Message));
            MessageBox.Show(this, Lang.T("launchFail", ex.Message), Lang.T("errTitle2"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static void OpenFolder(string path)
    {
        if (!Directory.Exists(path)) return;
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    private bool GameIsRunning()
    {
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                var n = p.ProcessName;
                if (string.Equals(n, "CNC3", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(n, "cnc3ep1", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            catch { }
        }
        return false;
    }

    private void ToggleMapping(bool enable)
    {
        if (GameIsRunning())
        {
            MessageBox.Show(this, Lang.T("runningWarn"), Lang.T("runningTitle"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (enable)
        {
            var r1 = JunctionManager.CreateJunction(CModsDir, GameModsDir);
            AppendLog(r1.Message);
            if (!r1.Ok)
            {
                MessageBox.Show(this, r1.Message, Lang.T("mapFail"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                RefreshAll();
                return;
            }

            if (_mapRoamingCheck.Checked)
            {
                if (!Directory.Exists(GameMapsDir))
                {
                    try { Directory.CreateDirectory(GameMapsDir); }
                    catch (Exception ex) { AppendLog("Maps: " + ex.Message); }
                }
                var r2 = JunctionManager.CreateJunction(CRoamingMapsDir, GameMapsDir);
                AppendLog(r2.Message);
                if (!r2.Ok) MessageBox.Show(this, r2.Message, Lang.T("mapRoamingFail"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
        else
        {
            if (JunctionManager.IsJunction(CRoamingMapsDir))
            {
                var r2 = JunctionManager.RemoveJunction(CRoamingMapsDir, GameMapsDir);
                AppendLog(r2.Message);
                if (!r2.Ok) MessageBox.Show(this, r2.Message, Lang.T("mapDisableRoamingFail"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            if (JunctionManager.IsJunction(CModsDir))
            {
                var r1 = JunctionManager.RemoveJunction(CModsDir, GameModsDir);
                AppendLog(r1.Message);
                if (!r1.Ok) MessageBox.Show(this, r1.Message, Lang.T("mapDisableFail"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        RefreshAll();
    }

    private void AppendLog(string message)
    {
        string line = $"[{DateTime.Now:HH:mm:ss}] {message}";
        if (_logBox.IsHandleCreated && _logBox.InvokeRequired)
            _logBox.BeginInvoke(new Action(() => _logBox.AppendText(line + Environment.NewLine)));
        else
            _logBox.AppendText(line + Environment.NewLine);
        try
        {
            string? dir = Path.GetDirectoryName(SettingsFile);
            if (dir != null) Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir!, "loader.log"), line + Environment.NewLine);
        }
        catch { /* 日志落盘失败不影响主功能 */ }
    }
}
