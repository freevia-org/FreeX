using System.Net.Mail;
using FreeW.Core.IO;
using FreeW.Core.Model;
using MimeKit;

namespace FreeW.App.Presentation.Ribbon;

public sealed record MailMergeEmlExportResult(IReadOnlyList<string> Files, IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings, bool Cancelled = false)
{
    public bool Success => !Cancelled && Errors.Count == 0 && Files.Count > 0;
}

public sealed record MailMergeEmlExportRequest(TextDocument Template, MergeData Data, MailMergeEmailDeliveryPlan Plan, string Directory)
{
    public Task<MailMergeEmlExportResult> ExecuteAsync(CancellationToken cancellationToken) =>
        Task.Run(() => MailMergeEmlDraftExporter.Export(Template, Data, Plan, Directory, cancellationToken), CancellationToken.None);
}

/// <summary>Creates unsent, portable MIME drafts. It never invokes a mail client or sends mail.</summary>
public static class MailMergeEmlDraftExporter
{
    public static MailMergeEmlExportResult Export(
        TextDocument template, MergeData data, MailMergeEmailDeliveryPlan plan, string directory,
        CancellationToken cancellationToken = default,
        Func<MailMergeInteractivePrompt, int, string?>? promptResolver = null)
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
            // Never reuse cached prompt results as though the user had supplied an answer.
            var state = new MergeState { RecordPromptResolver = promptResolver ?? ((_, _) => null) };
            var deliverable = plan.DeliverableRecordIndexes.ToHashSet();
            for (var cursor = 0; cursor < plan.RecordIndexes.Count; cursor++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var index = plan.RecordIndexes[cursor];
                var row = data.Rows[index];
                state.SequenceNumber++;
                var merged = MailMerge.MergeRecordWithRules(template, row, state, index + 1);
                if (state.CancelRequested)
                {
                    if (promptResolver is null)
                        throw new InvalidOperationException("This template requires interactive merge answers; draft export was stopped.");
                    throw new OperationCanceledException("A merge rule cancelled the export.");
                }
                if (state.SkipRecordRequested)
                {
                    state.SequenceNumber--;
                    if (state.AdvanceRecordRequested)
                        cursor++;
                    continue;
                }
                var advance = state.AdvanceRecordRequested;
                if (advance)
                    cursor++;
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
