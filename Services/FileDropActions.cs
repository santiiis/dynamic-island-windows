using System.Collections.Specialized;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using global::Windows.ApplicationModel.DataTransfer;
using global::Windows.Storage;

namespace DynamicIsland.Services;

/// <summary>What you can do with files dropped on the island.</summary>
public static class FileDropActions
{
    private static readonly string[] ImageExt = [".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".webp", ".heic", ".ico"];

    public static bool IsImage(string path) => ImageExt.Contains(Path.GetExtension(path).ToLowerInvariant());

    /// <summary>Puts the files on the clipboard - paste them into Telegram, a chat, a folder…</summary>
    public static void CopyFiles(IEnumerable<string> files)
    {
        var list = new StringCollection();
        list.AddRange(files.ToArray());
        System.Windows.Clipboard.SetFileDropList(list);
    }

    /// <summary>All the bytes the paths hold (folders counted through).</summary>
    public static long SizeOf(IEnumerable<string> paths) => paths.Sum(p =>
        Directory.Exists(p) ? Directory.EnumerateFiles(p, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length)
        : File.Exists(p) ? new FileInfo(p).Length : 0);

    /// <summary>Zips the paths next to the first one. Progress (0…1) comes by the bytes read, a megabyte at a time.</summary>
    public static string Zip(IReadOnlyList<string> paths, IProgress<double>? progress = null)
    {
        long total = Math.Max(1, SizeOf(paths)), done = 0;
        var buffer = new byte[1 << 20];
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // two files of one name (from different folders): the second gets " (2)", not a second entry of that name
        string UniqueName(string entryName)
        {
            if (names.Add(entryName)) return entryName;
            var dirPart = Path.GetDirectoryName(entryName) ?? "";
            var stem = Path.GetFileNameWithoutExtension(entryName); var ext = Path.GetExtension(entryName);
            for (int i = 2; ; i++)
            {
                var n = Path.Combine(dirPart, $"{stem} ({i}){ext}");
                if (names.Add(n)) return n;
            }
        }
        // an empty folder: "empty/", a second one of that name "empty (2)/" (its slash added after the name is settled)
        string UniqueFolder(string relative)
        {
            var n = relative.Replace('\\', '/');
            for (int i = 2; !names.Add(n + "/"); i++) n = $"{relative.Replace('\\', '/')} ({i})";
            return n + "/";
        }
        void Add(ZipArchive archive, string file, string entryName)
        {
            var entry = archive.CreateEntry(UniqueName(entryName), CompressionLevel.Optimal);
            // ZIP keeps dates from 1980 on: an older file is dated 1 January 1980 instead of stopping the archive
            var when = File.GetLastWriteTime(file);
            entry.LastWriteTime = when.Year < 1980 ? new DateTime(1980, 1, 1) : when.Year > 2107 ? new DateTime(2107, 12, 31) : when;
            using var src = File.OpenRead(file);
            using var dst = entry.Open();
            int n;
            while ((n = src.Read(buffer, 0, buffer.Length)) > 0)
            {
                dst.Write(buffer, 0, n);
                done += n;
                progress?.Report((double)done / total);
            }
        }
        var first = paths[0].TrimEnd('\\');
        bool driveRoot = Path.GetPathRoot(paths[0]) is { } pr && string.Equals(pr.TrimEnd('\\'), first, StringComparison.OrdinalIgnoreCase);
        // beside the first one; a whole drive (D:\) is zipped onto the desktop, named after its letter
        var dir = driveRoot ? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory) : Path.GetDirectoryName(first)!;
        var name = paths.Count != 1 ? L.T("Архив") + DateTime.Now.ToString(" yyyy-MM-dd HH-mm")
                 : driveRoot ? first.TrimEnd(':')
                 : Directory.Exists(first) ? Path.GetFileName(first)   // "my.project" stays "my.project", not "my"
                 : Path.GetFileNameWithoutExtension(first);
        var zip = Unique(Path.Combine(dir, name + ".zip"));
        // written to a file beside it and given its name only when whole: a failure (a locked file, an odd date) never
        // leaves a broken archive under the real name. That file is a new one of our own: one already there (another
        // archive being written) is neither opened nor removed
        string part = zip + ".part";
        FileStream? partFile = null;
        for (int i = 2; partFile == null; i++)
        {
            try { partFile = new FileStream(part, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (File.Exists(part) && i < 100) { part = $"{zip}.{i}.part"; }
        }
        try
        {
            using (var archive = new ZipArchive(partFile, ZipArchiveMode.Create))
                foreach (var p in paths)
                {
                    if (Directory.Exists(p))
                    {
                        var rootDir = Path.GetDirectoryName(p.TrimEnd('\\')) ?? p;
                        foreach (var f in Directory.EnumerateFiles(p, "*", SearchOption.AllDirectories))
                            Add(archive, f, Path.GetRelativePath(rootDir, f));
                        // empty folders are part of the structure too
                        foreach (var d in Directory.EnumerateDirectories(p, "*", SearchOption.AllDirectories).Append(p))
                            if (!Directory.EnumerateFileSystemEntries(d).Any()) archive.CreateEntry(UniqueFolder(Path.GetRelativePath(rootDir, d)));
                    }
                    else Add(archive, p, Path.GetFileName(p));
                }
            File.Move(part, zip);
        }
        catch
        {
            partFile.Dispose();
            try { File.Delete(part); } catch { /* nothing to clean */ }
            throw;
        }
        progress?.Report(1);
        return zip;
    }

    /// <summary>Converts / shrinks an image. maxSide 0 = keep size.</summary>
    public static string ConvertImage(string path, string format, int quality = 90, int maxSide = 0)
    {
        BitmapSource src;
        using (var fs = File.OpenRead(path))
        {
            var dec = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            src = dec.Frames[0];
        }
        if (maxSide > 0 && Math.Max(src.PixelWidth, src.PixelHeight) > maxSide)
        {
            double k = (double)maxSide / Math.Max(src.PixelWidth, src.PixelHeight);
            src = new TransformedBitmap(src, new ScaleTransform(k, k));
        }

        BitmapEncoder enc = format == "png"
            ? new PngBitmapEncoder()
            : new JpegBitmapEncoder { QualityLevel = quality };
        if (enc is JpegBitmapEncoder)
            src = new FormatConvertedBitmap(src, PixelFormats.Bgr24, null, 0); // JPEG has no alpha
        enc.Frames.Add(BitmapFrame.Create(src));

        var suffix = maxSide > 0 ? L.T(" (сжато)") : "";
        var output = Unique(Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path) + suffix + "." + format));
        using (var outFs = File.Create(output)) enc.Save(outFs);
        return output;
    }

