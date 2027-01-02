using System.Globalization;
using Free.Shared.Opc;

namespace FreeW.Core.Model;

/// <summary>
/// Pure, WPF-free recomputation of a <em>complex</em> Word field's result (the <c>w:fldChar</c>/
/// <c>w:instrText</c> construct carried by <see cref="Run.ComplexField"/>). This is the model-side engine
/// behind F9 / "Update Field": given a field instruction and the current document state it returns the
/// field's fresh result text. It complements <see cref="Run.ComplexField"/> (which only round-trips the
/// raw instruction and a cached result) by actually re-evaluating the instruction.
/// <para>
/// The engine resolves literal formula plus reference/numbering field families FreeW already models but previously could
/// not refresh:
/// </para>
/// <list type="bullet">
/// <item><c>REF bookmark</c> — the text of the bookmarked paragraph (Word's cross-reference "Text").</item>
/// <item><c>PAGEREF bookmark</c> — the page the bookmarked paragraph sits on, via a caller-supplied page
/// map (the model has no pagination of its own); falls back to "1" when no page is known.</item>
/// <item><c>SEQ name</c> — the running counter for that sequence name (the basis of captions like
/// "Figure 1"/"Table 2"), counting how many earlier SEQ fields of the same name precede this one, with
/// support for the <c>\c</c> (repeat current), <c>\r N</c> (reset to N), <c>\s N</c> (restart after
/// a heading), <c>\n</c> (next number), <c>\h</c> (hide) and numeric result-picture switches.</item>
/// <item><c>STYLEREF 1</c> / <c>STYLEREF "Heading 1"</c> — the nearest preceding body paragraph using the
/// requested heading style, or the next matching paragraph when none precedes the field; with the
/// <c>\n</c> switch, that paragraph's outline number (e.g. "1.2") instead of its text.</item>
/// </list>
/// <para>
/// Lives in the model project so it is fully unit-testable without any UI. Recomputing a nested field also
/// refreshes that inner field's cached result/metadata on the owning run so a subsequent save retains the
/// nested WordprocessingML sequence rather than flattening it.
/// </para>
/// </summary>
public static class ComplexFieldEngine
{
    private const string AttachedTemplateRelationshipType =
        "http://schemas.openxmlformats.org/officeDocument/2006/relationships/attachedTemplate";
    private const string SettingsRelationshipsPartName = "/word/_rels/settings.xml.rels";

    /// <summary>
    /// True when <paramref name="field"/> is a field family this engine can recompute
    /// (<c>=</c>, <c>REF</c>, <c>PAGEREF</c>, <c>NOTEREF</c>, <c>SEQ</c>, <c>CITATION</c>, <c>STYLEREF</c>,
    /// <c>IF</c>, <c>DOCPROPERTY</c>, <c>DOCVARIABLE</c>, <c>CREATEDATE</c>, <c>SAVEDATE</c>,
    /// <c>LASTSAVEDBY</c>, <c>TEMPLATE</c>, <c>NUMWORDS</c>, <c>NUMCHARS</c>, <c>REVNUM</c>,
    /// <c>EDITTIME</c>, or <c>PRINTDATE</c>).
    /// Other keywords
    /// (PAGE/DATE/AUTHOR/…) are resolved elsewhere or left to their cached value, so the caller can
    /// cheaply skip them.
    /// </summary>
    public static bool CanRecompute(ComplexField field)
    {
        ArgumentNullException.ThrowIfNull(field);
        return !field.IsLocked && (CanRecomputeKeyword(field.Keyword)
            || field.NestedFields?.Any(nested => CanRecompute(nested.Field)) == true);
    }

    private static bool CanRecomputeKeyword(string keyword) =>
        keyword is "=" or "REF" or "PAGEREF" or "NOTEREF" or "SEQ" or "CITATION" or "BIBLIOGRAPHY" or "STYLEREF" or "IF"
            or "DOCPROPERTY" or "DOCVARIABLE" or "CREATEDATE" or "SAVEDATE" or "LASTSAVEDBY"
            or "TEMPLATE" or "NUMWORDS" or "NUMCHARS" or "REVNUM" or "EDITTIME" or "PRINTDATE";

    /// <summary>
    /// Recomputes the result text of the complex field carried by the run at
    /// (<paramref name="blockIndex"/>, <paramref name="runIndex"/>) in <paramref name="document"/>, against
    /// the document's current bookmarks (REF/PAGEREF) and sequence counters (SEQ). Returns the run's
    /// existing <see cref="Run.Text"/> unchanged for fields this engine does not handle, for unresolvable
    /// references/style lookups, or for an empty instruction — so an F9 pass never blanks a field it cannot
    /// evaluate.
    /// </summary>
    /// <param name="document">The document whose current state the field resolves against.</param>
    /// <param name="blockIndex">Index of the field run's paragraph in <see cref="TextDocument.Blocks"/>.</param>
    /// <param name="runIndex">Index of the field run within its paragraph's <see cref="Paragraph.Runs"/>.</param>
    /// <param name="pageOf">
    /// Optional page-number resolver mapping a target body block index to its 1-based page (for PAGEREF).
    /// Null — or a null return — falls back to "1", since the pure model has no pagination.
    /// </param>
    /// <param name="pageTextOf">
    /// Optional formatted page-text resolver. A non-empty result is authoritative over
    /// <paramref name="pageOf"/> for section restarts and non-decimal page formats.
    /// </param>
    public static string Recompute(
        TextDocument document,
        int blockIndex,
        int runIndex,
        Func<int, int?>? pageOf = null,
        Func<int, string?>? pageTextOf = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (blockIndex < 0 || blockIndex >= document.Blocks.Count)
            return string.Empty;
        if (document.Blocks[blockIndex] is not Paragraph paragraph)
            return string.Empty;
        if (runIndex < 0 || runIndex >= paragraph.Runs.Count)
            return string.Empty;

        var run = paragraph.Runs[runIndex];
        return Recompute(document, blockIndex, run, paragraph, runIndex, pageOf, pageTextOf);
    }

    /// <summary>
    /// Recomputes the complex field carried by <paramref name="run"/>. The owning top-level
    /// <paramref name="blockIndex"/> can identify either a body paragraph or a table containing the run;
    /// this lets Update Fields cover Word's complete main-document story without inventing synthetic
    /// run indexes for table-cell paragraphs.
    /// </summary>
    public static string Recompute(
        TextDocument document,
        int blockIndex,
        Run run,
        Func<int, int?>? pageOf = null,
        Func<int, string?>? pageTextOf = null) =>
        Recompute(
            document,
            blockIndex,
            run,
            nestedOwner: null,
            sourcePosition: null,
            pageOf: pageOf,
            pageTextOf: pageTextOf);

    /// <summary>
    /// Recomputes an attached complex-field run when its owning paragraph and run index are already known.
    /// Invalid or stale position hints fall back to the ordinary document walk.
    /// </summary>
    public static string Recompute(
        TextDocument document,
        int blockIndex,
        Run run,
        Paragraph sourceParagraph,
        int sourceRunIndex,
        Func<int, int?>? pageOf = null,
        Func<int, string?>? pageTextOf = null)
    {
        ArgumentNullException.ThrowIfNull(sourceParagraph);
        FieldSourcePosition? sourcePosition = sourceRunIndex >= 0
            && sourceRunIndex < sourceParagraph.Runs.Count
            && ReferenceEquals(sourceParagraph.Runs[sourceRunIndex], run)
                ? new FieldSourcePosition(sourceParagraph, sourceRunIndex)
                : null;
        return Recompute(
            document,
            blockIndex,
            run,
            nestedOwner: null,
            sourcePosition: sourcePosition,
            pageOf: pageOf,
            pageTextOf: pageTextOf);
    }

    // Nested-field variant: nestedOwner is the real, document-attached Run that owns the field this run
    // is a synthetic stand-in for (RefreshNestedFields builds an unattached Run to recompute a field
    // nested inside another field's instruction/result). It is null for a genuine top-level field, and is
    // threaded down to ResolveSeq so a nested SEQ reference can find "where it sits" in the document by
    // the owning run's real position instead of by reference-matching a run that is never actually in any
    // paragraph's Runs list.
    private static string Recompute(
        TextDocument document,
        int blockIndex,
        Run run,
        Run? nestedOwner,
        FieldSourcePosition? sourcePosition,
        Func<int, int?>? pageOf,
        Func<int, string?>? pageTextOf)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(run);
        if (run.ComplexField is not { } field)
            return run.Text;

        // A locked field retains its cached display and nested metadata, regardless of keyword.
        if (field.IsLocked)
            return run.Text;

        var refreshed = RefreshNestedFields(document, blockIndex, run, nestedOwner ?? run, field, run.Text, pageOf, pageTextOf);
        field = refreshed.Field;
        run.ComplexField = field;
        run.Text = refreshed.Result;

