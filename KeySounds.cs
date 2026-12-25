// Plays a sound on every physical key press. Tray menu: sound, volume, on/off, autostart.
// Keys are never stored or sent: the hook only asks "is this a new press, and of a wide key?".
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("KeySounds")]
[assembly: AssemblyProduct("KeySounds")]
[assembly: AssemblyVersion("1.0.0.0")]

class Sound { public string Key, En, Ar; public short[] Pcm; }

// Overlapping playback on waveOut devices that stay open, so a key never waits for one to open.
class Player
{
    const int Rate = 44100, MaxSamples = Rate / 2, Voices = 8;

    [StructLayout(LayoutKind.Sequential)]
    struct WaveHeader { public IntPtr Data; public int Length, Recorded; public IntPtr User; public int Flags, Loops; public IntPtr Next, Reserved; }
    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    struct WaveFormat { public short Tag, Channels; public int Rate, BytesPerSec; public short Align, Bits, Extra; }

    [DllImport("winmm.dll")] static extern int waveOutOpen(out IntPtr h, int device, ref WaveFormat f, IntPtr cb, IntPtr inst, int flags);
    [DllImport("winmm.dll")] static extern int waveOutPrepareHeader(IntPtr h, IntPtr hdr, int size);
    [DllImport("winmm.dll")] static extern int waveOutUnprepareHeader(IntPtr h, IntPtr hdr, int size);
    [DllImport("winmm.dll")] static extern int waveOutWrite(IntPtr h, IntPtr hdr, int size);
    [DllImport("winmm.dll")] static extern int waveOutReset(IntPtr h);
    [DllImport("winmm.dll")] static extern int waveOutClose(IntPtr h);

    static readonly int HeaderSize = Marshal.SizeOf(typeof(WaveHeader));
    static readonly int LengthAt = (int)Marshal.OffsetOf(typeof(WaveHeader), "Length");
    static readonly int FlagsAt = (int)Marshal.OffsetOf(typeof(WaveHeader), "Flags");
    readonly IntPtr[] devices = new IntPtr[Voices], headers = new IntPtr[Voices], buffers = new IntPtr[Voices];
    readonly BlockingCollection<Action> work = new BlockingCollection<Action>();
    readonly Random random = new Random();
    int next;

    public Player()
    {
        for (int i = 0; i < Voices; i++)
        {
            headers[i] = Marshal.AllocHGlobal(HeaderSize);
            buffers[i] = Marshal.AllocHGlobal(MaxSamples * 2);
        }
        new Thread(() => { foreach (var a in work.GetConsumingEnumerable()) a(); }) { IsBackground = true, Priority = ThreadPriority.Highest }.Start();
    }

    // The hook must return at once, so sound work runs on the player's own thread.
    public void Play(Sound s, int volume, bool wide) { work.Add(() => PlayNow(s, volume, wide)); }

    public bool PlayNow(Sound s, int volume, bool wide)
    {
        // Slightly different pitch each time, lower for wide keys, as on a real keyboard.
        double speed = (wide ? 0.82 : 1.0) * (0.96 + random.NextDouble() * 0.08);
        short[] pcm = Render(s.Pcm, speed, volume);
        int v = next = (next + 1) % Voices;
        // A second try reopens the voice: its audio device may have been unplugged.
        for (int attempt = 0; attempt < 2; attempt++)
        {
            if (devices[v] == IntPtr.Zero && !Open(v)) return false;
            waveOutReset(devices[v]);
            Marshal.Copy(pcm, 0, buffers[v], pcm.Length);
            Marshal.WriteInt32(headers[v], LengthAt, pcm.Length * 2);
            if (waveOutWrite(devices[v], headers[v], HeaderSize) == 0) return true;
            Close(v);
        }
        return false;
    }

    public bool Finished() { return (Marshal.ReadInt32(headers[next], FlagsAt) & 1 /*WHDR_DONE*/) != 0; }

    public static short[] Render(short[] pcm, double speed, int volume)
    {
        var o = new short[Math.Min(MaxSamples, (int)((pcm.Length - 1) / speed))];
        for (int i = 0; i < o.Length; i++)
        {
            double at = i * speed; int j = (int)at;
            o[i] = (short)((pcm[j] + (pcm[j + 1] - pcm[j]) * (at - j)) * volume / 100);
        }
        return o;
    }

    bool Open(int v)
    {
        var f = new WaveFormat { Tag = 1, Channels = 1, Rate = Rate, BytesPerSec = Rate * 2, Align = 2, Bits = 16 };
        IntPtr h;
        if (waveOutOpen(out h, -1, ref f, IntPtr.Zero, IntPtr.Zero, 0) != 0) return false;
        Marshal.StructureToPtr(new WaveHeader { Data = buffers[v], Length = MaxSamples * 2 }, headers[v], false);
        if (waveOutPrepareHeader(h, headers[v], HeaderSize) != 0) { waveOutClose(h); return false; }
        devices[v] = h;
        return true;
    }

