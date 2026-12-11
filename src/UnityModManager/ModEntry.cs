using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using Celestine;

namespace UnityModManagerNet;

public partial class UnityModManager
{
    /// <summary>One UMM mod: its Info.json, its callbacks, and its state. Field names match UMM's; JALib reflects on the private ones.</summary>
    public class ModEntry
    {
        public readonly ModInfo Info;
        /// <summary>The mod's folder, ending in a directory separator.</summary>
        public readonly string Path;
        Assembly? mAssembly;
        public readonly Version Version;
        public readonly Version ManagerVersion;
        public readonly Version GameVersion;
        public Version? NewestVersion;
        public readonly Dictionary<string, Version?> Requirements = new();
        public readonly List<string> LoadAfter = new();
        public string? CustomRequirements;
        public readonly ModLogger Logger;
        public bool HasUpdate;

        public Func<ModEntry, bool>? OnUnload;
        public Func<ModEntry, bool, bool>? OnToggle;
        public Action<ModEntry>? OnGUI;
        public Action<ModEntry>? OnFixedGUI;
        public Action<ModEntry>? OnShowGUI;
        public Action<ModEntry>? OnHideGUI;
        public Action<ModEntry>? OnSaveGUI;
        public Action<ModEntry, float>? OnUpdate;
        public Action<ModEntry, float>? OnLateUpdate;
        public Action<ModEntry, float>? OnFixedUpdate;
        public Action<ModEntry>? OnSessionStart;
        public Action<ModEntry>? OnSessionStop;

        bool mStarted;
        bool mErrorOnLoading;
        /// <summary>Whether the player wants the mod on; <see cref="Load"/> activates it when set.</summary>
        public bool Enabled = true;
        bool mActive;

        /// <summary>Why the last <see cref="Load"/> failed (not UMM API; the host reports it).</summary>
        internal string? LoadError;

        public ModEntry(ModInfo info, string path)
        {
            Info = info;
            Path = path;
            Version = ParseVersion(info.Version!);
            ManagerVersion = string.IsNullOrEmpty(info.ManagerVersion) ? new Version() : ParseVersion(info.ManagerVersion!);
            GameVersion = string.IsNullOrEmpty(info.GameVersion) ? new Version() : ParseVersion(info.GameVersion!);
            foreach (var r in info.Requirements ?? Array.Empty<string>())
            {
                // "Id" or "Id-1.2.3"; ids may contain '-', so split on the last one followed by a digit.
                var s = r.Trim();
                var i = s.LastIndexOf('-');
                if (i > 0 && i + 1 < s.Length && char.IsDigit(s[i + 1])) Requirements[s.Substring(0, i)] = ParseVersion(s.Substring(i + 1));
                else if (s.Length > 0) Requirements[s] = null;
            }
            if (info.LoadAfter != null) LoadAfter.AddRange(info.LoadAfter);
            Logger = new ModLogger(info.Id!);
        }

        public Assembly? Assembly => mAssembly;
        public bool Started => mStarted;
        public bool ErrorOnLoading => mErrorOnLoading;
        public bool Toggleable => OnToggle != null;

        /// <summary>On: calls OnToggle(true) and stays off if it returns false. Off: only for a mod with OnToggle.</summary>
        public bool Active
        {
            get => mActive;
            set
            {
                if (value == mActive || (!value && !Toggleable)) return;
                try
                {
                    if (OnToggle != null && !OnToggle(this, value)) return;
                }
                catch (Exception e)
                {
                    Logger.LogException("OnToggle", e);
                    return;
                }
                mActive = value;
            }
        }

        /// <summary>
        /// Loads the mod's assembly (through UmmAssemblies), calls its EntryMethod, then activates it if
        /// <see cref="Enabled"/>. False (with <see cref="ErrorOnLoading"/>) when any step fails.
        /// Never inlined: JALib postfixes it.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public bool Load()
        {
            if (mStarted) return true;
            mErrorOnLoading = false;
            LoadError = null;
            try
            {
                if (mAssembly == null)
                {
                    var dll = System.IO.Path.Combine(Path, string.IsNullOrEmpty(Info.AssemblyName) ? Info.Id + ".dll" : Info.AssemblyName);
                    if (!File.Exists(dll)) return Fail($"assembly {System.IO.Path.GetFileName(dll)} not found in {Path}");
                    mAssembly = UmmAssemblies.Load(dll);
                }
                if (!string.IsNullOrEmpty(Info.EntryMethod))
                {
                    var name = Info.EntryMethod!;
                    var dot = name.LastIndexOf('.');
                    var method = dot <= 0 ? null : mAssembly.GetType(name.Substring(0, dot), false)?.GetMethod(name.Substring(dot + 1),
                        BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { typeof(ModEntry) }, null);
                    if (method == null) return Fail($"entry method {name}(ModEntry) not found in {mAssembly.GetName().Name}");
                    if (method.Invoke(null, new object[] { this }) is false) return Fail($"entry method {name} returned false");
                }
            }
            catch (Exception e)
            {
                return Fail((e is TargetInvocationException { InnerException: { } inner } ? inner : e).ToString());
            }
            mStarted = true;
            if (Enabled) Active = true;
            return true;
        }

        bool Fail(string error)
        {
            mErrorOnLoading = true;
            LoadError = error;
            Logger.Error("load failed: " + error);
            return false;
        }

        /// <summary>UMM's per-mod logger: "[Id] message".</summary>
        public class ModLogger
        {
            protected readonly string Prefix;
            protected readonly string PrefixError;
            protected readonly string PrefixCritical;
            protected readonly string PrefixWarning;
            protected readonly string PrefixException;

            public ModLogger(string Id)
            {
                Prefix = "[" + Id + "] ";
                PrefixError = "[" + Id + "] [Error] ";
                PrefixCritical = "[" + Id + "] [Critical] ";
                PrefixWarning = "[" + Id + "] [Warning] ";
                PrefixException = "[" + Id + "] [Exception] ";
            }

            public void Log(string str) => UnityModManager.Logger.Write(Prefix + str, 0);
            public void Error(string str) => UnityModManager.Logger.Write(PrefixError + str, 2);
            public void Critical(string str) => UnityModManager.Logger.Write(PrefixCritical + str, 2);
            public void Warning(string str) => UnityModManager.Logger.Write(PrefixWarning + str, 1);
            public void NativeLog(string str) => UnityModManager.Logger.Write(Prefix + str, 0);
            public void LogException(string key, Exception e) => UnityModManager.Logger.LogException(key, e, PrefixException);
            public void LogException(Exception e) => UnityModManager.Logger.LogException(null, e, PrefixException);
        }
    }
}
