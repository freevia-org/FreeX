using System.Net.Mail;
using System.Text;
using FreeW.Core.IO;
using FreeW.Core.Model;
using MimeKit;

namespace FreeW.App.Presentation.Ribbon;

public sealed record MailMergeEmlExportResult(IReadOnlyList<string> Files, IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings)
{
    public bool Success => Errors.Count == 0 && Files.Count > 0;
}

/// <summary>Creates unsent, portable MIME drafts. It never invokes a mail client or sends mail.</summary>
public static class MailMergeEmlDraftExporter
{
    public static MailMergeEmlExportResult Export(
        TextDocument template, MergeData data, MailMergeEmailDeliveryPlan plan, string directory,
        Func<IReadOnlyDictionary<string, string>, IReadOnlyDictionary<string, string>>? projectRow = null)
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
            foreach (var index in plan.DeliverableRecordIndexes)
            {
                var row = data.Rows[index];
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

                var merged = MailMerge.MergeRecord(template, projectRow?.Invoke(row) ?? row);
                using var payload = new MemoryStream();
                using var htmlPayload = new MemoryStream();
                var attachment = plan.Intent.OutputFormat == MailMergeEmailOutputFormat.Attachment;
                var html = plan.Intent.BodyFormat == MailMergeEmailBodyFormat.Html;
                if (attachment)
                    new DocxFileAdapter().Save(merged, payload);
                if (html)
                    new HtmlFileAdapter().Save(merged, htmlPayload);

                var mime = BuildDraft(parsed.Address, subject, merged.PlainText, html ? Encoding.UTF8.GetString(htmlPayload.ToArray()) : null,
                    attachment ? payload.ToArray() : null);
                // CreateNew avoids overwriting existing drafts, including concurrent exports.
                var path = Path.Combine(directory, $"draft-{index + 1:D6}-{Guid.NewGuid():N}.eml");
                using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    files.Add(path);
                    stream.Write(mime);
                }
            }
            if (files.Count == 0)
                errors.Add("No drafts could be created for the selected records.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or FormatException or NotSupportedException)
        {
            errors.Add($"Could not export drafts: {ex.Message}");
            foreach (var file in files.ToArray())
            {
                try { File.Delete(file); files.Remove(file); }
                catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
                { warnings.Add($"Could not remove incomplete export {Path.GetFileName(file)}: {cleanup.Message}"); }
            }
        }
        return new(files, errors, warnings);
    }

    private static byte[] BuildDraft(string address, string subject, string text, string? html, byte[]? attachment)
    {
        using var message = new MimeMessage();
        message.Headers.Add("X-Unsent", "1");
        message.To.Add(MailboxAddress.Parse(address));
        message.Subject = subject;
        var body = new BodyBuilder();
        body.TextBody = text;
        if (html is not null)
            body.HtmlBody = html;
        if (attachment is not null)
            body.Attachments.Add("document.docx", attachment,
                ContentType.Parse("application/vnd.openxmlformats-officedocument.wordprocessingml.document"));
        message.Body = body.ToMessageBody();
        using var stream = new MemoryStream();
        var options = FormatOptions.Default.Clone();
        options.NewLineFormat = NewLineFormat.Dos;
        message.WriteTo(options, stream);
        return stream.ToArray();
    }
}
