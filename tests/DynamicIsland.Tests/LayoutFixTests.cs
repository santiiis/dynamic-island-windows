using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public class LayoutFixTests
{
    private static readonly LayoutFix.Layout En = LayoutFix.Layout.FromRows("en",
        "`1234567890-=qwertyuiop[]\\asdfghjkl;'zxcvbnm,./",
        "~!@#$%^&*()_+QWERTYUIOP{}|ASDFGHJKL:\"ZXCVBNM<>?");
    private static readonly LayoutFix.Layout Ru = LayoutFix.Layout.FromRows("ru",
        "ё1234567890-=йцукенгшщзхъ\\фывапролджэячсмитьбю.",
        "Ё!\"№;%:?*()_+ЙЦУКЕНГШЩЗХЪ/ФЫВАПРОЛДЖЭЯЧСМИТЬБЮ,");
    private static readonly LayoutFix.Layout Uk = LayoutFix.Layout.FromRows("uk",
        "'1234567890-=йцукенгшщзхї\\фівапролджєячсмитьбю.",
        "₴!\"№;%:?*()_+ЙЦУКЕНГШЩЗХЇ/ФІВАПРОЛДЖЄЯЧСМИТЬБЮ,");

    // a tiny dictionary instead of Windows' spell checker
    private static readonly Dictionary<string, HashSet<string>> Words = new()
    {
        ["en"] = new(StringComparer.OrdinalIgnoreCase) { "hello", "world", "the", "test", "to", "don't", "ok", "exe", "is", "it", "hi" },
        ["ru"] = new(StringComparer.OrdinalIgnoreCase) { "привет", "как", "дела", "не", "знаю", "я", "и", "так", "ещё", "делаю", "учу", "фал", "Москва", "расскажи", "тест" },
        ["uk"] = new(StringComparer.OrdinalIgnoreCase) { "привіт", "як", "справи", "так", "п'ять" },
    };

    private static bool IsWord(LayoutFix.Layout l, string w) => Words[l.Name].Contains(w);

    /// <summary>The keys that type <paramref name="text"/> in <paramref name="layout"/> (a space ends it unless told otherwise).</summary>
    private static List<LayoutFix.Key> Keys(LayoutFix.Layout layout, string text, bool caps = false)
    {
        var keys = new List<LayoutFix.Key>();
        foreach (var c in text)
        {
            if (c == ' ') { keys.Add(new LayoutFix.Key(LayoutFix.Space, false, false)); continue; }
            bool found = false;
            for (byte scan = 0; scan < 0x60 && !found; scan++)
                foreach (var shift in new[] { false, true })
                    if (layout.Char(new LayoutFix.Key(scan, shift, caps)) == c) { keys.Add(new LayoutFix.Key(scan, shift, caps)); found = true; break; }
            Assert.True(found, $"no key for '{c}'");
        }
        return keys;
    }

    private static LayoutFix.Fix? Decide(LayoutFix.Layout typed, string text, IReadOnlySet<string>? keep = null, params LayoutFix.Layout[] others) =>
        LayoutFix.Decide(Keys(typed, text), typed, others.Length > 0 ? others : typed == En ? [Ru] : [En], IsWord, keep);

    [Fact]
    public void ScriptsAreToldApart()
    {
        Assert.Equal("Latin", En.Script);
        Assert.Equal("Cyrillic", Ru.Script);
        Assert.Equal("Cyrillic", Uk.Script);
    }

    [Fact]
    public void RussianTypedInEnglishIsFixed()
    {
        var fix = Decide(En, "ghbdtn ");
        Assert.NotNull(fix);
        Assert.Equal(7, fix!.Delete);
        Assert.Equal("привет ", fix.Text);
        Assert.Equal("ghbdtn", fix.Typed);
        Assert.Equal("привет", fix.Meant);
        Assert.Equal("ghbdtn", fix.Word);
        Assert.Same(Ru, fix.To);
    }

    [Fact]
    public void EnglishTypedInRussianIsFixed()
    {
        var fix = Decide(Ru, "руддщ ");
        Assert.Equal("hello ", fix?.Text);
    }

    [Fact]
    public void ARightWordStays()
    {
        Assert.Null(Decide(En, "hello "));
        Assert.Null(Decide(Ru, "привет "));
        Assert.Null(Decide(En, "qwzx "));   // nothing in either
    }

    [Fact]
    public void PunctuationGoesOverToo()
    {
        // "привет," is typed with Shift+/ in Russian: "?" in English
        Assert.Equal("привет, ", Decide(En, "ghbdtn? ")?.Text);
        // "." in English is «ю» in Russian: "ltkf." is «делаю»
        Assert.Equal("делаю ", Decide(En, "ltkf. ")?.Text);
        Assert.Equal("Привет! ", Decide(En, "Ghbdtn! ")?.Text);
    }

    [Fact]
    public void CapitalsAreKept()
    {
        Assert.Equal("ПРИВЕТ ", Decide(En, "GHBDTN ")?.Text);
        Assert.Equal("Москва ", Decide(En, "Vjcrdf ")?.Text);
        Assert.Null(Decide(En, "gHBDTN "));   // a Caps Lock slip, not a layout one
    }

    [Fact]
    public void CapsLockTypesCapitals()
    {
        var keys = Keys(En, "GHBDTN ", caps: true);
        Assert.All(keys.Take(6), k => Assert.False(k.Shift));
        Assert.Equal("ПРИВЕТ ", LayoutFix.Decide(keys, En, [Ru], IsWord)?.Text);
    }

    [Fact]
    public void ShortWordsComeAlongWithALongOne()
    {
        // the full stop key is «ю» in Russian: "pyf." is «знаю»
        var fix = Decide(En, "z yt pyf. ");
        Assert.Equal("я не знаю ", fix?.Text);
        Assert.Equal(10, fix?.Delete);
        Assert.Equal("z yt pyf.", fix?.Typed);
    }

    [Fact]
    public void ShortWordsAloneStay()
    {
        Assert.Null(Decide(En, "yt "));    // «не»: two letters are too few to be sure
        Assert.Null(Decide(En, "f "));
        Assert.Equal("как ", Decide(En, "rfr ")?.Text);   // a common three-letter word is enough
        Assert.Null(Decide(En, "exe "));   // «учу» is a word, but "exe" is no slip
        Assert.Null(Decide(En, "afk "));   // «фал» is a word, but not a common one
    }

    [Fact]
    public void ARightWordBeforeStops()
    {
        // "ok" was meant: the fix doesn't reach back over it
        var fix = Decide(En, "ok rfr ltkf ");
        Assert.Equal("как дела ", fix?.Text);
        Assert.Equal(9, fix?.Delete);
    }

    [Fact]
    public void DigitsAreNoWords()
    {
        Assert.Null(Decide(En, "ghbdtn1 "));
        Assert.Equal("дела ", Decide(En, "12 ltkf ")?.Text);   // the number stays out of it
    }

    [Fact]
    public void SignsAtTheEndsCanBeLetters()
    {
        // "to`" is no English: the backtick is «ё»
        Assert.Equal("ещё ", Decide(En, "to` ")?.Text);
        // "don't" typed in Russian
        Assert.Equal("don't ", Decide(Ru, "вщтэе ")?.Text);
    }

    [Fact]
    public void KeptWordsStay()
    {
        var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "GHBDTN" };
        Assert.Null(Decide(En, "ghbdtn ", keep));
    }

    [Fact]
    public void UkrainianIsTold()
    {
        Assert.Equal("привіт ", Decide(En, "ghbdsn ", null, Ru, Uk)?.Text);
        Assert.Equal("привет ", Decide(En, "ghbdtn ", null, Ru, Uk)?.Text);
        Assert.Equal("п'ять ", Decide(En, "g`znm ", null, Uk)?.Text);
    }

    [Fact]
    public void AfterAFix_UkrainianWithNoDictionaryGoesOnInUkrainian()
    {
        var keys = Keys(En, "nfr ");
        var fix = LayoutFix.Decide(keys, En, [Ru], IsWord)!;
        Assert.Equal("так ", fix.Text);
        Assert.Same(Uk, LayoutFix.GoOnIn(fix, keys, Uk, _ => false));
        Assert.Same(Ru, LayoutFix.GoOnIn(fix, keys, Uk, l => l == Uk));   // with a dictionary of its own it had its say
        Assert.Same(Ru, LayoutFix.GoOnIn(fix, keys, Ru, _ => false));
        Assert.Same(Ru, LayoutFix.GoOnIn(fix, keys, null, _ => false));
        Assert.Same(Ru, LayoutFix.GoOnIn(fix, keys, En, _ => false));     // another script
        var still = Keys(En, "to` ");
        var yet = LayoutFix.Decide(still, En, [Ru], IsWord)!;
        Assert.Same(Ru, LayoutFix.GoOnIn(yet, still, Uk, _ => false));     // «ещё» is «ещ'» in Ukrainian
    }

    [Fact]
    public void OnlyAfterASpace()
    {
        Assert.Null(LayoutFix.Decide(Keys(En, "ghbdtn"), En, [Ru], IsWord));
    }

    [Fact]
    public void TwoSpacesEndTheLookBack()
    {
        var fix = Decide(En, "yt  pyf. ");
        Assert.Equal("знаю ", fix?.Text);
        Assert.Equal(5, fix?.Delete);
    }

    [Fact]
    public void ByHandTheLastWordGoesOver()
    {
        var fix = LayoutFix.Manual(Keys(En, "ok b "), En, Ru);
        Assert.Equal(2, fix?.Delete);
        Assert.Equal("и ", fix?.Text);
        var typing = LayoutFix.Manual(Keys(En, "ok nl"), En, Ru);
        Assert.Equal(2, typing?.Delete);
        Assert.Equal("тд", typing?.Text);
        Assert.Null(LayoutFix.Manual(Keys(En, " "), En, Ru));
    }

    [Fact]
    public void TypingKeys()
    {
        Assert.True(LayoutFix.Typing(0x10));    // Q
        Assert.True(LayoutFix.Typing(0x33));    // ,
        Assert.True(LayoutFix.Typing(0x29));    // `
        Assert.False(LayoutFix.Typing(0x1C));   // Enter
        Assert.False(LayoutFix.Typing(0x39));   // Space
        Assert.False(LayoutFix.Typing(0x0F));   // Tab
    }
}
