using System;

namespace UnityModManagerNet;

public partial class UnityModManager
{
    /// <summary>A mod's Info.json.</summary>
    public class ModInfo : IEquatable<ModInfo>
    {
        public string? Id;
        public string? DisplayName;
        public string? Author;
        public string? Version;
        public string? ManagerVersion;
        public string? GameVersion;
        public string[]? Requirements;
        public string[]? LoadAfter;
        public string? AssemblyName;
        public string? EntryMethod;
        public string? HomePage;
        public string? Repository;
        public string? ContentType;
        [NonSerialized] public bool IsCheat;

        public static implicit operator bool(ModInfo? exists) => exists != null;

        public bool Equals(ModInfo? other) => other != null && Id == other.Id;
        public override bool Equals(object? obj) => obj is ModInfo m && Equals(m);
        public override int GetHashCode() => Id?.GetHashCode() ?? 0;
    }
}
