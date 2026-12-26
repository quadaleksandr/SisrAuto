// SISR Auto: watches for games and launches the "SISR Marker N" Steam shortcut assigned to each of them.
// Build: build.ps1 (csc from .NET Framework, C# 5).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("SISR Auto")]
[assembly: System.Reflection.AssemblyVersion("1.0.0.0")]

sealed class Slot
{
    public int Number;
    public uint AppId;
    public string Exe = "";   // game file name, e.g. Starfield.exe
    public string Title = ""; // shown in the menu, used to find the cover
    public int ArtRetries;    // attempts left to set the cover
    public string ProcessName { get { return Path.GetFileNameWithoutExtension(Exe); } }
    public string MarkerName { get { return "SISR Marker " + Number; } }
}

// Interface languages: English by default, Russian by choice.
static class L
{
    public static bool Russian;
    public static string T(string english, string russian) { return Russian ? russian : english; }
}

static class Autostart
{
    const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "SisrAuto";
    static string Command { get { return "\"" + Application.ExecutablePath + "\""; } }

    public static bool Enabled
    {
        get
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(KeyPath))
                return key != null && string.Equals(key.GetValue(Name) as string, Command, StringComparison.OrdinalIgnoreCase);
        }
        set
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(KeyPath))
                if (value) key.SetValue(Name, Command); else key.DeleteValue(Name, false);
        }
    }
}

static class Sisr
{
    const string ProcessName = "SISR";

