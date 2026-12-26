using Avalonia;
using FluentAssertions;
using Free.Shared.Pdf;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;
using Xunit;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewRubyLayoutTests
{
    [Fact]
    public async Task Column_ruby_uses_physical_clip_for_screen_pdf_and_guide_hits()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var ruby = new RubyAnnotation { Alignment = RubyAlignment.Left, PhoneticSizeHalfPoints = 10 };
            ruby.BaseFragments.Add(new RubyTextFragment("漢字漢字漢字漢字", RunFormatting.Default));
            ruby.PhoneticFragments.Add(new RubyTextFragment("かんじかんじかんじかんじ", RunFormatting.Default));
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Page.ColumnCount = 2;
            var paragraph = new Paragraph
            {
                Formatting = ParagraphFormatting.Default with { IndentLeftPt = -90 }
            };
            paragraph.Runs.Add(Run.FromRuby(ruby));
            doc.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 2000));
            var guide = view.RubyGuideBoundsForTest.Single();
            Assert.True(guide.Clip.HasValue);
            var clip = guide.Clip.Value;
            Assert.True(guide.Bounds.Left < clip.Left);
            var y = guide.Bounds.Top + guide.Bounds.Height / 2;
            Assert.False(view.HitRubyGuideForTest(new Point((guide.Bounds.Left + clip.Left) / 2, y)));
            Assert.True(view.HitRubyGuideForTest(new Point(clip.Left + 1, y)));
            var ops = view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfClipGroup>();
            Assert.Contains(ops, group => group.Ops.OfType<PdfText>().Any(text => text.Text == "かんじかんじかんじかんじ"));
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task Pdf_places_the_phonetic_guide_above_the_base_without_editable_characters()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var ruby = new RubyAnnotation { PhoneticSizeHalfPoints = 10 };
            ruby.BaseFragments.Add(new RubyTextFragment("漢字", RunFormatting.Default));
            ruby.PhoneticFragments.Add(new RubyTextFragment("かんじ", RunFormatting.Default));
            var paragraph = new Paragraph();
            paragraph.Runs.Add(Run.FromRuby(ruby));
            var doc = new TextDocument();
            doc.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(800, 2000));

            var text = view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfText>().ToArray();
            var guide = text.Single(op => op.Text == "かんじ");
            guide.FontSize.Should().Be(5);
            text.Where(op => op.Text.Contains('漢') || op.Text.Contains('字'))
                .Should().OnlyContain(op => op.Y < guide.Y);
            ((Paragraph)view.Document.Blocks[0]).PlainText.Should().Be("漢字");
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task Hidden_ruby_does_not_leak_into_pdf()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var ruby = new RubyAnnotation();
            ruby.BaseFragments.Add(new RubyTextFragment("漢", RunFormatting.Default));
            ruby.PhoneticFragments.Add(new RubyTextFragment("かん", RunFormatting.Default));
            var run = Run.FromRuby(ruby);
            run.Formatting = run.Formatting with { Hidden = true };
            var paragraph = new Paragraph("Visible");
            paragraph.Runs.Add(run);
            var doc = new TextDocument();
            doc.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(800, 2000));
            view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfText>()
                .Should().NotContain(op => op.Text.Contains("かん"));
        });
        Assert.True(ran);
    }
}
