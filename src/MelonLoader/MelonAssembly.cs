using System.Reflection;

namespace MelonLoader;

public sealed class MelonAssembly
{
    internal MelonAssembly(Assembly assembly, string location, bool harmonyDontPatchAll)
    {
        Assembly = assembly;
        Location = location;
        HarmonyDontPatchAll = harmonyDontPatchAll;
    }

    public Assembly Assembly { get; private set; }
    /// <summary>The Melon's file on disk (its byte-loaded Assembly has no Location of its own).</summary>
    public string Location { get; private set; }
    public bool HarmonyDontPatchAll { get; private set; }
}
