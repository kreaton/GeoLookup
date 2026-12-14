using System.IO;
using System.Runtime.InteropServices;

namespace GeoLookup.Photos;

public sealed record FileOpResult(List<(string From, string To)> Done, List<(string File, string Error)> Failed);

/// <summary>Copy / move / delete (to the Recycle Bin) for photo files.</summary>
public static class PhotoFileOps
{
    /// <summary>Copies or moves files into <paramref name="targetDir"/>. Existing names get " (2)", " (3)"… — nothing is overwritten.</summary>
    public static FileOpResult Transfer(IReadOnlyList<string> files, string targetDir, bool move, IProgress<int>? progress, CancellationToken ct)
    {
        var done = new List<(string, string)>();
        var failed = new List<(string, string)>();
        Directory.CreateDirectory(targetDir);
        int i = 0;
        foreach (var src in files)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (move && string.Equals(Path.GetDirectoryName(Path.GetFullPath(src)), Path.GetFullPath(targetDir).TrimEnd('\\'),
                        StringComparison.OrdinalIgnoreCase))
                    throw new IOException("already in that folder");
                string dest = UniqueName(Path.Combine(targetDir, Path.GetFileName(src)));
                if (move) File.Move(src, dest); // works across drives too (copy + delete)
                else File.Copy(src, dest);
                done.Add((src, dest));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed.Add((src, ex.Message));
            }
            progress?.Report(++i);
        }
        return new FileOpResult(done, failed);
    }

    private static string UniqueName(string path)
    {
        if (!File.Exists(path)) return path;
        string dir = Path.GetDirectoryName(path)!, name = Path.GetFileNameWithoutExtension(path), ext = Path.GetExtension(path);
        for (int n = 2; ; n++)
        {
            string candidate = Path.Combine(dir, $"{name} ({n}){ext}");
            if (!File.Exists(candidate)) return candidate;
        }
    }

    /// <summary>Sends files to the Recycle Bin (they can be restored from there). Returns the files that are gone afterwards.</summary>
    public static FileOpResult DeleteToRecycleBin(IReadOnlyList<string> files)
    {
        var done = new List<(string, string)>();
        var failed = new List<(string, string)>();
        // Batches keep the shell call short; the list is double-null terminated.
        foreach (var batch in files.Chunk(200))
        {
            var op = new SHFILEOPSTRUCT
            {
                wFunc = FO_DELETE,
                pFrom = string.Join('\0', batch.Select(Path.GetFullPath)) + "\0\0",
                fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI | FOF_WANTNUKEWARNING,
            };
            int rc = SHFileOperation(ref op);
            foreach (var f in batch)
            {
                if (!File.Exists(f)) done.Add((f, ""));
                else failed.Add((f, rc != 0 ? $"shell error 0x{rc:X}" : op.fAnyOperationsAborted ? "cancelled" : "not deleted"));
            }
        }
        return new FileOpResult(done, failed);
    }

    private const uint FO_DELETE = 3;
    private const ushort FOF_SILENT = 0x0004, FOF_NOCONFIRMATION = 0x0010, FOF_ALLOWUNDO = 0x0040,
        FOF_NOERRORUI = 0x0400, FOF_WANTNUKEWARNING = 0x4000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        [MarshalAs(UnmanagedType.LPWStr)] public string pFrom;
        [MarshalAs(UnmanagedType.LPWStr)] public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT op);
}
