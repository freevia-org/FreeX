using System.Reflection;
using Avalonia.Controls;
using static FreeX.App.Avalonia.Tests.ShippingFunctionArgumentsEditBoundaryFixture;

namespace FreeX.App.Avalonia.Tests;

/// <summary>Exercises the actual shipping modeless helper and its queued owner restoration.</summary>
[Collection("AvaloniaHeadless")]
public sealed class ShippingModelessSuccessorFocusTests
{
    [Fact]
    public Task ModelessClose_OpeningASuccessorModal_PreservesItsTargetAndTextWithoutWorkbookMutation() =>
        Run(async fixture =>
        {
            var owner = (Window)TopLevel.GetTopLevel(fixture.FormulaBox)!;
            Find<Button>(owner, "FormulaBarFxButton").Focus().Should().BeTrue();
            await DrainAsync();
            var before = fixture.Capture();
            var originalFormulaText = fixture.FormulaBox.Text;
            fixture.Session.FormulaEditAddress.Should().BeNull();

            var modelessInput = new TextBox();
            var modeless = new Window
            {
                Title = "Synthetic modeless owner-focus control",
                Content = modelessInput,
                Width = 260,
                Height = 140,
            };
            var help = new Button { Content = "Help" };
            var target = new TextBox();
            var successor = new Window
            {
                Title = "Synthetic successor modal",
                // A fallback to the first tab stop cannot hide a stolen target focus.
                Content = new StackPanel { Children = { help, target } },
                Width = 280,
                Height = 160,
            };
            Task? successorCompletion = null;
            var onClosedCount = 0;
            var targetFocusedInContinuation = false;
            try
            {
                var show = owner.GetType().GetMethod(
                    "ShowOwnedModelessWindow", BindingFlags.Instance | BindingFlags.NonPublic)!;
                show.Should().NotBeNull("the fixture must invoke the actual shipping private helper");
                show.Invoke(owner,
                [
                    modeless,
                    (Action)(() => { modelessInput.Focus(); }),
                    (Action)(() =>
                    {
                        onClosedCount++;
                        successorCompletion = successor.ShowDialog(owner);
                        successor.UpdateLayout();
                        targetFocusedInContinuation = target.Focus();
                    }),
                    false,
                ]);
                await DrainAsync();
                modeless.Owner.Should().BeSameAs(owner);
                modeless.IsDialog.Should().BeFalse("the opener must use the modeless production path");
                modeless.FocusManager!.GetFocusedElement().Should().BeSameAs(modelessInput);
                fixture.AssertModelUnchanged(before);

                modeless.Close();
                onClosedCount.Should().Be(1);
                successor.Owner.Should().BeSameAs(owner);
                successor.IsDialog.Should().BeTrue();
                targetFocusedInContinuation.Should().BeTrue(
                    "the continuation must establish its target before the deferred owner callback runs");
                await DrainAsync();
                await Task.Delay(250);
                await DrainAsync();

                successor.IsVisible.Should().BeTrue();
                successorCompletion.Should().NotBeNull();
                successorCompletion!.IsCompleted.Should().BeFalse();
                successor.IsActive.Should().BeTrue("the queued modeless close must not reactivate its modal-disabled owner");
                successor.FocusManager!.GetFocusedElement().Should().BeSameAs(target,
                    "the actual modeless close callback must leave a successor modal's explicit target focused");
                global::Avalonia.Headless.HeadlessWindowExtensions.KeyTextInput(successor, "7");
                await DrainAsync();
                target.Text.Should().Be("7", "real text input must reach the target without a manual focus repair");
                help.IsFocused.Should().BeFalse();
                fixture.FormulaBox.Text.Should().Be(originalFormulaText);
                fixture.Session.FormulaEditAddress.Should().BeNull();
                fixture.AssertModelUnchanged(before);

                successor.Close();
                await successorCompletion;
                await fixture.AssertClosedAsync();
                fixture.AssertModelUnchanged(before);
            }
            finally
            {
                // Close the opener first: if setup failed while visible, its real continuation
                // may still create the successor, which is then closed in this same scope.
                if (modeless.IsVisible)
                    modeless.Close();
                if (successor.IsVisible)
                    successor.Close();
                await DrainAsync();
                if (successorCompletion is not null)
                    await successorCompletion;
            }
        }, "en-US");
}
