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
        if (format == MailMergeEmailOutputFormat.MessageBody)
        {
            message.HtmlBody.Should().Contain("<strong>").And.Contain("Grace");
            message.HtmlBody.Should().NotContain("Ada");
            message.Attachments.Should().BeEmpty();
        }
        else
        {
            message.TextBody.Should().NotContain("Grace");
            message.HtmlBody.Should().BeNull();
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

    [Fact]
    public void Export_UsesRuleCursorAndAbsoluteAndSequenceNumbersWithinSelection()
    {
        static string Field(string instruction) => $"«{instruction}»";
        var template = TextDocument.CreateEmpty();
        template.Blocks.Clear();
        template.Blocks.Add(new Paragraph(
            Field(MergeRuleEvaluator.BuildSkipRecordIfInstruction("Type", MergeConditionOperator.Equal, "Skip")) +
            Field(MergeRuleEvaluator.BuildNextRecordIfInstruction("Type", MergeConditionOperator.Equal, "Advance")) +
            Field(MailMerge.MergeRecordNumberField) + ":" + Field(MailMerge.MergeSequenceNumberField) + " «Name»"));
        var data = new MergeData(["Name", "Email", "Type"],
            [["Outside", "outside@example.test", ""], ["Skip", "skip@example.test", "Skip"],
             ["First", "first@example.test", "Advance"], ["Consumed", "consumed@example.test", ""],
             ["Last", "last@example.test", ""]]);
        var intent = new MailMergeEmailDeliveryIntent("Email", "Report", MailMergeEmailOutputFormat.MessageBody,
            MailMergeEmailBodyFormat.PlainText, MailMergeEmailRecordScope.SelectedRecords, 0, [1, 2, 3, 4]);
        var result = MailMergeEmlDraftExporter.Export(template, data, MailMerge.CreateEmailDeliveryPlan(data, intent), _directory.Path);
        result.Success.Should().BeTrue();
        using var first = MimeMessage.Load(result.Files[0]);
        using var last = MimeMessage.Load(result.Files[1]);
        first.To.Mailboxes.Single().Address.Should().Be("first@example.test");
        first.TextBody.Should().Contain("3:1 First");
        last.To.Mailboxes.Single().Address.Should().Be("last@example.test");
        last.TextBody.Should().Contain("5:2 Last");
        result.Files.Should().HaveCount(2);
    }

    [Fact]
    public void Export_CancelledPromptRemovesEarlierDrafts()
    {
        var template = TextDocument.CreateEmpty();
        template.Blocks.Clear();
        template.Blocks.Add(new Paragraph { Runs = { Run.ComplexFieldRun(" ASK Manager \"Manager?\" ", "cached") } });
        var data = new MergeData(["Email"], [["first@example.test"], ["last@example.test"]]);
        var intent = new MailMergeEmailDeliveryIntent("Email", "Report", MailMergeEmailOutputFormat.MessageBody,
            MailMergeEmailBodyFormat.PlainText, MailMergeEmailRecordScope.AllRecords);
        var result = MailMergeEmlDraftExporter.Export(template, data, MailMerge.CreateEmailDeliveryPlan(data, intent),
            _directory.Path, promptResolver: (_, index) => index == 2 ? null : "Answer");
        result.Cancelled.Should().BeTrue();
        Directory.GetFiles(_directory.Path).Should().BeEmpty();
    }

    [Fact]
    public void Export_HtmlUsesRelatedCidImages()
    {
        var template = TextDocument.CreateEmpty();
        template.Blocks.Clear();
        var paragraph = new Paragraph("Hello «Name»");
        paragraph.Runs.Add(Run.FromImage(new InlineImage([0x89, 0x50, 0x4E, 0x47, 0], 24, 18, ImageFormat.Png)));
        template.Blocks.Add(paragraph);
        var data = new MergeData(["Name", "Email"], [["Ada", "ada@example.test"]]);
        var intent = new MailMergeEmailDeliveryIntent("Email", "Report", MailMergeEmailOutputFormat.MessageBody,
            MailMergeEmailBodyFormat.Html, MailMergeEmailRecordScope.AllRecords);
        var result = MailMergeEmlDraftExporter.Export(template, data, MailMerge.CreateEmailDeliveryPlan(data, intent), _directory.Path);
        using var message = MimeMessage.Load(result.Files.Should().ContainSingle().Subject);
        var image = message.BodyParts.OfType<MimePart>().Single(part => part.ContentId is not null);
        message.HtmlBody.Should().Contain("cid:" + image.ContentId).And.NotContain("data:image");
        using var bytes = new MemoryStream();
        image.Content.DecodeTo(bytes);
        bytes.ToArray().Should().Equal(0x89, 0x50, 0x4E, 0x47, 0);
    }

    [Fact]
    public void Export_ReportsMissingOutputFolderAndUnsupportedPrompt()
    {
        var data = new MergeData(["Email"], [["ada@example.test"]]);
        var intent = new MailMergeEmailDeliveryIntent("Email", "Report", MailMergeEmailOutputFormat.MessageBody,
            MailMergeEmailBodyFormat.PlainText, MailMergeEmailRecordScope.AllRecords);
        var plan = MailMerge.CreateEmailDeliveryPlan(data, intent);
        var template = TextDocument.CreateEmpty();
        template.Blocks.Clear();
        template.Blocks.Add(new Paragraph { Runs = { Run.ComplexFieldRun(" ASK Manager \"Manager?\" ", "cached") } });
        MailMergeEmlDraftExporter.Export(template, data, plan, Path.Combine(_directory.Path, "missing")).Errors.Should().NotBeEmpty();
        MailMergeEmlDraftExporter.Export(template, data, plan, _directory.Path).Errors.Should().ContainSingle();
        Directory.GetFiles(_directory.Path).Should().BeEmpty();
    }

    [Fact]
    public void Export_ReportsWriteFailureWithoutOverwritingExistingFiles()
    {
        var output = Path.Combine(_directory.Path, "output");
        Directory.CreateDirectory(output);
        var template = TextDocument.CreateEmpty();
        template.Blocks.Clear();
        template.Blocks.Add(new Paragraph { Runs = { Run.ComplexFieldRun(" ASK Manager \"Manager?\" ", "cached") } });
        var data = new MergeData(["Email"], [["first@example.test"], ["last@example.test"]]);
        var intent = new MailMergeEmailDeliveryIntent("Email", "Report", MailMergeEmailOutputFormat.MessageBody,
            MailMergeEmailBodyFormat.PlainText, MailMergeEmailRecordScope.AllRecords);
        var result = MailMergeEmlDraftExporter.Export(template, data, MailMerge.CreateEmailDeliveryPlan(data, intent), output,
            promptResolver: (_, index) =>
            {
                if (index == 2)
                {
                    foreach (var file in Directory.GetFiles(output)) File.Delete(file);
                    Directory.Delete(output);
                    File.WriteAllText(output, "not a directory");
                }
                return "Answer";
            });
        result.Success.Should().BeFalse();
        result.Errors.Should().NotBeEmpty();
        File.ReadAllText(output).Should().Be("not a directory");
    }

    [Fact]
    public void SnapshotTemplate_DoesNotObserveSubsequentEditorChanges()
    {
        var template = TextDocument.CreateEmpty();
        template.Blocks.Clear();
        var paragraph = new Paragraph("Hello «Name»");
        template.Blocks.Add(paragraph);
        var snapshot = MailMerge.SnapshotTemplate(template);
        paragraph.Runs[0].Text = "Changed";
        snapshot.PlainText.Should().Contain("Hello «Name»").And.NotContain("Changed");
    }
}