    void Close(int v)
    {
        waveOutReset(devices[v]);
        waveOutUnprepareHeader(devices[v], headers[v], HeaderSize);
        waveOutClose(devices[v]);
        devices[v] = IntPtr.Zero;
    }
}

// Tells new presses from auto-repeat.
class Presses
{
    readonly HashSet<int> down = new HashSet<int>();
    public bool IsNew(int vk, bool isDown, bool injected)
    {
        if (injected) return false; // sent by a program (Brink's media keys), not by a finger
        if (isDown) return down.Add(vk);
        down.Remove(vk);
        return false;
    }
}

static class KeySounds
{
    delegate IntPtr HookProc(int code, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int id, HookProc p, IntPtr mod, uint thread);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);

    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);

    static readonly string IniFile = Path.Combine(Application.StartupPath, "KeySounds.ini");
    static readonly string Startup = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "KeySounds.lnk");
    static readonly HashSet<int> Wide = new HashSet<int> { 0x20, 0x0D, 0x08, 0x09, 0x14, 0xA0, 0xA1 }; // space, enter, backspace, tab, caps, shifts
    static readonly List<Sound> Sounds = LoadSounds();
    static readonly Presses presses = new Presses();
    static readonly HookProc hookProc = OnKey; // kept in a field so it is not garbage collected
    static Player player;
    static Sound current = Sounds[0];
    static int volume = 50;
    static bool enabled = true;
    static bool arabic = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar"; // until one is picked

    static string T(string en, string ar) { return arabic ? ar : en; }

    static Stream Resource(string name) { return Assembly.GetExecutingAssembly().GetManifestResourceStream(name); }

    static List<Sound> LoadSounds()
    {
        var list = new List<Sound>();
        using (var r = new StreamReader(Resource("sounds.txt")))
            for (string line; (line = r.ReadLine()) != null;)
            {
                var p = line.Split('|');
                using (var b = new BinaryReader(Resource(p[0] + ".wav")))
                {
                    b.ReadBytes(44); // make_sounds.py always writes the plain 44-byte header
                    var bytes = b.ReadBytes((int)b.BaseStream.Length - 44);
                    var pcm = new short[bytes.Length / 2];
                    Buffer.BlockCopy(bytes, 0, pcm, 0, pcm.Length * 2);
                    list.Add(new Sound { Key = p[0], En = p[1], Ar = p[2], Pcm = pcm });
                }
            }
        return list;
    }

    static IntPtr OnKey(int code, IntPtr w, IntPtr l)
    {
        if (code >= 0)
        {
            int vk = Marshal.ReadInt32(l), flags = Marshal.ReadInt32(l, 8);
            if (presses.IsNew(vk, (flags & 0x80) == 0, (flags & 0x10) != 0) && enabled)
                player.Play(current, volume, Wide.Contains(vk));
        }
        return CallNextHookEx(IntPtr.Zero, code, w, l);
    }

    static void LoadSettings()
    {
        if (!File.Exists(IniFile)) return;
        foreach (var p in File.ReadAllLines(IniFile).Select(x => x.Split('=')).Where(p => p.Length == 2))
        {
            int n;
            if (p[0] == "sound") current = Sounds.FirstOrDefault(s => s.Key == p[1]) ?? current;
            else if (p[0] == "volume" && int.TryParse(p[1], out n)) volume = Math.Max(0, Math.Min(100, n));
            else if (p[0] == "enabled") enabled = p[1] != "0";
            else if (p[0] == "language") arabic = p[1] == "ar";
        }
    }

    static void SaveSettings()
    {
        try { File.WriteAllLines(IniFile, new[] { "sound=" + current.Key, "volume=" + volume, "enabled=" + (enabled ? 1 : 0), "language=" + T("en", "ar") }); }
        catch (Exception e) { MessageBox.Show(T("Could not save the settings:\n", "ما گدرت أحفظ الإعدادات:\n") + e.Message, "KeySounds"); }
    }

    static void ToggleStartup()
    {
        try
        {
            if (File.Exists(Startup)) { File.Delete(Startup); return; }
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            dynamic link = shell.CreateShortcut(Startup);
            link.TargetPath = Application.ExecutablePath;
            link.Save();
        }
        catch (Exception e) { MessageBox.Show(T("Could not change starting with Windows:\n", "ما گدرت أغيّر التشغيل ويا الويندوز:\n") + e.Message, "KeySounds"); }
    }

    static ContextMenuStrip BuildMenu()
    {
        var menu = new ContextMenuStrip { Font = new Font("Segoe UI", 10) };
        var checks = new Dictionary<ToolStripMenuItem, Func<bool>>();
        var texts = new Dictionary<ToolStripItem, Func<string>>();
        Action refresh = () =>
        {
            foreach (var c in checks) c.Key.Checked = c.Value();
            foreach (var t in texts) t.Key.Text = t.Value();
        };
        Func<Func<string>, Func<bool>, Action, ToolStripMenuItem> add = (text, isOn, click) =>
        {
            var item = new ToolStripMenuItem(text());
            texts[item] = text;
            item.Click += (s, e) => { click(); refresh(); };
            checks[item] = isOn;
            menu.Items.Add(item);
            return item;
        };
        Action preview = () => { SaveSettings(); if (enabled) player.Play(current, volume, false); };
        add(() => T("On", "شغّال"), () => enabled, () => { enabled = !enabled; preview(); });
        menu.Items.Add(new ToolStripSeparator());
        foreach (var each in Sounds) { var s = each; add(() => T(s.En, s.Ar), () => current == s, () => { current = s; preview(); }); }
        menu.Items.Add(new ToolStripSeparator());
        foreach (var each in new[] { 25, 50, 75, 100 }) { int v = each; add(() => T("Volume ", "الصوت ") + v + "%", () => volume == v, () => { volume = v; preview(); }); }
        menu.Items.Add(new ToolStripSeparator());
        add(() => T("Start with Windows", "يشتغل ويا الويندوز"), () => File.Exists(Startup), ToggleStartup);
        menu.Items.Add(new ToolStripSeparator());
        bool close = false;
        MouseEventHandler closes = (s, e) => close = true; // a new language needs the menu reopened to change sides
        add(() => "English", () => !arabic, () => { arabic = false; SaveSettings(); }).MouseDown += closes;
        add(() => "العربية", () => arabic, () => { arabic = true; SaveSettings(); }).MouseDown += closes;
        menu.Items.Add(new ToolStripSeparator());
        var exit = menu.Items.Add("", null, (s, e) => Application.Exit());
        exit.MouseDown += closes;
        texts[exit] = () => T("Exit", "خروج");
        menu.Opening += (s, e) => { close = false; menu.RightToLeft = arabic ? RightToLeft.Yes : RightToLeft.No; refresh(); };
        // Stays open on a click, so sounds can be tried one after another.
        menu.Closing += (s, e) => e.Cancel = e.CloseReason == ToolStripDropDownCloseReason.ItemClicked && !close;
        return menu;
    }

    static int SelfTest()
    {
        if (Sounds.Count != 10 || Sounds.Select(s => s.Key).Distinct().Count() != 10 || Sounds.Any(s => s.En == "" || s.Ar == "")) return 1;
        foreach (var s in Sounds)
            foreach (var speed in new[] { 0.78, 1.0, 1.04 })
                if (Player.Render(s.Pcm, speed, 100).Max(x => Math.Abs((int)x)) < 15000) return 2;
        if (Player.Render(Sounds[0].Pcm, 1, 0).Any(x => x != 0)) return 3;
        var p = new Presses();
        if (!p.IsNew(65, true, false) || p.IsNew(65, true, false)) return 4;                    // auto-repeat is silent
        if (p.IsNew(65, false, false) || !p.IsNew(65, true, false) || p.IsNew(66, true, true)) return 5;
        var player = new Player();
        foreach (var s in Sounds) // more sounds than voices, so voices are reused
        {
            if (!player.PlayNow(s, 30, false)) return 6;
            Thread.Sleep(60);
        }
        Thread.Sleep(600);
        return player.Finished() ? 0 : 7;
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Contains("--selftest")) return SelfTest();
        bool isNew;
        using (new Mutex(true, "KeySoundsApp", out isNew))
        using (var openMenu = new EventWaitHandle(false, EventResetMode.AutoReset, "KeySoundsMenu"))
        {
            // Opening the program again shows the running one's menu: the tray may be hidden.
            if (!isNew) { AllowSetForegroundWindow(-1); openMenu.Set(); return 0; }
            Application.EnableVisualStyles();
            LoadSettings();
            player = new Player();
            if (SetWindowsHookEx(13 /*WH_KEYBOARD_LL*/, hookProc, GetModuleHandle(null), 0) == IntPtr.Zero)
            {
                MessageBox.Show(T("Could not listen to the keyboard.", "ما گدرت أربط بالكيبورد."), "KeySounds");
                return 1;
            }
            using (var icon = new NotifyIcon { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath), Text = "KeySounds", ContextMenuStrip = BuildMenu(), Visible = true })
            {
                // Left click opens the same menu as right click.
                var show = typeof(NotifyIcon).GetMethod("ShowContextMenu", BindingFlags.Instance | BindingFlags.NonPublic);
                icon.MouseUp += (s, e) => { if (e.Button == MouseButtons.Left) show.Invoke(icon, null); };
                var menu = icon.ContextMenuStrip;
                var handle = menu.Handle; // created here, so BeginInvoke works before the first opening
                new Thread(() =>
                {
                    while (openMenu.WaitOne())
                        menu.BeginInvoke((Action)(() => { menu.Show(Cursor.Position); SetForegroundWindow(menu.Handle); }));
                }) { IsBackground = true }.Start();
                Application.Run();
            }
        }
        return 0;
    }
}
