using Free.Shared.Shell;
using FreeP.App.Compositor;

namespace FreeP.App.Compositor.Tests;

public sealed class FreePShellInteractionCatalogTests
{
    [Fact]
    public void ShortcutCatalogDefinesTheCompleteHostUnionWithoutGestureCollisions()
    {
        FreePKeyboardShortcutCatalog.All.Should().HaveCount(18);
        FreePKeyboardShortcutCatalog.All
            .Select(shortcut => (shortcut.Key, shortcut.Modifiers))
            .Should().OnlyHaveUniqueItems();
        FreePKeyboardShortcutCatalog.All
            .Select(shortcut => shortcut.Command)
            .Should().Contain(Enum.GetValues<FreePKeyboardCommand>());
    }

    [Fact]
    public void EveryShortcutDispatchesItsDeclaredCommand()
    {
        foreach (var shortcut in FreePKeyboardShortcutCatalog.All)
        {
            FreePKeyboardCommand? dispatched = null;

            FreePKeyboardShortcutCatalog.TryDispatch(
                    shortcut.Key,
                    shortcut.Modifiers,
                    command => dispatched = command)
                .Should().BeTrue();
            dispatched.Should().Be(shortcut.Command);
        }
    }

    [Theory]
    [InlineData(FreePKeyboardCommand.SelectAll)]
    [InlineData(FreePKeyboardCommand.Copy)]
    [InlineData(FreePKeyboardCommand.Cut)]
    [InlineData(FreePKeyboardCommand.Paste)]
    public void TextEditingShortcutsDeferOnlyWhenEditableTextHasFocus(FreePKeyboardCommand command)
    {
        FreePKeyboardShortcutFocusPolicy.ShouldDeferToEditableText(command, editableTextControlFocused: true)
            .Should().BeTrue();
        FreePKeyboardShortcutFocusPolicy.ShouldDeferToEditableText(command, editableTextControlFocused: false)
            .Should().BeFalse();
    }

    [Theory]
    [InlineData(FreePKeyboardCommand.Undo)]
    [InlineData(FreePKeyboardCommand.Redo)]
    [InlineData(FreePKeyboardCommand.Find)]
    [InlineData(FreePKeyboardCommand.SavePresentation)]
    [InlineData(FreePKeyboardCommand.DeleteSelectedShapes)]
    public void UnrelatedShortcutsAreNotSuppressedByEditableTextFocus(FreePKeyboardCommand command)
    {
        FreePKeyboardShortcutFocusPolicy.ShouldDeferToEditableText(command, editableTextControlFocused: true)
            .Should().BeFalse();
    }

    [Fact]
    public void SlideMenuPreservesWpfOrderSeparatorsAndDynamicState()
    {
        var presentation = Presentation.CreateEmpty();

        var single = FreePContextMenuCatalog.BuildSlideMenu(
            presentation.Slides,
            presentation.Sections,
            slideIndex: 0);

        single.Select(Describe).Should().Equal(
            "AddSection:Add Section:enabled:unchecked",
            "separator",
            "NewSlide:New Slide:enabled:unchecked",
            "DuplicateSlide:Duplicate Slide:enabled:unchecked",
            "ToggleHiddenSlide:Hide Slide:enabled:unchecked",
            "separator",
            "DeleteSlide:Delete Slide:disabled:unchecked");

        presentation.Slides.Add(new Slide());
        var multiple = FreePContextMenuCatalog.BuildSlideMenu(
            presentation.Slides,
            presentation.Sections,
            slideIndex: 1);
        multiple[^1].IsEnabled.Should().BeTrue();
    }

    [Fact]
    public void SectionMenuPreservesWpfOrderSeparatorsAndDynamicState()
    {
        var presentation = Presentation.CreateEmpty();
        var section = new PresentationSection { Name = "Intro" };
        section.SlideIds.Add(presentation.Slides[0].Id);
        presentation.Sections.Add(section);

        var valid = FreePContextMenuCatalog.BuildSectionHeaderMenu(
            presentation.Sections,
            sectionIndex: 0,
            slideIndex: 0);

        valid.Select(Describe).Should().Equal(
            "RenameSection:Rename Section:enabled:unchecked",
            "separator",
            "RemoveSection:Remove Section:enabled:unchecked",
            "RemoveAllSections:Remove All Sections:enabled:unchecked");

        var invalid = FreePContextMenuCatalog.BuildSectionHeaderMenu(
            presentation.Sections,
            sectionIndex: 4,
            slideIndex: 0);
        invalid[0].IsEnabled.Should().BeFalse();
        invalid[2].IsEnabled.Should().BeFalse();
        invalid[3].IsEnabled.Should().BeTrue();
    }

    [Theory]
    [InlineData(FreePKeyboardKey.Apps, FreeKeyModifiers.None, true)]
    [InlineData(FreePKeyboardKey.F10, FreeKeyModifiers.Shift, true)]
    [InlineData(FreePKeyboardKey.F10, FreeKeyModifiers.None, false)]
    [InlineData(FreePKeyboardKey.Apps, FreeKeyModifiers.Control, false)]
    public void ContextMenuInvocationOwnsOnlyMenuAndShiftF10(
        FreePKeyboardKey key,
        FreeKeyModifiers modifiers,
        bool expected) =>
        FreePContextMenuCatalog.IsKeyboardInvocation(key, modifiers).Should().Be(expected);

    [Theory]
    [InlineData(FreePKeyboardKey.Escape, FreeKeyModifiers.None, true)]
    [InlineData(FreePKeyboardKey.Escape, FreeKeyModifiers.Shift, false)]
    [InlineData(FreePKeyboardKey.F10, FreeKeyModifiers.None, false)]
    public void ContextMenuDismissalOwnsOnlyUnmodifiedEscape(
        FreePKeyboardKey key,
        FreeKeyModifiers modifiers,
        bool expected) =>
        FreePContextMenuCatalog.IsKeyboardDismissal(key, modifiers).Should().Be(expected);

    private static string Describe(FreePContextMenuEntryPlan entry) =>
        entry.Kind == FreePContextMenuEntryKind.Separator
            ? "separator"
            : $"{entry.Command}:{entry.Text}:{(entry.IsEnabled ? "enabled" : "disabled")}:" +
              $"{(entry.IsChecked ? "checked" : "unchecked")}";
}
