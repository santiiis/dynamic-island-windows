using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace DynamicIsland.Services;

/// <summary>
/// The layout fix at work. A low-level keyboard hook notes which keys are pressed — only in memory, only the last
/// few words, never written anywhere — and when a word ended by a space was typed in the wrong layout, the word is
/// deleted and typed again in the right one, and the window's layout switches. Pause, or a click on the island's
/// note, puts it back as typed. Never in terminals, remote desktops, password managers, password fields, windows
/// run as administrator, or the programs the user listed.
/// </summary>
public sealed class LayoutFixer
{
    // marks the keys typed here, so the hook lets them by ("ATOL")
    private static readonly IntPtr Magic = 0x41544F4C;

    private const int WH_KEYBOARD_LL = 13, WM_KEYDOWN = 0x100, WM_SYSKEYDOWN = 0x104, WM_INPUT = 0xFF, WM_INPUTLANGCHANGEREQUEST = 0x50;
    private const uint WM_QUIT = 0x12, LLKHF_EXTENDED = 0x01, LLKHF_INJECTED = 0x10, LLKHF_ALTDOWN = 0x20, KEYEVENTF_KEYUP = 0x2, KEYEVENTF_UNICODE = 0x4;
    private const int VK_BACK = 0x08, VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12, VK_PAUSE = 0x13, VK_CAPITAL = 0x14,
                      VK_SPACE = 0x20, VK_LWIN = 0x5B, VK_RWIN = 0x5C, VK_LSHIFT = 0xA0, VK_RSHIFT = 0xA1;

    // typing there isn't text to fix: terminals, remote desktops and virtual machines (the keys go on to another
    // computer with its own layout), password managers
    private static readonly HashSet<string> NeverIn = new(StringComparer.OrdinalIgnoreCase)
    {
        "windowsterminal", "wt", "cmd", "powershell", "pwsh", "conhost", "openconsole", "mintty", "alacritty", "wezterm-gui",
        "kitty", "tabby", "hyper", "putty", "mobaxterm", "termius", "mstsc", "msrdc", "vmconnect", "vmware", "vmware-vmx",
        "virtualboxvm", "anydesk", "teamviewer", "rustdesk", "parsecd", "keepass", "keepassxc", "1password", "bitwarden",
        "enpass", "dashlane", "keeper",
    };

    private static readonly uint OwnPid = (uint)Environment.ProcessId;
    private static readonly bool OwnElevated = Native.IsElevated(OwnPid) == true;

    /// <summary>A word was fixed: what was typed, what it became. On the fixer's own thread.</summary>
    public event Action<string, string>? Fixed;
    /// <summary>A fixed word was put back as typed (it is never to be fixed again). On the fixer's own thread.</summary>
    public event Action<string>? Undone;

    private volatile IReadOnlySet<string> _keep = new HashSet<string>();
    private volatile HashSet<string> _skipApps = new(StringComparer.OrdinalIgnoreCase);
    private volatile bool _recheck;
    private Run? _run;

    /// <summary>Words never fixed (compared ignoring case).</summary>
    public IReadOnlySet<string> Keep { set => _keep = value; }

    /// <summary>Programs (exe names without ".exe") where nothing is fixed.</summary>
    public IEnumerable<string> SkipApps
    {
        set { _skipApps = new HashSet<string>(value, StringComparer.OrdinalIgnoreCase); _recheck = true; }
    }

    public bool Running => _run != null;

    public void Start() => _run ??= new Run(this);

    public void Stop()
    {
        _run?.Stop();
        _run = null;
    }

    /// <summary>The word fixed last goes back as it was typed (the island's note was clicked).</summary>
    public void Undo() => _run?.PostUndo();

    private void OnFixed(string typed, string meant) => Fixed?.Invoke(typed, meant);
    private void OnUndone(string word) => Undone?.Invoke(word);

