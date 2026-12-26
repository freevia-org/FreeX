using System.IO.Compression;
using System.Xml.Linq;
using FreeP.Core.IO;

namespace FreeP.App.Compositor.Tests;

public sealed class ModernCommentTaskMetadataTests
{
    private static readonly XNamespace P188 = "http://schemas.microsoft.com/office/powerpoint/2018/8/main";
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private static readonly XNamespace Vendor = "urn:example:comment-extension";
    private const string Author = "{11111111-1111-1111-1111-111111111111}";
    private const string Assignee = "{22222222-2222-2222-2222-222222222222}";

    [Fact]
    public void NativeTaskMetadata_SurvivesWorkflowUndoRedoAndPackageRoundTrip()
    {
        using var fixture = CreateFixture();
        var presentation = PptxPackageReader.Read(fixture);
        var comments = presentation.Slides[0].Comments;
        comments.RemoveAt(1); // The assignee has never authored a remaining comment.
        var original = comments[0];
        original.NativeMetadata.AssignedAuthors.Should().ContainSingle().Which.Id.Should().Be(Assignee);
        var bus = new PresentationCommandBus(presentation);

        void Apply(PresentationCommentMutationPlan plan)
        {
            plan.ShouldApply.Should().BeTrue();
            bus.Execute(new CommentMutationCommand("Comment change", 0, 0, comments[0], plan.Comment));
        }

        Apply(PresentationReviewWorkflowPlanner.BuildEditCommentPlan(presentation.Slides, 0, 0, "Edited"));
        Apply(PresentationReviewWorkflowPlanner.BuildResolveCommentPlan(presentation.Slides, 0, 0));
        comments[0].IsResolved.Should().BeTrue();
        bus.Undo();
        comments[0].IsResolved.Should().BeFalse();
        bus.Redo();
        Apply(PresentationReviewWorkflowPlanner.BuildReopenCommentPlan(presentation.Slides, 0, 0));
        bus.Undo();
        comments[0].IsResolved.Should().BeTrue();
        bus.Redo();
        comments[0].IsResolved.Should().BeFalse();
        comments[0].Text.Should().Be("Edited");
        comments[0].NativeMetadata.Title.Should().Be("Review task");
        comments[0].Replies[0].NativeMetadata.ExtensionXml.Should().NotBeEmpty();

        using var output = new MemoryStream();
        PptxPackageWriter.Write(presentation, output);
        output.Position = 0;
        using (var zip = new ZipArchive(output, ZipArchiveMode.Read, leaveOpen: true))
        {
            using var stream = zip.GetEntry("ppt/comments/comment1.xml")!.Open();
            var cm = XDocument.Load(stream).Root!.Element(P188 + "cm")!;
            cm.Attribute("startDate")!.Value.Should().Be("2026-01-02T03:04:05+02:00");
            cm.Attribute("dueDate")!.Value.Should().Be("2026-02-02T03:04:05Z");
            cm.Attribute("assignedTo")!.Value.Should().Be(Assignee);
            cm.Attribute("complete")!.Value.Should().Be("45%");
            cm.Attribute("title")!.Value.Should().Be("Review task");
            cm.Attribute(Vendor + "flag")!.Value.Should().Be("v:token");
            cm.GetNamespaceOfPrefix("v").Should().Be(Vendor);
            cm.Element(P188 + "extLst")!.Descendants(Vendor + "payload").Single().Value.Should().Be("opaque");
            cm.Descendants(P188 + "reply").Single().Element(P188 + "extLst").Should().NotBeNull();
            using var authorsStream = zip.GetEntry("ppt/authors/author1.xml")!.Open();
            var authors = XDocument.Load(authorsStream).Root!.Elements(P188 + "author").ToArray();
            var author = authors.Single(a => a.Attribute("id")!.Value == Author);
            author.Attribute("userId")!.Value.Should().BeEmpty();
            author.Element(P188 + "extLst")!.Descendants(Vendor + "payload").Single().Value.Should().Be("author");
            authors.Single(a => a.Attribute("id")!.Value == Assignee).Attribute("userId")!.Value
                .Should().Be("  external identity  ");
        }
        output.Position = 0;
        var reread = PptxPackageReader.Read(output).Slides[0].Comments[0];
        reread.NativeMetadata.AssignedAuthors.Should().ContainSingle().Which.Name.Should().Be("Assignee");
        reread.NativeMetadata.Complete.Should().Be("45%");
        reread.Text.Should().Be("Edited");
    }

