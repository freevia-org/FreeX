using Free.Shared.TextSearch;

namespace FreeW.Core.Model.Tests;

public sealed class ProofingDiagnosticPlannerTests
{
    [Fact]
    public void Build_can_address_nested_table_paragraphs_in_document_order()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var table = new Table();
        var row = new TableRow();
        var cell = new TableCell("teh");
        var nested = new Table();
        var nestedRow = new TableRow();
        nestedRow.Cells.Add(new TableCell("teh"));
        nested.Rows.Add(nestedRow);
        cell.NestedTables.Add(nested);
        row.Cells.Add(cell);
        table.Rows.Add(row);
        doc.Blocks.Add(table);

        ProofingDiagnosticPlanner.Build(doc, true).Should().BeEmpty();
        var issues = ProofingDiagnosticPlanner.Build(doc, true, null, null, includeTables: true);
        issues.Should().HaveCount(2);
        issues[0].TableParagraph.Should().Be(new TableParagraphAddress(0, 0, -1, 0,
            new TableParagraphAddress(0, 0, 0)));
        issues[1].TableParagraph.Should().Be(new TableParagraphAddress(0, 0, 0));
    }

    [Fact]
    public void Build_uses_host_dictionary_and_falls_back_when_language_is_unavailable()
    {
        var doc = DocumentWithRun(new Run("mispellt teh", new RunFormatting { LanguageTag = "en-GB" }));
        var provider = new TestSpellingProvider();
        var diagnostics = ProofingDiagnosticPlanner.Build(doc, true, null, null, provider);
        var issue = diagnostics.Should().ContainSingle().Which;
        issue.Word.Should().Be("mispellt");
        issue.SuggestionsOrEmpty.Should().ContainSingle().Which.Replacement.Should().Be("misspelt");
        provider.Languages.Should().OnlyContain(language => language == "en-GB");

        var unavailable = ProofingDiagnosticPlanner.Build(doc, true, null, null, new TestSpellingProvider(unavailable: true));
        unavailable.Should().ContainSingle().Which.Word.Should().Be("teh");
    }

    private sealed class TestSpellingProvider(bool unavailable = false) : IProofingSpellingProvider
    {
        public List<string?> Languages { get; } = [];
        public List<string> Words { get; } = [];

        public ProofingSpellingResult? Check(string word, string? languageTag)
        {
            Languages.Add(languageTag);
            Words.Add(word);
            return unavailable ? null : word == "mispellt"
                ? new ProofingSpellingResult(false, ["misspelt"])
                : new ProofingSpellingResult(true, []);
        }
    }

    [Fact]
    public void Build_keeps_combining_marks_in_words_across_runs()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("cafe"));
        paragraph.Runs.Add(new Run("\u0301"));
        doc.Blocks.Add(paragraph);
        var provider = new TestSpellingProvider();

        ProofingDiagnosticPlanner.Build(doc, true, null, null, provider).Should().BeEmpty();
        provider.Words.Should().Equal("caf\u00e9");
        ProofingDiagnosticPlanner.NormalizeWord("cafe\u0301").Should().Be("caf\u00e9");
        ProofingDiagnosticPlanner.Build(doc, true, ["caf\u00e9"], null, provider).Should().BeEmpty();
        provider.Words.Should().ContainSingle();
    }

    [Fact]
    public void Build_preserves_supplementary_letters_and_utf16_offsets_across_runs()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("! \ud801"));
        paragraph.Runs.Add(new Run("\udc00x"));
        doc.Blocks.Add(paragraph);
        var provider = new TestSpellingProvider();

        ProofingDiagnosticPlanner.Build(doc, true, null, null, provider).Should().BeEmpty();
        provider.Words.Should().Equal("\U00010400x");
        ProofingDiagnosticPlanner.NormalizeWord("!\U00010400x!").Should().Be("\U00010428x");
        ProofingDiagnosticPlanner.Build(doc, true, ["\U00010400x"], null, provider).Should().BeEmpty();
        provider.Words.Should().ContainSingle();
    }

    [Fact]
    public void Build_detects_known_typo()
    {
        var doc = DocumentWithRun(new Run("This is teh typo."));

        var diagnostic = ProofingDiagnosticPlanner.Build(doc, spellCheckEnabled: true).Should()
            .ContainSingle()
            .Which;

        diagnostic.Word.Should().Be("teh");
        diagnostic.NormalizedWord.Should().Be("teh");
        diagnostic.Kind.Should().Be(ProofingDiagnosticKind.Spelling);
        diagnostic.BlockIndex.Should().Be(0);
        diagnostic.RunIndex.Should().Be(0);
        diagnostic.RunOffset.Should().Be(8);
        diagnostic.ParagraphOffset.Should().Be(8);
        diagnostic.Length.Should().Be(3);
    }

    [Fact]
    public void Build_suppresses_diagnostics_when_spellcheck_disabled()
    {
        var doc = DocumentWithRun(new Run("teh teh"));

        ProofingDiagnosticPlanner.Build(doc, spellCheckEnabled: false)
            .Should().BeEmpty();
    }

    [Theory]
    [InlineData(true, false, ProofingDiagnosticKind.Grammar)]
    [InlineData(false, true, ProofingDiagnosticKind.Spelling)]
    public void BuildVisibleIndicators_honors_document_error_visibility_independently(
        bool hideSpelling,
        bool hideGrammar,
        ProofingDiagnosticKind expectedKind)
    {
        var doc = DocumentWithRun(new Run("teh the the"));
        doc.HideSpellingErrors = hideSpelling;
        doc.HideGrammaticalErrors = hideGrammar;

        ProofingDiagnosticPlanner.Build(doc, spellCheckEnabled: true)
            .Should().HaveCount(2, "hiding indicators must retain the underlying diagnostics");
        ProofingDiagnosticPlanner.BuildVisibleIndicators(doc, spellCheckEnabled: true)
            .Should().ContainSingle()
            .Which.Kind.Should().Be(expectedKind);
    }

    [Fact]
    public void BuildVisibleIndicators_hides_both_kinds_without_removing_diagnostics()
    {
        var doc = DocumentWithRun(new Run("teh the the"));
        doc.HideSpellingErrors = true;
        doc.HideGrammaticalErrors = true;

        ProofingDiagnosticPlanner.BuildVisibleIndicators(doc, spellCheckEnabled: true).Should().BeEmpty();
        ProofingDiagnosticPlanner.Build(doc, spellCheckEnabled: true).Should().HaveCount(2);
    }

    [Fact]
    public void Build_suppresses_custom_dictionary_words()
    {
        var doc = DocumentWithRun(new Run("teh"));
        var dictionary = new CustomDictionary(["teh"]);

        ProofingDiagnosticPlanner.Build(doc, spellCheckEnabled: true, dictionary)
            .Should().BeEmpty();
    }

    [Fact]
    public void Build_carries_run_language_tag()
    {
        var doc = DocumentWithRun(new Run("teh", new RunFormatting { LanguageTag = "fr-FR" }));

        ProofingDiagnosticPlanner.Build(doc, spellCheckEnabled: true)
            .Should().ContainSingle()
            .Which.LanguageTag.Should().Be("fr-FR");
    }

    [Fact]
    public void Build_carries_run_and_paragraph_offsets()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("Hello "));
        paragraph.Runs.Add(new Run("teh world"));
        doc.Blocks.Add(paragraph);

        var diagnostic = ProofingDiagnosticPlanner.Build(doc, spellCheckEnabled: true)
            .Should().ContainSingle()
            .Which;

        diagnostic.RunIndex.Should().Be(1);
        diagnostic.RunOffset.Should().Be(0);
        diagnostic.ParagraphOffset.Should().Be(6);
    }

    [Fact]
    public void Build_detects_word_split_across_runs()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("t"));
        paragraph.Runs.Add(new Run("eh"));
        doc.Blocks.Add(paragraph);

        var diagnostic = ProofingDiagnosticPlanner.Build(doc, spellCheckEnabled: true)
            .Should().ContainSingle()
            .Which;

        diagnostic.Word.Should().Be("teh");
        diagnostic.RunIndex.Should().Be(0);
        diagnostic.RunOffset.Should().Be(0);
        diagnostic.ParagraphOffset.Should().Be(0);
        diagnostic.Length.Should().Be(3);
    }

    [Fact]
    public void Build_avoids_false_positive_for_normal_words()
    {
        var doc = DocumentWithRun(new Run("The quick brown fox jumps over the lazy dog."));

        ProofingDiagnosticPlanner.Build(doc, spellCheckEnabled: true)
            .Should().BeEmpty();
    }

    [Fact]
    public void Build_skips_url_and_email_like_tokens()
    {
        var doc = DocumentWithRun(new Run("mail teh@example.com and visit https://teh.example"));

        ProofingDiagnosticPlanner.Build(doc, spellCheckEnabled: true)
            .Should().BeEmpty();
    }

    [Fact]
    public void Build_detects_adjacent_repeated_word_as_grammar_on_second_word()
    {
        var doc = DocumentWithRun(new Run("This is the the issue."));

        var diagnostic = ProofingDiagnosticPlanner.Build(doc, spellCheckEnabled: true).Should()
            .ContainSingle()
            .Which;

        diagnostic.Kind.Should().Be(ProofingDiagnosticKind.Grammar);
        diagnostic.Word.Should().Be("the");
        diagnostic.NormalizedWord.Should().Be("the");
        diagnostic.BlockIndex.Should().Be(0);
        diagnostic.RunIndex.Should().Be(0);
        diagnostic.RunOffset.Should().Be(12);
        diagnostic.ParagraphOffset.Should().Be(12);
        diagnostic.Length.Should().Be(3);
    }

    [Fact]
    public void Build_detects_repeated_word_case_insensitively_across_runs()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("The "));
        paragraph.Runs.Add(new Run("the answer"));
        doc.Blocks.Add(paragraph);

        var diagnostic = ProofingDiagnosticPlanner.Build(doc, spellCheckEnabled: true)
            .Should().ContainSingle()
            .Which;

        diagnostic.Kind.Should().Be(ProofingDiagnosticKind.Grammar);
        diagnostic.RunIndex.Should().Be(1);
        diagnostic.RunOffset.Should().Be(0);
        diagnostic.ParagraphOffset.Should().Be(4);
    }

    [Fact]
    public void Build_suppresses_no_proof_run_and_keeps_adjacent_typo_diagnostic()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("teh", RunFormatting.Default with { NoProof = true }));
        paragraph.Runs.Add(new Run(" teh"));
        doc.Blocks.Add(paragraph);

        var diagnostic = ProofingDiagnosticPlanner.Build(doc, spellCheckEnabled: true)
            .Should().ContainSingle().Which;

        diagnostic.Word.Should().Be("teh");
        diagnostic.RunIndex.Should().Be(1);
        diagnostic.ParagraphOffset.Should().Be(4);
    }

    [Fact]
    public void Build_treats_no_proof_run_as_grammar_boundary()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("the ", RunFormatting.Default with { NoProof = true }));
        paragraph.Runs.Add(new Run("the answer"));
        doc.Blocks.Add(paragraph);

        ProofingDiagnosticPlanner.Build(doc, spellCheckEnabled: true).Should().BeEmpty();
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Build_honors_no_proof_from_document_default_or_style(bool defaultNoProof, bool styleNoProof)
    {
        var doc = DocumentWithRun(new Run("teh"));
        doc.DefaultRun = doc.DefaultRun with { NoProof = defaultNoProof };
        if (styleNoProof)
        {
            doc.Styles["NoProofStyle"] = new DocumentStyle
            {
                Id = "NoProofStyle",
                Name = "No proof style",
                Run = RunFormatting.Default with { NoProof = true },
            };
            ((Paragraph)doc.Blocks[0]).StyleId = "NoProofStyle";
        }

        ProofingDiagnosticPlanner.Build(doc, spellCheckEnabled: true).Should().BeEmpty();
    }

    [Fact]
    public void Build_avoids_repeated_word_false_positive_across_punctuation_url_and_email_boundaries()
    {
        var doc = DocumentWithRun(new Run("the, the. the www.the the mail the@example.com the"));

        ProofingDiagnosticPlanner.Build(doc, spellCheckEnabled: true)
            .Where(diagnostic => diagnostic.RuleId == GrammarRuleIds.RepeatedWord)
            .Should().BeEmpty();
    }

    private static TextDocument DocumentWithRun(Run run)
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(run);
        doc.Blocks.Add(paragraph);
        return doc;
    }
}
