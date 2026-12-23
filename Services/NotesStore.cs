using System.IO;
using System.Text.Json;

namespace DynamicIsland.Services;

public sealed class Note
{
    public string Text { get; set; } = "";
    public DateTime Created { get; set; } = DateTime.Now;
}

/// <summary>Quick notes, kept in %APPDATA%\DynamicIsland\notes.json.</summary>
public static class NotesStore
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DynamicIsland", "notes.json");

    public static List<Note> Notes { get; } = Load();

    private static List<Note> Load()
    {
        try
        {
            if (File.Exists(FilePath)) return JsonSerializer.Deserialize<List<Note>>(File.ReadAllText(FilePath)) ?? [];
        }
        catch (Exception ex)
        {
            Log.Write("notes: read: " + ex.GetType().Name + ": " + ex.Message);
            // kept aside: the next save must not write an empty list over notes that couldn't be read
            try { File.Copy(FilePath, FilePath + ".broken-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"), overwrite: false); } catch { /* nothing to keep */ }
        }
        return [];
    }

    public static void Save()
    {
        if (Settings.ReadOnly) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            // written whole to a file beside it, then put in its place: a crash mid-write never leaves half a file
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Notes, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch (Exception ex) { Log.Write("notes: save: " + ex.GetType().Name + ": " + ex.Message); }
    }
}
