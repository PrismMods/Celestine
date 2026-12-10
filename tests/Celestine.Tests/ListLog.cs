using System;
using System.Collections.Generic;

namespace Celestine.Tests;

public sealed class ListLog : ILog
{
    public readonly List<string> Lines = new();
    public void Info(string m) => Lines.Add("INFO " + m);
    public void Warn(string m) => Lines.Add("WARN " + m);
    public void Error(string m, Exception? e = null) => Lines.Add("ERROR " + m + (e == null ? "" : " " + e.Message));
}
