using Free.Shared.IO;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.IO;
using FreeW.Core.Model;
using MimeKit;
using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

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
            (part.Content ?? throw new InvalidDataException("Missing attachment content.")).DecodeTo(docx);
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
        using var last = MimeMessage.Load(result.Files[2]);
        first.To.Mailboxes.Single().Address.Should().Be("first@example.test");
        first.TextBody.Should().Contain("3:1 First");
        using var middle = MimeMessage.Load(result.Files[1]);
        middle.TextBody.Should().Contain("4:2 Consumed");
        last.To.Mailboxes.Single().Address.Should().Be("last@example.test");
        last.TextBody.Should().Contain("5:3 Last");
        result.Files.Should().HaveCount(3);
    }

    [Theory]
    [InlineData("NEXT")]
    [InlineData("NEXTIF Type = \"Advance\"")]
    [InlineData("ASK Manager \"Manager?\" \\o")]
    [InlineData("FILLIN \"Question?\" \\o")]
    public void Export_RejectsUnsupportedNativeFieldsBeforeWriting(string instruction)
    {
        var template = TextDocument.CreateEmpty();
        template.Blocks.Clear();
        var paragraph = new Paragraph("«Name» ");
        paragraph.Runs.Add(Run.ComplexFieldRun(instruction, "cached"));
        paragraph.Runs.Add(new Run(" «Name»"));
        template.Blocks.Add(paragraph);
        var data = new MergeData(["Email"], [["first@example.test"], ["last@example.test"]]);
        var intent = new MailMergeEmailDeliveryIntent("Email", "Report", MailMergeEmailOutputFormat.MessageBody,
            MailMergeEmailBodyFormat.PlainText, MailMergeEmailRecordScope.AllRecords);
        var result = MailMergeEmlDraftExporter.Export(template, data, MailMerge.CreateEmailDeliveryPlan(data, intent),
            _directory.Path);
        result.Errors.Should().ContainSingle().Which.Should().Contain("not supported");
        Directory.GetFiles(_directory.Path).Should().BeEmpty();
    }

    [Theory]
    [InlineData("Next Record")]
    [InlineData("Next Record If Type = Advance")]
    [InlineData("Ask Manager Question")]
    [InlineData("Fill-in Question")]
    public void Export_RejectsSplitTextDirectives(string instruction)
    {
        var template = TextDocument.CreateEmpty();
        template.Blocks.Clear();
        template.Blocks.Add(new Paragraph { Runs = { new Run("«" + instruction[..2]), new Run(instruction[2..] + "»") } });
        var data = new MergeData(["Email"], [["ada@example.test"]]);
        var intent = new MailMergeEmailDeliveryIntent("Email", "Report", MailMergeEmailOutputFormat.MessageBody,
            MailMergeEmailBodyFormat.PlainText, MailMergeEmailRecordScope.AllRecords);
        MailMergeEmlDraftExporter.Export(template, data, MailMerge.CreateEmailDeliveryPlan(data, intent), _directory.Path)
            .Errors.Should().ContainSingle();
        Directory.GetFiles(_directory.Path).Should().BeEmpty();
    }

    [Fact]
    public void Export_HtmlUsesRelatedCidImages()
    {
        var template = TextDocument.CreateEmpty();
        template.Blocks.Clear();
        var paragraph = new Paragraph("Hello «Name»");
        paragraph.Runs.Add(Run.FromImage(new InlineImage(CreatePng(), 24, 18, ImageFormat.Png)));
        template.Blocks.Add(paragraph);
        var data = new MergeData(["Name", "Email"], [["Ada", "ada@example.test"]]);
        var intent = new MailMergeEmailDeliveryIntent("Email", "Report", MailMergeEmailOutputFormat.MessageBody,
            MailMergeEmailBodyFormat.Html, MailMergeEmailRecordScope.AllRecords);
        var result = MailMergeEmlDraftExporter.Export(template, data, MailMerge.CreateEmailDeliveryPlan(data, intent), _directory.Path);
        using var message = MimeMessage.Load(result.Files.Should().ContainSingle().Subject);
        var image = message.BodyParts.OfType<MimePart>().Single(part => part.ContentId is not null);
        message.HtmlBody.Should().Contain("cid:" + image.ContentId).And.NotContain("data:image");
        using var bytes = new MemoryStream();
        (image.Content ?? throw new InvalidDataException("Missing image content.")).DecodeTo(bytes);
        bytes.ToArray().Take(8).Should().Equal(137, 80, 78, 71, 13, 10, 26, 10);
    }

    [Theory]
    [InlineData(MailMergeEmailOutputFormat.MessageBody)]
    [InlineData(MailMergeEmailOutputFormat.Attachment)]
    public void Export_StripsPngTextMetadataFromEveryOutput(MailMergeEmailOutputFormat format)
    {
        var template = TextDocument.CreateEmpty();
        template.Blocks.Clear();
        var paragraph = new Paragraph("Hello «Name»");
        var sourceImage = new InlineImage(CreatePng(("tEXt", Encoding.ASCII.GetBytes("Author\0PrivateGPS"))), 20, 20)
            { AltText = "PrivateAltText" };
        paragraph.Runs.Add(Run.FromImage(sourceImage));
        template.Blocks.Add(paragraph);
        var data = new MergeData(["Name", "Email"], [["Ada", "ada@example.test"]]);
        var intent = new MailMergeEmailDeliveryIntent("Email", "Report", format,
            MailMergeEmailBodyFormat.Html, MailMergeEmailRecordScope.AllRecords);
        var result = MailMergeEmlDraftExporter.Export(template, data, MailMerge.CreateEmailDeliveryPlan(data, intent), _directory.Path);
        result.Success.Should().BeTrue();
        using var message = MimeMessage.Load(result.Files.Should().ContainSingle().Subject);
        using var payload = new MemoryStream();
        if (format == MailMergeEmailOutputFormat.Attachment)
        {
            (message.Attachments.OfType<MimePart>().Single().Content ?? throw new InvalidDataException("Missing attachment content.")).DecodeTo(payload);
            payload.Position = 0;
            using var archive = new ZipArchive(payload, ZipArchiveMode.Read);
            using (var document = new StreamReader(archive.GetEntry("word/document.xml")!.Open()))
                document.ReadToEnd().Should().NotContain("PrivateAltText");
            using var image = archive.Entries.Single(e => e.FullName.StartsWith("word/media/", StringComparison.Ordinal)).Open();
            using var bytes = new MemoryStream();
            image.CopyTo(bytes);
            Encoding.ASCII.GetString(bytes.ToArray()).Should().NotContain("PrivateGPS").And.NotContain("tEXt");
        }
        else
        {
            message.HtmlBody.Should().NotContain("PrivateAltText");
            (message.BodyParts.OfType<MimePart>().Single(p => p.ContentId is not null).Content ?? throw new InvalidDataException("Missing image content.")).DecodeTo(payload);
            Encoding.ASCII.GetString(payload.ToArray()).Should().NotContain("PrivateGPS").And.NotContain("tEXt");
        }
        sourceImage.AltText.Should().Be("PrivateAltText");
    }

    [Fact]
    public void Export_ClearsTransparentColorsAfterReversingRowFilters()
    {
        // Two RGBA rows, using Sub and Up filters. The second row depends on the original
        // (including transparent) colors in the first row.
        var png = CreatePngWithScanlines(
            [0, 0, 0, 2, 0, 0, 0, 2, 8, 6, 0, 0, 0],
            [1, 90, 80, 70, 0, 176, 196, 216, 255, 2, 167, 178, 189, 255, 30, 30, 30, 1]);
        var template = TextDocument.CreateEmpty();
        template.Blocks.Clear();
        template.Blocks.Add(new Paragraph { Runs = { Run.FromImage(new InlineImage(png, 20, 20)) } });
        var data = new MergeData(["Email"], [["ada@example.test"]]);
        var intent = new MailMergeEmailDeliveryIntent("Email", "Report", MailMergeEmailOutputFormat.MessageBody,
            MailMergeEmailBodyFormat.Html, MailMergeEmailRecordScope.AllRecords);
        var result = MailMergeEmlDraftExporter.Export(template, data, MailMerge.CreateEmailDeliveryPlan(data, intent), _directory.Path);
        result.Success.Should().BeTrue();
        using var message = MimeMessage.Load(result.Files.Should().ContainSingle().Subject);
        using var image = new MemoryStream();
        (message.BodyParts.OfType<MimePart>().Single(p => p.ContentId is not null).Content ?? throw new InvalidDataException("Missing image content.")).DecodeTo(image);
        var bytes = image.ToArray();
        using var compressed = new MemoryStream();
        for (var offset = 8; offset < bytes.Length;)
        {
            var length = (int)BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(offset, 4));
            if (Encoding.ASCII.GetString(bytes, offset + 4, 4) == "IDAT")
                compressed.Write(bytes, offset + 8, length);
            offset += length + 12;
        }
        compressed.Position = 0;
        using var inflater = new ZLibStream(compressed, CompressionMode.Decompress);
        using var pixels = new MemoryStream();
        inflater.CopyTo(pixels);
        pixels.ToArray().Should().Equal(
            0, 0, 0, 0, 0, 10, 20, 30, 255,
            0, 1, 2, 3, 255, 0, 0, 0, 0);
    }

    [Theory]
    [InlineData("eXIf")]
    [InlineData("iCCP")]
    [InlineData("acTL")]
    public void Export_RejectsImagesWhoseMetadataCouldAffectRendering(string chunk)
    {
        var template = TextDocument.CreateEmpty();
        template.Blocks.Clear();
        template.Blocks.Add(new Paragraph { Runs = { Run.FromImage(new InlineImage(CreatePng((chunk, [1, 2, 3])), 20, 20)) } });
        var data = new MergeData(["Email"], [["ada@example.test"]]);
        var intent = new MailMergeEmailDeliveryIntent("Email", "Report", MailMergeEmailOutputFormat.Attachment,
            MailMergeEmailBodyFormat.Html, MailMergeEmailRecordScope.AllRecords);
        MailMergeEmlDraftExporter.Export(template, data, MailMerge.CreateEmailDeliveryPlan(data, intent), _directory.Path)
            .Errors.Should().ContainSingle();
        Directory.GetFiles(_directory.Path).Should().BeEmpty();
    }

    [Fact]
    public void Export_RejectsPreservedConditionalTableStyleXml()
    {
        var template = TextDocument.CreateEmpty();
        template.Styles["SecretTable"] = new DocumentStyle
        {
            Id = "SecretTable", Name = "SecretTable", Type = StyleType.Table,
            PreservedTableStyleXml = "<w:style xmlns:w='http://schemas.openxmlformats.org/wordprocessingml/2006/main' w:type='table'><w:tblStylePr w:type='firstRow'><w:rPr><w:vanish/></w:rPr></w:tblStylePr></w:style>"
        };
        var data = new MergeData(["Email"], [["ada@example.test"]]);
        var intent = new MailMergeEmailDeliveryIntent("Email", "Report", MailMergeEmailOutputFormat.MessageBody,
            MailMergeEmailBodyFormat.PlainText, MailMergeEmailRecordScope.AllRecords);
        MailMergeEmlDraftExporter.Export(template, data, MailMerge.CreateEmailDeliveryPlan(data, intent), _directory.Path)
            .Errors.Should().ContainSingle().Which.Should().Contain("table-style XML");
        Directory.GetFiles(_directory.Path).Should().BeEmpty();
    }

    private static byte[] CreatePng(params (string Type, byte[] Data)[] metadata) =>
        CreatePngWithScanlines([0, 0, 0, 1, 0, 0, 0, 1, 8, 6, 0, 0, 0], [0, 20, 40, 60, 255], metadata);

    private static byte[] CreatePngWithScanlines(byte[] header, byte[] scanlines, params (string Type, byte[] Data)[] metadata)
    {
        using var output = new MemoryStream();
        output.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        void Chunk(string type, byte[] data)
        {
            var name = Encoding.ASCII.GetBytes(type);
            Span<byte> number = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(number, (uint)data.Length);
            output.Write(number);
            output.Write(name);
            output.Write(data);
            uint crc = uint.MaxValue;
            foreach (var b in name.Concat(data))
            {
                crc ^= b;
                for (var i = 0; i < 8; i++) crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0u : 0xedb88320u);
            }
            BinaryPrimitives.WriteUInt32BigEndian(number, ~crc);
            output.Write(number);
        }
        Chunk("IHDR", header);
        foreach (var item in metadata) Chunk(item.Type, item.Data);
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
            zlib.Write(scanlines);
        Chunk("IDAT", compressed.ToArray());
        Chunk("IEND", []);
        return output.ToArray();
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
        var output = Path.Combine(_directory.Path, "not-a-folder");
        File.WriteAllText(output, "existing");
        var template = TextDocument.CreateEmpty();
        var data = new MergeData(["Email"], [["first@example.test"], ["last@example.test"]]);
        var intent = new MailMergeEmailDeliveryIntent("Email", "Report", MailMergeEmailOutputFormat.MessageBody,
            MailMergeEmailBodyFormat.PlainText, MailMergeEmailRecordScope.AllRecords);
        var result = MailMergeEmlDraftExporter.Export(template, data, MailMerge.CreateEmailDeliveryPlan(data, intent), output);
        result.Success.Should().BeFalse();
        result.Errors.Should().NotBeEmpty();
        File.ReadAllText(output).Should().Be("existing");
    }

    [Fact]
    public void Export_AttachmentContainsOnlySelectedVisibleContentAndNoReviewMetadata()
    {
        var template = TextDocument.CreateEmpty();
        template.Blocks.Clear();
        template.Properties.Author = "PrivateAuthor";
        template.Properties.LastModifiedBy = "PrivateEditor";
        var paragraph = new Paragraph("Hello «Name» ");
        paragraph.Runs.Add(new Run("Visible insertion") { Revision = RevisionKind.Inserted, RevisionAuthor = "PrivateAuthor" });
        paragraph.Runs.Add(new Run("PrivateDeleted") { Revision = RevisionKind.Deleted, RevisionAuthor = "PrivateEditor" });
        paragraph.Runs.Add(new Run("Reviewed") { CommentId = 1 });
        paragraph.Runs.Add(Run.CommentReference(1));
        template.Blocks.Add(paragraph);
        var comment = new Comment(1, "PrivateComment", "PrivateAuthor");
        comment.AddReply(2, "PrivateReply", "PrivateEditor");
        template.Comments[1] = comment;
        var data = new MergeData(["Name", "Email"], [["Ada", "ada@example.test"], ["Grace", "grace@example.test"]]);
        var intent = new MailMergeEmailDeliveryIntent("Email", "Report", MailMergeEmailOutputFormat.Attachment,
            MailMergeEmailBodyFormat.PlainText, MailMergeEmailRecordScope.CurrentRecord, 1);
        var result = MailMergeEmlDraftExporter.Export(template, data, MailMerge.CreateEmailDeliveryPlan(data, intent), _directory.Path);
        result.Success.Should().BeTrue();
        using var message = MimeMessage.Load(result.Files.Should().ContainSingle().Subject);
        using var docx = new MemoryStream();
        (message.Attachments.OfType<MimePart>().Single().Content ?? throw new InvalidDataException("Missing attachment content.")).DecodeTo(docx);
        docx.Position = 0;
        using var archive = new System.IO.Compression.ZipArchive(docx, System.IO.Compression.ZipArchiveMode.Read);
        foreach (var entry in archive.Entries.Where(e => e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)))
        {
            using var reader = new StreamReader(entry.Open());
            var xml = reader.ReadToEnd();
            xml.Should().NotContain("PrivateAuthor").And.NotContain("PrivateEditor").And.NotContain("PrivateComment")
                .And.NotContain("PrivateReply").And.NotContain("PrivateDeleted").And.NotContain("Ada");
        }
        archive.GetEntry("word/comments.xml").Should().BeNull();
        // The live template is never accepted or scrubbed in place.
        template.Properties.Author.Should().Be("PrivateAuthor");
        template.Comments[1].Replies.Should().HaveCount(1);
        paragraph.Runs.Should().Contain(r => r.Revision == RevisionKind.Deleted);
    }

    [Fact]
    public void Export_RejectsOpaqueAttachmentParts()
    {
        var template = TextDocument.CreateEmpty();
        template.Preserved.OriginalCustomProperties = new System.Xml.Linq.XElement("custom");
        template.Preserved.OriginalSettings = new System.Xml.Linq.XElement("settings");
        var data = new MergeData(["Email"], [["ada@example.test"]]);
        var intent = new MailMergeEmailDeliveryIntent("Email", "Report", MailMergeEmailOutputFormat.Attachment,
            MailMergeEmailBodyFormat.PlainText, MailMergeEmailRecordScope.AllRecords);
        MailMergeEmlDraftExporter.Export(template, data, MailMerge.CreateEmailDeliveryPlan(data, intent), _directory.Path)
            .Errors.Should().ContainSingle().Which.Should().Contain("cannot be safely sanitized");
        Directory.GetFiles(_directory.Path).Should().BeEmpty();
    }

    [Fact]
    public async Task Prepare_LargeListRetainsImmutableDataAndCapturesMappingWithoutAugmentingRows()
    {
        var data = new MergeData(["FirstName", "Email"], Enumerable.Range(0, 100_000)
            .Select(i => (IReadOnlyList<string>)new[] { $"Name{i}", $"person{i}@example.test" }));
        var workflow = new MailMergeSessionWorkflow();
        workflow.Session.Load(data);
        workflow.Session.Mapping![FieldRole.FirstName] = "FirstName";
        var template = TextDocument.CreateEmpty();
        template.Blocks.Clear();
        template.Blocks.Add(new Paragraph("«GreetingLine»"));
        var intent = new MailMergeEmailDeliveryIntent("Email", "Report", MailMergeEmailOutputFormat.MessageBody,
            MailMergeEmailBodyFormat.PlainText, MailMergeEmailRecordScope.SelectedRecords, 0, [99999]);
        var request = workflow.PrepareEmailDraftExport(template, intent, _directory.Path);
        request.Data.Should().BeSameAs(data);
        data.Rows[99999].Should().NotContainKey("GreetingLine");
        workflow.Session.Mapping![FieldRole.FirstName] = null;
        workflow.Session.Clear();
        var result = await request.ExecuteAsync(CancellationToken.None);
        result.Success.Should().BeTrue();
        using var message = MimeMessage.Load(result.Files.Should().ContainSingle().Subject);
        message.To.Mailboxes.Single().Address.Should().Be("person99999@example.test");
        message.TextBody.Should().Contain("Dear Name99999,");
    }

    [Fact]
    public void Export_UsesOriginalRecordNumbersAfterFiltering()
    {
        var template = TextDocument.CreateEmpty();
        template.Blocks.Clear();
        template.Blocks.Add(new Paragraph("«Merge Record #» / «Merge Sequence #» / «Name»"));
        var data = new MergeData(["Name", "Email"], [["Grace", "grace@example.test"], ["Ada", "ada@example.test"]]);
        var intent = new MailMergeEmailDeliveryIntent("Email", "Report", MailMergeEmailOutputFormat.MessageBody,
            MailMergeEmailBodyFormat.PlainText, MailMergeEmailRecordScope.AllRecords);
        var result = MailMergeEmlDraftExporter.Export(template, data, MailMerge.CreateEmailDeliveryPlan(data, intent),
            _directory.Path, recordNumbers: [8, 3]);
        result.Success.Should().BeTrue();
        using var first = MimeMessage.Load(result.Files[0]);
        using var second = MimeMessage.Load(result.Files[1]);
        first.TextBody.Should().Contain("8 / 1 / Grace");
        second.TextBody.Should().Contain("3 / 2 / Ada");
    }

    [Fact]
    public async Task Prepare_CancelledExportWritesNothing()
    {
        var workflow = new MailMergeSessionWorkflow();
        workflow.Session.Load(new MergeData(["Email"], [["ada@example.test"]]));
        var intent = new MailMergeEmailDeliveryIntent("Email", "Report", MailMergeEmailOutputFormat.MessageBody,
            MailMergeEmailBodyFormat.PlainText, MailMergeEmailRecordScope.AllRecords);
        var request = workflow.PrepareEmailDraftExport(TextDocument.CreateEmpty(), intent, _directory.Path);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var result = await request.ExecuteAsync(cancellation.Token);
        result.Cancelled.Should().BeTrue();
        Directory.GetFiles(_directory.Path).Should().BeEmpty();
    }

    [Theory]
    [InlineData("hidden")]
    [InlineData("web-hidden")]
    [InlineData("style-hidden")]
    [InlineData("default-hidden")]
    [InlineData("embedded")]
    [InlineData("unknown-field")]
    [InlineData("nested-field")]
    [InlineData("linked-image")]
    [InlineData("linked-preview")]
    [InlineData("local-link")]
    [InlineData("cropped-image")]
    public void Export_RejectsHiddenOrOpaqueContentWithoutLeakingPaths(string kind)
    {
        var template = TextDocument.CreateEmpty();
        template.Blocks.Clear();
        var paragraph = new Paragraph("Hello «Name» ");
        var run = new Run("PrivateCachedValue");
        switch (kind)
        {
            case "hidden": run.Formatting = run.Formatting with { Hidden = true }; break;
            case "web-hidden": run.Formatting = run.Formatting with { WebHidden = true }; break;
            case "style-hidden":
                template.Styles["Secret"] = new DocumentStyle { Id = "Secret", Name = "Secret", Run = new RunFormatting { Hidden = true } };
                run.StyleId = "Secret";
                break;
            case "default-hidden": template.DefaultRun = template.DefaultRun with { Hidden = true }; break;
            case "embedded": run.EmbeddedObject = new EmbeddedObject([1, 2, 3], "Excel.Sheet"); break;
            case "unknown-field": run.ComplexField = new ComplexField(" CUSTOMSECRET "); break;
            case "nested-field":
                run.ComplexField = new ComplexField("MERGEFIELD Name", NestedFields:
                    [new NestedComplexField(new ComplexField("AUTHOR"), "", NestedComplexFieldPlacement.Instruction, 0, 0)]);
                break;
            case "linked-image":
                run.Image = new InlineImage([], 20, 20) { LinkedImageTarget = @"C:\Private\secret.png" };
                break;
            case "linked-preview":
                run.Image = new InlineImage([1, 2], 20, 20) { ResolvedLinkedImageBytes = [3, 4] };
                break;
            case "local-link": run.HyperlinkUrl = @"C:\Private\secret.txt"; break;
            case "cropped-image": run.Image = new InlineImage([1, 2], 20, 20) { CropLeft = 0.1 }; break;
        }
        paragraph.Runs.Add(run);
        template.Blocks.Add(paragraph);
        var data = new MergeData(["Name", "Email"], [["Ada", "ada@example.test"]]);
        foreach (var format in new[] { MailMergeEmailOutputFormat.MessageBody, MailMergeEmailOutputFormat.Attachment })
        {
            var intent = new MailMergeEmailDeliveryIntent("Email", "Report", format,
                MailMergeEmailBodyFormat.Html, MailMergeEmailRecordScope.AllRecords);
            var result = MailMergeEmlDraftExporter.Export(template, data, MailMerge.CreateEmailDeliveryPlan(data, intent), _directory.Path);
            result.Errors.Should().ContainSingle().Which.Should().NotContain("Private").And.NotContain("secret.png");
        }
        Directory.GetFiles(_directory.Path).Should().BeEmpty();
    }

    [Fact]
    public void Export_NativeMergeFieldReplacesCachedValueForEachRecipient()
    {
        var template = TextDocument.CreateEmpty();
        template.Blocks.Clear();
        template.Blocks.Add(new Paragraph { Runs = { Run.ComplexFieldRun(" MERGEFIELD Name ", "PrivateCachedValue") } });
        var data = new MergeData(["Name", "Email"], [["Ada", "ada@example.test"], ["Grace", "grace@example.test"]]);
        var intent = new MailMergeEmailDeliveryIntent("Email", "Report", MailMergeEmailOutputFormat.MessageBody,
            MailMergeEmailBodyFormat.PlainText, MailMergeEmailRecordScope.AllRecords);
        var result = MailMergeEmlDraftExporter.Export(template, data, MailMerge.CreateEmailDeliveryPlan(data, intent), _directory.Path);
        result.Success.Should().BeTrue();
        using var first = MimeMessage.Load(result.Files[0]);
        using var second = MimeMessage.Load(result.Files[1]);
        first.TextBody.Should().Contain("Ada").And.NotContain("PrivateCachedValue").And.NotContain("Grace");
        second.TextBody.Should().Contain("Grace").And.NotContain("PrivateCachedValue").And.NotContain("Ada");
    }

    [Fact]
    public void SnapshotTemplate_ClonesPreviewAndAllImageBuffers()
    {
        var template = TextDocument.CreateEmpty();
        template.Blocks.Clear();
        var image = new InlineImage([1, 2], 20, 20) { ResolvedLinkedImageBytes = [3], NativeArtisticSourceBytes = [4] };
        var preview = new InlineImage([5, 6], 30, 30) { ResolvedLinkedImageBytes = [7], NativeArtisticSourceBytes = [8] };
        template.Blocks.Add(new Paragraph { Runs = { new Run("") { Image = image, PreservedDrawingPreview = preview } } });
        var snapshot = MailMerge.SnapshotTemplate(template);
        var copy = ((Paragraph)snapshot.Blocks[0]).Runs[0];
        image.Bytes[0] = 9;
        image.ResolvedLinkedImageBytes![0] = 9;
        image.NativeArtisticSourceBytes![0] = 9;
        preview.Bytes[0] = 9;
        preview.ResolvedLinkedImageBytes![0] = 9;
        preview.NativeArtisticSourceBytes![0] = 9;
        preview.WidthPt = 99;
        var imageCopy = copy.Image!;
        var previewCopy = copy.PreservedDrawingPreview!;
        imageCopy.Bytes.Should().Equal(1, 2);
        imageCopy.ResolvedLinkedImageBytes.Should().Equal(3);
        imageCopy.NativeArtisticSourceBytes.Should().Equal(4);
        previewCopy.Bytes.Should().Equal(5, 6);
        previewCopy.ResolvedLinkedImageBytes.Should().Equal(7);
        previewCopy.NativeArtisticSourceBytes.Should().Equal(8);
        previewCopy.WidthPt.Should().Be(30);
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
