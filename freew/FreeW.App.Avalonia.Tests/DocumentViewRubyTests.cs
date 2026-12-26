using Avalonia;
using FluentAssertions;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;
using Xunit;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewRubyTests
{
    [Fact]
    public async Task Editing_neighbouring_text_preserves_the_phonetic_guide()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var ruby = new RubyAnnotation { PhoneticSizeHalfPoints = 10, RaiseHalfPoints = 20 };
            ruby.BaseFragments.Add(new RubyTextFragment("漢字", RunFormatting.Default));
            ruby.PhoneticFragments.Add(new RubyTextFragment("かんじ", RunFormatting.Default));
            var paragraph = new Paragraph("Before ");
            paragraph.Runs.Add(Run.FromRuby(ruby));
            paragraph.Runs.Add(new Run(" after"));
            var doc = new TextDocument();
            doc.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(800, 2000));
            view.SetSelectionRangePublic(0, 0, 0, 6);
            view.ToggleBold();
            ((Paragraph)view.Document.Blocks[0]).Runs.Should().ContainSingle(run => run.Ruby != null);
            view.MoveCaretToBlock(0, 0);
            view.InsertText("X");
            var updated = (Paragraph)view.Document.Blocks[0];
            updated.PlainText.Should().Be("XBefore 漢字 after");
            updated.Runs.Single(run => run.Ruby is not null).Ruby!.PhoneticFragments
                .Select(fragment => fragment.Text).Should().Equal("かんじ");
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task Insertion_inside_a_guide_keeps_the_annotation_atomic()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var ruby = new RubyAnnotation();
            ruby.BaseFragments.Add(new RubyTextFragment("漢字", RunFormatting.Default));
            ruby.PhoneticFragments.Add(new RubyTextFragment("かんじ", RunFormatting.Default));
            var paragraph = new Paragraph();
            paragraph.Runs.Add(Run.FromRuby(ruby));
            var doc = new TextDocument();
            doc.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(800, 2000));
            view.MoveCaretToBlock(0, 1);
            view.InsertText("X");
            var updated = (Paragraph)view.Document.Blocks[0];
            updated.PlainText.Should().Be("漢字X");
            updated.Runs.Should().ContainSingle(run => run.Ruby != null);
        });
        Assert.True(ran);
    }
}