        var result = field.Keyword switch
        {
            "=" => ResolveFormula(document, nestedOwner ?? run, field, run.Text),
            "REF" => ResolveRef(document, field, blockIndex, run, run.Text, sourcePosition),
            "PAGEREF" => ResolvePageRef(document, field, run.Text, pageOf, pageTextOf,
                blockIndex, nestedOwner ?? run, sourcePosition),
            "NOTEREF" => ResolveNoteRef(document, field, blockIndex, run, run.Text, sourcePosition),
            "SEQ" => ResolveSeq(document, field, run, nestedOwner),
            "CITATION" => Citations.ResolveCitationField(document, field, run.Text),
            "BIBLIOGRAPHY" => Citations.ResolveBibliographyField(document, field, run.Text),
            "STYLEREF" => ResolveStyleRef(document, field, blockIndex, nestedOwner ?? run, run.Text),
            "IF" => ResolveIf(document, FieldForIfEvaluation(field), run.Text),
            "DOCPROPERTY" => ResolveDocProperty(document, field, run.Text),
            "DOCVARIABLE" => ResolveDocVariable(document, field, run.Text),
            "CREATEDATE" => ResolveDocumentDate(document, blockIndex, document.Properties.Created, field, run, sourcePosition),
            "SAVEDATE" => ResolveDocumentDate(document, blockIndex, document.Properties.Modified, field, run, sourcePosition),
            "LASTSAVEDBY" => document.Properties.LastModifiedBy is { } lastSavedBy
                ? ApplyTextGeneralFormats(lastSavedBy, field.Instruction)
                : run.Text,
            "TEMPLATE" => ResolveTemplate(document, field, run.Text),
            "NUMWORDS" => FormatIntegerFieldValue(WordCount.Of(document).Words, field.Instruction),
            "NUMCHARS" => FormatIntegerFieldValue(WordCount.Of(document).CharactersWithoutSpaces, field.Instruction),
            "REVNUM" => ResolveRevisionNumber(document, field, run.Text),
            "EDITTIME" => ResolveEditTime(document, field, run.Text),
            "PRINTDATE" => ResolveDocumentDate(
                document,
                blockIndex,
                OpcPackageProperties.ParseW3CDtf(ResolveCoreProperty(document, "lastPrinted")),
                field,
                run,
                sourcePosition),
            _ => run.Text
        };

        // Recomputing an outer field materializes a new outer result. Nested fields that belonged to the
        // old cached result no longer own any substring there; instruction-side nested fields remain live.
        if (CanRecomputeKeyword(field.Keyword)
            && field.NestedFields?.Any(nested => nested.Placement == NestedComplexFieldPlacement.Result) == true)
        {
            run.ComplexField = field with
            {
                NestedFields = field.NestedFields
                    .Where(nested => nested.Placement == NestedComplexFieldPlacement.Instruction)
                    .ToArray()
            };
        }

