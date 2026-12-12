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

        /// <summary>The copy a reload replaces: its [SaveOnReload] statics go to the new copy before the entry method runs.</summary>
        internal Assembly? Previous;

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

        bool? mCanReload;

        /// <summary>
        /// UMM's rule for its Reload button: a class in the mod's assembly carries [EnableReloading]. UMM reads it at load;
        /// Celestine when first asked once the assembly loaded, so a launch without reloads costs nothing.
        /// </summary>
        public bool CanReload
        {
            get
            {
                if (mCanReload == null && mAssembly != null) mCanReload = Marked(mAssembly);
                return mCanReload ?? false;
            }
        }

        static Type?[] Types(Assembly a)
        {
            try { return a.GetTypes(); }
            catch (ReflectionTypeLoadException e) { return e.Types; }
        }

        static bool Marked(Assembly a)
        {
            foreach (var t in Types(a))
            {
                try { if (t != null && t.IsDefined(typeof(EnableReloadingAttribute), true)) return true; }
                catch (Exception) { } // a type whose base or attributes can't be resolved
            }
            return false;
        }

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
        /// Loads the mod's assembly (through ModAssemblies), calls its EntryMethod, then activates it if
        /// <see cref="Enabled"/>. False (with <see cref="ErrorOnLoading"/>) when any step fails.
        /// Never inlined: JALib postfixes it.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public bool Load()
        {
            if (mStarted) return true;
            mErrorOnLoading = false;
            LoadError = null;
            var errors = Logger.Errors;
            try
            {
                if (mAssembly == null)
                {
                    var dll = System.IO.Path.Combine(Path, string.IsNullOrEmpty(Info.AssemblyName) ? Info.Id + ".dll" : Info.AssemblyName);
                    if (!File.Exists(dll)) return Fail($"assembly {System.IO.Path.GetFileName(dll)} not found in {Path}");
                    mAssembly = ModAssemblies.Load(dll);
                }
                if (Previous != null) { KeepSaved(Previous, mAssembly); Previous = null; }
                if (!string.IsNullOrEmpty(Info.EntryMethod))
                {
                    var name = Info.EntryMethod!;
                    var dot = name.LastIndexOf('.');
                    var method = dot <= 0 ? null : mAssembly.GetType(name.Substring(0, dot), false)?.GetMethod(name.Substring(dot + 1),
                        BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { typeof(ModEntry) }, null);
                    if (method == null) return Fail($"entry method {name}(ModEntry) not found in {mAssembly.GetName().Name}");
                    if (method.Invoke(null, new object[] { this }) is false)
                        return Fail($"entry method {name} returned false", told: Logger.Errors != errors);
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

        // Each [SaveOnReload] static of the old copy into the field of that name on the new copy's type of the same full
        // name. A field whose type is not the same (one of the mod's own types, which the new copy redefines) keeps its new value.
        void KeepSaved(Assembly old, Assembly now)
        {
            const BindingFlags Statics = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            foreach (var t in Types(old))
            {
                if (t == null || t.ContainsGenericParameters) continue;
                FieldInfo[] fields;
                try { fields = t.GetFields(Statics); } catch (Exception) { continue; }
                foreach (var f in fields)
                {
                    try
                    {
                        if (f.IsLiteral || !f.IsDefined(typeof(SaveOnReloadAttribute), false)) continue;
                        var to = now.GetType(t.FullName!, false)?.GetField(f.Name, Statics);
                        if (to == null) continue;
                        if (to.FieldType != f.FieldType) { Logger.Warning($"reload: {t.FullName}.{f.Name} not kept: its type changed"); continue; }
                        to.SetValue(null, f.GetValue(null));
                    }
                    catch (Exception e) { Logger.Warning($"reload: {t.FullName}.{f.Name} not kept: {(e is TargetInvocationException { InnerException: { } i } ? i : e).Message}"); }
                }
            }
        }

        // told: the mod logged why itself, which is already its problem; ours only goes to the log, not counted as a second one.
        bool Fail(string error, bool told = false)
        {
            mErrorOnLoading = true;
            LoadError = error;
            if (told) Logger.ErrorLine("load failed: " + error); else Logger.Error("load failed: " + error);
            return false;
        }

        /// <summary>UMM's per-mod logger: "[Id] message".</summary>
        public class ModLogger
        {
            readonly string _id;
            protected readonly string Prefix;
            protected readonly string PrefixError;
            protected readonly string PrefixCritical;
            protected readonly string PrefixWarning;
            protected readonly string PrefixException;

            public ModLogger(string Id)
            {
                _id = Id;
                Prefix = "[" + Id + "] ";
                PrefixError = "[" + Id + "] [Error] ";
                PrefixCritical = "[" + Id + "] [Critical] ";
                PrefixWarning = "[" + Id + "] [Warning] ";
                PrefixException = "[" + Id + "] [Exception] ";
            }

            /// <summary>How many errors this mod reported (not UMM API).</summary>
            internal int Errors;
            void Report(string text, Exception? e) { Errors++; ModErrors.Report(_id, text, e); }

            public void Log(string str) => UnityModManager.Logger.Write(Prefix + str, 0);
            public void Error(string str) { ErrorLine(str); Report(str, null); }
            /// <summary>The log line only. Not an overload of Error: mods look that up by name.</summary>
            internal void ErrorLine(string str) => UnityModManager.Logger.Write(PrefixError + str, 2);
            public void Critical(string str) { UnityModManager.Logger.Write(PrefixCritical + str, 2); Report(str, null); }
            public void Warning(string str) => UnityModManager.Logger.Write(PrefixWarning + str, 1);
            public void NativeLog(string str) => UnityModManager.Logger.Write(Prefix + str, 0);
            public void LogException(string key, Exception e) { UnityModManager.Logger.LogException(key, e, PrefixException); Report(key ?? e?.Message ?? "", e); }
            public void LogException(Exception e) { UnityModManager.Logger.LogException(null, e, PrefixException); Report(e?.Message ?? "", e); }
        }
    }
}
