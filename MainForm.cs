using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using CodeWalker.GameFiles;
using NAudio.Wave;

namespace InternalWareFivemTool {
  public class MainForm : Form {
    // InternalWare dark theme
    static readonly Color Bg = Color.FromArgb(14, 14, 18), Panel = Color.FromArgb(24, 24, 30),
                          Accent = Color.FromArgb(124, 92, 255), Txt = Color.FromArgb(230, 230, 240);

    readonly string[] TargetRpfs = { "RESIDENT.rpf", "WEAPONS_PLAYER.rpf" };
    readonly Dictionary<string, RpfFile> rpfs = new Dictionary<string, RpfFile>();
    readonly Dictionary<RpfFileEntry, byte[]> pending = new Dictionary<RpfFileEntry, byte[]>();
    readonly Dictionary<RpfFileEntry, RpfFile> owner = new Dictionary<RpfFileEntry, RpfFile>();
    string gtaPath, outDir;

    ListView list = new ListView { View = View.Details, FullRowSelect = true, Dock = DockStyle.Fill, BackColor = Panel, ForeColor = Txt, BorderStyle = BorderStyle.None };
    TextBox search = new TextBox { Dock = DockStyle.Top, BackColor = Panel, ForeColor = Txt, BorderStyle = BorderStyle.FixedSingle };
    ComboBox category = new ComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList, BackColor = Panel, ForeColor = Txt };
    Label status = new Label { Dock = DockStyle.Bottom, Height = 26, ForeColor = Txt, Text = "Select your GTA V folder to begin." };
    List<RpfFileEntry> all = new List<RpfFileEntry>();
    GraphicsEditor gfx = new GraphicsEditor();

    public MainForm() {
      Text = "InternalWare Fivem Tool"; Size = new Size(1000, 640); BackColor = Bg; ForeColor = Txt;
      StartPosition = FormStartPosition.CenterScreen;

      var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 52, BackColor = Panel, Padding = new Padding(8) };
      top.Controls.AddRange(new Control[] {
        Btn("Select GTA V Folder", (s, e) => PickGta()),
        Btn("Play", (s, e) => PlaySelected()),
        Btn("Replace Sound", (s, e) => ReplaceSelected()),
        Btn("Reset Sound", (s, e) => ResetSelected()),
        Btn("Export RPFs", (s, e) => Export(), true) });

      category.Items.AddRange(new object[] { "All sounds", "Gunshots", "Reloads", "Headshots / Impacts", "Other" });
      category.SelectedIndex = 0;
      category.SelectedIndexChanged += (s, e) => Refill();
      search.TextChanged += (s, e) => Refill();
      list.Columns.Add("Sound", 520); list.Columns.Add("Archive", 180); list.Columns.Add("Status", 160);