        return result;
    }

    private readonly record struct FieldSourcePosition(Paragraph Paragraph, int RunIndex);

    private static string ResolveFormula(TextDocument document, Run owner, ComplexField field, string cached)
    {
        if (!TryParseFormula(field, out var formula))
            return cached;

        if (TableFieldFormulaContext.TryFind(document, owner, out var table, out var row, out var column))
            return TableFormulaEvaluator.TryEvaluateDocument(document, table, row, column, formula, out var result) ? result : cached;

        if (TableFormulaEvaluator.TryEvaluateDocument(document, null, 0, 0, formula, out var documentResult))
            return documentResult;

        // A formula outside a table can still contain ordinary arithmetic. Do not interpret
        // unresolved table references against a different story's table.
        var literal = TableFormulaEvaluator.EvaluateLiteralExpression(formula.BareExpression, formula.NumberFormat);
        return literal == "!Syntax Error" && formula.BareExpression.Any(char.IsLetter) ? cached : literal;
    }

    internal static bool TryParseFormula(ComplexField field, out TableFormulaField formula)
    {
        formula = null!;
        var instruction = field.Instruction.AsSpan().Trim();
        if (instruction.Length == 0 || instruction[0] != '=')
            return false;

        var body = instruction[1..].Trim();
        var switchStart = FormulaSwitchStart(body);
        var expression = (switchStart < 0 ? body : body[..switchStart]).Trim().ToString();
        var numberFormat = SwitchValues(field.Instruction, '#').LastOrDefault();
        formula = new TableFormulaField(expression, numberFormat);
        return true;
    }

    private static int FormulaSwitchStart(ReadOnlySpan<char> text)
    {
        var inQuotes = false;
        for (var index = 0; index < text.Length; index++)
        {
            if (text[index] == '"' && (index == 0 || text[index - 1] != '\\'))
            {
                inQuotes = !inQuotes;
                continue;
            }

            if (!inQuotes
                && text[index] == '\\'
                && index + 1 < text.Length
                && text[index + 1] is '#' or '*')
                return index;
        }

        return -1;
    }

    private static ComplexField FieldForIfEvaluation(ComplexField field)
    {
        if (field.NestedFields is not { Count: > 0 } nestedFields)
            return field;

        var instruction = field.Instruction;
        foreach (var nested in nestedFields
                     .Where(item => item.Placement == NestedComplexFieldPlacement.Instruction)
                     .OrderByDescending(item => item.Offset))
        {
            if (nested.Offset < 0
                || nested.Length < 0
                || nested.Offset + nested.Length > instruction.Length)
                continue;
            var operand = $"\"{nested.CachedResult.Replace("\"", "\\\"")}\"";
            instruction = string.Concat(
                instruction.AsSpan(0, nested.Offset),
                operand,
                instruction.AsSpan(nested.Offset + nested.Length));
        }

        return field with { Instruction = instruction };
    }

    private static (ComplexField Field, string Result) RefreshNestedFields(
        TextDocument document,
        int blockIndex,
        Run owner,
        Run positionOwner,
        ComplexField field,
        string cachedResult,
        Func<int, int?>? pageOf,
        Func<int, string?>? pageTextOf)
    {
        if (field.NestedFields is not { Count: > 0 } nestedFields)
            return (field, cachedResult);

        var instruction = field.Instruction;
        var result = cachedResult;
        var instructionDelta = 0;
        var resultDelta = 0;
        var updated = new List<NestedComplexField>(nestedFields.Count);

        foreach (var nested in nestedFields
                     .OrderBy(item => item.Placement)
                     .ThenBy(item => item.Offset))
        {
            var nestedRun = new Run(nested.CachedResult, owner.Formatting)
            {
                ComplexField = nested.Field
            };
            var nestedResult = nested.Field.IsLocked
                ? nested.CachedResult
                : Recompute(
                    document,
                    blockIndex,
                    nestedRun,
                    positionOwner,
                    sourcePosition: null,
                    pageOf: pageOf,
                    pageTextOf: pageTextOf);
            nestedRun.Text = nestedResult;

            var delta = nested.Placement == NestedComplexFieldPlacement.Instruction
                ? instructionDelta
                : resultDelta;
            var adjustedOffset = nested.Offset + delta;
            var buffer = nested.Placement == NestedComplexFieldPlacement.Instruction
                ? instruction
                : result;
            if (adjustedOffset < 0 || nested.Length < 0 || adjustedOffset + nested.Length > buffer.Length)
            {
                updated.Add(nested with
                {
                    Field = nestedRun.ComplexField ?? nested.Field,
                    CachedResult = nestedResult
                });
                continue;
            }

            buffer = string.Concat(
                buffer.AsSpan(0, adjustedOffset),
                nestedResult,
                buffer.AsSpan(adjustedOffset + nested.Length));
            var lengthDelta = nestedResult.Length - nested.Length;
            if (nested.Placement == NestedComplexFieldPlacement.Instruction)
            {
                instruction = buffer;
                instructionDelta += lengthDelta;
            }
            else
            {
                result = buffer;
                resultDelta += lengthDelta;
            }

            updated.Add(nested with
            {
                Field = nestedRun.ComplexField ?? nested.Field,
                CachedResult = nestedResult,
                Offset = adjustedOffset,
                Length = nestedResult.Length
            });
        }

        return (field with { Instruction = instruction, NestedFields = updated }, result);
    }

    private static string ResolveEditTime(TextDocument document, ComplexField field, string cached)
    {
        var value = ResolveRawExtendedProperty(document, "TotalTime");
        return int.TryParse(value?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var minutes)
            && minutes >= 0
                ? FormatIntegerFieldValue(minutes, field.Instruction)
                : cached;
    }

    private static string ResolveRevisionNumber(TextDocument document, ComplexField field, string cached)
    {
        var value = ResolveCoreProperty(document, "revision");
        return int.TryParse(value?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var revision)
            ? FormatIntegerFieldValue(revision, field.Instruction)
            : cached;
    }

    private static string? ResolveCoreProperty(TextDocument document, string localName) =>
        document.Preserved.OriginalCoreProperties?.Elements()
            .FirstOrDefault(element => element.Name.LocalName.Equals(localName, StringComparison.Ordinal))
            ?.Value;

    private static string ResolveTemplate(TextDocument document, ComplexField field, string cached)
    {
        if (HasSwitch(field.Instruction, 'p'))
        {
            var path = ResolveAttachedTemplatePath(document);
            return path is null ? cached : ApplyTextGeneralFormats(path, field.Instruction);
        }

        var value = ResolveExtendedDocProperty(document, "Template");
        return value is null ? cached : ApplyTextGeneralFormats(value, field.Instruction);
    }

    private static string? ResolveAttachedTemplatePath(TextDocument document)
    {
        var word = System.Xml.Linq.XNamespace.Get(
            "http://schemas.openxmlformats.org/wordprocessingml/2006/main");
        var relationships = System.Xml.Linq.XNamespace.Get(
            "http://schemas.openxmlformats.org/officeDocument/2006/relationships");
        var relationshipId = document.Preserved.OriginalSettings?
            .Element(word + "attachedTemplate")?
            .Attribute(relationships + "id")?
            .Value;
        if (string.IsNullOrWhiteSpace(relationshipId))
            return null;

        var relationshipPart = document.Preserved.Parts.FirstOrDefault(candidate =>
            candidate.PartName.Equals(SettingsRelationshipsPartName, StringComparison.OrdinalIgnoreCase));
        var relationshipXml = relationshipPart is null ? null : OpcXml.TryLoadXml(relationshipPart.Bytes);
        if (relationshipXml is null)
            return null;

        var relationship = OpcRelationships.Load(relationshipXml).FirstOrDefault(candidate =>
            candidate.Id.Equals(relationshipId, StringComparison.Ordinal)
            && candidate.Type.Equals(AttachedTemplateRelationshipType, StringComparison.Ordinal));
        if (!relationship.IsExternal || string.IsNullOrWhiteSpace(relationship.Target))
            return null;

        return FormatAttachedTemplateTarget(relationship.Target);
    }

    private static string? FormatAttachedTemplateTarget(string target)
    {
        target = target.Trim();
        try
        {
            if (target.Length >= 3 && char.IsLetter(target[0]) && target[1] == ':' && target[2] is '/' or '\\')
                return Uri.UnescapeDataString(target).Replace('/', '\\');

            if (!Uri.TryCreate(target, UriKind.Absolute, out var uri))
                return Path.IsPathFullyQualified(target) ? Uri.UnescapeDataString(target) : null;

            if (!uri.IsFile)
                return Uri.UnescapeDataString(target);

            var path = Uri.UnescapeDataString(uri.AbsolutePath);
            if (!string.IsNullOrEmpty(uri.Host))
                return $@"\\{uri.Host}\{path.TrimStart('/').Replace('/', '\\')}";

            // A Windows file URI has an extra leading slash before its drive letter. Preserve Word's
            // platform-independent display contract instead of relying on Uri.LocalPath from the host OS.
            if (path.Length >= 3 && path[0] == '/' && char.IsLetter(path[1]) && path[2] == ':')
                return path[1..].Replace('/', '\\');

            if (path.Length >= 3 && char.IsLetter(path[0]) && path[1] == ':' && path[2] is '/' or '\\')
                return path.Replace('/', '\\');

            return path.Replace('/', Path.DirectorySeparatorChar);
        }
        catch (UriFormatException)
        {
            return null;
        }
    }

    private static string ResolveDocumentDate(
        TextDocument document,
        int blockIndex,
        DateTimeOffset? value,
        ComplexField field,
        Run run,
        FieldSourcePosition? sourcePosition)
    {
        if (value is null)
            return run.Text;

        var culture = ResolveFieldCulture(document, blockIndex, run, sourcePosition);
        var localValue = value.Value.LocalDateTime;
        return WordFieldDateTimeFormatter.TryFormat(
            localValue,
            field.Instruction,
            culture,
            out var formatted)
            ? formatted
            : localValue.ToString("g", culture);
    }

    // Resolves the effective proofing-language culture for a date field's run the same way Word does:
    // the run's own direct w:lang wins, then the paragraph's based-on style chain, then the document
    // default (docDefaults/w:rPrDefault/w:rPr/w:lang) -- only falling back to the host process culture
    // when the document carries no language information at all. Word stores the language on individual
    // runs only when it differs from what the run would otherwise inherit, so CREATEDATE/SAVEDATE/
    // PRINTDATE fields whose language comes solely from the paragraph style or the document default
    // (the common case) previously fell straight through to CultureInfo.CurrentCulture.
    private static CultureInfo ResolveFieldCulture(
        TextDocument document,
        int blockIndex,
        Run run,
        FieldSourcePosition? sourcePosition)
    {
        var tag = run.Formatting.LanguageTag;
        if (string.IsNullOrEmpty(tag)
            && (sourcePosition?.Paragraph ?? FindOwningParagraph(document, blockIndex, run)) is { } paragraph)
            tag = ResolveStyleLanguageTag(document, paragraph.StyleId);
        if (string.IsNullOrEmpty(tag))
            tag = document.DefaultRun.LanguageTag;

        if (!string.IsNullOrEmpty(tag))
        {
            try
            {
                return CultureInfo.GetCultureInfo(tag);
            }
            catch (CultureNotFoundException)
            {
                // Imported language tags can be malformed; fall through to the process culture.
            }
        }

        return CultureInfo.CurrentCulture;
    }

    // Locates the Paragraph that owns `run`, given the top-level block index the caller resolved it
    // from. The block can be either the paragraph itself (the main-document case) or a Table containing
    // it (a table-cell field), per Recompute's own contract. Header/footer/footnote/endnote/comment
    // stories carry no body block index -- DocumentFieldStories reports BodyBlockIndex = -1 for them --
    // so those fall back to a full story walk instead: a date field in a header is exactly as ordinary
    // as one in the body, and should inherit its paragraph's style chain the same way. Nested/synthetic
    // field runs (which are never actually linked into any paragraph's Runs list) resolve to null and
    // fall back to the document default only.
    private static Paragraph? FindOwningParagraph(TextDocument document, int blockIndex, Run run)
    {
        if (blockIndex >= 0 && blockIndex < document.Blocks.Count)
        {
            var paragraph = document.Blocks[blockIndex] switch
            {
                Paragraph body => body.Runs.Contains(run) ? body : null,
                Table table => DocumentBodyParagraphs.EnumerateTable(table)
                    .Select(location => location.Paragraph)
                    .FirstOrDefault(paragraph => paragraph.Runs.Contains(run)),
                _ => null
            };
            if (paragraph is not null)
                return paragraph;
        }

        return DocumentFieldStories.Enumerate(document)
            .Select(story => story.Paragraph)
            .FirstOrDefault(paragraph => paragraph.Runs.Contains(run));
    }

    // ResolveRef/ResolveNoteRef's shared helper: the field run's own paragraph and its index within that
    // paragraph's Runs, both fed to CrossReferences.ResolveField so its above/below tie-break can place
    // the field on the same whole-block axis as its target (see CrossReferences.RunOrdinalInBlock) even
    // when blockIndex names a table spanning several cells' worth of paragraphs. -1/not-found becomes a
    // null run index, matching FindOwningParagraph's own "unlocatable" contract.
    private static (Paragraph? Paragraph, int? RunIndex) FindOwningParagraphAndRunIndex(
        TextDocument document,
        int blockIndex,
        Run run,
        FieldSourcePosition? sourcePosition)
    {
        if (sourcePosition is { } known)
            return (known.Paragraph, known.RunIndex);
        var owningParagraph = FindOwningParagraph(document, blockIndex, run);
        var runIndex = owningParagraph?.Runs.IndexOf(run) ?? -1;
        return (owningParagraph, runIndex >= 0 ? runIndex : null);
    }

    // Mirrors Proofing.cs's ResolveStyleNoProof: walks the paragraph style's based-on chain looking for
    // the first style that carries an explicit run-level language tag.
    private static string? ResolveStyleLanguageTag(TextDocument document, string? styleId)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        while (!string.IsNullOrEmpty(styleId)
            && seen.Add(styleId)
            && document.Styles.TryGetValue(styleId, out var style))
        {
            if (!string.IsNullOrEmpty(style.Run.LanguageTag))
                return style.Run.LanguageTag;
            styleId = style.BasedOnStyleId;
        }

        return null;
    }

    private static string ResolveDocProperty(TextDocument document, ComplexField field, string cached)
    {
        var name = Argument(field.Instruction);
        if (name.Length == 0)
            return cached;

        var value = ResolveBuiltInDocProperty(document, name)
            ?? ResolveExtendedDocProperty(document, name)
            ?? ResolveSerializedNameValue(
                document.Preserved.OriginalCustomProperties,
                elementName: "property",
                name,
                valueAttributeName: null);
        return value is null ? cached : ApplyTextGeneralFormats(value, field.Instruction);
    }

    private static string? ResolveRelativeRefNumber(TextDocument document, string name, int sourceBlock)
    {
        if (BookmarkPageResolution.Find(document, name) is not { StoryKind: DocumentFieldStoryKind.MainDocument } target
            || target.BlockIndex < 0 || target.BlockIndex >= document.Blocks.Count
            || !ReferenceEquals(document.Blocks[target.BlockIndex], target.Paragraph)
            || sourceBlock < 0 || sourceBlock >= document.Blocks.Count
            || document.Blocks[sourceBlock] is not Paragraph source)
            return null;

        var targetFormat = target.Paragraph.Formatting;
        var sourceFormat = source.Formatting;
        if (targetFormat.ListKind != ListKind.MultiLevel)
            return null;
        var definition = targetFormat.ImportedMultiLevelList;
        var formats = definition?.Formats ?? document.MultiLevelList.NumberFormats;
        var texts = definition?.Texts ?? document.MultiLevelList.LevelTexts;
        var level = Math.Clamp(targetFormat.ListLevel, 0, MultiLevelListFormat.LevelCount - 1);
        // Relative components are only meaningful for ordinary decimal dotted outlines.
        for (var i = 0; i <= level; i++)
        {
            var pattern = i < texts.Count ? texts[i] : null;
            var dotted = string.Join('.', Enumerable.Range(1, i + 1).Select(n => $"%{n}"));
            if (i >= formats.Count || formats[i] != ListNumberFormat.Decimal
                || (pattern is not null && pattern != dotted && pattern != dotted + "."))
                return null;
        }
        var targetNumber = CrossReferences.AuthoredHeadingNumber(document, target.BlockIndex, false);
        if (string.IsNullOrEmpty(targetNumber))
            return null;
        if (sourceFormat.ListKind != ListKind.MultiLevel
            || !ReferenceEquals(sourceFormat.ImportedMultiLevelList, definition))
            return targetNumber;
        var sourceNumber = CrossReferences.AuthoredHeadingNumber(document, sourceBlock, false);
        if (string.IsNullOrEmpty(sourceNumber))
            return targetNumber;
        var sourceParts = sourceNumber.Split('.');
        var targetParts = targetNumber.Split('.');
        var shared = 0;
        while (shared < sourceParts.Length && shared < targetParts.Length - 1
            && sourceParts[shared] == targetParts[shared])
            shared++;
        return string.Join('.', targetParts.Skip(shared));
    }

    private static string ResolveDocVariable(TextDocument document, ComplexField field, string cached)
    {
        var name = Argument(field.Instruction);
        if (name.Length == 0)
            return cached;

        var value = ResolveSerializedNameValue(
            document.Preserved.OriginalSettings,
            elementName: "docVar",
            name,
            valueAttributeName: "val");
        return value is null ? cached : ApplyTextGeneralFormats(value, field.Instruction);
    }

    private static string? ResolveBuiltInDocProperty(TextDocument document, string name)
    {
        var normalized = new string(name.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        return normalized switch
        {
            "TITLE" => document.Properties.Title,
            "SUBJECT" => document.Properties.Subject,
            "AUTHOR" => document.Properties.Author,
            "KEYWORDS" => document.Properties.Keywords,
            "COMMENTS" => document.Properties.Comments,
            "LASTSAVEDBY" or "LASTAUTHOR" => document.Properties.LastModifiedBy,
            "CATEGORY" => document.Properties.Category,
            "CONTENTSTATUS" => document.Properties.ContentStatus,
            "LANGUAGE" => document.Properties.Language,
            "VERSION" => document.Properties.Version,
            "REVISION" or "REVISIONNUMBER" => ResolveCoreProperty(document, "revision"),
            _ => null
        };
    }

    private static string? ResolveExtendedDocProperty(TextDocument document, string name)
    {
        var normalized = new string(name.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        if (normalized is not ("COMPANY" or "MANAGER" or "TEMPLATE"))
            return null;

        var part = document.Preserved.Parts.FirstOrDefault(candidate =>
            candidate.PartName.Equals(OpcPackageProperties.ExtendedPropertiesPartName, StringComparison.OrdinalIgnoreCase));
        if (part is null)
            return null;

        var properties = OpcDocumentProperties.ReadExtendedProperties(OpcXml.TryLoadXml(part.Bytes));
        return normalized switch
        {
            "COMPANY" => properties.Company,
            "MANAGER" => properties.Manager,
            "TEMPLATE" => properties.Template,
            _ => null
        };
    }

    private static string? ResolveRawExtendedProperty(TextDocument document, string localName)
    {
        var part = document.Preserved.Parts.FirstOrDefault(candidate =>
            candidate.PartName.Equals(OpcPackageProperties.ExtendedPropertiesPartName, StringComparison.OrdinalIgnoreCase));
        return part is null
            ? null
            : OpcXml.TryLoadXml(part.Bytes)?.Root?.Elements()
                .FirstOrDefault(element => element.Name.LocalName.Equals(localName, StringComparison.Ordinal))
                ?.Value;
    }

    private static string? ResolveSerializedNameValue(
        System.Xml.Linq.XElement? root,
        string elementName,
        string name,
        string? valueAttributeName)
    {
        var element = root?.Descendants()
            .FirstOrDefault(candidate =>
                candidate.Name.LocalName.Equals(elementName, StringComparison.Ordinal)
                && candidate.Attributes().Any(attribute =>
                    attribute.Name.LocalName.Equals("name", StringComparison.Ordinal)
                    && attribute.Value.Equals(name, StringComparison.OrdinalIgnoreCase)));
        if (element is null)
            return null;

        if (valueAttributeName is not null)
        {
            return element.Attributes()
                .FirstOrDefault(attribute =>
                    attribute.Name.LocalName.Equals(valueAttributeName, StringComparison.Ordinal))
                ?.Value;
        }

        return element.Elements().FirstOrDefault()?.Value;
    }

    private static string ApplyTextGeneralFormats(string value, string instruction)
    {
        foreach (var format in SwitchValues(instruction, '*'))
        {
            value = format.ToUpperInvariant() switch
            {
                "UPPER" => value.ToUpperInvariant(),
                "LOWER" => value.ToLowerInvariant(),
                "FIRSTCAP" => CapitalizeFirstLetter(value),
                "CAPS" => CapitalizeWordInitials(value),
                _ => value
            };
        }
        return value;
    }

    private static string CapitalizeFirstLetter(string value)
    {
        var chars = value.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            if (!char.IsLetter(chars[i]))
                continue;
            chars[i] = char.ToUpperInvariant(chars[i]);
            break;
        }
        return new string(chars);
    }

    private static string CapitalizeWordInitials(string value)
    {
        var chars = value.ToCharArray();
        var atWordStart = true;
        for (var i = 0; i < chars.Length; i++)
        {
            if (char.IsLetter(chars[i]))
            {
                if (atWordStart)
                    chars[i] = char.ToUpperInvariant(chars[i]);
                atWordStart = false;
            }
            else if (!char.IsDigit(chars[i]) && chars[i] != '\'')
            {
                atWordStart = true;
            }
        }
        return new string(chars);
    }

    private static string ResolveIf(TextDocument document, ComplexField field, string cached)
    {
        if (!TryParseIf(field.Instruction, out var expression1, out var op, out var expression2,
                out var trueText, out var falseText))
            return cached;

        var left = ResolveIfOperand(document, expression1);
        var right = ResolveIfOperand(document, expression2);
        var matches = op switch
        {
            MergeConditionOperator.Equal when ContainsWildcard(right) => WildcardMatches(left, right),
            MergeConditionOperator.NotEqual when ContainsWildcard(right) => !WildcardMatches(left, right),
            _ => MergeRuleEvaluator.EvaluateCondition(left, op, right)
        };
        return matches ? trueText.Value : falseText?.Value ?? string.Empty;
    }

    private static string ResolveIfOperand(TextDocument document, IfToken operand)
    {
        if (operand.IsQuoted)
            return operand.Value;

        // Bookmarks.FindParagraph (not Bookmarks.List + a Blocks[index] cast) so a bookmark nested in a
        // table cell resolves too — List reports the containing table's block index for those, which is
        // never itself a Paragraph.
        if (Bookmarks.FindParagraph(document, operand.Value) is { } target)
            return target.PlainText.TrimEnd();

        return operand.Value;
    }

    private static bool TryParseIf(
        string instruction,
        out IfToken expression1,
        out MergeConditionOperator op,
        out IfToken expression2,
        out IfToken trueText,
        out IfToken? falseText)
    {
        expression1 = default;
        expression2 = default;
        trueText = default;
        falseText = null;
        op = default;

        var text = instruction.AsSpan().Trim();
        if (text.Length < 2 || !text[..2].Equals("IF".AsSpan(), StringComparison.OrdinalIgnoreCase)
            || (text.Length > 2 && !char.IsWhiteSpace(text[2])))
            return false;

        var cursor = 2;
        SkipWhiteSpace(text, ref cursor);
        if (!TryReadIfToken(text, ref cursor, stopAtOperator: true, out expression1))
            return false;

        SkipWhiteSpace(text, ref cursor);
        if (!TryReadIfOperator(text, ref cursor, out op))
            return false;

        SkipWhiteSpace(text, ref cursor);
        if (!TryReadIfToken(text, ref cursor, stopAtOperator: false, out expression2))
            return false;

        SkipWhiteSpace(text, ref cursor);
        if (!TryReadIfToken(text, ref cursor, stopAtOperator: false, out trueText))
            return false;

        SkipWhiteSpace(text, ref cursor);
        if (cursor < text.Length)
        {
            if (text[cursor] == '\\')
                return TryConsumeIfRetentionSwitch(text, ref cursor);

            if (!TryReadIfToken(text, ref cursor, stopAtOperator: false, out var parsedFalseText))
                return false;
            falseText = parsedFalseText;
            SkipWhiteSpace(text, ref cursor);
            if (cursor < text.Length)
                return TryConsumeIfRetentionSwitch(text, ref cursor);
        }

        return cursor == text.Length;
    }

    private static bool TryConsumeIfRetentionSwitch(ReadOnlySpan<char> text, ref int cursor)
    {
        if (!text[cursor..].StartsWith("\\*".AsSpan(), StringComparison.Ordinal))
            return false;

        cursor += 2;
        SkipWhiteSpace(text, ref cursor);
        var start = cursor;
        while (cursor < text.Length && !char.IsWhiteSpace(text[cursor]))
            cursor++;
        var format = text[start..cursor];
        if (!format.Equals("MERGEFORMAT".AsSpan(), StringComparison.OrdinalIgnoreCase)
            && !format.Equals("CHARFORMAT".AsSpan(), StringComparison.OrdinalIgnoreCase))
            return false;

        SkipWhiteSpace(text, ref cursor);
        return cursor == text.Length;
    }

    private static bool TryReadIfToken(
        ReadOnlySpan<char> text,
        ref int cursor,
        bool stopAtOperator,
        out IfToken token)
    {
        token = default;
        if (cursor >= text.Length)
            return false;

        if (text[cursor] == '"')
        {
            var value = new System.Text.StringBuilder();
            cursor++;
            while (cursor < text.Length)
            {
                if (text[cursor] == '\\' && cursor + 1 < text.Length && text[cursor + 1] == '"')
                {
                    value.Append('"');
                    cursor += 2;
                    continue;
                }

                if (text[cursor] == '"')
                {
                    cursor++;
                    token = new IfToken(value.ToString(), IsQuoted: true);
                    return true;
                }

                if (text[cursor] is '{' or '}' || char.IsControl(text[cursor]))
                    return false;
                value.Append(text[cursor++]);
            }

            return false;
        }

        var start = cursor;
        while (cursor < text.Length
               && !char.IsWhiteSpace(text[cursor])
               && (!stopAtOperator || text[cursor] is not ('=' or '<' or '>')))
        {
            if (text[cursor] is '{' or '}' || char.IsControl(text[cursor]))
                return false;
            cursor++;
        }

        if (cursor == start)
            return false;
        token = new IfToken(text[start..cursor].ToString(), IsQuoted: false);
        return true;
    }

    private static bool TryReadIfOperator(
        ReadOnlySpan<char> text,
        ref int cursor,
        out MergeConditionOperator op)
    {
        op = default;
        foreach (var candidate in new[] { "<>", ">=", "<=", "=", ">", "<" })
        {
            if (!text[cursor..].StartsWith(candidate.AsSpan(), StringComparison.Ordinal))
                continue;

            cursor += candidate.Length;
            op = candidate switch
            {
                "=" => MergeConditionOperator.Equal,
                "<>" => MergeConditionOperator.NotEqual,
                ">" => MergeConditionOperator.GreaterThan,
                "<" => MergeConditionOperator.LessThan,
                ">=" => MergeConditionOperator.GreaterThanOrEqual,
                _ => MergeConditionOperator.LessThanOrEqual
            };
            return true;
        }

        return false;
    }

    private static void SkipWhiteSpace(ReadOnlySpan<char> text, ref int cursor)
    {
        while (cursor < text.Length && char.IsWhiteSpace(text[cursor]))
            cursor++;
    }

    private static bool ContainsWildcard(string pattern) =>
        pattern.IndexOfAny(['*', '?']) >= 0;

    private static bool WildcardMatches(string value, string pattern)
    {
        var previous = new bool[value.Length + 1];
        previous[0] = true;
        foreach (var patternCharacter in pattern)
        {
            var current = new bool[value.Length + 1];
            if (patternCharacter == '*')
                current[0] = previous[0];

            for (var valueIndex = 1; valueIndex <= value.Length; valueIndex++)
            {
                current[valueIndex] = patternCharacter switch
                {
                    '*' => previous[valueIndex] || current[valueIndex - 1],
                    '?' => previous[valueIndex - 1],
                    _ => previous[valueIndex - 1]
                         && char.ToUpperInvariant(patternCharacter)
                         == char.ToUpperInvariant(value[valueIndex - 1])
                };
            }

            previous = current;
        }

        return previous[value.Length];
    }

    private readonly record struct IfToken(string Value, bool IsQuoted);

    /// <summary>
    /// The first non-switch argument of <paramref name="instruction"/> after its leading keyword — e.g.
    /// the bookmark name of <c>REF MyMark \h</c> or the sequence name of <c>SEQ Figure \* ARABIC</c>.
    /// Honours simple double-quoting. Returns "" when the field has no argument.
    /// </summary>
    public static string Argument(string instruction)
    {
        foreach (var token in Tokenize(instruction))
        {
            if (token.StartsWith('\\'))
                break; // switches start here; the identifier (if any) comes before them
            return token;
        }
        return string.Empty;
    }

    /// <summary>
    /// Replaces the first non-switch argument after a field keyword while preserving the keyword,
    /// spacing, and all following switches. Returns the original instruction when it has no argument.
    /// </summary>
    internal static string ReplaceArgument(string instruction, string replacement)
    {
        ArgumentNullException.ThrowIfNull(instruction);
        ArgumentNullException.ThrowIfNull(replacement);

        var cursor = 0;
        while (cursor < instruction.Length && char.IsWhiteSpace(instruction[cursor]))
            cursor++;
        while (cursor < instruction.Length && !char.IsWhiteSpace(instruction[cursor]))
            cursor++;
        while (cursor < instruction.Length && char.IsWhiteSpace(instruction[cursor]))
            cursor++;

        if (cursor >= instruction.Length || instruction[cursor] == '\\')
            return instruction;

        var argumentStart = cursor;
        if (instruction[cursor] == '"')
        {
            cursor++;
            var closed = false;
            while (cursor < instruction.Length)
            {
                if (instruction[cursor] == '\\' && cursor + 1 < instruction.Length)
                {
                    cursor += 2;
                    continue;
                }

                if (instruction[cursor++] == '"')
                {
                    closed = true;
                    break;
                }
            }

            if (!closed)
                return instruction;
        }
        else
        {
            while (cursor < instruction.Length && !char.IsWhiteSpace(instruction[cursor]))
                cursor++;
        }

        var quoted = replacement.Any(char.IsWhiteSpace) || replacement.Contains('"', StringComparison.Ordinal);
        var serialized = quoted
            ? "\"" + replacement.Replace("\"", "\\\"", StringComparison.Ordinal) + "\""
            : replacement;
        return instruction[..argumentStart] + serialized + instruction[cursor..];
    }

    /// <summary>
    /// True when <paramref name="instruction"/> carries the switch letter <paramref name="letter"/>
    /// (e.g. <c>'c'</c> for SEQ's <c>\c</c>), case-insensitively. The leading keyword/argument are skipped.
    /// </summary>
    public static bool HasSwitch(string instruction, char letter)
    {
        var target = char.ToUpperInvariant(letter);
        foreach (var token in Tokenize(instruction))
        {
            if (token.Length == 2 && token[0] == '\\' && char.ToUpperInvariant(token[1]) == target)
                return true;
        }
        return false;
    }

    /// <summary>
    /// The value following the switch <paramref name="letter"/> (e.g. the <c>N</c> of SEQ's <c>\r N</c>),
    /// or null when the switch is absent or has no following value. Honours double-quoting.
    /// </summary>
    public static string? SwitchValue(string instruction, char letter)
    {
        var target = char.ToUpperInvariant(letter);
        var tokens = Tokenize(instruction).ToList();
        for (var i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].Length == 2 && tokens[i][0] == '\\' && char.ToUpperInvariant(tokens[i][1]) == target)
                return i + 1 < tokens.Count && !tokens[i + 1].StartsWith('\\') ? tokens[i + 1] : null;
        }
        return null;
    }

    /// <summary>
    /// Every value following repeated occurrences of switch <paramref name="letter"/>, in instruction
    /// order. This is required for Word's repeatable general-format switch (<c>\*</c>), where
    /// <c>MERGEFORMAT</c> can coexist with a text or numeric result format.
    /// </summary>
    public static IReadOnlyList<string> SwitchValues(string instruction, char letter)
    {
        var target = char.ToUpperInvariant(letter);
        var tokens = Tokenize(instruction).ToList();
        var values = new List<string>();
        for (var i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].Length == 2 && tokens[i][0] == '\\' && char.ToUpperInvariant(tokens[i][1]) == target)
            {
                if (i + 1 < tokens.Count && !tokens[i + 1].StartsWith('\\'))
                    values.Add(tokens[i + 1]);
            }
        }
        return values;
    }

    // REF: resolves per the field's "insert reference to" switch -- \w the target heading's outline
    // number, \n its paragraph/list number, \p its above/below position relative to this field, otherwise
    // the target paragraph's plain text. A REF imported from Word's complex fldChar/instrText form (a
    // generic Run.ComplexField, unlike the fldSimple form which DocxReader already routes into a
    // Run.CrossReference) previously ignored every one of those switches and always returned the target's
    // full paragraph text -- corrupting e.g. a "see page 4"-style heading-number reference into the whole
    // heading. This reuses the exact same resolution CrossReferences.ResolveField already gives a
    // Run.CrossReference-based REF, by rebuilding the equivalent CrossReferenceField from the
    // instruction's bookmark argument and switches, mirroring ResolveNoteRef below. Unresolvable (no such
    // bookmark) falls back to the cached text so the field never blanks.
    private static string ResolveRef(
        TextDocument document,
        ComplexField field,
        int blockIndex,
        Run run,
        string cached,
        FieldSourcePosition? sourcePosition)
    {
        var name = Argument(field.Instruction);
        if (name.Length == 0)
            return cached;

        if (HasSwitch(field.Instruction, 'r') && !HasSwitch(field.Instruction, 'w'))
        {
            var (paragraph, index) = FindOwningParagraphAndRunIndex(document, blockIndex, run, sourcePosition);
            if (blockIndex < 0 || blockIndex >= document.Blocks.Count
                || !ReferenceEquals(document.Blocks[blockIndex], paragraph))
                return cached;
            var relative = ResolveRelativeRefNumber(document, name, blockIndex);
            if (relative is null)
                return cached;
            if (!HasSwitch(field.Instruction, 'p'))
                return relative;
            const string unresolved = "\0";
            var position = CrossReferences.ResolveField(document,
                new(CrossRefFieldKind.Ref, name, CrossRefInsertAs.AboveBelow, false), unresolved, blockIndex,
                sourceRunIndex: index, sourceParagraph: paragraph);
            return position == unresolved ? cached : relative + " " + position;
        }

        var insertAs = HasSwitch(field.Instruction, 'w') ? CrossRefInsertAs.HeadingNumber
            : HasSwitch(field.Instruction, 'n') ? CrossRefInsertAs.ParagraphNumber
            : HasSwitch(field.Instruction, 'p') ? CrossRefInsertAs.AboveBelow
            : CrossRefInsertAs.Text;
        var syntheticField = new CrossReferenceField(
            CrossRefFieldKind.Ref, name, insertAs, HasSwitch(field.Instruction, 'h'));

        // r174 remediation: mirrors ResolveNoteRef's own fix below. Without the field's own run position,
        // CrossReferences' above/below tie-break could never place this REF against a target sharing its
        // block (same paragraph, or another cell of the same table) -- see FindOwningParagraphAndRunIndex.
        var (sourceParagraph, sourceRunIndex) = FindOwningParagraphAndRunIndex(
            document, blockIndex, run, sourcePosition);
        // Word appends the relative position when \p accompanies a number switch.
        if (insertAs is CrossRefInsertAs.HeadingNumber or CrossRefInsertAs.ParagraphNumber
            && HasSwitch(field.Instruction, 'p'))
        {
            const string unresolved = "\0";
            var number = CrossReferences.ResolveField(document, syntheticField, unresolved, blockIndex,
                sourceRunIndex: sourceRunIndex, sourceParagraph: sourceParagraph);
            var position = CrossReferences.ResolveField(document,
                syntheticField with { InsertAs = CrossRefInsertAs.AboveBelow }, unresolved, blockIndex,
                sourceRunIndex: sourceRunIndex, sourceParagraph: sourceParagraph);
            return number == unresolved || position == unresolved ? cached : number + " " + position;
        }
        return CrossReferences.ResolveField(document, syntheticField, cached, blockIndex,
            sourceRunIndex: sourceRunIndex, sourceParagraph: sourceParagraph);
    }

    /// <summary>
    /// The text a <c>PAGEREF</c> field with <paramref name="instruction"/> should <em>display</em> given a
    /// host's page resolvers, without touching the document or any run (a display-only refresh: the stored
    /// cached result keeps round-tripping untouched). Returns <paramref name="cached"/> when the bookmark
    /// resolves to no page-attributable target.
    /// </summary>
    public static string ResolvePageRefDisplay(
        TextDocument document,
        string instruction,
        string cached,
        Func<int, int?>? pageOf,
        Func<int, string?>? pageTextOf)
    {
        ArgumentNullException.ThrowIfNull(document);
        var name = Argument(instruction ?? string.Empty);
        if (name.Length == 0)
            return cached;
        return BookmarkPageResolution.Find(document, name) is { BlockIndex: >= 0 } target
            ? BookmarkPageResolution.ResolvePageText(document, target, pageOf, pageTextOf)
            : cached;
    }

    public static string ResolvePageRefDisplayForTarget(
        TextDocument document,
        string instruction,
        string cached,
        Func<BookmarkPageResolution.Target, string?> targetPageText)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(targetPageText);
        var name = Argument(instruction ?? string.Empty);
        return BookmarkPageResolution.Find(document, name) is { BlockIndex: >= 0 } target
            ? targetPageText(target) ?? cached
            : cached;
    }

    // PAGEREF: the page number of the referenced bookmark's paragraph, via the shared canonical walk in
    // BookmarkPageResolution (row-aware for a table, and reaching headers/footers/footnotes/endnotes/text
    // boxes too); "1" when no page is known (the pure model has no pagination). A bookmark that resolves
    // to no target at all, or to one of those block-less stories where no page can be attributed, falls
    // back to cached text -- headers/footers/footnotes/endnotes/comments have no page of their own to
    // report, so treating "found there" the same as "not found" here preserves the field's last-known
    // cached value instead of overwriting it with a misleading "1".
    private static string ResolvePageRef(
        TextDocument document,
        ComplexField field,
        string cached,
        Func<int, int?>? pageOf,
        Func<int, string?>? pageTextOf,
        int sourceBlock,
        Run sourceRun,
        FieldSourcePosition? sourcePosition)
    {
        var name = Argument(field.Instruction);
        if (name.Length == 0)
            return cached;

        if (BookmarkPageResolution.Find(document, name) is not { BlockIndex: >= 0 } target)
            return cached;

        if (HasSwitch(field.Instruction, 'p'))
        {
            // Relative results require observed pages for both locations.
            if (pageOf is null || sourceBlock < 0 || sourceBlock >= document.Blocks.Count)
                return cached;
            var sourcePage = pageOf(sourceBlock);
            var targetPage = pageOf(target.BlockIndex);
            if (sourcePage is not > 0 || targetPage is not > 0)
                return cached;
            if (target.TableRowIndex is { } row && document.Blocks[target.BlockIndex] is Table targetTable)
                targetPage += BookmarkPageResolution.PageBreaksBeforeTableRow(targetTable, row);
            var (paragraph, runIndex) = FindOwningParagraphAndRunIndex(document, sourceBlock, sourceRun, sourcePosition);
            if (paragraph is null) return cached;
            if (document.Blocks[sourceBlock] is Table sourceTable
                && DocumentBodyParagraphs.AddressOf(document, paragraph)?.TableParagraph?.RowIndex is { } sourceRow)
                sourcePage += BookmarkPageResolution.PageBreaksBeforeTableRow(sourceTable, sourceRow);
            if (sourcePage != targetPage)
                return "on page " + BookmarkPageResolution.ResolvePageText(document, target, pageOf, pageTextOf);
            return CrossReferences.ResolveField(document,
                new CrossReferenceField(CrossRefFieldKind.Ref, name, CrossRefInsertAs.AboveBelow, false),
                cached, sourceBlock, sourceRunIndex: runIndex, sourceParagraph: paragraph);
        }

        return BookmarkPageResolution.ResolvePageText(document, target, pageOf, pageTextOf);
    }

    // NOTEREF: the current display number of the referenced foot/endnote. A NOTEREF field lands here only
    // when it was imported in Word's complex fldChar/instrText form (DocxReader.AddComplexFieldRun does
    // not route it through CrossReferenceFor the way the simpler fldSimple form does), so this reuses the
    // exact same resolution CrossReferences.ResolveField already gives a Run.CrossReference-based NOTEREF
    // -- including reading-order sequencing, section restarts, and the legacy numeric-id fallback -- by
    // rebuilding the equivalent CrossReferenceField from the instruction bookmark/id argument, and
    // honouring the above/below switch the same way REF does. A missing or dangling target falls
    // back to the cached text.
    private static string ResolveNoteRef(
        TextDocument document,
        ComplexField field,
        int blockIndex,
        Run run,
        string cached,
        FieldSourcePosition? sourcePosition)
    {
        var target = Argument(field.Instruction);
        if (target.Length == 0)
            return cached;

        // r173 remediation: honour the above/below switch exactly as ResolveRef above does.
        // Passing Text unconditionally was worse than the inert field it replaced -- a cached
        // "1 above" was rewritten to a bare "1" on the first Update Fields, dropping a word the
        // user had asked Word to insert, permanently. The heading- and paragraph-number switches
        // are deliberately not consulted: those belong to REF, and NOTEREF has no such form.
        var insertAs = HasSwitch(field.Instruction, 'p')
            ? CrossRefInsertAs.AboveBelow
            : CrossRefInsertAs.Text;
        var syntheticField = new CrossReferenceField(
            CrossRefFieldKind.NoteRef, target, insertAs, HasSwitch(field.Instruction, 'h'));

        // r174 remediation: CrossReferences' within-block above/below tie-break (used whenever the field
        // and its bookmarked note reference share the same top-level block index) orders the two by run
        // position, and that requires the field's OWN run position, not just its block. Without it the
        // tie-break's sourceRunIndex was always null, so the "targetRun > sourceRun" comparison could
        // never be true and the same-block case silently defaulted to "above" -- even when the note sits
        // textually after the field within the SAME paragraph. Passing sourceParagraph too (not just the
        // paragraph-local run index) lets CrossReferences place both positions on one whole-block axis,
        // so a note in a DIFFERENT cell of the same table as the field is no longer always "above" either.
        var (sourceParagraph, sourceRunIndex) = FindOwningParagraphAndRunIndex(
            document, blockIndex, run, sourcePosition);
        return CrossReferences.ResolveField(
            document, syntheticField, cached, blockIndex,
            sourceRunIndex: sourceRunIndex, sourceParagraph: sourceParagraph);
    }

    // SEQ: the running counter for this sequence name across the complete main-document story, including
    // table-cell paragraphs. \r N resets at the current field; \c repeats; \n explicitly advances; and
    // \s N resets the first matching sequence after a heading at level N or higher. Word consumes a
    // pending heading when it encounters that sequence name even if the field's own \s level does not match.
    private static string ResolveSeq(TextDocument document, ComplexField field, Run targetRun, Run? nestedOwner = null)
    {
        var name = Argument(field.Instruction);
        if (name.Length == 0 || !HasValidSeqSwitches(field.Instruction))
            return targetRun.Text;
        // Word ignores \h when a recognized numeric result picture is present, but MERGEFORMAT alone does
        // not make the hidden result visible.
        var hidden = HasSwitch(field.Instruction, 'h') && SequencePicture(field.Instruction) is null;

        var value = 0;
        int? pendingHeadingLevel = null;
        foreach (var (_, paragraph, _) in DocumentBodyParagraphs.Enumerate(document))
        {
            if (HeadingLevel(document, paragraph) is { } headingLevel)
                pendingHeadingLevel = Math.Min(pendingHeadingLevel ?? headingLevel, headingLevel);

            for (var r = 0; r < paragraph.Runs.Count; r++)
            {
                // A SEQ field nested inside another field's instruction has no run of its own in the
                // document -- it is embedded in the owning field's text, not stored as a separate entry in
                // any paragraph's Runs. It logically sits at that owning run's document position, so once
                // the walk reaches the real owning run, stop and report the count accumulated so far
                // instead of falling through to "not found" (targetRun, the synthetic run built for this
                // recompute, can never reference-equal a real run in the walk).
                if (nestedOwner is not null && ReferenceEquals(paragraph.Runs[r], nestedOwner))
                    return hidden ? string.Empty : FormatIntegerFieldValue(value, field.Instruction);

                if (paragraph.Runs[r].ComplexField is not { } cf
                    || cf.Keyword != "SEQ"
                    || !string.Equals(Argument(cf.Instruction), name, StringComparison.OrdinalIgnoreCase)
                    || !HasValidSeqSwitches(cf.Instruction))
                    continue;

                // A repeat reads the previous value without consuming a pending heading restart.
                // An explicit reset takes precedence over the heading restart for this occurrence.
                var repeat = HasSwitch(cf.Instruction, 'c');
                var restartLevel = SeqRestartLevel(cf.Instruction);
                if (!repeat && restartLevel is { } level
                    && pendingHeadingLevel is { } precedingLevel
                    && precedingLevel <= level)
                {
                    value = 0;
                }

                var resetTo = SeqReset(cf.Instruction);
                if (resetTo is { } reset)
                    value = reset;             // \r N restarts the running value at N for this field
                else if (!repeat)
                    value++;                   // ordinary SEQ advances; \c repeats the current value

                if (!repeat || resetTo is not null)
                    pendingHeadingLevel = null;
                if (nestedOwner is null && ReferenceEquals(paragraph.Runs[r], targetRun))
                    return hidden ? string.Empty : FormatIntegerFieldValue(value, field.Instruction);
            }
        }
        // The target field was not found among the document's SEQ fields (shouldn't happen for an in-doc
        // field, and for a nested field means its owner sits somewhere this walk doesn't cover, e.g. a
        // header/footer): fall back to a bare first ordinal for a genuine top-level miss, or to whatever
        // was actually counted for a nested reference so it does not silently discard real precedents.
        return hidden ? string.Empty : FormatIntegerFieldValue(nestedOwner is null ? 1 : value, field.Instruction);
    }

    /// <summary>
    /// Formats an integer result using the supported Word general numeric field pictures. Page-context
    /// fields such as SECTION and SECTIONPAGES share Arabic, Roman, and alphabetic pictures with SEQ/REVNUM.
    /// </summary>
    public static string FormatIntegerFieldValue(int value, string instruction)
    {
        if (NumericIntegerPicture(instruction) is { } numeric)
            return TableFormulaEvaluator.Format(value, numeric.Replace("%", "\\%", StringComparison.Ordinal));

        var picture = SequencePicture(instruction);
        if (WordEnglishNumberPicture.TryFormat(value, picture, out var words))
            return words;
        return picture switch
        {
            "ROMAN" => ToRoman(value),
            "roman" => ToRoman(value).ToLowerInvariant(),
            "ALPHABETIC" => ToAlphabetic(value, lower: false),
            "alphabetic" => ToAlphabetic(value, lower: true),
            _ => value.ToString(CultureInfo.InvariantCulture)
        };
    }

    public static bool HasIntegerFieldPicture(string instruction) =>
        NumericIntegerPicture(instruction) is not null || SequencePicture(instruction) is not null;

    // Restrict to decimal placeholders whose Word and invariant .NET semantics agree.
    // Word's percent suffix is literal, rather than a scale factor.
    private static string? NumericIntegerPicture(string instruction)
    {
        var picture = SwitchValue(instruction, '#');
        if (string.IsNullOrEmpty(picture) || picture.Length > 32)
            return null;

        var body = picture.EndsWith('%') ? picture[..^1] : picture;
        var parts = body.Split('.');
        if (parts.Length > 2 || parts[0].Length == 0)
            return null;
        var integer = parts[0];
        if (integer != "#,##0" && (integer.Length > 15 || integer.Any(c => c != '0')))
            return null;
        if (parts.Length == 2)
        {
            var fraction = parts[1];
            if (fraction.Length is 0 or > 12 || fraction.Any(c => c is not ('0' or '#'))
                || fraction.Contains("#0", StringComparison.Ordinal))
                return null;
        }
        return picture;
    }

    private static string? SequencePicture(string instruction)
    {
        string? picture = null;
        var tokens = Tokenize(instruction).ToList();
        for (var i = 0; i + 1 < tokens.Count; i++)
        {
            if (tokens[i] != "\\*" || tokens[i + 1].StartsWith('\\'))
                continue;

            if (tokens[i + 1] is "Arabic" or "ARABIC" or "ROMAN" or "roman" or "ALPHABETIC" or "alphabetic"
                || tokens[i + 1].Equals("Ordinal", StringComparison.OrdinalIgnoreCase)
                || tokens[i + 1].Equals("CardText", StringComparison.OrdinalIgnoreCase)
                || tokens[i + 1].Equals("OrdText", StringComparison.OrdinalIgnoreCase))
                picture = tokens[i + 1];
        }
        return picture;
    }

    private static string ToRoman(int value)
    {
        // Out of the classic 1..3999 range the field degrades to the plain decimal number.
        return Free.Shared.IO.NumeralFormatter.TryToRoman(value, upper: true, out var roman)
            ? roman
            : value.ToString(CultureInfo.InvariantCulture);
    }

    private static string ToAlphabetic(int value, bool lower) =>
        Free.Shared.IO.NumeralFormatter.TryToBijectiveLetters(value, upper: !lower, out var letters)
            ? letters
            : value.ToString(CultureInfo.InvariantCulture);

    // The integer reset value of a SEQ \r switch (e.g. "\r 5" → 5), or null when absent/unparseable.
    private static int? SeqReset(string instruction) =>
        SwitchValue(instruction, 'r') is { } raw
        && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)
            ? n
            : (int?)null;

    // Do not replace a cached result with a guessed ordinal for malformed numeric switches.
    private static bool HasValidSeqSwitches(string instruction) =>
        (!HasSwitch(instruction, 'r') || SeqReset(instruction) is not null)
        && (!HasSwitch(instruction, 's') || SeqRestartLevel(instruction) is not null);

    private static int? SeqRestartLevel(string instruction) =>
        SwitchValue(instruction, 's') is { } raw
        && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)
        && n is >= 1 and <= 9
            ? n
            : (int?)null;

    private static int? HeadingLevel(TextDocument document, Paragraph paragraph)
    {
        if (paragraph.StyleId is not { Length: > 0 } styleId)
            return null;

        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (visited.Add(styleId))
        {
            if (styleId.StartsWith("Heading", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(styleId[7..], NumberStyles.None, CultureInfo.InvariantCulture, out var level)
                && level is >= 1 and <= 9)
            {
                return level;
            }

            if (!document.Styles.TryGetValue(styleId, out var style))
                return null;
            if (style.OutlineLevel is >= 0 and <= 8)
                return style.OutlineLevel.Value + 1;
            if (style.BasedOnStyleId is not { Length: > 0 } basedOnStyleId)
                return null;

            styleId = basedOnStyleId;
        }

        return null;
    }

    // STYLEREF: nearest preceding body paragraph matching the requested style, then the first following
    // match when none precedes it. The \n switch returns that paragraph's outline number (e.g. "1.2")
    // instead of its text (e.g. Word's "Include chapter number" caption numbering, "{ STYLEREF 1 \n }").
    // Page-aware/header-footer behavior and other switches remain cached.
    private static string ResolveStyleRef(TextDocument document, ComplexField field, int blockIndex, Run owner, string cached)
    {
        var argument = Argument(field.Instruction);
        if (argument.Length == 0)
            return cached;

        if (HasSwitch(field.Instruction, 'p'))
            return ResolveStyleRefPosition(document, argument, owner, cached);

        if (CharacterStyleReferences.StyleId(document, argument) is { } characterStyle)
        {
            string? preceding = null;
            string? following = null;
            var foundOwner = false;
            foreach (var location in DocumentBodyParagraphs.Enumerate(document))
            {
                var paragraph = location.Paragraph;
                var ownerIndex = paragraph.Runs.FindIndex(run => ReferenceEquals(run, owner));
                if (ownerIndex >= 0)
                    foundOwner = true;
                foreach (var match in CharacterStyleReferences.Matches(paragraph, characterStyle))
                {
                    if (ownerIndex >= match.FirstRun && ownerIndex <= match.LastRun)
                        continue;
                    if (!foundOwner || (ownerIndex >= 0 && match.LastRun < ownerIndex))
                        preceding = match.Text;
                    else
                        following ??= match.Text;
                }
            }
            return foundOwner ? preceding ?? following ?? cached : cached;
        }

        var headingStyleId = argument.Length == 1 && argument[0] is >= '1' and <= '9'
            ? "Heading" + argument
            : null;

        for (var b = Math.Min(blockIndex - 1, document.Blocks.Count - 1); b >= 0; b--)
        {
            if (document.Blocks[b] is not Paragraph paragraph
                || !StyleRefMatches(document, paragraph, argument, headingStyleId))
                continue;

            return StyleRefResult(document, paragraph, b, field.Instruction, cached, blockIndex);
        }

        for (var b = Math.Max(0, blockIndex + 1); b < document.Blocks.Count; b++)
        {
            if (document.Blocks[b] is not Paragraph paragraph
                || !StyleRefMatches(document, paragraph, argument, headingStyleId))
                continue;

            return StyleRefResult(document, paragraph, b, field.Instruction, cached, blockIndex);
        }

        return cached;
    }

    private static string ResolveStyleRefPosition(TextDocument document, string argument, Run owner, string cached)
    {
        var characterStyle = CharacterStyleReferences.StyleId(document, argument);
        var headingStyleId = argument.Length == 1 && argument[0] is >= '1' and <= '9'
            ? "Heading" + argument : null;
        var foundOwner = false;
        var preceding = false;
        var following = false;
        foreach (var location in DocumentBodyParagraphs.Enumerate(document))
        {
            var paragraph = location.Paragraph;
            var ownerIndex = paragraph.Runs.FindIndex(run => ReferenceEquals(run, owner));
            if (ownerIndex >= 0)
                foundOwner = true;
            if (characterStyle is not null)
            {
                foreach (var match in CharacterStyleReferences.Matches(paragraph, characterStyle))
                {
                    if (ownerIndex >= match.FirstRun && ownerIndex <= match.LastRun)
                        continue;
                    if (!foundOwner || (ownerIndex >= 0 && match.LastRun < ownerIndex))
                        preceding = true;
                    else
                        following = true;
                }
            }
            else if (ownerIndex < 0 && StyleRefMatches(document, paragraph, argument, headingStyleId))
            {
                if (foundOwner) following = true;
                else preceding = true;
            }
        }
        // STYLEREF searches backward first, then forward. Do not guess for detached fields.
        return !foundOwner ? cached : preceding ? "above" : following ? "below" : cached;
    }

    // The STYLEREF result for a matched paragraph: its outline number when \n was requested and the
    // paragraph carries one (reusing CrossReferences' heading-number computation, the same one that
    // backs REF's \n/\w "Insert as Heading number" switch), otherwise falling back to its plain text.
    internal static string StyleRefResult(
        TextDocument document, Paragraph paragraph, int blockIndex, string instruction, string cached,
        int? sourceBlockIndex = null)
    {
        var fullNumber = HasSwitch(instruction, 'w');
        var relativeNumber = !fullNumber && HasSwitch(instruction, 'r');
        if (fullNumber || relativeNumber || HasSwitch(instruction, 'n'))
        {
            var number = CrossReferences.HeadingNumberAt(document, blockIndex, currentLevelOnly: !fullNumber && !relativeNumber);
            if (number.Length > 0)
            {
                if (relativeNumber && sourceBlockIndex is { } source && source >= 0 && source < document.Blocks.Count
                    && document.Blocks[source] is Paragraph sourceParagraph
                    && ReferenceEquals(sourceParagraph.Formatting.ImportedMultiLevelList, paragraph.Formatting.ImportedMultiLevelList))
                {
                    var sourceNumber = CrossReferences.HeadingNumberAt(document, source);
                    var sourceParts = sourceNumber.Split('.');
                    var targetParts = number.Split('.');
                    var shared = 0;
                    while (sourceNumber.Length > 0 && shared < sourceParts.Length && shared < targetParts.Length - 1
                        && sourceParts[shared] == targetParts[shared]) shared++;
                    number = string.Join('.', targetParts.Skip(shared));
                }
                return number;
            }
        }

        var text = paragraph.PlainText.TrimEnd();
        return text.Length > 0 ? text : cached;
    }

    internal static bool StyleRefMatches(
        TextDocument document, Paragraph paragraph, string argument, string? headingStyleId)
    {
        if (paragraph.StyleId is not { Length: > 0 } styleId)
            return false;

        if (headingStyleId is not null)
            return string.Equals(styleId, headingStyleId, StringComparison.OrdinalIgnoreCase);

        if (string.Equals(styleId, argument, StringComparison.OrdinalIgnoreCase))
            return true;

        return document.Styles.TryGetValue(styleId, out var style)
            && string.Equals(style.Name, argument, StringComparison.OrdinalIgnoreCase);
    }

    internal static string? FirstArgument(string instruction) =>
        Tokenize(instruction).FirstOrDefault(token => !token.StartsWith('\\'));

    internal static IReadOnlyList<string> FieldTokens(string instruction) => Tokenize(instruction).ToArray();

    // Rewrite only source identifiers, retaining the original spacing and all other switch arguments.
    internal static string RewriteCitationTags(string instruction, Func<string, string> rewrite)
    {
        var tokens = TokenizeWithSpans(instruction).ToArray();
        var tags = new List<(string Value, int Start, int Length)>();
        var expectTag = true;
        for (var i = 0; i < tokens.Length; i++)
        {
            var token = tokens[i];
            if (!token.Value.StartsWith('\\'))
            {
                if (!expectTag)
                    return instruction;
                tags.Add(token);
                expectTag = false;
                continue;
            }
            if (token.Value.Length != 2)
            {
                if (!expectTag && token.Value.StartsWith(@"\v", StringComparison.OrdinalIgnoreCase))
                    continue;
                return instruction;
            }
            var option = char.ToLowerInvariant(token.Value[1]);
            if (option is 'n' or 't' or 'y')
                continue;
            if (option == 'm')
            {
                if (expectTag)
                    return instruction;
                expectTag = true;
                continue;
            }
            if (option is not ('l' or 'f' or 's' or 'p' or 'v' or '*')
                || i + 1 >= tokens.Length || tokens[i + 1].Value.StartsWith('\\'))
                return instruction;
            i++;
        }
        if (expectTag)
            return instruction;

        return RewriteFieldTags(instruction, tags, rewrite);
    }

    // Bibliography selections use repeated \\m switches rather than a leading source argument.
    internal static string RewriteBibliographyTags(string instruction, Func<string, string> rewrite)
    {
        var tokens = TokenizeWithSpans(instruction).ToArray();
        var tags = new List<(string Value, int Start, int Length)>();
        for (var i = 0; i < tokens.Length; i += 2)
        {
            var option = tokens[i].Value;
            if (option.Length != 2 || option[0] != '\\' || i + 1 >= tokens.Length
                || tokens[i + 1].Value.StartsWith('\\'))
                return instruction;
            var value = tokens[i + 1].Value;
            if (char.ToLowerInvariant(option[1]) == 'm' && !string.IsNullOrWhiteSpace(value))
                tags.Add(tokens[i + 1]);
            else if (char.ToLowerInvariant(option[1]) == 'l' && int.TryParse(value, out _))
                continue;
            else if (option[1] == '*' && (value.Equals("MERGEFORMAT", StringComparison.OrdinalIgnoreCase)
                || value.Equals("CHARFORMAT", StringComparison.OrdinalIgnoreCase)))
                continue;
            else
                return instruction;
        }

        return RewriteFieldTags(instruction, tags, rewrite);
    }

    private static string RewriteFieldTags(string instruction, List<(string Value, int Start, int Length)> tags,
        Func<string, string> rewrite)
    {
        var replacements = tags.Select(tag => (Tag: tag, Value: rewrite(tag.Value))).ToArray();
        var result = new System.Text.StringBuilder(instruction);
        foreach (var (tag, value) in replacements.Reverse())
        {
            if (value == tag.Value)
                continue;
            var quoted = value.Any(char.IsWhiteSpace) || value.Contains('"', StringComparison.Ordinal);
            var serialized = quoted ? "\"" + value.Replace("\"", "\\\"", StringComparison.Ordinal) + "\"" : value;
            result.Remove(tag.Start, tag.Length).Insert(tag.Start, serialized);
        }
        return result.ToString();
    }

    // Splits a field instruction into whitespace-separated tokens, skipping the leading keyword, honouring
    // double-quoted spans (so a quoted argument with spaces stays one token) and splitting a "\x" switch
    // letter from a following value. The leading keyword is dropped so callers see only argument/switches.
    private static IEnumerable<string> Tokenize(string instruction) =>
        TokenizeWithSpans(instruction).Select(token => token.Value);

    internal static IEnumerable<(string Value, int Start, int Length)> TokenizeWithSpans(string instruction)
    {
        var text = instruction;
        var i = 0;
        var first = true;
        while (i < text.Length)
        {
            while (i < text.Length && char.IsWhiteSpace(text[i]))
                i++;
            if (i >= text.Length)
                yield break;

            var tokenStart = i;
            string token;
            if (text[i] == '"')
            {
                var value = new System.Text.StringBuilder();
                i++;
                while (i < text.Length)
                {
                    if (text[i] == '\\' && i + 1 < text.Length)
                    {
                        value.Append(text[i + 1]);
                        i += 2;
                        continue;
                    }

                    if (text[i] == '"')
                    {
                        i++;
                        break;
                    }

                    value.Append(text[i]);
                    i++;
                }

                token = value.ToString();
            }
            else
            {
                var start = i;
                while (i < text.Length && !char.IsWhiteSpace(text[i]) && text[i] != '"')
                    i++;
                token = text[start..i];
            }

            if (first)
            {
                first = false; // drop the leading keyword (REF/PAGEREF/SEQ/…)
                continue;
            }
            yield return (token, tokenStart, i - tokenStart);
        }
    }
}
