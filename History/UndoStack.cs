using System;
using System.Collections.Generic;
using PaintShifter.Drawing;

namespace PaintShifter.History;

// Stores pixel snapshots so Ctrl+Z / Ctrl+Y can step back and forward.
// Limited by memory (MaxBytes), not by number of steps.
public class UndoStack
{
    private readonly LinkedList<byte[]> _undo = new();
    private readonly Stack<byte[]> _redo = new();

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

    // Call BEFORE changing the document
    public void Push(PixelDocument doc)
    {
        // A new change makes old redo steps invalid
        foreach (var r in _redo) _usedBytes -= r.Length;
        _redo.Clear();

        var snapshot = (byte[])doc.Pixels.Clone();
        _undo.AddLast(snapshot);
        _usedBytes += snapshot.Length;

        Trim();
    }

    // Same as Push, but with pixels copied earlier (e.g. before a text preview started)
    public void PushSnapshot(byte[] snapshot)
    {
        foreach (var r in _redo) _usedBytes -= r.Length;
        _redo.Clear();

        _undo.AddLast((byte[])snapshot.Clone());
        _usedBytes += snapshot.Length;
        Trim();
    }

    public bool Undo(PixelDocument doc)
    {
        if (_undo.Count == 0) return false;

        var current = (byte[])doc.Pixels.Clone();
        _redo.Push(current);
        _usedBytes += current.Length;

        var previous = _undo.Last!.Value;
        _undo.RemoveLast();
        _usedBytes -= previous.Length;

        Array.Copy(previous, doc.Pixels, previous.Length);
        return true;
    }

    public bool Redo(PixelDocument doc)
    {
        if (_redo.Count == 0) return false;

        var current = (byte[])doc.Pixels.Clone();
        _undo.AddLast(current);
        _usedBytes += current.Length;

        var next = _redo.Pop();
        _usedBytes -= next.Length;

        Array.Copy(next, doc.Pixels, next.Length);
        return true;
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
            _usedBytes -= _undo.First!.Value.Length;
            _undo.RemoveFirst();
        }
    }
}
