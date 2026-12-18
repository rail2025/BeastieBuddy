using System;

namespace BeastieBuddy.Data;

// A click must begin and end on the same live target. Recycled rows,
// scrolling/dragging, and releasing over a different monster cannot select it.
internal readonly record struct HuntingLogClickKey(nint Node, string Name, uint Page);

internal sealed class HuntingLogClickGesture
{
    private HuntingLogClickKey? pending;
    private int startX, startY;
    private const int DragTolerance = 6;

    internal void Begin(HuntingLogClickKey? key, int x, int y)
    {
        pending = key;
        startX = x;
        startY = y;
    }

    internal void Move(int x, int y)
    {
        if (Math.Abs((long)x - startX) > DragTolerance || Math.Abs((long)y - startY) > DragTolerance)
            Cancel();
    }

    internal bool End(HuntingLogClickKey? key, int x, int y)
    {
        Move(x, y);
        var selected = pending.HasValue && pending == key;
        Cancel();
        return selected;
    }

    internal void Cancel() => pending = null;
}