    /// <summary>Not in this window: ours, a terminal, a listed program, one run as administrator (it wouldn't let our keys in).</summary>
    private bool Skip(IntPtr window)
    {
        if (window == IntPtr.Zero) return true;
        Native.GetWindowThreadProcessId(window, out uint pid);
        if (pid == OwnPid) return true;
        var exe = Path.GetFileNameWithoutExtension(Native.ProcessPath(pid));
        if (exe.Length == 0 || NeverIn.Contains(exe) || _skipApps.Contains(exe)) return true;
        if (!OwnElevated && Native.IsElevated(pid) != false) return true;
        return Native.ClassName(window) is "ConsoleWindowClass" or "CASCADIA_HOSTING_WINDOW_CLASS";
    }

    /// <summary>What every key types in this layout, read from Windows itself (any variant: "Ukrainian (Enhanced)", "Russian - Typewriter").</summary>
    internal static LayoutFix.Layout? Build(IntPtr layout)
    {
        string name;
        try { name = new CultureInfo((int)((long)layout & 0xFFFF)).TwoLetterISOLanguageName; }
        catch (CultureNotFoundException) { return null; }
        var chars = new char[0x60, 4];
        var state = new byte[256];
        var buffer = new StringBuilder(8);
        for (uint scan = 1; scan < 0x60; scan++)
        {
            if (!LayoutFix.Typing(scan)) continue;
            uint vk = Native.MapVirtualKeyEx(scan, 1, layout);   // MAPVK_VSC_TO_VK
            if (vk == 0) continue;
            for (int v = 0; v < 4; v++)
            {
                Array.Clear(state);
                if ((v & 1) != 0) state[VK_SHIFT] = 0x80;
                if ((v & 2) != 0) state[VK_CAPITAL] = 0x01;
                buffer.Clear();
                // flag 4: a dead key half-pressed in this thread's keyboard state stays as it was
                int n = Native.ToUnicodeEx(vk, scan, state, buffer, buffer.Capacity, 4, layout);
                chars[scan, v] = n == 1 && !char.IsControl(buffer[0]) ? buffer[0] : '\0';
            }
        }
        return new LayoutFix.Layout(name, layout, chars);
    }

    /// <summary>The user's layouts: the language, its letters, and whether Windows has a dictionary for it.</summary>
    public static List<(string Name, string Script, bool Dictionary)> Languages()
    {
        var spelling = new Spelling();
        var list = new List<(string Name, string Script, bool Dictionary)>();
        foreach (var hkl in Native.KeyboardLayouts())
        {
            if (Build(hkl) is not { } layout) continue;
            int lang = (int)((long)hkl & 0xFFFF);
            var culture = new CultureInfo(lang);
            var name = (culture.Parent.NativeName.Length > 0 ? culture.Parent : culture).NativeName;
            if (name.Length > 0) name = char.ToUpper(name[0], culture) + name[1..];
            if (list.Any(x => x.Name == name)) continue;
            list.Add((name, layout.Script, spelling.DictionaryFor(lang) != null));
        }
        return list;
    }

    private enum JobKind { Check, Pause, Undo }

    private sealed record Job(JobKind Kind, LayoutFix.Key[] Keys, IntPtr Layout, IntPtr Window, IntPtr Focus, long Real, int Clicks);

    /// <summary>How to put a fix back: delete what was typed in its place, type the original, switch back.</summary>
    private sealed record Replaced(IntPtr Window, IntPtr Focus, long Real, int Clicks, string Typed, int Shown, IntPtr Back, string? Learn);

    /// <summary>One run between Start and Stop: the hook's thread and the thread that decides and types.</summary>
    private sealed class Run
    {
        private readonly LayoutFixer _owner;
        private readonly BlockingCollection<Job> _jobs = new();
        private readonly ManualResetEventSlim _ready = new();
        private uint _hookThread;

        // both threads: real key presses and clicks so far (the fix types only if none came after the word), and
        // "the words noted are stale" (it typed)
        private long _real;
        private int _clicks, _resetAsked;

