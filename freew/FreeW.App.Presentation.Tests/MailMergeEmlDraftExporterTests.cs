using Free.Shared.IO;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.IO;
using MimeKit;

namespace FreeW.App.Presentation.Tests;

public sealed class MailMergeEmlDraftExporterTests : IDisposable
{
    private readonly TestTemporaryDirectory _directory = new(nameof(MailMergeEmlDraftExporterTests));

    public void Dispose() => _directory.Dispose();

    [Theory]
    [InlineData(MailMergeEmailOutputFormat.MessageBody)]
    [InlineData(MailMergeEmailOutputFormat.Attachment)]
    public void Export_CreatesUnsentRecipientSpecificMime(MailMergeEmailOutputFormat format)
    {
        var template = TextDocument.CreateEmpty();
        template.Blocks.Clear();
        var paragraph = new Paragraph("Hello «Name»");
        paragraph.Runs[0].Formatting = paragraph.Runs[0].Formatting with { Bold = true };
        template.Blocks.Add(paragraph);
        var data = new MergeData(["Name", "Email"], [["Ada", "ada@example.test"], ["Grace", "grace@example.test"]]);
        var intent = new MailMergeEmailDeliveryIntent("Email", "Résumé", format, MailMergeEmailBodyFormat.Html,
            MailMergeEmailRecordScope.SelectedRecords, 0, [1]);
        var result = MailMergeEmlDraftExporter.Export(template, data, MailMerge.CreateEmailDeliveryPlan(data, intent), _directory.Path);

        result.Success.Should().BeTrue();
        using var stream = File.OpenRead(result.Files.Should().ContainSingle().Subject);
        using var message = MimeMessage.Load(stream);
        message.Headers["X-Unsent"].Should().Be("1");
        message.To.Mailboxes.Single().Address.Should().Be("grace@example.test");
        message.Subject.Should().Be("Résumé");
        message.HtmlBody.Should().Contain("<strong>").And.Contain("Grace");
        if (format == MailMergeEmailOutputFormat.MessageBody)
        {
            message.HtmlBody.Should().NotContain("Ada");
            message.Attachments.Should().BeEmpty();
        }
        else
        {
            var part = message.Attachments.OfType<MimePart>().Should().ContainSingle().Subject;
            part.FileName.Should().Be("document.docx");
            using var docx = new MemoryStream();
            part.Content.DecodeTo(docx);
            docx.Position = 0;
            new DocxFileAdapter().Load(docx).PlainText.Should().Contain("Hello Grace");
        }
    }

    [Fact]
    public void Export_RejectsHeaderInjectionWithoutWritingFiles()
    {
        var data = new MergeData(["Email"], [["ada@example.test"]]);
        var intent = new MailMergeEmailDeliveryIntent("Email", "Hello\r\nBcc: other@example.test",
            MailMergeEmailOutputFormat.MessageBody, MailMergeEmailBodyFormat.Html, MailMergeEmailRecordScope.AllRecords);
        var result = MailMergeEmlDraftExporter.Export(TextDocument.CreateEmpty(), data,
            MailMerge.CreateEmailDeliveryPlan(data, intent), _directory.Path);
        result.Success.Should().BeFalse();
        result.Errors.Should().NotBeEmpty();
        Directory.GetFiles(_directory.Path).Should().BeEmpty();
    }
}
