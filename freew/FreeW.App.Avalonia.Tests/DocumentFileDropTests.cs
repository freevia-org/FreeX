namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentFileDropTests
{
    [Fact]
    public void Selects_first_existing_supported_local_path()
    {
        var existing = typeof(DocumentFileDropTests).Assembly.Location;
        var other = typeof(MainWindow).Assembly.Location;
        var selected = MainWindow.SelectDroppedDocumentPath(
            [null, "", existing + ".missing", other, existing],
            path => path == existing);
        Assert.Equal(existing, selected);
    }

    [Fact]
    public void Rejects_nonlocal_missing_and_unsupported_paths()
    {
        var existing = typeof(DocumentFileDropTests).Assembly.Location;
        Assert.Null(MainWindow.SelectDroppedDocumentPath(
            [null, "https://example.test/document.docx", existing + ".missing", existing],
            _ => false));
    }
}
