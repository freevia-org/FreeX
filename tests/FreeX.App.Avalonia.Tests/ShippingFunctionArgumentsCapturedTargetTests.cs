using Avalonia.Input;
using FreeX.Core.IO;
using FreeX.Core.Model;
using static FreeX.App.Avalonia.Tests.ShippingFunctionArgumentsEditBoundaryFixture;

namespace FreeX.App.Avalonia.Tests;

/// <summary>Managed captured-target precondition followed by the actual shipping fx/arguments/edit route.</summary>
[Collection("AvaloniaHeadless")]
public sealed class ShippingFunctionArgumentsCapturedTargetTests
{
    [Theory]
    [InlineData("en-US")]
    [InlineData("fr-FR")]
    public Task ArgumentsAccepted_WithExistingCrossSheetPointEdit_PreservesCapturedSourceUntilCommit(string culture) =>
        Run(async fixture =>
        {
            var peer = fixture.Session.Workbook.AddSheet("FunctionPointingPeerSynthetic");
            CellAddress PeerAddress(string a1) => CellAddress.Parse(a1, peer.Id);
            peer.SetCell(PeerAddress("A1"), new NumberValue(91));
            peer.SetCell(PeerAddress("B1"), new NumberValue(100));
            peer.SetCell(PeerAddress("C1"), new NumberValue(200));
            fixture.Session.MarkSavedFromHost();
            var before = fixture.Capture();

            await fixture.BeginPendingAsync("=B1*C1");
            // Public shared state transition establishes an already captured edit on another
            // visible sheet. This does not claim a native mouse/range-picker gesture occurred.
            fixture.Session.SelectSheetForFormulaEdit(peer.Id).Should().BeTrue();
            fixture.Session.ActiveSheet.Should().BeSameAs(peer);
            fixture.Session.ActiveCell.Sheet.Should().Be(peer.Id);
            fixture.Session.ActiveCell.Should().NotBe(fixture.Address("A1"));
            fixture.Session.FormulaEditAddress.Should().Be(fixture.Address("A1"));
            fixture.AssertModelUnchanged(before);

            var picker = await fixture.OpenPickerAsync();
            fixture.AssertModelUnchanged(before);
            var arguments = await fixture.ChooseSumAsync(picker);
            Find<global::Avalonia.Controls.TextBox>(arguments, "FunctionArgumentBox0").Text = "B1";
            Find<global::Avalonia.Controls.TextBox>(arguments, "FunctionArgumentBox1").Text = "C1";
            Click(arguments, "FunctionArgumentsOkButton");
            await fixture.AssertClosedAsync();
            fixture.AssertStaged(before);
            AssertPeerUnchanged();

            await fixture.EditKeyAsync(Key.Enter);
            fixture.Session.FormulaEditAddress.Should().BeNull();
            fixture.AssertCommittedAndReloaded(before);
            AssertPeerAndPersistedValues();
            var accepted = fixture.ModelSignature();
            fixture.Session.UndoLastEdit().Success.Should().BeTrue();
            await DrainAsync();
            fixture.ModelSignature().Should().Be(before.Model);
            fixture.Session.UndoStackDepth.Should().Be(before.UndoDepth);
            AssertPeerUnchanged();
            fixture.Session.RedoLastEdit().Success.Should().BeTrue();
            await DrainAsync();
            fixture.ModelSignature().Should().Be(accepted);
            fixture.AssertCommittedAndReloaded(before);
            AssertPeerAndPersistedValues();

            void AssertPeerUnchanged()
            {
                peer.GetCell(PeerAddress("A1"))!.FormulaText.Should().BeNull();
                peer.GetValue(PeerAddress("A1")).Should().Be(new NumberValue(91));
                peer.GetValue(PeerAddress("B1")).Should().Be(new NumberValue(100));
                peer.GetValue(PeerAddress("C1")).Should().Be(new NumberValue(200));
            }

            void AssertPeerAndPersistedValues()
            {
                AssertPeerUnchanged();
                using var stream = new MemoryStream();
                var adapter = new XlsxFileAdapter();
                adapter.Save(fixture.Session.Workbook, stream);
                stream.Position = 0;
                var loaded = adapter.Load(stream);
                var loadedSource = loaded.Sheets.Single(sheet => sheet.Name == fixture.Sheet.Name);
                var loadedPeer = loaded.Sheets.Single(sheet => sheet.Name == peer.Name);
                var sourceA1 = CellAddress.Parse("A1", loadedSource.Id);
                loadedSource.GetCell(sourceA1)!.FormulaText.Should().Be("SUM(B1, C1)");
                loadedSource.GetValue(sourceA1).Should().Be(new NumberValue(5));
                loadedPeer.GetCell(CellAddress.Parse("A1", loadedPeer.Id))!.FormulaText.Should().BeNull();
                foreach (var (a1, expected) in new[] { ("A1", 91), ("B1", 100), ("C1", 200) })
                    loadedPeer.GetValue(CellAddress.Parse(a1, loadedPeer.Id)).Should().Be(new NumberValue(expected));
            }
        }, culture);
}
