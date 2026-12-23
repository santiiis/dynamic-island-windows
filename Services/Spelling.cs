using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace DynamicIsland.Services;

/// <summary>
/// Windows' own spell checker (the one Edge, Word's web and the touch keyboard use): is this a word in that language?
/// Local, nothing leaves the computer. Use one on one thread.
/// </summary>
public sealed class Spelling
{
    [ComImport, Guid("8E018A9D-2415-4677-BF08-794EA61F94BB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISpellCheckerFactory
    {
        IEnumString SupportedLanguages();
        [return: MarshalAs(UnmanagedType.Bool)] bool IsSupported([MarshalAs(UnmanagedType.LPWStr)] string languageTag);
        ISpellChecker CreateSpellChecker([MarshalAs(UnmanagedType.LPWStr)] string languageTag);
    }

    // only the first two of its methods are called: the rest of the table needn't be spelled out
    [ComImport, Guid("B6FD0B71-E2BC-4653-8D05-F197E412770B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISpellChecker
    {
        IntPtr LanguageTag();
        IEnumSpellingError Check([MarshalAs(UnmanagedType.LPWStr)] string text);
    }

    [ComImport, Guid("803E3BD4-2828-4410-8290-418D1D73C762"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnumSpellingError
    {
        [PreserveSig] int Next(out IntPtr error);   // S_OK with a mistake, S_FALSE (1) when there are none
    }

    private readonly ISpellCheckerFactory? _factory;
    private readonly Dictionary<string, ISpellChecker?> _checkers = new(StringComparer.OrdinalIgnoreCase);
    private List<string>? _supported;

    public Spelling()
    {
        try
        {
            var type = Type.GetTypeFromCLSID(new Guid("7AB36653-1796-484B-BDFA-E74F1DB7C1DC"));
            if (type != null) _factory = (ISpellCheckerFactory?)Activator.CreateInstance(type);
        }
        catch (Exception e) { Log.Write("spelling: " + e.GetType().Name + ": " + e.Message); }
    }

    /// <summary>The languages Windows has a dictionary for ("en-US", "ru-RU"…).</summary>
    public IReadOnlyList<string> Supported()
    {
        if (_supported != null) return _supported;
        _supported = [];
        if (_factory == null) return _supported;
        try
        {
            var e = _factory.SupportedLanguages();
            var one = new string[1];
            while (e.Next(1, one, IntPtr.Zero) == 0) _supported.Add(one[0]);
        }
        catch (Exception ex) { Log.Write("spelling: languages: " + ex.Message); }
        return _supported;
    }

    /// <summary>The dictionary for a keyboard layout's language (LANGID), the same language of another country when that's all there is ("en-GB" → "en-US"), or null.</summary>
    public string? DictionaryFor(int langId)
    {
        string name;
        try { name = new CultureInfo(langId).Name; }
        catch (CultureNotFoundException) { return null; }
        var all = Supported();
        if (all.Contains(name, StringComparer.OrdinalIgnoreCase)) return name;
        var lang = name.Split('-')[0] + "-";
        return all.FirstOrDefault(t => t.Equals(lang + "US", StringComparison.OrdinalIgnoreCase))
            ?? all.FirstOrDefault(t => t.StartsWith(lang, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Is it a word? Capitals are checked as small letters (a checker lets anything in capitals pass).</summary>
    public bool IsWord(string tag, string word)
    {
        if (word.Length == 0) return false;
        var checker = Checker(tag);
        if (checker == null) return false;
        var culture = CultureInfo.GetCultureInfo(tag);
        if (word.Length > 1 && word == word.ToUpper(culture))
        {
            var lower = word.ToLower(culture);
            return Check(checker, lower) || Check(checker, char.ToUpper(lower[0], culture) + lower[1..]);
        }
        return Check(checker, word);
    }

    private static bool Check(ISpellChecker checker, string word)
    {
        var errors = checker.Check(word);
        try
        {
            int hr = errors.Next(out var error);
            if (error != IntPtr.Zero) Marshal.Release(error);
            return hr == 1;
        }
        finally { Marshal.ReleaseComObject(errors); }
    }

    private ISpellChecker? Checker(string tag)
    {
        if (_checkers.TryGetValue(tag, out var c)) return c;
        try { c = _factory != null && _factory.IsSupported(tag) ? _factory.CreateSpellChecker(tag) : null; }
        catch (Exception e) { Log.Write($"spelling: {tag}: {e.Message}"); c = null; }
        return _checkers[tag] = c;
    }
}
