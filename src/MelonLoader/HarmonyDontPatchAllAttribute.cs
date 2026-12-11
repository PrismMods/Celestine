using System;

namespace MelonLoader;

/// <summary>On a Melon's assembly: skip the automatic <c>HarmonyInstance.PatchAll</c>.</summary>
[AttributeUsage(AttributeTargets.Assembly)]
public class HarmonyDontPatchAllAttribute : Attribute
{
}
