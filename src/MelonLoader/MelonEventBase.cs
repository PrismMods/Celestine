using System;
using System.Collections.Generic;

namespace MelonLoader;

public abstract class MelonEventBase<T> where T : Delegate
{
    sealed record Subscriber(T Action, int Priority, bool Once);
    readonly List<Subscriber> _subscribers = new();

    /// <summary>Lower priority runs first; equal priorities run in subscription order.</summary>
    public void Subscribe(T action, int priority = 0, bool unsubscribeOnFirstInvocation = false)
    {
        if (action == null) return;
        lock (_subscribers)
        {
            var at = _subscribers.FindIndex(s => s.Priority > priority);
            _subscribers.Insert(at < 0 ? _subscribers.Count : at, new Subscriber(action, priority, unsubscribeOnFirstInvocation));
        }
    }

    public void Unsubscribe(T action)
    {
        lock (_subscribers) _subscribers.RemoveAll(s => s.Action.Equals(action));
    }

    /// <summary>Calls each subscriber; one that throws is logged and does not stop the rest.</summary>
    protected void Invoke(Action<T> delegateInvoker)
    {
        Subscriber[] now;
        lock (_subscribers)
        {
            now = _subscribers.ToArray();
            _subscribers.RemoveAll(s => s.Once);
        }
        foreach (var s in now)
        {
            try { delegateInvoker(s.Action); }
            catch (Exception e) { MelonLogger.Error(e.ToString()); }
        }
    }
}
