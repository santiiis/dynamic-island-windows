using System.Text;

namespace DynamicIsland.Services;

/// <summary>
/// Text typed in the wrong keyboard layout ("ghbdtn" for «привет», «руддщ» for "hello"): the keys pressed, what they
/// type in another layout, and whether that is the word meant. Pure: the keys, the layouts and the dictionary come
/// from the caller (<see cref="LayoutFixer"/> brings the real ones).
/// </summary>
public static class LayoutFix
{
    public const byte Space = 0x39;

    /// <summary>A key pressed: its place on the keyboard (scan code), with Shift and Caps Lock as they were.</summary>
    public readonly record struct Key(byte Scan, bool Shift, bool Caps);

    /// <summary>The keys that type letters, digits or punctuation: a letter in one layout is often a sign in another.</summary>
    public static bool Typing(uint scan) => scan is >= 0x02 and <= 0x0D or >= 0x10 and <= 0x1B or >= 0x1E and <= 0x29 or >= 0x2B and <= 0x35 or 0x56;

    // the keys of the US rows in order: `1234567890-= qwertyuiop[]\ asdfghjkl;' zxcvbnm,./
    private static readonly byte[] RowScans =
    [
        0x29, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09, 0x0A, 0x0B, 0x0C, 0x0D,
        0x10, 0x11, 0x12, 0x13, 0x14, 0x15, 0x16, 0x17, 0x18, 0x19, 0x1A, 0x1B, 0x2B,
        0x1E, 0x1F, 0x20, 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28,
        0x2C, 0x2D, 0x2E, 0x2F, 0x30, 0x31, 0x32, 0x33, 0x34, 0x35,
    ];

    /// <summary>What each key types in one layout.</summary>
    public sealed class Layout
    {
        // [scan, (Shift ? 1 : 0) | (Caps ? 2 : 0)]; '\0': nothing to rely on (a dead key, two characters, no key)
        private readonly char[,] _chars;

        /// <summary>The language: "en", "ru", "uk"…</summary>
        public string Name { get; }
        /// <summary>"Latin", "Cyrillic", "Greek", or "" for any other.</summary>
        public string Script { get; }
        /// <summary>The Windows layout (HKL); zero for one made from rows.</summary>
        public IntPtr Handle { get; }

        public Layout(string name, IntPtr handle, char[,] chars)
        {
            Name = name;
            Handle = handle;
            _chars = chars;
            Script = ScriptOf(chars);
        }

        /// <summary>A layout from its rows as typed (the US key order), without and with Shift; Caps Lock as Shift for letters.</summary>
        public static Layout FromRows(string name, string lower, string upper)
        {
            if (lower.Length != RowScans.Length || upper.Length != RowScans.Length) throw new ArgumentException("rows: " + RowScans.Length + " keys");
            var chars = new char[0x60, 4];
            for (int i = 0; i < RowScans.Length; i++)
            {
                char lo = lower[i], up = upper[i];
                bool letter = char.IsLetter(lo) && char.ToUpperInvariant(lo) == up;
                chars[RowScans[i], 0] = lo;
                chars[RowScans[i], 1] = up;
                chars[RowScans[i], 2] = letter ? up : lo;
                chars[RowScans[i], 3] = letter ? lo : up;
            }
            return new Layout(name, IntPtr.Zero, chars);
        }

        public char Char(Key k) =>
            k.Scan == Space ? ' ' : k.Scan < _chars.GetLength(0) ? _chars[k.Scan, (k.Shift ? 1 : 0) | (k.Caps ? 2 : 0)] : '\0';

        /// <summary>The text keys[from..to) type here, or null when one of them types nothing to rely on.</summary>
        public string? Type(IReadOnlyList<Key> keys, int from, int to)
        {
            var sb = new StringBuilder(to - from);
            for (int i = from; i < to; i++)
            {
                char c = Char(keys[i]);
                if (c == '\0') return null;
                sb.Append(c);
            }
            return sb.ToString();
        }

        public override string ToString() => Name;

