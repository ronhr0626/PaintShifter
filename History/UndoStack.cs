using System;
using System.Collections.Generic;
using PaintShifter.Drawing;

namespace PaintShifter.History;

// One saved state of the image. Width/height are stored too, so undo also works
// after rotate, resize and crop (which change the image size)
public record Snapshot(int Width, int Height, byte[] Pixels);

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

    public long MaxBytes
    {
        get => _maxBytes;
        set
        {
            _maxBytes = Math.Max(value, 1L * 1024 * 1024); // at least 1 MB
            Trim();
        }
    }

    // How many steps fit for a document of this size
    public long EstimateSteps(PixelDocument doc) => _maxBytes / Math.Max(1, doc.Pixels.Length);

    public static Snapshot Take(PixelDocument doc) =>
        new(doc.Width, doc.Height, (byte[])doc.Pixels.Clone());

    // Call BEFORE changing the document
    public void Push(PixelDocument doc) => PushSnapshot(Take(doc));

    // Same as Push, but with a snapshot taken earlier (e.g. before a preview started)
    public void PushSnapshot(Snapshot snapshot)
    {
        // A new change makes old redo steps invalid
        foreach (var r in _redo) _usedBytes -= r.Pixels.Length;
        _redo.Clear();

        _undo.AddLast(snapshot);
        _usedBytes += snapshot.Pixels.Length;
        Trim();
    }

    // Returns the state to go back to (the caller puts it on screen), or null if there is none
    public Snapshot? Undo(PixelDocument current)
    {
        if (_undo.Count == 0) return null;

        var now = Take(current);
        _redo.Push(now);
        _usedBytes += now.Pixels.Length;

        var previous = _undo.Last!.Value;
        _undo.RemoveLast();
        _usedBytes -= previous.Pixels.Length;
        return previous;
    }

    public Snapshot? Redo(PixelDocument current)
    {
        if (_redo.Count == 0) return null;

        var now = Take(current);
        _undo.AddLast(now);
        _usedBytes += now.Pixels.Length;

        var next = _redo.Pop();
        _usedBytes -= next.Pixels.Length;
        return next;
    }

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
        _usedBytes = 0;
    }

    // Forget the oldest steps until we are under the memory limit (always keep at least one)
    private void Trim()
    {
        while (_usedBytes > _maxBytes && _undo.Count > 1)
        {
            _usedBytes -= _undo.First!.Value.Pixels.Length;
            _undo.RemoveFirst();
        }
    }
}
