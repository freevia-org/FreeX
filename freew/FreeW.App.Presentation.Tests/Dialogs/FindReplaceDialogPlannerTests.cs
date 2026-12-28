using FreeW.Core.Model;
using Free.Shared.AppServices;
using FreeW.App.Presentation.Dialogs;

namespace FreeW.App.Presentation.Tests;

public sealed class FindReplaceDialogPlannerTests
{
    [Fact]
    public void Surface_ProvidesSharedFieldsActionsMetricsAndAutomationNames()
    {
        var surface = FindReplaceDialogPlanner.Surface;

        surface.Title.Should().Be("Find & Replace");
        surface.Fields.Select(field => field.Kind).Should().Equal(
            FindReplaceDialogFieldKind.Find,
            FindReplaceDialogFieldKind.Replace);
        surface.Actions.Select(action => action.Kind).Should().Equal(
            FindReplaceDialogActionKind.FindNext,
            FindReplaceDialogActionKind.Replace,
            FindReplaceDialogActionKind.ReplaceAll,
            FindReplaceDialogActionKind.Close);
        surface.Options.Should().BeSameAs(FindReplaceDialogPlanner.OptionChoices);
        surface.Metrics.WindowWidth.Should().Be(420);
        surface.Fields.Should().OnlyContain(field => !string.IsNullOrWhiteSpace(field.AutomationId));
        surface.Options.Should().OnlyContain(option => !string.IsNullOrWhiteSpace(option.AutomationId));
        surface.Actions.Should().OnlyContain(action => !string.IsNullOrWhiteSpace(action.AutomationId));
        surface.GoToButtonAutomationId.Should().Be("FindReplaceGoToButton");
    }

    [Fact]
    public void OptionChoices_ExposeWordFindReplaceOptionsInDisplayOrder()
    {
        FindReplaceDialogPlanner.OptionChoices.Select(choice => choice.Kind)
            .Should().Equal(
                FindReplaceOptionKind.MatchCase,
                FindReplaceOptionKind.WholeWord,
                FindReplaceOptionKind.UseWildcards,
                FindReplaceOptionKind.MatchPrefix,
                FindReplaceOptionKind.MatchSuffix,
                FindReplaceOptionKind.IgnorePunctuation,
                FindReplaceOptionKind.IgnoreWhiteSpace,
                FindReplaceOptionKind.SoundsLike,
                FindReplaceOptionKind.FindAllWordForms);

        FindReplaceDialogPlanner.OptionChoices.Select(choice => choice.Label)
            .Should().Equal(
                "Match case",
                "Whole word",
                "Use wildcards  (* ? [ ] < >)",
                "Match prefix",
                "Match suffix",
                "Ignore punctuation characters",
                "Ignore white-space characters",
                "Sounds like (English)",
                "Find all word forms (English)");
    }

    [Fact]
    public void BuildOptionPlans_DisablesWholeWordWhenWildcardsAreEnabled()
    {
        var plans = FindReplaceDialogPlanner.BuildOptionPlans(new FindReplaceSearchOptions(
            MatchCase: false,
            WholeWord: true,
            UseWildcards: true));

        plans.Should().Contain(plan =>
            plan.Kind == FindReplaceOptionKind.WholeWord &&
            plan.Label == "Whole word" &&
            !plan.IsEnabled);
        // Wildcards leave only Match case (and the wildcard toggle itself) available, as in Word.
        plans.Where(plan => plan.IsEnabled).Select(plan => plan.Kind)
            .Should().Equal(FindReplaceOptionKind.MatchCase, FindReplaceOptionKind.UseWildcards);
    }

