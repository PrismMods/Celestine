using System;

namespace MelonLoader;

[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public class MelonInfoAttribute : Attribute
{
    public MelonInfoAttribute(Type type, string name, string version, string author, string? downloadLink = null)
    {
        SystemType = type;
        Name = name;
        Version = version;
        Author = author;
        DownloadLink = downloadLink;
    }

    public Type SystemType { get; internal set; }
    public string Name { get; internal set; }
    public string Version { get; internal set; }
    public string Author { get; internal set; }
    public string? DownloadLink { get; internal set; }
}
