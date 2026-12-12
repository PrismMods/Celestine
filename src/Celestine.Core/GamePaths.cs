using System.IO;

namespace Celestine;

public sealed class GamePaths
{
    public string Root { get; }
    public string LoaderDir { get; }
    public string ModsDir { get; }
    public string UserLibsDir { get; }
    public string SettingsDir { get; }
    public string LogsDir { get; }
    public string ReportPath { get; }
    public string OffListPath { get; }
    public string DiagnosisPath { get; }
    public string StartingPath { get; }
    /// <summary>What mod pages learned that a record alone can't tell ("id\ttitle" of nested toggles seen off with their rows).</summary>
    public string PageHintsPath { get; }
    /// <summary>Celestine Client's per-mod update and game-build hints; Celestine only reads it.</summary>
    public string UpdatesPath { get; }

    public GamePaths(string gameRoot)
    {
        Root = gameRoot;
        LoaderDir = Path.Combine(Root, LoaderInfo.Folder);
        ModsDir = Path.Combine(Root, "Mods");
        UserLibsDir = Path.Combine(Root, "UserLibs");
        SettingsDir = Path.Combine(LoaderDir, "Settings");
        LogsDir = Path.Combine(LoaderDir, "Logs");
        ReportPath = Path.Combine(LoaderDir, "load-report.json");
        OffListPath = Path.Combine(LoaderDir, "mods-off.json");
        DiagnosisPath = Path.Combine(LoaderDir, "diagnosis.json");
        StartingPath = Path.Combine(LoaderDir, "starting.json");
        PageHintsPath = Path.Combine(LoaderDir, "page-hints.json");
        UpdatesPath = Path.Combine(LoaderDir, "updates.json");
    }
}
