using System;
using System.Collections.Generic;
using Celestine;

namespace UnityModManagerNet;

public partial class UnityModManager
{
    /// <summary>
    /// UMM's log: lines go to Celestine's log as "[Id] message" and stay in <see cref="history"/>. JALib appends to
    /// <see cref="buffer"/> and <see cref="history"/> itself (by reflection, under lock(buffer)); <see cref="WriteBuffers"/>
    /// moves its buffered lines to Celestine's log.
    /// </summary>
    public static class Logger
    {
        const string Prefix = "[Manager] ";
        const string PrefixError = "[Manager] [Error] ";
        const string PrefixException = "[Manager] [Exception] ";

        static List<string> buffer = new();
        internal static int historyCapacity = 200;
        internal static List<string> history = new(historyCapacity);

        /// <summary>Where lines go; the host sets Celestine's log.</summary>
        internal static ILog Sink = new NullLog();

        public static void NativeLog(string str) => NativeLog(str, Prefix);
        public static void NativeLog(string str, string prefix) => Write(prefix + str, 0);
        public static void Log(string str) => Log(str, Prefix);
        public static void Log(string str, string prefix) => Write(prefix + str, 0);
        public static void Error(string str) => Error(str, PrefixError);
        public static void Error(string str, string prefix) => Write(prefix + str, 2);
        public static void LogException(Exception e) => LogException(null, e, PrefixException);
        public static void LogException(string? key, Exception e) => LogException(key, e, PrefixException);
        public static void LogException(string? key, Exception e, string prefix)
            => Write(prefix + (string.IsNullOrEmpty(key) ? "" : key + ": ") + e, 2);

        public static void Clear()
        {
            lock (buffer) { buffer.Clear(); history.Clear(); }
        }

        /// <summary>Writes out lines others put in <see cref="buffer"/>. Call it now and then (each frame is fine).</summary>
        internal static void WriteBuffers()
        {
            string[] lines;
            lock (buffer)
            {
                if (buffer.Count == 0) return;
                lines = buffer.ToArray();
                buffer.Clear();
            }
            foreach (var l in lines) Sink.Info(l);
        }

        // level: 0 info, 1 warning, 2 error.
        internal static void Write(string line, int level)
        {
            WriteBuffers(); // keep order with JALib's buffered lines
            lock (buffer)
            {
                history.Add(line);
                if (history.Count > historyCapacity) history.RemoveRange(0, history.Count - historyCapacity);
            }
            if (level == 2) Sink.Error(line);
            else if (level == 1) Sink.Warn(line);
            else Sink.Info(line);
        }
    }
}
