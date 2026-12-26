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
