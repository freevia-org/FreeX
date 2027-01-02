using Avalonia;
using System.IO;
using System.IO.Compression;
using System.Xml.Linq;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewSimpleFieldLiteralTypingTests
{
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public async Task TypingAtLiteralSeamUsesLeftStyleAndOnlyContinuesSharedComment(
        bool afterField, bool sameStyle, bool sameComment)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, paragraph, _) = Create();
            paragraph.BookmarkBoundaries.Clear();
            paragraph.PermissionBoundaries.Clear();
            var field = paragraph.Runs[1];
            var left = new Run("ab") { StyleId = "Emphasis", CommentId = 7 };
            var right = new Run("cd") { StyleId = sameStyle ? "Emphasis" : "Strong", CommentId = sameComment ? 7 : 8 };
            paragraph.Runs.Clear();
            if (afterField) paragraph.Runs.Add(field);
            paragraph.Runs.Add(left);
            paragraph.Runs.Add(right);
            if (!afterField) paragraph.Runs.Add(field);
            view.Document.Comments[7] = new Comment(7, "First", "Reviewer");
            view.Document.Comments[8] = new Comment(8, "Second", "Reviewer");
            view.MoveCaretToBlock(0, afterField ? 3 : 2);
            view.InsertText("X");
            void CheckInserted()
            {
                var typed = Assert.Single(paragraph.Runs, run => run.Text == "X");
                Assert.Equal("Emphasis", typed.StyleId);
                Assert.Equal(sameComment ? 7 : null, typed.CommentId);
                using var output = new MemoryStream();
                DocxWriter.Write(view.Document, output);
                output.Position = 0;
                using var zip = new ZipArchive(output, ZipArchiveMode.Read);
                using var stream = zip.GetEntry("word/document.xml")!.Open();
                var xml = XDocument.Load(stream);
                XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
                var elements = xml.Descendants().ToList();
                var x = elements.FindIndex(e => e.Name == w + "t" && e.Value == "X");
                Assert.True(x >= 0);
                var run = elements[x].Parent!;
                Assert.Equal("Emphasis", (string?)run.Element(w + "rPr")?.Element(w + "rStyle")?.Attribute(w + "val"));
                var start = elements.FindIndex(e => e.Name == w + "commentRangeStart" && (string?)e.Attribute(w + "id") == "7");
                var end = elements.FindIndex(e => e.Name == w + "commentRangeEnd" && (string?)e.Attribute(w + "id") == "7");
                Assert.Equal(sameComment, start >= 0 && start < x && x < end);
            }
            CheckInserted();
            view.Undo();
            Assert.DoesNotContain(paragraph.Runs, run => run.Text == "X");
            view.Redo();
            CheckInserted();
        }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TypingInsideStyledCommentedLiteralPreservesOwnershipOnSaveAndHistory(bool after)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, paragraph, _) = Create();
            var source = paragraph.Runs[after ? 2 : 0];
            source.StyleId = "Emphasis";
            source.CommentId = 7;
            view.Document.Comments[7] = new Comment(7, "Review", "Reviewer");
            void CheckSaved(string expected)
            {
                using var output = new MemoryStream();
                DocxWriter.Write(view.Document, output);
                output.Position = 0;
                using var zip = new ZipArchive(output, ZipArchiveMode.Read);
                using var stream = zip.GetEntry("word/document.xml")!.Open();
                var xml = XDocument.Load(stream);
                XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
                var elements = xml.Descendants().ToList();
                var start = elements.FindIndex(e => e.Name == w + "commentRangeStart");
                var end = elements.FindIndex(e => e.Name == w + "commentRangeEnd");
                Assert.True(start >= 0 && end > start);
                Assert.Equal(expected, string.Concat(elements.Skip(start + 1).Take(end - start - 1)
                    .Where(e => e.Name == w + "t").Select(e => e.Value)));
                foreach (var run in xml.Descendants(w + "r").Where(r => r.Descendants(w + "t").Any()))
                {
                    if (run.Descendants(w + "t").Any(t => expected.Contains(t.Value, StringComparison.Ordinal)))
                        Assert.Equal("Emphasis", (string?)run.Element(w + "rPr")?.Element(w + "rStyle")?.Attribute(w + "val"));
                }
            }
            view.MoveCaretToBlock(0, after ? 7 : 2);
            view.InsertText("X");
            var typed = Assert.Single(paragraph.Runs, run => run.Text == "X");
            Assert.Equal("Emphasis", typed.StyleId);
            Assert.Equal(7, typed.CommentId);
            CheckSaved(after ? "riXght" : "leXft");
            view.Undo();
            CheckSaved(after ? "right" : "left");
            view.Redo();
            CheckSaved(after ? "riXght" : "leXft");
        }));
    }

    [Theory]
    [InlineData("customXml", false)]
    [InlineData("customXml", true)]
    [InlineData("smartTag", false)]
    [InlineData("smartTag", true)]
    [InlineData("dir", false)]
    [InlineData("dir", true)]
    public async Task TypingInsideWrappedLiteralPreservesScopeOnSaveAndHistory(string kind, bool after)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, paragraph, field) = Create();
            var document = view.Document;
            foreach (var run in new[] { paragraph.Runs[0], paragraph.Runs[2] })
            {
                if (kind == "customXml") run.InlineCustomXml = new BlockCustomXml("item", "urn:test");
                if (kind == "smartTag") run.SmartTag = new InlineSmartTag("item", "urn:test");
                if (kind == "dir")
                {
                    run.BidiScope = new InlineBidiScope(InlineBidiKind.Direction, "rtl");
                    run.BidiOriginalRtl = false;
                    run.Formatting = run.Formatting with { Rtl = true };
                }
            }
            object? Scope(Run run) => kind switch
            {
                "customXml" => run.InlineCustomXml,
                "smartTag" => run.SmartTag,
                _ => run.BidiScope,
            };
            var expectedScope = Scope(paragraph.Runs[after ? 2 : 0]);
            void CheckSaved(string left, string right)
            {
                using var output = new MemoryStream();
                DocxWriter.Write(document, output);
                output.Position = 0;
                using var zip = new ZipArchive(output, ZipArchiveMode.Read);
                using var stream = zip.GetEntry("word/document.xml")!.Open();
                var xml = XDocument.Load(stream);
                XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
                var wrappers = xml.Descendants(w + kind).ToArray();
                Assert.Equal(2, wrappers.Length);
                string Text(XElement element) => string.Concat(element.Descendants(w + "t").Select(t => t.Value));
                Assert.Equal(left, Text(wrappers[0]));
                Assert.Equal(right, Text(wrappers[1]));
                if (kind == "dir")
                    Assert.Empty(wrappers[0].Descendants(w + "rtl"));
            }
            view.MoveCaretToBlock(0, after ? 7 : 2);
            view.InsertText("X");
            var typed = Assert.Single(paragraph.Runs, run => run.Text == "X");
            Assert.Same(expectedScope, Scope(typed));
            Assert.Same(field, Assert.Single(paragraph.Runs, run => run.FieldKind == RunFieldKind.PageNumber));
            CheckSaved(after ? "left" : "leXft", after ? "riXght" : "right");
            view.Undo();
            CheckSaved("left", "right");
            view.Redo();
            CheckSaved(after ? "left" : "leXft", after ? "riXght" : "right");
        }));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task TypingInsideLiteralPreservesFieldBoundariesAndHistory(bool after, bool tracked)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, paragraph, field) = Create();
            if (tracked)
                view.ToggleTrackChanges();
            var offset = after ? 7 : 2; // "left" + displayed PAGE (one character) + "ri"
            view.MoveCaretToBlock(0, offset);
            view.InsertText("XY");

            void Check(bool inserted)
            {
                var runs = paragraph.Runs;
                var index = runs.FindIndex(run => run.FieldKind == RunFieldKind.PageNumber);
                Assert.True(index >= 0);
                Assert.Same(field, runs[index]);
                Assert.Equal("cached-source", field.Text);
                Assert.Equal(index, paragraph.BookmarkBoundaries[0].RunIndex);
                Assert.Equal(index + 1, paragraph.BookmarkBoundaries[1].RunIndex);
                Assert.Equal(index, paragraph.PermissionBoundaries[0].RunIndex);
                Assert.Equal(index + 1, paragraph.PermissionBoundaries[1].RunIndex);
                Assert.Equal(inserted
                    ? after ? "leftcached-sourceriXYght" : "leXYftcached-sourceright"
                    : "leftcached-sourceright", paragraph.PlainText);
                if (inserted)
                {
                    var typed = Assert.Single(runs, run => run.Text == "XY");
                    Assert.Equal(after, typed.Formatting.Italic);
                    Assert.Equal(!after, typed.Formatting.Bold);
                    Assert.Equal(tracked ? RevisionKind.Inserted : RevisionKind.None, typed.Revision);
                    if (tracked)
                        Assert.Equal(view.RevisionAuthor, typed.RevisionAuthor);
                }
            }

            Check(true);
            Assert.Equal((0, offset + 2), view.CaretPositionForTest);
            view.Undo();
            Check(false);
            view.Redo();
            Check(true);
        }));
    }

    [Fact]
    public async Task ProtectedAndForeignTrackedLiteralAreNotModified()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, paragraph, field) = Create();
            view.SetProtection(ProtectionMode.ReadOnly);
            view.MoveCaretToBlock(0, 2);
            view.InsertText("X");
            Assert.Equal("leftcached-sourceright", paragraph.PlainText);
            Assert.Same(field, paragraph.Runs[1]);
            Assert.False(view.CanUndo);

            (view, paragraph, field) = Create();
            view.ToggleTrackChanges();
            paragraph.Runs[2].Revision = RevisionKind.Inserted;
            paragraph.Runs[2].RevisionAuthor = "Other reviewer";
            view.MoveCaretToBlock(0, 7);
            view.InsertText("X");
            Assert.Equal("leftcached-sourceright", paragraph.PlainText);
            Assert.Equal("Other reviewer", paragraph.Runs[2].RevisionAuthor);
            Assert.False(view.CanUndo);
        }));
    }

    [Fact]
    public async Task TypingInsideDisplayedFieldDoesNotSplitIt()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, paragraph, field) = Create();
            field.FieldLocked = true; // Locked fields display their full cached result.
            view.MoveCaretToBlock(0, 7);
            view.InsertText("X");
            Assert.Equal("leftcached-sourceright", paragraph.PlainText);
            Assert.Same(field, paragraph.Runs[1]);
            Assert.False(view.CanUndo);
        }));
    }

    private static (DocumentView View, Paragraph Paragraph, Run Field) Create()
    {
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("left", new RunFormatting { Bold = true }));
        var field = new Run("cached-source") { FieldKind = RunFieldKind.PageNumber };
        paragraph.Runs.Add(field);
        paragraph.Runs.Add(new Run("right", new RunFormatting { Italic = true }));
        paragraph.BookmarkBoundaries.Add(new BookmarkBoundary("b", BookmarkBoundaryKind.Start, 1, "field"));
        paragraph.BookmarkBoundaries.Add(new BookmarkBoundary("b", BookmarkBoundaryKind.End, 2));
        paragraph.PermissionBoundaries.Add(new PermissionBoundary(BookmarkBoundaryKind.Start, 1, []));
        paragraph.PermissionBoundaries.Add(new PermissionBoundary(BookmarkBoundaryKind.End, 2, []));
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(paragraph);
        var view = new DocumentView();
        view.LoadDocument(document);
        view.Measure(new Size(900, 3000));
        return (view, paragraph, field);
    }
}
