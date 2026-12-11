using System;

namespace MelonLoader;

/// <summary>Read by Celestine's discovery (with Cecil) for load order; defined so reflection over a Melon's attributes works.</summary>
[AttributeUsage(AttributeTargets.Assembly)]
public class MelonPriorityAttribute : Attribute
{
    public int Priority;

    public MelonPriorityAttribute(int priority = 0) => Priority = priority;
}
