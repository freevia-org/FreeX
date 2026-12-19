using Free.Shared.Shell;
using Avalonia.Input;
using FluentAssertions;
using FreeX.App.Presentation.Shell;

namespace FreeX.App.Avalonia.Tests;

/// <summary>
/// Excel for Mac documents Cmd-based chords for commands whose shared catalog entry is the Windows
/// chord. The alias table projects them onto the Windows chord on macOS only.
/// </summary>
public sealed class MacOsExcelShortcutAliasTests
{
    [Theory]
    [InlineData(Key.Y, KeyModifiers.Meta, Key.Y, KeyModifiers.Control)]
    [InlineData(Key.V, KeyModifiers.Control | KeyModifiers.Meta, Key.V, KeyModifiers.Meta | KeyModifiers.Alt)]
    [InlineData(Key.F, KeyModifiers.Meta | KeyModifiers.Shift, Key.L, KeyModifiers.Control | KeyModifiers.Shift)]
    [InlineData(Key.OemSemicolon, KeyModifiers.Meta, Key.OemSemicolon, KeyModifiers.Control | KeyModifiers.Shift)]
    [InlineData(Key.K, KeyModifiers.Meta | KeyModifiers.Shift, Key.Right, KeyModifiers.Alt | KeyModifiers.Shift)]
    [InlineData(Key.J, KeyModifiers.Meta | KeyModifiers.Shift, Key.Left, KeyModifiers.Alt | KeyModifiers.Shift)]
    [InlineData(Key.U, KeyModifiers.Control, Key.F2, KeyModifiers.None)]
    [InlineData(Key.F3, KeyModifiers.Meta | KeyModifiers.Shift, Key.F3, KeyModifiers.Control | KeyModifiers.Shift)]
    [InlineData(Key.F2, KeyModifiers.Meta | KeyModifiers.Shift, Key.F2, KeyModifiers.Control | KeyModifiers.Shift)]
    public void MacChords_MapToSharedWindowsChordsOnlyOnMac(
        Key key,
        KeyModifiers modifiers,
        Key expectedKey,
        KeyModifiers expectedModifiers)
    {
        MainWindow.TryMapMacExcelShortcutAlias(true, key, modifiers, out var mappedKey, out var mappedModifiers)
            .Should().BeTrue();
        mappedKey.Should().Be(expectedKey);
        mappedModifiers.Should().Be(expectedModifiers);

        MainWindow.TryMapMacExcelShortcutAlias(false, key, modifiers, out _, out _).Should().BeFalse();
    }

    [Theory]
    [InlineData(Key.E, KeyModifiers.Meta, "AlignCenter")]
    [InlineData(Key.L, KeyModifiers.Meta, "AlignLeft")]
    [InlineData(Key.R, KeyModifiers.Meta | KeyModifiers.Shift, "Sort")]
    public void MacWorksheetCommands_ResolveBeforeWindowsShortcuts(Key key, KeyModifiers modifiers, string command)
    {
        MainWindow.GetMacWorksheetCommand(true, key, modifiers).ToString().Should().Be(command);
        MainWindow.GetMacWorksheetCommand(false, key, modifiers).Should().BeNull();
        MainWindow.GetMacWorksheetCommand(true, key, KeyModifiers.Control).Should().BeNull();
    }

    [Fact]
    public void CmdShiftF2_ResolvesToThreadedComment()
    {
        MainWindow.TryMapMacExcelShortcutAlias(true, Key.F2, KeyModifiers.Meta | KeyModifiers.Shift, out var key, out var modifiers)
            .Should().BeTrue();
        key.Should().Be(Key.F2);
        modifiers.Should().Be(KeyModifiers.Control | KeyModifiers.Shift);
        WorkbookKeyboardShortcutCatalog.TryGetApplicationCommand(WorkbookShortcutKey.F2,
            FreeKeyModifiers.Control | FreeKeyModifiers.Shift, out var command).Should().BeTrue();
        command.Should().Be(KeyboardCommandShortcut.NewThreadedComment);
    }

    [Theory]
    [InlineData(Key.Left, KeyModifiers.Alt, -1)]
    [InlineData(Key.Right, KeyModifiers.Alt, 1)]
    public void MacOptionArrows_SelectAdjacentSheets(Key key, KeyModifiers modifiers, int direction)
    {
        MainWindow.GetMacAdjacentSheetDirection(true, key, modifiers).Should().Be(direction);
        MainWindow.GetMacAdjacentSheetDirection(false, key, modifiers).Should().BeNull();
        MainWindow.GetMacAdjacentSheetDirection(true, key, modifiers | KeyModifiers.Shift).Should().BeNull();
        MainWindow.GetMacAdjacentSheetDirection(true, key, KeyModifiers.Meta).Should().BeNull();
    }

    [Theory]
    [InlineData(Key.C, KeyModifiers.Meta)]
    [InlineData(Key.Y, KeyModifiers.Control)]
    [InlineData(Key.F, KeyModifiers.Meta)]
    [InlineData(Key.U, KeyModifiers.Meta)]
    [InlineData(Key.Q, KeyModifiers.Meta)]
    [InlineData(Key.Q, KeyModifiers.Control)]
    [InlineData(Key.U, KeyModifiers.Control | KeyModifiers.Shift)]
    public void UnrelatedChords_AreNotAliased(Key key, KeyModifiers modifiers)
    {
        MainWindow.TryMapMacExcelShortcutAlias(true, key, modifiers, out _, out _).Should().BeFalse();
    }

    [Fact]
    public void CmdShiftF3_ResolvesToCreateNamesFromSelection()
    {
        MainWindow.TryMapMacExcelShortcutAlias(true, Key.F3, KeyModifiers.Meta | KeyModifiers.Shift, out var key, out var modifiers)
            .Should().BeTrue();
        WorkbookKeyboardShortcutCatalog.TryGetApplicationCommand(
                WorkbookShortcutKey.F3,
                (modifiers.HasFlag(KeyModifiers.Control) ? FreeKeyModifiers.Control : 0) |
                (modifiers.HasFlag(KeyModifiers.Shift) ? FreeKeyModifiers.Shift : 0),
                out var command)
            .Should().BeTrue();
        key.Should().Be(Key.F3);
        command.Should().Be(KeyboardCommandShortcut.CreateNamesFromSelection);
    }

    [Fact]
    public void ControlQAndControlShiftU_AreTheMacExcelChordsAlreadyInTheCatalog_AndCmdQIsNotQuickAnalysis()
    {
        WorkbookKeyboardShortcutCatalog.TryGetApplicationCommand(
                WorkbookShortcutKey.Q, FreeKeyModifiers.Control, out var quick).Should().BeTrue();
        quick.Should().Be(KeyboardCommandShortcut.QuickAnalysis);
        WorkbookKeyboardShortcutCatalog.TryGetApplicationCommand(
                WorkbookShortcutKey.U, FreeKeyModifiers.Control | FreeKeyModifiers.Shift, out var formulaBar)
            .Should().BeTrue();
        formulaBar.Should().Be(KeyboardCommandShortcut.ToggleFormulaBarExpansion);
        WorkbookKeyboardShortcutCatalog.TryGetApplicationCommand(
                WorkbookShortcutKey.Q, FreeKeyModifiers.Meta, out _).Should().BeFalse("Cmd+Q is Quit");
    }
}