        private static string ScriptOf(char[,] chars)
        {
            int latin = 0, cyrillic = 0, greek = 0;
            foreach (var scan in RowScans)
            {
                if (scan is < 0x10 or > 0x32 || scan is 0x1A or 0x1B or 0x27 or 0x28 or 0x29 or 0x2B) continue;   // the 26 letter keys of every layout
                char c = scan < chars.GetLength(0) ? chars[scan, 0] : '\0';
                if (c is >= 'a' and <= 'z' or >= 'À' and <= 'ɏ') latin++;
                else if (c is >= 'Ѐ' and <= 'ӿ') cyrillic++;
                else if (c is >= 'Ͱ' and <= 'Ͽ') greek++;
            }
            return latin >= 15 ? "Latin" : cyrillic >= 15 ? "Cyrillic" : greek >= 15 ? "Greek" : "";
        }
    }

    /// <summary>Delete <see cref="Delete"/> characters before the caret and type <see cref="Text"/>; <see cref="Typed"/> was meant as <see cref="Meant"/>.</summary>
    public sealed record Fix(int Delete, string Text, string Typed, string Meant, string Word, Layout To);

    // one-letter words: a spell checker takes any letter for one
    private static readonly Dictionary<string, string> OneLetter = new()
    {
        ["en"] = "ai", ["ru"] = "авикосуя", ["uk"] = "авзійоуя", ["be"] = "азійуўя",
    };

    // three-letter words common enough to be fixed on their own; any other short word only beside a longer one
    private static readonly Dictionary<string, HashSet<string>> Common = new()
    {
        ["ru"] = Set("как что это все всё так его она они оно мне нет был уже для вот там кто где еще ещё или тут вам нам вас нас нее неё них чем мой моя мое моё раз два три без под над при про тот той том тем эти эта сам наш ваш ага ого угу ура щас"),
        ["uk"] = Set("що все так був вже для ось там хто або тут чим мій моя моє раз два три без під над при про той цей сам наш ваш нам вам вас нас них ага ого ура"),
        ["en"] = Set("the and for you are not but can get all one was his her has had how who why now new way any our out see use may day too its did yes she him let put say set try ask own few big old far off top run end"),
    };

    private static HashSet<string> Set(string words) => new(words.Split(' '));

    /// <summary>
    /// The keys typed since the last pause, ending with the space that ended a word. A fix when that word is no word in
    /// the layout it was typed in but is one in another (a three-letter one only when it is a common word, a shorter
    /// one never on its own); up to three words before it come along when they too were typed in the wrong layout.
    /// </summary>
    public static Fix? Decide(IReadOnlyList<Key> keys, Layout typed, IReadOnlyList<Layout> others, Func<Layout, string, bool> isWord, IReadOnlySet<string>? keep = null)
    {
        var words = Words(keys);
        if (words.Count == 0) return null;
        var (s0, e0) = words[0];
        var a = typed.Type(keys, s0, e0);
        if (a == null || a.Any(char.IsDigit)) return null;   // a number, a code, a password: not a word
        var (aFrom, aTo) = CoreSpan(a);
        var aCore = a[aFrom..aTo];
        if (keep?.Contains(aCore) == true) return null;

        Layout? to = null;
        bool? typedIsWord = null;
        foreach (var other in others)
        {
            var b = other.Type(keys, s0, e0);
            if (b == null) continue;
            var (bFrom, bTo) = CoreSpan(b);
            var bCore = b[bFrom..bTo];
            if (!Plain(bCore) || !LongEnough(other, bCore)) continue;
            // "to`" in English is «ещё» in Russian: when the other reading takes the signs at the word's ends in as
            // letters, that the rest is a word here too doesn't count
            if (bFrom >= aFrom && bTo <= aTo && (typedIsWord ??= IsWord(typed, aCore, isWord))) return null;
            if (!isWord(other, bCore)) continue;
            to = other;
            break;
        }
        if (to == null) return null;

        int start = s0;
        for (int w = 1; w < words.Count; w++)
        {
            var (s, e) = words[w];
            var pa = typed.Type(keys, s, e);
            var pb = to.Type(keys, s, e);
            if (pa == null || pb == null || pa.Any(char.IsDigit)) break;
            if (pa == pb) continue;   // a dash, an exclamation mark: the same either way
            var paCore = Core(pa);
            var pbCore = Core(pb);
            if (keep?.Contains(paCore) == true || !Plain(pbCore) || IsWord(typed, paCore, isWord) || !IsWord(to, pbCore, isWord)) break;
            start = s;
        }
        return new Fix(keys.Count - start, to.Type(keys, start, keys.Count)!, typed.Type(keys, start, keys.Count - 1)!, to.Type(keys, start, keys.Count - 1)!, aCore, to);
    }

