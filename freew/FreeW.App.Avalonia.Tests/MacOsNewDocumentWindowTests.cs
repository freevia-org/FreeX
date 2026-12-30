namespace FreeW.App.Avalonia.Tests;

public sealed class MacOsNewDocumentWindowTests
{
    [Fact]
    public async Task New_blank_document_shows_a_distinct_window_without_replacing_the_original()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var original = new MainWindow([]);
            MainWindow? created = null;
            try
            {
                original.Show();
                var originalContent = original.Content;
                var originalTitle = original.Title;

                created = original.OpenBlankMacOsDocumentWindow();

                Assert.NotSame(original, created);
                Assert.True(original.IsVisible);
                Assert.True(created.IsVisible);
                Assert.Same(originalContent, original.Content);
                Assert.Equal(originalTitle, original.Title);
            }
            finally
            {
                created?.Close();
                original.Close();
            }
        });
        Assert.True(ran);
    }
}
