using System.IO;
using System.Text;

namespace Celestine;

internal static class AtomicFile
{
    /// <summary>Writes UTF-8 (no BOM) to a tmp file, flushes it to disk, then swaps it into place.</summary>
    public static void WriteAllText(string path, string text)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            using (var sw = new StreamWriter(fs, new UTF8Encoding(false), 1024, leaveOpen: true))
                sw.Write(text);
            fs.Flush(true);
        }

        if (File.Exists(path)) File.Replace(tmp, path, null);
        else File.Move(tmp, path);
    }
}