    [Fact]
    public void DuplicateSlide_MintsCommentIdsButRetainsNativeTaskAndAuthorMetadata()
    {
        using var fixture = CreateFixture();
        var presentation = PptxPackageReader.Read(fixture);
        var original = presentation.Slides[0].Comments[0];
        var bus = new PresentationCommandBus(presentation);
        bus.Execute(new DuplicateSlideCommand(0));
        var copy = presentation.Slides[1].Comments[0];
        copy.ModernCommentId.Should().NotBe(original.ModernCommentId);
        copy.Replies[0].ModernReplyId.Should().NotBe(original.Replies[0].ModernReplyId);
        copy.NativeMetadata.Should().Be(original.NativeMetadata);
        copy.NativeMetadata.Author!.UserId.Should().BeEmpty();
        copy.NativeMetadata.Author.ExtensionXml.Should().NotBeEmpty();
        copy.Replies[0].NativeMetadata.Should().Be(original.Replies[0].NativeMetadata);
        bus.Undo();
        bus.Redo();
        presentation.Slides[1].Comments[0].NativeMetadata.Title.Should().Be("Review task");
    }

    [Theory]
    [InlineData("RESOLVED", "resolved")]
    [InlineData("CLOSED", "closed")]
    public void NativeStatus_IsReadCaseInsensitivelyAndWrittenCanonically(string status, string expected)
    {
        using var fixture = CreateFixture(status);
        var presentation = PptxPackageReader.Read(fixture);
        presentation.Slides[0].Comments[0].IsResolved.Should().BeTrue();
        using var output = new MemoryStream();
        PptxPackageWriter.Write(presentation, output);
        output.Position = 0;
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        using var stream = zip.GetEntry("ppt/comments/comment1.xml")!.Open();
        XDocument.Load(stream).Root!.Element(P188 + "cm")!.Attribute("status")!.Value.Should().Be(expected);
    }

    private static MemoryStream CreateFixture(string? status = null)
    {
        var presentation = Presentation.CreateEmpty();
        presentation.Slides[0].Comments.Add(new SlideComment
        {
            Author = "Author", ModernAuthorId = Author, UsesModernCommentSchema = true, Text = "Original",
            Replies = { new SlideCommentReply { Author = "Author", ModernAuthorId = Author, Text = "Reply" } }
        });
        presentation.Slides[0].Comments.Add(new SlideComment
        {
            Author = "Assignee", ModernAuthorId = Assignee, UsesModernCommentSchema = true, Text = "Other"
        });
        var stream = new MemoryStream();
        PptxPackageWriter.Write(presentation, stream);
        stream.Position = 0;
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
        {
            var authorEntry = zip.GetEntry("ppt/authors/author1.xml")!;
            XDocument authors;
            using (var input = authorEntry.Open())
                authors = XDocument.Load(input);
            authorEntry.Delete();
            foreach (var author in authors.Root!.Elements(P188 + "author"))
            {
                author.SetAttributeValue("userId", author.Attribute("id")!.Value == Author ? "" : "  external identity  ");
                author.Add(new XElement(P188 + "extLst",
                    new XElement(P + "ext", new XAttribute("uri", "urn:example:author"),
                        new XElement(Vendor + "payload", "author"))));
            }
            using (var authorOutput = zip.CreateEntry("ppt/authors/author1.xml").Open())
                authors.Save(authorOutput);
            var entry = zip.GetEntry("ppt/comments/comment1.xml")!;
            XDocument doc;
            using (var input = entry.Open())
                doc = XDocument.Load(input);
            entry.Delete();
            var cm = doc.Root!.Element(P188 + "cm")!;
            if (status is not null)
                cm.SetAttributeValue("status", status);
            cm.Add(new XAttribute(XNamespace.Xmlns + "v", Vendor.NamespaceName),
                new XAttribute(Vendor + "flag", "v:token"),
                new XAttribute("startDate", "2026-01-02T03:04:05+02:00"),
                new XAttribute("dueDate", "2026-02-02T03:04:05Z"),
                new XAttribute("assignedTo", Assignee), new XAttribute("complete", "45%"),
                new XAttribute("title", "Review task"));
            XElement Extension() => new(P188 + "extLst",
                new XElement(P + "ext", new XAttribute("uri", "urn:example:extension"),
                    new XElement(Vendor + "payload", "opaque")));
            cm.Add(Extension());
            cm.Descendants(P188 + "reply").Single().Add(Extension());
            using var output = zip.CreateEntry("ppt/comments/comment1.xml").Open();
            doc.Save(output);
        }
        stream.Position = 0;
        return stream;
    }
}
