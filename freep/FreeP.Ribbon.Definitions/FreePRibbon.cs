using Free.Shared.Ribbon;
using Free.Shared.Ribbon.KeyTips;
using FreeP.App.Compositor;

namespace FreeP.Ribbon.Definitions;

/// <summary>
/// The single profile-driven FreeP ribbon catalog. The catalog owns canonical
/// tab, group, command, label, and keytip definitions; profiles contain only
/// host shell placement and presentation overrides.
/// </summary>
public static class FreePRibbon
{
    public const string TextFormatContextKey = "text";
    public const string TableLayoutContextKey = "table";
    public const string SmartArtDesignContextKey = "smartart";

    public const string DesignTabId = "design";
    public const string TransitionsTabId = "transitions";
    public const string AnimationsTabId = "animations";
    public const string ThemesGroupId = "themes";
    public const string TransitionGalleryGroupId = "transition-gallery";

    public static RibbonDefinition Build(FreePRibbonCapabilities? capabilities = null)
    {
        var profile = (capabilities ?? FreePRibbonCapabilities.Wpf).Profile;

        var definition = new RibbonDefinitionBuilder()
            .Tab("home", FreePRibbonText.HomeTabLabel, FreePRibbonText.HomeTabKeyTip,
                tab => AddHomeGroups(tab, profile))
            .Tab("insert", FreePRibbonText.InsertTabLabel, FreePRibbonText.InsertTabKeyTip,
                AddInsertGroups)
            .Tab("design", FreePRibbonText.DesignTab.Label, FreePRibbonText.DesignTab.KeyTip,
                AddDesignGroups)
            .Tab("transitions", FreePRibbonText.TransitionsTab.Label, FreePRibbonText.TransitionsTab.KeyTip,
                tab => AddTransitionGroups(tab, profile))
            .Tab("animations", FreePRibbonText.AnimationsTab.Label, FreePRibbonText.AnimationsTab.KeyTip,
                tab => AddAnimationGroups(tab, profile))
            .Tab("slide-show", FreePRibbonText.SlideShowTab.Label, FreePRibbonText.SlideShowTab.KeyTip,
                tab => AddSlideShowGroups(tab, profile))
            .Tab("review", FreePRibbonText.ReviewTab.Label, FreePRibbonText.ReviewTab.KeyTip,
                AddReviewGroups)
            .Tab("view", FreePRibbonText.ViewTab.Label, FreePRibbonText.ViewTab.KeyTip,
                AddViewGroups)
            .Tab("help", "Help", "Y", AddHelpGroups)
            .ContextualTab("text-format", FreePRibbonText.TextFormatTabLabel,
                new RibbonTabContext(
                    TextFormatContextKey,
                    FreePRibbonText.TextToolsContextLabel,
                    RibbonContextColor.Blue,
                    FreePRibbonText.TextFormatTabKeyTip),
                tab => tab.Group("text-layout", FreePRibbonText.TextGroupLabel, FreePRibbonText.TextGroupKeyTip, 100,
                    group =>
                    {
                        group.Sizing(RibbonGroupSizing.OfficeAdaptive);
                        AddTextLayoutControls(group);
                    }))
            .ContextualTab("table-layout", FreePRibbonText.TableLayoutTabLabel,
                new RibbonTabContext(
                    TableLayoutContextKey,
                    FreePRibbonText.TableToolsContextLabel,
                    RibbonContextColor.Teal,
                    FreePRibbonText.TableLayoutTabKeyTip),
                tab => tab.Group("table-layout", FreePRibbonText.TablesGroupLabel, FreePRibbonText.TablesGroupKeyTip, 100,
                    group =>
                    {
                        group.Sizing(RibbonGroupSizing.OfficeAdaptive);
                        AddTableCellControls(group);
                    }))
            .ContextualTab("smartart-design", FreePRibbonText.SmartArtDesignTabLabel,
                new RibbonTabContext(
                    SmartArtDesignContextKey,
                    FreePRibbonText.SmartArtToolsContextLabel,
                    RibbonContextColor.Orange,
                    FreePRibbonText.SmartArtDesignTabKeyTip),
                AddSmartArtGroups)
            .Build();

        return RibbonDefinitionKeyTipUniquifier.Normalize(definition);
    }

    private static void AddHelpGroups(RibbonTabBuilder tab)
    {
        tab.Group("support", "Support", "S", 100, group =>
        {
            group.Large("freep.help-online", "Help Online", RibbonCommandIconKind.Help, "H");
            group.Large("freep.feedback", "Send Feedback", RibbonCommandIconKind.Feedback, "F");
            group.Large("freep.copy-diagnostics", "Copy Diagnostics", RibbonCommandIconKind.Info, "D");
            group.Large("freep.test-crash-reporting", "Test Crash Reporting", RibbonCommandIconKind.Info, "T");
        });
    }

