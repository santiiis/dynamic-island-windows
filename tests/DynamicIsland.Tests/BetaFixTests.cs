using System.IO;
using System.IO.Compression;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>What the 2.3.0 beta testers found: the timer's pause, ZIP archives.</summary>
public class BetaFixTests
{
    [Fact]
    public void Pausing_a_timer_keeps_the_time_left()
    {
        var t = new TimerService();
        t.SetKind(TimerKind.Timer);
        t.SetDuration(TimeSpan.FromMinutes(2));
        t.Start();
        Thread.Sleep(1200);
        t.Pause();
        Assert.InRange(t.Remaining.TotalSeconds, 110, 119.5);   // not back to 2:00
        t.Start();
        Assert.InRange(t.Remaining.TotalSeconds, 110, 119.5);
    }

    private static string NewDir()
    {
        var d = Path.Combine(Path.GetTempPath(), "atoll-zip-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(d);
        return d;
    }

    [Fact]
    public void A_zip_keeps_empty_folders_and_a_folder_name_with_a_dot()
    {
        var root = NewDir();
        try
        {
            var project = Path.Combine(root, "my.project");
            Directory.CreateDirectory(Path.Combine(project, "empty"));
            File.WriteAllText(Path.Combine(project, "a.txt"), "a");
            var zip = FileDropActions.Zip([project]);
            Assert.Equal("my.project.zip", Path.GetFileName(zip));
            using var a = ZipFile.OpenRead(zip);
            Assert.Contains(a.Entries, e => e.FullName.Replace('\\', '/') == "my.project/a.txt");
            Assert.Contains(a.Entries, e => e.FullName.Replace('\\', '/') == "my.project/empty/");
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Two_files_of_one_name_get_two_names_and_an_old_date_is_no_error()
    {
        var root = NewDir();
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "x")); Directory.CreateDirectory(Path.Combine(root, "y"));
            var one = Path.Combine(root, "x", "same.txt"); var two = Path.Combine(root, "y", "same.txt");
            File.WriteAllText(one, "first"); File.WriteAllText(two, "second");
            File.SetLastWriteTime(two, new DateTime(1979, 1, 1));
            var zip = FileDropActions.Zip([one, two]);
            using var a = ZipFile.OpenRead(zip);
            Assert.Equal(2, a.Entries.Count);
            Assert.Equal(2, a.Entries.Select(e => e.Name).Distinct().Count());
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void A_failed_zip_leaves_nothing_behind()
    {
        var root = NewDir();
        try
        {
            var locked = Path.Combine(root, "locked.txt");
            File.WriteAllText(locked, "data");
            using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None))
                Assert.ThrowsAny<IOException>(() => FileDropActions.Zip([locked]));
            Assert.Empty(Directory.GetFiles(root, "*.zip*"));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void A_zip_never_opens_or_removes_a_part_file_it_did_not_make()
    {
        var root = NewDir();
        try
        {
            var text = Path.Combine(root, "test.txt");
            File.WriteAllText(text, "data");
            var other = Path.Combine(root, "test.zip.part");
            File.WriteAllText(other, "another archive being written");
            var zip = FileDropActions.Zip([text]);
            Assert.Equal("another archive being written", File.ReadAllText(other));
            using var a = ZipFile.OpenRead(zip);
            Assert.Single(a.Entries);

            var locked = Path.Combine(root, "locked.txt");
            File.WriteAllText(locked, "data");
            using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None))
                Assert.ThrowsAny<IOException>(() => FileDropActions.Zip([locked]));
            Assert.Equal("another archive being written", File.ReadAllText(other));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void A_paused_download_is_not_finished_and_a_stranger_is_not_it()   // AT-16
    {
        var root = NewDir();
        try
        {
            var w = new DownloadWatcher(root);
            var done = new List<string>();
            w.Completed += done.Add;
            var a = Path.Combine(root, "A.part");
            File.WriteAllText(a, "half");
            w.Poll();
            File.SetLastWriteTime(a, DateTime.Now.AddMinutes(-3));
            File.WriteAllText(Path.Combine(root, "unrelated.txt"), "x");
            w.Poll();
            Assert.Empty(done);

            var b = Path.Combine(root, "B.part");
            File.WriteAllText(b, "all");
            w.Poll();
            File.Move(b, Path.Combine(root, "B"));
            w.Poll();
            Assert.Equal([Path.Combine(root, "B")], done);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Two_empty_folders_of_one_name_stay_two_folders()
    {
        var root = NewDir();
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "a", "empty"));
            Directory.CreateDirectory(Path.Combine(root, "b", "empty"));
            var zip = FileDropActions.Zip([Path.Combine(root, "a", "empty"), Path.Combine(root, "b", "empty")]);
            using var a = ZipFile.OpenRead(zip);
            Assert.Equal(["empty (2)/", "empty/"], a.Entries.Select(e => e.FullName).Order());
            Assert.All(a.Entries, e => Assert.Equal("", e.Name));
        }
        finally { Directory.Delete(root, true); }
    }
}
