// OfficeKeyboard - makes the scroll wheel and extra keys of the
// Microsoft Office Keyboard (RT9450, USB VID_045E PID_0048) work on modern Windows.
//
// It listens (Raw Input) to the keyboard's consumer-control collection only,
// decodes which keys are pressed and the vendor-specific wheel value, and
// performs the action configured in OfficeKeyboard.ini next to the exe.
// Ordinary typing is never read.
//
// Build:  C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe -nologo -platform:x64 -target:winexe -out:OfficeKeyboard.exe OfficeKeyboard.cs

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

static class Native
{
    [StructLayout(LayoutKind.Sequential)] public struct RAWINPUTDEVICE { public ushort Page, Usage; public uint Flags; public IntPtr Target; }
    [StructLayout(LayoutKind.Explicit)] public struct INPUT
    {
        [FieldOffset(0)] public uint type;
        [FieldOffset(8)] public MOUSEINPUT mi;
        [FieldOffset(8)] public KEYBDINPUT ki;
    }
    [StructLayout(LayoutKind.Sequential)] public struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] public struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr extra; }

    [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] d, uint n, uint size);
    [DllImport("user32.dll")] public static extern uint GetRawInputData(IntPtr h, uint cmd, IntPtr data, ref uint size, uint hdr);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern uint GetRawInputDeviceInfo(IntPtr dev, uint cmd, IntPtr data, ref uint size);
    [DllImport("user32.dll", SetLastError = true)] public static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [DllImport("user32.dll")] public static extern uint MapVirtualKey(uint code, uint type);
    [DllImport("user32.dll")] public static extern bool LockWorkStation();
    [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);
    [DllImport("hid.dll")] public static extern int HidP_GetUsagesEx(int type, ushort link, [Out] ushort[] list, ref uint len, IntPtr pp, IntPtr report, uint repLen);
    [DllImport("hid.dll")] public static extern int HidP_GetUsageValue(int type, ushort page, ushort link, ushort usage, out uint val, IntPtr pp, IntPtr report, uint repLen);

    public const int HIDP_STATUS_SUCCESS = 0x110000;
}

class Device
{
    public bool IsOfficeKeyboard;
    public IntPtr Preparsed = IntPtr.Zero;
    public HashSet<uint> Pressed = new HashSet<uint>();
}

class Config
{
    // key: (page << 16) | usage. Vendor "extra" keys use page 0xFF00 with the bit value as usage.
    public Dictionary<uint, string> Actions = new Dictionary<uint, string>();
    public int WheelStep = 120;
    public int[] WheelAccel = { 1, 1, 2, 3, 4, 5, 6, 7 };
    public bool WheelInvert = false;
    public bool LogKeys = false;

