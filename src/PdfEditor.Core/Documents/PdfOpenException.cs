namespace PdfEditor.Core.Documents;

/// <summary>Thrown when a PDF cannot be opened (missing, corrupt, wrong password).</summary>
public sealed class PdfOpenException(string message, Exception? inner = null) : Exception(message, inner);
