using System;
using MelonLoader;

[assembly: MelonInfo(typeof(object), "FixtureMelon", "1.2.3", "Tester", "http://example.invalid/dl")]
[assembly: MelonAdditionalDependencies("DepA", "DepB")]
[assembly: MelonPriority(-5)]

namespace MelonLoader
{
    [AttributeUsage(AttributeTargets.Assembly)]
    public sealed class MelonInfoAttribute : Attribute
    {
        public MelonInfoAttribute(Type type, string name, string version, string author, string? downloadLink = null) { }
    }

    [AttributeUsage(AttributeTargets.Assembly)]
    public sealed class MelonAdditionalDependenciesAttribute : Attribute
    {
        public MelonAdditionalDependenciesAttribute(params string[] names) { }
    }

    [AttributeUsage(AttributeTargets.Assembly)]
    public sealed class MelonPriorityAttribute : Attribute
    {
        public MelonPriorityAttribute(int priority) { }
    }

    public class MelonMod
    {
        public virtual void OnUpdate() { }
    }
}

public class FixtureMod : MelonLoader.MelonMod
{
    public override void OnUpdate() { }
}