    public static readonly Dictionary<string, uint> Names = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase)
    {
        { "Help", 0x0C0095 }, { "Mute", 0x0C00E2 }, { "VolumeUp", 0x0C00E9 }, { "VolumeDown", 0x0C00EA },
        { "Word", 0x0C0184 }, { "Excel", 0x0C0186 }, { "Mail", 0x0C018A }, { "Calendar", 0x0C018E },
        { "Calculator", 0x0C0192 }, { "LogOff", 0x0C019C }, { "NextApp", 0x0C01A3 }, { "PreviousApp", 0x0C01A4 },
        { "Spell", 0x0C01AB }, { "MyDocuments", 0x0C01B4 }, { "New", 0x0C0201 }, { "Open", 0x0C0202 },
        { "Close", 0x0C0203 }, { "Save", 0x0C0207 }, { "Print", 0x0C0208 }, { "Undo", 0x0C021A },
        { "Copy", 0x0C021B }, { "Cut", 0x0C021C }, { "Paste", 0x0C021D }, { "WebHome", 0x0C0223 },
        { "Back", 0x0C0224 }, { "Forward", 0x0C0225 }, { "Redo", 0x0C0279 }, { "Reply", 0x0C0289 },
        { "ForwardMail", 0x0C028B }, { "Send", 0x0C028C }, { "OfficeHome", 0x0C029D }, { "TaskPane", 0x0C029E },
        { "Equals", 0xFF000001 }, { "OpenParen", 0xFF000002 }, { "CloseParen", 0xFF000004 },
    };

    public static string NameOf(uint key)
    {
        foreach (var kv in Names) if (kv.Value == key) return kv.Key;
        return string.Format("{0:X2}:{1:X4}", key >> 16, key & 0xFFFF);
    }

    public static Config Load(string path, List<string> errors)
    {
        var c = new Config();
        int lineNo = 0;
        foreach (var raw in File.ReadAllLines(path))
        {
            lineNo++;
            string line = raw.Trim();
            int hash = line.IndexOf('#');
            if (hash >= 0) line = line.Substring(0, hash).Trim();
            if (line.Length == 0 || line.StartsWith("[")) continue;
            int eq = line.IndexOf('=');
            if (eq < 0) { errors.Add("line " + lineNo + ": missing '='"); continue; }
            string name = line.Substring(0, eq).Trim(), value = line.Substring(eq + 1).Trim();
            try
            {
                if (name.Equals("WheelStep", StringComparison.OrdinalIgnoreCase)) c.WheelStep = int.Parse(value);
                else if (name.Equals("WheelInvert", StringComparison.OrdinalIgnoreCase)) c.WheelInvert = bool.Parse(value);
                else if (name.Equals("LogKeys", StringComparison.OrdinalIgnoreCase)) c.LogKeys = bool.Parse(value);
                else if (name.Equals("WheelAccel", StringComparison.OrdinalIgnoreCase))
                {
                    var parts = value.Split(',');
                    for (int i = 0; i < parts.Length && i < c.WheelAccel.Length; i++) c.WheelAccel[i] = int.Parse(parts[i].Trim());
                    for (int i = parts.Length; i < c.WheelAccel.Length; i++) c.WheelAccel[i] = c.WheelAccel[parts.Length - 1];
                }
                else
                {
                    uint key;
                    if (!Names.TryGetValue(name, out key))
                    {
                        var p = name.Split(':');
                        if (p.Length != 2) throw new FormatException("unknown key name '" + name + "'");
                        key = (Convert.ToUInt32(p[0], 16) << 16) | Convert.ToUInt32(p[1], 16);
                    }
                    c.Actions[key] = value;
                }
            }
            catch (Exception ex) { errors.Add("line " + lineNo + ": " + ex.Message); }
        }
        return c;
    }
}

class OfficeKeyboard : Form
{
    static readonly IntPtr InjectedTag = new IntPtr(0x0FF1CE);
    static string Dir = AppDomain.CurrentDomain.BaseDirectory;
    static string ConfigPath = Path.Combine(Dir, "OfficeKeyboard.ini");
    static string LogPath = Path.Combine(Dir, "OfficeKeyboard.log");

    Config config = new Config();
    Dictionary<IntPtr, Device> devices = new Dictionary<IntPtr, Device>();
    NotifyIcon tray;
    FileSystemWatcher watcher;
    System.Windows.Forms.Timer reloadTimer;

    static void Log(string s)
    {
        try
        {
            var fi = new FileInfo(LogPath);
            if (fi.Exists && fi.Length > 256 * 1024) fi.Delete();
            File.AppendAllText(LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + s + Environment.NewLine);
        }
        catch { }
    }

    public OfficeKeyboard()
    {
        ShowInTaskbar = false;
        FormBorderStyle = FormBorderStyle.FixedToolWindow;
        WindowState = FormWindowState.Minimized;
        Opacity = 0;

        if (!File.Exists(ConfigPath)) File.WriteAllText(ConfigPath, DefaultConfig, Encoding.UTF8);
        LoadConfig(false);

        var menu = new ContextMenuStrip();
        menu.Items.Add("Edit settings", null, (s, e) => Process.Start("notepad.exe", "\"" + ConfigPath + "\""));
        menu.Items.Add("Reload settings", null, (s, e) => LoadConfig(true));
        menu.Items.Add("Open log", null, (s, e) => { if (File.Exists(LogPath)) Process.Start("notepad.exe", "\"" + LogPath + "\""); });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (s, e) => { tray.Visible = false; Application.Exit(); });
        tray = new NotifyIcon { Icon = MakeIcon(), Text = "Office Keyboard helper", ContextMenuStrip = menu, Visible = true };
        tray.DoubleClick += (s, e) => Process.Start("notepad.exe", "\"" + ConfigPath + "\"");