    private static void AddHomeGroups(RibbonTabBuilder tab, FreePRibbonProfile profile)
    {
        foreach (var groupId in profile.HomeGroups)
        {
            var priority = profile.HomeGroupPriorities[groupId];
            switch (groupId)
            {
                case FreePRibbonHomeGroupId.Slides:
                    tab.Group("slides", FreePRibbonText.SlidesGroupLabel, FreePRibbonText.SlidesGroupKeyTip, priority,
                        group =>
                        {
                            group.Sizing(RibbonGroupSizing.OfficeAdaptive);
                            AddSlidesControls(group);
                        });
                    break;
                case FreePRibbonHomeGroupId.Clipboard:
                    tab.Group("clipboard", FreePRibbonText.ClipboardGroupLabel, FreePRibbonText.ClipboardGroupKeyTip,
                        priority, group =>
                        {
                            group.Sizing(RibbonGroupSizing.OfficeAdaptive);
                            AddClipboardControls(group);
                        });
                    break;
                case FreePRibbonHomeGroupId.Font:
                    tab.Group("font", FreePRibbonText.FontGroupLabel, FreePRibbonText.FontGroupKeyTip, priority,
                        group =>
                        {
                            group.Sizing(RibbonGroupSizing.OfficeAdaptive);
                            AddFontControls(group);
                        });
                    break;
                case FreePRibbonHomeGroupId.Paragraph:
                    tab.Group("paragraph", FreePRibbonText.ParagraphGroup.Label, FreePRibbonText.ParagraphGroup.KeyTip,
                        priority, group =>
                        {
                            group.Sizing(RibbonGroupSizing.OfficeAdaptive);
                            AddParagraphControls(group);
                        });
                    break;
                case FreePRibbonHomeGroupId.Arrange:
                    tab.Group("arrange", FreePRibbonText.ArrangeGroup.Label, FreePRibbonText.ArrangeGroup.KeyTip,
                        priority, group =>
                        {
                            group.Sizing(RibbonGroupSizing.OfficeAdaptive);
                            AddArrangeControls(group);
                        });
                    break;
                case FreePRibbonHomeGroupId.Edit:
                    tab.Group("edit", FreePRibbonText.EditGroupLabel, FreePRibbonText.EditGroupKeyTip, priority,
                        group =>
                        {
                            group.Sizing(RibbonGroupSizing.OfficeAdaptive);
                            AddEditControls(group);
                        });
                    break;
                case FreePRibbonHomeGroupId.Editing:
                    tab.Group("editing", FreePRibbonText.EditingGroupLabel,
                        profile.HomeGroups.Contains(FreePRibbonHomeGroupId.Edit)
                            ? FreePRibbonText.EditingGroupAvaloniaKeyTip
                            : FreePRibbonText.EditingGroupKeyTip,
                        priority, group =>
                        {
                            group.Sizing(RibbonGroupSizing.OfficeAdaptive);
                            AddEditingControls(group);
                        });
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(groupId), groupId, "Unknown FreeP ribbon group.");
            }
        }
    }

    private static void AddSlidesControls(RibbonGroupBuilder group)
    {
        group.Large("freep.new-slide", FreePRibbonText.NewSlideLabel, RibbonCommandIconKind.Insert,
            FreePRibbonText.NewSlideKeyTip);
        group.Medium("freep.duplicate-slide", FreePRibbonText.DuplicateSlideLabel, RibbonCommandIconKind.Copy,
            FreePRibbonText.DuplicateSlideKeyTip);
        group.Medium("freep.delete-slide", FreePRibbonText.DeleteSlideLabel, RibbonCommandIconKind.Delete,
            FreePRibbonText.DeleteSlideKeyTip);
        group.Medium("freep.layout", FreePRibbonText.LayoutLabel, RibbonCommandIconKind.Grid,
            FreePRibbonText.LayoutKeyTip);
    }

    private static void AddClipboardControls(RibbonGroupBuilder group)
    {
        group.Large("freep.paste", FreePRibbonText.PasteLabel, RibbonCommandIconKind.Paste, FreePRibbonText.PasteKeyTip);
        group.Medium("freep.cut", FreePRibbonText.CutLabel, RibbonCommandIconKind.Cut, FreePRibbonText.CutKeyTip);
        group.Medium("freep.copy", FreePRibbonText.CopyLabel, RibbonCommandIconKind.Copy, FreePRibbonText.CopyKeyTip);
        group.Medium("freep.format-painter", FreePRibbonText.FormatPainterLabel, RibbonCommandIconKind.FormatPainter,
            FreePRibbonText.FormatPainterKeyTip);
    }

    private static void AddFontControls(RibbonGroupBuilder group)
    {
        group.ComboBox("freep.font-family", FreePRibbonText.FontFamilyLabel, control => control with
        {
            Items = FreePRibbonDefinitionData.FontFamilies,
            Icon = new RibbonCommandIcon(RibbonCommandIconKind.Font),
            KeyTip = FreePRibbonText.FontFamilyKeyTip,
            Width = 140
        });
        group.ComboBox("freep.font-size", FreePRibbonText.FontSizeLabel, control => control with
        {
            Items = FreePRibbonDefinitionData.FontSizes,
            Icon = new RibbonCommandIcon(RibbonCommandIconKind.Size),
            KeyTip = FreePRibbonText.FontSizeKeyTip,
            Width = 64
        });
        group.ComboBox("freep.font-color", FreePRibbonText.FontColorLabel, control => control with
        {
            Choices = FreePRibbonDefinitionData.FontColorChoices,
            Icon = new RibbonCommandIcon(RibbonCommandIconKind.FontColor, RibbonCommandIconAccent.Color),
            KeyTip = FreePRibbonText.FontColorKeyTip,
            Width = 96
        });
        group.IconToggle("freep.bold", FreePRibbonText.BoldLabel, RibbonCommandIconKind.Bold, FreePRibbonText.BoldKeyTip);
        group.IconToggle("freep.italic", FreePRibbonText.ItalicLabel, RibbonCommandIconKind.Italic, FreePRibbonText.ItalicKeyTip);
        group.IconToggle("freep.underline", FreePRibbonText.UnderlineLabel, RibbonCommandIconKind.Underline,
            FreePRibbonText.UnderlineKeyTip);
        group.IconToggle("freep.strikethrough", FreePRibbonText.StrikethroughLabel,
            RibbonCommandIconKind.Strikethrough, FreePRibbonText.StrikethroughKeyTip);
        group.IconToggle("freep.superscript", FreePRibbonText.SuperscriptLabel, RibbonCommandIconKind.Superscript,
            FreePRibbonText.SuperscriptKeyTip);
        group.IconToggle("freep.subscript", FreePRibbonText.SubscriptLabel, RibbonCommandIconKind.Subscript,
            FreePRibbonText.SubscriptKeyTip);
    }

    // Text-box and table-cell authoring are real commands, but they are not part of PowerPoint's
    // ordinary Home > Font lane. Separate low-priority groups keep them reachable through adaptive
    // overflow without forcing core Font and Paragraph into category tiles.
    private static void AddTextLayoutControls(RibbonGroupBuilder group)
    {
        group.ComboBox("freep.text-autofit", FreePRibbonText.TextAutoFitLabel, control => control with
        {
            Choices = FreePRibbonDefinitionData.TextAutoFitChoices,
            Icon = new RibbonCommandIcon(RibbonCommandIconKind.TextBox),
            KeyTip = FreePRibbonText.TextAutoFitKeyTip,
            Width = 160
        });
        group.ComboBox("freep.text-direction", FreePRibbonText.TextDirectionLabel, control => control with
        {
            Choices = FreePRibbonDefinitionData.TextVerticalTypeChoices,
            Icon = new RibbonCommandIcon(RibbonCommandIconKind.TextBox),
            KeyTip = FreePRibbonText.TextDirectionKeyTip,
            Width = 160
        });
        group.ComboBox("freep.text-columns", FreePRibbonText.TextColumnsLabel, control => control with
        {
            Choices = FreePRibbonDefinitionData.TextColumnCountChoices,
            Icon = new RibbonCommandIcon(RibbonCommandIconKind.TextColumns),
            KeyTip = FreePRibbonText.TextColumnsKeyTip,
            Width = 96
        });
        group.ComboBox("freep.text-column-spacing", FreePRibbonText.TextColumnSpacingLabel, control => control with
        {
            Choices = FreePRibbonDefinitionData.TextColumnSpacingChoices,
            Icon = new RibbonCommandIcon(RibbonCommandIconKind.TextColumns),
            KeyTip = FreePRibbonText.TextColumnSpacingKeyTip,
            Width = 112
        });
    }

    private static void AddTableCellControls(RibbonGroupBuilder group)
    {
        group.ComboBox("freep.table-cell-fill", FreePRibbonText.TableCellFillLabel, control => control with
        {
            Choices = FreePRibbonDefinitionData.TableCellFillChoices,
            Icon = new RibbonCommandIcon(RibbonCommandIconKind.Fill, RibbonCommandIconAccent.Color),
            KeyTip = FreePRibbonText.TableCellFillKeyTip,
            Width = 96
        });
        group.ComboBox("freep.table-cell-anchor", FreePRibbonText.TableCellAnchorLabel, control => control with
        {
            Choices = FreePRibbonDefinitionData.TableCellAnchorChoices,
            Icon = new RibbonCommandIcon(RibbonCommandIconKind.Align),
            KeyTip = FreePRibbonText.TableCellAnchorKeyTip,
            Width = 100
        });
        group.ComboBox("freep.table-cell-border", FreePRibbonText.TableCellBorderLabel, control => control with
        {
            Choices = FreePRibbonDefinitionData.TableCellBorderChoices,
            Icon = new RibbonCommandIcon(RibbonCommandIconKind.Border, RibbonCommandIconAccent.Border),
            KeyTip = FreePRibbonText.TableCellBorderKeyTip,
            Width = 132
        });
        group.ComboBox("freep.table-cell-inset", FreePRibbonText.TableCellInsetLabel, control => control with
        {
            Choices = FreePRibbonDefinitionData.TableCellInsetChoices,
            Icon = new RibbonCommandIcon(RibbonCommandIconKind.Margins),
            KeyTip = FreePRibbonText.TableCellInsetKeyTip,
            Width = 132
        });
        group.ComboBox("freep.table-row-height", FreePRibbonText.TableRowHeightLabel, control => control with
        {
            Choices = FreePRibbonDefinitionData.TableRowHeightChoices,
            Icon = new RibbonCommandIcon(RibbonCommandIconKind.Size),
            KeyTip = FreePRibbonText.TableRowHeightKeyTip,
            Width = 100
        });
        group.Medium(TableCellEditPlanner.MergeCellsCommandId,
            FreePRibbonText.TableMergeCellsLabel,
            RibbonCommandIconKind.Merge,
            FreePRibbonText.TableMergeCellsKeyTip);
        group.Medium(TableCellEditPlanner.SplitCellCommandId,
            FreePRibbonText.TableSplitCellLabel,
            RibbonCommandIconKind.Table,
            FreePRibbonText.TableSplitCellKeyTip);
        group.Medium(TableCellEditPlanner.DistributeRowsCommandId,
            FreePRibbonText.TableDistributeRowsLabel,
            RibbonCommandIconKind.Size,
            FreePRibbonText.TableDistributeRowsKeyTip);
        group.Medium(TableCellEditPlanner.DistributeColumnsCommandId,
            FreePRibbonText.TableDistributeColumnsLabel,
            RibbonCommandIconKind.Size,
            FreePRibbonText.TableDistributeColumnsKeyTip);
        group.Medium(TableCellEditPlanner.InsertRowAboveCommandId,
            FreePRibbonText.TableInsertRowAboveLabel,
            RibbonCommandIconKind.Insert,
            FreePRibbonText.TableInsertRowAboveKeyTip);
        group.Medium(TableCellEditPlanner.InsertRowBelowCommandId,
            FreePRibbonText.TableInsertRowBelowLabel,
            RibbonCommandIconKind.Insert,
            FreePRibbonText.TableInsertRowBelowKeyTip);
        group.Medium(TableCellEditPlanner.InsertColumnLeftCommandId,
            FreePRibbonText.TableInsertColumnLeftLabel,
            RibbonCommandIconKind.Insert,
            FreePRibbonText.TableInsertColumnLeftKeyTip);
        group.Medium(TableCellEditPlanner.InsertColumnRightCommandId,
            FreePRibbonText.TableInsertColumnRightLabel,
            RibbonCommandIconKind.Insert,
            FreePRibbonText.TableInsertColumnRightKeyTip);
        group.Medium(TableCellEditPlanner.DeleteRowCommandId,
            FreePRibbonText.TableDeleteRowLabel,
            RibbonCommandIconKind.Delete,
            FreePRibbonText.TableDeleteRowKeyTip);
        group.Medium(TableCellEditPlanner.DeleteColumnCommandId,
            FreePRibbonText.TableDeleteColumnLabel,
            RibbonCommandIconKind.Delete,
            FreePRibbonText.TableDeleteColumnKeyTip);
        group.IconToggle(TableCellEditPlanner.TableFirstRowCommandId,
            FreePRibbonText.TableFirstRowLabel, RibbonCommandIconKind.Table,
            FreePRibbonText.TableFirstRowKeyTip);
        group.IconToggle(TableCellEditPlanner.TableLastRowCommandId,
            FreePRibbonText.TableLastRowLabel, RibbonCommandIconKind.Table,
            FreePRibbonText.TableLastRowKeyTip);
        group.IconToggle(TableCellEditPlanner.TableFirstColCommandId,
            FreePRibbonText.TableFirstColLabel, RibbonCommandIconKind.Table,
            FreePRibbonText.TableFirstColKeyTip);
        group.IconToggle(TableCellEditPlanner.TableLastColCommandId,
            FreePRibbonText.TableLastColLabel, RibbonCommandIconKind.Table,
            FreePRibbonText.TableLastColKeyTip);
        group.IconToggle(TableCellEditPlanner.TableBandRowCommandId,
            FreePRibbonText.TableBandRowLabel, RibbonCommandIconKind.Table,
            FreePRibbonText.TableBandRowKeyTip);
        group.IconToggle(TableCellEditPlanner.TableBandColCommandId,
            FreePRibbonText.TableBandColLabel, RibbonCommandIconKind.Table,
            FreePRibbonText.TableBandColKeyTip);
    }

    private static void AddEditControls(RibbonGroupBuilder group)
    {
        group.Large("freep.undo", FreePRibbonText.UndoLabel, RibbonCommandIconKind.Undo, FreePRibbonText.UndoKeyTip);
        group.Large("freep.redo", FreePRibbonText.RedoLabel, RibbonCommandIconKind.Redo, FreePRibbonText.RedoKeyTip);
    }

    private static void AddEditingControls(RibbonGroupBuilder group)
    {
        group.Large("freep.find", FreePRibbonText.FindLabel, RibbonCommandIconKind.Search, FreePRibbonText.FindKeyTip);
        group.Medium("freep.replace", FreePRibbonText.ReplaceLabel, RibbonCommandIconKind.Refresh, FreePRibbonText.ReplaceKeyTip);
    }

    private static void AddSlideShowStartControls(RibbonGroupBuilder group, FreePRibbonProfile profile)
    {
        group.Large("freep.slideshow.from-beginning", FreePRibbonText.SlideShowFromBeginningLabel,
            RibbonCommandIconKind.Next, FreePRibbonText.SlideShowFromBeginningKeyTip);
        group.Large("freep.slideshow.from-current-slide", FreePRibbonText.SlideShowFromCurrentSlideLabel,
            profile.SlideShowFromCurrentSlideIcon, FreePRibbonText.SlideShowFromCurrentSlideKeyTip);
        group.Medium("freep.slideshow.custom-shows", FreePRibbonText.SlideShowCustomShowsLabel,
            RibbonCommandIconKind.List, FreePRibbonText.SlideShowCustomShowsKeyTip);
    }

    private static void AddSlideShowGroups(RibbonTabBuilder tab, FreePRibbonProfile profile)
    {
        // Mirror PowerPoint's task hierarchy while keeping each backed command directly reachable.
        tab.Group("slide-show-start", FreePRibbonText.SlideShowStartGroupLabel,
            profile.SlideShowGroupKeyTip(), 100, group =>
            {
                group.Sizing(RibbonGroupSizing.OfficeAdaptive);
                AddSlideShowStartControls(group, profile);
            });
        tab.Group("slide-show-setup", FreePRibbonText.SlideShowSetUpGroupLabel,
            FreePRibbonText.SlideShowSetUpGroupKeyTip, 90, group =>
            {
                group.Sizing(RibbonGroupSizing.OfficeAdaptive);
                group.Medium("freep.slideshow.hide-slide", FreePRibbonText.SlideShowHideSlideLabel,
                    RibbonCommandIconKind.View, FreePRibbonText.SlideShowHideSlideKeyTip);
                group.Medium("freep.slideshow.setup", FreePRibbonText.SlideShowSetupLabel,
                    RibbonCommandIconKind.More, FreePRibbonText.SlideShowSetupKeyTip);
            });
        tab.Group("slide-show-rehearse", FreePRibbonText.SlideShowRehearseGroupLabel,
            FreePRibbonText.SlideShowRehearseGroupKeyTip, 80, group =>
            {
                group.Sizing(RibbonGroupSizing.OfficeAdaptive);
                group.Medium("freep.slideshow.rehearse-timings", FreePRibbonText.SlideShowRehearseTimingsLabel,
                    RibbonCommandIconKind.Watch, FreePRibbonText.SlideShowRehearseTimingsKeyTip);
                group.Medium("freep.slideshow.record-timings", FreePRibbonText.SlideShowRecordTimingsLabel,
                    RibbonCommandIconKind.Watch, FreePRibbonText.SlideShowRecordTimingsKeyTip);
            });
    }

    private static void AddReviewGroups(RibbonTabBuilder tab)
    {
        tab.Group("comments", FreePRibbonText.ReviewCommentsGroup.Label,
            FreePRibbonText.ReviewCommentsGroup.KeyTip, 100, group =>
            {
                group.Sizing(RibbonGroupSizing.OfficeAdaptive);
                group.Large(PresentationReviewWorkflowPlanner.CommentsPaneCommandId,
                    FreePRibbonText.ReviewCommentsCommand.Label, RibbonCommandIconKind.Comment,
                    FreePRibbonText.ReviewCommentsCommand.KeyTip);
                group.Medium(PresentationReviewWorkflowPlanner.AddCommentCommandId,
                    FreePRibbonText.ReviewNewCommentCommand.Label, RibbonCommandIconKind.Insert,
                    FreePRibbonText.ReviewNewCommentCommand.KeyTip);
                group.Medium(PresentationReviewWorkflowPlanner.ReplyCommentCommandId,
                    FreePRibbonText.ReviewReplyCommand.Label, RibbonCommandIconKind.Comment,
                    FreePRibbonText.ReviewReplyCommand.KeyTip);
                group.Medium(PresentationReviewWorkflowPlanner.DeleteCommentCommandId,
                    FreePRibbonText.ReviewDeleteCommentCommand.Label, RibbonCommandIconKind.Delete,
                    FreePRibbonText.ReviewDeleteCommentCommand.KeyTip);
                group.Medium(PresentationReviewWorkflowPlanner.PreviousCommentCommandId,
                    FreePRibbonText.ReviewPreviousCommentCommand.Label, RibbonCommandIconKind.Previous,
                    FreePRibbonText.ReviewPreviousCommentCommand.KeyTip);
                group.Medium(PresentationReviewWorkflowPlanner.NextCommentCommandId,
                    FreePRibbonText.ReviewNextCommentCommand.Label, RibbonCommandIconKind.Next,
                    FreePRibbonText.ReviewNextCommentCommand.KeyTip);
            });

        tab.Group("accessibility", FreePRibbonText.ReviewAccessibilityGroup.Label,
            FreePRibbonText.ReviewAccessibilityGroup.KeyTip, 90, group =>
            {
                group.Sizing(RibbonGroupSizing.OfficeAdaptive);
                group.Large(PresentationReviewWorkflowPlanner.AccessibilityCommandId,
                    FreePRibbonText.ReviewCheckAccessibilityCommand.Label, RibbonCommandIconKind.Accessibility,
                    FreePRibbonText.ReviewCheckAccessibilityCommand.KeyTip);
                group.Medium(PresentationReviewWorkflowPlanner.AltTextCommandId,
                    FreePRibbonText.ReviewAltTextCommand.Label, RibbonCommandIconKind.TextBox,
                    FreePRibbonText.ReviewAltTextCommand.KeyTip);
                group.Medium(PresentationReviewWorkflowPlanner.ReadingOrderPaneCommandId,
                    FreePRibbonText.ReviewReadingOrderCommand.Label, RibbonCommandIconKind.List,
                    FreePRibbonText.ReviewReadingOrderCommand.KeyTip);
            });

        tab.Group("proofing", FreePRibbonText.ReviewProofingGroup.Label,
            FreePRibbonText.ReviewProofingGroup.KeyTip, 80, group =>
            {
                group.Sizing(RibbonGroupSizing.OfficeAdaptive);
                group.Large(PresentationReviewWorkflowPlanner.ProofingCommandId,
                    FreePRibbonText.ReviewSpellingCommand.Label, RibbonCommandIconKind.Spelling,
                    FreePRibbonText.ReviewSpellingCommand.KeyTip);
            });
    }

    private static void AddArrangeControls(RibbonGroupBuilder group)
    {
        group.Large("freep.arrange.group", FreePRibbonText.ArrangeGroupCommand.Label, RibbonCommandIconKind.Group,
            FreePRibbonText.ArrangeGroupCommand.KeyTip);
        group.Medium("freep.arrange.ungroup", FreePRibbonText.ArrangeUngroupCommand.Label, RibbonCommandIconKind.Ungroup,
            FreePRibbonText.ArrangeUngroupCommand.KeyTip);
        group.Medium(ShapeChangePlanner.MenuCommandId, FreePRibbonText.ArrangeChangeShapeCommand.Label,
            RibbonCommandIconKind.RibbonShape, FreePRibbonText.ArrangeChangeShapeCommand.KeyTip,
            dropdown: true, menu: BuildChangeShapeMenu);
        group.Medium(OleActivationPlanner.OpenEmbeddedObjectCommandId,
            FreePRibbonText.OpenEmbeddedObjectCommand.Label, RibbonCommandIconKind.RibbonShape,
            FreePRibbonText.OpenEmbeddedObjectCommand.KeyTip);
        group.IconToggle("freep.arrange.edit-points", FreePRibbonText.ArrangeEditPointsCommand.Label,
            RibbonCommandIconKind.Diamond, FreePRibbonText.ArrangeEditPointsCommand.KeyTip);
        group.Separator();
        group.Medium("freep.arrange.bring-to-front", FreePRibbonText.ArrangeBringToFrontCommand.Label,
            RibbonCommandIconKind.ArrowUp, FreePRibbonText.ArrangeBringToFrontCommand.KeyTip);
        group.Medium("freep.arrange.bring-forward", FreePRibbonText.ArrangeBringForwardCommand.Label,
            RibbonCommandIconKind.ArrowUp, FreePRibbonText.ArrangeBringForwardCommand.KeyTip);
        group.Medium("freep.arrange.send-backward", FreePRibbonText.ArrangeSendBackwardCommand.Label,
            RibbonCommandIconKind.ArrowDown, FreePRibbonText.ArrangeSendBackwardCommand.KeyTip);
        group.Medium("freep.arrange.send-to-back", FreePRibbonText.ArrangeSendToBackCommand.Label,
            RibbonCommandIconKind.ArrowDown, FreePRibbonText.ArrangeSendToBackCommand.KeyTip);
        group.Medium("freep.arrange.flip-horizontal", FreePRibbonText.ArrangeFlipHorizontalCommand.Label,
            RibbonCommandIconKind.ArrowLeftRight, FreePRibbonText.ArrangeFlipHorizontalCommand.KeyTip);
        group.Medium("freep.arrange.flip-vertical", FreePRibbonText.ArrangeFlipVerticalCommand.Label,
            RibbonCommandIconKind.Align, FreePRibbonText.ArrangeFlipVerticalCommand.KeyTip);
        group.Medium("freep.arrange.rotate-left-90", FreePRibbonText.ArrangeRotateLeft90Command.Label,
            RibbonCommandIconKind.Rotate, FreePRibbonText.ArrangeRotateLeft90Command.KeyTip);
        group.Medium("freep.arrange.rotate-right-90", FreePRibbonText.ArrangeRotateRight90Command.Label,
            RibbonCommandIconKind.Rotate, FreePRibbonText.ArrangeRotateRight90Command.KeyTip);
        group.Medium(RotationOptionsPlanner.CommandId, FreePRibbonText.ArrangeRotationOptionsCommand.Label,
            RibbonCommandIconKind.Rotate, FreePRibbonText.ArrangeRotationOptionsCommand.KeyTip);
        group.Separator();
        group.Medium("freep.arrange.align-left", FreePRibbonText.ArrangeAlignLeftCommand.Label,
            RibbonCommandIconKind.AlignLeft, FreePRibbonText.ArrangeAlignLeftCommand.KeyTip);
        group.Medium("freep.arrange.align-center-h", FreePRibbonText.ArrangeAlignCenterHorizontalCommand.Label,
            RibbonCommandIconKind.AlignCenter, FreePRibbonText.ArrangeAlignCenterHorizontalCommand.KeyTip);
        group.Medium("freep.arrange.align-right", FreePRibbonText.ArrangeAlignRightCommand.Label,
            RibbonCommandIconKind.AlignRight, FreePRibbonText.ArrangeAlignRightCommand.KeyTip);
        group.Medium("freep.arrange.align-top", FreePRibbonText.ArrangeAlignTopCommand.Label,
            RibbonCommandIconKind.ArrowUp, FreePRibbonText.ArrangeAlignTopCommand.KeyTip);
        group.Medium("freep.arrange.align-middle", FreePRibbonText.ArrangeAlignMiddleCommand.Label,
            RibbonCommandIconKind.Align, FreePRibbonText.ArrangeAlignMiddleCommand.KeyTip);
        group.Medium("freep.arrange.align-bottom", FreePRibbonText.ArrangeAlignBottomCommand.Label,
            RibbonCommandIconKind.ArrowDown, FreePRibbonText.ArrangeAlignBottomCommand.KeyTip);
        group.Medium("freep.arrange.align-left-to-slide", FreePRibbonText.ArrangeAlignLeftToSlideCommand.Label,
            RibbonCommandIconKind.AlignLeft, FreePRibbonText.ArrangeAlignLeftToSlideCommand.KeyTip);
        group.Medium("freep.arrange.align-center-h-to-slide", FreePRibbonText.ArrangeAlignCenterHorizontalToSlideCommand.Label,
            RibbonCommandIconKind.AlignCenter, FreePRibbonText.ArrangeAlignCenterHorizontalToSlideCommand.KeyTip);
        group.Medium("freep.arrange.align-right-to-slide", FreePRibbonText.ArrangeAlignRightToSlideCommand.Label,
            RibbonCommandIconKind.AlignRight, FreePRibbonText.ArrangeAlignRightToSlideCommand.KeyTip);
        group.Medium("freep.arrange.align-top-to-slide", FreePRibbonText.ArrangeAlignTopToSlideCommand.Label,
            RibbonCommandIconKind.ArrowUp, FreePRibbonText.ArrangeAlignTopToSlideCommand.KeyTip);
        group.Medium("freep.arrange.align-middle-to-slide", FreePRibbonText.ArrangeAlignMiddleToSlideCommand.Label,
            RibbonCommandIconKind.Align, FreePRibbonText.ArrangeAlignMiddleToSlideCommand.KeyTip);
        group.Medium("freep.arrange.align-bottom-to-slide", FreePRibbonText.ArrangeAlignBottomToSlideCommand.Label,
            RibbonCommandIconKind.ArrowDown, FreePRibbonText.ArrangeAlignBottomToSlideCommand.KeyTip);
        group.Separator();
        group.Medium("freep.arrange.distribute-h", FreePRibbonText.ArrangeDistributeHorizontalCommand.Label,
            RibbonCommandIconKind.AlignCenter, FreePRibbonText.ArrangeDistributeHorizontalCommand.KeyTip);
        group.Medium("freep.arrange.distribute-v", FreePRibbonText.ArrangeDistributeVerticalCommand.Label,
            RibbonCommandIconKind.Align, FreePRibbonText.ArrangeDistributeVerticalCommand.KeyTip);
        group.Medium("freep.arrange.distribute-h-to-slide", FreePRibbonText.ArrangeDistributeHorizontalToSlideCommand.Label,
            RibbonCommandIconKind.AlignCenter, FreePRibbonText.ArrangeDistributeHorizontalToSlideCommand.KeyTip);
        group.Medium("freep.arrange.distribute-v-to-slide", FreePRibbonText.ArrangeDistributeVerticalToSlideCommand.Label,
            RibbonCommandIconKind.Align, FreePRibbonText.ArrangeDistributeVerticalToSlideCommand.KeyTip);
    }

    private static void BuildChangeShapeMenu(RibbonMenuBuilder menu)
    {
        menu.Item(ShapeChangePlanner.RectangleCommandId,
            FreePRibbonText.ArrangeChangeShapeRectangleCommand.Label,
            FreePRibbonText.ArrangeChangeShapeRectangleCommand.KeyTip);
        menu.Item(ShapeChangePlanner.RoundedRectangleCommandId,
            FreePRibbonText.ShapeRoundedRectangleLabel,
            FreePRibbonText.ShapeRoundedRectangleKeyTip);
        menu.Item(ShapeChangePlanner.EllipseCommandId,
            FreePRibbonText.ArrangeChangeShapeEllipseCommand.Label,
            FreePRibbonText.ArrangeChangeShapeEllipseCommand.KeyTip);
        menu.Item(ShapeChangePlanner.TriangleCommandId,
            FreePRibbonText.ArrangeChangeShapeTriangleCommand.Label,
            FreePRibbonText.ArrangeChangeShapeTriangleCommand.KeyTip);
        menu.Item(ShapeChangePlanner.DiamondCommandId,
            FreePRibbonText.ArrangeChangeShapeDiamondCommand.Label,
            FreePRibbonText.ArrangeChangeShapeDiamondCommand.KeyTip);
        menu.Item(ShapeChangePlanner.RightArrowCommandId,
            FreePRibbonText.ArrangeChangeShapeRightArrowCommand.Label,
            FreePRibbonText.ArrangeChangeShapeRightArrowCommand.KeyTip);
        menu.Item(ShapeChangePlanner.HexagonCommandId,
            FreePRibbonText.ShapeHexagonLabel,
            FreePRibbonText.ShapeHexagonKeyTip);
        menu.Item(ShapeChangePlanner.ParallelogramCommandId,
            FreePRibbonText.ShapeParallelogramLabel,
            FreePRibbonText.ShapeParallelogramKeyTip);
        menu.Item(ShapeChangePlanner.TrapezoidCommandId,
            FreePRibbonText.ShapeTrapezoidLabel,
            FreePRibbonText.ShapeTrapezoidKeyTip);
        menu.Item(ShapeChangePlanner.LeftArrowCommandId,
            FreePRibbonText.ShapeLeftArrowLabel,
            FreePRibbonText.ShapeLeftArrowKeyTip);
        menu.Item(ShapeChangePlanner.Star5CommandId,
            FreePRibbonText.ShapeStar5Label,
            FreePRibbonText.ShapeStar5KeyTip);
        menu.Item(ShapeChangePlanner.UpArrowCommandId,
            FreePRibbonText.ShapeUpArrowLabel,
            FreePRibbonText.ShapeUpArrowKeyTip);
        menu.Item(ShapeChangePlanner.DownArrowCommandId,
            FreePRibbonText.ShapeDownArrowLabel,
            FreePRibbonText.ShapeDownArrowKeyTip);
        menu.Item(ShapeChangePlanner.CrossCommandId,
            FreePRibbonText.ArrangeChangeShapeCrossCommand.Label,
            FreePRibbonText.ArrangeChangeShapeCrossCommand.KeyTip);
        menu.Item(ShapeChangePlanner.PlusSignCommandId,
            FreePRibbonText.ArrangeChangeShapePlusSignCommand.Label,
            FreePRibbonText.ArrangeChangeShapePlusSignCommand.KeyTip);
        menu.Item(ShapeChangePlanner.PentagonCommandId, FreePRibbonText.ShapePentagonLabel, FreePRibbonText.ShapePentagonKeyTip);
        menu.Item(ShapeChangePlanner.OctagonCommandId, FreePRibbonText.ShapeOctagonLabel, FreePRibbonText.ShapeOctagonKeyTip);
        menu.Item(ShapeChangePlanner.LeftRightArrowCommandId, FreePRibbonText.ShapeLeftRightArrowLabel, FreePRibbonText.ShapeLeftRightArrowKeyTip);
        menu.Item(ShapeChangePlanner.UpDownArrowCommandId, FreePRibbonText.ShapeUpDownArrowLabel, FreePRibbonText.ShapeUpDownArrowKeyTip);
        menu.Item(ShapeChangePlanner.Star8CommandId, FreePRibbonText.ShapeStar8Label, FreePRibbonText.ShapeStar8KeyTip);
        menu.Item(ShapeChangePlanner.ChevronCommandId, FreePRibbonText.ShapeChevronLabel, FreePRibbonText.ShapeChevronKeyTip);
        menu.Item(ShapeChangePlanner.HomePlateCommandId, FreePRibbonText.ShapeHomePlateLabel, FreePRibbonText.ShapeHomePlateKeyTip);
        menu.Item(ShapeChangePlanner.RightTriangleCommandId, FreePRibbonText.ShapeRightTriangleLabel, FreePRibbonText.ShapeRightTriangleKeyTip);
        menu.Item(ShapeChangePlanner.MinusSignCommandId, FreePRibbonText.ShapeMinusSignLabel, FreePRibbonText.ShapeMinusSignKeyTip);
        menu.Item(ShapeChangePlanner.MultiplySignCommandId, FreePRibbonText.ShapeMultiplySignLabel, FreePRibbonText.ShapeMultiplySignKeyTip);
        menu.Item(ShapeChangePlanner.DivideSignCommandId, FreePRibbonText.ShapeDivideSignLabel, FreePRibbonText.ShapeDivideSignKeyTip);
        menu.Item(ShapeChangePlanner.EqualSignCommandId, FreePRibbonText.ShapeEqualSignLabel, FreePRibbonText.ShapeEqualSignKeyTip);
        menu.Item(ShapeChangePlanner.NotEqualSignCommandId, FreePRibbonText.ShapeNotEqualSignLabel, FreePRibbonText.ShapeNotEqualSignKeyTip);
        menu.Item(ShapeChangePlanner.WaveCommandId, FreePRibbonText.ShapeWaveLabel, FreePRibbonText.ShapeWaveKeyTip);
        menu.Item(ShapeChangePlanner.RectangularCalloutCommandId, FreePRibbonText.ShapeRectangularCalloutLabel, FreePRibbonText.ShapeRectangularCalloutKeyTip);
        menu.Item(ShapeChangePlanner.RoundedRectangularCalloutCommandId, FreePRibbonText.ShapeRoundedRectangularCalloutLabel, FreePRibbonText.ShapeRoundedRectangularCalloutKeyTip);
        menu.Item(ShapeChangePlanner.OvalCalloutCommandId, FreePRibbonText.ShapeOvalCalloutLabel, FreePRibbonText.ShapeOvalCalloutKeyTip);
        menu.Item(ShapeChangePlanner.ExplosionCommandId, FreePRibbonText.ShapeExplosionLabel, FreePRibbonText.ShapeExplosionKeyTip);
        menu.Item(ShapeChangePlanner.RibbonCommandId, FreePRibbonText.ShapeRibbonLabel, FreePRibbonText.ShapeRibbonKeyTip);
        menu.Item(ShapeChangePlanner.FlowchartProcessCommandId, FreePRibbonText.ShapeFlowchartProcessLabel, FreePRibbonText.ShapeFlowchartProcessKeyTip);
        menu.Item(ShapeChangePlanner.FlowchartDecisionCommandId, FreePRibbonText.ShapeFlowchartDecisionLabel, FreePRibbonText.ShapeFlowchartDecisionKeyTip);
        menu.Item(ShapeChangePlanner.FlowchartDataCommandId, FreePRibbonText.ShapeFlowchartDataLabel, FreePRibbonText.ShapeFlowchartDataKeyTip);
        menu.Item(ShapeChangePlanner.FlowchartPredefinedProcessCommandId, FreePRibbonText.ShapeFlowchartPredefinedProcessLabel, FreePRibbonText.ShapeFlowchartPredefinedProcessKeyTip);
        menu.Item(ShapeChangePlanner.FlowchartDocumentCommandId, FreePRibbonText.ShapeFlowchartDocumentLabel, FreePRibbonText.ShapeFlowchartDocumentKeyTip);
        menu.Item(ShapeChangePlanner.FlowchartTerminatorCommandId, FreePRibbonText.ShapeFlowchartTerminatorLabel, FreePRibbonText.ShapeFlowchartTerminatorKeyTip);
        menu.Item(ShapeChangePlanner.LineCalloutCommandId, FreePRibbonText.ShapeLineCalloutLabel, FreePRibbonText.ShapeLineCalloutKeyTip);
        menu.Item(ShapeChangePlanner.CylinderCommandId, FreePRibbonText.ShapeCylinderLabel, FreePRibbonText.ShapeCylinderKeyTip);
        menu.Item(ShapeChangePlanner.ChordCommandId, FreePRibbonText.ShapeChordLabel, FreePRibbonText.ShapeChordKeyTip);
        menu.Item(ShapeChangePlanner.HeartCommandId, FreePRibbonText.ShapeHeartLabel, FreePRibbonText.ShapeHeartKeyTip);
    }

    private static void AddInsertGroups(RibbonTabBuilder tab)
    {
        // PowerPoint exposes this backed action at the leading edge of both Home and Insert.
        // It is one command route rendered twice, not a duplicate action implementation.
        tab.Group("slides", FreePRibbonText.SlidesGroupLabel, FreePRibbonText.SlidesGroupKeyTip, 110, group =>
        {
            group.Sizing(RibbonGroupSizing.OfficeAdaptive);
            group.Large("freep.new-slide", FreePRibbonText.NewSlideLabel, RibbonCommandIconKind.Insert,
                FreePRibbonText.NewSlideKeyTip);
        });
        tab.Group("tables", FreePRibbonText.TablesGroupLabel, FreePRibbonText.TablesGroupKeyTip, 95, group =>
        {
            group.Large("freep.insert-table-3x3", FreePRibbonText.InsertTable3x3Label, RibbonCommandIconKind.Table, FreePRibbonText.InsertTable3x3KeyTip);
            group.Medium("freep.insert-table-2x2", FreePRibbonText.InsertTable2x2Label, RibbonCommandIconKind.Table, FreePRibbonText.InsertTable2x2KeyTip);
            group.Medium("freep.insert-table-4x4", FreePRibbonText.InsertTable4x4Label, RibbonCommandIconKind.Table, FreePRibbonText.InsertTable4x4KeyTip);
        });
        // Keep the backed image picker beside Tables, matching PowerPoint's leading Insert hierarchy.
        // The group id remains stable so the existing command registry and adaptive renderer bindings
        // continue to expose the same Picture route.
        tab.Group("illustrations", FreePRibbonText.ImagesGroupLabel, FreePRibbonText.ImagesGroupKeyTip, 94, group =>
        {
            group.Sizing(RibbonGroupSizing.OfficeAdaptive);
            group.Large("freep.picture", FreePRibbonText.PictureLabel, RibbonCommandIconKind.Picture, FreePRibbonText.PictureKeyTip);
        });
        tab.Group("charts", FreePRibbonText.ChartsGroupLabel, FreePRibbonText.ChartsGroupKeyTip, 93, group =>
        {
            // The chart catalog deliberately exposes every modeled chart command. Compact it to
            // direct icons before overflow so a narrow Insert tab remains scan-friendly while
            // retaining the complete chart menu behind the collapsed group.
            group.Sizing(RibbonGroupSizing.OfficeIconAdaptive);
            group.Medium("freep.insert-chart-column", FreePRibbonText.InsertChartColumnLabel, RibbonCommandIconKind.ChartColumn, FreePRibbonText.InsertChartColumnKeyTip);
            group.Medium("freep.insert-chart-bar", FreePRibbonText.InsertChartBarLabel, RibbonCommandIconKind.ChartColumn, FreePRibbonText.InsertChartBarKeyTip);
            group.Medium("freep.insert-chart-line", FreePRibbonText.InsertChartLineLabel, RibbonCommandIconKind.ChartLine, FreePRibbonText.InsertChartLineKeyTip);
            group.Medium("freep.insert-chart-pie", FreePRibbonText.InsertChartPieLabel, RibbonCommandIconKind.ChartPie, FreePRibbonText.InsertChartPieKeyTip);
            group.Medium(SlideObjectInsertionPlanner.ChartOfPieCommandId,
                FreePRibbonText.InsertChartOfPieLabel, RibbonCommandIconKind.ChartPie,
                FreePRibbonText.InsertChartOfPieKeyTip);
            group.Medium(SlideObjectInsertionPlanner.ChartColumnStackedCommandId,
                FreePRibbonText.InsertChartColumnStackedLabel, RibbonCommandIconKind.ChartColumn,
                FreePRibbonText.InsertChartColumnStackedKeyTip);
            group.Medium(SlideObjectInsertionPlanner.ChartColumnStacked100CommandId,
                FreePRibbonText.InsertChartColumnStacked100Label, RibbonCommandIconKind.ChartColumn,
                FreePRibbonText.InsertChartColumnStacked100KeyTip);
            group.Medium(SlideObjectInsertionPlanner.ChartBarStackedCommandId,
                FreePRibbonText.InsertChartBarStackedLabel, RibbonCommandIconKind.ChartColumn,
                FreePRibbonText.InsertChartBarStackedKeyTip);
            group.Medium(SlideObjectInsertionPlanner.ChartBarStacked100CommandId,
                FreePRibbonText.InsertChartBarStacked100Label, RibbonCommandIconKind.ChartColumn,
                FreePRibbonText.InsertChartBarStacked100KeyTip);
            group.Medium(SlideObjectInsertionPlanner.ChartLineMarkersCommandId,
                FreePRibbonText.InsertChartLineMarkersLabel, RibbonCommandIconKind.ChartLine,
                FreePRibbonText.InsertChartLineMarkersKeyTip);
            group.Medium(SlideObjectInsertionPlanner.ChartAreaCommandId,
                FreePRibbonText.InsertChartAreaLabel, RibbonCommandIconKind.ChartLine,
                FreePRibbonText.InsertChartAreaKeyTip);
            group.Medium(SlideObjectInsertionPlanner.ChartAreaStackedCommandId,
                FreePRibbonText.InsertChartAreaStackedLabel, RibbonCommandIconKind.ChartLine,
                FreePRibbonText.InsertChartAreaStackedKeyTip);
            group.Medium(SlideObjectInsertionPlanner.ChartScatterCommandId,
                FreePRibbonText.InsertChartScatterLabel, RibbonCommandIconKind.ChartLine,
                FreePRibbonText.InsertChartScatterKeyTip);
            group.Medium(SlideObjectInsertionPlanner.ChartDoughnutCommandId,
                FreePRibbonText.InsertChartDoughnutLabel, RibbonCommandIconKind.ChartPie,
                FreePRibbonText.InsertChartDoughnutKeyTip);
            group.Medium(SlideObjectInsertionPlanner.ChartRadarCommandId,
                FreePRibbonText.InsertChartRadarLabel, RibbonCommandIconKind.ChartLine,
                FreePRibbonText.InsertChartRadarKeyTip);
            group.Medium(SlideObjectInsertionPlanner.ChartBubbleCommandId,
                FreePRibbonText.InsertChartBubbleLabel, RibbonCommandIconKind.ChartPie,
                FreePRibbonText.InsertChartBubbleKeyTip);
            group.Medium(SlideObjectInsertionPlanner.ChartStockCommandId,
                FreePRibbonText.InsertChartStockLabel, RibbonCommandIconKind.ChartLine,
                FreePRibbonText.InsertChartStockKeyTip);
            group.Medium(SlideObjectInsertionPlanner.ChartSurfaceCommandId,
                FreePRibbonText.InsertChartSurfaceLabel, RibbonCommandIconKind.ChartColumn,
                FreePRibbonText.InsertChartSurfaceKeyTip);
            group.Medium(SlideObjectInsertionPlanner.ChartSurface3DCommandId,
                FreePRibbonText.InsertChartSurface3DLabel, RibbonCommandIconKind.ChartColumn,
                FreePRibbonText.InsertChartSurface3DKeyTip);
            group.Medium(SlideObjectInsertionPlanner.ChartFunnelCommandId,
                FreePRibbonText.InsertChartFunnelLabel, RibbonCommandIconKind.ChartColumn,
                FreePRibbonText.InsertChartFunnelKeyTip);
            group.Medium(SlideObjectInsertionPlanner.ChartWaterfallCommandId,
                FreePRibbonText.InsertChartWaterfallLabel, RibbonCommandIconKind.ChartColumn,
                FreePRibbonText.InsertChartWaterfallKeyTip);
            group.Medium(SlideObjectInsertionPlanner.ChartComboCommandId,
                FreePRibbonText.InsertChartComboLabel, RibbonCommandIconKind.ChartColumn,
                FreePRibbonText.InsertChartComboKeyTip);
            group.Dropdown(
                ChartDataDialogPlanner.ChangeChartTypeCommandId,
                FreePRibbonText.ChartChangeTypeLabel,
                BuildChartTypeMenu(),
                dropdown => dropdown with
                {
                    PreferredLayout = RibbonCommandLayoutKind.Medium,
                    Icon = new RibbonCommandIcon(RibbonCommandIconKind.ChartColumn),
                    KeyTip = FreePRibbonText.ChartChangeTypeKeyTip
                });
            group.Medium("freep.chart.edit-data", FreePRibbonText.ChartEditDataLabel, RibbonCommandIconKind.ChartTitle, FreePRibbonText.ChartEditDataKeyTip);
            group.Medium(ChartDisplayOptionsPlanner.CommandId, FreePRibbonText.ChartDisplayOptionsLabel, RibbonCommandIconKind.Effects, FreePRibbonText.ChartDisplayOptionsKeyTip);
            group.Medium(ChartAxisOptionsPlanner.CommandId, FreePRibbonText.ChartAxisOptionsLabel, RibbonCommandIconKind.ChartTitle, FreePRibbonText.ChartAxisOptionsKeyTip);
            group.Medium(ChartSeriesOptionsPlanner.CommandId, FreePRibbonText.ChartSeriesOptionsLabel, RibbonCommandIconKind.Effects, FreePRibbonText.ChartSeriesOptionsKeyTip);
            group.Medium(ChartPointOptionsPlanner.CommandId, FreePRibbonText.ChartPointOptionsLabel, RibbonCommandIconKind.Effects, FreePRibbonText.ChartPointOptionsKeyTip);
            group.Medium(ChartLayoutOptionsPlanner.CommandId, FreePRibbonText.ChartLayoutOptionsLabel, RibbonCommandIconKind.ChartTitle, FreePRibbonText.ChartLayoutOptionsKeyTip);
            group.Medium(ChartExSeriesLayoutPlanner.CommandId, FreePRibbonText.ChartExSeriesLayoutLabel, RibbonCommandIconKind.ChartTitle, FreePRibbonText.ChartExSeriesLayoutKeyTip);
            group.Medium(ChartDataTableOptionsPlanner.CommandId, FreePRibbonText.ChartDataTableOptionsLabel, RibbonCommandIconKind.ChartColumn, FreePRibbonText.ChartDataTableOptionsKeyTip);
            group.Medium(ChartBubbleOptionsPlanner.CommandId, FreePRibbonText.ChartBubbleOptionsLabel, RibbonCommandIconKind.ChartPie, FreePRibbonText.ChartBubbleOptionsKeyTip);
            group.Medium(ChartPieOptionsPlanner.CommandId, FreePRibbonText.ChartPieOptionsLabel, RibbonCommandIconKind.ChartPie, FreePRibbonText.ChartPieOptionsKeyTip);
            group.Medium(ChartPlotStyleOptionsPlanner.CommandId, FreePRibbonText.ChartPlotStyleOptionsLabel, RibbonCommandIconKind.Effects, FreePRibbonText.ChartPlotStyleOptionsKeyTip);
            group.Medium(Chart3DViewOptionsPlanner.CommandId, FreePRibbonText.Chart3DViewOptionsLabel, RibbonCommandIconKind.ChartColumn, FreePRibbonText.Chart3DViewOptionsKeyTip);
            group.Medium(ChartTextOptionsPlanner.CommandId, FreePRibbonText.ChartTextOptionsLabel, RibbonCommandIconKind.Font, FreePRibbonText.ChartTextOptionsKeyTip);
            group.Medium(ChartAreaOptionsPlanner.CommandId, FreePRibbonText.ChartAreaOptionsLabel, RibbonCommandIconKind.Color, FreePRibbonText.ChartAreaOptionsKeyTip);
            group.Medium(ChartProtectionOptionsPlanner.CommandId, FreePRibbonText.ChartProtectionOptionsLabel, RibbonCommandIconKind.Protect, FreePRibbonText.ChartProtectionOptionsKeyTip);
        });
        tab.Group("smartart-insert", FreePRibbonText.SmartArtLayoutsGroup.Label, FreePRibbonText.SmartArtLayoutsGroup.KeyTip, 91, group =>
        {
            group.Large(SlideObjectInsertionPlanner.SmartArtBasicProcessCommandId,
                FreePRibbonText.SmartArtBasicProcessCommand.Label,
                RibbonCommandIconKind.ArrowRight,
                FreePRibbonText.SmartArtBasicProcessCommand.KeyTip,
                dropdown: true,
                menu: BuildSmartArtInsertMenu);
            group.Medium(SmartArtEditingPlanner.OpenTextPaneCommandId,
                FreePRibbonText.SmartArtTextPaneCommand.Label,
                RibbonCommandIconKind.List,
                FreePRibbonText.SmartArtTextPaneCommand.KeyTip);
        });
        tab.Group("links", FreePRibbonText.LinksGroupLabel, FreePRibbonText.LinksGroupKeyTip, 92, group =>
        {
            group.Large("freep.insert-link", FreePRibbonText.InsertLinkLabel, RibbonCommandIconKind.Link, FreePRibbonText.InsertLinkKeyTip);
            group.Medium(SlideZoomInsertionPlanner.CommandId, FreePRibbonText.InsertSlideZoomLabel,
                RibbonCommandIconKind.Zoom, FreePRibbonText.InsertSlideZoomKeyTip);
            group.Medium(SectionZoomInsertionPlanner.CommandId, FreePRibbonText.InsertSectionZoomLabel,
                RibbonCommandIconKind.Zoom, FreePRibbonText.InsertSectionZoomKeyTip);
            group.Medium(SummaryZoomInsertionPlanner.CommandId, FreePRibbonText.InsertSummaryZoomLabel,
                RibbonCommandIconKind.Zoom, FreePRibbonText.InsertSummaryZoomKeyTip);
            group.Medium(ZoomTargetPlanner.CommandId, FreePRibbonText.ChangeZoomTargetLabel,
                RibbonCommandIconKind.Zoom, FreePRibbonText.ChangeZoomTargetKeyTip);
            group.Medium(SummaryZoomTargetPlanner.CommandId, FreePRibbonText.EditSummaryZoomTargetsLabel,
                RibbonCommandIconKind.Zoom, FreePRibbonText.EditSummaryZoomTargetsKeyTip);
            group.Medium(ZoomObjectPropertiesPlanner.CommandId, FreePRibbonText.FormatZoomLabel,
                RibbonCommandIconKind.Effects, FreePRibbonText.FormatZoomKeyTip);
            group.Medium(ZoomCoverImagePlanner.CommandId, FreePRibbonText.SetZoomCoverImageLabel,
                RibbonCommandIconKind.Picture, FreePRibbonText.SetZoomCoverImageKeyTip);
            group.Medium(ZoomCoverImagePlanner.ResetCommandId, FreePRibbonText.ResetZoomCoverImageLabel,
                RibbonCommandIconKind.Delete, FreePRibbonText.ResetZoomCoverImageKeyTip);
            group.Medium("freep.remove-link", FreePRibbonText.RemoveLinkLabel, RibbonCommandIconKind.Delete, FreePRibbonText.RemoveLinkKeyTip);
        });
        // PowerPoint keeps New Comment directly available on Insert. Reuse the established
        // Review workflow route so both locations add the same presentation comment.
        tab.Group("comments", FreePRibbonText.ReviewCommentsGroup.Label,
            FreePRibbonText.ReviewCommentsGroup.KeyTip, 89, group =>
            {
                group.Sizing(RibbonGroupSizing.OfficeAdaptive);
                group.Medium(PresentationReviewWorkflowPlanner.AddCommentCommandId,
                    FreePRibbonText.ReviewNewCommentCommand.Label, RibbonCommandIconKind.Comment,
                    FreePRibbonText.ReviewNewCommentCommand.KeyTip);
            });
        tab.Group("text", FreePRibbonText.TextGroupLabel, FreePRibbonText.TextGroupKeyTip, 100, group =>
        {
            group.Sizing(RibbonGroupSizing.OfficeAdaptive);
            group.Large("freep.text-box", FreePRibbonText.TextBoxLabel, RibbonCommandIconKind.TextBox, FreePRibbonText.TextBoxKeyTip);
            group.Medium("freep.header-footer", FreePRibbonText.HeaderFooterLabel, RibbonCommandIconKind.HeaderFooter, FreePRibbonText.HeaderFooterKeyTip);
            group.Medium("freep.date-time", FreePRibbonText.DateTimeLabel, RibbonCommandIconKind.Date, FreePRibbonText.DateTimeKeyTip);
            group.Medium("freep.slide-number", FreePRibbonText.SlideNumberLabel, RibbonCommandIconKind.PageNumber, FreePRibbonText.SlideNumberKeyTip);
        });
        tab.Group("media", FreePRibbonText.MediaGroupLabel, FreePRibbonText.MediaGroupKeyTip, 88, group =>
        {
            group.Sizing(RibbonGroupSizing.OfficeAdaptive);
            group.Medium("freep.video", FreePRibbonText.VideoLabel, RibbonCommandIconKind.Picture, FreePRibbonText.VideoKeyTip);
            group.Medium("freep.audio", FreePRibbonText.AudioLabel, RibbonCommandIconKind.Picture, FreePRibbonText.AudioKeyTip);
        });
        tab.Group("shapes-effects", FreePRibbonText.ShapesEffectsGroupLabel,
            FreePRibbonText.ShapesEffectsGroupKeyTip, 65, group =>
        {
            group.Sizing(RibbonGroupSizing.OfficeAdaptive);
            group.Medium(PictureCropAuthoringPlanner.InsetCommandId, FreePRibbonText.PictureCropInsetCommand.Label,
                RibbonCommandIconKind.Picture, FreePRibbonText.PictureCropInsetCommand.KeyTip);
            group.Medium(PictureCropAuthoringPlanner.ResetCommandId, FreePRibbonText.PictureCropResetCommand.Label,
                RibbonCommandIconKind.Picture, FreePRibbonText.PictureCropResetCommand.KeyTip);
            group.Medium(PictureColorEffectAuthoringPlanner.GrayscaleCommandId,
                FreePRibbonText.PictureGrayscaleCommand.Label, RibbonCommandIconKind.Color,
                FreePRibbonText.PictureGrayscaleCommand.KeyTip);
            group.Medium(PictureColorEffectAuthoringPlanner.ResetCommandId,
                FreePRibbonText.PictureEffectsResetCommand.Label, RibbonCommandIconKind.Delete,
                FreePRibbonText.PictureEffectsResetCommand.KeyTip);
            group.Medium(ShapeEffectAuthoringPlanner.NoneCommandId,
                FreePRibbonText.ShapeShadowNoneCommand.Label, RibbonCommandIconKind.Delete,
                FreePRibbonText.ShapeShadowNoneCommand.KeyTip);
            group.Medium(ShapeEffectAuthoringPlanner.SubtleCommandId,
                FreePRibbonText.ShapeShadowSubtleCommand.Label, RibbonCommandIconKind.Effects,
                FreePRibbonText.ShapeShadowSubtleCommand.KeyTip);
            group.Medium(ShapeEffectAuthoringPlanner.OffsetCommandId,
                FreePRibbonText.ShapeShadowOffsetCommand.Label, RibbonCommandIconKind.Effects,
                FreePRibbonText.ShapeShadowOffsetCommand.KeyTip);
            group.Medium(ShapeEffectAuthoringPlanner.GlowNoneCommandId,
                FreePRibbonText.ShapeGlowNoneCommand.Label, RibbonCommandIconKind.Delete,
                FreePRibbonText.ShapeGlowNoneCommand.KeyTip);
            group.Medium(ShapeEffectAuthoringPlanner.GlowSubtleCommandId,
                FreePRibbonText.ShapeGlowSubtleCommand.Label, RibbonCommandIconKind.Effects,
                FreePRibbonText.ShapeGlowSubtleCommand.KeyTip);
            group.Medium(ShapeEffectAuthoringPlanner.GlowStrongCommandId,
                FreePRibbonText.ShapeGlowStrongCommand.Label, RibbonCommandIconKind.Effects,
                FreePRibbonText.ShapeGlowStrongCommand.KeyTip);
            group.Medium(ShapeEffectAuthoringPlanner.SoftEdgeNoneCommandId,
                FreePRibbonText.ShapeSoftEdgeNoneCommand.Label, RibbonCommandIconKind.Delete,
                FreePRibbonText.ShapeSoftEdgeNoneCommand.KeyTip);
            group.Medium(ShapeEffectAuthoringPlanner.SoftEdgeSubtleCommandId,
                FreePRibbonText.ShapeSoftEdgeSubtleCommand.Label, RibbonCommandIconKind.Effects,
                FreePRibbonText.ShapeSoftEdgeSubtleCommand.KeyTip);
            group.Medium(ShapeEffectAuthoringPlanner.SoftEdgeStrongCommandId,
                FreePRibbonText.ShapeSoftEdgeStrongCommand.Label, RibbonCommandIconKind.Effects,
                FreePRibbonText.ShapeSoftEdgeStrongCommand.KeyTip);
            group.Medium(ShapeEffectAuthoringPlanner.BevelNoneCommandId,
                FreePRibbonText.ShapeBevelNoneCommand.Label, RibbonCommandIconKind.Delete,
                FreePRibbonText.ShapeBevelNoneCommand.KeyTip);
            group.Medium(ShapeEffectAuthoringPlanner.BevelSubtleCommandId,
                FreePRibbonText.ShapeBevelSubtleCommand.Label, RibbonCommandIconKind.Effects,
                FreePRibbonText.ShapeBevelSubtleCommand.KeyTip);
            group.Medium(ShapeEffectAuthoringPlanner.BevelStrongCommandId,
                FreePRibbonText.ShapeBevelStrongCommand.Label, RibbonCommandIconKind.Effects,
                FreePRibbonText.ShapeBevelStrongCommand.KeyTip);
            group.Medium(ShapeEffectAuthoringPlanner.Shape3dNoneCommandId,
                FreePRibbonText.Shape3dNoneCommand.Label, RibbonCommandIconKind.Delete,
                FreePRibbonText.Shape3dNoneCommand.KeyTip);
            group.Medium(ShapeEffectAuthoringPlanner.Shape3dSubtleCommandId,
                FreePRibbonText.Shape3dSubtleCommand.Label, RibbonCommandIconKind.Effects,
                FreePRibbonText.Shape3dSubtleCommand.KeyTip);
            group.Medium(ShapeEffectAuthoringPlanner.Shape3dStrongCommandId,
                FreePRibbonText.Shape3dStrongCommand.Label, RibbonCommandIconKind.Effects,
                FreePRibbonText.Shape3dStrongCommand.KeyTip);
            group.Dropdown(
                ShapeTransparencyPlanner.FillCommandId,
                FreePRibbonText.ShapeFillTransparencyCommand.Label,
                BuildShapeTransparencyMenu(ShapeTransparencyTarget.Fill),
                dropdown => dropdown with
                {
                    PreferredLayout = RibbonCommandLayoutKind.Medium,
                    Icon = new RibbonCommandIcon(RibbonCommandIconKind.Fill),
                    KeyTip = FreePRibbonText.ShapeFillTransparencyCommand.KeyTip
                });
            group.Dropdown(
                ShapeTransparencyPlanner.OutlineCommandId,
                FreePRibbonText.ShapeOutlineTransparencyCommand.Label,
                BuildShapeTransparencyMenu(ShapeTransparencyTarget.Outline),
                dropdown => dropdown with
                {
                    PreferredLayout = RibbonCommandLayoutKind.Medium,
                    Icon = new RibbonCommandIcon(RibbonCommandIconKind.Border),
                    KeyTip = FreePRibbonText.ShapeOutlineTransparencyCommand.KeyTip
                });
            group.Medium(OleInsertionPlanner.InsertEmbeddedObjectCommandId,
                FreePRibbonText.InsertEmbeddedObjectCommand.Label, RibbonCommandIconKind.RibbonShape,
                FreePRibbonText.InsertEmbeddedObjectCommand.KeyTip);
            group.Medium("freep.shape-rectangle", FreePRibbonText.ShapeRectangleLabel, RibbonCommandIconKind.Rectangle, FreePRibbonText.ShapeRectangleKeyTip);
            group.Medium(SlideObjectInsertionPlanner.RoundedRectangleCommandId, FreePRibbonText.ShapeRoundedRectangleLabel,
                RibbonCommandIconKind.Rectangle, FreePRibbonText.ShapeRoundedRectangleKeyTip);
            group.Medium("freep.shape-ellipse", FreePRibbonText.ShapeEllipseLabel, RibbonCommandIconKind.Ellipse, FreePRibbonText.ShapeEllipseKeyTip);
            group.Medium(SlideObjectInsertionPlanner.TriangleCommandId, FreePRibbonText.ShapeTriangleLabel,
                RibbonCommandIconKind.Triangle, FreePRibbonText.ShapeTriangleKeyTip);
            group.Medium(SlideObjectInsertionPlanner.DiamondCommandId, FreePRibbonText.ShapeDiamondLabel,
                RibbonCommandIconKind.Diamond, FreePRibbonText.ShapeDiamondKeyTip);
            group.Medium(SlideObjectInsertionPlanner.HexagonCommandId, FreePRibbonText.ShapeHexagonLabel,
                RibbonCommandIconKind.Pentagon, FreePRibbonText.ShapeHexagonKeyTip);
            group.Medium(SlideObjectInsertionPlanner.ParallelogramCommandId, FreePRibbonText.ShapeParallelogramLabel,
                RibbonCommandIconKind.Diamond, FreePRibbonText.ShapeParallelogramKeyTip);
            group.Medium(SlideObjectInsertionPlanner.TrapezoidCommandId, FreePRibbonText.ShapeTrapezoidLabel,
                RibbonCommandIconKind.Pentagon, FreePRibbonText.ShapeTrapezoidKeyTip);
            group.Medium(SlideObjectInsertionPlanner.LeftArrowCommandId, FreePRibbonText.ShapeLeftArrowLabel,
                RibbonCommandIconKind.ArrowLeft, FreePRibbonText.ShapeLeftArrowKeyTip);
            group.Medium(SlideObjectInsertionPlanner.RightArrowCommandId, FreePRibbonText.ShapeRightArrowLabel,
                RibbonCommandIconKind.ArrowRight, FreePRibbonText.ShapeRightArrowKeyTip);
            group.Medium(SlideObjectInsertionPlanner.UpArrowCommandId, FreePRibbonText.ShapeUpArrowLabel,
                RibbonCommandIconKind.ArrowUp, FreePRibbonText.ShapeUpArrowKeyTip);
            group.Medium(SlideObjectInsertionPlanner.DownArrowCommandId, FreePRibbonText.ShapeDownArrowLabel,
                RibbonCommandIconKind.ArrowDown, FreePRibbonText.ShapeDownArrowKeyTip);
            group.Medium(SlideObjectInsertionPlanner.Star5CommandId, FreePRibbonText.ShapeStar5Label,
                RibbonCommandIconKind.Star, FreePRibbonText.ShapeStar5KeyTip);
            group.Medium(SlideObjectInsertionPlanner.CrossCommandId, FreePRibbonText.ShapeCrossLabel,
                RibbonCommandIconKind.Cross, FreePRibbonText.ShapeCrossKeyTip);
            group.Medium(SlideObjectInsertionPlanner.PlusSignCommandId, FreePRibbonText.ShapePlusSignLabel,
                RibbonCommandIconKind.PlusSign, FreePRibbonText.ShapePlusSignKeyTip);
            group.Medium(SlideObjectInsertionPlanner.PentagonCommandId, FreePRibbonText.ShapePentagonLabel,
                RibbonCommandIconKind.Pentagon, FreePRibbonText.ShapePentagonKeyTip);
            group.Medium(SlideObjectInsertionPlanner.OctagonCommandId, FreePRibbonText.ShapeOctagonLabel,
                RibbonCommandIconKind.Octagon, FreePRibbonText.ShapeOctagonKeyTip);
            group.Medium(SlideObjectInsertionPlanner.LeftRightArrowCommandId, FreePRibbonText.ShapeLeftRightArrowLabel,
                RibbonCommandIconKind.ArrowLeftRight, FreePRibbonText.ShapeLeftRightArrowKeyTip);
            group.Medium(SlideObjectInsertionPlanner.UpDownArrowCommandId, FreePRibbonText.ShapeUpDownArrowLabel,
                RibbonCommandIconKind.ArrowUpDown, FreePRibbonText.ShapeUpDownArrowKeyTip);
            group.Medium(SlideObjectInsertionPlanner.Star8CommandId, FreePRibbonText.ShapeStar8Label,
                RibbonCommandIconKind.Star, FreePRibbonText.ShapeStar8KeyTip);
            group.Medium(SlideObjectInsertionPlanner.ChevronCommandId, FreePRibbonText.ShapeChevronLabel,
                RibbonCommandIconKind.Pentagon, FreePRibbonText.ShapeChevronKeyTip);
            group.Medium(SlideObjectInsertionPlanner.HomePlateCommandId, FreePRibbonText.ShapeHomePlateLabel,
                RibbonCommandIconKind.Pentagon, FreePRibbonText.ShapeHomePlateKeyTip);
            group.Medium(SlideObjectInsertionPlanner.RightTriangleCommandId, FreePRibbonText.ShapeRightTriangleLabel,
                RibbonCommandIconKind.Triangle, FreePRibbonText.ShapeRightTriangleKeyTip);
            group.Medium(SlideObjectInsertionPlanner.MinusSignCommandId, FreePRibbonText.ShapeMinusSignLabel,
                RibbonCommandIconKind.MinusSign, FreePRibbonText.ShapeMinusSignKeyTip);
            group.Medium(SlideObjectInsertionPlanner.MultiplySignCommandId, FreePRibbonText.ShapeMultiplySignLabel,
                RibbonCommandIconKind.MultiplySign, FreePRibbonText.ShapeMultiplySignKeyTip);
            group.Medium(SlideObjectInsertionPlanner.DivideSignCommandId, FreePRibbonText.ShapeDivideSignLabel,
                RibbonCommandIconKind.DivideSign, FreePRibbonText.ShapeDivideSignKeyTip);
            group.Medium(SlideObjectInsertionPlanner.EqualSignCommandId, FreePRibbonText.ShapeEqualSignLabel,
                RibbonCommandIconKind.EqualSign, FreePRibbonText.ShapeEqualSignKeyTip);
            group.Medium(SlideObjectInsertionPlanner.NotEqualSignCommandId, FreePRibbonText.ShapeNotEqualSignLabel,
                RibbonCommandIconKind.NotEqualSign, FreePRibbonText.ShapeNotEqualSignKeyTip);
            group.Medium(SlideObjectInsertionPlanner.WaveCommandId, FreePRibbonText.ShapeWaveLabel,
                RibbonCommandIconKind.Wave, FreePRibbonText.ShapeWaveKeyTip);
            group.Medium(SlideObjectInsertionPlanner.RectangularCalloutCommandId, FreePRibbonText.ShapeRectangularCalloutLabel,
                RibbonCommandIconKind.Callout, FreePRibbonText.ShapeRectangularCalloutKeyTip);
            group.Medium(SlideObjectInsertionPlanner.RoundedRectangularCalloutCommandId, FreePRibbonText.ShapeRoundedRectangularCalloutLabel,
                RibbonCommandIconKind.Callout, FreePRibbonText.ShapeRoundedRectangularCalloutKeyTip);
            group.Medium(SlideObjectInsertionPlanner.OvalCalloutCommandId, FreePRibbonText.ShapeOvalCalloutLabel,
                RibbonCommandIconKind.Callout, FreePRibbonText.ShapeOvalCalloutKeyTip);
            group.Medium(SlideObjectInsertionPlanner.ExplosionCommandId, FreePRibbonText.ShapeExplosionLabel,
                RibbonCommandIconKind.Explosion, FreePRibbonText.ShapeExplosionKeyTip);
            group.Medium(SlideObjectInsertionPlanner.RibbonCommandId, FreePRibbonText.ShapeRibbonLabel,
                RibbonCommandIconKind.RibbonShape, FreePRibbonText.ShapeRibbonKeyTip);
            group.Medium(SlideObjectInsertionPlanner.FlowchartProcessCommandId, FreePRibbonText.ShapeFlowchartProcessLabel,
                RibbonCommandIconKind.FlowchartProcess, FreePRibbonText.ShapeFlowchartProcessKeyTip);
            group.Medium(SlideObjectInsertionPlanner.FlowchartDecisionCommandId, FreePRibbonText.ShapeFlowchartDecisionLabel,
                RibbonCommandIconKind.FlowchartDecision, FreePRibbonText.ShapeFlowchartDecisionKeyTip);
            group.Medium(SlideObjectInsertionPlanner.FlowchartDataCommandId, FreePRibbonText.ShapeFlowchartDataLabel,
                RibbonCommandIconKind.FlowchartData, FreePRibbonText.ShapeFlowchartDataKeyTip);
            group.Medium(SlideObjectInsertionPlanner.FlowchartPredefinedProcessCommandId, FreePRibbonText.ShapeFlowchartPredefinedProcessLabel,
                RibbonCommandIconKind.FlowchartProcess, FreePRibbonText.ShapeFlowchartPredefinedProcessKeyTip);
            group.Medium(SlideObjectInsertionPlanner.FlowchartDocumentCommandId, FreePRibbonText.ShapeFlowchartDocumentLabel,
                RibbonCommandIconKind.FlowchartDocument, FreePRibbonText.ShapeFlowchartDocumentKeyTip);
            group.Medium(SlideObjectInsertionPlanner.FlowchartTerminatorCommandId, FreePRibbonText.ShapeFlowchartTerminatorLabel,
                RibbonCommandIconKind.FlowchartTerminator, FreePRibbonText.ShapeFlowchartTerminatorKeyTip);
            group.Medium(SlideObjectInsertionPlanner.LineCalloutCommandId, FreePRibbonText.ShapeLineCalloutLabel,
                RibbonCommandIconKind.LineCallout, FreePRibbonText.ShapeLineCalloutKeyTip);
            group.Medium(SlideObjectInsertionPlanner.CylinderCommandId, FreePRibbonText.ShapeCylinderLabel,
                RibbonCommandIconKind.Rectangle, FreePRibbonText.ShapeCylinderKeyTip);
            group.Medium(SlideObjectInsertionPlanner.ChordCommandId, FreePRibbonText.ShapeChordLabel,
                RibbonCommandIconKind.Diamond, FreePRibbonText.ShapeChordKeyTip);
            group.Medium(SlideObjectInsertionPlanner.HeartCommandId, FreePRibbonText.ShapeHeartLabel,
                RibbonCommandIconKind.RibbonShape, FreePRibbonText.ShapeHeartKeyTip);
            group.Medium(SlideObjectInsertionPlanner.ConnectorCommandId, FreePRibbonText.ConnectorLabel,
                RibbonCommandIconKind.Line, FreePRibbonText.ConnectorKeyTip);
            group.Medium(SlideObjectInsertionPlanner.ElbowConnectorCommandId, FreePRibbonText.ElbowConnectorLabel,
                RibbonCommandIconKind.Line, FreePRibbonText.ElbowConnectorKeyTip);
            group.Medium(SlideObjectInsertionPlanner.CurvedConnectorCommandId, FreePRibbonText.CurvedConnectorLabel,
                RibbonCommandIconKind.Line, FreePRibbonText.CurvedConnectorKeyTip);
        });
    }

    private static void BuildSmartArtInsertMenu(RibbonMenuBuilder menu)
    {
        var index = 0;
        foreach (var preset in SlideObjectInsertionPlanner.InsertableSmartArtLayouts)
        {
            menu.Item(
                preset == SmartArtLayoutPreset.BasicProcess
                    ? SlideObjectInsertionPlanner.SmartArtBasicProcessCommandId
                    : SlideObjectInsertionPlanner.SmartArtLayoutCommandId(preset),
                SlideObjectInsertionPlanner.SmartArtLayoutDisplayName(preset),
                $"S{++index}");
        }
    }

    private static RibbonMenu BuildShapeTransparencyMenu(ShapeTransparencyTarget target) =>
        new(ShapeTransparencyPlanner.Options.Select((option, index) => new RibbonMenuItem(
            option.Label,
            new RibbonCommandId(ShapeTransparencyPlanner.OptionCommandId(target, option.Percent)),
            KeyTip: (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture))).ToArray());

    private static void AddDesignGroups(RibbonTabBuilder tab)
    {
        tab.Group("themes", FreePRibbonText.ThemesGroup.Label, FreePRibbonText.ThemesGroup.KeyTip, 90, group =>
        {
            // Native theme thumbnails are substantially wider than the semantic buttons they replace.
            // Reserve their real full/compact footprints so both renderers select the compact preview
            // surface before collapsing the adjacent Customize commands.
            group.Sizing(RibbonGroupSizing.OfficeAdaptive with
            {
                Hints = new RibbonWidthHints(470, 130, 130, 64),
                // PowerPoint replaces the wide theme gallery with one titled gallery button at
                // compact widths. Skipping the per-command intermediate presentation keeps that
                // affordance recognizable instead of rendering a generic command overflow.
                SupportedVariants = new[]
                {
                    RibbonAdaptiveGroupState.Full,
                    RibbonAdaptiveGroupState.SmallWithLabels,
                    RibbonAdaptiveGroupState.Collapsed
                }
            });
            group.Large("freep.theme.office", FreePRibbonText.ThemeOfficeCommand.Label, RibbonCommandIconKind.Color, FreePRibbonText.ThemeOfficeCommand.KeyTip);
            group.Medium("freep.theme.berlin", FreePRibbonText.ThemeBerlinCommand.Label, RibbonCommandIconKind.Color, FreePRibbonText.ThemeBerlinCommand.KeyTip);
            group.Medium("freep.theme.facet", FreePRibbonText.ThemeFacetCommand.Label, RibbonCommandIconKind.Color, FreePRibbonText.ThemeFacetCommand.KeyTip);
            group.Medium("freep.theme.ion", FreePRibbonText.ThemeIonCommand.Label, RibbonCommandIconKind.Color, FreePRibbonText.ThemeIonCommand.KeyTip);
            group.Medium("freep.theme.slice", FreePRibbonText.ThemeSliceCommand.Label, RibbonCommandIconKind.Color, FreePRibbonText.ThemeSliceCommand.KeyTip);
        });
        // Native PowerPoint exposes the current theme's palette independently of its typography.
        // Keep that distinction in FreeP as a real color-scheme operation instead of a visual-only
        // replica: scheme-color content retargets while the selected theme's fonts and format data stay intact.
        tab.Group("customize", FreePRibbonText.CustomizeGroup.Label, FreePRibbonText.CustomizeGroup.KeyTip, 95, group =>
        {
            group.Sizing(RibbonGroupSizing.OfficeAdaptive);
            // PowerPoint presents theme variants separately from the Colors picker. FreeP's current
            // variant model is backed by the same color-set operations, so this is a real selection
            // surface rather than a cosmetic duplicate; it preserves the active theme's fonts and
            // format scheme while applying the chosen color variation.
            group.Dropdown(
                "freep.theme-variants.office",
                FreePRibbonText.ThemeVariantsCommand.Label,
                BuildThemeVariantMenu(),
                dropdown => dropdown with
                {
                    PreferredLayout = RibbonCommandLayoutKind.Medium,
                    Icon = new RibbonCommandIcon(RibbonCommandIconKind.Theme),
                    KeyTip = FreePRibbonText.ThemeVariantsCommand.KeyTip,
                });
            group.Dropdown(
                "freep.theme-colors.office",
                FreePRibbonText.ThemeColorsCommand.Label,
                BuildThemeColorMenu(),
                dropdown => dropdown with
                {
                    PreferredLayout = RibbonCommandLayoutKind.Medium,
                    Icon = new RibbonCommandIcon(RibbonCommandIconKind.Color),
                    KeyTip = FreePRibbonText.ThemeColorsCommand.KeyTip,
                });
        });
        tab.Group("slides", FreePRibbonText.SlidesGroupLabel, FreePRibbonText.SlidesGroupKeyTip, 100, group =>
        {
            group.Sizing(RibbonGroupSizing.OfficeAdaptive);
            // PowerPoint keeps Slide Size as one compact menu at narrow widths. The existing
            // commands remain individually reachable inside that menu rather than consuming
            // three wide tiles before the background options can adapt.
            group.Dropdown(
                "freep.slide-size-custom",
                FreePRibbonText.SlideSizeCustomCommand.Label,
                BuildSlideSizeMenu(),
                dropdown => dropdown with
                {
                    PreferredLayout = RibbonCommandLayoutKind.Medium,
                    Icon = new RibbonCommandIcon(RibbonCommandIconKind.Page),
                    KeyTip = FreePRibbonText.SlideSizeCustomCommand.KeyTip,
                });
            group.Medium("freep.background-white", FreePRibbonText.BackgroundWhiteCommand.Label, RibbonCommandIconKind.Fill, FreePRibbonText.BackgroundWhiteCommand.KeyTip);
            group.Medium("freep.background-black", FreePRibbonText.BackgroundBlackCommand.Label, RibbonCommandIconKind.Fill, FreePRibbonText.BackgroundBlackCommand.KeyTip);
            group.Medium("freep.background-blue", FreePRibbonText.BackgroundBlueCommand.Label, RibbonCommandIconKind.Fill, FreePRibbonText.BackgroundBlueCommand.KeyTip);
            group.Medium("freep.background-reset", FreePRibbonText.BackgroundResetCommand.Label, RibbonCommandIconKind.Clear, FreePRibbonText.BackgroundResetCommand.KeyTip);
        });
    }

    private static RibbonMenu BuildThemeColorMenu() =>
        new(
        [
            new RibbonMenuItem(FreePRibbonText.ThemeOfficeCommand.Label, new RibbonCommandId("freep.theme-colors.office"), KeyTip: FreePRibbonText.ThemeOfficeCommand.KeyTip),
            new RibbonMenuItem(FreePRibbonText.ThemeBerlinCommand.Label, new RibbonCommandId("freep.theme-colors.berlin"), KeyTip: FreePRibbonText.ThemeBerlinCommand.KeyTip),
            new RibbonMenuItem(FreePRibbonText.ThemeFacetCommand.Label, new RibbonCommandId("freep.theme-colors.facet"), KeyTip: FreePRibbonText.ThemeFacetCommand.KeyTip),
            new RibbonMenuItem(FreePRibbonText.ThemeIonCommand.Label, new RibbonCommandId("freep.theme-colors.ion"), KeyTip: FreePRibbonText.ThemeIonCommand.KeyTip),
            new RibbonMenuItem(FreePRibbonText.ThemeSliceCommand.Label, new RibbonCommandId("freep.theme-colors.slice"), KeyTip: FreePRibbonText.ThemeSliceCommand.KeyTip),
        ]);

    private static RibbonMenu BuildThemeVariantMenu() => BuildThemeColorMenu();

    private static RibbonMenu BuildSlideSizeMenu() =>
        new(
        [
            new RibbonMenuItem(FreePRibbonText.SlideSizeWidescreenCommand.Label, new RibbonCommandId("freep.slide-size-16x9"), KeyTip: FreePRibbonText.SlideSizeWidescreenCommand.KeyTip),
            new RibbonMenuItem(FreePRibbonText.SlideSizeStandardCommand.Label, new RibbonCommandId("freep.slide-size-4x3"), KeyTip: FreePRibbonText.SlideSizeStandardCommand.KeyTip),
            RibbonMenuItem.Separator(),
            new RibbonMenuItem(FreePRibbonText.SlideSizeCustomCommand.Label, new RibbonCommandId("freep.slide-size-custom"), KeyTip: FreePRibbonText.SlideSizeCustomCommand.KeyTip),
        ]);

    // PowerPoint exposes these editing controls only while a SmartArt graphic is selected.
    // Keeping them out of the blank Design tab makes the normal presentation surface match the
    // native ribbon while preserving every existing SmartArt command on its contextual tab.
    private static void AddSmartArtGroups(RibbonTabBuilder tab)
    {
        tab.Group("smartart-colors", FreePRibbonText.SmartArtColorsGroup.Label, FreePRibbonText.SmartArtColorsGroup.KeyTip, 80, group =>
        {
            group.Dropdown(
                SmartArtAuthoringPlanner.SmartArtColorsGalleryCommandId,
                "Change Colors",
                BuildSmartArtColorGalleryMenu(),
                dropdown => dropdown with
                {
                    PreferredLayout = RibbonCommandLayoutKind.Medium,
                    Icon = new RibbonCommandIcon(RibbonCommandIconKind.Color),
                    KeyTip = "CC"
                });
            group.Medium(SmartArtAuthoringPlanner.ThemeAccentsCommandId,
                FreePRibbonText.SmartArtThemeAccentsCommand.Label, RibbonCommandIconKind.Color,
                FreePRibbonText.SmartArtThemeAccentsCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.SingleAccentCommandId,
                FreePRibbonText.SmartArtSingleAccentCommand.Label, RibbonCommandIconKind.Fill,
                FreePRibbonText.SmartArtSingleAccentCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.MonochromaticAccent2CommandId,
                FreePRibbonText.SmartArtMonochromaticAccent2Command.Label, RibbonCommandIconKind.Fill,
                FreePRibbonText.SmartArtMonochromaticAccent2Command.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.MonochromaticAccent3CommandId,
                FreePRibbonText.SmartArtMonochromaticAccent3Command.Label, RibbonCommandIconKind.Fill,
                FreePRibbonText.SmartArtMonochromaticAccent3Command.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.MonochromaticAccent4CommandId,
                FreePRibbonText.SmartArtMonochromaticAccent4Command.Label, RibbonCommandIconKind.Fill,
                FreePRibbonText.SmartArtMonochromaticAccent4Command.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.MonochromaticAccent5CommandId,
                FreePRibbonText.SmartArtMonochromaticAccent5Command.Label, RibbonCommandIconKind.Fill,
                FreePRibbonText.SmartArtMonochromaticAccent5Command.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.MonochromaticAccent6CommandId,
                FreePRibbonText.SmartArtMonochromaticAccent6Command.Label, RibbonCommandIconKind.Fill,
                FreePRibbonText.SmartArtMonochromaticAccent6Command.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.GrayscaleCommandId,
                FreePRibbonText.SmartArtGrayscaleCommand.Label, RibbonCommandIconKind.Clear,
                FreePRibbonText.SmartArtGrayscaleCommand.KeyTip);
        });
        tab.Group("smartart-layouts", FreePRibbonText.SmartArtLayoutsGroup.Label, FreePRibbonText.SmartArtLayoutsGroup.KeyTip, 80, group =>
        {
            group.Medium(SmartArtAuthoringPlanner.BasicProcessLayoutCommandId,
                FreePRibbonText.SmartArtBasicProcessCommand.Label, RibbonCommandIconKind.ArrowRight,
                FreePRibbonText.SmartArtBasicProcessCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.AccentProcessLayoutCommandId,
                FreePRibbonText.SmartArtAccentProcessCommand.Label, RibbonCommandIconKind.ArrowRight,
                FreePRibbonText.SmartArtAccentProcessCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.AscendingProcessLayoutCommandId,
                FreePRibbonText.SmartArtAscendingProcessCommand.Label, RibbonCommandIconKind.ArrowRight,
                FreePRibbonText.SmartArtAscendingProcessCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.DescendingProcessLayoutCommandId,
                FreePRibbonText.SmartArtDescendingProcessCommand.Label, RibbonCommandIconKind.ArrowRight,
                FreePRibbonText.SmartArtDescendingProcessCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.BasicTimelineLayoutCommandId,
                FreePRibbonText.SmartArtBasicTimelineCommand.Label, RibbonCommandIconKind.ArrowRight,
                FreePRibbonText.SmartArtBasicTimelineCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.CircleAccentTimelineLayoutCommandId,
                FreePRibbonText.SmartArtCircleAccentTimelineCommand.Label, RibbonCommandIconKind.Refresh,
                FreePRibbonText.SmartArtCircleAccentTimelineCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.PhasedProcessLayoutCommandId,
                FreePRibbonText.SmartArtPhasedProcessCommand.Label, RibbonCommandIconKind.ArrowRight,
                FreePRibbonText.SmartArtPhasedProcessCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.StepDownProcessLayoutCommandId,
                FreePRibbonText.SmartArtStepDownProcessCommand.Label, RibbonCommandIconKind.ArrowRight,
                FreePRibbonText.SmartArtStepDownProcessCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.ContinuousBlockProcessLayoutCommandId,
                FreePRibbonText.SmartArtContinuousBlockProcessCommand.Label, RibbonCommandIconKind.ArrowRight,
                FreePRibbonText.SmartArtContinuousBlockProcessCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.SegmentedProcessLayoutCommandId,
                FreePRibbonText.SmartArtSegmentedProcessCommand.Label, RibbonCommandIconKind.ArrowRight,
                FreePRibbonText.SmartArtSegmentedProcessCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.ChevronProcessLayoutCommandId,
                FreePRibbonText.SmartArtChevronProcessCommand.Label, RibbonCommandIconKind.ArrowRight,
                FreePRibbonText.SmartArtChevronProcessCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.BasicChevronProcessLayoutCommandId,
                FreePRibbonText.SmartArtBasicChevronProcessCommand.Label, RibbonCommandIconKind.ArrowRight,
                FreePRibbonText.SmartArtBasicChevronProcessCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.ClosedChevronProcessLayoutCommandId,
                FreePRibbonText.SmartArtClosedChevronProcessCommand.Label, RibbonCommandIconKind.ArrowRight,
                FreePRibbonText.SmartArtClosedChevronProcessCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.BendingProcessLayoutCommandId,
                FreePRibbonText.SmartArtBendingProcessCommand.Label, RibbonCommandIconKind.ArrowRight,
                FreePRibbonText.SmartArtBendingProcessCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.AlternatingProcessLayoutCommandId,
                FreePRibbonText.SmartArtAlternatingProcessCommand.Label, RibbonCommandIconKind.ArrowRight,
                FreePRibbonText.SmartArtAlternatingProcessCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.ArrowRibbonLayoutCommandId,
                FreePRibbonText.SmartArtArrowRibbonCommand.Label, RibbonCommandIconKind.ArrowRight,
                FreePRibbonText.SmartArtArrowRibbonCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.CircleProcessLayoutCommandId,
                FreePRibbonText.SmartArtCircleProcessCommand.Label, RibbonCommandIconKind.Refresh,
                FreePRibbonText.SmartArtCircleProcessCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.CircleArrowProcessLayoutCommandId,
                FreePRibbonText.SmartArtCircleArrowProcessCommand.Label, RibbonCommandIconKind.Refresh,
                FreePRibbonText.SmartArtCircleArrowProcessCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.IncreasingCircleProcessLayoutCommandId,
                FreePRibbonText.SmartArtIncreasingCircleProcessCommand.Label, RibbonCommandIconKind.Refresh,
                FreePRibbonText.SmartArtIncreasingCircleProcessCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.FunnelProcessLayoutCommandId,
                FreePRibbonText.SmartArtFunnelProcessCommand.Label, RibbonCommandIconKind.Rectangle,
                FreePRibbonText.SmartArtFunnelProcessCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.VerticalProcessLayoutCommandId,
                FreePRibbonText.SmartArtVerticalProcessCommand.Label, RibbonCommandIconKind.List,
                FreePRibbonText.SmartArtVerticalProcessCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.VerticalBoxListLayoutCommandId,
                FreePRibbonText.SmartArtVerticalBoxListCommand.Label, RibbonCommandIconKind.List,
                FreePRibbonText.SmartArtVerticalBoxListCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.VerticalBlockListLayoutCommandId,
                FreePRibbonText.SmartArtVerticalBlockListCommand.Label, RibbonCommandIconKind.List,
                FreePRibbonText.SmartArtVerticalBlockListCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.VerticalChevronListLayoutCommandId,
                FreePRibbonText.SmartArtVerticalChevronListCommand.Label, RibbonCommandIconKind.List,
                FreePRibbonText.SmartArtVerticalChevronListCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.VerticalArrowListLayoutCommandId,
                FreePRibbonText.SmartArtVerticalArrowListCommand.Label, RibbonCommandIconKind.ArrowDown,
                FreePRibbonText.SmartArtVerticalArrowListCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.VerticalBulletListLayoutCommandId,
                FreePRibbonText.SmartArtVerticalBulletListCommand.Label, RibbonCommandIconKind.List,
                FreePRibbonText.SmartArtVerticalBulletListCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.HorizontalBulletListLayoutCommandId,
                FreePRibbonText.SmartArtHorizontalBulletListCommand.Label, RibbonCommandIconKind.List,
                FreePRibbonText.SmartArtHorizontalBulletListCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.HorizontalBlockListLayoutCommandId,
                FreePRibbonText.SmartArtHorizontalBlockListCommand.Label, RibbonCommandIconKind.List,
                FreePRibbonText.SmartArtHorizontalBlockListCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.TrapezoidListLayoutCommandId,
                FreePRibbonText.SmartArtTrapezoidListCommand.Label, RibbonCommandIconKind.List,
                FreePRibbonText.SmartArtTrapezoidListCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.GroupedListLayoutCommandId,
                FreePRibbonText.SmartArtGroupedListCommand.Label, RibbonCommandIconKind.List,
                FreePRibbonText.SmartArtGroupedListCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.BasicCycleLayoutCommandId,
                FreePRibbonText.SmartArtBasicCycleCommand.Label, RibbonCommandIconKind.Refresh,
                FreePRibbonText.SmartArtBasicCycleCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.MultidirectionalCycleLayoutCommandId,
                FreePRibbonText.SmartArtMultidirectionalCycleCommand.Label, RibbonCommandIconKind.Refresh,
                FreePRibbonText.SmartArtMultidirectionalCycleCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.Cycle2LayoutCommandId,
                FreePRibbonText.SmartArtCycle2Command.Label, RibbonCommandIconKind.Refresh,
                FreePRibbonText.SmartArtCycle2Command.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.ContinuousCycleLayoutCommandId,
                FreePRibbonText.SmartArtContinuousCycleCommand.Label, RibbonCommandIconKind.Refresh,
                FreePRibbonText.SmartArtContinuousCycleCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.GearCycleLayoutCommandId,
                FreePRibbonText.SmartArtGearCycleCommand.Label, RibbonCommandIconKind.Refresh,
                FreePRibbonText.SmartArtGearCycleCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.TextCycleLayoutCommandId,
                FreePRibbonText.SmartArtTextCycleCommand.Label, RibbonCommandIconKind.Refresh,
                FreePRibbonText.SmartArtTextCycleCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.BlockCycleLayoutCommandId,
                FreePRibbonText.SmartArtBlockCycleCommand.Label, RibbonCommandIconKind.Refresh,
                FreePRibbonText.SmartArtBlockCycleCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.NonDirectionalCycleLayoutCommandId,
                FreePRibbonText.SmartArtNonDirectionalCycleCommand.Label, RibbonCommandIconKind.Refresh,
                FreePRibbonText.SmartArtNonDirectionalCycleCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.BasicBlockListLayoutCommandId,
                FreePRibbonText.SmartArtBasicBlockListCommand.Label, RibbonCommandIconKind.List,
                FreePRibbonText.SmartArtBasicBlockListCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.BasicListLayoutCommandId,
                FreePRibbonText.SmartArtBasicListCommand.Label, RibbonCommandIconKind.List,
                FreePRibbonText.SmartArtBasicListCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.List2LayoutCommandId,
                FreePRibbonText.SmartArtList2Command.Label, RibbonCommandIconKind.List,
                FreePRibbonText.SmartArtList2Command.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.StackedListLayoutCommandId,
                FreePRibbonText.SmartArtStackedListCommand.Label, RibbonCommandIconKind.List,
                FreePRibbonText.SmartArtStackedListCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.DescendingBlockListLayoutCommandId,
                FreePRibbonText.SmartArtDescendingBlockListCommand.Label, RibbonCommandIconKind.List,
                FreePRibbonText.SmartArtDescendingBlockListCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.BasicPyramidLayoutCommandId,
                FreePRibbonText.SmartArtBasicPyramidCommand.Label, RibbonCommandIconKind.Rectangle,
                FreePRibbonText.SmartArtBasicPyramidCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.PyramidListLayoutCommandId,
                FreePRibbonText.SmartArtPyramidListCommand.Label, RibbonCommandIconKind.Rectangle,
                FreePRibbonText.SmartArtPyramidListCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.InvertedPyramidLayoutCommandId,
                FreePRibbonText.SmartArtInvertedPyramidCommand.Label, RibbonCommandIconKind.Rectangle,
                FreePRibbonText.SmartArtInvertedPyramidCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.RadialCycleLayoutCommandId,
                FreePRibbonText.SmartArtRadialCycleCommand.Label, RibbonCommandIconKind.Refresh,
                FreePRibbonText.SmartArtRadialCycleCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.BasicRadialLayoutCommandId,
                FreePRibbonText.SmartArtBasicRadialCommand.Label, RibbonCommandIconKind.Refresh,
                FreePRibbonText.SmartArtBasicRadialCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.RadialClusterLayoutCommandId,
                FreePRibbonText.SmartArtRadialClusterCommand.Label, RibbonCommandIconKind.Refresh,
                FreePRibbonText.SmartArtRadialClusterCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.RadialListLayoutCommandId,
                FreePRibbonText.SmartArtRadialListCommand.Label, RibbonCommandIconKind.Refresh,
                FreePRibbonText.SmartArtRadialListCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.BasicMatrixLayoutCommandId,
                FreePRibbonText.SmartArtBasicMatrixCommand.Label, RibbonCommandIconKind.Grid,
                FreePRibbonText.SmartArtBasicMatrixCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.TitledMatrixLayoutCommandId,
                FreePRibbonText.SmartArtTitledMatrixCommand.Label, RibbonCommandIconKind.Grid,
                FreePRibbonText.SmartArtTitledMatrixCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.GridMatrixLayoutCommandId,
                FreePRibbonText.SmartArtGridMatrixCommand.Label, RibbonCommandIconKind.Grid,
                FreePRibbonText.SmartArtGridMatrixCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.BasicRelationshipLayoutCommandId,
                FreePRibbonText.SmartArtBasicRelationshipCommand.Label, RibbonCommandIconKind.Effects,
                FreePRibbonText.SmartArtBasicRelationshipCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.OpposingIdeasLayoutCommandId,
                FreePRibbonText.SmartArtOpposingIdeasCommand.Label, RibbonCommandIconKind.ArrowRight,
                FreePRibbonText.SmartArtOpposingIdeasCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.ConvergingRadialLayoutCommandId,
                FreePRibbonText.SmartArtConvergingRadialCommand.Label, RibbonCommandIconKind.Refresh,
                FreePRibbonText.SmartArtConvergingRadialCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.DivergingRadialLayoutCommandId,
                FreePRibbonText.SmartArtDivergingRadialCommand.Label, RibbonCommandIconKind.Refresh,
                FreePRibbonText.SmartArtDivergingRadialCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.BasicVennLayoutCommandId,
                FreePRibbonText.SmartArtBasicVennCommand.Label, RibbonCommandIconKind.Effects,
                FreePRibbonText.SmartArtBasicVennCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.RadialVennLayoutCommandId,
                FreePRibbonText.SmartArtRadialVennCommand.Label, RibbonCommandIconKind.Refresh,
                FreePRibbonText.SmartArtRadialVennCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.TargetListLayoutCommandId,
                FreePRibbonText.SmartArtTargetListCommand.Label, RibbonCommandIconKind.List,
                FreePRibbonText.SmartArtTargetListCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.StackedVennLayoutCommandId,
                FreePRibbonText.SmartArtStackedVennCommand.Label, RibbonCommandIconKind.Effects,
                FreePRibbonText.SmartArtStackedVennCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.InterlockingRingsLayoutCommandId,
                FreePRibbonText.SmartArtInterlockingRingsCommand.Label, RibbonCommandIconKind.Effects,
                FreePRibbonText.SmartArtInterlockingRingsCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.BasicHierarchyLayoutCommandId,
                FreePRibbonText.SmartArtBasicHierarchyCommand.Label, RibbonCommandIconKind.List,
                FreePRibbonText.SmartArtBasicHierarchyCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.Hierarchy3LayoutCommandId,
                FreePRibbonText.SmartArtHierarchy3Command.Label, RibbonCommandIconKind.List,
                FreePRibbonText.SmartArtHierarchy3Command.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.HorizontalHierarchyLayoutCommandId,
                FreePRibbonText.SmartArtHorizontalHierarchyCommand.Label, RibbonCommandIconKind.List,
                FreePRibbonText.SmartArtHorizontalHierarchyCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.OrgChartLayoutCommandId,
                FreePRibbonText.SmartArtOrgChartCommand.Label, RibbonCommandIconKind.List,
                FreePRibbonText.SmartArtOrgChartCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.NameAndTitleOrgChartLayoutCommandId,
                FreePRibbonText.SmartArtNameAndTitleOrgChartCommand.Label, RibbonCommandIconKind.List,
                FreePRibbonText.SmartArtNameAndTitleOrgChartCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.PictureCaptionListLayoutCommandId,
                FreePRibbonText.SmartArtPictureCaptionListCommand.Label, RibbonCommandIconKind.Picture,
                FreePRibbonText.SmartArtPictureCaptionListCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.PictureAccentListLayoutCommandId,
                FreePRibbonText.SmartArtPictureAccentListCommand.Label, RibbonCommandIconKind.Picture,
                FreePRibbonText.SmartArtPictureAccentListCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.PictureStackLayoutCommandId,
                FreePRibbonText.SmartArtPictureStackCommand.Label, RibbonCommandIconKind.Picture,
                FreePRibbonText.SmartArtPictureStackCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.PictureLineupLayoutCommandId,
                FreePRibbonText.SmartArtPictureLineupCommand.Label, RibbonCommandIconKind.Picture,
                FreePRibbonText.SmartArtPictureLineupCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.PictureStripsLayoutCommandId,
                FreePRibbonText.SmartArtPictureStripsCommand.Label, RibbonCommandIconKind.Picture,
                FreePRibbonText.SmartArtPictureStripsCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.VerticalPictureListLayoutCommandId,
                FreePRibbonText.SmartArtVerticalPictureListCommand.Label, RibbonCommandIconKind.Picture,
                FreePRibbonText.SmartArtVerticalPictureListCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.ContinuousPictureListLayoutCommandId,
                FreePRibbonText.SmartArtContinuousPictureListCommand.Label, RibbonCommandIconKind.Picture,
                FreePRibbonText.SmartArtContinuousPictureListCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.PictureGridLayoutCommandId,
                FreePRibbonText.SmartArtPictureGridCommand.Label, RibbonCommandIconKind.Picture,
                FreePRibbonText.SmartArtPictureGridCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.ThemePictureGridLayoutCommandId,
                FreePRibbonText.SmartArtThemePictureGridCommand.Label, RibbonCommandIconKind.Picture,
                FreePRibbonText.SmartArtThemePictureGridCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.PictureAccentProcessLayoutCommandId,
                FreePRibbonText.SmartArtPictureAccentProcessCommand.Label, RibbonCommandIconKind.Picture,
                FreePRibbonText.SmartArtPictureAccentProcessCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.LabeledHierarchyLayoutCommandId,
                FreePRibbonText.SmartArtLabeledHierarchyCommand.Label, RibbonCommandIconKind.List,
                FreePRibbonText.SmartArtLabeledHierarchyCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.TableHierarchyLayoutCommandId,
                FreePRibbonText.SmartArtTableHierarchyCommand.Label, RibbonCommandIconKind.Grid,
                FreePRibbonText.SmartArtTableHierarchyCommand.KeyTip);
        });
        tab.Group("smartart-styles", FreePRibbonText.SmartArtStylesGroup.Label, FreePRibbonText.SmartArtStylesGroup.KeyTip, 80, group =>
        {
            group.Medium(SmartArtAuthoringPlanner.SimpleQuickStyleCommandId,
                FreePRibbonText.SmartArtSimpleStyleCommand.Label, RibbonCommandIconKind.Rectangle,
                FreePRibbonText.SmartArtSimpleStyleCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.ModerateQuickStyleCommandId,
                FreePRibbonText.SmartArtModerateStyleCommand.Label, RibbonCommandIconKind.Effects,
                FreePRibbonText.SmartArtModerateStyleCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.IntenseQuickStyleCommandId,
                FreePRibbonText.SmartArtIntenseStyleCommand.Label, RibbonCommandIconKind.Effects,
                FreePRibbonText.SmartArtIntenseStyleCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.SubtleQuickStyleCommandId,
                FreePRibbonText.SmartArtSubtleStyleCommand.Label, RibbonCommandIconKind.Rectangle,
                FreePRibbonText.SmartArtSubtleStyleCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.SoftEdgeQuickStyleCommandId,
                FreePRibbonText.SmartArtSoftEdgeStyleCommand.Label, RibbonCommandIconKind.Effects,
                FreePRibbonText.SmartArtSoftEdgeStyleCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.InsertQuickStyleCommandId,
                FreePRibbonText.SmartArtInsertStyleCommand.Label, RibbonCommandIconKind.Effects,
                FreePRibbonText.SmartArtInsertStyleCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.CartoonQuickStyleCommandId,
                FreePRibbonText.SmartArtCartoonStyleCommand.Label, RibbonCommandIconKind.Effects,
                FreePRibbonText.SmartArtCartoonStyleCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.PowderQuickStyleCommandId,
                FreePRibbonText.SmartArtPowderStyleCommand.Label, RibbonCommandIconKind.Effects,
                FreePRibbonText.SmartArtPowderStyleCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.PolishedQuickStyleCommandId,
                FreePRibbonText.SmartArtPolishedStyleCommand.Label, RibbonCommandIconKind.Effects,
                FreePRibbonText.SmartArtPolishedStyleCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.BrickSceneQuickStyleCommandId,
                FreePRibbonText.SmartArtBrickSceneStyleCommand.Label, RibbonCommandIconKind.Effects,
                FreePRibbonText.SmartArtBrickSceneStyleCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.FlatSceneQuickStyleCommandId,
                FreePRibbonText.SmartArtFlatSceneStyleCommand.Label, RibbonCommandIconKind.Effects,
                FreePRibbonText.SmartArtFlatSceneStyleCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.MetallicSceneQuickStyleCommandId,
                FreePRibbonText.SmartArtMetallicSceneStyleCommand.Label, RibbonCommandIconKind.Effects,
                FreePRibbonText.SmartArtMetallicSceneStyleCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.SunsetSceneQuickStyleCommandId,
                FreePRibbonText.SmartArtSunsetSceneStyleCommand.Label, RibbonCommandIconKind.Effects,
                FreePRibbonText.SmartArtSunsetSceneStyleCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.BirdsEyeSceneQuickStyleCommandId,
                FreePRibbonText.SmartArtBirdsEyeSceneStyleCommand.Label, RibbonCommandIconKind.Effects,
                FreePRibbonText.SmartArtBirdsEyeSceneStyleCommand.KeyTip);
            group.Medium(SmartArtAuthoringPlanner.ConvertToShapesCommandId,
                FreePRibbonText.SmartArtConvertToShapesCommand.Label, RibbonCommandIconKind.Group,
                FreePRibbonText.SmartArtConvertToShapesCommand.KeyTip);
        });
    }

    private static void AddTransitionGroups(RibbonTabBuilder tab, FreePRibbonProfile profile)
    {
        // At narrow widths PowerPoint preserves the timing controls. Let the adaptive
        // panel trim the preview row from six to four to three tiles before it collapses
        // the concise timing surface, keeping the full catalog in More.
        tab.Group("transition-gallery", FreePRibbonText.TransitionGalleryGroup.Label, FreePRibbonText.TransitionGalleryGroup.KeyTip, 85, group =>
        {
            group.Sizing(RibbonGroupSizing.OfficeIconAdaptive);
            group.Medium("freep.transition.none", FreePRibbonText.TransitionNoneCommand.Label, RibbonCommandIconKind.Clear, FreePRibbonText.TransitionNoneCommand.KeyTip);
            group.Medium("freep.transition.fade", FreePRibbonText.TransitionFadeCommand.Label, RibbonCommandIconKind.Effects, FreePRibbonText.TransitionFadeCommand.KeyTip);
            group.Medium("freep.transition.push", FreePRibbonText.TransitionPushCommand.Label, RibbonCommandIconKind.ArrowRight, FreePRibbonText.TransitionPushCommand.KeyTip);
            group.Medium("freep.transition.wipe", FreePRibbonText.TransitionWipeCommand.Label, RibbonCommandIconKind.ArrowLeft, FreePRibbonText.TransitionWipeCommand.KeyTip);
            group.Medium("freep.transition.split", FreePRibbonText.TransitionSplitCommand.Label, RibbonCommandIconKind.ArrowLeftRight, FreePRibbonText.TransitionSplitCommand.KeyTip);
            group.Medium("freep.transition.box", FreePRibbonText.TransitionBoxCommand.Label, RibbonCommandIconKind.Rectangle, FreePRibbonText.TransitionBoxCommand.KeyTip);
            group.Medium("freep.transition.doors", FreePRibbonText.TransitionDoorsCommand.Label, RibbonCommandIconKind.ArrowLeftRight, FreePRibbonText.TransitionDoorsCommand.KeyTip);
            group.Medium("freep.transition.reveal", FreePRibbonText.TransitionRevealCommand.Label, RibbonCommandIconKind.Expand, FreePRibbonText.TransitionRevealCommand.KeyTip);
            group.Medium("freep.transition.flash", FreePRibbonText.TransitionFlashCommand.Label, RibbonCommandIconKind.Flash, FreePRibbonText.TransitionFlashCommand.KeyTip);
            group.Medium("freep.transition.morph", FreePRibbonText.TransitionMorphCommand.Label, RibbonCommandIconKind.Effects, FreePRibbonText.TransitionMorphCommand.KeyTip);
            group.Medium("freep.transition.cut", FreePRibbonText.TransitionCutCommand.Label, RibbonCommandIconKind.Flash, FreePRibbonText.TransitionCutCommand.KeyTip);
            group.Medium("freep.transition.cover", FreePRibbonText.TransitionCoverCommand.Label, RibbonCommandIconKind.Page, FreePRibbonText.TransitionCoverCommand.KeyTip);
            group.Medium("freep.transition.uncover", FreePRibbonText.TransitionUncoverCommand.Label, RibbonCommandIconKind.Expand, FreePRibbonText.TransitionUncoverCommand.KeyTip);
            group.Medium("freep.transition.blinds", FreePRibbonText.TransitionBlindsCommand.Label, RibbonCommandIconKind.View, FreePRibbonText.TransitionBlindsCommand.KeyTip);
            group.Medium("freep.transition.comb", FreePRibbonText.TransitionCombCommand.Label, RibbonCommandIconKind.Grid, FreePRibbonText.TransitionCombCommand.KeyTip);
            group.Medium("freep.transition.random-bars", FreePRibbonText.TransitionRandomBarsCommand.Label, RibbonCommandIconKind.Grid, FreePRibbonText.TransitionRandomBarsCommand.KeyTip);
            group.Medium("freep.transition.strips", FreePRibbonText.TransitionStripsCommand.Label, RibbonCommandIconKind.TextColumns, FreePRibbonText.TransitionStripsCommand.KeyTip);
            group.Medium("freep.transition.wheel-reverse", FreePRibbonText.TransitionWheelReverseCommand.Label, RibbonCommandIconKind.Rotate, FreePRibbonText.TransitionWheelReverseCommand.KeyTip);
            group.Medium("freep.transition.gallery", FreePRibbonText.TransitionGalleryCommand.Label, RibbonCommandIconKind.Grid, FreePRibbonText.TransitionGalleryCommand.KeyTip);
            group.Medium("freep.transition.conveyor", FreePRibbonText.TransitionConveyorCommand.Label, RibbonCommandIconKind.ArrowRight, FreePRibbonText.TransitionConveyorCommand.KeyTip);
            group.Medium("freep.transition.pan", FreePRibbonText.TransitionPanCommand.Label, RibbonCommandIconKind.ArrowLeftRight, FreePRibbonText.TransitionPanCommand.KeyTip);
            group.Medium("freep.transition.window", FreePRibbonText.TransitionWindowCommand.Label, RibbonCommandIconKind.Window, FreePRibbonText.TransitionWindowCommand.KeyTip);
            group.Medium("freep.transition.dissolve", FreePRibbonText.TransitionDissolveCommand.Label, RibbonCommandIconKind.Color, FreePRibbonText.TransitionDissolveCommand.KeyTip);
            group.Medium("freep.transition.zoom", FreePRibbonText.TransitionZoomCommand.Label, RibbonCommandIconKind.Zoom, FreePRibbonText.TransitionZoomCommand.KeyTip);
            group.Medium("freep.transition.wheel", FreePRibbonText.TransitionWheelCommand.Label, RibbonCommandIconKind.Rotate, FreePRibbonText.TransitionWheelCommand.KeyTip);
        });
        tab.Group("transition-more", FreePRibbonText.TransitionMoreGroup.Label, "M", 95, group =>
        {
            group.Medium(
                "freep.transition.more",
                FreePRibbonText.TransitionMoreCommand.Label,
                RibbonCommandIconKind.Effects,
                "M",
                dropdown: true,
                menu: BuildExtendedTransitionMenu);
        });
        tab.Group("transition-timing", FreePRibbonText.TransitionTimingGroup.Label, FreePRibbonText.TransitionTimingGroup.KeyTip, 100, group =>
        {
            group.Sizing(RibbonGroupSizing.OfficeIconAdaptive);
            group.ComboBox("freep.transition.duration", FreePRibbonText.TransitionDurationCommand.Label, control => control with
            {
                Choices = FreePRibbonDefinitionData.TransitionDurationChoices,
                Icon = new RibbonCommandIcon(RibbonCommandIconKind.History),
                KeyTip = FreePRibbonText.TransitionDurationCommand.KeyTip,
                Width = 90
            });
            group.MediumToggle("freep.transition.advance-on-click", FreePRibbonText.TransitionAdvanceOnClickCommand.Label,
                RibbonCommandIconKind.Next, FreePRibbonText.TransitionAdvanceOnClickCommand.KeyTip);
            group.ComboBox("freep.transition.advance-after", FreePRibbonText.TransitionAdvanceAfterCommand.Label, control => control with
            {
                Choices = FreePRibbonDefinitionData.TransitionAdvanceAfterChoices,
                Icon = new RibbonCommandIcon(RibbonCommandIconKind.History),
                KeyTip = FreePRibbonText.TransitionAdvanceAfterCommand.KeyTip,
                Width = 90
            });
            group.Medium("freep.transition.apply-all", FreePRibbonText.TransitionApplyAllCommand.Label,
                RibbonCommandIconKind.Refresh, FreePRibbonText.TransitionApplyAllCommand.KeyTip);
            group.Medium("freep.transition.sound", FreePRibbonText.TransitionSoundCommand.Label,
                RibbonCommandIconKind.Picture, FreePRibbonText.TransitionSoundCommand.KeyTip);
            group.Medium("freep.transition.sound-none", FreePRibbonText.TransitionSoundNoneCommand.Label,
                RibbonCommandIconKind.Clear, FreePRibbonText.TransitionSoundNoneCommand.KeyTip);
            group.MediumToggle("freep.transition.sound-loop", FreePRibbonText.TransitionSoundLoopCommand.Label,
                RibbonCommandIconKind.Refresh, FreePRibbonText.TransitionSoundLoopCommand.KeyTip);
        });
    }

    private static void AddAnimationGroups(RibbonTabBuilder tab, FreePRibbonProfile profile)
    {
        tab.Group("animation-effects", FreePRibbonText.AnimationEffectsGroup.Label, FreePRibbonText.AnimationEffectsGroup.KeyTip, 100, group =>
        {
            // Keep the familiar effects directly reachable at narrow widths. Hosts replace the
            // authored catalog with a compact preview strip when this group enters SmallWithLabels.
            group.Sizing(RibbonGroupSizing.OfficeIconAdaptive);
            group.Medium("freep.anim.entrance.appear", FreePRibbonText.AnimationEntranceAppearCommand.Label, RibbonCommandIconKind.Flash, FreePRibbonText.AnimationEntranceAppearCommand.KeyTip);
            group.Medium("freep.anim.entrance.fade", FreePRibbonText.AnimationEntranceFadeCommand.Label, RibbonCommandIconKind.Effects, FreePRibbonText.AnimationEntranceFadeCommand.KeyTip);
            group.Medium("freep.anim.entrance.fly-in", FreePRibbonText.AnimationEntranceFlyInCommand.Label, RibbonCommandIconKind.ArrowUp, FreePRibbonText.AnimationEntranceFlyInCommand.KeyTip);
            group.Medium("freep.anim.entrance.wipe", FreePRibbonText.AnimationEntranceWipeCommand.Label, RibbonCommandIconKind.ArrowRight, FreePRibbonText.AnimationEntranceWipeCommand.KeyTip);
            group.Medium("freep.anim.entrance.zoom", FreePRibbonText.AnimationEntranceZoomCommand.Label, RibbonCommandIconKind.Zoom, FreePRibbonText.AnimationEntranceZoomCommand.KeyTip);
            group.Medium("freep.anim.entrance.split", FreePRibbonText.AnimationEntranceSplitCommand.Label, RibbonCommandIconKind.ArrowLeftRight, FreePRibbonText.AnimationEntranceSplitCommand.KeyTip);
            group.Medium("freep.anim.entrance.blinds", FreePRibbonText.AnimationEntranceBlindsCommand.Label, RibbonCommandIconKind.Grid, FreePRibbonText.AnimationEntranceBlindsCommand.KeyTip, dropdown: true, menu: BuildAdvancedEntranceAnimationMenu);
            if (profile.IncludeAnimationSeparators) group.Separator();
            group.Medium("freep.anim.emphasis.pulse", FreePRibbonText.AnimationEmphasisPulseCommand.Label, RibbonCommandIconKind.Flash, FreePRibbonText.AnimationEmphasisPulseCommand.KeyTip);
            group.Medium("freep.anim.emphasis.spin", FreePRibbonText.AnimationEmphasisSpinCommand.Label, RibbonCommandIconKind.Rotate, FreePRibbonText.AnimationEmphasisSpinCommand.KeyTip);
            group.Medium("freep.anim.emphasis.grow-shrink", FreePRibbonText.AnimationEmphasisGrowShrinkCommand.Label, RibbonCommandIconKind.Scale, FreePRibbonText.AnimationEmphasisGrowShrinkCommand.KeyTip);
            group.Medium("freep.anim.emphasis.teeter", FreePRibbonText.AnimationEmphasisTeeterCommand.Label, RibbonCommandIconKind.Rotate, FreePRibbonText.AnimationEmphasisTeeterCommand.KeyTip);
            group.Medium("freep.anim.emphasis.blink", FreePRibbonText.AnimationEmphasisBlinkCommand.Label, RibbonCommandIconKind.Flash, FreePRibbonText.AnimationEmphasisBlinkCommand.KeyTip);
            group.Medium("freep.anim.emphasis.flash-bulb", FreePRibbonText.AnimationEmphasisFlashBulbCommand.Label, RibbonCommandIconKind.Flash, FreePRibbonText.AnimationEmphasisFlashBulbCommand.KeyTip);
            group.Medium("freep.anim.emphasis.flicker", FreePRibbonText.AnimationEmphasisFlickerCommand.Label, RibbonCommandIconKind.Flash, FreePRibbonText.AnimationEmphasisFlickerCommand.KeyTip);
            group.Medium("freep.anim.emphasis.color-pulse", FreePRibbonText.AnimationEmphasisColorPulseCommand.Label, RibbonCommandIconKind.Color, FreePRibbonText.AnimationEmphasisColorPulseCommand.KeyTip);
            group.Medium("freep.anim.emphasis.color-wave", FreePRibbonText.AnimationEmphasisColorWaveCommand.Label, RibbonCommandIconKind.Color, FreePRibbonText.AnimationEmphasisColorWaveCommand.KeyTip);
            group.Medium("freep.anim.emphasis.change-color", FreePRibbonText.AnimationEmphasisChangeColorCommand.Label, RibbonCommandIconKind.Color, FreePRibbonText.AnimationEmphasisChangeColorCommand.KeyTip);
            group.Medium("freep.anim.emphasis.change-fill-color", FreePRibbonText.AnimationEmphasisChangeFillColorCommand.Label, RibbonCommandIconKind.Color, FreePRibbonText.AnimationEmphasisChangeFillColorCommand.KeyTip);
            group.Medium("freep.anim.emphasis.change-font-color", FreePRibbonText.AnimationEmphasisChangeFontColorCommand.Label, RibbonCommandIconKind.FontColor, FreePRibbonText.AnimationEmphasisChangeFontColorCommand.KeyTip);
            group.Medium("freep.anim.emphasis.change-font-size", FreePRibbonText.AnimationEmphasisChangeFontSizeCommand.Label, RibbonCommandIconKind.Size, FreePRibbonText.AnimationEmphasisChangeFontSizeCommand.KeyTip);
            group.Medium("freep.anim.emphasis.change-line-color", FreePRibbonText.AnimationEmphasisChangeLineColorCommand.Label, RibbonCommandIconKind.Color, FreePRibbonText.AnimationEmphasisChangeLineColorCommand.KeyTip);
            group.Medium("freep.anim.emphasis.change-font-style", FreePRibbonText.AnimationEmphasisChangeFontStyleCommand.Label, RibbonCommandIconKind.Bold, FreePRibbonText.AnimationEmphasisChangeFontStyleCommand.KeyTip);
            group.Medium("freep.anim.emphasis.grow-with-color", FreePRibbonText.AnimationEmphasisGrowWithColorCommand.Label, RibbonCommandIconKind.Color, FreePRibbonText.AnimationEmphasisGrowWithColorCommand.KeyTip);
            group.Medium("freep.anim.emphasis.wave", FreePRibbonText.AnimationEmphasisWaveCommand.Label, RibbonCommandIconKind.Effects, FreePRibbonText.AnimationEmphasisWaveCommand.KeyTip);
            group.Medium("freep.anim.emphasis.shimmer", FreePRibbonText.AnimationEmphasisShimmerCommand.Label, RibbonCommandIconKind.Effects, FreePRibbonText.AnimationEmphasisShimmerCommand.KeyTip);
            group.Medium("freep.anim.emphasis.bold", FreePRibbonText.AnimationEmphasisBoldCommand.Label, RibbonCommandIconKind.Bold, FreePRibbonText.AnimationEmphasisBoldCommand.KeyTip);
            group.Medium("freep.anim.emphasis.underline", FreePRibbonText.AnimationEmphasisUnderlineCommand.Label, RibbonCommandIconKind.Underline, FreePRibbonText.AnimationEmphasisUnderlineCommand.KeyTip);
            if (profile.IncludeAnimationSeparators) group.Separator();
            group.Medium("freep.anim.exit.disappear", FreePRibbonText.AnimationExitDisappearCommand.Label, RibbonCommandIconKind.Delete, FreePRibbonText.AnimationExitDisappearCommand.KeyTip);
            group.Medium("freep.anim.exit.fade-out", FreePRibbonText.AnimationExitFadeOutCommand.Label, RibbonCommandIconKind.Effects, FreePRibbonText.AnimationExitFadeOutCommand.KeyTip);
            group.Medium("freep.anim.exit.fly-out", FreePRibbonText.AnimationExitFlyOutCommand.Label, RibbonCommandIconKind.ArrowDown, FreePRibbonText.AnimationExitFlyOutCommand.KeyTip);
            group.Medium("freep.anim.exit.wipe", FreePRibbonText.AnimationExitWipeCommand.Label, RibbonCommandIconKind.ArrowRight, FreePRibbonText.AnimationExitWipeCommand.KeyTip);
            group.Medium("freep.anim.exit.split", FreePRibbonText.AnimationExitSplitCommand.Label, RibbonCommandIconKind.ArrowLeftRight, FreePRibbonText.AnimationExitSplitCommand.KeyTip);
            group.Medium("freep.anim.exit.zoom-out", FreePRibbonText.AnimationExitZoomOutCommand.Label, RibbonCommandIconKind.Zoom, FreePRibbonText.AnimationExitZoomOutCommand.KeyTip);
            group.Medium("freep.anim.exit.blinds", FreePRibbonText.AnimationExitBlindsCommand.Label, RibbonCommandIconKind.Grid, FreePRibbonText.AnimationExitBlindsCommand.KeyTip, dropdown: true, menu: BuildAdvancedExitAnimationMenu);
            if (profile.IncludeAnimationSeparators) group.Separator();
            group.Medium("freep.anim.none", FreePRibbonText.AnimationNoneCommand.Label, RibbonCommandIconKind.Clear, FreePRibbonText.AnimationNoneCommand.KeyTip);
        });
        tab.Group("animation-motion-paths", FreePRibbonText.AnimationMotionPathGroup.Label, FreePRibbonText.AnimationMotionPathGroup.KeyTip, 85, group =>
        {
            group.Medium("freep.anim.motion.right", FreePRibbonText.AnimationMotionRightCommand.Label, RibbonCommandIconKind.ArrowRight, FreePRibbonText.AnimationMotionRightCommand.KeyTip);
            group.Medium("freep.anim.motion.left", FreePRibbonText.AnimationMotionLeftCommand.Label, RibbonCommandIconKind.ArrowLeft, FreePRibbonText.AnimationMotionLeftCommand.KeyTip);
            group.Medium("freep.anim.motion.up", FreePRibbonText.AnimationMotionUpCommand.Label, RibbonCommandIconKind.ArrowUp, FreePRibbonText.AnimationMotionUpCommand.KeyTip);
            group.Medium("freep.anim.motion.down", FreePRibbonText.AnimationMotionDownCommand.Label, RibbonCommandIconKind.ArrowDown, FreePRibbonText.AnimationMotionDownCommand.KeyTip);
            group.Medium("freep.anim.motion.arc-right", FreePRibbonText.AnimationMotionArcRightCommand.Label, RibbonCommandIconKind.Effects, FreePRibbonText.AnimationMotionArcRightCommand.KeyTip);
            group.Medium("freep.anim.motion.arc-left", FreePRibbonText.AnimationMotionArcLeftCommand.Label, RibbonCommandIconKind.Effects, FreePRibbonText.AnimationMotionArcLeftCommand.KeyTip);
            group.Medium("freep.anim.motion.arc-up", FreePRibbonText.AnimationMotionArcUpCommand.Label, RibbonCommandIconKind.Effects, FreePRibbonText.AnimationMotionArcUpCommand.KeyTip);
            group.Medium("freep.anim.motion.arc-down", FreePRibbonText.AnimationMotionArcDownCommand.Label, RibbonCommandIconKind.Effects, FreePRibbonText.AnimationMotionArcDownCommand.KeyTip);
            group.Medium("freep.anim.motion.circle", FreePRibbonText.AnimationMotionCircleCommand.Label, RibbonCommandIconKind.Effects, FreePRibbonText.AnimationMotionCircleCommand.KeyTip);
            group.Medium("freep.anim.motion.loop", FreePRibbonText.AnimationMotionLoopCommand.Label, RibbonCommandIconKind.Effects, FreePRibbonText.AnimationMotionLoopCommand.KeyTip);
            group.Medium("freep.anim.motion.s", FreePRibbonText.AnimationMotionSCommand.Label, RibbonCommandIconKind.Effects, FreePRibbonText.AnimationMotionSCommand.KeyTip);
            group.Medium("freep.anim.motion.figure-eight", FreePRibbonText.AnimationMotionFigureEightCommand.Label, RibbonCommandIconKind.Effects, FreePRibbonText.AnimationMotionFigureEightCommand.KeyTip);
            group.Medium("freep.anim.motion.reverse", FreePRibbonText.AnimationMotionReverseCommand.Label, RibbonCommandIconKind.Rotate, FreePRibbonText.AnimationMotionReverseCommand.KeyTip);
        });
        tab.Group("animation-timing", FreePRibbonText.AnimationTimingGroup.Label, FreePRibbonText.AnimationTimingGroup.KeyTip, 90, group =>
        {
            group.ComboBox("freep.anim.trigger", FreePRibbonText.AnimationTriggerCommand.Label, control => control with
            {
                Choices = FreePRibbonDefinitionData.AnimationTriggerChoices,
                Icon = new RibbonCommandIcon(RibbonCommandIconKind.Next),
                KeyTip = FreePRibbonText.AnimationTriggerCommand.KeyTip,
                Width = profile.AnimationTriggerWidth
            });
            group.ComboBox("freep.anim.duration", FreePRibbonText.AnimationDurationCommand.Label, control => control with
            {
                Choices = FreePRibbonDefinitionData.AnimationDurationChoices,
                Icon = new RibbonCommandIcon(RibbonCommandIconKind.History),
                KeyTip = FreePRibbonText.AnimationDurationCommand.KeyTip,
                Width = 90
            });
            group.ComboBox("freep.anim.delay", FreePRibbonText.AnimationDelayCommand.Label, control => control with
            {
                Choices = FreePRibbonDefinitionData.AnimationDelayChoices,
                Icon = new RibbonCommandIcon(RibbonCommandIconKind.History),
                KeyTip = FreePRibbonText.AnimationDelayCommand.KeyTip,
                Width = 90
            });
            group.Medium("freep.anim.move-earlier", FreePRibbonText.AnimationMoveEarlierCommand.Label, RibbonCommandIconKind.Previous, FreePRibbonText.AnimationMoveEarlierCommand.KeyTip);
            group.Medium("freep.anim.move-later", FreePRibbonText.AnimationMoveLaterCommand.Label, RibbonCommandIconKind.Next, FreePRibbonText.AnimationMoveLaterCommand.KeyTip);
        });
        tab.Group("animation-pane", FreePRibbonText.AdvancedAnimationGroup.Label, FreePRibbonText.AdvancedAnimationGroup.KeyTip, 80, group =>
        {
            group.MediumToggle("freep.anim.pane", FreePRibbonText.AnimationPaneCommand.Label, RibbonCommandIconKind.List, FreePRibbonText.AnimationPaneCommand.KeyTip);
        });
    }

    private static void AddViewGroups(RibbonTabBuilder tab)
    {
        tab.Group("presentation-views", FreePRibbonText.ViewPresentationViewsGroup.Label,
            FreePRibbonText.ViewPresentationViewsGroup.KeyTip, 110, group =>
        {
            group.Sizing(RibbonGroupSizing.OfficeAdaptive);
            group.Large(PresentationViewModePlanner.NormalCommandId,
                FreePRibbonText.ViewNormalCommand.Label, RibbonCommandIconKind.View,
                FreePRibbonText.ViewNormalCommand.KeyTip);
            group.Large(PresentationViewModePlanner.OutlineCommandId,
                FreePRibbonText.ViewOutlineCommand.Label, RibbonCommandIconKind.List,
                FreePRibbonText.ViewOutlineCommand.KeyTip);
            group.Large(PresentationViewModePlanner.SlideSorterCommandId,
                FreePRibbonText.ViewSlideSorterCommand.Label, RibbonCommandIconKind.Sort,
                FreePRibbonText.ViewSlideSorterCommand.KeyTip);
            group.Large(PresentationViewModePlanner.NotesPageCommandId,
                FreePRibbonText.ViewNotesPageCommand.Label, RibbonCommandIconKind.OnePage,
                FreePRibbonText.ViewNotesPageCommand.KeyTip);
            group.Large(PresentationViewModePlanner.SlideMasterCommandId,
                FreePRibbonText.ViewSlideMasterCommand.Label, RibbonCommandIconKind.View,
                FreePRibbonText.ViewSlideMasterCommand.KeyTip);
            group.Large(PresentationReadingViewPlanner.CommandId,
                FreePRibbonText.ViewReadingViewCommand.Label, RibbonCommandIconKind.Watch,
                FreePRibbonText.ViewReadingViewCommand.KeyTip);
        });
        tab.Group("color-grayscale", FreePRibbonText.ViewColorGrayscaleGroup.Label,
            FreePRibbonText.ViewColorGrayscaleGroup.KeyTip, 70, group =>
        {
            group.Sizing(RibbonGroupSizing.OfficeAdaptive);
            group.Medium(PresentationViewColorModePlanner.ColorCommandId,
                FreePRibbonText.ViewColorCommand.Label, RibbonCommandIconKind.Color,
                FreePRibbonText.ViewColorCommand.KeyTip);
            group.Medium(PresentationViewColorModePlanner.GrayscaleCommandId,
                FreePRibbonText.ViewGrayscaleCommand.Label, RibbonCommandIconKind.Color,
                FreePRibbonText.ViewGrayscaleCommand.KeyTip);
            group.Medium(PresentationViewColorModePlanner.BlackAndWhiteCommandId,
                FreePRibbonText.ViewBlackAndWhiteCommand.Label, RibbonCommandIconKind.Color,
                FreePRibbonText.ViewBlackAndWhiteCommand.KeyTip);
        });
        tab.Group("show", FreePRibbonText.ViewShowGroup.Label, FreePRibbonText.ViewShowGroup.KeyTip, 100, group =>
        {
            group.Sizing(RibbonGroupSizing.OfficeAdaptive);
            group.MediumToggle(PresentationViewShowPlanner.RulerCommandId, FreePRibbonText.ViewRulerCommand.Label,
                RibbonCommandIconKind.Ruler, FreePRibbonText.ViewRulerCommand.KeyTip);
            group.MediumToggle("freep.view.show.gridlines", FreePRibbonText.ViewGridlinesCommand.Label,
                RibbonCommandIconKind.Grid, FreePRibbonText.ViewGridlinesCommand.KeyTip);
            group.MediumToggle("freep.view.show.guides", FreePRibbonText.ViewGuidesCommand.Label,
                RibbonCommandIconKind.Align, FreePRibbonText.ViewGuidesCommand.KeyTip);
            group.MediumToggle(PresentationViewShowPlanner.NotesCommandId, FreePRibbonText.ViewNotesCommand.Label,
                RibbonCommandIconKind.Comment, FreePRibbonText.ViewNotesCommand.KeyTip);
            group.Medium("freep.view.selection-pane", FreePRibbonText.ViewSelectionPaneCommand.Label,
                RibbonCommandIconKind.List, FreePRibbonText.ViewSelectionPaneCommand.KeyTip);
        });
        tab.Group("zoom", FreePRibbonText.ViewZoomGroup.Label, FreePRibbonText.ViewZoomGroup.KeyTip, 90, group =>
        {
            group.Sizing(RibbonGroupSizing.OfficeAdaptive);
            group.Large("freep.view.zoom", FreePRibbonText.ViewZoomCommand.Label, RibbonCommandIconKind.Zoom,
                FreePRibbonText.ViewZoomCommand.KeyTip);
            group.Medium("freep.view.fit-to-window", FreePRibbonText.ViewFitToWindowCommand.Label,
                RibbonCommandIconKind.Scale, FreePRibbonText.ViewFitToWindowCommand.KeyTip);
        });
        tab.Group("window", FreePRibbonText.ViewWindowGroup.Label, FreePRibbonText.ViewWindowGroup.KeyTip, 65, group =>
        {
            group.Sizing(RibbonGroupSizing.OfficeAdaptive);
            group.Medium("freep.view.new-window", FreePRibbonText.ViewNewWindowCommand.Label,
                RibbonCommandIconKind.Window, FreePRibbonText.ViewNewWindowCommand.KeyTip);
            group.Medium("freep.view.arrange-all", FreePRibbonText.ViewArrangeAllCommand.Label,
                RibbonCommandIconKind.Grid, FreePRibbonText.ViewArrangeAllCommand.KeyTip);
            group.Medium("freep.view.cascade-windows", FreePRibbonText.ViewCascadeWindowsCommand.Label,
                RibbonCommandIconKind.Window, FreePRibbonText.ViewCascadeWindowsCommand.KeyTip);
            group.Medium("freep.view.switch-windows", FreePRibbonText.ViewSwitchWindowsCommand.Label,
                RibbonCommandIconKind.Window, FreePRibbonText.ViewSwitchWindowsCommand.KeyTip);
        });
    }

    private static void AddParagraphControls(RibbonGroupBuilder group)
    {
        group.Dropdown(
            PresentationListGalleryPlanner.BulletsCommandId,
            FreePRibbonText.BulletsCommand.Label,
            BuildListGalleryMenu(PresentationListGalleryPlanner.BuildBulletGalleryPlan()),
            dropdown => dropdown with
            {
                PreferredLayout = RibbonCommandLayoutKind.Medium,
                Icon = new RibbonCommandIcon(RibbonCommandIconKind.List),
                KeyTip = FreePRibbonText.BulletsCommand.KeyTip
            });
        group.Dropdown(
            PresentationListGalleryPlanner.NumberingCommandId,
            FreePRibbonText.NumberingCommand.Label,
            BuildListGalleryMenu(PresentationListGalleryPlanner.BuildNumberingGalleryPlan()),
            dropdown => dropdown with
            {
                PreferredLayout = RibbonCommandLayoutKind.Medium,
                Icon = new RibbonCommandIcon(RibbonCommandIconKind.List),
                KeyTip = FreePRibbonText.NumberingCommand.KeyTip
            });
        group.Icon("freep.paragraph.align-left", FreePRibbonText.AlignLeftCommand.Label, RibbonCommandIconKind.AlignLeft, FreePRibbonText.AlignLeftCommand.KeyTip);
        group.Icon("freep.paragraph.align-center", FreePRibbonText.AlignCenterCommand.Label, RibbonCommandIconKind.AlignCenter, FreePRibbonText.AlignCenterCommand.KeyTip);
        group.Icon("freep.paragraph.align-right", FreePRibbonText.AlignRightCommand.Label, RibbonCommandIconKind.AlignRight, FreePRibbonText.AlignRightCommand.KeyTip);
        group.Icon("freep.paragraph.align-justify", FreePRibbonText.AlignJustifyCommand.Label, RibbonCommandIconKind.Align, FreePRibbonText.AlignJustifyCommand.KeyTip);
        group.Icon("freep.indent-decrease", FreePRibbonText.IndentDecreaseCommand.Label, RibbonCommandIconKind.ArrowLeft, FreePRibbonText.IndentDecreaseCommand.KeyTip);
        group.Icon("freep.indent-increase", FreePRibbonText.IndentIncreaseCommand.Label, RibbonCommandIconKind.ArrowRight, FreePRibbonText.IndentIncreaseCommand.KeyTip);
    }

    internal static RibbonMenu BuildListGalleryMenu(PresentationListGalleryPlan plan) =>
        new(plan.Items.Select((item, index) => new RibbonMenuItem(
            item.PreviewText,
            new RibbonCommandId(item.CommandId),
            KeyTip: (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture))
        {
            IsEnabled = item.IsEnabled
        }).ToArray());

    internal static RibbonMenu BuildSmartArtColorGalleryMenu() =>
        new(SmartArtAuthoringPlanner.ColorGallery.Select((entry, index) => new RibbonMenuItem(
            entry.Title,
            new RibbonCommandId(entry.CommandId),
            KeyTip: (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture))).ToArray());

    internal static RibbonMenu BuildChartTypeMenu() =>
        new(ChartDataDialogPlanner.ChartTypeOptions.Select((option, index) => new RibbonMenuItem(
            option.Label,
            new RibbonCommandId(ChartDataDialogPlanner.ChangeChartTypeOptionCommandId(option.Value)),
            KeyTip: (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture))).ToArray());

    private static void BuildAdvancedEntranceAnimationMenu(RibbonMenuBuilder menu)
    {
        menu.Item("freep.anim.entrance.checkerboard", FreePRibbonText.AnimationEntranceCheckerboardCommand.Label, FreePRibbonText.AnimationEntranceCheckerboardCommand.KeyTip);
        menu.Item("freep.anim.entrance.box", FreePRibbonText.AnimationEntranceBoxCommand.Label, FreePRibbonText.AnimationEntranceBoxCommand.KeyTip);
        menu.Item("freep.anim.entrance.circle", FreePRibbonText.AnimationEntranceCircleCommand.Label, FreePRibbonText.AnimationEntranceCircleCommand.KeyTip);
        menu.Item("freep.anim.entrance.diamond", FreePRibbonText.AnimationEntranceDiamondCommand.Label, FreePRibbonText.AnimationEntranceDiamondCommand.KeyTip);
        menu.Item("freep.anim.entrance.plus", FreePRibbonText.AnimationEntrancePlusCommand.Label, FreePRibbonText.AnimationEntrancePlusCommand.KeyTip);
        menu.Item("freep.anim.entrance.strips", FreePRibbonText.AnimationEntranceStripsCommand.Label, FreePRibbonText.AnimationEntranceStripsCommand.KeyTip);
        menu.Item("freep.anim.entrance.wedge", FreePRibbonText.AnimationEntranceWedgeCommand.Label, FreePRibbonText.AnimationEntranceWedgeCommand.KeyTip);
        menu.Item("freep.anim.entrance.wheel", FreePRibbonText.AnimationEntranceWheelCommand.Label, FreePRibbonText.AnimationEntranceWheelCommand.KeyTip);
        menu.Item("freep.anim.entrance.random-bars", FreePRibbonText.AnimationEntranceRandomBarsCommand.Label, FreePRibbonText.AnimationEntranceRandomBarsCommand.KeyTip);
        menu.Item("freep.anim.entrance.dissolve", FreePRibbonText.AnimationEntranceDissolveCommand.Label, RibbonCommandIconKind.Effects, FreePRibbonText.AnimationEntranceDissolveCommand.KeyTip);
        menu.Item("freep.anim.entrance.flash", FreePRibbonText.AnimationEntranceFlashCommand.Label, RibbonCommandIconKind.Flash, FreePRibbonText.AnimationEntranceFlashCommand.KeyTip);
        menu.Item("freep.anim.entrance.crawl", FreePRibbonText.AnimationEntranceCrawlCommand.Label, RibbonCommandIconKind.ArrowRight, FreePRibbonText.AnimationEntranceCrawlCommand.KeyTip);
        menu.Item("freep.anim.entrance.peek", FreePRibbonText.AnimationEntrancePeekCommand.Label, FreePRibbonText.AnimationEntrancePeekCommand.KeyTip);
        menu.Item("freep.anim.entrance.spiral", FreePRibbonText.AnimationEntranceSpiralCommand.Label, FreePRibbonText.AnimationEntranceSpiralCommand.KeyTip);
        menu.Item("freep.anim.entrance.swivel", FreePRibbonText.AnimationEntranceSwivelCommand.Label, FreePRibbonText.AnimationEntranceSwivelCommand.KeyTip);
        menu.Item("freep.anim.entrance.bounce", FreePRibbonText.AnimationEntranceBounceCommand.Label, FreePRibbonText.AnimationEntranceBounceCommand.KeyTip);
        menu.Item("freep.anim.entrance.float", FreePRibbonText.AnimationEntranceFloatCommand.Label, FreePRibbonText.AnimationEntranceFloatCommand.KeyTip);
        menu.Item("freep.anim.entrance.swoop", FreePRibbonText.AnimationEntranceSwoopCommand.Label, FreePRibbonText.AnimationEntranceSwoopCommand.KeyTip);
        menu.Item("freep.anim.entrance.boomerang", FreePRibbonText.AnimationEntranceBoomerangCommand.Label, FreePRibbonText.AnimationEntranceBoomerangCommand.KeyTip);
    }

    private static void BuildAdvancedExitAnimationMenu(RibbonMenuBuilder menu)
    {
        menu.Item("freep.anim.exit.checkerboard", FreePRibbonText.AnimationExitCheckerboardCommand.Label, FreePRibbonText.AnimationExitCheckerboardCommand.KeyTip);
        menu.Item("freep.anim.exit.box", FreePRibbonText.AnimationExitBoxCommand.Label, FreePRibbonText.AnimationExitBoxCommand.KeyTip);
        menu.Item("freep.anim.exit.circle", FreePRibbonText.AnimationExitCircleCommand.Label, FreePRibbonText.AnimationExitCircleCommand.KeyTip);
        menu.Item("freep.anim.exit.diamond", FreePRibbonText.AnimationExitDiamondCommand.Label, FreePRibbonText.AnimationExitDiamondCommand.KeyTip);
        menu.Item("freep.anim.exit.plus", FreePRibbonText.AnimationExitPlusCommand.Label, FreePRibbonText.AnimationExitPlusCommand.KeyTip);
        menu.Item("freep.anim.exit.strips", FreePRibbonText.AnimationExitStripsCommand.Label, FreePRibbonText.AnimationExitStripsCommand.KeyTip);
        menu.Item("freep.anim.exit.wedge", FreePRibbonText.AnimationExitWedgeCommand.Label, FreePRibbonText.AnimationExitWedgeCommand.KeyTip);
        menu.Item("freep.anim.exit.wheel", FreePRibbonText.AnimationExitWheelCommand.Label, FreePRibbonText.AnimationExitWheelCommand.KeyTip);
        menu.Item("freep.anim.exit.random-bars", FreePRibbonText.AnimationExitRandomBarsCommand.Label, FreePRibbonText.AnimationExitRandomBarsCommand.KeyTip);
        menu.Item("freep.anim.exit.dissolve-out", FreePRibbonText.AnimationExitDissolveCommand.Label, RibbonCommandIconKind.Effects, FreePRibbonText.AnimationExitDissolveCommand.KeyTip);
        menu.Item("freep.anim.exit.flash-out", FreePRibbonText.AnimationExitFlashCommand.Label, RibbonCommandIconKind.Flash, FreePRibbonText.AnimationExitFlashCommand.KeyTip);
        menu.Item("freep.anim.exit.crawl-out", FreePRibbonText.AnimationExitCrawlCommand.Label, RibbonCommandIconKind.ArrowLeft, FreePRibbonText.AnimationExitCrawlCommand.KeyTip);
        menu.Item("freep.anim.exit.peek-out", FreePRibbonText.AnimationExitPeekCommand.Label, FreePRibbonText.AnimationExitPeekCommand.KeyTip);
        menu.Item("freep.anim.exit.spiral-out", FreePRibbonText.AnimationExitSpiralCommand.Label, FreePRibbonText.AnimationExitSpiralCommand.KeyTip);
        menu.Item("freep.anim.exit.swivel-out", FreePRibbonText.AnimationExitSwivelCommand.Label, FreePRibbonText.AnimationExitSwivelCommand.KeyTip);
        menu.Item("freep.anim.exit.bounce-out", FreePRibbonText.AnimationExitBounceCommand.Label, FreePRibbonText.AnimationExitBounceCommand.KeyTip);
        menu.Item("freep.anim.exit.float-out", FreePRibbonText.AnimationExitFloatCommand.Label, FreePRibbonText.AnimationExitFloatCommand.KeyTip);
        menu.Item("freep.anim.exit.swoop-out", FreePRibbonText.AnimationExitSwoopCommand.Label, FreePRibbonText.AnimationExitSwoopCommand.KeyTip);
        menu.Item("freep.anim.exit.boomerang-out", FreePRibbonText.AnimationExitBoomerangCommand.Label, FreePRibbonText.AnimationExitBoomerangCommand.KeyTip);
    }

    private static void BuildExtendedTransitionMenu(RibbonMenuBuilder menu)
    {
        var index = 0;
        void Item(string commandId, string label) =>
            menu.Item(commandId, label, $"T{++index}");

        Item("freep.transition.fly", FreePRibbonText.TransitionFlyCommand.Label);
        Item("freep.transition.random", FreePRibbonText.TransitionRandomCommand.Label);
        Item("freep.transition.cube", FreePRibbonText.TransitionCubeCommand.Label);
        Item("freep.transition.rotate", FreePRibbonText.TransitionRotateCommand.Label);
        Item("freep.transition.flip", FreePRibbonText.TransitionFlipCommand.Label);
        Item("freep.transition.ferris", FreePRibbonText.TransitionFerrisCommand.Label);
        Item("freep.transition.flythrough", FreePRibbonText.TransitionFlythroughCommand.Label);
        Item("freep.transition.switch", FreePRibbonText.TransitionSwitchCommand.Label);
        Item("freep.transition.orbit", FreePRibbonText.TransitionOrbitCommand.Label);
        Item("freep.transition.honeycomb", FreePRibbonText.TransitionHoneycombCommand.Label);
        Item("freep.transition.glitter", FreePRibbonText.TransitionGlitterCommand.Label);
        Item("freep.transition.vortex", FreePRibbonText.TransitionVortexCommand.Label);
        Item("freep.transition.shred", FreePRibbonText.TransitionShredCommand.Label);
        Item("freep.transition.wind", FreePRibbonText.TransitionWindCommand.Label);
        Item("freep.transition.ripple", FreePRibbonText.TransitionRippleCommand.Label);
        Item("freep.transition.warp", FreePRibbonText.TransitionWarpCommand.Label);
        Item("freep.transition.fracture", FreePRibbonText.TransitionFractureCommand.Label);
        Item("freep.transition.crush", FreePRibbonText.TransitionCrushCommand.Label);
        Item("freep.transition.peel-off", FreePRibbonText.TransitionPeelOffCommand.Label);
        Item("freep.transition.page-curl-double", FreePRibbonText.TransitionPageCurlDoubleCommand.Label);
        Item("freep.transition.page-curl-single", FreePRibbonText.TransitionPageCurlSingleCommand.Label);
        Item("freep.transition.airplane", FreePRibbonText.TransitionAirplaneCommand.Label);
        Item("freep.transition.origami", FreePRibbonText.TransitionOrigamiCommand.Label);
        Item("freep.transition.prism", FreePRibbonText.TransitionPrismCommand.Label);
        Item("freep.transition.curtains", FreePRibbonText.TransitionCurtainsCommand.Label);
        Item("freep.transition.drape", FreePRibbonText.TransitionDrapeCommand.Label);
        Item("freep.transition.prestige", FreePRibbonText.TransitionPrestigeCommand.Label);
    }
}