        // the hook's thread only
        private readonly List<LayoutFix.Key> _keys = new(96);
        private IntPtr _window, _focus, _layout;
        private bool _skip, _pauseHeld, _failed;
        private int _clicksSeen;
        private Native.HookProc? _proc;   // kept here: Windows calls it
        private IntPtr _raw;

        // the deciding thread only
        private readonly Dictionary<IntPtr, LayoutFix.Layout?> _layouts = [];
        private readonly Dictionary<LayoutFix.Layout, string?> _dictionaries = [];
        private readonly Dictionary<string, IntPtr> _usedLast = [];   // a script → its layout used last
        private IntPtr[] _installed = [];
        private DateTime _installedAt;
        private Replaced? _last;
        private Spelling? _spelling;

        public Run(LayoutFixer owner)
        {
            _owner = owner;
            new Thread(Work) { IsBackground = true, Name = "layout fix" }.Start();
            new Thread(Hook) { IsBackground = true, Name = "layout fix hook" }.Start();
            _ready.Wait(2000);
        }

        public void Stop()
        {
            if (_hookThread != 0) Native.PostThreadMessage(_hookThread, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
            _jobs.CompleteAdding();
        }

        public void PostUndo() => Post(new Job(JobKind.Undo, [], IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, 0));

        private void Post(Job job)
        {
            if (_jobs.IsAddingCompleted) return;
            try { _jobs.Add(job); }
            catch (InvalidOperationException) { }   // stopping
        }

        // ------------------------------------------------------------ the hook's thread

        private void Hook()
        {
            _hookThread = Native.GetCurrentThreadId();
            _proc = OnHook;
            var hook = Native.SetWindowsHookEx(WH_KEYBOARD_LL, _proc, Native.GetModuleHandle(null), 0);
            if (hook == IntPtr.Zero) Log.Write("layout fix: no keyboard hook (" + Marshal.GetLastWin32Error() + ")");
            // a click may move the caret: clicks come as raw input, which (unlike a mouse hook) never holds the mouse up
            var sink = Native.CreateWindowEx(0, "Static", "", 0, 0, 0, 0, 0, new IntPtr(-3), IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);   // HWND_MESSAGE
            var mouse = new Native.RAWINPUTDEVICE { usUsagePage = 1, usUsage = 2, dwFlags = 0x100, hwndTarget = sink };   // RIDEV_INPUTSINK
            bool raw = sink != IntPtr.Zero && Native.RegisterRawInputDevices([mouse], 1, (uint)Marshal.SizeOf<Native.RAWINPUTDEVICE>());
            if (!raw) Log.Write("layout fix: no clicks (" + Marshal.GetLastWin32Error() + ")");
            _raw = Marshal.AllocHGlobal(64);
            _ready.Set();
            try
            {
                while (Native.GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
                {
                    if (msg.message == WM_INPUT) OnRaw(msg.lParam);
                    Native.DispatchMessage(ref msg);
                }
            }
            finally
            {
                if (hook != IntPtr.Zero) Native.UnhookWindowsHookEx(hook);
                if (raw) Native.RegisterRawInputDevices([new Native.RAWINPUTDEVICE { usUsagePage = 1, usUsage = 2, dwFlags = 0x1 }], 1, (uint)Marshal.SizeOf<Native.RAWINPUTDEVICE>());   // RIDEV_REMOVE
                if (sink != IntPtr.Zero) Native.DestroyWindow(sink);
                Marshal.FreeHGlobal(_raw);
                _keys.Clear();
            }
        }

        private void OnRaw(IntPtr handle)
        {
            uint size = 64;
            if (Native.GetRawInputData(handle, 0x10000003, _raw, ref size, 24) == uint.MaxValue) return;   // RID_INPUT, the x64 header
            if (Marshal.ReadInt32(_raw) != 0) return;   // RIM_TYPEMOUSE
            if ((Marshal.ReadInt16(_raw, 28) & 0x155) != 0 && !OverOwnWindow()) Interlocked.Increment(ref _clicks);   // usButtonFlags: a button went down
        }

        // the island's "put it back" note doesn't take the keyboard (MA_NOACTIVATE): a click there leaves the caret
        // where it was, and must not stop the undo it asks for
        private static bool OverOwnWindow()
        {
            if (!Native.GetCursorPos(out var p)) return false;
            Native.GetWindowThreadProcessId(Native.WindowFromPoint(p), out uint pid);
            return pid == OwnPid;
        }

        private IntPtr OnHook(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code >= 0)
            {
                try
                {
                    // KBDLLHOOKSTRUCT: vkCode, scanCode, flags, time, dwExtraInfo (at 16 on x64)
                    if (OnKey((int)wParam, (uint)Marshal.ReadInt32(lParam), (uint)Marshal.ReadInt32(lParam, 4), (uint)Marshal.ReadInt32(lParam, 8), Marshal.ReadIntPtr(lParam, 16)))
                        return 1;
                }
                catch (Exception e)
                {
                    _keys.Clear();
                    if (!_failed) { _failed = true; Log.Write("layout fix: key: " + e); }
                }
            }
            return Native.CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
        }

        /// <summary>A key: noted, or the words forgotten. True: the key is taken (Pause, when it does something here).</summary>
        private bool OnKey(int message, uint vk, uint scan, uint flags, IntPtr extra)
        {
            bool down = message is WM_KEYDOWN or WM_SYSKEYDOWN;
            if ((flags & LLKHF_INJECTED) != 0)
            {
                // a program typing (the touch keyboard, a remote session, a macro): the field now holds text not seen here
                if (extra != Magic && down) _keys.Clear();
                return false;
            }
            if (vk == VK_PAUSE)
            {
                if (!down) { bool held = _pauseHeld; _pauseHeld = false; return held; }
                var window = Native.GetForegroundWindow();
                if (!Ready(window)) return false;
                Context(window);
                _pauseHeld = true;
                Post(new Job(JobKind.Pause, [.. _keys], _layout, _window, _focus, Interlocked.Read(ref _real), _clicksSeen));
                return true;
            }
            if (!down || vk is VK_SHIFT or VK_LSHIFT or VK_RSHIFT or VK_CAPITAL) return false;   // nothing typed yet
            Interlocked.Increment(ref _real);
            var fg = Native.GetForegroundWindow();
            if (!Ready(fg)) return false;
            Context(fg);
            if ((flags & LLKHF_ALTDOWN) != 0 || Native.KeyDown(VK_CONTROL) || Native.KeyDown(VK_LWIN) || Native.KeyDown(VK_RWIN)) { _keys.Clear(); return false; }   // a shortcut
            bool extended = (flags & LLKHF_EXTENDED) != 0;
            if (vk == VK_BACK)
            {
                if (_keys.Count > 0) _keys.RemoveAt(_keys.Count - 1);
                return false;
            }
            if (vk == VK_SPACE && !extended)
            {
                bool word = _keys.Count > 0 && _keys[^1].Scan != LayoutFix.Space;
                _keys.Add(new LayoutFix.Key(LayoutFix.Space, false, false));
                Trim();
                if (word) Post(new Job(JobKind.Check, [.. _keys], _layout, _window, _focus, Interlocked.Read(ref _real), _clicksSeen));
                return false;
            }
            if (!extended && LayoutFix.Typing(scan))
            {
                _keys.Add(new LayoutFix.Key((byte)scan, Native.KeyDown(VK_SHIFT), (Native.GetKeyState(VK_CAPITAL) & 1) != 0));
                Trim();
                return false;
            }
            _keys.Clear();   // Enter, Tab, the arrows, Delete…: the caret may be anywhere now
            return false;
        }

        /// <summary>May words be noted in this window? Looked up once for each window that comes to the front.</summary>
        private bool Ready(IntPtr window)
        {
            if (window != _window || _owner._recheck)
            {
                _owner._recheck = false;
                _keys.Clear();
                _window = window;
                _skip = _owner.Skip(window);
            }
            return !_skip;
        }

        /// <summary>The control and the layout typed in now: words noted before a change, a click or our own typing don't count.</summary>
        private void Context(IntPtr window)
        {
            if (Interlocked.Exchange(ref _resetAsked, 0) == 1) _keys.Clear();
            if (_clicks != _clicksSeen) { _clicksSeen = _clicks; _keys.Clear(); }
            uint thread = Native.GetWindowThreadProcessId(window, out _);
            var layout = Native.GetKeyboardLayout(thread);
            var focus = Native.FocusOf(thread);
            if (layout != _layout || focus != _focus) { _keys.Clear(); _layout = layout; _focus = focus; }
        }

        private void Trim()
        {
            if (_keys.Count <= 80) return;
            int cut = _keys.FindIndex(k => k.Scan == LayoutFix.Space);
            if (cut < 0) _keys.Clear(); else _keys.RemoveRange(0, cut + 1);
        }

        // ------------------------------------------------------------ the deciding thread

        private void Work()
        {
            _spelling = new Spelling();
            // the dictionaries load now, not at the first word (that takes a moment, and the next key would come first)
            foreach (var hkl in Installed())
                if (LayoutOf(hkl) is { } l && Dictionary(l) is { } tag) _spelling.IsWord(tag, "test");
            foreach (var job in _jobs.GetConsumingEnumerable())
            {
                try
                {
                    switch (job.Kind)
                    {
                        case JobKind.Check: Check(job); break;
                        case JobKind.Pause: if (!PutBack()) ByHand(job); break;
                        case JobKind.Undo: PutBack(); break;
                    }
                }
                catch (Exception e) { Log.Write("layout fix: " + e.GetType().Name + ": " + e.Message); }
            }
        }

        private void Check(Job job)
        {
            var typed = LayoutOf(job.Layout);
            if (typed == null || typed.Script.Length == 0) return;
            _usedLast[typed.Script] = job.Layout;   // one with no dictionary too: the fix may go back to it
            if (Dictionary(typed) == null) return;
            var others = Others(typed, withDictionary: true);
            if (others.Count == 0 || IsPassword(job.Focus)) return;
            var fix = LayoutFix.Decide(job.Keys, typed, others, IsWord, _owner._keep);
            if (fix == null) return;
            var to = LayoutFix.GoOnIn(fix, job.Keys, _usedLast.TryGetValue(fix.To.Script, out var last) ? LayoutOf(last) : null, l => Dictionary(l) != null);
            if (!Type(job.Window, job.Focus, job.Real, job.Clicks, fix.Delete, fix.Text)) return;
            _last = new Replaced(job.Window, job.Focus, job.Real, job.Clicks, fix.Typed + " ", fix.Text.Length, job.Layout, fix.Word);
            Switch(job.Window, job.Focus, to.Handle);
            _owner.OnFixed(fix.Typed, fix.Meant);
        }

        /// <summary>Pause with nothing to put back: the last word goes over into the other layout, whatever it means.</summary>
        private void ByHand(Job job)
        {
            var typed = LayoutOf(job.Layout);
            if (typed == null || typed.Script.Length == 0 || Others(typed, withDictionary: false).FirstOrDefault() is not { } to) return;
            var fix = LayoutFix.Manual(job.Keys, typed, to);
            if (fix == null || !Type(job.Window, job.Focus, job.Real, job.Clicks, fix.Delete, fix.Text)) return;
            var original = typed.Type(job.Keys, job.Keys.Length - fix.Delete, job.Keys.Length)!;
            _last = new Replaced(job.Window, job.Focus, job.Real, job.Clicks, original, fix.Text.Length, job.Layout, null);
            Switch(job.Window, job.Focus, to.Handle);
            _owner.OnFixed(fix.Typed, fix.Meant);
        }

        private bool PutBack()
        {
            var u = _last;
            _last = null;
            if (u == null || !Type(u.Window, u.Focus, u.Real, u.Clicks, u.Shown, u.Typed)) return false;
            Switch(u.Window, u.Focus, u.Back);
            if (u.Learn != null) _owner.OnUndone(u.Learn);
            return true;
        }

        /// <summary>Backspace over what is there and type the text — if no key or click came since, the same control has the keyboard, and no key is held.</summary>
        private bool Type(IntPtr window, IntPtr focus, long real, int clicks, int delete, string text)
        {
            if (Interlocked.Read(ref _real) != real || Volatile.Read(ref _clicks) != clicks || Native.GetForegroundWindow() != window) return false;
            if (Native.FocusOf(Native.GetWindowThreadProcessId(window, out _)) != focus) return false;
            // with Ctrl or Alt held Backspace would be a shortcut (Ctrl+Backspace deletes a word)
            if (Native.KeyDown(VK_CONTROL) || Native.KeyDown(VK_MENU) || Native.KeyDown(VK_LWIN) || Native.KeyDown(VK_RWIN)) return false;
            var inputs = new Native.INPUT[(delete + text.Length) * 2];
            int n = 0;
            for (int i = 0; i < delete; i++)
            {
                inputs[n++] = Input(VK_BACK, 0x0E, 0);
                inputs[n++] = Input(VK_BACK, 0x0E, KEYEVENTF_KEYUP);
            }
            foreach (char c in text)
            {
                inputs[n++] = Input(0, c, KEYEVENTF_UNICODE);
                inputs[n++] = Input(0, c, KEYEVENTF_UNICODE | KEYEVENTF_KEYUP);
            }
            Interlocked.Exchange(ref _resetAsked, 1);
            return Native.SendInput((uint)n, inputs, Marshal.SizeOf<Native.INPUT>()) == n;
        }

        private static Native.INPUT Input(ushort vk, ushort scan, uint flags) =>
            new() { type = 1, u = new Native.INPUTUNION { ki = new Native.KEYBDINPUT { wVk = vk, wScan = scan, dwFlags = flags, dwExtraInfo = Magic } } };

        private static void Switch(IntPtr window, IntPtr focus, IntPtr layout)
        {
            if (layout != IntPtr.Zero) Native.PostMessage(focus != IntPtr.Zero ? focus : window, WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, layout);
        }

        // a Windows edit box for a password; a web page's password field can't be told, but there the fix waits for
        // a space, which a password hardly has
        private static bool IsPassword(IntPtr focus) =>
            focus != IntPtr.Zero && (Native.GetWindowLong(focus, -16) & 0x20) != 0 && Native.ClassName(focus).Contains("edit", StringComparison.OrdinalIgnoreCase);

        private IntPtr[] Installed()
        {
            if (DateTime.UtcNow - _installedAt > TimeSpan.FromMinutes(1)) { _installed = Native.KeyboardLayouts(); _installedAt = DateTime.UtcNow; }
            return _installed;
        }

        /// <summary>The user's layouts with other letters than this one's, of each script the one used last first.</summary>
        private List<LayoutFix.Layout> Others(LayoutFix.Layout typed, bool withDictionary)
        {
            var list = new List<LayoutFix.Layout>();
            foreach (var hkl in Installed())
                if (LayoutOf(hkl) is { } l && l.Script.Length > 0 && l.Script != typed.Script && (!withDictionary || Dictionary(l) != null)) list.Add(l);
            return [.. list.OrderByDescending(l => _usedLast.TryGetValue(l.Script, out var last) && last == l.Handle)];
        }

        private LayoutFix.Layout? LayoutOf(IntPtr hkl)
        {
            if (!_layouts.TryGetValue(hkl, out var l)) _layouts[hkl] = l = Build(hkl);
            return l;
        }

        private string? Dictionary(LayoutFix.Layout l)
        {
            if (!_dictionaries.TryGetValue(l, out var tag)) _dictionaries[l] = tag = _spelling!.DictionaryFor((int)((long)l.Handle & 0xFFFF));
            return tag;
        }

        private bool IsWord(LayoutFix.Layout l, string word) => Dictionary(l) is { } tag && _spelling!.IsWord(tag, word);
    }
}