        reloadTimer = new System.Windows.Forms.Timer { Interval = 500 };
        reloadTimer.Tick += (s, e) => { reloadTimer.Stop(); LoadConfig(true); };
        watcher = new FileSystemWatcher(Dir, Path.GetFileName(ConfigPath)) { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size };
        watcher.Changed += (s, e) => BeginInvoke((Action)(() => { reloadTimer.Stop(); reloadTimer.Start(); }));
        watcher.EnableRaisingEvents = true;
    }

    void LoadConfig(bool notify)
    {
        var errors = new List<string>();
        try { config = Config.Load(ConfigPath, errors); }
        catch (Exception ex) { errors.Add(ex.Message); }
        foreach (var e in errors) Log("config: " + e);
        if (notify && tray != null)
            tray.ShowBalloonTip(3000, "Office Keyboard", errors.Count == 0 ? "Settings reloaded." : "Settings have errors - see log.", errors.Count == 0 ? ToolTipIcon.Info : ToolTipIcon.Warning);
    }

    static Icon MakeIcon()
    {
        using (var bmp = new Bitmap(16, 16))
        {
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                g.FillRectangle(Brushes.DimGray, 0, 4, 16, 9);
                for (int x = 2; x < 14; x += 3) { g.FillRectangle(Brushes.White, x, 6, 2, 2); }
                g.FillRectangle(Brushes.White, 4, 10, 8, 1);
            }
            IntPtr h = bmp.GetHicon();
            var icon = (Icon)Icon.FromHandle(h).Clone();
            Native.DestroyIcon(h);
            return icon;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        var devs = new[] { new Native.RAWINPUTDEVICE { Page = 0x0C, Usage = 0x01, Flags = 0x100 /* INPUTSINK */, Target = Handle } };
        if (!Native.RegisterRawInputDevices(devs, 1, (uint)Marshal.SizeOf(typeof(Native.RAWINPUTDEVICE))))
            Log("RegisterRawInputDevices failed: " + Marshal.GetLastWin32Error());
        Log("started");
    }


    Device GetDevice(IntPtr h)
    {
        Device d;
        if (devices.TryGetValue(h, out d)) return d;
        d = new Device();
        uint size = 0;
        Native.GetRawInputDeviceInfo(h, 0x20000007 /* RIDI_DEVICENAME */, IntPtr.Zero, ref size);
        IntPtr nameBuf = Marshal.AllocHGlobal((int)size * 2 + 2);
        Native.GetRawInputDeviceInfo(h, 0x20000007, nameBuf, ref size);
        string name = Marshal.PtrToStringUni(nameBuf) ?? "";
        Marshal.FreeHGlobal(nameBuf);
        d.IsOfficeKeyboard = name.IndexOf("VID_045E&PID_0048", StringComparison.OrdinalIgnoreCase) >= 0;
        if (d.IsOfficeKeyboard)
        {
            size = 0;
            Native.GetRawInputDeviceInfo(h, 0x20000005 /* RIDI_PREPARSEDDATA */, IntPtr.Zero, ref size);
            d.Preparsed = Marshal.AllocHGlobal((int)size);
            Native.GetRawInputDeviceInfo(h, 0x20000005, d.Preparsed, ref size);
            Log("keyboard connected: " + name);
        }
        devices[h] = d;
        return d;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x00FF) { try { HandleRawInput(m.LParam); } catch (Exception ex) { Log("error: " + ex); } }
        base.WndProc(ref m);
    }

    void HandleRawInput(IntPtr hRaw)
    {
        uint size = 0, hdr = (uint)(IntPtr.Size == 8 ? 24 : 16);
        Native.GetRawInputData(hRaw, 0x10000003, IntPtr.Zero, ref size, hdr);
        IntPtr buf = Marshal.AllocHGlobal((int)size);
        try
        {
            Native.GetRawInputData(hRaw, 0x10000003, buf, ref size, hdr);
            if (Marshal.ReadInt32(buf) != 2) return; // RIM_TYPEHID
            var dev = GetDevice(Marshal.ReadIntPtr(buf, 8));
            if (!dev.IsOfficeKeyboard) return;
            int each = Marshal.ReadInt32(buf, (int)hdr), count = Marshal.ReadInt32(buf, (int)hdr + 4);
            for (int i = 0; i < count; i++) HandleReport(dev, buf + (int)hdr + 8 + i * each, (uint)each);
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    void HandleReport(Device dev, IntPtr rep, uint len)
    {
        if (config.LogKeys)
        {
            var hex = new StringBuilder();
            for (int j = 0; j < len; j++) hex.AppendFormat("{0:X2} ", Marshal.ReadByte(rep, j));
            Log("report " + hex);
        }
        var now = new HashSet<uint>();
        var list = new ushort[128]; uint n = 64;
        if (Native.HidP_GetUsagesEx(0, 0, list, ref n, dev.Preparsed, rep, len) == Native.HIDP_STATUS_SUCCESS)
            for (int k = 0; k < n; k++) now.Add(((uint)list[2 * k + 1] << 16) | list[2 * k]);

        uint v;
        if (Native.HidP_GetUsageValue(0, 0xFF00, 0, 0xFF00, out v, dev.Preparsed, rep, len) == Native.HIDP_STATUS_SUCCESS)
            for (int bit = 0; bit < 8; bit++) if ((v & (1u << bit)) != 0) now.Add(0xFF000000u | (1u << bit));

        foreach (var key in now) if (!dev.Pressed.Contains(key)) OnKeyDown(key);
        dev.Pressed = now;

        if (Native.HidP_GetUsageValue(0, 0xFF00, 0, 0xFF01, out v, dev.Preparsed, rep, len) == Native.HIDP_STATUS_SUCCESS && v != 0)
            OnWheel((int)v);
    }

    void OnWheel(int v)
    {
        int delta = v & 0x1F;
        if (delta >= 16) delta -= 32;            // 5-bit signed: +1 = up, -1 = down
        int speed = (v >> 5) & 0x07;             // 0..7, how fast the wheel is turning
        int amount = delta * config.WheelAccel[speed] * config.WheelStep;
        if (config.WheelInvert) amount = -amount;
        if (amount == 0) return;
        var input = new Native.INPUT { type = 0 };
        input.mi.dwFlags = 0x0800; // MOUSEEVENTF_WHEEL
        input.mi.mouseData = unchecked((uint)amount);
        input.mi.extra = InjectedTag;
        Native.SendInput(1, new[] { input }, Marshal.SizeOf(typeof(Native.INPUT)));
    }

    void OnKeyDown(uint key)
    {
        string action;
        bool known = config.Actions.TryGetValue(key, out action);
        if (config.LogKeys) Log("pressed " + Config.NameOf(key) + " -> " + (known ? action : "(no action)"));
        if (!known)
        {
            Log("no action set for key " + Config.NameOf(key) + " (add a line to OfficeKeyboard.ini)");
            return;
        }
        string verb = action, arg = "";
        int sp = action.IndexOf(' ');
        if (sp > 0) { verb = action.Substring(0, sp); arg = action.Substring(sp + 1).Trim(); }
        try
        {
            switch (verb.ToLowerInvariant())
            {
                case "none": break;
                case "keys": SendCombo(arg); break;
                case "run": Run(arg); break;
                case "lock": Native.LockWorkStation(); break;
                case "text": SendText(arg); break;
                default: Log("unknown action '" + verb + "' for " + Config.NameOf(key)); break;
            }
        }
        catch (Exception ex) { Log("action for " + Config.NameOf(key) + " failed: " + ex.Message); }
    }

    static void Run(string cmd)
    {
        string file = cmd, args = "";
        if (cmd.StartsWith("\""))
        {
            int end = cmd.IndexOf('"', 1);
            file = cmd.Substring(1, end - 1); args = cmd.Substring(end + 1).Trim();
        }
        else
        {
            int sp = cmd.IndexOf(' ');
            if (sp > 0) { file = cmd.Substring(0, sp); args = cmd.Substring(sp + 1).Trim(); }
        }
        file = Environment.ExpandEnvironmentVariables(file);
        Process.Start(new ProcessStartInfo(file, args) { UseShellExecute = true });
    }

    static readonly HashSet<Keys> Extended = new HashSet<Keys> {
        Keys.Insert, Keys.Delete, Keys.Home, Keys.End, Keys.PageUp, Keys.PageDown, Keys.Left, Keys.Right, Keys.Up, Keys.Down,
        Keys.LWin, Keys.RWin, Keys.Apps, Keys.RControlKey, Keys.RMenu, Keys.Divide, Keys.NumLock, Keys.PrintScreen };

    static Keys ParseKey(string s)
    {
        switch (s.ToLowerInvariant())
        {
            case "ctrl": case "control": return Keys.LControlKey;
            case "alt": return Keys.LMenu;
            case "shift": return Keys.LShiftKey;
            case "win": return Keys.LWin;
            case "esc": return Keys.Escape;
            case "del": return Keys.Delete;
            case "enter": return Keys.Return;
        }
        if (s.Length == 1 && char.IsDigit(s[0])) return Keys.D0 + (s[0] - '0');
        return (Keys)Enum.Parse(typeof(Keys), s, true);
    }

    static void SendCombo(string combo)
    {
        var keys = new List<Keys>();
        foreach (var part in combo.Split('+')) keys.Add(ParseKey(part.Trim()));
        var inputs = new List<Native.INPUT>();
        foreach (var k in keys) inputs.Add(KeyInput(k, false));
        for (int i = keys.Count - 1; i >= 0; i--) inputs.Add(KeyInput(keys[i], true));
        Native.SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf(typeof(Native.INPUT)));
    }

    // Types characters directly, independent of the keyboard layout (German, English, ...).
    static void SendText(string text)
    {
        var inputs = new List<Native.INPUT>();
        foreach (char ch in text)
            for (int up = 0; up < 2; up++)
            {
                var input = new Native.INPUT { type = 1 };
                input.ki.wScan = ch;
                input.ki.dwFlags = 0x0004u | (up == 1 ? 0x0002u : 0); // KEYEVENTF_UNICODE
                input.ki.extra = InjectedTag;
                inputs.Add(input);
            }
        Native.SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf(typeof(Native.INPUT)));
    }

    static Native.INPUT KeyInput(Keys k, bool up)
    {
        var input = new Native.INPUT { type = 1 };
        input.ki.wVk = (ushort)k;
        input.ki.wScan = (ushort)Native.MapVirtualKey((uint)k, 0);
        input.ki.dwFlags = (up ? 0x0002u : 0) | (Extended.Contains(k) ? 0x0001u : 0);
        input.ki.extra = InjectedTag;
        return input;
    }

    [STAThread]
    static void Main()
    {
        bool created;
        using (new Mutex(true, "OfficeKeyboardHelper_SingleInstance", out created))
        {
            if (!created) return;
            Application.EnableVisualStyles();
            Application.Run(new OfficeKeyboard());
        }
    }

    const string DefaultConfig =
