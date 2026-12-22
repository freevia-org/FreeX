using System.Threading;
using Avalonia.Headless;
using FreeX.App.Presentation.Import;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class GetDataAsyncApplyTests
{
    [Fact]
    public Task StaleAfterParsing_DoesNotApply() =>
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly)
            .Dispatch(async () =>
            {
                var window = new MainWindow([]);
                try
                {
                    var sheet = window.Session.ActiveSheet;
                    var anchor = new CellAddress(sheet.Id, 3, 2);
                    window.Session.SelectCell(anchor);
                    window.Session.CommitCellText("Keep").Success.Should().BeTrue();
                    var checks = 0;
                    var result = await window.ImportGetDataSnapshotAsync(
                        "/data/source.csv", null, "Alpha,12",
                        new ImportDataOptions { Delimiter = ImportDelimiterKind.Comma },
                        () => ++checks == 1);

                    checks.Should().Be(2);
                    result.Applied.Should().BeFalse();
                    result.Error.Should().BeNull();
                    sheet.GetValue(anchor).Should().Be(new TextValue("Keep"));
                    sheet.GetValue(new CellAddress(sheet.Id, 3, 3)).Should().Be(BlankValue.Instance);
                    window.Session.SelectedRange.Start.Should().Be(anchor);
                }
                finally
                {
                    window.AllowCloseWithoutDirtyPromptForParityCapture();
                    window.Close();
                }
                return true;
            }, CancellationToken.None);

    [Fact]
    public Task CanceledBeforeParsing_DoesNotApply() =>
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly)
            .Dispatch(async () =>
            {
                var window = new MainWindow([]);
                try
                {
                    var sheet = window.Session.ActiveSheet;
                    var anchor = new CellAddress(sheet.Id, 3, 2);
                    window.Session.SelectCell(anchor);
                    using var cancellation = new CancellationTokenSource();
                    cancellation.Cancel();
                    var result = await window.ImportGetDataSnapshotAsync(
                        "/data/source.xml", [0x3C], null, new ImportDataOptions(),
                        () => true, cancellationToken: cancellation.Token);

                    result.Applied.Should().BeFalse();
                    result.Error.Should().BeNull();
                    sheet.GetValue(anchor).Should().Be(BlankValue.Instance);
                    window.Session.SelectedRange.Start.Should().Be(anchor);
                }
                finally
                {
                    window.AllowCloseWithoutDirtyPromptForParityCapture();
                    window.Close();
                }
                return true;
            }, CancellationToken.None);

    [Fact]
    public Task CurrentSnapshot_AppliesAtSelectedAnchor() =>
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly)
            .Dispatch(async () =>
            {
                var window = new MainWindow([]);
                try
                {
                    var sheet = window.Session.ActiveSheet;
                    var anchor = new CellAddress(sheet.Id, 3, 2);
                    window.Session.SelectCell(anchor);
                    var result = await window.ImportGetDataSnapshotAsync(
                        "/data/source.csv", null, "Alpha,12",
                        new ImportDataOptions { Delimiter = ImportDelimiterKind.Comma },
                        () => true);

                    result.Applied.Should().BeTrue(result.Error);
                    sheet.GetValue(anchor).Should().Be(new TextValue("Alpha"));
                    sheet.GetValue(new CellAddress(sheet.Id, 3, 3)).Should().Be(new NumberValue(12));
                }
                finally
                {
                    window.AllowCloseWithoutDirtyPromptForParityCapture();
                    window.Close();
                }
                return true;
            }, CancellationToken.None);
}
