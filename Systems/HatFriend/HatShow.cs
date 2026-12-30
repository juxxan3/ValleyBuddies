using System;
using System.Collections;
using System.Collections.Generic;

namespace ValleyBuddies.Systems.HatFriend;

/// <summary>
/// Something that takes a while, written from beginning to end as it happens. A number is a wait in milliseconds, another part is
/// done before going on, and nothing at all is the next moment.
/// </summary>
internal sealed class HatShow
{
    private readonly Stack<IEnumerator> _parts = new();
    private double _until;

    internal bool IsOver => _parts.Count == 0;

    internal void Start(IEnumerator part)
    {
        Stop();
        _parts.Push(part);
    }

    internal void Stop()
    {
        while (_parts.Count > 0)
            (_parts.Pop() as IDisposable)?.Dispose();
        _until = 0;
    }

    internal void Tick(double clock)
    {
        if (clock < _until)
            return;
        for (int steps = 0; steps < 12 && _parts.Count > 0; steps++)
        {
            IEnumerator part = _parts.Peek();
            bool goesOn = part.MoveNext();
            if (_parts.Count == 0 || !ReferenceEquals(_parts.Peek(), part))
                return;                                 // it has started something else on its way
            if (!goesOn)
            {
                (_parts.Pop() as IDisposable)?.Dispose();
                continue;
            }
            switch (part.Current)
            {
                case IEnumerator inner:
                    _parts.Push(inner);
                    continue;
                case double ms when ms > 0:
                    _until = clock + ms;
                    return;
                case int ms when ms > 0:
                    _until = clock + ms;
                    return;
                default:
                    return;
            }
        }
    }
}
