namespace PdfEditor.Core.Commands;

/// <summary>Undo/redo stack for document commands, with a step and memory budget.</summary>
public sealed class CommandHistory
{
    // Newest command last. A list (not a stack) so the oldest steps can be dropped when over budget.
    private readonly List<IDocumentCommand> _undo = [];
    private readonly Stack<IDocumentCommand> _redo = new();

    // Number of commands applied since the start; the saved state is the position at the last save
    // (null once that state was thrown away by a new command after undoing past it).
    private long _position;
    private long? _savedPosition = 0;

    /// <summary>Maximum number of undo steps kept.</summary>
    public int MaxSteps { get; init; } = 100;

    /// <summary>Maximum memory kept by <see cref="ISizedCommand"/>s in the undo and redo stacks.</summary>
    public long MaxBytes { get; init; } = 1L << 30;

    public bool CanUndo => _undo.Count > 0;

    public bool CanRedo => _redo.Count > 0;

    public string? UndoDescription => _undo.Count > 0 ? _undo[^1].Description : null;

    public string? RedoDescription => _redo.Count > 0 ? _redo.Peek().Description : null;

    /// <summary>True when the document differs from the last <see cref="MarkSaved"/> (or from the initial state).</summary>
    public bool IsDirty => _savedPosition != _position;

    public event EventHandler? Changed;

    /// <summary>Runs the command and records it. If the command throws, nothing is recorded.</summary>
    public void Execute(IDocumentCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        command.Execute();

        // The saved state was "ahead" of us (on the redo stack), which is now discarded.
        if (_savedPosition > _position) _savedPosition = null;
        _redo.Clear();
        _undo.Add(command);
        _position++;

        Trim();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Undo()
    {
        if (!CanUndo) return;
        var command = _undo[^1];
        command.Undo();
        _undo.RemoveAt(_undo.Count - 1);
        _redo.Push(command);
        _position--;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Redo()
    {
        if (!CanRedo) return;
        var command = _redo.Peek();
        command.Execute();
        _redo.Pop();
        _undo.Add(command);
        _position++;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void MarkSaved()
    {
        _savedPosition = _position;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Forgets all steps. The current state counts as saved.</summary>
    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
        _position = 0;
        _savedPosition = 0;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    // Dropping the oldest steps never changes the position, so IsDirty stays correct:
    // a saved state older than what is kept simply can no longer be reached by undo.
    private void Trim()
    {
        while (_undo.Count > 1 && (_undo.Count > MaxSteps || TotalBytes() > MaxBytes))
            _undo.RemoveAt(0);
    }

    private long TotalBytes() =>
        _undo.Concat(_redo).OfType<ISizedCommand>().Sum(c => c.SizeBytes);
}
