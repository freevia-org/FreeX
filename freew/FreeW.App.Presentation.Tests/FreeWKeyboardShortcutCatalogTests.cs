using Free.Shared.Shell;
using FreeW.App.Presentation.Shell;

namespace FreeW.App.Presentation.Tests;

public sealed class FreeWKeyboardShortcutCatalogTests
{
    [Fact]
    public void CatalogDefinesEverySharedCommandExactlyOnce()
    {
        FreeWKeyboardShortcutCatalog.All.Should().HaveCount(24);
        FreeWKeyboardShortcutCatalog.All
            .Select(shortcut => shortcut.Command)
            .Should().BeEquivalentTo(Enum.GetValues<FreeWKeyboardCommand>());
        FreeWKeyboardShortcutCatalog.All
            .Select(shortcut => (shortcut.Key, shortcut.Modifiers))
            .Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void F7_checks_spelling_and_grammar_and_ShiftF7_stays_the_thesaurus()
    {
        FreeWKeyboardShortcutCatalog.Resolve(FreeWKeyboardKey.F7, FreeKeyModifiers.None)
            .Should().Be(FreeWKeyboardCommand.SpellingAndGrammar);
        FreeWKeyboardShortcutCatalog.Resolve(FreeWKeyboardKey.F7, FreeKeyModifiers.Shift)
            .Should().Be(FreeWKeyboardCommand.Thesaurus);
    }

    [Fact]
    public void ShiftF9_is_the_current_field_code_toggle()
    {
        FreeWKeyboardShortcutCatalog.All.Should().ContainSingle(shortcut =>
            shortcut.Command == FreeWKeyboardCommand.ToggleCurrentFieldCode &&
            shortcut.Key == FreeWKeyboardKey.F9 &&
            shortcut.Modifiers == FreeKeyModifiers.Shift);
    }

    [Fact]
    public void CtrlShiftF9_is_the_current_field_unlink_command()
    {
        FreeWKeyboardShortcutCatalog.All.Should().ContainSingle(shortcut =>
            shortcut.Command == FreeWKeyboardCommand.UnlinkCurrentField &&
            shortcut.Key == FreeWKeyboardKey.F9 &&
            shortcut.Modifiers == (FreeKeyModifiers.Control | FreeKeyModifiers.Shift));
    }

    [Theory]
    [InlineData(FreeWKeyboardCommand.LockCurrentField, FreeKeyModifiers.Control)]
    [InlineData(FreeWKeyboardCommand.UnlockCurrentField,
        FreeKeyModifiers.Control | FreeKeyModifiers.Shift)]
    public void F11_field_lock_gestures_are_shared(
        FreeWKeyboardCommand command,
        FreeKeyModifiers modifiers)
    {
        FreeWKeyboardShortcutCatalog.All.Should().ContainSingle(shortcut =>
            shortcut.Command == command &&
            shortcut.Key == FreeWKeyboardKey.F11 &&
            shortcut.Modifiers == modifiers);
    }

    [Fact]
    public void F9_is_the_current_field_update_command()
    {
        FreeWKeyboardShortcutCatalog.All.Should().ContainSingle(shortcut =>
            shortcut.Command == FreeWKeyboardCommand.UpdateCurrentField &&
            shortcut.Key == FreeWKeyboardKey.F9 &&
            shortcut.Modifiers == FreeKeyModifiers.None);
    }

    [Fact]
    public void PrintDocument_is_the_shared_ctrl_p_command()
    {
        FreeWKeyboardShortcutCatalog.All.Should().ContainSingle(shortcut =>
            shortcut.Command == FreeWKeyboardCommand.PrintDocument &&
            shortcut.Key == FreeWKeyboardKey.P &&
            shortcut.Modifiers == FreeKeyModifiers.Control);
    }

    [Fact]
    public void CtrlKIsTheInsertHyperlinkCommand()
    {
        FreeWKeyboardShortcutCatalog.Resolve(FreeWKeyboardKey.K, FreeKeyModifiers.Control)
            .Should().Be(FreeWKeyboardCommand.InsertHyperlink);
    }

    [Theory]
    [InlineData(FreeKeyModifiers.None)]
    [InlineData(FreeKeyModifiers.Control | FreeKeyModifiers.Shift)]
    [InlineData(FreeKeyModifiers.Control | FreeKeyModifiers.Alt)]
    [InlineData(FreeKeyModifiers.Control | FreeKeyModifiers.Shift | FreeKeyModifiers.Alt)]
    public void OtherKGesturesAreNotConsumed(FreeKeyModifiers modifiers)
    {
        var executions = 0;
        FreeWKeyboardShortcutCatalog.TryDispatch(FreeWKeyboardKey.K, modifiers, _ => executions++)
            .Should().BeFalse();
        executions.Should().Be(0);
    }

    [Fact]
    public void EveryCatalogGestureDispatchesItsDeclaredCommand()
    {
        foreach (var shortcut in FreeWKeyboardShortcutCatalog.All)
        {
            FreeWKeyboardCommand? dispatched = null;

            var handled = FreeWKeyboardShortcutCatalog.TryDispatch(
                shortcut.Key,
                shortcut.Modifiers,
                command => dispatched = command);

            handled.Should().BeTrue();
            dispatched.Should().Be(shortcut.Command);
        }
    }

    [Theory]
    [InlineData(FreeWKeyboardKey.F, FreeKeyModifiers.None)]
    [InlineData(FreeWKeyboardKey.F1, FreeKeyModifiers.Control)]
    [InlineData(FreeWKeyboardKey.Z, FreeKeyModifiers.Control | FreeKeyModifiers.Shift)]
    public void UnmappedGesturesAreNotConsumed(
        FreeWKeyboardKey key,
        FreeKeyModifiers modifiers)
    {
        var dispatched = false;

        FreeWKeyboardShortcutCatalog.TryDispatch(key, modifiers, _ => dispatched = true)
            .Should().BeFalse();
        dispatched.Should().BeFalse();
    }
}
