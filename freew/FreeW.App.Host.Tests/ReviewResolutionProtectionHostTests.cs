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
        var entry = editor.ListRevisions().Single(); entry.Target.Should().Be(RevisionEntryTarget.ParagraphProperties);
        editor.CanResolveRevisions.Should().BeTrue();
        if (final) editor.SetMarkedAsFinal(true); else editor.SetProtection(ProtectionMode.ReadOnly);
        var before = JsonSerializer.Serialize((object)paragraph);
        editor.CanResolveRevisions.Should().BeFalse();
        editor.NavigateToRevision(entry); // Navigation is not an edit permission.
        editor.AcceptRevision(entry).Should().BeFalse(); editor.RejectRevision(entry).Should().BeFalse();
        editor.TryResolveAllRevisions(RevisionResolutionAction.Accept).Should().BeFalse();
        editor.TryResolveAllRevisions(RevisionResolutionAction.Reject).Should().BeFalse();
        editor.AcceptAllRevisions(); editor.RejectAllRevisions(); // Existing void APIs stay guarded.
        JsonSerializer.Serialize((object)paragraph).Should().Be(before);
        if (final) editor.SetMarkedAsFinal(false); else editor.SetProtection(ProtectionMode.None);
        editor.CanResolveRevisions.Should().BeTrue();
        editor.RejectRevision(entry).Should().BeTrue();
        paragraph.ParagraphFormatRevision.Should().BeNull(); paragraph.StyleId.Should().Be("Normal");
    }
}