    [Fact]
    public void NormalizeOptions_ClearsWholeWordWhenWildcardsAreEnabled()
    {
        var options = FindReplaceDialogPlanner.NormalizeOptions(new FindReplaceSearchOptions(
            MatchCase: true,
            WholeWord: true,
            UseWildcards: true));

        options.MatchCase.Should().BeTrue();
        options.WholeWord.Should().BeFalse();
        options.UseWildcards.Should().BeTrue();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void TryCreateSearchRequest_RejectsMissingSearchTerm(string? term)
    {
        FindReplaceDialogPlanner.TryCreateSearchRequest(
                term,
                new FindReplaceSearchOptions(),
                out var request,
                out var error)
            .Should().BeFalse();

        request.Should().BeNull();
        error.Should().Be(FindReplaceValidationError.SearchTermRequired);
        FindReplaceDialogPlanner.ValidationMessageFor(error)
            .Should().Be(FindReplaceDialogPlanner.SearchTermRequiredMessage);
    }

    [Fact]
    public void TryCreateReplaceRequest_NormalizesReplacementAndOptions()
    {
        FindReplaceDialogPlanner.TryCreateReplaceRequest(
                "fox",
                replacement: null,
                new FindReplaceSearchOptions(MatchCase: true, WholeWord: true, UseWildcards: true),
                out var request,
                out var error)
            .Should().BeTrue();

        error.Should().BeNull();
        request.Should().NotBeNull();
        request!.Term.Should().Be("fox");
        request.Replacement.Should().BeEmpty();
        request.Options.Should().Be(new FindReplaceSearchOptions(MatchCase: true, WholeWord: false, UseWildcards: true));
    }

    [Fact]
    public void StatusBuilders_ComposeFindAndReplaceResults()
    {
        var search = new FindReplaceSearchRequest("fox", new FindReplaceSearchOptions());
        var replace = new FindReplaceReplaceRequest("fox", "wolf", new FindReplaceSearchOptions());

        FindReplaceDialogPlanner.BuildFindStatus(search, found: true).Should().BeEmpty();
        FindReplaceDialogPlanner.BuildFindStatus(search, found: false).Should().Be("\"fox\" not found.");
        FindReplaceDialogPlanner.BuildReplaceStatus(replace, replaced: true).Should().BeEmpty();
        FindReplaceDialogPlanner.BuildReplaceStatus(replace, replaced: false).Should().Be("\"fox\" not found.");
        FindReplaceDialogPlanner.BuildReplaceAllStatus(replace, replacementCount: 0).Should().Be("\"fox\" not found.");
        FindReplaceDialogPlanner.BuildReplaceAllStatus(replace, replacementCount: 1).Should().Be("Replaced 1 occurrence.");
        FindReplaceDialogPlanner.BuildReplaceAllStatus(replace, replacementCount: 2).Should().Be("Replaced 2 occurrences.");
        FindReplaceDialogPlanner.BuildReplaceAllStatus(replace, replacementCount: 1, inSelection: true)
            .Should().Be("Replaced 1 occurrence in selection.");
    }

    [Fact]
    public void ResolvePolicyText_UsesFreeWResourceDescriptors()
    {
        var text = FindReplaceDialogPlanner.ResolvePolicyText(key => $"resolved:{key}");

        text.SearchTermRequired.Should().Be($"resolved:{CommonShellResourceKeys.FindReplaceSearchTermRequired}");
        text.NoMatches.Should().Be($"resolved:{CommonShellResourceKeys.FindReplaceNoMatches}");
        text.NoReplacements.Should().Be("resolved:FreeW_FindReplace_NoReplacements");
        text.NotFoundFormat.Should().Be($"resolved:{CommonShellResourceKeys.FindReplaceNotFoundFormat}");
        text.MatchFormat.Should().Be($"resolved:{CommonShellResourceKeys.FindReplaceMatchFormat}");
        text.ReplacedOccurrencesFormat.Should().Be("resolved:FreeW_FindReplace_ReplacedOccurrences_Format");
        text.ReplacementsMadeFormat.Should().Be("resolved:FreeW_FindReplace_ReplacementsMade_Format");
        FindReplaceDialogPlanner.RequiredResourceKeys.Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void StatusBuilders_ForwardResolvedPolicyText()
    {
        var search = new FindReplaceSearchRequest("fox", new FindReplaceSearchOptions());
        var replace = new FindReplaceReplaceRequest("fox", "wolf", new FindReplaceSearchOptions());
        var text = LocalizedPolicyText();

        FindReplaceDialogPlanner.ValidationMessageFor(FindReplaceValidationError.SearchTermRequired, text)
            .Should().Be("search required");
        FindReplaceDialogPlanner.BuildFindStatus(search, found: false, text)
            .Should().Be("missing fox");
        FindReplaceDialogPlanner.BuildReplaceStatus(replace, replaced: false, text)
            .Should().Be("missing fox");
        FindReplaceDialogPlanner.BuildReplaceAllStatus(replace, replacementCount: 2, text: text)
            .Should().Be("changed 2 items");
    }

    [Fact]
    public void ShouldUsePlainEditorSearch_OnlyForDefaultOptions()
    {
        FindReplaceDialogPlanner.ShouldUsePlainEditorSearch(new FindReplaceSearchOptions()).Should().BeTrue();
        FindReplaceDialogPlanner
            .ShouldUsePlainEditorSearch(new FindReplaceSearchOptions(MatchCase: true, WholeWord: false, UseWildcards: false))
            .Should()
            .BeFalse();
        FindReplaceDialogPlanner
            .ShouldUsePlainEditorSearch(new FindReplaceSearchOptions(MatchCase: false, WholeWord: true, UseWildcards: false))
            .Should()
            .BeFalse();
        FindReplaceDialogPlanner
            .ShouldUsePlainEditorSearch(new FindReplaceSearchOptions(MatchCase: false, WholeWord: false, UseWildcards: true))
            .Should()
            .BeFalse();
    }

    [Fact]
    public void CountMatches_FindsAllCaseInsensitiveOccurrences()
    {
        var doc = BuildSampleDoc("The quick brown fox. FOX jumped over the fox.");

        var count = FindReplaceDialogPlanner.CountMatches(doc, "fox", new FindReplaceSearchOptions());

        count.Should().Be(3);
    }

    [Fact]
    public void CountMatches_RespectsMatchCase()
    {
        var doc = BuildSampleDoc("The quick brown fox. FOX jumped over the fox.");

        var count = FindReplaceDialogPlanner.CountMatches(
            doc,
            "fox",
            new FindReplaceSearchOptions(MatchCase: true, WholeWord: false, UseWildcards: false));

        count.Should().Be(2);
    }

    [Fact]
    public void CountMatches_RespectsWholeWord()
    {
        var doc = BuildSampleDoc("foxglove fox foxes");

        var count = FindReplaceDialogPlanner.CountMatches(
            doc,
            "fox",
            new FindReplaceSearchOptions(MatchCase: false, WholeWord: true, UseWildcards: false));

        count.Should().Be(1);
    }

    [Fact]
    public void CountMatches_RespectsWildcardsAndClearsWholeWord()
    {
        var doc = BuildSampleDoc("cat bat hat sat rat");

        var count = FindReplaceDialogPlanner.CountMatches(
            doc,
            "[cbh]at",
            new FindReplaceSearchOptions(MatchCase: false, WholeWord: true, UseWildcards: true));

        count.Should().Be(3);
    }

    [Fact]
    public void CountMatches_ReturnsZeroForEmptyNeedle()
    {
        var doc = BuildSampleDoc("some text");

        FindReplaceDialogPlanner.CountMatches(doc, string.Empty, new FindReplaceSearchOptions())
            .Should()
            .Be(0);
    }

    [Fact]
    public void CountMatches_SpansMultipleParagraphs()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new Paragraph { Runs = { new Run("Hello world") } });
        doc.Blocks.Add(new Paragraph { Runs = { new Run("Say hello again") } });

        var count = FindReplaceDialogPlanner.CountMatches(doc, "hello", new FindReplaceSearchOptions());

        count.Should().Be(2);
    }