@"# Office Keyboard (RT9450) helper - settings
# Saved changes are picked up automatically.
#
# Format:   KeyName = action
# Actions:  keys <combo>     e.g.  keys ctrl+shift+z   (names: ctrl, alt, shift, win, a-z, 0-9, F1-F24, Tab, Delete, ...)
#           run <program or URL> [arguments]
#           text <characters> type these characters, e.g.  text ()
#           lock             lock the PC
#           none             do nothing (use for keys Windows already handles)
# Keys this file does not mention are written to OfficeKeyboard.log when pressed.

[Wheel]
WheelStep   = 120          # 120 = one standard mouse-wheel notch (3 lines in most apps)
WheelAccel  = 1, 1, 2, 3   # multiplier by spin speed (slow ... fast)
WheelInvert = false

[Troubleshooting]
LogKeys     = false        # true = write every special-key press to OfficeKeyboard.log

[Left side]
Cut         = keys ctrl+x
Copy        = keys ctrl+c
Paste       = keys ctrl+v
Undo        = keys ctrl+z
Redo        = keys ctrl+y
NextApp     = keys alt+tab
PreviousApp = keys alt+shift+tab
Back        = none         # works in Windows already
Forward     = none         # works in Windows already

[Top row]
Word        = run winword
Excel       = run excel
WebHome     = none         # works in Windows already
Mail        = none         # works in Windows already
Calendar    = run outlook /select outlook:calendar
MyDocuments = run explorer shell:Personal
Calculator  = none         # works in Windows already
LogOff      = lock
Mute        = none         # works in Windows already
VolumeDown  = none         # works in Windows already
VolumeUp    = none         # works in Windows already

[F keys with F-Lock off]
Help        = keys F1
OfficeHome  = run explorer shell:AppsFolder\Microsoft.MicrosoftOfficeHub_8wekyb3d8bbwe!Microsoft.MicrosoftOfficeHub   # F2 - opens the Microsoft 365 (Office) app
TaskPane    = keys ctrl+F1           # F3 - Aufgabenbereich (Office task pane / ribbon)
New         = keys ctrl+n
Open        = keys ctrl+o
Close       = keys ctrl+w
Reply       = keys ctrl+r            # Outlook: reply
ForwardMail = keys ctrl+f            # Outlook: forward
Send        = keys alt+s             # Outlook: send
Spell       = keys F7
Save        = keys ctrl+s
Print       = keys ctrl+p

[Keys above the number pad  (Backspace there works in Windows already)]
Equals      = text =
OpenParen   = text (
CloseParen  = text )
";
}
