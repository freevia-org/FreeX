using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class TrackedChangeCaseTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Tracked_case_preserves_run_styles_and_is_one_undo(bool forced, bool reject)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var first = new Paragraph();
            first.Runs.Add(new Run("al", new RunFormatting { Bold = true }) { StyleId = "Strong" });
            first.Runs.Add(new Run("pha", new RunFormatting { Italic = true }));
            var second = new Paragraph("beta");
            document.Blocks.Add(first);
            document.Blocks.Add(second);
            if (forced) document.Protection = new ProtectionSettings(ProtectionMode.TrackChangesOnly);
            else document.TrackRevisions = true;
            var view = new DocumentView { RevisionAuthor = "Reviewer" };
            view.LoadDocument(document);
            view.SetSelectionRangePublic(1, 3, 0, 1);
            view.ChangeSelectionCase(CaseKind.Upper);

            Assert.True(view.HasRevisions);
            var inserted = first.Runs.Where(r => r.Revision == RevisionKind.Inserted).ToArray();
            Assert.Equal(new[] { "L", "PHA" }, inserted.Select(r => r.Text));
            Assert.True(inserted[0].Formatting.Bold);
            Assert.Equal("Strong", inserted[0].StyleId);
            Assert.True(inserted[1].Formatting.Italic);
            Assert.All(inserted.Concat(first.Runs.Where(r => r.Revision == RevisionKind.Deleted)),
                r => { Assert.Equal("Reviewer", r.RevisionAuthor); Assert.NotNull(r.RevisionDateXml); });
            Assert.Equal("BET", Assert.Single(second.Runs, r => r.Revision == RevisionKind.Inserted).Text);

            view.Undo();
            Assert.Equal("alpha", first.PlainText);
            Assert.Equal("beta", second.PlainText);
            Assert.False(view.CanUndo);
            Assert.False(view.HasRevisions);
            view.Redo();
            Assert.True(view.HasRevisions);
            if (reject) view.RejectAllRevisions(); else view.AcceptAllRevisions();
            Assert.Equal(reject ? "alpha" : "aLPHA", first.PlainText);
            Assert.Equal(reject ? "beta" : "BETa", second.PlainText);
            Assert.False(view.HasRevisions);
        }));
    }

    [Theory]
    [InlineData(ProtectionMode.ReadOnly, false)]
    [InlineData(ProtectionMode.CommentsOnly, false)]
    [InlineData(ProtectionMode.FillingForms, false)]
    [InlineData(ProtectionMode.TrackChangesOnly, true)]
    public async Task Protected_or_final_case_is_unchanged(ProtectionMode mode, bool final)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var paragraph = new Paragraph("alpha");
            document.Blocks.Add(paragraph);
            document.Protection = new ProtectionSettings(mode);
            document.MarkedAsFinal = final;
            var view = new DocumentView();
            view.LoadDocument(document);
            view.SetSelectionRangePublic(0, 0, 0, 5);
            view.ChangeSelectionCase(CaseKind.Upper);
            Assert.Equal("alpha", paragraph.PlainText);
            Assert.False(view.HasRevisions);
            Assert.False(view.CanUndo);
        }));
    }

    [Fact]
    public async Task Unsupported_later_paragraph_rejects_entire_selection()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var first = new Paragraph("alpha");
            var second = new Paragraph("beta");
            second.Runs[0].Revision = RevisionKind.Inserted;
            second.Runs[0].RevisionAuthor = "Other";
            document.Blocks.Add(first);
            document.Blocks.Add(second);
            document.TrackRevisions = true;
            var view = new DocumentView();
            view.LoadDocument(document);
            view.SetSelectionRangePublic(0, 0, 1, 4);
            view.ChangeSelectionCase(CaseKind.Upper);
            Assert.Equal("alpha", first.PlainText);
            Assert.Equal("beta", second.PlainText);
            Assert.Equal(RevisionKind.Inserted, second.Runs[0].Revision);
            Assert.False(view.CanUndo);
        }));
    }

    [Fact]
    public async Task Unchanged_case_keeps_redo()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var paragraph = new Paragraph("alpha");
            document.Blocks.Add(paragraph);
            document.TrackRevisions = true;
            var view = new DocumentView();
            view.LoadDocument(document);
            view.SetSelectionRangePublic(0, 0, 0, 5);
            view.ChangeSelectionCase(CaseKind.Upper);
            view.Undo();
            view.SetSelectionRangePublic(0, 0, 0, 5);
            view.ChangeSelectionCase(CaseKind.Lower);
            Assert.True(view.CanRedo);
            Assert.False(view.CanUndo);
        }));
    }
    [Fact]
    public async Task Forced_tracking_cannot_be_bypassed_by_toggling_tracking_off()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var paragraph = new Paragraph("alpha");
            document.Blocks.Add(paragraph);
            document.Protection = new ProtectionSettings(ProtectionMode.TrackChangesOnly);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.ToggleTrackChanges();
            view.SetSelectionRangePublic(0, 0, 0, 5);
            view.ChangeSelectionCase(CaseKind.Upper);
            Assert.True(view.HasRevisions);
            view.RejectAllRevisions();
            Assert.Equal("alpha", paragraph.PlainText);
        }));
    }

}
