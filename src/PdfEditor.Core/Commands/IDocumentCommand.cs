namespace PdfEditor.Core.Commands;

/// <summary>
/// Every UI edit becomes a command (rotate page, add annotation...).
/// Commands give undo/redo and safe save.
/// </summary>
public interface IDocumentCommand
{
    string Description { get; }

    void Execute();

    void Undo();
}

/// <summary>A command that keeps data in memory (for example document snapshots), counted against <see cref="CommandHistory.MaxBytes"/>.</summary>
public interface ISizedCommand
{
    long SizeBytes { get; }
}
