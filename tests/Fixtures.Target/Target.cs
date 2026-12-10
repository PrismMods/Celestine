using System.Runtime.CompilerServices;

namespace Fixtures;

public static class Target
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static string Value() => "base";
}