    [Fact]
    public void DocumentContains_UsesPlannedSearchRequest()
    {
        var doc = BuildSampleDoc("fox");
        var request = new FindReplaceSearchRequest(
            "fox",
            new FindReplaceSearchOptions(MatchCase: true, WholeWord: true, UseWildcards: false));

        FindReplaceDialogPlanner.DocumentContains(doc, request).Should().BeTrue();
    }

    [Fact]
    public void FindAllAndMatchesExactly_UseTheNormalizedOptionPolicy()
    {
        var options = new FindReplaceSearchOptions(MatchCase: true, WholeWord: true, UseWildcards: true);

        FindReplaceDialogPlanner.FindAll("cat bat hat", "[cbh]at", options)
            .Should().HaveCount(3);
        FindReplaceDialogPlanner.MatchesExactly("BAT", "[cbh]at", options)
            .Should().BeFalse();
        FindReplaceDialogPlanner.MatchesExactly("bat", "[cbh]at", options)
            .Should().BeTrue();
    }

    [Fact]
    public void MatchesExactly_UsesAnyFullSpanForWildcardSelection()
    {
        var options = new FindReplaceSearchOptions(MatchCase: true, WholeWord: false, UseWildcards: true);

        FindReplaceDialogPlanner.MatchesExactly("xbar", "*bar", options)
            .Should().BeTrue();
    }