    /// <summary>By hand (Pause): the last word, or the one being typed, over into the other layout whatever it means.</summary>
    public static Fix? Manual(IReadOnlyList<Key> keys, Layout typed, Layout to)
    {
        if (keys.Count == 0) return null;
        int end = keys.Count;
        int last = keys[^1].Scan == Space ? end - 1 : end;   // the word ends before its space, if it has one
        int start = last;
        while (start > 0 && keys[start - 1].Scan != Space) start--;
        if (start == last) return null;
        var a = typed.Type(keys, start, last);
        var b = to.Type(keys, start, end);
        if (a == null || b == null) return null;
        return new Fix(end - start, b, a, b.TrimEnd(), Core(a), to);
    }

    /// <summary>
    /// The layout to go on in after a fix: of that script, the one typed in last, when it has no dictionary to say
    /// otherwise and types the same — "nfr" is «так» in Russian and in Ukrainian alike, and someone writing Ukrainian
    /// with no Ukrainian dictionary goes on in Ukrainian.
    /// </summary>
    public static Layout GoOnIn(Fix fix, IReadOnlyList<Key> keys, Layout? usedLast, Func<Layout, bool> hasDictionary) =>
        usedLast != null && usedLast != fix.To && usedLast.Script == fix.To.Script && !hasDictionary(usedLast)
        && usedLast.Type(keys, keys.Count - fix.Delete, keys.Count) == fix.Text ? usedLast : fix.To;

    /// <summary>The words before the final space, the last one first (at most four; two spaces in a row end them).</summary>
    private static List<(int Start, int End)> Words(IReadOnlyList<Key> keys)
    {
        var words = new List<(int, int)>();
        if (keys.Count < 2 || keys[^1].Scan != Space) return words;
        int e = keys.Count - 1;
        while (words.Count < 4 && e > 0)
        {
            int s = e;
            while (s > 0 && keys[s - 1].Scan != Space) s--;
            if (s == e) break;
            words.Add((s, e));
            e = s - 1;
        }
        return words;
    }

    /// <summary>The word without the signs around it: "привет," → "привет", "(hello)" → "hello".</summary>
    public static string Core(string s)
    {
        var (from, to) = CoreSpan(s);
        return s[from..to];
    }

    private static (int From, int To) CoreSpan(string s)
    {
        int a = 0, b = s.Length;
        while (a < b && !char.IsLetter(s[a])) a++;
        while (b > a && !char.IsLetter(s[b - 1])) b--;
        return (a, b);
    }

    /// <summary>Letters (an apostrophe or a hyphen inside), all small, the first capital, or all capitals.</summary>
    private static bool Plain(string w)
    {
        int letters = 0, upper = 0;
        foreach (var c in w)
        {
            if (char.IsLetter(c)) { letters++; if (char.IsUpper(c)) upper++; }
            else if (c is not ('\'' or '’' or 'ʼ' or '-')) return false;
        }
        if (letters == 0) return false;
        return upper == 0 || upper == letters && letters > 1 || upper == 1 && char.IsUpper(w[0]);
    }

    private static bool LongEnough(Layout l, string w)
    {
        int letters = w.Count(char.IsLetter);
        return letters >= 4 || letters == 3 && Common.TryGetValue(l.Name, out var common) && common.Contains(w.ToLowerInvariant());
    }

    private static bool IsWord(Layout l, string w, Func<Layout, string, bool> isWord)
    {
        if (!Plain(w)) return false;
        if (w.Length == 1 && OneLetter.TryGetValue(l.Name, out var ones)) return ones.Contains(char.ToLowerInvariant(w[0]));
        return isWord(l, w);
    }
}
