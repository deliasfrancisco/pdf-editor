namespace PdfEditor.Core.Commands;

/// <summary>
/// Every UI edit becomes a command (AddAnnotation, MovePage, ReplaceText...).
/// Commands give undo/redo and safe save. Concrete commands come in Phase 2.
/// </summary>
public interface IDocumentCommand
{
    string Description { get; }

    void Execute();

    void Undo();
}
