using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace TitanEditor
{
    internal sealed class EditorConfig
    {
        public readonly Dictionary<string, string> Main = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, string> Buttons = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, string> Latests = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public static readonly string[] Groups = { "1", "2", "3" };
        public static readonly string[] Slots = { "L11", "L21", "L12", "L22", "L13", "L23" };

        public static string SlotKey(string group, string slot)
        {
            return "P" + group + "." + slot;
        }

        public bool P2Visible
        {
            get { return GetBool(Main, "P2Visible", false); }
            set { Main["P2Visible"] = value ? "1" : "0"; }
        }

        public bool P3Visible
        {
            get { return GetBool(Main, "P3Visible", false); }
            set { Main["P3Visible"] = value ? "1" : "0"; }
        }

        public bool ClearCache
        {
            get { return GetBool(Main, "ClearCache", true); }
            set { Main["ClearCache"] = value ? "1" : "0"; }
        }

        private static bool GetBool(Dictionary<string, string> d, string key, bool fallback)
        {
            string v;
            if (!d.TryGetValue(key, out v)) return fallback;
            v = (v ?? "").Trim();
            return v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase);
        }

        public void EnsureDefaults()
        {
            if (!Main.ContainsKey("P2Visible")) Main["P2Visible"] = "0";
            if (!Main.ContainsKey("P3Visible")) Main["P3Visible"] = "0";
            if (!Main.ContainsKey("Fanart")) Main["Fanart"] = "1";
            if (!Main.ContainsKey("Background")) Main["Background"] = "2";
            if (!Main.ContainsKey("ClearCache")) Main["ClearCache"] = "1";
            foreach (string g in Groups)
                foreach (string s in Slots)
                {
                    string k = SlotKey(g, s);
                    if (!Buttons.ContainsKey(k) || string.IsNullOrWhiteSpace(Buttons[k])) Buttons[k] = "Dummy";
                    if (!Latests.ContainsKey(k) || string.IsNullOrWhiteSpace(Latests[k])) Latests[k] = "0";
                }
        }

        public string Button(string group, string slot)
        {
            string v;
            return Buttons.TryGetValue(SlotKey(group, slot), out v) ? v.Trim() : "Dummy";
        }

        public bool Latest(string group, string slot)
        {
            string v;
            if (!Latests.TryGetValue(SlotKey(group, slot), out v)) return false;
            v = (v ?? "").Trim();
            return v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase);
        }

        public static EditorConfig Load(string iniPath)
        {
            EditorConfig c = new EditorConfig();
            if (!File.Exists(iniPath)) { c.EnsureDefaults(); return c; }
            string section = "";
            foreach (string raw in File.ReadAllLines(iniPath, Encoding.UTF8))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith(";") || line.StartsWith("#")) continue;
                if (line.StartsWith("[") && line.EndsWith("]"))
                {
                    section = line.Substring(1, line.Length - 2).Trim();
                    continue;
                }
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string key = line.Substring(0, eq).Trim();
                string val = line.Substring(eq + 1).Trim();
                if (section.Equals("Main", StringComparison.OrdinalIgnoreCase)) c.Main[key] = val;
                else if (section.Equals("Buttons", StringComparison.OrdinalIgnoreCase)) c.Buttons[key] = val;
                else if (section.Equals("Latests", StringComparison.OrdinalIgnoreCase)) c.Latests[key] = val;
            }
            c.EnsureDefaults();
            return c;
        }

        public void Save(string iniPath)
        {
            EnsureDefaults();
            StringBuilder sb = new StringBuilder();
            sb.Append("[Main]\r\n");
            foreach (string k in new[] { "P2Visible", "P3Visible", "Fanart", "Background", "ClearCache" })
            {
                string v;
                if (!Main.TryGetValue(k, out v)) v = "";
                sb.Append(k).Append("=").Append(v).Append("\r\n");
            }
            sb.Append("[Buttons]\r\n");
            foreach (string g in Groups)
                foreach (string s in Slots)
                {
                    string k = SlotKey(g, s);
                    sb.Append(k).Append("=").Append(Button(g, s)).Append("\r\n");
                }
            sb.Append("[Latests]\r\n");
            foreach (string g in Groups)
                foreach (string s in Slots)
                {
                    string k = SlotKey(g, s);
                    sb.Append(k).Append("=").Append(Latest(g, s) ? "1" : "0").Append("\r\n");
                }
            File.WriteAllText(iniPath, sb.ToString(), new UTF8Encoding(false));
        }
    }

    internal sealed class SkinAssets
    {
        public readonly string SkinDir;
        private readonly Dictionary<string, HashSet<string>> _dirFiles = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, List<string>> SlotOptions = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        public SkinAssets(string skinDir)
        {
            SkinDir = skinDir;
            foreach (string dir in new[] { "BasicHome.Buttons", "BasicHome.Background", "BasicHome.Fanart", "BasicHome.Latest" })
            {
                HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                string path = Path.Combine(skinDir, dir);
                if (Directory.Exists(path))
                    foreach (string f in Directory.GetFiles(path, "*.xml"))
                        set.Add(Path.GetFileName(f));
                _dirFiles[dir] = set;
            }
            foreach (string g in EditorConfig.Groups)
                foreach (string s in EditorConfig.Slots)
                {
                    List<string> opts = new List<string>();
                    opts.Add("Dummy");
                    string prefix = "P" + g + "." + s + ".";
                    HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (string f in _dirFiles["BasicHome.Buttons"])
                    {
                        if (f.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && f.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                        {
                            string suffix = f.Substring(prefix.Length, f.Length - prefix.Length - 4);
                            if (!suffix.Equals("Dummy", StringComparison.OrdinalIgnoreCase)) names.Add(suffix);
                        }
                    }
                    List<string> sorted = new List<string>();
                    foreach (string suffix in names)
                    {
                        string file = prefix + suffix + ".xml";
                        if (_dirFiles["BasicHome.Background"].Contains(file) && _dirFiles["BasicHome.Fanart"].Contains(file))
                            sorted.Add(suffix);
                    }
                    sorted.Sort(StringComparer.OrdinalIgnoreCase);
                    opts.AddRange(sorted);
                    SlotOptions[EditorConfig.SlotKey(g, s)] = opts;
                }
        }

        private bool Has(string dir, string group, string slot, string type)
        {
            string file = "P" + group + "." + slot + "." + type + ".xml";
            HashSet<string> set;
            return _dirFiles.TryGetValue(dir, out set) && set.Contains(file);
        }

        public bool HasButton(string group, string slot, string type)
        {
            return type.Equals("Dummy", StringComparison.OrdinalIgnoreCase) || Has("BasicHome.Buttons", group, slot, type);
        }

        public bool HasLatest(string group, string slot, string type)
        {
            return !type.Equals("Dummy", StringComparison.OrdinalIgnoreCase) && Has("BasicHome.Latest", group, slot, type);
        }

        public bool HasBackgroundFiles(string group, string slot, string type)
        {
            return Has("BasicHome.Background", group, slot, type) && Has("BasicHome.Fanart", group, slot, type);
        }
    }

    internal sealed class TitanBasicHome
    {
        private readonly SkinAssets _assets;
        private readonly string _editorDir;
        private readonly string _skinDir;
        private readonly string _xmlPath;

        public TitanBasicHome(string skinDir, SkinAssets assets)
        {
            _skinDir = skinDir;
            _assets = assets;
            _editorDir = Path.Combine(skinDir, "BasicHome.Editor");
            _xmlPath = Path.Combine(skinDir, "BasicHome.xml");
        }

        public string Apply(EditorConfig cfg)
        {
            cfg.EnsureDefaults();
            string xml = File.ReadAllText(_xmlPath, Encoding.UTF8);
            string nl = xml.Contains("\r\n") ? "\r\n" : "\n";
            bool bom = HasBom(_xmlPath);
            string[] lines = Regex.Split(xml.Replace("\r\n", "\n"), "\n");
            List<string> output = new List<string>();
            bool p2 = cfg.P2Visible;
            bool p3 = cfg.P3Visible;

            List<string> activeDefines = BuildDefines(p2, p3);
            int firstDefine = -1, lastDefine = -1;
            for (int i = 0; i < lines.Length; i++)
            {
                string t = lines[i].TrimStart();
                if (t.StartsWith("<define>#P", StringComparison.Ordinal) && t.Contains("ToLeft:") || (t.StartsWith("<define>#P", StringComparison.Ordinal) && t.Contains("ToRight:")))
                {
                    if (firstDefine < 0) firstDefine = i;
                    lastDefine = i;
                }
            }

            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (i >= firstDefine && firstDefine >= 0 && i <= lastDefine)
                {
                    if (i == firstDefine) output.AddRange(activeDefines);
                    continue;
                }
                Match m = Regex.Match(line, @"P([123])\.(L(?:11|21|12|22|13|23))");
                if (m.Success && IsEditableInclude(line))
                {
                    string g = m.Groups[1].Value;
                    string s = m.Groups[2].Value;
                    output.Add(TransformIncludeLine(line, g, s, cfg));
                }
                else
                {
                    output.Add(line);
                }
            }
            // Regex.Split adds a trailing empty element when the file ends with a newline.
            string result = string.Join(nl, output.ToArray());
            if (bom)
                File.WriteAllText(_xmlPath, result, new UTF8Encoding(true));
            else
                File.WriteAllText(_xmlPath, result, new UTF8Encoding(false));
            if (cfg.ClearCache) ClearCache();
            return result;
        }

        private bool HasBom(string path)
        {
            byte[] b = File.ReadAllBytes(path);
            return b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF;
        }

        private static List<string> BuildDefines(bool p2, bool p3)
        {
            List<string> list = new List<string>();
            if (!p2 && !p3)
            {
                AddDefines(list, "1", 6, 7, 2, 3);
            }
            else if (p2 && !p3)
            {
                AddDefines(list, "1", 600, 700, 200, 300);
                AddDefines(list, "2", 6, 7, 2, 3);
            }
            else if (!p2 && p3)
            {
                AddDefines(list, "1", 650, 750, 250, 350);
                AddDefines(list, "3", 6, 7, 2, 3);
            }
            else
            {
                AddDefines(list, "1", 650, 750, 200, 300);
                AddDefines(list, "2", 6, 7, 250, 350);
                AddDefines(list, "3", 600, 700, 2, 3);
            }
            return list;
        }

        private static void AddDefines(List<string> list, string g, int l11, int l21, int l13Right, int l23Right)
        {
            list.Add("  <define>#P" + g + "L11ToLeft:" + l11 + "</define>");
            list.Add("  <define>#P" + g + "L21ToLeft:" + l21 + "</define>");
            list.Add("  <define>#P" + g + "L13ToRight:" + l13Right + "</define>");
            list.Add("  <define>#P" + g + "L23ToRight:" + l23Right + "</define>");
        }

        private static bool IsEditableInclude(string line)
        {
            return line.Contains("BasicHome.Buttons\\") || line.Contains("BasicHome.Background\\") ||
                   line.Contains("BasicHome.Fanart\\") || line.Contains("BasicHome.Latest\\") ||
                   line.Contains("[button]") || line.Contains("[background]") || line.Contains("[fanart]") || line.Contains("[latest]");
        }

        private string TransformIncludeLine(string line, string group, string slot, EditorConfig cfg)
        {
            string lead = Regex.Match(line, @"^\s*").Value;
            string trail = Regex.Match(line, @"\s*$").Value;
            if (trail == lead && line.Trim().Length == 0) trail = "";
            string type = cfg.Button(group, slot);
            bool groupVisible = group == "1" || (group == "2" && cfg.P2Visible) || (group == "3" && cfg.P3Visible);
            bool active = groupVisible && !type.Equals("Dummy", StringComparison.OrdinalIgnoreCase);
            string blank = "[P" + group + "." + slot + ".Blank].xml";
            string file = active ? ("P" + group + "." + slot + "." + type + ".xml") : blank;

            if (line.Contains("BasicHome.Background\\") || line.Contains("[background]"))
            {
                return lead + "<!--[background]include condition=\"#(eq(#skin.basichome.background,'default'))\">BasicHome.Background\\" + file + "</include[background]-->" + trail;
            }
            if (line.Contains("BasicHome.Fanart\\") || line.Contains("[fanart]"))
            {
                if (active)
                    return lead + "<include condition=\"#(eq(#skin.basichome.background,'FanartHandler'))\">BasicHome.Fanart\\" + file + "</include>" + trail;
                return lead + "<!--[fanart]include condition=\"#(eq(#skin.basichome.background,'FanartHandler'))\">BasicHome.Fanart\\" + file + "</include[fanart]-->" + trail;
            }
            if (line.Contains("BasicHome.Latest\\") || line.Contains("[latest]"))
            {
                bool latestOn = active && cfg.Latest(group, slot) && _assets.HasLatest(group, slot, type);
                string lfile = latestOn ? ("P" + group + "." + slot + "." + type + ".xml") : blank;
                if (latestOn)
                    return lead + "<include>BasicHome.Latest\\" + lfile + "</include>" + trail;
                return lead + "<!--[latest]include>BasicHome.Latest\\" + lfile + "</include[latest]-->" + trail;
            }
            if (line.Contains("BasicHome.Buttons\\") || line.Contains("[button]"))
            {
                if (active)
                    return lead + "<include>BasicHome.Buttons\\" + file + "</include>" + trail;
                return lead + "<!--[button]include>BasicHome.Buttons\\" + file + "</include[button]-->" + trail;
            }
            return line;
        }

        public string Validate(EditorConfig cfg)
        {
            List<string> errors = new List<string>();
            foreach (string g in EditorConfig.Groups)
                foreach (string s in EditorConfig.Slots)
                {
                    string type = cfg.Button(g, s);
                    if (type.Equals("Dummy", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!_assets.HasButton(g, s, type))
                        errors.Add("Button asset missing: P" + g + "." + s + "." + type + ".xml");
                    else if (!_assets.HasBackgroundFiles(g, s, type))
                        errors.Add("Background/fanart asset missing: P" + g + "." + s + "." + type + ".xml");
                    if (cfg.Latest(g, s) && !_assets.HasLatest(g, s, type))
                        errors.Add("Latest asset missing: P" + g + "." + s + "." + type + ".xml (disable Latest for this slot)");
                }
            if (errors.Count > 0) return string.Join("\n", errors.ToArray());
            return null;
        }

        public void Backup()
        {
            if (!File.Exists(_xmlPath)) return;
            string backup = Path.Combine(_editorDir, "BasicHome.xml.bak");
            File.Copy(_xmlPath, backup, true);
        }

        private void ClearCache()
        {
            try
            {
                // <client>/data/skin/Titan -> <client>/data/cache/Titan
                DirectoryInfo skin = new DirectoryInfo(_skinDir);
                if (skin.Parent == null || skin.Parent.Parent == null) return;
                string cache = Path.Combine(Path.Combine(skin.Parent.Parent.FullName, "cache"), skin.Name);
                if (Directory.Exists(cache)) Directory.Delete(cache, true);
            }
            catch { }
        }
    }

    internal sealed class SlotRow
    {
        public string Group;
        public string Slot;
        public ComboBox Combo;
        public CheckBox Latest;
        public Label Label;
    }

    internal sealed class EditorForm : Form
    {
        private readonly string _skinDir;
        private readonly string _iniPath;
        private readonly SkinAssets _assets;
        private readonly TitanBasicHome _skin;
        private EditorConfig _cfg;
        private readonly Dictionary<string, SlotRow> _rows = new Dictionary<string, SlotRow>(StringComparer.OrdinalIgnoreCase);
        private readonly CheckBox _chkP2;
        private readonly CheckBox _chkP3;
        private readonly CheckBox _chkClearCache;
        private readonly GroupBox _grp2;
        private readonly GroupBox _grp3;
        private readonly Label _status;
        private bool _loading;

        public EditorForm(string skinDir)
        {
            _skinDir = skinDir;
            _iniPath = Path.Combine(skinDir, "BasicHome.Editor", "TitanEditor.ini");
            _assets = new SkinAssets(skinDir);
            _skin = new TitanBasicHome(skinDir, _assets);
            _cfg = EditorConfig.Load(_iniPath);

            Text = "Titan BasicHome Editor";
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            ClientSize = new Size(980, 370);
            Font = new Font("Segoe UI", 9F);

            _chkP2 = new CheckBox { Text = "Show group 2", AutoSize = true, Location = new Point(20, 12) };
            _chkP3 = new CheckBox { Text = "Show group 3", AutoSize = true, Location = new Point(170, 12) };
            _chkClearCache = new CheckBox { Text = "Clear texture cache after apply", AutoSize = true, Location = new Point(320, 12) };
            Controls.Add(_chkP2); Controls.Add(_chkP3); Controls.Add(_chkClearCache);

            GroupBox g1 = BuildGroup("Group 1", "1", 20, 45, 310);
            _grp2 = BuildGroup("Group 2", "2", 335, 45, 310);
            _grp3 = BuildGroup("Group 3", "3", 650, 45, 310);
            Controls.Add(g1); Controls.Add(_grp2); Controls.Add(_grp3);

            Button apply = new Button { Text = "Apply to skin", Location = new Point(20, 300), Size = new Size(130, 30) };
            Button reload = new Button { Text = "Reload", Location = new Point(160, 300), Size = new Size(100, 30) };
            Button close = new Button { Text = "Close", Location = new Point(270, 300), Size = new Size(90, 30) };
            _status = new Label { AutoSize = false, Location = new Point(20, 340), Size = new Size(940, 24), ForeColor = Color.DimGray };
            Controls.Add(apply); Controls.Add(reload); Controls.Add(close); Controls.Add(_status);

            _chkP2.CheckedChanged += delegate { if (!_loading) { _grp2.Enabled = _chkP2.Checked; } };
            _chkP3.CheckedChanged += delegate { if (!_loading) { _grp3.Enabled = _chkP3.Checked; } };
            apply.Click += OnApply;
            reload.Click += delegate { LoadConfig(); SetStatus("Configuration reloaded."); };
            close.Click += delegate { Close(); };

            LoadConfig();
        }

        private GroupBox BuildGroup(string title, string group, int x, int y, int width)
        {
            GroupBox box = new GroupBox { Text = title, Location = new Point(x, y), Size = new Size(width, 240) };
            int rowY = 28;
            foreach (string slot in EditorConfig.Slots)
            {
                string key = EditorConfig.SlotKey(group, slot);
                Label lbl = new Label { Text = slot, Location = new Point(12, rowY + 4), Size = new Size(40, 20) };
                ComboBox combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(56, rowY), Size = new Size(165, 24) };
                CheckBox latest = new CheckBox { Text = "Latest", AutoSize = true, Location = new Point(230, rowY + 3) };
                SlotRow row = new SlotRow { Group = group, Slot = slot, Combo = combo, Latest = latest, Label = lbl };
                _rows[key] = row;
                box.Controls.Add(lbl); box.Controls.Add(combo); box.Controls.Add(latest);
                string g = group, s = slot;
                combo.SelectedIndexChanged += delegate { if (!_loading) UpdateLatestState(g, s); };
                rowY += 32;
            }
            return box;
        }

        private void LoadConfig()
        {
            _loading = true;
            try
            {
                _cfg = EditorConfig.Load(_iniPath);
                _chkP2.Checked = _cfg.P2Visible;
                _chkP3.Checked = _cfg.P3Visible;
                _chkClearCache.Checked = _cfg.ClearCache;
                _grp2.Enabled = _chkP2.Checked;
                _grp3.Enabled = _chkP3.Checked;
                foreach (string key in _rows.Keys.ToList())
                {
                    SlotRow row = _rows[key];
                    string current = _cfg.Button(row.Group, row.Slot);
                    List<string> opts = new List<string>(_assets.SlotOptions[key]);
                    if (!opts.Any(o => o.Equals(current, StringComparison.OrdinalIgnoreCase))) opts.Add(current);
                    row.Combo.Items.Clear();
                    foreach (string o in opts) row.Combo.Items.Add(o);
                    int idx = -1;
                    for (int i = 0; i < row.Combo.Items.Count; i++)
                        if (string.Equals(Convert.ToString(row.Combo.Items[i]), current, StringComparison.OrdinalIgnoreCase)) { idx = i; break; }
                    if (idx >= 0) row.Combo.SelectedIndex = idx;
                    row.Latest.Checked = _cfg.Latest(row.Group, row.Slot);
                    UpdateLatestState(row.Group, row.Slot);
                }
            }
            finally { _loading = false; }
        }

        private void UpdateLatestState(string group, string slot)
        {
            SlotRow row;
            if (!_rows.TryGetValue(EditorConfig.SlotKey(group, slot), out row)) return;
            string type = Convert.ToString(row.Combo.SelectedItem ?? "Dummy");
            bool supported = _assets.HasLatest(group, slot, type);
            if (!supported) row.Latest.Checked = false;
            row.Latest.Enabled = supported && !type.Equals("Dummy", StringComparison.OrdinalIgnoreCase);
        }

        private EditorConfig Collect()
        {
            EditorConfig c = new EditorConfig();
            foreach (KeyValuePair<string, string> kv in _cfg.Main) c.Main[kv.Key] = kv.Value;
            c.P2Visible = _chkP2.Checked;
            c.P3Visible = _chkP3.Checked;
            c.ClearCache = _chkClearCache.Checked;
            foreach (KeyValuePair<string, SlotRow> kv in _rows)
            {
                SlotRow row = kv.Value;
                c.Buttons[EditorConfig.SlotKey(row.Group, row.Slot)] = Convert.ToString(row.Combo.SelectedItem ?? "Dummy");
                c.Latests[EditorConfig.SlotKey(row.Group, row.Slot)] = row.Latest.Checked ? "1" : "0";
            }
            c.EnsureDefaults();
            return c;
        }

        private void OnApply(object sender, EventArgs e)
        {
            try
            {
                EditorConfig c = Collect();
                string err = _skin.Validate(c);
                if (err != null)
                {
                    MessageBox.Show(this, err, "Titan BasicHome Editor", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    SetStatus("Not applied: asset validation failed.");
                    return;
                }
                _skin.Backup();
                c.Save(_iniPath);
                _skin.Apply(c);
                _cfg = c;
                SetStatus("Applied to BasicHome.xml. Restart MediaPortal to load the new layout.");
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Titan BasicHome Editor", MessageBoxButtons.OK, MessageBoxIcon.Error);
                SetStatus("Apply failed: " + ex.Message);
            }
        }

        private void SetStatus(string s)
        {
            _status.Text = s;
        }
    }

    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            string exeDir = AppDomain.CurrentDomain.BaseDirectory;
            if (args.Length > 0 && args[0].Equals("--apply", StringComparison.OrdinalIgnoreCase))
            {
                string skinDir = Path.GetFullPath(Path.Combine(exeDir, ".."));
                string ini = null;
                bool noBackup = false;
                for (int i = 1; i < args.Length; i++)
                {
                    if (args[i].Equals("--skin", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) skinDir = Path.GetFullPath(args[++i]);
                    else if (args[i].Equals("--ini", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) ini = Path.GetFullPath(args[++i]);
                    else if (args[i].Equals("--no-backup", StringComparison.OrdinalIgnoreCase)) noBackup = true;
                }
                string editorDir = Path.Combine(skinDir, "BasicHome.Editor");
                if (ini == null) ini = Path.Combine(editorDir, "TitanEditor.ini");
                if (!File.Exists(Path.Combine(skinDir, "BasicHome.xml")) || !File.Exists(ini)) return 2;
                EditorConfig cfg = EditorConfig.Load(ini);
                SkinAssets assets = new SkinAssets(skinDir);
                TitanBasicHome skin = new TitanBasicHome(skinDir, assets);
                string err = skin.Validate(cfg);
                if (err != null) return 3;
                if (!noBackup) skin.Backup();
                cfg.Save(ini);
                skin.Apply(cfg);
                return 0;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string guiSkinDir = Path.GetFullPath(Path.Combine(exeDir, ".."));
            Application.Run(new EditorForm(guiSkinDir));
            return 0;
        }
    }
}
