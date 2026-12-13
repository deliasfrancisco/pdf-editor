using PdfEditor.Core.Commands;

namespace PdfEditor.Core.Editing;

/// <summary>
/// The document being edited, kept as PDF bytes in memory. Each edit replaces the bytes with a new
/// version produced by the editing engine; undo/redo swap snapshots. The viewer reloads from
/// <see cref="Bytes"/> after every change, so the view and the edit engine never disagree.
/// </summary>
public sealed class WorkingDocument
{
    public WorkingDocument(byte[] bytes, string? filePath, string? displayName = null)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        Bytes = bytes;
        FilePath = filePath;
        DisplayName = displayName ?? (filePath is null ? "Untitled.pdf" : Path.GetFileName(filePath));
        History.Changed += (_, _) => StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public static WorkingDocument Load(string path) => new(File.ReadAllBytes(path), Path.GetFullPath(path));

    public byte[] Bytes { get; private set; }

    /// <summary>Where the document is saved. Null for a new document that was never saved.</summary>
    public string? FilePath { get; private set; }

    public string DisplayName { get; private set; }

    public CommandHistory History { get; } = new();

    /// <summary>True when there is something to save: unsaved edits, or a new document.</summary>
    public bool IsDirty => History.IsDirty || FilePath is null;

    /// <summary>Raised when <see cref="Bytes"/> changed (edit, undo, redo).</summary>
    public event EventHandler? ContentChanged;

    /// <summary>Raised when the undo state, dirty flag or file path changed.</summary>
    public event EventHandler? StateChanged;

    /// <summary>Records an edit: <paramref name="newBytes"/> becomes the current version, undoable.</summary>
    public void Apply(string description, byte[] newBytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        ArgumentNullException.ThrowIfNull(newBytes);
        History.Execute(new SnapshotCommand(this, description, Bytes, newBytes));
    }

    /// <summary>Writes the current version to <paramref name="path"/> safely (temp file, then replace).</summary>
    public void SaveAs(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        path = Path.GetFullPath(path);
        var folder = Path.GetDirectoryName(path)!;
        var temp = Path.Combine(folder, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllBytes(temp, Bytes);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }

        FilePath = path;
        DisplayName = Path.GetFileName(path);
        History.MarkSaved();
    }

    /// <summary>Saves to <see cref="FilePath"/>. Returns false for a new document (use <see cref="SaveAs"/>).</summary>
    public bool Save()
    {
        if (FilePath is null) return false;
        SaveAs(FilePath);
        return true;
    }

    private void SetBytes(byte[] bytes)
    {
        Bytes = bytes;
        ContentChanged?.Invoke(this, EventArgs.Empty);
    }

    private sealed class SnapshotCommand(WorkingDocument owner, string description, byte[] before, byte[] after)
        : IDocumentCommand, ISizedCommand
    {
        public string Description { get; } = description;

        // "before" is shared with the previous command's "after", so count only what this step adds.
        public long SizeBytes => after.LongLength;

        public void Execute() => owner.SetBytes(after);

        public void Undo() => owner.SetBytes(before);
    }
}