      var soundTab = new TabPage("Sound Editor") { BackColor = Bg };
      soundTab.Controls.Add(list); soundTab.Controls.Add(search); soundTab.Controls.Add(category); soundTab.Controls.Add(top);
      var gfxTab = new TabPage("Graphics Editor") { BackColor = Bg };
      gfxTab.Controls.Add(gfx);
      gfx.Dock = DockStyle.Fill;
      var tabs = new TabControl { Dock = DockStyle.Fill };
      tabs.TabPages.Add(soundTab); tabs.TabPages.Add(gfxTab);
      Controls.Add(tabs); Controls.Add(status);
    }

    Button Btn(string t, EventHandler h, bool accent = false) {
      var b = new Button { Text = t, AutoSize = true, FlatStyle = FlatStyle.Flat, ForeColor = Txt, BackColor = accent ? Accent : Bg, Padding = new Padding(8, 2, 8, 2) };
      b.FlatAppearance.BorderColor = Accent; b.Click += h; return b;
    }

    void PickGta() {
      using (var d = new FolderBrowserDialog { Description = "Select your Grand Theft Auto V folder" }) {
        if (d.ShowDialog() != DialogResult.OK) return;
        gtaPath = d.SelectedPath;
      }
      try {
        status.Text = "Reading encryption keys from GTA5.exe...";
        GTA5Keys.LoadFromPath(gtaPath, null, null); // keys come from the user's own install; adjust args to your CodeWalker version
        rpfs.Clear(); all.Clear(); owner.Clear(); pending.Clear();
        foreach (var name in TargetRpfs) {
          var full = Directory.GetFiles(Path.Combine(gtaPath, "x64", "audio", "sfx"), name, SearchOption.TopDirectoryOnly).FirstOrDefault();
          if (full == null) { status.Text = "Missing " + name; continue; }
          var rpf = new RpfFile(full, "x64\\audio\\sfx\\" + name);
          rpf.ScanStructure(s => status.Text = s, e => status.Text = e);
          rpfs[name] = rpf;
          foreach (var en in rpf.AllEntries.OfType<RpfFileEntry>().Where(x => x.Name.EndsWith(".awc", StringComparison.OrdinalIgnoreCase))) {
            all.Add(en); owner[en] = rpf;
          }
        }
        Refill(); status.Text = $"Loaded {all.Count} sounds. Loading graphics files...";
        Application.DoEvents(); gfx.Load(gtaPath, t => status.Text = t);
      } catch (Exception ex) { MessageBox.Show(ex.Message, "Load failed"); }
    }

    string Cat(string n) {
      n = n.ToLowerInvariant();
      if (n.Contains("reload") || n.Contains("clip") || n.Contains("mag")) return "Reloads";
      if (n.Contains("head") || n.Contains("impact") || n.Contains("hit")) return "Headshots / Impacts";
      if (n.Contains("shot") || n.Contains("fire") || n.Contains("gun") || n.Contains("wpn") || n.Contains("weapon")) return "Gunshots";
      return "Other";
    }

    void Refill() {
      list.Items.Clear();
      string c = category.SelectedItem?.ToString(), q = search.Text.Trim().ToLowerInvariant();
      foreach (var en in all) {
        if (c != "All sounds" && Cat(en.Name) != c) continue;
        if (q.Length > 0 && !en.Path.ToLowerInvariant().Contains(q)) continue;
        var it = new ListViewItem(new[] { en.Path, owner[en].Name, pending.ContainsKey(en) ? "Modified" : "Original" }) { Tag = en };
        list.Items.Add(it);
      }
    }

    RpfFileEntry Sel() => list.SelectedItems.Count > 0 ? list.SelectedItems[0].Tag as RpfFileEntry : null;

    void PlaySelected() {
      var en = Sel(); if (en == null) return;
      var data = pending.ContainsKey(en) ? pending[en] : owner[en].ExtractFile(en);
      var awc = new AwcFile(); awc.Load(data, en);
      var wav = AwcToWav(awc);
      if (wav == null) { status.Text = "Preview not available for this sound type."; return; }
      var ms = new MemoryStream(wav);
      var player = new WaveOutEvent(); player.Init(new WaveFileReader(ms)); player.Play();
    }

    // Uses CodeWalker's AWC stream decoder to export the first stream as WAV.
    byte[] AwcToWav(AwcFile awc) {
      var stream = awc.AudioStreams?.FirstOrDefault();
      return stream == null ? null : stream.GetWavFile();
    }

    void ReplaceSelected() {
      var en = Sel(); if (en == null) return;
      using (var d = new OpenFileDialog { Filter = "Audio|*.wav;*.mp3;*.ogg;*.flac" }) {
        if (d.ShowDialog() != DialogResult.OK) return;
        try {
          // Convert to 16-bit mono PCM at the original sample rate, then rebuild the AWC.
          var original = new AwcFile(); original.Load(owner[en].ExtractFile(en), en);
          int rate = original.AudioStreams.First().SamplesPerSecond;
          byte[] pcm;
          using (var r = new AudioFileReader(d.FileName))
          using (var res = new MediaFoundationResampler(r.ToWaveProvider16().ToMono(), new WaveFormat(rate, 16, 1))) {
            var ms = new MemoryStream(); WaveFileWriter.WriteWavFileToStream(ms, res); pcm = ms.ToArray();
          }
          pending[en] = AwcBuilder.Rebuild(original, pcm);
          Refill(); status.Text = "Replaced " + en.Name;
        } catch (Exception ex) { MessageBox.Show(ex.Message, "Replace failed"); }
      }
    }

    void ResetSelected() { var en = Sel(); if (en != null && pending.Remove(en)) { Refill(); status.Text = "Reset " + en.Name; } }

    void Export() {
      if (pending.Count == 0) { status.Text = "No changes to export."; return; }
      outDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "InternalWare_SoundPack");
      Directory.CreateDirectory(outDir);
      try {
        foreach (var kv in rpfs) {
          var rpf = kv.Value;
          foreach (var p in pending.Where(x => owner[x.Key] == rpf))
            RpfFile.CreateFile(p.Key.Parent, p.Key.Name, p.Value, true); // write modified AWCs into the RPF
          File.Copy(rpf.FilePath, Path.Combine(outDir, kv.Key), true);
        }
        status.Text = "Exported to " + outDir;
        System.Diagnostics.Process.Start("explorer.exe", outDir);
      } catch (Exception ex) { MessageBox.Show(ex.Message, "Export failed"); }
    }
  }
}
