using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DynamicIsland.Services;

/// <summary>
/// Adds / removes the island's hook in Google Antigravity's global hooks file (~/.gemini/config/hooks.json; the
/// app, the IDE and the CLI all read it). Antigravity's hooks have a Stop event when the agent's run ends, with
/// whether it is fully done: the island says "Antigravity finished" then. There is no event for a request to
/// approve something, so the island can't answer those. The file maps a hook's name to its events: ours is
/// "atoll" ("atoll-2" if someone else's is called that), and only an entry whose command is the island's is ever touched.
/// </summary>
public static class AntigravityHooks
{
    private const string Name = "atoll";

    private static string HooksPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".gemini", "config", "hooks.json");

    public static bool IsInstalled
    {
        get
        {
            try { return File.Exists(HooksPath) && Ours(File.ReadAllText(HooksPath)); }
            catch { return false; }
        }
    }

    /// <summary>The command our Stop hook runs, as written in the file.</summary>
    public static string? InstalledCommand() => CommandIn(Load());

    internal static string? CommandIn(JsonObject root) =>
        root.Select(e => (e.Value as JsonObject)?["Stop"] as JsonArray).OfType<JsonArray>().SelectMany(a => a)
            .Select(h => h?["command"] is JsonValue v && v.TryGetValue<string>(out var c) ? c : null).FirstOrDefault(Ours);

    public static void Install()
    {
        ClaudeHooks.CopyScriptIfUsed();
        var root = Load();
        Put(root, ClaudeHooks.HookCommand("Stop", "antigravity"));
        Save(root);
    }

    /// <summary>Ours in place of the one before; an "atoll" that isn't ours (the user's, another tool's) stays as it is.</summary>
    internal static void Put(JsonObject root, string command)
    {
        RemoveOurs(root);
        var key = Name;
        for (int i = 2; root.ContainsKey(key); i++) key = Name + "-" + i;
        root[key] = new JsonObject
        {
            ["enabled"] = true,
            ["Stop"] = new JsonArray
            {
                new JsonObject { ["type"] = "command", ["command"] = command, ["timeout"] = 10 },
            },
        };
    }

    public static void Uninstall()
    {
        if (!File.Exists(HooksPath)) return;
        var root = Load();
        RemoveOurs(root);
        Save(root);
    }

    internal static void RemoveOurs(JsonObject root)
    {
        foreach (var (key, value) in root.ToList())
            if (Ours(value?.ToJsonString())) root.Remove(key);
    }

    // with a space in its path the exe is written in its 8.3 form (DYNAMI~1.EXE, see HookCommand), which IsOurs
    // can't tell by name: then it is ours by what it is asked
    private static bool Ours(string? text) => ClaudeHooks.IsOurs(text) ||
        text != null && text.Contains("--hook", StringComparison.Ordinal) && text.Contains("--src antigravity", StringComparison.Ordinal);

    private static JsonObject Load()
    {
        if (!File.Exists(HooksPath)) return new JsonObject();
        var text = File.ReadAllText(HooksPath);
        if (string.IsNullOrWhiteSpace(text)) return new JsonObject();
        return JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject
               ?? throw new InvalidDataException(L.T("hooks.json не является JSON-объектом"));
    }

    private static void Save(JsonObject root)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(HooksPath)!);
        var backup = HooksPath + ".before-atoll";
        if (File.Exists(HooksPath) && !File.Exists(backup)) File.Copy(HooksPath, backup);
        File.WriteAllText(HooksPath, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }
}
