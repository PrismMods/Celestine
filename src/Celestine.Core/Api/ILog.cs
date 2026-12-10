using System;

namespace Celestine;

public interface ILog
{
    void Info(string m);
    void Warn(string m);
    void Error(string m, Exception? e = null);
}
