using FreeP.Core.IO;
using System.Xml.Linq;

namespace FreeP.App.Compositor.Tests;

public sealed class StructuredCommentMentionTests
{
    private const string FirstId = "{11111111-1111-1111-1111-111111111111}";
    private const string SecondId = "{22222222-2222-2222-2222-222222222222}";

    [Fact]
    public void Picker_CurrentAuthorWithDifferentInitialsRemainsDistinct()
    {
        var slide = new Slide();
        slide.Comments.Add(new SlideComment { Author = "Alex", Initials = "A", ModernAuthorId = FirstId });
        var plan = PresentationReviewWorkflowPlanner.BuildCommentMentionPickerPlan(
            [slide], currentAuthor: "Alex", currentInitials: "AX");
        plan.Candidates.Select(c => c.Initials).Should().BeEquivalentTo("A", "AX");
        plan.Candidates.Single(c => c.Initials == "A").AuthorId.Should().Be(FirstId);
        plan.Candidates.Single(c => c.Initials == "AX").AuthorId.Should().NotBe(FirstId);
    }

    [Fact]
    public void Picker_CurrentAuthorDoesNotInventOrDuplicatePreservedIdentity()
    {
        var slide = new Slide();
        slide.Comments.Add(new SlideComment { Author = "Alex", Initials = "A", ModernAuthorId = FirstId,
            Replies = { new SlideCommentReply { Author = "Alex", Initials = "A", ModernAuthorId = FirstId } } });
        var slides = new[] { slide };
        var unique = PresentationReviewWorkflowPlanner.BuildCommentMentionPickerPlan(slides,
            currentAuthor: "Alex", currentInitials: "A");
        unique.Candidates.Should().ContainSingle().Which.AuthorId.Should().Be(FirstId);

        slide.Comments.Add(new SlideComment { Author = "Alex", Initials = "A", ModernAuthorId = SecondId });
        var ambiguous = PresentationReviewWorkflowPlanner.BuildCommentMentionPickerPlan(slides,
            currentAuthor: "Alex", currentInitials: "A");
        ambiguous.Candidates.Select(c => c.AuthorId).Should().BeEquivalentTo(FirstId, SecondId);
        var identified = PresentationReviewWorkflowPlanner.BuildCommentMentionPickerPlanForInsertionContext(
            slides, "@Al", 3, "Alex", "A", SecondId);
        identified.Candidates.Select(c => c.AuthorId).Should().BeEquivalentTo(FirstId, SecondId);
    }

    [Fact]
    public void Rebase_PreservesOnlyUnchangedUnambiguousRanges()
    {
        var first = new SlideCommentMention(0, 5, FirstId, "Alex");
        var second = new SlideCommentMention(6, 5, SecondId, "Alex");
        SlideCommentMentionEdits.Rebase("@Alex @Alex", "Hi @Alex @Alex", [first, second])
            .Select(m => (m.Start, m.AuthorId)).Should().Equal((3, FirstId), (9, SecondId));
        SlideCommentMentionEdits.Rebase("@Alex @Alex", "@Alex", [first, second]).Should().BeEmpty();
        SlideCommentMentionEdits.Rebase("@Alex and @Alex", "@Al changed @Alex",
            [first, second with { Start = 10 }]).Select(m => m.Start).Should().Equal(12);
        SlideCommentMentionEdits.Rebase("@Alex and @Bob", "@Al and @Bob",
            [first, new SlideCommentMention(10, 4, SecondId, "Bob")])
            .Select(m => (m.Start, m.AuthorId)).Should().Equal((8, SecondId));
    }

    [Fact]
    public void PickerAndMutation_KeepDuplicateNamesBoundToSelectedIdentity()
    {
        var presentation = Presentation.CreateEmpty();
        var slide = presentation.Slides[0];
        slide.Comments.Add(new SlideComment { Author = "Alex", Initials = "A", ModernAuthorId = FirstId,
            UsesModernCommentSchema = true, Text = "Review @Al" });
        slide.Comments.Add(new SlideComment { Author = "Alex", Initials = "A", ModernAuthorId = SecondId,
            UsesModernCommentSchema = true, Text = "Other" });
        var picker = PresentationReviewWorkflowPlanner.BuildCommentMentionPickerPlan(presentation.Slides, "Alex");
        picker.Candidates.Select(c => c.AuthorId).Should().BeEquivalentTo(FirstId, SecondId);
        var editor = new EditingSession(presentation, new PresentationCommandBus(presentation));
        var session = new PresentationReviewWorkflowSession(() => editor, new(
            () => { }, () => { }, () => { }, _ => { }, _ => { }, () => { }, () => { }, () => { },
            _ => { }, _ => { }, _ => { }, _ => { }, _ => { }, _ => { }, () => { }, () => { }, () => { }));
        session.SelectedCommentIndex = 0;
        var result = session.ApplyCommentMention(PresentationReviewWorkflowIntentKind.EditComment,
            slide.Comments[0].Text, slide.Comments[0].Text.Length,
            picker.Candidates.Single(c => c.AuthorId == SecondId));
        result.MutationPlan!.ShouldApply.Should().BeTrue();
        slide.Comments[0].Mentions.Should().ContainSingle().Which.AuthorId.Should().Be(SecondId);
        editor.Undo();
        slide.Comments[0].Mentions.Should().BeEmpty();
        editor.Redo();
        slide.Comments[0].Mentions.Should().ContainSingle().Which.AuthorId.Should().Be(SecondId);
    }

