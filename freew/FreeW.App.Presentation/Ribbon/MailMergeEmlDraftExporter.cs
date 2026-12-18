using System.Net.Mail;
using FreeW.Core.IO;
using FreeW.Core.Model;
using MimeKit;

namespace FreeW.App.Presentation.Ribbon;

public sealed record MailMergeEmlExportResult(IReadOnlyList<string> Files, IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings, bool Cancelled = false)
{
    public bool Success => !Cancelled && Errors.Count == 0 && Files.Count > 0;
}

public sealed record MailMergeEmlExportRequest(TextDocument Template, MergeData Data, MailMergeEmailDeliveryIntent Intent, string Directory, FieldMapping Mapping, IReadOnlyList<int>? RecordNumbers)
{
    public Task<MailMergeEmlExportResult> ExecuteAsync(CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            try
            {
                var plan = MailMerge.CreateEmailDeliveryPlan(Data, Intent, cancellationToken);
                return MailMergeEmlDraftExporter.Export(Template, Data, plan, Directory, cancellationToken, Mapping, RecordNumbers);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return new MailMergeEmlExportResult([], [], [], Cancelled: true);
            }
        }, CancellationToken.None);
}

/// <summary>Creates unsent, portable MIME drafts. It never invokes a mail client or sends mail.</summary>
public static class MailMergeEmlDraftExporter
{
    internal static void EnsureSnapshotSupported(TextDocument template)
    {
        static bool Hidden(RunFormatting formatting) => formatting.Hidden || formatting.WebHidden;
        if (Hidden(template.DefaultRun) || template.Styles.Values.Any(style => Hidden(style.Run)))
            throw new InvalidOperationException("Hidden text in document defaults or styles is not supported in draft export.");
        // Conditional table formatting can live exclusively in the preserved XML, not style.Run.
        if (template.Styles.Values.Any(style => style.PreservedTableStyleXml is not null))
            throw new InvalidOperationException("Preserved table-style XML cannot be safely inspected for hidden text.");

        foreach (var section in template.Sections)
        {
            var hf = section.HeadersFooters;
            if (new[] { hf.Header, hf.Footer, hf.EvenHeader, hf.EvenFooter, hf.FirstHeader, hf.FirstFooter }
                .Any(item => item?.Table is not null))
                throw new InvalidOperationException("Header/footer layout tables cannot be preserved by draft export.");
        }

        var options = TextDocumentStoryTraversalOptions.IncludeShapeTextBoxes
            | TextDocumentStoryTraversalOptions.IncludeTextBoxes | TextDocumentStoryTraversalOptions.IncludeNestedTables;
        foreach (var run in TextDocumentStoryTraversal.EnumerateParagraphs(template, TextDocumentStorySubset.All, options)
                     .SelectMany(paragraph => paragraph.Runs))
        {
            if (Hidden(run.Formatting))
                throw new InvalidOperationException("Hidden text is not supported in draft export.");
            if (run.EmbeddedObject is not null || run.PreservedDrawing is not null || run.PreservedDrawingPreview is not null
                || run.DrawingGroup is not null || run.Shape is not null || run.Chart is not null || run.SmartArt is not null
                || run.WordArt is not null || run.Equation is not null || run.Ruby is not null || run.Control is not null
                || run.SubDocument is not null || run.TableFormula is not null || run.Citation is not null || run.CrossReference is not null)
                throw new InvalidOperationException("This template contains an opaque or unsupported object. Review it before exporting.");
            if (run.Image is { } image && (image.LinkedImageTarget is not null || image.ResolvedLinkedImageBytes is not null
                || image.NativeArtisticSourceBytes is not null || image.HasCrop))
                throw new InvalidOperationException("Linked, cropped or source-preserving images are not supported in draft export.");
            if (run.Image is { Format: not ImageFormat.Png })
                throw new InvalidOperationException("Only supported PNG images can be safely sanitized for draft export.");
            if (run.HyperlinkTooltip is not null || run.HyperlinkUrl is { } link &&
                (!Uri.TryCreate(link, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http" or "mailto")))
                throw new InvalidOperationException("Local or unsupported link metadata is not supported in draft export.");
            if (run.FieldKind != RunFieldKind.None)
                throw new InvalidOperationException("This field is not supported in draft export.");
            if (run.ComplexField is { } field)
            {
                // Only a plain merge field is recomputed from this recipient. Never trust a cached
                // result from an unknown field, including nested fields and switches.
                if (field.Keyword != "MERGEFIELD" || field.NestedFields?.Count > 0 || field.FormField is not null
                    || !System.Text.RegularExpressions.Regex.IsMatch(field.Instruction,
                        @"\A\s*MERGEFIELD\s+(?:""[^""\\\r\n]+""|[^\s\\""\r\n]+)\s*\z",
                        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant))
                    throw new InvalidOperationException("This field is not supported in draft export; cached results cannot be trusted.");
            }
        }
    }

    private static void PrepareSafeTemplate(TextDocument template, bool attachment)
    {
        // Verbatim package parts and unmodelled XML can contain private data or revision markup.
        // Do not silently drop them (which could also destroy document content).
        if (attachment && (template.Preserved.Parts.Count != 0 || template.Preserved.WebExtensions is not null
            || template.Preserved.OriginalSettings is not null || template.Preserved.OriginalNumbering is not null
            || template.Sources.Count != 0))
            throw new InvalidOperationException("This attachment contains preserved package or bibliography data that cannot be safely sanitized. Export a reviewed copy instead.");

        var options = TextDocumentStoryTraversalOptions.IncludeShapeTextBoxes
            | TextDocumentStoryTraversalOptions.IncludeTextBoxes
            | TextDocumentStoryTraversalOptions.IncludeNestedTables;
        foreach (var paragraph in TextDocumentStoryTraversal.EnumerateParagraphs(template, TextDocumentStorySubset.All, options))
        {
            // AcceptAll does not resolve nested revision wrappers or drawing-group revisions.
            if (paragraph.Runs.Any(run => run.NestedRevision is not null || run.DrawingGroup is not null))
                throw new InvalidOperationException("This template contains nested revisions or grouped drawings that cannot be safely sanitized.");
            if (paragraph.SpanningFieldStart is not null || paragraph.SpanningFieldOwner is not null)
                throw new InvalidOperationException("Spanning fields are not supported in draft export.");
        }
        DocumentInspector.RemoveComments(template);
        DocumentInspector.RemoveRevisions(template); // Accept visible insertions; remove deletions.
        DocumentInspector.PruneOrphanedNoteAndCommentAnchors(template);
        DocumentInspector.RemoveProperties(template);
        template.Preserved.OriginalCoreProperties = null;
        template.Preserved.OriginalCustomProperties = null;
        template.RemovePersonalInformation = true;
        template.TrackRevisions = false;
        if (TrackChanges.HasRevisions(template))
            throw new InvalidOperationException("The template contains revisions that could not be resolved safely.");

        foreach (var paragraph in TextDocumentStoryTraversal.EnumerateParagraphs(template, TextDocumentStorySubset.All, options))
        {
            if (attachment && paragraph.BlockCustomXml is not null)
                throw new InvalidOperationException("This attachment contains custom XML that cannot be safely sanitized.");
            foreach (var run in paragraph.Runs)
            {
                if (run.Image is { } image)
                {
                    var sanitized = image.CloneWithBytes(MailMergeDraftPng.Sanitize(image.Bytes));
                    sanitized.AltText = null;
                    run.Image = sanitized;
                }
                // The merge engine advances after the record, not at the field position. Prompt
                // fields (including \\o and nested fields) must never use cached answers.
                if (new[] { "NEXT", "NEXTIF", "ASK", "FILLIN" }.Any(k => run.ComplexField?.ContainsKeyword(k) == true))
                    throw new InvalidOperationException("NEXT/NEXTIF and interactive ASK/FILLIN fields are not supported in draft export.");
                if ((run.FieldKind != RunFieldKind.None && run.FieldKind != RunFieldKind.PageNumber
                    && run.FieldKind != RunFieldKind.NumPages)
                    || new[] { "AUTHOR", "LASTSAVEDBY", "LASTAUTHOR", "DOCPROPERTY", "COMMENTS" }
                        .Any(k => run.ComplexField?.ContainsKeyword(k) == true))
                    throw new InvalidOperationException("Document-property fields cannot be safely exported from cached values.");
            }

            // Text placeholders can span runs, so inspect the combined paragraph text as well.
            var text = string.Concat(paragraph.Runs.Select(run => run.Text));
            var offset = 0;
            while (offset < text.Length)
            {
                var open = text.IndexOf(MailMerge.FieldOpen, offset);
                if (open < 0) break;
                var close = text.IndexOf(MailMerge.FieldClose, open + 1);
                if (close < 0) break;
                var instruction = text[(open + 1)..close].Trim();
                offset = close + 1;
                if (instruction.Equals(MailMerge.NextRecordField, StringComparison.OrdinalIgnoreCase)
                    || new[] { "ASK", "FILLIN", "NEXT", "NEXTIF" }.Contains(instruction, StringComparer.OrdinalIgnoreCase)
                    || new[] { "Next Record If ", "Ask ", "Fill-in ", "ASK ", "FILLIN ", "NEXT ", "NEXTIF " }
                        .Any(prefix => instruction.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidOperationException("NEXT/NEXTIF and interactive ASK/FILLIN fields are not supported in draft export.");
            }
        }
    }

    public static MailMergeEmlExportResult Export(
        TextDocument template, MergeData data, MailMergeEmailDeliveryPlan plan, string directory,
        CancellationToken cancellationToken = default,
        FieldMapping? mapping = null, IReadOnlyList<int>? recordNumbers = null)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(plan);
        var files = new List<string>();
        var errors = plan.Errors.ToList();
        var warnings = plan.Warnings.ToList();
        if (errors.Count != 0)
            return new(files, errors, warnings);
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            errors.Add("Select an existing folder for the unsent drafts.");
            return new(files, errors, warnings);
        }
        var subject = plan.Intent.Subject;
        if (subject.Any(char.IsControl))
        {
            errors.Add("The subject contains control characters.");
            return new(files, errors, warnings);
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (recordNumbers is not null && recordNumbers.Count != data.Count)
                throw new InvalidOperationException("The original recipient numbers do not match the recipient list.");
            // Work only on a detached copy. Reject unsupported field order and opaque package data
            // before creating any files, rather than exporting cached or private content.
            EnsureSnapshotSupported(template);
            var safeTemplate = MailMerge.SnapshotTemplate(template);
            PrepareSafeTemplate(safeTemplate, plan.Intent.OutputFormat == MailMergeEmailOutputFormat.Attachment);
            var state = new MergeState { RecordPromptResolver = (_, _) => null };
            var deliverable = plan.DeliverableRecordIndexes.ToHashSet();
            for (var cursor = 0; cursor < plan.RecordIndexes.Count; cursor++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var index = plan.RecordIndexes[cursor];
                var row = mapping is null ? data.Rows[index] : MailMergeSession.AugmentRow(data.Rows[index], mapping);
                // SET/REF values belong to this recipient, including when a conditional SET did not run.
                state.Bookmarks.Clear();
                state.SkippedIndices.Clear();
                state.SequenceNumber++;
                var merged = MailMerge.MergeRecordWithRules(safeTemplate, row, state, recordNumbers?[index] ?? index + 1);
                if (state.CancelRequested)
                {
                    throw new InvalidOperationException("This template requires interactive merge answers; draft export was stopped.");
                }
                if (state.SkipRecordRequested)
                {
                    state.SequenceNumber--;
                    continue;
                }
                if (state.AdvanceRecordRequested)
                    throw new InvalidOperationException("This template requested an unsupported record advance.");
                if (!deliverable.Contains(index))
                    continue;
                var address = row.FirstOrDefault(pair => pair.Key.Equals(
                    plan.Intent.RecipientAddressField, StringComparison.OrdinalIgnoreCase)).Value?.Trim();
                if (string.IsNullOrEmpty(address) || address.Any(char.IsControl)
                    || !MailAddress.TryCreate(address, out var parsed)
                    || !parsed.Address.Equals(address, StringComparison.OrdinalIgnoreCase)
                    || address.Any(c => c > 127))
                {
                    warnings.Add($"Record {index + 1} has an invalid or unsupported e-mail address.");
                    continue;
                }

                using var payload = new MemoryStream();
                var attachment = plan.Intent.OutputFormat == MailMergeEmailOutputFormat.Attachment;
                var html = !attachment && plan.Intent.BodyFormat == MailMergeEmailBodyFormat.Html;
                if (attachment)
                    new DocxFileAdapter().Save(merged, payload);

                cancellationToken.ThrowIfCancellationRequested();
                var mime = BuildDraft(parsed.Address, subject, attachment ? string.Empty : merged.PlainText, html ? merged : null,
                    attachment ? payload.ToArray() : null);
                // CreateNew avoids overwriting existing drafts, including concurrent exports.
                var path = Path.Combine(directory, $"draft-{index + 1:D6}-{Guid.NewGuid():N}.eml");
                using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    files.Add(path);
                    stream.Write(mime);
                }
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (files.Count == 0)
                errors.Add("No drafts could be created for the selected records.");
        }
        catch (OperationCanceledException)
        {
            Cleanup(files, warnings);
            return new(files, errors, warnings, Cancelled: true);
        }
        catch (Exception ex)
        {
            errors.Add($"Could not export drafts: {ex.Message}");
            Cleanup(files, warnings);
        }
        return new(files, errors, warnings);
    }

    private static void Cleanup(List<string> files, List<string> warnings)
    {
        foreach (var file in files.ToArray())
        {
            try { File.Delete(file); files.Remove(file); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
            { warnings.Add($"Could not remove incomplete export {Path.GetFileName(file)}: {cleanup.Message}"); }
        }
    }

    private static byte[] BuildDraft(string address, string subject, string text, TextDocument? html, byte[]? attachment)
    {
        using var message = new MimeMessage();
        message.Headers.Add("X-Unsent", "1");
        message.To.Add(MailboxAddress.Parse(address));
        message.Subject = subject;
        if (html is not null)
            message.Body = new MultipartAlternative { new TextPart("plain") { Text = text }, MhtmlFileAdapter.CreateHtmlBody(html) };
        else
        {
            var body = new BodyBuilder { TextBody = text };
            if (attachment is not null)
                body.Attachments.Add("document.docx", attachment,
                    ContentType.Parse("application/vnd.openxmlformats-officedocument.wordprocessingml.document"));
            message.Body = body.ToMessageBody();
        }
        using var stream = new MemoryStream();
        var options = FormatOptions.Default.Clone();
        options.NewLineFormat = NewLineFormat.Dos;
        message.WriteTo(options, stream);
        return stream.ToArray();
    }
}