    private static string Unique(string path)
    {
        if (!File.Exists(path)) return path;
        var dir = Path.GetDirectoryName(path)!;
        var name = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        for (int i = 2; ; i++)
        {
            var p = Path.Combine(dir, $"{name} ({i}){ext}");
            if (!File.Exists(p)) return p;
        }
    }

    // ------------------------------------------------------------------ Windows share sheet

    [ComImport, Guid("3A3DCD6C-3EAB-43DC-BCDE-45671CE800C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDataTransferManagerInterop
    {
        IntPtr GetForWindow([In] IntPtr appWindow, [In] ref Guid riid);
        void ShowShareUIForWindow(IntPtr appWindow);
    }

    private static readonly Guid DtmIid = new(0xa5caee9b, 0x8708, 0x49d1, 0x8d, 0x36, 0x67, 0xd2, 0x5a, 0x8d, 0xa0, 0x0c);

    /// <summary>Opens the Windows "Share" panel (nearby sharing, mail, apps…).</summary>
    public static void Share(IntPtr hwnd, IReadOnlyList<string> files)
    {
        var interop = DataTransferManager.As<IDataTransferManagerInterop>();
        var iid = DtmIid;
        var ptr = interop.GetForWindow(hwnd, ref iid);
        var dtm = WinRT.MarshalInterface<DataTransferManager>.FromAbi(ptr);
        dtm.DataRequested += async (_, args) =>
        {
            var deferral = args.Request.GetDeferral();
            try
            {
                var items = new List<IStorageItem>();
                foreach (var f in files)
                    items.Add(Directory.Exists(f) ? await StorageFolder.GetFolderFromPathAsync(f) : await StorageFile.GetFileFromPathAsync(f));
                args.Request.Data.Properties.Title = files.Count == 1 ? Path.GetFileName(files[0]) : L.F("{0} файла(ов)", files.Count);
                args.Request.Data.SetStorageItems(items);
            }
            finally { deferral.Complete(); }
        };
        interop.ShowShareUIForWindow(hwnd);
    }
}
