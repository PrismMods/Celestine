using System;

namespace Celestine;

public static class LoaderInfo
{
    public const string Name = "Celestine";
    public const string Folder = "celestine";
    public static readonly Version Version = typeof(LoaderInfo).Assembly.GetName().Version!;
}
