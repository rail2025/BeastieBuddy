using System;
using System.Collections.Generic;
using System.Numerics;

namespace BeastieBuddy.VfxSystem;

// The engine holds its queue lock while enqueueing, dequeueing or cancelling actions.
internal sealed class VfxActionQueue
{
    private readonly Queue<IQueueAction> actions = new();

    public void Enqueue(IQueueAction action) => actions.Enqueue(action);
    public bool TryDequeue(out IQueueAction? action) => actions.TryDequeue(out action);

    public void ReplaceWithRemovals(IEnumerable<Guid> spawned)
    {
        // Cancel unprocessed spawns and redundant ID removals, but never lose
        // raw pointers that have already been detached from the spawned dictionary.
        int count = actions.Count;
        for (int i = 0; i < count; i++)
        {
            var action = actions.Dequeue();
            if (action is RemoveRawQueueAction) actions.Enqueue(action);
        }
        foreach (var id in spawned) actions.Enqueue(new RemoveQueueAction(id));
    }
}

internal interface IQueueAction;
internal sealed record AddQueueAction(Guid Id, string Path, Vector3 Position, Quaternion Rotation) : IQueueAction;
internal sealed record RemoveQueueAction(Guid Id) : IQueueAction;
internal sealed record RemoveRawQueueAction(nint Pointer) : IQueueAction;
