using System.Windows;
using System.Windows.Controls;
using FreeW.App.Host.Editing;
using FreeW.App.Presentation.Shell;

namespace FreeW.App.Host;

public sealed partial class MainWindow
{
    internal FreeWViewDepthPagePairNavigationState SideToSideNavigationForTests =>
        _viewSession.PagePairNavigation;
    internal bool HasSideToSideEditablePageSurfaceForTests =>
        _viewSession.CurrentDepth.IsSideToSideActive && _editablePaginatedPanel is not null;
    internal bool HasMultiplePagesEditablePageSurfaceForTests =>
        _viewSession.CurrentDepth.IsMultiplePagesActive && _editablePaginatedPanel is not null;
    internal PaginatedEditorPanel? EditablePaginatedPanelForTests => _editablePaginatedPanel;
    internal bool HasSideToSidePagePairNavigationForTests =>
        _sideToSidePreviousPairButton is not null &&
        _sideToSideNextPairButton is not null &&
        _sideToSidePairStatusText is not null;
    internal PaginatedEditorPanel? PrintLayoutPagesForTests => _pagedEditMode ? _pagedEditPanel : null;
    internal void SetViewModeForTests(FreeW.App.Presentation.DocumentView.DocumentViewMode mode) => SetViewMode(mode);
    internal void ToggleOutlineViewForTests() => ToggleOutlineView();
    internal bool IsOutlineModeActiveForTests => _outlineMode;
    internal DocumentView? SplitEditorForTests => _splitEditor;
    internal Grid? SplitGridForTests => _splitGrid;
    internal DocumentView ActiveDocumentEditorForTests => ResolveActiveDocumentEditor();
    internal ScrollViewer WorkspaceScrollerForTests => _workspaceScroller;

    internal void NavigateSideToSideNextPairForTests() =>
        NavigateSideToSidePagePair(FreeWViewDepthPagePairNavigationCommand.NextPair);

    internal void NavigateSideToSidePreviousPairForTests() =>
        NavigateSideToSidePagePair(FreeWViewDepthPagePairNavigationCommand.PreviousPair);

    internal bool IsReadModeActiveForTests => _editorInteraction.IsReadModeActive;
    internal double ReadModeMaxWidthForTests => _editor.MaxWidth;
    internal string ReadModeColumnWidthForTests => _editorInteraction.ReadModeColumnWidth;
    internal string ReadModePageColorForTests => _editorInteraction.ReadModePageColor;
    internal bool IsTitleBarVisibleForTests => _titleBar.Visibility == Visibility.Visible;
    internal bool IsRibbonVisibleForTests => _ribbon.Visibility == Visibility.Visible;
    internal bool IsNavigationPaneVisibleForTests => _navPane.Visibility == Visibility.Visible;
    internal bool IsRevealPaneVisibleForTests => _revealPane.Visibility == Visibility.Visible;
    internal bool IsReviewingPaneVisibleForTests => _reviewPane.Visibility == Visibility.Visible;

    internal void SetReadModePaneVisibilityForTests(bool navigation, bool reveal, bool reviewing)
    {
        _navPaneVisible = navigation;
        _revealPaneVisible = reveal;
        _reviewPaneVisible = reviewing;
        _navPane.Visibility = navigation ? Visibility.Visible : Visibility.Collapsed;
        _revealPane.Visibility = reveal ? Visibility.Visible : Visibility.Collapsed;
        _reviewPane.Visibility = reviewing ? Visibility.Visible : Visibility.Collapsed;
    }

    internal void ToggleReadModeForTests() => ToggleReadMode();
    internal void ApplyReadModeColumnWidthForTests(string token) => ApplyReadModeColumnWidth(token);
    internal void ApplyReadModePageColorForTests(string token) => ApplyReadModePageColor(token);

    internal DocumentView BodyEditorForTests => _editor;
    internal DocumentView NotesSubEditorForTests => _notesSubEditor;
    internal bool IsNotesPaneVisibleForTests => _notesPaneVisible;
    internal FreeW.App.Presentation.Panes.DocumentNotesPaneViewState NotesPaneStateForTests =>
        _documentNotesPaneSession.State;
    internal void OpenNotesPaneAtNoteForTests(bool footnote, int id) => OpenNotesPaneAtNote(footnote, id);
    internal bool ApplyPendingNoteEditForTests() => ApplyPendingNoteEdit();
    internal bool IsFileDirtyForNotesTest => _file.IsDirty;
    internal bool SaveNotesCopyForTest(string path) => _file.SaveCopyToPath(path);
    internal void DeleteNoteForTest() => DeleteSelectedNote();
    internal AutosaveCoordinator CreateNotesAutosaveForTest(Free.Shared.AppServices.AutosaveSnapshotStore store) =>
        new(_editor, _file, ports => new FreeWAutosaveSession(ports, store), commitPendingPanes: CommitPendingPaneEditsForAutosave);
    internal void SelectNotesFilterForTests(int index) => _notesFilterBox.SelectedIndex = index;
    internal void ToggleNotesPaneForTests() => ToggleNotesPane();

    internal DocumentView HeaderFooterSubEditorForTests => _hfSubEditor;
    internal string HeaderFooterPaneLabelForTests => _hfSlotLabel.Text;
    internal bool IsHeaderFooterPaneOpenForTests => _hfPane.Visibility == Visibility.Visible;
    internal FreeW.App.Presentation.Ribbon.HeaderFooterSectionSlotView? HeaderFooterSectionSlotForTests =>
        CurrentHeaderFooterSectionSlot();
    internal void OpenHeaderFooterPaneForTests(string slotName) => OpenHeaderFooterPane(slotName);
    internal void CloseHeaderFooterPaneForTests() => CloseHeaderFooterPane();
    internal void MoveHeaderFooterSectionForTests(int direction) => MoveHeaderFooterSection(direction);
    internal void ToggleHeaderFooterLinkToPreviousForTests() => ToggleHeaderFooterLinkToPrevious();
}
