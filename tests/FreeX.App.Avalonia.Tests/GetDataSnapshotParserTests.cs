extern alias ProductionAvalonia;

using System;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using FreeX.App.Presentation.Import;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

public sealed class GetDataSnapshotParserTests
{
    private static Task ParseAsync(
        byte[]? xml, string? text, ImportDataOptions options, CancellationToken cancellationToken = default)
    {
        var assembly = typeof(ProductionAvalonia::FreeX.App.Avalonia.MainWindow).Assembly;
        var parser = assembly.GetType("FreeX.App.Avalonia.GetDataSnapshotParser", throwOnError: true)!;
        var method = parser.GetMethod("ParseAsync", BindingFlags.Static | BindingFlags.NonPublic)!;
        return (Task)method.Invoke(null, [xml, text, options, cancellationToken])!;
    }

    private static (Workbook Workbook, IFileAdapter Adapter) Result(Task task)
    {
        var parsed = task.GetType().GetProperty("Result")!.GetValue(task)!;
        var type = parsed.GetType();
        return ((Workbook)type.GetProperty("Workbook")!.GetValue(parsed)!,
            (IFileAdapter)type.GetProperty("Adapter")!.GetValue(parsed)!);
    }

    [Fact]
    public async Task TextSnapshot_UsesSelectedDelimiterAndSharedValueCoercion()
    {
        var task = ParseAsync(null, "Alpha|12\r\n\"two|parts\"|34\r\n",
            new ImportDataOptions { Delimiter = ImportDelimiterKind.Pipe });
        await task;
        var (workbook, adapter) = Result(task);
        adapter.Should().BeOfType<DelimitedTextFileAdapter>();
        var sheet = workbook.Sheets[0];
        sheet.GetValue(1, 1).Should().Be(new TextValue("Alpha"));
        sheet.GetValue(1, 2).Should().Be(new NumberValue(12));
        sheet.GetValue(2, 1).Should().Be(new TextValue("two|parts"));
        sheet.GetValue(2, 2).Should().Be(new NumberValue(34));
    }

    [Fact]
    public async Task XmlSnapshot_UsesSpreadsheetXmlReader()
    {
        var xml = Encoding.UTF8.GetBytes(
            "<Workbook xmlns=\"urn:schemas-microsoft-com:office:spreadsheet\" xmlns:ss=\"urn:schemas-microsoft-com:office:spreadsheet\">" +
            "<Worksheet ss:Name=\"Source\"><Table><Row><Cell><Data ss:Type=\"Number\">42</Data></Cell></Row></Table></Worksheet></Workbook>");
        var task = ParseAsync(xml, null, new ImportDataOptions());
        await task;
        var (workbook, adapter) = Result(task);
        adapter.Should().BeOfType<SpreadsheetXmlFileAdapter>();
        workbook.GetSheet("Source")!.GetValue(1, 1).Should().Be(new NumberValue(42));
    }

    [Fact]
    public async Task PreCanceledSnapshot_DoesNotParse()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var task = ParseAsync(Encoding.UTF8.GetBytes("<invalid"), null, new ImportDataOptions(), cancellation.Token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        task.IsCanceled.Should().BeTrue();
    }

    [Fact]
    public async Task InvalidXmlSnapshot_PropagatesParseFailure()
    {
        var task = ParseAsync(Encoding.UTF8.GetBytes("<invalid"), null, new ImportDataOptions());
        await Assert.ThrowsAsync<XmlException>(() => task);
    }

    [Fact]
    public async Task MissingTextSnapshot_PropagatesArgumentFailure()
    {
        var task = ParseAsync(null, null, new ImportDataOptions());
        await Assert.ThrowsAsync<ArgumentNullException>(() => task);
    }
}
