using System;
using System.Collections.Generic;
using System.Linq;

namespace PaintShifter.History;

// One saved step. Several kinds, so normal drawing only stores what changed:
//  - LayerRegionSnapshot: the changed rectangle of one layer (drawing, fill, text, paste…)
//  - LayerPixelsSnapshot: all pixels of one layer
//  - LayerPropsSnapshot:  name / visible / opacity of one layer (tiny)
//  - ImageSnapshot:       all layers (add, delete, move, merge, rotate, resize, crop…)
public abstract record Snapshot
{
    public abstract long Bytes { get; }

    // What the step was, shown in the History panel ("Pencil", "New layer", "Rotate right"…)
    public string Name { get; init; } = "Change";
}

public sealed record LayerPixelsSnapshot(Guid LayerId, byte[] Pixels) : Snapshot
{
    public override long Bytes => Pixels.Length;
}

// Only the rectangle that changed (most drawing steps) - far smaller than the whole layer
public sealed record LayerRegionSnapshot(Guid LayerId, int X, int Y, int Width, int Height, byte[] Pixels) : Snapshot
{
    public override long Bytes => Pixels.Length + 64;
}

public sealed record LayerPropsSnapshot(Guid LayerId, string LayerName, bool Visible, double Opacity, Drawing.BlendMode Blend) : Snapshot
{
    public override long Bytes => 64;
}

public record LayerState(Guid Id, string Name, bool Visible, double Opacity, Drawing.BlendMode Blend, byte[] Pixels);

public sealed record ImageSnapshot(int Width, int Height, int Dpi, int ActiveIndex, LayerState[] Layers) : Snapshot
{
    public override long Bytes => Layers.Sum(l => (long)l.Pixels.Length);
}

// Stores snapshots so Ctrl+Z / Ctrl+Y can step back and forward.
// Limited by memory (MaxBytes), not by number of steps.
public class UndoStack
{
    private readonly LinkedList<Snapshot> _undo = new();
    private readonly Stack<Snapshot> _redo = new();

    private long _maxBytes = 512L * 1024 * 1024; // default 512 MB
    private long _usedBytes;

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public int UndoCount => _undo.Count;
    public long UsedBytes => _usedBytes;
    public int RedoCount => _redo.Count;

    // True when the oldest steps had to be forgotten to stay under the memory limit
    public bool LostOldSteps { get; private set; }

    // Names of the steps, oldest first (undo) and next first (redo)
    public IEnumerable<string> UndoNames => _undo.Select(s => s.Name);
    public IEnumerable<string> RedoNames => _redo.Select(s => s.Name);

    public long MaxBytes
    {
        get => _maxBytes;
        set
        {
            _maxBytes = Math.Max(value, 1L * 1024 * 1024); // at least 1 MB
            Trim();
        }
    }

    // Call BEFORE changing the image
    public void PushSnapshot(Snapshot snapshot)
    {
        // A new change makes old redo steps invalid
        foreach (var r in _redo) _usedBytes -= r.Bytes;
        _redo.Clear();

        _undo.AddLast(snapshot);
        _usedBytes += snapshot.Bytes;
        Trim();
    }

    // Returns the step to go back to, or null if there is none.
    // 'captureNow' saves the current state of the same kind, so Redo can come back here
    public Snapshot? Undo(Func<Snapshot, Snapshot> captureNow)
    {
        if (_undo.Count == 0) return null;

        var previous = _undo.Last!.Value;
        _undo.RemoveLast();
        _usedBytes -= previous.Bytes;

        var now = captureNow(previous) with { Name = previous.Name };
        _redo.Push(now);
        _usedBytes += now.Bytes;
        return previous;
    }

    public Snapshot? Redo(Func<Snapshot, Snapshot> captureNow)
    {
        if (_redo.Count == 0) return null;

        var next = _redo.Pop();
        _usedBytes -= next.Bytes;

        var now = captureNow(next) with { Name = next.Name };
        _undo.AddLast(now);
        _usedBytes += now.Bytes;
        return next;
    }

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
        _usedBytes = 0;
        LostOldSteps = false;
    }

    // Forget the oldest steps until we are under the memory limit (always keep at least one)
    private void Trim()
    {
        while (_usedBytes > _maxBytes && _undo.Count > 1)
        {
            _usedBytes -= _undo.First!.Value.Bytes;
            _undo.RemoveFirst();
            LostOldSteps = true;
        }
    }
}
