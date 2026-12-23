using System.Text.Json.Nodes;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>Antigravity's Stop hook: "finished" only when it is done for good.</summary>
public class AntigravityTests
{
    private static JsonObject Stop(string reason, bool idle = true, bool goingOn = false, string error = "") => new()
    {
        ["hookEventName"] = "Stop", ["conversationId"] = "c1", ["workspacePaths"] = new JsonArray("D:\\code\\shop"), ["cwd"] = "",
        ["lastUserInput"] = "Add a dark theme", ["terminationReason"] = reason, ["fullyIdle"] = idle, ["continuationActive"] = goingOn, ["error"] = error,
    };

    [Fact]
    public void Done_for_good_says_finished_with_the_task()
    {
        var n = ClaudeBridge.AntigravityNotice(Stop("NO_TOOL_CALL"), "shop");
        Assert.NotNull(n);
        Assert.Equal("stop", n.Kind);
        Assert.Equal("Antigravity", n.Agent);
        Assert.Equal("Add a dark theme", n.Message);
        Assert.Equal("shop", n.Project);
    }

    [Fact]
    public void A_run_that_goes_on_or_was_cancelled_says_nothing()
    {
        Assert.Null(ClaudeBridge.AntigravityNotice(Stop("NO_TOOL_CALL", goingOn: true), "shop"));
        Assert.Null(ClaudeBridge.AntigravityNotice(Stop("NO_TOOL_CALL", idle: false), "shop"));
        Assert.Null(ClaudeBridge.AntigravityNotice(Stop("USER_CANCELED"), "shop"));
    }

    [Fact]
    public void A_broken_run_says_so()
    {
        var n = ClaudeBridge.AntigravityNotice(Stop("ERROR", error: "quota exceeded"), "shop");
        Assert.NotNull(n);
        Assert.Equal("error", n.Kind);
        Assert.Equal("quota exceeded", n.Message);
    }

    private const string Ours = @"C:\Users\a\AppData\Local\Programs\DynamicIsland\DynamicIsland.exe --hook Stop --src antigravity";

    private static JsonObject Hook(string command) => new()
    {
        ["enabled"] = true, ["Stop"] = new JsonArray(new JsonObject { ["type"] = "command", ["command"] = command }),
    };

    private static string? CommandOf(JsonObject root, string key) => root[key]?["Stop"]?[0]?["command"]?.GetValue<string>();

    [Fact]
    public void Someone_elses_atoll_entry_is_kept_and_ours_goes_beside_it()
    {
        var root = new JsonObject { ["atoll"] = Hook(@"node C:\tools\atoll-notify.js") };
        AntigravityHooks.Put(root, Ours);
        AntigravityHooks.Put(root, Ours);   // installed again (a new version): still one of ours
        Assert.Equal(@"node C:\tools\atoll-notify.js", CommandOf(root, "atoll"));
        Assert.Equal(Ours, CommandOf(root, "atoll-2"));
        Assert.Equal(2, root.Count);
        Assert.Equal(Ours, AntigravityHooks.CommandIn(root));

        AntigravityHooks.RemoveOurs(root);   // uninstalled
        Assert.Equal(@"node C:\tools\atoll-notify.js", CommandOf(root, "atoll"));
        Assert.Single(root);
        Assert.Null(AntigravityHooks.CommandIn(root));
    }

    [Fact]
    public void Our_own_atoll_entry_is_replaced_in_place()
    {
        // the one before was written with the exe's 8.3 path (a space in the user's folder)
        var root = new JsonObject { ["atoll"] = Hook(@"C:\Users\JOHNSM~1\AppData\Local\Programs\DYNAMI~1\DYNAMI~1.EXE --hook Stop --src antigravity"), ["lint"] = Hook("npx eslint .") };
        AntigravityHooks.Put(root, Ours);
        Assert.Equal(Ours, CommandOf(root, "atoll"));
        Assert.Equal("npx eslint .", CommandOf(root, "lint"));
        Assert.Equal(2, root.Count);
    }
}
