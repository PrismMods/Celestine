using System;
using Celestine;

namespace MelonLoader;

/// <summary>
/// ML's log, written to Celestine's: a Melon's <see cref="Instance"/> prefixes "[Name] " as ML does; the static calls
/// carry no name, as in ML.
/// </summary>
public class MelonLogger
{
    /// <summary>Where lines go; MelonHost sets Celestine's log.</summary>
    internal static ILog Sink = new NullLog();

    public static void Msg(object obj) => Write(null, Text(obj), 0);
    public static void Msg(string txt) => Write(null, txt, 0);
    public static void Msg(string txt, params object[] args) => Write(null, string.Format(txt, args), 0);
    public static void Warning(object obj) => Write(null, Text(obj), 1);
    public static void Warning(string txt) => Write(null, txt, 1);
    public static void Warning(string txt, params object[] args) => Write(null, string.Format(txt, args), 1);
    public static void Error(object obj) => Write(null, Text(obj), 2);
    public static void Error(string txt) => Write(null, txt, 2);
    public static void Error(string txt, params object[] args) => Write(null, string.Format(txt, args), 2);
    public static void Error(string txt, Exception ex) => Write(null, txt, 2, ex);

    static string Text(object? obj) => obj?.ToString() ?? "null";

    // level: 0 message, 1 warning, 2 error.
    static void Write(string? name, string txt, int level, Exception? ex = null)
    {
        var line = name == null ? txt : "[" + name + "] " + txt;
        if (level == 2) { Sink.Error(line, ex); if (name != null) ModErrors.Report(name, txt, ex); }
        else if (level == 1) Sink.Warn(line);
        else Sink.Info(line);
    }

    public class Instance
    {
        readonly string _name;

        public Instance(string name) => _name = name;

        public void Msg(object obj) => Write(_name, Text(obj), 0);
        public void Msg(string txt) => Write(_name, txt, 0);
        public void Msg(string txt, params object[] args) => Write(_name, string.Format(txt, args), 0);
        public void Warning(object obj) => Write(_name, Text(obj), 1);
        public void Warning(string txt) => Write(_name, txt, 1);
        public void Warning(string txt, params object[] args) => Write(_name, string.Format(txt, args), 1);
        public void Error(object obj) => Write(_name, Text(obj), 2);
        public void Error(string txt) => Write(_name, txt, 2);
        public void Error(string txt, params object[] args) => Write(_name, string.Format(txt, args), 2);
        public void Error(string txt, Exception ex) => Write(_name, txt, 2, ex);
    }
}
