using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace Celestine;

/// <summary>Writes [HH:mm:ss.fff] [LEVEL] [source] message to latest.log, flushing every line; the old file becomes previous.log.</summary>
public sealed class FileLog : ILog, IDisposable
{
    readonly StreamWriter _w;
    readonly object _gate;
    readonly string _source;

    public FileLog(string logsDir, string source)
    {
        Directory.CreateDirectory(logsDir);
        var latest = Path.Combine(logsDir, "latest.log");
        if (File.Exists(latest))
        {
            var prev = Path.Combine(logsDir, "previous.log");
            File.Delete(prev);
            File.Move(latest, prev);
        }
        _w = new StreamWriter(new FileStream(latest, FileMode.Create, FileAccess.Write, FileShare.Read), new UTF8Encoding(false)) { AutoFlush = true };
        _gate = new object();
        _source = source;
    }

    FileLog(FileLog parent, string source) { _w = parent._w; _gate = parent._gate; _source = source; }

    /// <summary>A logger with another source that shares this file.</summary>
    public ILog For(string source) => new FileLog(this, source);

    public void Dispose() { lock (_gate) _w.Dispose(); }

    public void Info(string m) => Write("INFO", m);
    public void Warn(string m) => Write("WARN", m);
    public void Error(string m, Exception? e = null) => Write("ERROR", e == null ? m : m + "\n" + e);

    void Write(string level, string m)
    {
        var line = string.Format(CultureInfo.InvariantCulture, "[{0:HH:mm:ss.fff}] [{1}] [{2}] {3}", DateTime.Now, level, _source, m);
        // A failed log write must never abort loading or a mod's OnLoad: drop the line.
        try { lock (_gate) _w.WriteLine(line); }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ObjectDisposedException) { }
    }
}
