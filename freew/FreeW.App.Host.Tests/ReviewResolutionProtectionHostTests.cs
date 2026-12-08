using System.Text.Json;
using FreeW.App.Host.Editing;
using FreeW.App.Presentation.Editing;

namespace FreeW.App.Host.Tests;

// Normal WPF editor entry points. These Windows-only controls remain unexecuted until a
// Windows host lane runs them; the Mac policy source audit is not a WPF runtime witness.
public sealed class ReviewResolutionProtectionHostTests
{
    [StaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void NativeEditorPermissionAndExecutionRefuseProtectionThenAllowTheSameEntry(bool final)
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear();
        var paragraph = new Paragraph("Pending source") { StyleId = "Heading1",
            ParagraphFormatRevision = new(ParagraphFormatting.Default, "Review source", "2026-01-01T00:00:00Z")
                { PreviousStyle = new("Normal") } };
        document.Blocks.Add(paragraph);
        var editor = new DocumentView(); editor.LoadModel(document);
        var staleEntry = editor.ListRevisions().Single(); staleEntry.Target.Should().Be(RevisionEntryTarget.ParagraphProperties);
        editor.CanResolveRevisions.Should().BeTrue();
        if (final) editor.SetMarkedAsFinal(true); else editor.SetProtection(ProtectionMode.ReadOnly);

        // WPF commits its projection before changing protection; ListRevisions also commits.
        // Sample the protected document's CURRENT physical owner, as the Reviewing Pane refresh does.
        var entry = editor.ListRevisions().Single();
        var currentParagraph = document.Paragraphs.Single();
        currentParagraph.Should().NotBeSameAs(paragraph);
        currentParagraph.ParagraphFormatRevision.Should().BeSameAs(paragraph.ParagraphFormatRevision);
        RevisionList.IsCurrent(document, staleEntry).Should().BeFalse();
        RevisionList.IsCurrent(document, entry).Should().BeTrue();
        var before = JsonSerializer.Serialize((object)currentParagraph);
        var detachedBefore = JsonSerializer.Serialize((object)paragraph);
        editor.CanResolveRevisions.Should().BeFalse();
        editor.NavigateToRevision(entry); // Navigation is not an edit permission.
        editor.AcceptRevision(entry).Should().BeFalse(); editor.RejectRevision(entry).Should().BeFalse();
        editor.TryResolveAllRevisions(RevisionResolutionAction.Accept).Should().BeFalse();
        editor.TryResolveAllRevisions(RevisionResolutionAction.Reject).Should().BeFalse();
        editor.AcceptAllRevisions(); editor.RejectAllRevisions(); // Existing void APIs stay guarded.
        document.Paragraphs.Single().Should().BeSameAs(currentParagraph);
        JsonSerializer.Serialize((object)currentParagraph).Should().Be(before);
        RevisionList.IsCurrent(document, entry).Should().BeTrue();
        if (final) editor.SetMarkedAsFinal(false); else editor.SetProtection(ProtectionMode.None);
        editor.CanResolveRevisions.Should().BeTrue();
        document.Paragraphs.Single().Should().BeSameAs(currentParagraph);
        RevisionList.IsCurrent(document, entry).Should().BeTrue();
        editor.RejectRevision(staleEntry).Should().BeFalse();
        JsonSerializer.Serialize((object)currentParagraph).Should().Be(before);
        editor.RejectRevision(entry).Should().BeTrue();
        document.Paragraphs.Single().Should().BeSameAs(currentParagraph);
        currentParagraph.ParagraphFormatRevision.Should().BeNull(); currentParagraph.StyleId.Should().Be("Normal");
        JsonSerializer.Serialize((object)paragraph).Should().Be(detachedBefore);
    }
}
