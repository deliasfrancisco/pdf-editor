namespace PdfEditor.Core.Commands;

/// <summary>Undo/redo stack for document commands.</summary>
public sealed class CommandHistory
{
    private readonly Stack<IDocumentCommand> _undo = new();
    private readonly Stack<IDocumentCommand> _redo = new();

    public bool CanUndo => _undo.Count > 0;

    public bool CanRedo => _redo.Count > 0;

    /// <summary>True when there are changes since the last <see cref="MarkSaved"/>.</summary>
    public bool IsDirty { get; private set; }

    public event EventHandler? Changed;

    public void Execute(IDocumentCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        command.Execute();
        _undo.Push(command);
        _redo.Clear();
        IsDirty = true;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Undo()
    {
        if (!CanUndo) return;
        var command = _undo.Pop();
        command.Undo();
        _redo.Push(command);
        IsDirty = true;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Redo()
    {
        if (!CanRedo) return;
        var command = _redo.Pop();
        command.Execute();
        _undo.Push(command);
        IsDirty = true;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void MarkSaved()
    {
        IsDirty = false;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
        IsDirty = false;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
