using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using System.Xml;
using CodeWalker.GameFiles;

namespace InternalWareFivemTool {
  // Edits timecycle (sky, clouds, rain, fog, lighting...), weather files and visualsettings.
  public class GraphicsEditor : UserControl {
    static readonly Color Bg = Color.FromArgb(14, 14, 18), Panel = Color.FromArgb(24, 24, 30),
                          Accent = Color.FromArgb(124, 92, 255), Txt = Color.FromArgb(230, 230, 240);

    class GfxFile {
      public string Path, Name; public bool IsXml; public XmlDocument Doc; public List<string> Lines; public bool Modified;
    }
    class Row {
      public GfxFile File; public string Group, Key; public Func<string> Get; public Action<string> Set; public string Original;
    }

    readonly List<GfxFile> files = new List<GfxFile>();
    readonly List<Row> rows = new List<Row>();
    readonly Dictionary<string, string> edited = new Dictionary<string, string>();
    Action<string> status = s => { };

    ComboBox fileBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260, BackColor = Panel, ForeColor = Txt };
    ComboBox groupBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150, BackColor = Panel, ForeColor = Txt };
    TextBox search = new TextBox { Width = 160, BackColor = Panel, ForeColor = Txt };
    TextBox factor = new TextBox { Width = 50, Text = "1.2", BackColor = Panel, ForeColor = Txt };
    DataGridView grid = new DataGridView {
      Dock = DockStyle.Fill, BackgroundColor = Panel, ForeColor = Txt, BorderStyle = BorderStyle.None,
      AllowUserToAddRows = false, RowHeadersVisible = false, EnableHeadersVisualStyles = false,
      AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, SelectionMode = DataGridViewSelectionMode.FullRowSelect };

    public GraphicsEditor() {
      BackColor = Bg;
      grid.ColumnHeadersDefaultCellStyle.BackColor = Bg; grid.ColumnHeadersDefaultCellStyle.ForeColor = Txt;
      grid.DefaultCellStyle.BackColor = Panel; grid.DefaultCellStyle.ForeColor = Txt;
      grid.DefaultCellStyle.SelectionBackColor = Accent;
      grid.Columns.Add("file", "File"); grid.Columns.Add("group", "Group"); grid.Columns.Add("key", "Setting"); grid.Columns.Add("val", "Value");
      foreach (DataGridViewColumn c in grid.Columns) c.ReadOnly = c.Name != "val";
      grid.CellEndEdit += (s, e) => CommitEdit(e.RowIndex);

      groupBox.Items.AddRange(new object[] { "All", "Sky", "Clouds", "Rain / Weather", "Fog", "Lighting", "Color", "Other" });
      groupBox.SelectedIndex = 0;
      groupBox.SelectedIndexChanged += (s, e) => Refill(); fileBox.SelectedIndexChanged += (s, e) => Refill(); search.TextChanged += (s, e) => Refill();

      var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 54, BackColor = Panel, Padding = new Padding(8) };
      bar.Controls.AddRange(new Control[] {
        Lbl("File"), fileBox, Lbl("Group"), groupBox, Lbl("Search"), search,
        Lbl("x"), factor, Btn("Multiply shown", (s, e) => Multiply()),
        Btn("Reset shown", (s, e) => ResetShown()), Btn("Export Graphics Pack", (s, e) => Export(), true) });
      Controls.Add(grid); Controls.Add(bar);
    }

    Label Lbl(string t) => new Label { Text = t, AutoSize = true, ForeColor = Txt, Padding = new Padding(0, 6, 0, 0) };
    Button Btn(string t, EventHandler h, bool accent = false) {
      var b = new Button { Text = t, AutoSize = true, FlatStyle = FlatStyle.Flat, ForeColor = Txt, BackColor = accent ? Accent : Bg };
      b.FlatAppearance.BorderColor = Accent; b.Click += h; return b;
    }

    static readonly Regex Wanted = new Regex(@"^(w_.*\.xml|timecycle_mods.*\.xml|timecycle.*\.xml|cloudkeyframes\.xml|clouds?\.xml|visualsettings\.dat|weather\.xml)$", RegexOptions.IgnoreCase);

    public void Load(string gtaPath, Action<string> report) {
      status = report; files.Clear(); rows.Clear(); edited.Clear();
      var candidates = new[] { Path.Combine(gtaPath, "common.rpf"), Path.Combine(gtaPath, "update", "update.rpf") };
      foreach (var p in candidates.Where(File.Exists)) {
        var rpf = new RpfFile(p, p.Substring(gtaPath.Length).TrimStart('\\'));
        rpf.ScanStructure(s => status("Scanning " + Path.GetFileName(p) + "..."), e => { });
        foreach (var en in rpf.AllEntries.OfType<RpfFileEntry>().Where(x => Wanted.IsMatch(x.Name))) {
          try { AddFile(en.Path, en.Name, rpf.ExtractFile(en)); } catch { }
        }
      }
      fileBox.Items.Clear(); fileBox.Items.Add("All files");
      foreach (var n in files.Select(f => f.Name).Distinct().OrderBy(x => x)) fileBox.Items.Add(n);
      fileBox.SelectedIndex = 0;
      status($"Graphics editor ready: {files.Count} files, {rows.Count} settings.");
    }

    static string GroupOf(string k) {
      k = k.ToLowerInvariant();
      if (k.Contains("cloud")) return "Clouds";
      if (k.Contains("sky") || k.Contains("sun") || k.Contains("moon") || k.Contains("star") || k.Contains("horizon") || k.Contains("zenith")) return "Sky";
      if (k.Contains("rain") || k.Contains("wet") || k.Contains("puddle") || k.Contains("snow") || k.Contains("wind") || k.Contains("weather") || k.Contains("lightning")) return "Rain / Weather";
      if (k.Contains("fog") || k.Contains("haze")) return "Fog";
      if (k.Contains("col") || k.Contains("tint") || k.Contains("saturation") || k.Contains("gamma")) return "Color";
      if (k.Contains("light") || k.Contains("lum") || k.Contains("expos") || k.Contains("bloom") || k.Contains("ambient") || k.Contains("dir") || k.Contains("shadow")) return "Lighting";
      return "Other";
    }

    static bool IsNum(string s) { double d; return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d); }

    void AddFile(string path, string name, byte[] data) {
      var f = new GfxFile { Path = path, Name = name };
      var text = Encoding.UTF8.GetString(data).TrimStart('\uFEFF');
      if (text.TrimStart().StartsWith("<")) {
        f.IsXml = true; f.Doc = new XmlDocument(); f.Doc.LoadXml(text);
        foreach (XmlNode n in f.Doc.SelectNodes("//*")) {
          var node = n; var attr = node.Attributes?["value"];
          string key = PathOf(node);
          if (attr != null && IsNum(attr.Value)) AddRow(f, key, () => attr.Value, v => attr.Value = v);
          else if (node.ChildNodes.Count == 1 && node.FirstChild.NodeType == XmlNodeType.Text) {
            var parts = node.InnerText.Trim().Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 1 && IsNum(parts[0])) AddRow(f, key, () => node.InnerText.Trim(), v => node.InnerText = v);
          }
        }
      } else {
        f.Lines = text.Replace("\r", "").Split('\n').ToList();
        for (int i = 0; i < f.Lines.Count; i++) {
          int idx = i; var m = Regex.Match(f.Lines[i], @"^\s*([A-Za-z_][\w\.\-]*)\s+(-?[\d\.eE+\-]+)\s*$");
          if (m.Success) AddRow(f, m.Groups[1].Value, () => Regex.Match(f.Lines[idx], @"(-?[\d\.eE+\-]+)\s*$").Groups[1].Value,
                                v => f.Lines[idx] = Regex.Replace(f.Lines[idx], @"(-?[\d\.eE+\-]+)\s*$", v));
        }
      }
      files.Add(f);
    }

    static string PathOf(XmlNode n) {
      var parts = new List<string>();
      for (var c = n; c != null && c.NodeType == XmlNodeType.Element; c = c.ParentNode) {
        var nameNode = c.SelectSingleNode("name");
        parts.Insert(0, c.Name + (nameNode != null && c.Name == "Item" ? "[" + nameNode.InnerText + "]" : ""));
      }
      return string.Join("/", parts);
    }

    void AddRow(GfxFile f, string key, Func<string> get, Action<string> set) =>
      rows.Add(new Row { File = f, Key = key, Group = GroupOf(key), Get = get, Set = set, Original = get() });

    IEnumerable<Row> Filtered() {
      string file = fileBox.SelectedItem as string, g = groupBox.SelectedItem as string, q = search.Text.Trim().ToLowerInvariant();
      foreach (var r in rows) {
        if (file != null && file != "All files" && r.File.Name != file) continue;
        if (g != "All" && r.Group != g) continue;
        if (q.Length > 0 && !r.Key.ToLowerInvariant().Contains(q)) continue;
        yield return r;
      }
    }

    void Refill() {
      grid.Rows.Clear();
      foreach (var r in Filtered().Take(5000)) {
        int i = grid.Rows.Add(r.File.Name, r.Group, r.Key, r.Get()); grid.Rows[i].Tag = r;
        if (r.Get() != r.Original) grid.Rows[i].DefaultCellStyle.ForeColor = Accent;
      }
    }

    void CommitEdit(int i) {
      var r = grid.Rows[i].Tag as Row; var v = Convert.ToString(grid.Rows[i].Cells["val"].Value)?.Trim();
      if (r == null || !IsNum(v)) { status("Value must be a number."); Refill(); return; }
      r.Set(v); r.File.Modified = true; grid.Rows[i].DefaultCellStyle.ForeColor = Accent;
    }

    void Multiply() {
      double k; if (!double.TryParse(factor.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out k)) return;
      int n = 0;
      foreach (var r in Filtered().ToList()) {
        double d; if (!double.TryParse(r.Get(), NumberStyles.Float, CultureInfo.InvariantCulture, out d)) continue;
        r.Set((d * k).ToString("0.######", CultureInfo.InvariantCulture)); r.File.Modified = true; n++;
      }
      Refill(); status($"Scaled {n} settings by {k}.");
    }

    void ResetShown() { foreach (var r in Filtered().ToList()) r.Set(r.Original); Refill(); status("Reset shown settings."); }

    void Export() {
      var changed = files.Where(f => f.Modified).ToList();
      if (changed.Count == 0) { status("No graphics changes to export."); return; }
      var outDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "InternalWare_GraphicsPack");
      foreach (var f in changed) {
        var dest = Path.Combine(outDir, f.Path.Replace('/', '\\'));
        Directory.CreateDirectory(Path.GetDirectoryName(dest));
        if (f.IsXml) f.Doc.Save(dest); else File.WriteAllText(dest, string.Join("\r\n", f.Lines), new UTF8Encoding(false));
      }
      status("Exported " + changed.Count + " files to " + outDir);
      System.Diagnostics.Process.Start("explorer.exe", outDir);
    }
  }
}
