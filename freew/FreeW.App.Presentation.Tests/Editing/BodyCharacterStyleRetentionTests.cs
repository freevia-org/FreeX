using System.Text.Json;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.Core.IO;

namespace FreeW.App.Presentation.Tests.Editing;

// These public canonical edits test authored character-style identity, independently
// of native-client admission, glyph projection, or the effective SmallCaps value.
public sealed class BodyCharacterStyleRetentionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReplacingPlainPrefixRetainsEqualDirectFormatStyledSuffix(bool directOff)
    {
        using var fixture = new Fixture(directOff, splitSuffix: false);
        fixture.Prefix.Formatting.Should().BeSameAs(fixture.Suffix[0].Formatting);
        fixture.Prefix.StyleId.Should().BeNull();
        fixture.Suffix[0].StyleId.Should().Be("CaseSmall");
        fixture.Effective(fixture.Prefix).SmallCaps.Should().BeFalse();
        fixture.Effective(fixture.Suffix[0]).SmallCaps.Should().Be(!directOff);
        fixture.AssertExport("DROP", "TAIL");

        var result = fixture.ReplacePrefix();

        fixture.AssertEdited(result);
        fixture.AssertExport("X", "TAIL");
        fixture.AssertReplay();
    }

    [Fact]
    public void EqualDirectFormatSuffixRunsWithSameCharacterStyleStillCoalesce()
    {
        using var fixture = new Fixture(directOff: false, splitSuffix: true);
        fixture.Prefix.Formatting.Should().NotBe(fixture.Suffix[0].Formatting);
        fixture.Suffix.Select(run => run.StyleId).Should().Equal("CaseSmall", "CaseSmall");
        fixture.Suffix[0].Formatting.Should().BeSameAs(fixture.Suffix[1].Formatting);
        fixture.AssertExport("DROP", "TAIL");

        var result = fixture.ReplacePrefix();

        fixture.AssertEdited(result);
        fixture.Paragraph.Runs.Should().HaveCount(2,
            "equal source style IDs may coalesce while the plain prefix remains separate");
        fixture.Paragraph.Runs[1].Text.Should().Be("TAIL");
        fixture.AssertExport("X", "TAIL");
        fixture.AssertReplay();
    }

    private sealed class Fixture : IDisposable
    {
        internal TextDocument Document { get; }
        internal Paragraph Paragraph { get; }
        internal Run Prefix { get; }
        internal Run[] Suffix { get; }
        private readonly DocumentEditingSession _session = new();
        private readonly OpenDocumentEditingSession _owner;
        private readonly DocumentEditingViewLease _lease;
        private readonly IDisposable _observe;
        private readonly List<DocumentCommittedTransition> _transitions = [];
        private readonly List<DocumentCommittedObserverFault> _faults = [];
        private readonly KeyValuePair<string, DocumentStyle>[] _styles;
        private readonly string _catalog;
        private readonly string _before;
        private readonly Run[] _originalRuns;
        private readonly string[] _originalValues;
        private readonly DocumentCommittedStateSnapshot _initial;
        private DocumentCommittedStateSnapshot _edited;
        private int _changed;

        internal Fixture(bool directOff, bool splitSuffix)
        {
            Document = TextDocument.CreateEmpty();
            Document.Properties.Clear(); Document.Blocks.Clear(); Document.Styles.Clear();
            var raw = new RunFormatting
            {
                FontFamily = "Aptos", FontSizePt = 11, LanguageTag = "en-US",
                ColorHex = "#602B80",
                ExplicitlyOff = directOff ? RunToggleOverrides.SmallCaps : RunToggleOverrides.None,
            };
            Document.DefaultRun = raw;
            Document.Styles["Normal"] = new DocumentStyle
                { Id = "Normal", Name = "Normal", IsDefault = true, Run = raw };
            Document.Styles["CaseSmall"] = new DocumentStyle
            {
                Id = "CaseSmall", Name = "Case Small", Type = StyleType.Character,
                Run = new RunFormatting { SmallCaps = true },
            };
            Paragraph = new Paragraph { StyleId = "Normal" };
            Prefix = new Run("DROP", splitSuffix ? raw with { Bold = true } : raw);
            Suffix = (splitSuffix ? new[] { "TA", "IL" } : new[] { "TAIL" })
                .Select(text => new Run(text, raw) { StyleId = "CaseSmall" }).ToArray();
            Paragraph.Runs.Add(Prefix); Paragraph.Runs.AddRange(Suffix);
            Document.Blocks.Add(Paragraph);
            _styles = Document.Styles.ToArray(); _catalog = JsonSerializer.Serialize(Document.Styles);
            _originalRuns = Paragraph.Runs.ToArray();
            _originalValues = _originalRuns.Select(run => JsonSerializer.Serialize(run)).ToArray();
            _before = Raw();
            _owner = new OpenDocumentEditingSession(Document);
            _lease = _owner.AttachBodyView(_session);
            _session.Document.Should().BeSameAs(Document);
            _session.Commands.IsDocumentBindingCurrent.Should().BeTrue();
            _initial = _owner.GetCommittedState();
            _observe = _owner.ObserveCommittedTransitions(_transitions.Add, _faults.Add);
            _owner.Changed += () => _changed++;
            _session.Commands.CanUndo.Should().BeFalse();
        }

        internal RunFormatting Effective(Run run) => DocumentRunFormattingResolver.Resolve(Document, Paragraph, run);

        internal DocumentTextEditResult ReplacePrefix()
        {
            // Reversed public range proves normalization and the returned insertion caret;
            // this fixture does not inject a native selection or claim UI caret replay.
            var range = new DocumentTextRange(new(0, 4), new(0, 0));
            range.IsCollapsed.Should().BeFalse();
            _session.TryReplaceBodyText(range, "X", Prefix.Formatting, hyperlink: null, out var result)
                .Should().BeTrue();
            return result;
        }

        internal void AssertEdited(DocumentTextEditResult result)
        {
            result.Caret.Should().Be(new DocumentTextPosition(0, 1));
            result.KeptDeletedText.Should().BeFalse();
            Document.Blocks.Should().ContainSingle().Which.Should().BeSameAs(Paragraph);
            Paragraph.PlainText.Should().Be("XTAIL");
            At(Paragraph, 0).StyleId.Should().BeNull();
            // This is the first capability assertion after the public edit. A plain
            // merged XTAIL must not hide the untouched suffix's authored rStyle.
            for (var offset = 1; offset < Paragraph.PlainText.Length; offset++)
            {
                At(Paragraph, offset).StyleId.Should().Be("CaseSmall");
                At(Paragraph, offset).Formatting.Should().BeSameAs(Suffix[0].Formatting);
                At(Paragraph, offset).Formatting.Should().Be(Suffix[0].Formatting);
            }
            Effective(At(Paragraph, 1)).SmallCaps.Should().Be(!Suffix[0].Formatting.ExplicitlyOff.HasFlag(RunToggleOverrides.SmallCaps));
            AssertCatalogAndOriginalRuns();
            _changed.Should().Be(1); _faults.Should().BeEmpty();
            _transitions.Should().ContainSingle().Which.Kind.Should().Be(DocumentCommittedTransitionKind.HistoryCommit);
            _transitions[0].Before.Identity.Should().Be(_initial.Identity);
            _edited = _owner.GetCommittedState();
            _edited.Identity.Should().NotBe(_initial.Identity);
            _transitions[0].After.Identity.Should().Be(_edited.Identity);
            _session.Commands.CanUndo.Should().BeTrue(); _session.Commands.CanRedo.Should().BeFalse();
        }

        internal void AssertReplay()
        {
            var after = Raw();
            _session.Commands.Undo().Should().BeTrue();
            Raw().Should().Be(_before);
            Paragraph.Runs.Should().Equal(_originalRuns, (actual, expected) => ReferenceEquals(actual, expected));
            _owner.GetCommittedState().Identity.Should().Be(_initial.Identity);
            _session.Commands.CanUndo.Should().BeFalse(); _session.Commands.CanRedo.Should().BeTrue();
            AssertCatalogAndOriginalRuns(); AssertExport("DROP", "TAIL");
            _session.Commands.Redo().Should().BeTrue();
            Raw().Should().Be(after);
            _owner.GetCommittedState().Identity.Should().Be(_edited.Identity);
            _session.Commands.CanUndo.Should().BeTrue(); _session.Commands.CanRedo.Should().BeFalse();
            AssertCatalogAndOriginalRuns(); AssertExport("X", "TAIL");
            _changed.Should().Be(3); _faults.Should().BeEmpty();
            _transitions.Select(item => item.Kind).Should().Equal(
                DocumentCommittedTransitionKind.HistoryCommit, DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo);
        }

        internal void AssertExport(string prefix, string suffix)
        {
            var before = Raw(); var state = _owner.GetCommittedState(); var count = _transitions.Count;
            using var stream = new MemoryStream(); DocxWriter.Write(Document, stream); stream.Position = 0;
            var fresh = DocxReader.Read(stream);
            var paragraph = fresh.Blocks.OfType<Paragraph>().Should().ContainSingle().Which;
            paragraph.PlainText.Should().Be(prefix + suffix);
            At(paragraph, 0).StyleId.Should().BeNull();
            At(paragraph, prefix.Length).StyleId.Should().Be("CaseSmall");
            var raw = At(paragraph, prefix.Length).Formatting; var source = Suffix[0].Formatting;
            raw.FontFamily.Should().Be(source.FontFamily); raw.FontSizePt.Should().Be(source.FontSizePt);
            raw.LanguageTag.Should().Be(source.LanguageTag); raw.ColorHex.Should().Be(source.ColorHex);
            raw.ExplicitlyOff.HasFlag(RunToggleOverrides.SmallCaps).Should()
                .Be(source.ExplicitlyOff.HasFlag(RunToggleOverrides.SmallCaps));
            fresh.Styles["CaseSmall"].Type.Should().Be(StyleType.Character);
            fresh.Styles["CaseSmall"].Run.SmallCaps.Should().BeTrue();
            DocumentRunFormattingResolver.Resolve(fresh, paragraph, At(paragraph, prefix.Length)).SmallCaps.Should()
                .Be(!source.ExplicitlyOff.HasFlag(RunToggleOverrides.SmallCaps));
            Raw().Should().Be(before); _owner.GetCommittedState().Should().Be(state);
            _transitions.Should().HaveCount(count); AssertCatalogAndOriginalRuns();
        }

        private void AssertCatalogAndOriginalRuns()
        {
            JsonSerializer.Serialize(Document.Styles).Should().Be(_catalog);
            Document.Styles.Keys.Should().Equal(_styles.Select(pair => pair.Key));
            foreach (var pair in _styles) Document.Styles[pair.Key].Should().BeSameAs(pair.Value);
            _originalRuns.Select(run => JsonSerializer.Serialize(run)).Should().Equal(_originalValues);
        }

        private string Raw() => JsonSerializer.Serialize(new
            { Document.Blocks, Document.Styles, Document.DefaultRun, Document.DefaultParagraph, Document.Properties });

        private static Run At(Paragraph paragraph, int offset)
        {
            var start = 0;
            foreach (var run in paragraph.Runs)
            {
                if (offset >= start && offset < start + run.Text.Length) return run;
                start += run.Text.Length;
            }
            throw new InvalidOperationException("The expected source offset has no literal owner.");
        }

        public void Dispose()
        { _observe.Dispose(); _lease.Dispose(); _owner.Dispose(); }
    }
}