    [Fact]
    public void ModernPackage_RoundTripsRangesAndDistinctAuthors()
    {
        var presentation = Presentation.CreateEmpty();
        var slide = presentation.Slides[0];
        var comment = new SlideComment { Author = "Alex", Initials = "A", ModernAuthorId = FirstId,
            UsesModernCommentSchema = true, Text = "@Alex and @Alex" };
        comment.Mentions.Add(new(0, 5, FirstId, "Alex", "A", "first@example.com", "test"));
        comment.Mentions.Add(new(10, 5, SecondId, "Alex", "A", "second@example.com", "test"));
        slide.Comments.Add(comment);
        slide.Comments.Add(new SlideComment { Author = "Alex", Initials = "A", ModernAuthorId = SecondId,
            UsesModernCommentSchema = true, Text = "Reply here" });
        using var stream = new MemoryStream();
        PptxPackageWriter.Write(presentation, stream);
        using (var zip = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Read, leaveOpen: true))
        using (var reader = new StreamReader(zip.GetEntry("ppt/comments/comment1.xml")!.Open()))
        {
            var xml = XElement.Parse(reader.ReadToEnd());
            XNamespace mentions = "https://freex.local/freep/comment-mentions/2026";
            xml.Descendants(mentions + "mention").Count().Should().Be(2);
        }
        stream.Position = 0;
        var loaded = PptxPackageReader.Read(stream).Slides[0].Comments;
        loaded[0].Text.Should().Be(comment.Text);
        loaded[0].Mentions.Should().Equal(comment.Mentions);
        loaded.Select(c => c.ModernAuthorId).Should().Equal(FirstId, SecondId);
        loaded[0].Mentions.Select(m => m.AuthorId).Should().Equal(FirstId, SecondId);
    }

    [Fact]
    public void ImportedRichBody_EditPreservesUnaffectedRunFormatting()
    {
        var presentation = Presentation.CreateEmpty();
        var slide = presentation.Slides[0];
        const string body = "<p188:txBody xmlns:p188=\"http://schemas.microsoft.com/office/powerpoint/2018/8/main\" " +
            "xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\"><a:bodyPr/><a:lstStyle/>" +
            "<a:p><a:r><a:rPr b=\"1\"/><a:t>One</a:t></a:r><a:r><a:rPr i=\"1\"/><a:t>Two</a:t></a:r></a:p></p188:txBody>";
        slide.Comments.Add(new SlideComment { Author = "Alex", ModernAuthorId = FirstId,
            UsesModernCommentSchema = true, Text = "OneTwo", ModernTextBodyXml = body, CanEditModernTextBody = false });
        using var stream = new MemoryStream();
        PptxPackageWriter.Write(presentation, stream);
        stream.Position = 0;
        var loaded = PptxPackageReader.Read(stream);
        var comment = loaded.Slides[0].Comments[0];
        comment.CanEditModernTextBody.Should().BeTrue();
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        XElement.Parse(comment.ModernTextBodyXml).Descendants(a + "rPr").Count().Should().Be(2);
        var plan = PresentationReviewWorkflowPlanner.BuildEditCommentPlan(loaded.Slides, 0, 0, "Onwo");
        plan.ShouldApply.Should().BeTrue();
        loaded.Slides[0].Comments[0] = plan.Comment!;
        using var edited = new MemoryStream();
        PptxPackageWriter.Write(loaded, edited);
        edited.Position = 0;
        var reloaded = PptxPackageReader.Read(edited).Slides[0].Comments[0];
        reloaded.Text.Should().Be("Onwo");
        var runs = XElement.Parse(reloaded.ModernTextBodyXml).Descendants(a + "r").ToArray();
        runs[0].Element(a + "rPr")!.Attribute("b")!.Value.Should().Be("1");
        runs[1].Element(a + "rPr")!.Attribute("i")!.Value.Should().Be("1");
        runs.Select(r => r.Element(a + "t")!.Value).Should().Equal("On", "wo");
    }

    [Fact]
    public void MultiRunEdits_RejectAmbiguousBoundariesAndUnsupportedStructures()
    {
        const string prefix = "<p:txBody xmlns:p=\"http://schemas.microsoft.com/office/powerpoint/2018/8/main\" " +
            "xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\"><a:bodyPr/><a:lstStyle/><a:p>";
        const string suffix = "</a:p></p:txBody>";
        const string runs = "<a:r><a:rPr b=\"1\"/><a:t>abc</a:t></a:r><a:r><a:rPr i=\"1\"/><a:t>def</a:t></a:r>";
        ModernCommentTextCodec.CanRewrite(prefix + runs + suffix, "abcXdef").Should().BeFalse();
        ModernCommentTextCodec.CanRewrite(prefix + runs + suffix, "abXdef").Should().BeTrue();
        ModernCommentTextCodec.CanRewrite(prefix + runs + suffix, "aXYZef").Should().BeFalse();
        ModernCommentTextCodec.CanRewrite(prefix + runs.Replace("abc", "aaa") + suffix, "aadef").Should().BeFalse();
        ModernCommentTextCodec.CanRewrite(prefix + runs + "<a:br/>" + suffix, "changed").Should().BeFalse();
        ModernCommentTextCodec.CanRewrite(prefix + runs.Replace("<a:rPr b=\"1\"/>",
            "<a:rPr><a:hlinkClick/></a:rPr>") + suffix, "abXdef").Should().BeFalse();
        const string third = "<a:r><a:rPr u=\"sng\"/><a:t>ghi</a:t></a:r>";
        ModernCommentTextCodec.CanRewrite(prefix + runs + third + suffix, "XbcdefghX").Should().BeFalse();
        ModernCommentTextCodec.CanRewrite(prefix + runs + suffix, "ab\u0001def").Should().BeFalse();
        ModernCommentTextCodec.CanRewrite(prefix + runs + suffix, "ab\uD800def").Should().BeFalse();
        ModernCommentTextCodec.CanRewrite(prefix + runs + suffix, "ab\U0001F600def").Should().BeTrue();
        ModernCommentTextCodec.CanRewrite(null, "\u0000").Should().BeFalse();
    }

    [Fact]
    public void MultiRunEdit_UndoRedoAndSaveKeepMentionIdentity()
    {
        const string body = "<p:txBody xmlns:p=\"http://schemas.microsoft.com/office/powerpoint/2018/8/main\" " +
            "xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\"><a:bodyPr/><a:lstStyle/><a:p>" +
            "<a:r><a:rPr b=\"1\"/><a:t>@Alex</a:t></a:r><a:r><a:rPr i=\"1\"/><a:t> review</a:t></a:r></a:p></p:txBody>";
        var presentation = Presentation.CreateEmpty();
        var comment = new SlideComment { Author = "Reviewer", ModernAuthorId = FirstId,
            UsesModernCommentSchema = true, Text = "@Alex review", ModernTextBodyXml = body,
            NativeMetadata = new SlideCommentNativeMetadata { Title = "Review task", Complete = "45%" } };
        comment.Mentions.Add(new(0, 5, SecondId, "Alex"));
        presentation.Slides[0].Comments.Add(comment);
        var editor = new EditingSession(presentation, new PresentationCommandBus(presentation));
        var session = new PresentationReviewWorkflowSession(() => editor, new(
            () => { }, () => { }, () => { }, _ => { }, _ => { }, () => { }, () => { }, () => { },
            _ => { }, _ => { }, _ => { }, _ => { }, _ => { }, _ => { }, () => { }, () => { }, () => { }));
        session.SelectedCommentIndex = 0;
        session.EditSelectedComment("Please @Alex review").ShouldApply.Should().BeTrue();
        presentation.Slides[0].Comments[0].Mentions.Single().Should().Be(new SlideCommentMention(7, 5, SecondId, "Alex"));
        editor.Undo();
        presentation.Slides[0].Comments[0].Text.Should().Be("@Alex review");
        presentation.Slides[0].Comments[0].NativeMetadata.Title.Should().Be("Review task");
        editor.Redo();
        using var stream = new MemoryStream();
        PptxPackageWriter.Write(presentation, stream);
        stream.Position = 0;
        var loaded = PptxPackageReader.Read(stream).Slides[0].Comments[0];
        loaded.Text.Should().Be("Please @Alex review");
        loaded.NativeMetadata.Title.Should().Be("Review task");
        loaded.NativeMetadata.Complete.Should().Be("45%");
        loaded.Mentions.Single().Should().Be(new SlideCommentMention(7, 5, SecondId, "Alex"));
    }
}