    static string LogPath
    {
        get
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                @"SISR\data\SISR.log");
        }
    }

    public static bool IsRunning()
    {
        Process[] found = Process.GetProcessesByName(ProcessName);
        foreach (Process p in found) p.Dispose();
        return found.Length > 0;
    }

    public static void Launch(uint appId)
    {
        ulong gameId = ((ulong)appId << 32) | (2UL << 24);
        OpenUrl("steam://rungameid/" + gameId);
    }

    public static void OpenUrl(string url)
    {
        Process p = Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        if (p != null) p.Dispose();
    }

    // Clean exit through the local SISR API: SISR removes its virtual gamepad and resets the layout itself.
    public static void Quit()
    {
        try
        {
            string address = ReadApiAddress();
            if (address != null)
            {
                HttpWebRequest request = (HttpWebRequest)WebRequest.Create("http://" + address + "/api/v1/quit");
                request.Method = "POST";
                request.ContentLength = 0;
                request.Timeout = 3000;
                request.Proxy = null;
                using (request.GetResponse()) { }
            }
        }
        catch (Exception e) { Log.Write("quit API: " + e.Message); }

        for (int i = 0; i < 50 && IsRunning(); i++) Thread.Sleep(200);
        foreach (Process p in Process.GetProcessesByName(ProcessName))
        {
            try { p.Kill(); Log.Write("SISR did not quit by itself, process killed"); }
            catch (Exception e) { Log.Write("kill: " + e.Message); }
            finally { p.Dispose(); }
        }
    }

    static string ReadApiAddress()
    {
        if (!File.Exists(LogPath)) return null;
        using (FileStream stream = new FileStream(LogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (StreamReader reader = new StreamReader(stream))
        {
            Match m = Regex.Match(reader.ReadToEnd(), "msg=\"Started Server\" addr=(\\S+)", RegexOptions.RightToLeft);
            return m.Success ? m.Groups[1].Value : null;
        }
    }
}

static class Log
{
    static readonly string FilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "SisrAuto.log");

    public static void Write(string text)
    {
        try
        {
            if (File.Exists(FilePath) && new FileInfo(FilePath).Length > 200000) File.Delete(FilePath);
            File.AppendAllText(FilePath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + text + Environment.NewLine, Encoding.UTF8);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

sealed class Settings
{
    static readonly string FilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "slots.ini");
    public readonly List<Slot> Slots = new List<Slot>();
    public string SisrPath = "";   // only when SISR is not in its default folder

    // Lines: "lang=en|ru", "sisr=path", "number;Steam shortcut appid;game exe;title"
    public static Settings Load()
    {
        Settings settings = new Settings();
        L.Russian = false;
        if (!File.Exists(FilePath)) return settings;
        foreach (string line in File.ReadAllLines(FilePath, Encoding.UTF8))
        {
            if (line.StartsWith("lang=")) { L.Russian = line.Substring(5).Trim() == "ru"; continue; }
            if (line.StartsWith("sisr=")) { settings.SisrPath = line.Substring(5).Trim(); continue; }
            string[] parts = line.Split(';');
            int number;
            uint appId;
            if (line.StartsWith("#") || parts.Length < 3 ||
                !int.TryParse(parts[0].Trim(), out number) || !uint.TryParse(parts[1].Trim(), out appId)) continue;
            settings.Slots.Add(new Slot { Number = number, AppId = appId, Exe = parts[2].Trim(), Title = parts.Length > 3 ? parts[3].Trim() : "" });
        }
        return settings;
    }

    public void Save()
    {
        StringBuilder text = new StringBuilder("# number;Steam shortcut appid;game exe;title\r\n");
        text.Append("lang=").Append(L.Russian ? "ru" : "en").Append("\r\n");
        if (SisrPath.Length > 0) text.Append("sisr=").Append(SisrPath).Append("\r\n");
        foreach (Slot s in Slots) text.Append(s.Number).Append(';').Append(s.AppId).Append(';').Append(s.Exe).Append(';').Append(s.Title).Append("\r\n");
        File.WriteAllText(FilePath, text.ToString(), Encoding.UTF8);
    }
}

sealed class TrayApp : ApplicationContext
{
    const int PollMs = 1500;
    const int ExitGraceMs = 5000;   // the game may restart itself
    const int StartWaitMs = 60000;  // how long Steam may take to start SISR

    readonly Settings settings = Settings.Load();
    readonly NotifyIcon tray = new NotifyIcon();
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();

    Slot active;            // marker started by this app
    bool activeSeen;        // its SISR process has been seen
    int activeSince;
    int goneSince;          // 0 = the game is running
    Slot skipped;           // leave this game alone until it exits
    bool busy;
    readonly SynchronizationContext ui;
    int artTriedAt;
    volatile bool artBusy;
    bool steamBusy;         // a marker is being added or deleted

    public TrayApp()
    {
        if (SynchronizationContext.Current == null) SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        ui = SynchronizationContext.Current;
        tray.Icon = LoadIcon();
        tray.Text = "SISR Auto";
        tray.ContextMenuStrip = new ContextMenuStrip();
        tray.ContextMenuStrip.Opening += delegate { BuildMenu(); };
        BuildMenu();
        tray.Visible = true;
        timer.Interval = PollMs;
        timer.Tick += delegate { Tick(); };
        timer.Start();
        Log.Write("started");
    }

    static Icon LoadIcon()
    {
        try { return Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
        catch (Exception) { return SystemIcons.Application; }
    }

    static HashSet<string> RunningNames()
    {
        HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Process p in Process.GetProcesses())
        {
            try { names.Add(p.ProcessName); }
            catch (InvalidOperationException) { }
            finally { p.Dispose(); }
        }
        return names;
    }

    void Tick()
    {
        if (busy) return;
        busy = true;
        try { Update(RunningNames()); UpdateArt(); }
        catch (Exception e) { Log.Write("error: " + e.Message); }
        finally { busy = false; }
    }

    void Update(HashSet<string> running)
    {
        if (skipped != null && !IsGameRunning(skipped, running)) skipped = null;

        if (active != null)
        {
            bool sisr = running.Contains("SISR");
            if (sisr) activeSeen = true;

            if (IsGameRunning(active, running))
            {
                goneSince = 0;
                // SISR was closed by hand (or never came up): do not force it again until the game exits.
                if (!sisr && (activeSeen || Elapsed(activeSince) > StartWaitMs))
                {
                    if (!activeSeen) Notify(active.MarkerName + L.T(" did not start. Check that Steam is running.", " не запустился. Проверь, что Steam открыт."));
                    Log.Write(active.MarkerName + (activeSeen ? ": closed during the game" : ": did not start"));
                    skipped = active;
                    active = null;
                }
                return;
            }
            if (goneSince == 0) goneSince = Environment.TickCount | 1;
            if (Elapsed(goneSince) < ExitGraceMs) return;

            Slot finished = active;
            active = null;
            Log.Write(finished.Exe + " closed, stopping " + finished.MarkerName);
            if (sisr) Sisr.Quit();
            return;
        }

        foreach (Slot slot in settings.Slots)
        {
            if (slot == skipped || !IsGameRunning(slot, running)) continue;
            if (running.Contains("SISR"))
            {
                Log.Write(slot.Exe + ": SISR is already running, leaving it alone");
                Notify(L.T("SISR is already running, so this marker was not started: ", "SISR уже запущен, поэтому не включён: ") + slot.MarkerName);
                skipped = slot;
                return;
            }
            Start(slot);
            return;
        }
    }

    static bool IsGameRunning(Slot slot, HashSet<string> running)
    {
        return slot.Exe.Length > 0 && running.Contains(slot.ProcessName);
    }

    static int Elapsed(int since) { return unchecked(Environment.TickCount - since); }

    void Start(Slot slot)
    {
        Log.Write(slot.Exe + " started, launching " + slot.MarkerName);
        active = slot;
        activeSeen = false;
        activeSince = Environment.TickCount;
        goneSince = 0;
        Sisr.Launch(slot.AppId);
    }

    // Covers are set in the background; if Steam or the network is unavailable, retry every 30 seconds.
    void UpdateArt()
    {
        if (artBusy || (artTriedAt != 0 && Elapsed(artTriedAt) < 30000)) return;
        Slot slot = settings.Slots.Find(s => s.ArtRetries > 0);
        if (slot == null) return;
        slot.ArtRetries--;
        artBusy = true;
        string title = slot.Title;
        ThreadPool.QueueUserWorkItem(delegate
        {
            string error = null, found = null;
            try { found = Artwork.Apply(slot.Number, slot.AppId, title); }
            catch (Exception e) { error = e.Message; }
            ui.Post(delegate
            {
                artBusy = false;
                artTriedAt = error == null ? 0 : Environment.TickCount | 1;
                if (error != null) { Log.Write("cover " + slot.MarkerName + ": " + error); return; }
                if (slot.Title != title) return;   // reassigned meanwhile, the cover will be set again
                slot.ArtRetries = 0;
                Log.Write("cover " + slot.MarkerName + ": " + (found ?? "drawn"));
                if (title.Length > 0) Notify(slot.MarkerName + ": " + (found != null ? L.T("cover set, ", "обложка поставлена, ") + found : L.T("not found in the Steam store, made a simple cover.", "игры нет в магазине Steam, поставлена простая обложка.")));
            }, null);
        });
    }

    void RequestArt(Slot slot) { slot.ArtRetries = 20; artTriedAt = 0; }

    void Notify(string text) { tray.ShowBalloonTip(4000, "SISR Auto", text, ToolTipIcon.Info); }

    void BuildMenu()
    {
        ToolStripItemCollection items = tray.ContextMenuStrip.Items;
        items.Clear();
        foreach (Slot s in settings.Slots)
        {
            Slot slot = s;
            ToolStripMenuItem root = new ToolStripMenuItem(slot.MarkerName + ": " + (slot.Exe.Length == 0 ? L.T("not assigned", "не назначен") : slot.Title.Length > 0 ? slot.Title.Replace("&", "&&") : slot.ProcessName));
            root.Checked = slot == active;
            ToolStripMenuItem fromRunning = new ToolStripMenuItem(L.T("Assign a running game", "Назначить запущенную игру"));
            fromRunning.DropDownItems.Add("...");
            fromRunning.DropDownOpening += delegate { FillRunning(fromRunning, slot); };
            root.DropDownItems.Add(fromRunning);
            root.DropDownItems.Add(L.T("Choose game file (.exe)...", "Выбрать файл игры (.exe)..."), null, delegate { Browse(slot); });
            root.DropDownItems.Add(L.T("Edit controller layout", "Настроить управление"), null, delegate { Sisr.OpenUrl("steam://controllerconfig/" + slot.AppId); });
            ToolStripItem clear = root.DropDownItems.Add(L.T("Unassign game", "Убрать игру"), null, delegate { Assign(slot, "", ""); });
            ToolStripItem art = root.DropDownItems.Add(L.T("Change cover...", "Сменить обложку..."), null, delegate { ChangeArt(slot); });
            art.Enabled = slot.Exe.Length > 0;
            clear.Enabled = slot.Exe.Length > 0;
            root.DropDownItems.Add(new ToolStripSeparator());
            ToolStripItem remove = root.DropDownItems.Add(L.T("Delete marker...", "Удалить маркер..."), null, delegate { RemoveMarker(slot); });
            remove.Enabled = slot != active && !steamBusy;
            items.Add(root);
        }
        if (settings.Slots.Count > 0) items.Add(new ToolStripSeparator());
        items.Add(L.T("Add marker", "Добавить маркер"), null, delegate { AddMarker(); }).Enabled = !steamBusy;
        items.Add(new ToolStripSeparator());
        ToolStripMenuItem language = new ToolStripMenuItem(L.Russian ? "Язык (Language)" : "Language");
        language.DropDownItems.Add(new ToolStripMenuItem("English", null, delegate { SetLanguage(false); }) { Checked = !L.Russian });
        language.DropDownItems.Add(new ToolStripMenuItem("Русский", null, delegate { SetLanguage(true); }) { Checked = L.Russian });
        items.Add(language);
        items.Add(new ToolStripMenuItem(L.T("Start with Windows", "Запускать вместе с Windows"), null, delegate { Autostart.Enabled = !Autostart.Enabled; }) { Checked = Autostart.Enabled });
        items.Add(L.T("Exit", "Выход"), null, delegate { tray.Visible = false; ExitThread(); });
    }

    void SetLanguage(bool russian)
    {
        if (L.Russian == russian) return;
        L.Russian = russian;
        settings.Save();
        foreach (Slot slot in settings.Slots) if (slot.Exe.Length == 0) RequestArt(slot);   // their covers contain text
    }

    // Talks to Steam off the UI thread, then runs done on the UI thread if there was no error.
    void InSteam(Action<SteamClientApi> work, Action done)
    {
        steamBusy = true;
        ThreadPool.QueueUserWorkItem(delegate
        {
            string error = null;
            try { using (SteamClientApi steam = new SteamClientApi()) work(steam); }
            catch (Exception e) { error = e.Message; }
            ui.Post(delegate
            {
                steamBusy = false;
                if (error == null) { done(); return; }
                Log.Write("Steam: " + error);
                MessageBox.Show(L.T("Could not reach Steam. Start Steam, launch SISR once and try again.",
                    "Нет связи со Steam. Запусти Steam, один раз открой SISR и попробуй снова.") + "\n\n" + error, "SISR Auto");
            }, null);
        });
    }

    void AddMarker()
    {
        string sisr = FindSisr();
        if (sisr == null) return;
        int number = 1;
        while (settings.Slots.Exists(s => s.Number == number)) number++;
        Slot slot = new Slot { Number = number };
        InSteam(steam => slot.AppId = steam.AddShortcut(slot.MarkerName, sisr), delegate
        {
            settings.Slots.Add(slot);
            settings.Slots.Sort((a, b) => a.Number.CompareTo(b.Number));
            settings.Save();
            RequestArt(slot);
            Log.Write(slot.MarkerName + " added, appid " + slot.AppId);
            Notify(slot.MarkerName + L.T(" added to Steam.", " добавлен в Steam."));
        });
    }

    void RemoveMarker(Slot slot)
    {
        string question = string.Format(L.T("Delete {0} from Steam and from this list?", "Удалить {0} из Steam и из этого списка?"), slot.MarkerName);
        if (MessageBox.Show(question, "SISR Auto", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        DeleteMarker(slot);
    }

    void DeleteMarker(Slot slot)
    {
        if (slot == active) return;
        slot.ArtRetries = 0;
        InSteam(steam => steam.RemoveShortcut(slot.AppId, slot.MarkerName), delegate
        {
            settings.Slots.Remove(slot);
            if (skipped == slot) skipped = null;
            settings.Save();
            Log.Write(slot.MarkerName + " deleted");
        });
    }

    string FindSisr()
    {
        string standard = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"SISR\SISR.exe");
        if (File.Exists(standard)) return standard;
        if (File.Exists(settings.SisrPath)) return settings.SisrPath;
        using (OpenFileDialog dialog = new OpenFileDialog { Filter = "SISR.exe|SISR.exe", Title = L.T("Where is SISR.exe?", "Где лежит SISR.exe?") })
        {
            if (dialog.ShowDialog() != DialogResult.OK) return null;
            settings.SisrPath = dialog.FileName;
            settings.Save();
            return dialog.FileName;
        }
    }

    void FillRunning(ToolStripMenuItem menu, Slot slot)
    {
        menu.DropDownItems.Clear();
        SortedDictionary<string, string> windows = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Process p in Process.GetProcesses())
        {
            try { if (p.MainWindowHandle != IntPtr.Zero) windows[p.ProcessName] = p.MainWindowTitle; }
            catch (InvalidOperationException) { }
            finally { p.Dispose(); }
        }
        foreach (KeyValuePair<string, string> w in windows)
        {
            string exe = w.Key + ".exe";
            string fullTitle = w.Value;
            string title = w.Value.Length > 50 ? w.Value.Substring(0, 50) + "..." : w.Value;
            menu.DropDownItems.Add((exe + (title.Length > 0 ? "  (" + title + ")" : "")).Replace("&", "&&"), null, delegate { Assign(slot, exe, fullTitle); });
        }
    }

    void Browse(Slot slot)
    {
        using (OpenFileDialog dialog = new OpenFileDialog { Filter = L.T("Games", "Игры") + " (*.exe)|*.exe", Title = L.T("Game for ", "Игра для ") + slot.MarkerName })
            if (dialog.ShowDialog() == DialogResult.OK) Assign(slot, Path.GetFileName(dialog.FileName), ProductName(dialog.FileName));
    }

    static string ProductName(string path)
    {
        try { return FileVersionInfo.GetVersionInfo(path).ProductName ?? ""; }
        catch (Exception) { return ""; }
    }

    static string CleanTitle(string title) { return Regex.Replace(title.Replace(';', ' '), @"[\s\u200b]+", " ").Trim(); }

    void ChangeArt(Slot slot)
    {
        string title = Microsoft.VisualBasic.Interaction.InputBox(
            L.T("Game name as in the Steam store (in English):", "Название игры, как в магазине Steam (на английском):"), slot.MarkerName, slot.Title, -1, -1);
        title = CleanTitle(title);
        if (title.Length == 0) return;
        slot.Title = title;
        settings.Save();
        RequestArt(slot);
    }

    void Assign(Slot slot, string exe, string title)
    {
        // One game belongs to one marker only.
        foreach (Slot other in settings.Slots)
            if (other != slot && exe.Length > 0 && string.Equals(other.Exe, exe, StringComparison.OrdinalIgnoreCase))
            {
                other.Exe = other.Title = "";
                RequestArt(other);
            }
        slot.Exe = exe;
        title = CleanTitle(title);
        slot.Title = title.Length > 0 || exe.Length == 0 ? title : Path.GetFileNameWithoutExtension(exe);
        RequestArt(slot);
        settings.Save();
        Log.Write(slot.MarkerName + " = " + (exe.Length > 0 ? exe : "none"));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { timer.Dispose(); tray.Dispose(); }
        base.Dispose(disposing);
    }
}

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--art") return RefreshAllArt();
        bool first;
        using (new Mutex(true, "SisrAuto.SingleInstance", out first))
        {
            if (!first) return 0;
            Application.EnableVisualStyles();
            try { Application.Run(new TrayApp()); }
            catch (Exception e)
            {
                Log.Write("crash: " + e);
                MessageBox.Show(e.Message, "SISR Auto");
                return 1;
            }
        }
        return 0;
    }

    // --art: set the covers of all markers again and exit.
    static int RefreshAllArt()
    {
        int failed = 0;
        foreach (Slot slot in Settings.Load().Slots)
        {
            try { Log.Write("cover " + slot.MarkerName + ": " + (Artwork.Apply(slot.Number, slot.AppId, slot.Title) ?? "drawn")); }
            catch (Exception e) { failed++; Log.Write("cover " + slot.MarkerName + ": " + e.Message); }
        }
        return failed;
    }
}