    [Fact]
    public void FindNextMatch_UsesOptionsAndWrapsAcrossParagraphs()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new Paragraph("first fox"));
        doc.Blocks.Add(new Paragraph("second FOX"));

        var match = FindReplaceDialogPlanner.FindNextMatch(
            doc,
            "fox",
            new FindReplaceSearchOptions(MatchCase: true, WholeWord: true, UseWildcards: false),
            fromBlock: 1,
            fromOffset: 10);

        match.Should().Be(new FindReplaceMatch(0, 6, 3));
    }

    [Theory]
    [InlineData(5, 8)]
    [InlineData(11, 0)]
    public void FindNextMatch_ManyMatchesSelectsNextOrWrapsToFirst(int fromOffset, int expectedStart)
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks[0] = new Paragraph("cat cat cat");

        var match = FindReplaceDialogPlanner.FindNextMatch(
            document,
            "cat",
            new FindReplaceSearchOptions(),
            fromBlock: 0,
            fromOffset: fromOffset);

        match.Should().Be(new FindReplaceMatch(0, expectedStart, 3));
    }

    [Theory]
    [InlineData("the", 0, 0, 0, 0, 3)]
    [InlineData("the", 0, 3, 1, 11, 3)]
    [InlineData("quick", 1, 0, 0, 4, 5)]
    [InlineData("QUICK", 0, 0, 0, 4, 5)]
    public void FindNextMatch_DefaultOptionsFindAndWrapCaseInsensitively(
        string query,
        int fromBlock,
        int fromOffset,
        int expectedBlock,
        int expectedStart,
        int expectedLength)
    {
        var match = FindReplaceDialogPlanner.FindNextMatch(
            BuildTwoParagraphDocument(),
            query,
            new FindReplaceSearchOptions(),
            fromBlock,
            fromOffset);

        match.Should().Be(new FindReplaceMatch(expectedBlock, expectedStart, expectedLength));
    }

    [Fact]
    public void FindNextMatch_ReturnsNullWhenTextIsAbsent()
    {
        FindReplaceDialogPlanner.FindNextMatch(
                BuildTwoParagraphDocument(),
                "zebra",
                new FindReplaceSearchOptions(),
                fromBlock: 0,
                fromOffset: 0)
            .Should().BeNull();
    }

    [Fact]
    public void BuildGoToTargets_ProjectsStartEndHeadingsAndBookmarksInParityOrder()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new Paragraph("Title") { StyleId = "Heading1" });
        doc.Blocks.Add(new Paragraph("Body") { BookmarkName = "BodyTarget" });

        var targets = FindReplaceDialogPlanner.BuildGoToTargets(doc);

        targets.Select(target => target.Kind).Should().Equal(
            FindReplaceGoToTargetKind.DocumentStart,
            FindReplaceGoToTargetKind.DocumentEnd,
            FindReplaceGoToTargetKind.Heading,
            FindReplaceGoToTargetKind.Bookmark);
        targets.Select(target => target.Label).Should().Equal(
            "Document start",
            "Document end",
            "  Title",
            "Bookmark: BodyTarget");
        targets.Select(target => target.BlockIndex).Should().Equal(0, 1, 0, 1);
    }

    [Fact]
    public void GoToBookmark_PreservesNestedLocationAndRejectsStaleTargets()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var outer = Table.Create(1, 1);
        var inner = Table.Create(1, 1);
        var nested = inner.Rows[0].Cells[0].Paragraphs[0];
        nested.Runs.Clear();
        nested.Runs.Add(new Run("Prefix"));
        nested.Runs.Add(new Run("Target"));
        nested.BookmarkNames.Add("same");
        nested.BookmarkBoundaries.Add(new BookmarkBoundary("pair", BookmarkBoundaryKind.Start, 1, "same"));
        outer.Rows[0].Cells[0].NestedTables.Add(inner);
        outer.Rows[0].Cells[0].Paragraphs[0].BookmarkNames.Add("same");
        doc.Blocks.Add(outer);

        var targets = FindReplaceDialogPlanner.BuildGoToTargets(doc)
            .Where(target => target.Kind == FindReplaceGoToTargetKind.Bookmark).ToArray();
        targets.Should().HaveCount(2);
        var location = Bookmarks.List(doc)[0];
        location.NestedAddress.Should().NotBeNull();
        location.Offset.Should().Be(6);
        targets[0].Bookmark.Should().Be(location);
        FindReplaceDialogPlanner.PlanGoTo(targets[0], doc.Blocks.Count)!.Bookmark.Should().Be(location);
        FindReplaceDialogPlanner.IsCurrentGoToTarget(targets[0], doc).Should().BeTrue();

        Bookmarks.RemoveBookmarkAt(doc, location);
        FindReplaceDialogPlanner.IsCurrentGoToTarget(targets[0], doc).Should().BeFalse();
        FindReplaceDialogPlanner.IsCurrentGoToTarget(targets[1], doc).Should().BeTrue();
    }

    [Theory]
    [InlineData(FindReplaceGoToTargetKind.DocumentStart, 99, 0, "Document start")]
    [InlineData(FindReplaceGoToTargetKind.DocumentEnd, 0, 3, "Document end")]
    [InlineData(FindReplaceGoToTargetKind.Heading, 2, 2, "Heading")]
    [InlineData(FindReplaceGoToTargetKind.Bookmark, 99, 3, "Bookmark: Last")]
    public void PlanGoTo_ResolvesPortableBlockAndStatus(
        FindReplaceGoToTargetKind kind,
        int requestedBlock,
        int expectedBlock,
        string label)
    {
        var plan = FindReplaceDialogPlanner.PlanGoTo(
            new FindReplaceGoToTarget(kind, requestedBlock, $"  {label}  "),
            blockCount: 4);

        plan.Should().NotBeNull();
        plan!.BlockIndex.Should().Be(expectedBlock);
        plan.Label.Should().Be(label);
        plan.StatusText.Should().Be($"Jumped to {label}.");
    }

    private static TextDocument BuildSampleDoc(string text)
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new Paragraph { Runs = { new Run(text) } });
        return doc;
    }

    private static TextDocument BuildTwoParagraphDocument()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new Paragraph("the quick brown fox"));
        doc.Blocks.Add(new Paragraph("jumps over the lazy dog"));
        return doc;
    }

    /// <summary>
    /// Every combination of FreeW's three option flags, asserting which of them affect
    /// option enablement. Only wildcards do -- and only for whole-word. This rule stays
    /// FreeW-local (FreeP has no wildcards, FreeX has no whole-WORD option at all).
    /// </summary>
    [Theory]
    [InlineData(false, false, false, true)]
    [InlineData(true, false, false, true)]
    [InlineData(false, true, false, true)]
    [InlineData(true, true, false, true)]
    [InlineData(false, false, true, false)]
    [InlineData(true, false, true, false)]
    [InlineData(false, true, true, false)]
    [InlineData(true, true, true, false)]
    public void IsOptionEnabled_DisablesWholeWordExactlyWhenWildcardsAreOn(
        bool matchCase,
        bool wholeWord,
        bool useWildcards,
        bool expectedWholeWordEnabled)
    {
        var options = new FindReplaceSearchOptions(matchCase, wholeWord, useWildcards);

        FindReplaceDialogPlanner
            .IsOptionEnabled(FindReplaceOptionKind.WholeWord, options)
            .Should()
            .Be(expectedWholeWordEnabled);
        FindReplaceDialogPlanner
            .IsOptionEnabled(FindReplaceOptionKind.MatchCase, options)
            .Should()
            .BeTrue();
        FindReplaceDialogPlanner
            .IsOptionEnabled(FindReplaceOptionKind.UseWildcards, options)
            .Should()
            .BeTrue();
        FindReplaceDialogPlanner.NormalizeOptions(options).WholeWord
            .Should()
            .Be(wholeWord && expectedWholeWordEnabled);
    }

    [Theory]
    [InlineData(false, FindReplaceOpenMode.Find)]
    [InlineData(true, FindReplaceOpenMode.Replace)]
    public void OpenMode_IsTheSharedCrossAppFindReplaceMode(
        bool showReplace,
        FindReplaceOpenMode expected)
    {
        // FreeW consumes the same FindReplaceOpenMode as FreeX and FreeP; it renders the
        // mode as an initial-focus target rather than by hiding the replacement field.
        FindReplaceDialogPolicy.OpenModeFor(showReplace).Should().Be(expected);
        typeof(FindReplaceOpenMode).Assembly.GetName().Name
            .Should()
            .Be("Free.Shared.AppServices");
    }

    private static FindReplacePolicyTextSpec LocalizedPolicyText() => new(
        "search required",
        "no matches",
        "no replacements",
        "missing {0}",
        "match {0}/{1}",
        "changed {0} item{1}",
        "made {0} replacements");

    // ---- shared-find-replace-crossapp / freew-avalonia-find-replace-skips-tables --------------------
    // FreeW's Avalonia Find/Replace (via this planner, the only search engine DocumentView.FindNext/
    // ReplaceAll call) used to only ever inspect document.Blocks for a Paragraph, silently skipping any
    // Table block entirely -- table cell text was neither found nor counted. See
    // freew/FreeW.App.Presentation/Dialogs/FindReplaceDialogPlanner.cs.

    private static TextDocument BuildDocumentWithTable(string beforeText, string cellText, string afterText)
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new Paragraph(beforeText));

        var table = new Table();
        var row = new TableRow();
        row.Cells.Add(new TableCell(cellText));
        table.Rows.Add(row);
        doc.Blocks.Add(table);

        doc.Blocks.Add(new Paragraph(afterText));
        return doc;
    }

    [Fact]
    public void CountMatches_DescendsIntoTableCells()
    {
        var doc = BuildDocumentWithTable("intro", "Budget2026 total", "outro");

        FindReplaceDialogPlanner.CountMatches(doc, "Budget2026", new FindReplaceSearchOptions())
            .Should().Be(1);
    }

    [Fact]
    public void DocumentContains_TrueForATermThatOnlyOccursInsideATableCell()
    {
        var doc = BuildDocumentWithTable("intro", "Budget2026 total", "outro");
        var request = new FindReplaceSearchRequest("Budget2026", new FindReplaceSearchOptions());

        FindReplaceDialogPlanner.DocumentContains(doc, request).Should().BeTrue();
    }

    [Fact]
    public void FindNextMatch_LocatesATermThatOnlyOccursInsideATableCell()
    {
        var doc = BuildDocumentWithTable("intro", "Budget2026 total", "outro");

        var match = FindReplaceDialogPlanner.FindNextMatch(
            doc,
            "Budget2026",
            new FindReplaceSearchOptions(),
            fromBlock: 0,
            fromOffset: 0);

        match.Should().NotBeNull();
        match!.Value.Block.Should().Be(1); // the Table is document.Blocks[1]
        match.Value.IsInTableCell.Should().BeTrue();
        match.Value.TableRow.Should().Be(0);
        match.Value.TableCol.Should().Be(0);
        match.Value.TableParagraphIndex.Should().Be(0);
        match.Value.Start.Should().Be(0);
        match.Value.Length.Should().Be("Budget2026".Length);
    }

    [Fact]
    public void FindNextMatch_ResumesFromAGivenTableCellPositionInsteadOfRestartingTheTable()
    {
        // Two matches in the same cell's paragraph text; resuming right after the first must find the
        // second instead of returning the first match again (which is what a naive "always restart the
        // table from its first cell" implementation would do on every subsequent Find Next click).
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var table = new Table();
        var row = new TableRow();
        row.Cells.Add(new TableCell("cat cat"));
        table.Rows.Add(row);
        doc.Blocks.Add(table);

        var second = FindReplaceDialogPlanner.FindNextMatch(
            doc,
            "cat",
            new FindReplaceSearchOptions(),
            fromBlock: 0,
            fromOffset: 0,
            fromTableCell: (Row: 0, Col: 0, ParagraphIndex: 0, Offset: 1)); // resume just past the first "cat"

        second.Should().NotBeNull();
        second!.Value.Start.Should().Be(4);
    }

    [Fact]
    public void FindNextMatch_StillFindsBodyParagraphMatchesBeforeAndAfterATable()
    {
        // Sibling/non-regression coverage: adding table support must not disturb ordinary body-paragraph
        // matching, including matches that sit before/after a table block in the same document.
        var doc = BuildDocumentWithTable("find intro here", "unrelated cell text", "find outro here");

        var first = FindReplaceDialogPlanner.FindNextMatch(
            doc, "find", new FindReplaceSearchOptions(), fromBlock: 0, fromOffset: 0);
        first.Should().Be(new FindReplaceMatch(0, 0, 4));

        var second = FindReplaceDialogPlanner.FindNextMatch(
            doc, "find", new FindReplaceSearchOptions(), fromBlock: 0, fromOffset: 4);
        second.Should().Be(new FindReplaceMatch(2, 0, 4));
    }

    [Fact]
    public void CountMatches_StillCountsOnlyParagraphsWhenDocumentHasNoTable()
    {
        // Sibling/non-regression coverage for CountMatches: the pre-existing paragraph-only path must
        // keep returning exactly what it always did once the Table branch is added alongside it.
        FindReplaceDialogPlanner.CountMatches(BuildTwoParagraphDocument(), "the", new FindReplaceSearchOptions())
            .Should().Be(2);
    }

    // ---- shared-find-replace F2 / freew-find-replace-skips-headers-footers -------------------------
    // document.Blocks is only the body story: TextDocument.Header/Footer/EvenHeader/EvenFooter/
    // FirstHeader/FirstFooter are a completely separate per-section HeaderFooter store that a plain
    // document.Blocks walk never visits. CountMatches/DocumentContains now also walk
    // TextDocumentStoryTraversal's HeadersFooters subset (the same helper spell-check, word count, and
    // document compare already use) so a term that lives only in a header/footer is no longer invisible
    // to them. See freew/FreeW.App.Presentation/Dialogs/FindReplaceDialogPlanner.cs.

    [Fact]
    public void CountMatches_IncludesHeaderAndFooterOccurrencesAlongsideTheBody()
    {
        var doc = BuildSampleDoc("MAGICWORD in the body");
        doc.Header = new HeaderFooter("MAGICWORD in the header");
        doc.Footer = new HeaderFooter("MAGICWORD in the footer");

        FindReplaceDialogPlanner.CountMatches(doc, "MAGICWORD", new FindReplaceSearchOptions())
            .Should().Be(3);
    }

    [Fact]
    public void DocumentContains_TrueForATermThatOnlyOccursInTheHeader()
    {
        var doc = BuildSampleDoc("nothing relevant here");
        doc.Header = new HeaderFooter("MAGICWORD");
        var request = new FindReplaceSearchRequest("MAGICWORD", new FindReplaceSearchOptions());

        FindReplaceDialogPlanner.DocumentContains(doc, request).Should().BeTrue();
    }

    [Fact]
    public void DocumentContains_TrueForATermThatOnlyOccursInTheFooter()
    {
        var doc = BuildSampleDoc("nothing relevant here");
        doc.Footer = new HeaderFooter("MAGICWORD");
        var request = new FindReplaceSearchRequest("MAGICWORD", new FindReplaceSearchOptions());

        FindReplaceDialogPlanner.DocumentContains(doc, request).Should().BeTrue();
    }

    [Fact]
    public void CountMatches_StillCountsOnlyTheBodyWhenDocumentHasNoHeaderOrFooter()
    {
        // Sibling/non-regression coverage: adding header/footer support must not disturb ordinary
        // body-paragraph and table counting for documents that have no header/footer at all.
        FindReplaceDialogPlanner.CountMatches(BuildTwoParagraphDocument(), "the", new FindReplaceSearchOptions())
            .Should().Be(2);

        var tableDoc = BuildDocumentWithTable("intro", "Budget2026 total", "outro");
        FindReplaceDialogPlanner.CountMatches(tableDoc, "Budget2026", new FindReplaceSearchOptions())
            .Should().Be(1);
    }

    // ---- freew-find-replace F1 ------------------------------------------------------------------
    // FindNextMatch -- the only one of FindNextMatch/CountMatches/DocumentContains that any shipping
    // code actually calls (FreeW.App.Avalonia.Editing.DocumentView.FindNext, and transitively
    // ReplaceNext/ReplaceAll) -- used to only ever walk document.Blocks, so Find Next/Replace/Replace
    // All reported "not found" / 0 replacements for a term that existed only in a header or footer,
    // even though CountMatches/DocumentContains (fixed above, freew-find-replace F2) already proved
    // the term was there. FindNextMatch now falls back to the document's default header/footer
    // (TextDocument.Header/Footer) once the whole body has been searched with no hit -- the one slot
    // DocumentView.PlaceCaretInHeaderFooter can actually place a caret in, so a hit there can be
    // selected and replaced, not just detected. See FindReplaceDialogPlanner.cs's
    // FindInDefaultHeaderFooter remarks for what remains out of reach (other header/footer slots,
    // footnotes, endnotes, text boxes) and DocumentView.SelectFindReplaceMatch for the production
    // caret-placement side of this fix.

    [Fact]
    public void FindNextMatch_LocatesATermThatOnlyOccursInTheHeader()
    {
        var doc = BuildSampleDoc("nothing relevant here");
        doc.Header = new HeaderFooter("MAGICWORD in the header");

        var match = FindReplaceDialogPlanner.FindNextMatch(
            doc, "MAGICWORD", new FindReplaceSearchOptions(), fromBlock: 0, fromOffset: 0);

        match.Should().NotBeNull("the term is plainly visible in the header on every page");
        match!.Value.IsInHeaderFooter.Should().BeTrue();
        match.Value.HeaderFooterIsFooter.Should().BeFalse();
        match.Value.HeaderFooterParagraphIndex.Should().Be(0);
        match.Value.Start.Should().Be(0);
        match.Value.Length.Should().Be("MAGICWORD".Length);
    }

    [Fact]
    public void FindNextMatch_LocatesATermThatOnlyOccursInTheFooter()
    {
        var doc = BuildSampleDoc("nothing relevant here");
        doc.Footer = new HeaderFooter("MAGICWORD in the footer");

        var match = FindReplaceDialogPlanner.FindNextMatch(
            doc, "MAGICWORD", new FindReplaceSearchOptions(), fromBlock: 0, fromOffset: 0);

        match.Should().NotBeNull("the term is plainly visible in the footer on every page");
        match!.Value.IsInHeaderFooter.Should().BeTrue();
        match.Value.HeaderFooterIsFooter.Should().BeTrue();
        match.Value.HeaderFooterParagraphIndex.Should().Be(0);
    }

    [Fact]
    public void FindNextMatch_StillPrefersABodyOrTableMatchOverAHeaderFooterMatch()
    {
        // Sibling/non-regression coverage: the header/footer fallback must only kick in once the body
        // (and any table) has been searched with no hit -- an ordinary body match must keep winning,
        // exactly as before this fix, even when the same term also appears in the header.
        var doc = BuildSampleDoc("find the body match here");
        doc.Header = new HeaderFooter("find in the header too");

        var match = FindReplaceDialogPlanner.FindNextMatch(
            doc, "find", new FindReplaceSearchOptions(), fromBlock: 0, fromOffset: 0);

        match.Should().Be(new FindReplaceMatch(0, 0, 4));
        match!.Value.IsInHeaderFooter.Should().BeFalse();
    }

    [Fact]
    public void FindNextMatch_WithTheCaretInTheHeader_StepsThroughTheSlotThenTheFooterThenTheBodyThenWraps()
    {
        var doc = BuildSampleDoc("body cat");
        doc.Header = new HeaderFooter("cat and cat");
        doc.Footer = new HeaderFooter("cat");
        var options = new FindReplaceSearchOptions();

        FindReplaceMatch? Next((bool IsFooter, int Paragraph, int Offset) from) =>
            FindReplaceDialogPlanner.FindNextMatch(
                doc, "cat", options, 0, 0, resumeHeaderFooterFrom: (from.IsFooter, from.Paragraph, from.Offset));

        // From the end of the header's first match: its second match.
        var second = Next((false, 0, 3));
        (second!.Value.HeaderFooterIsFooter, second.Value.HeaderFooterParagraphIndex, second.Value.Start)
            .Should().Be((false, 0, 8));

        // Past the header's last match: the footer, then the body from its top, then the header again.
        var footer = Next((false, 0, 11));
        (footer!.Value.HeaderFooterIsFooter, footer.Value.Start).Should().Be((true, 0));
        var body = Next((true, 0, 3));
        body.Should().Be(new FindReplaceMatch(0, 5, 3));
        body!.Value.IsInHeaderFooter.Should().BeFalse();
    }

    [Fact]
    public void FindNextMatch_WithTheCaretInTheBody_WalksTheHeaderBeforeWrappingToTheBodyStart()
    {
        var doc = BuildSampleDoc("cat then cat");
        doc.Header = new HeaderFooter("cat");

        // After the last body match: the header comes before the body's first match.
        var afterLast = FindReplaceDialogPlanner.FindNextMatch(
            doc, "cat", new FindReplaceSearchOptions(), fromBlock: 0, fromOffset: 12);
        afterLast!.Value.IsInHeaderFooter.Should().BeTrue();

        // From the header's only match the walk wraps to the body's first.
        var wrapped = FindReplaceDialogPlanner.FindNextMatch(
            doc, "cat", new FindReplaceSearchOptions(), 0, 12, resumeHeaderFooterFrom: (false, 0, 3));
        wrapped.Should().Be(new FindReplaceMatch(0, 0, 3));
    }

    [Fact]
    public void FindNextMatch_StillReturnsNullWhenTermIsNowhereInTheBodyOrHeaderOrFooter()
    {
        // Sibling/non-regression coverage: a document with header/footer content that just doesn't
        // contain the term must still report "not found", not a phantom header/footer hit.
        var doc = BuildSampleDoc("nothing relevant here");
        doc.Header = new HeaderFooter("also nothing relevant");
        doc.Footer = new HeaderFooter("still nothing relevant");

        FindReplaceDialogPlanner.FindNextMatch(
                doc, "MAGICWORD", new FindReplaceSearchOptions(), fromBlock: 0, fromOffset: 0)
            .Should().BeNull();
    }

    [Fact]
    public void FindNextMatch_StillReturnsNullForATermThatOnlyOccursInAFootnote()
    {
        // Documents the remaining, deliberately out-of-scope gap: footnotes/endnotes have no
        // production caret model to select into yet (see FindInDefaultHeaderFooter remarks), so
        // FindNextMatch correctly still reports "not found" for a footnote-only term rather than
        // returning a hit DocumentView.SelectFindReplaceMatch cannot act on.
        var doc = BuildSampleDoc("nothing relevant here");
        doc.Footnotes[1] = new Footnote(1, "MAGICFOOT text");

        FindReplaceDialogPlanner.FindNextMatch(
                doc, "MAGICFOOT", new FindReplaceSearchOptions(), fromBlock: 0, fromOffset: 0)
            .Should().BeNull();
    }
}
