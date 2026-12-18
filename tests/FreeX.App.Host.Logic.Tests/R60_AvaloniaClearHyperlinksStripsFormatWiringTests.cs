using FluentAssertions;

namespace FreeX.App.Host.Tests;

/// <summary>
/// R60-meta-2: r59 re-pointed BOTH the right-click "Remove Hyperlink" action AND the ribbon/right-click
/// "Clear Hyperlinks" action to the format-PRESERVING ClearHyperlinksCommand on the Avalonia shell (both
/// funneled through the single ClearSelectedRangeHyperlinks() helper), orphaning the format-STRIPPING
/// RemoveHyperlinksCommand entirely. Excel's actual behavior: Home&gt;Clear&gt;Remove Hyperlinks (and the
/// equivalent right-click Clear submenu entry) STRIPS the hyperlink's blue/underline formatting; only
/// right-click's top-level "Remove Hyperlink" item PRESERVES it. The fix adds
/// WorkbookSession.RemoveSelectedRangeHyperlinks()/MainWindow.RemoveSelectedRangeHyperlinks() (format
/// stripping via RemoveHyperlinksCommand) and re-points every "Clear Hyperlinks" entry point (ribbon
/// dictionary, native/flyout menu items, and the WorksheetContextMenuAction.ClearHyperlinks case) to it,
/// while leaving WorksheetContextMenuAction.RemoveHyperlinks on the original format-preserving path.
/// </summary>
public sealed class R60_AvaloniaClearHyperlinksStripsFormatWiringTests
{
    [Fact]
    public void AvaloniaRibbonClearHyperlinksEntry_RoutesToFormatStrippingHandler()
    {
        var source = WorkspaceFileLocator.ReadAllText("src", "FreeX.App.Avalonia", "MainWindow.cs");

        // Checked against Excel: Alt H E L (Clear Hyperlinks) keeps the blue underline, while
        // Alt H E R (Remove Hyperlinks) strips it.
        source.Should().Contain(
            "[\"Clear Hyperlinks\"] = ClearSelectedRangeHyperlinks,",
            "Excel's Clear Hyperlinks keeps the cells' formatting");
        source.Should().Contain(
            "[\"Remove Hyperlinks\"] = RemoveSelectedRangeHyperlinks,",
            "Excel's Remove Hyperlinks strips the cells' formatting");

        var methodBody = ExtractMethodBody(source, "private void RemoveSelectedRangeHyperlinks()");
        methodBody.Should().NotBeEmpty("a dedicated format-stripping handler must exist");
        methodBody.Should().Contain("_session.RemoveSelectedRangeHyperlinks()");
    }

    [Fact]
    public void AvaloniaContextMenuClearHyperlinksAction_RoutesToFormatPreservingHandler()
    {
        var source = WorkspaceFileLocator.ReadAllText(
            "src", "FreeX.App.Avalonia", "MainWindow.ApplicationCommandRouting.cs");
        source.Should().Contain(
            "ClearHyperlinks = Handled(() => ClearSelectedRangeHyperlinks())");
    }

    [Fact]
    public void AvaloniaContextMenuRemoveHyperlinksAction_StillRoutesToFormatPreservingHandler()
    {
        // Sibling no-regression case: the true right-click "Remove Hyperlink" item (distinct from the
        // Clear submenu's "Clear Hyperlinks" entry) must keep preserving formatting, exactly as before.
        var source = WorkspaceFileLocator.ReadAllText(
            "src", "FreeX.App.Avalonia", "MainWindow.ApplicationCommandRouting.cs");
        source.Should().Contain(
            "RemoveHyperlinks = Handled(() => ClearSelectedRangeHyperlinks())");
        source.Should().NotContain(
            "RemoveHyperlinks = Handled(() => RemoveSelectedRangeHyperlinks())");
    }

    [Fact]
    public void WorkbookSession_RemoveSelectedRangeHyperlinks_UsesFormatStrippingCommand()
    {
        var source = WorkspaceFileLocator.ReadAllText("src", "FreeX.App.Services", "WorkbookSession.cs");

        var methodBody = ExtractMethodBody(source, 
            "public WorkbookCellEditResult RemoveSelectedRangeHyperlinks()");
        methodBody.Should().NotBeEmpty("a dedicated format-stripping session method must exist");
        methodBody.Should().Contain("new RemoveHyperlinksCommand(");
    }

    [Fact]
    public void WorkbookSession_ClearSelectedRangeHyperlinks_StillUsesFormatPreservingCommand()
    {
        // Sibling no-regression case: the original preserving method must be untouched.
        var source = WorkspaceFileLocator.ReadAllText("src", "FreeX.App.Services", "WorkbookSession.cs");

        var methodBody = ExtractMethodBody(source, 
            "public WorkbookCellEditResult ClearSelectedRangeHyperlinks()");
        methodBody.Should().NotBeEmpty();
        methodBody.Should().Contain("new ClearHyperlinksCommand(");
    }

    /// <summary>
    /// R128: extract a method body by BRACE MATCHING, not by a fixed character window.
    /// These tests previously took Math.Min(400..500, ...) characters from the method signature,
    /// which silently stopped covering the assertion as soon as the method grew. r128's multi-area
    /// widening added an explanatory comment plus a SelectionStyleCommandPlanner call, pushing the
    /// pinned "new ClearHyperlinksCommand(" past the 500-character cliff -- so the test failed even
    /// though the invariant it protects still held. A window that can drift off the thing it is
    /// checking is a check that stops firing for reasons unrelated to the defect.
    /// </summary>
    private static string ExtractMethodBody(string source, string signature)
    {
        var start = source.IndexOf(signature, System.StringComparison.Ordinal);
        if (start < 0) return string.Empty;
        var open = source.IndexOf('{', start);
        if (open < 0) return string.Empty;
        var depth = 0;
        for (var i = open; i < source.Length; i++)
        {
            if (source[i] == '{') depth++;
            else if (source[i] == '}')
            {
                depth--;
                if (depth == 0) return source.Substring(start, i - start + 1);
            }
        }
        return source.Substring(start);
    }
}
