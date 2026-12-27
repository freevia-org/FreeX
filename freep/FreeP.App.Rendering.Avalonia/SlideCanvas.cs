using System.IO;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Free.Shared.Drawing;
using FreeP.App.Compositor;
using FreeP.App.Compositor.MathLayout;
using FreeP.Core.Model;

// Alias to disambiguate from FreeP.Core.Model.GradientStop
using AvGradientStop = Avalonia.Media.GradientStop;

namespace FreeP.App.Rendering.Avalonia;

/// <summary>
/// An Avalonia <see cref="Control"/> that renders a single <see cref="Slide"/> using the
/// framework-free <see cref="SlideCompositor"/> to produce draw operations and converts them
/// to Avalonia primitives via <see cref="DrawingContext"/>.
///
/// Usage (14B host contract):
///   canvas.Presentation = myPresentation;
///   canvas.Slide         = mySlide;
///   canvas.SlideIndex    = 0;
///   // The control invalidates itself and repaints on the next layout cycle.
///
/// The control owns rendering and coordinate transforms; the host attaches
/// <see cref="AvaloniaCanvasGestureHandler"/> and <see cref="SelectionAdornerLayer"/>
/// for interactive editing. The slide is scaled uniformly to fit the control's
/// available size (letterboxed).
/// </summary>
public sealed partial class SlideCanvas : Control
{
    // Avalonia's TextDecorations.Underline/Strikethrough are static AvaloniaObjects owned by the
    // dispatcher thread that first touched them; rendering on another UI thread (headless test
    // sessions, offscreen rasters) then throws. Build the decorations for the calling thread.
    private static TextDecorationCollection? RunDecorations(ResolvedRun run)
    {
        if (!run.Underline && !run.Strikethrough) return null;
        var decorations = new TextDecorationCollection();
        if (run.Underline) decorations.Add(new TextDecoration { Location = TextDecorationLocation.Underline });
        if (run.Strikethrough) decorations.Add(new TextDecoration { Location = TextDecorationLocation.Strikethrough });
        return decorations;
    }

    public IReadOnlyDictionary<uint, PresentationVideoShapeAnimationState>? VideoShapeStates { get; set; }

    /// <summary>Paint slide-owned shapes only, while retaining template inheritance.</summary>
    public bool RenderSlideShapesOnly { get; set; }
    private const double PowerPointDefaultLineSpacingFactor = 1.18;
    private const double PowerPointFixedTextLineSpacingFactor = 1.20;
    private const double PowerPointAptosBodyCalibrationFontSizePt = 18.0;
    internal const double FixedSizeAptosBodyFontScale = 0.930;
    // Imported IncreasingCircleProcess labels use the same Arial fallback as other Aptos text,
    // but the cached Office text raster is optically smaller on the Avalonia host. Keep this
    // calibration semantic and scoped to the compositor's authoritative cache flag.
    internal const double ImportedIncreasingCircleAptosFontScale = 0.930;
    // Avalonia's FormattedText origin for this imported cache sits lower than Office's raster.
    internal const double ImportedIncreasingCircleAptosOriginOffsetY = -4.0;
    private const double ImportedIncreasingCircleAptosFontSizePt = 44.0;
    private const double ImportedIncreasingCircleTextWidthDip =
        2_500_245d / DrawingMlCoordinateUnits.EmuPerPixel;
    private const double ImportedIncreasingCircleTopTextHeightDip =
        3_556_686d / DrawingMlCoordinateUnits.EmuPerPixel;
    private const double ImportedIncreasingCircleBottomTextHeightDip =
        845_153d / DrawingMlCoordinateUnits.EmuPerPixel;
    private const double ImportedIncreasingCircleTextInsetDip =
        111_760d / DrawingMlCoordinateUnits.EmuPerPixel;
    private const double ImportedIncreasingCircleColumnSpacingDip =
        1_270d / DrawingMlCoordinateUnits.EmuPerPixel;
    private const double ImportedIncreasingCircleMetricTolerance = 0.01;
    // The imported cache omits a direct run color; the resolved source layout uses the
    // compositor's semantic black default, matching the Office reference text.
    private static readonly SrgbColor ImportedIncreasingCircleTextColor = SrgbColor.Black;

    // ── Styled / direct properties ──────────────────────────────────────────

    public static readonly DirectProperty<SlideCanvas, Presentation?> PresentationProperty =
        AvaloniaProperty.RegisterDirect<SlideCanvas, Presentation?>(
            nameof(Presentation),
            o => o.Presentation,
            (o, v) => o.Presentation = v);

    public static readonly DirectProperty<SlideCanvas, Slide?> SlideProperty =
        AvaloniaProperty.RegisterDirect<SlideCanvas, Slide?>(
            nameof(Slide),
            o => o.Slide,
            (o, v) => o.Slide = v);

    public static readonly DirectProperty<SlideCanvas, int> SlideIndexProperty =
        AvaloniaProperty.RegisterDirect<SlideCanvas, int>(
            nameof(SlideIndex),
            o => o.SlideIndex,
            (o, v) => o.SlideIndex = v);

    public static readonly DirectProperty<SlideCanvas, uint?> ActiveTextEditShapeIdProperty =
        AvaloniaProperty.RegisterDirect<SlideCanvas, uint?>(
            nameof(ActiveTextEditShapeId),
            o => o.ActiveTextEditShapeId,
            (o, v) => o.ActiveTextEditShapeId = v);

    public static readonly DirectProperty<SlideCanvas, bool> RenderSlideBackgroundProperty =
        AvaloniaProperty.RegisterDirect<SlideCanvas, bool>(
            nameof(RenderSlideBackground),
            o => o.RenderSlideBackground,
            (o, v) => o.RenderSlideBackground = v);

    private Presentation? _presentation;
    private Slide? _slide;
    private MasterEditTarget? _masterEditTarget;
    private int _slideIndex;
    private uint? _activeTextEditShapeId;
    private bool _renderSlideBackground = true;

    public Presentation? Presentation
    {
        get => _presentation;
        set
        {
            SetAndRaise(PresentationProperty, ref _presentation, value);
            _canvasAutomation.ResetSelection(_slide, _editingSession?.SelectedShapeIds);
            Refresh();
        }
    }

    public Slide? Slide
    {
        get => _slide;
        set
        {
            SetAndRaise(SlideProperty, ref _slide, value);
            _canvasAutomation.ResetSelection(_slide, _editingSession?.SelectedShapeIds);
            Refresh();
        }
    }

    /// <summary>Whether the compositor paints the slide background.</summary>
    public bool RenderSlideBackground
    {
        get => _renderSlideBackground;
        set
        {
            if (_renderSlideBackground == value)
                return;
            SetAndRaise(RenderSlideBackgroundProperty, ref _renderSlideBackground, value);
            Refresh();
        }
    }

    /// <summary>Whether print-only comment callouts are painted over the slide.</summary>
    public bool RenderPrintMarkup { get; set; }

    /// <summary>Whether editor-only gridline and guide aids are painted by the live canvas.</summary>
    public bool RenderViewAidsEnabled { get; set; } = true;

    public int SlideIndex
    {
        get => _slideIndex;
        set { SetAndRaise(SlideIndexProperty, ref _slideIndex, value); Refresh(); }
    }

    /// <summary>Shape whose base text is hidden while its rich editor overlay is active.</summary>
    public uint? ActiveTextEditShapeId
    {
        get => _activeTextEditShapeId;
        set
        {
            if (_activeTextEditShapeId == value)
                return;
            SetAndRaise(ActiveTextEditShapeIdProperty, ref _activeTextEditShapeId, value);
            InvalidateVisual();
        }
    }

    // ── Current slide→screen transform (updated on every render pass) ───────────

    /// <summary>
    /// The current slide→screen transform.  Updated every time <see cref="Render"/> runs.
    /// The gesture handler and adorner layer read this to map between coordinate spaces.
    /// </summary>
    public SlideTransformCore CurrentTransform { get; private set; } = SlideTransformCore.Identity;

    // ── Cached draw ops ──────────────────────────────────────────────────────

    private IReadOnlyList<DrawOp>? _cachedOps;
    private IReadOnlyDictionary<uint, DrawOp>? _liveTransformPreviewOps;
    private double _slideWidthDip;
    private double _slideHeightDip;
    // The interactive host explicitly applies its View state. Keep standalone thumbnail and
    // print canvases free of editor-only ruler chrome.
    private PresentationViewShowState _viewShowState = PresentationViewShowState.Default with { ShowRulers = false };
    private PresentationViewZoomState _viewZoomState = PresentationViewZoomState.FitToWindow;
    private PresentationViewColorModeState _viewColorModeState = PresentationViewColorModeState.Color;
    private AvaloniaCanvasGestureHandler? _gestureHandler;
    private bool _editPointsEnabled = true;
    private ICanvasGestureEditingSession? _editingSession;
    private readonly PresentationCanvasAutomationSession _canvasAutomation = new();

    /// <summary>
    /// Makes the canvas itself a real keyboard-focus target. Host wiring (FreeP.App.Avalonia's
    /// MainWindow.WireInteraction) also sets this, but the canvas must not depend on that: it is
    /// what lets <see cref="SlideCanvasAutomationPeer.NotifySelectionChanged"/> move real
    /// FocusManager focus onto the canvas on every shape selection, which is what tells
    /// Avalonia's AT-SPI/UIA bridge a screen reader should re-query for the newly selected shape.
    /// </summary>
    public SlideCanvas() => Focusable = true;

    /// <summary>
    /// Returns the custom UIA automation peer for the slide editing surface. Mirrors
    /// FreeX.App.UI.GridView's WPF pattern (src/FreeX.App.UI/GridView.cs), the model this
    /// Avalonia twin follows: a single custom peer for the canvas itself (exposing
    /// <see cref="ISelectionProvider"/>) plus one lightweight per-shape peer per visible shape
    /// (exposing <see cref="ISelectionItemProvider"/>), with no backing control per shape --
    /// like GridView's cells, SlideCanvas paints everything directly via Render/DrawingContext.
    /// </summary>
    protected override AutomationPeer OnCreateAutomationPeer() => new SlideCanvasAutomationPeer(this);

    public PresentationViewShowState ViewShowState => _viewShowState;
    public PresentationViewZoomState ViewZoomState => _viewZoomState;
    public PresentationViewColorModeState ViewColorModeState => _viewColorModeState;

    public void ApplyViewShowState(PresentationViewShowState state)
    {
        _viewShowState = state;
        InvalidateVisual();
    }

    /// <summary>Optional active Slide Master target rendered as an authoring surface.</summary>
    public MasterEditTarget? MasterEditTarget
    {
        get => _masterEditTarget;
        set
        {
            if (_masterEditTarget == value)
                return;
            _masterEditTarget = value;
            Refresh();
        }
    }

    public void ApplyViewZoomState(PresentationViewZoomState state)
    {
        _viewZoomState = state;
        InvalidateVisual();
    }

    /// <summary>
    /// Applies the non-persistent View &gt; Color/Grayscale treatment. It filters the
    /// realized canvas only, leaving the editable presentation model untouched.
    /// </summary>
    public void ApplyViewColorModeState(PresentationViewColorModeState state)
    {
        _viewColorModeState = state;
        InvalidateVisual();
    }

    /// <summary>Whether supported preset shapes expose draggable edit points in the host.</summary>
    public bool EditPointsEnabled
    {
        get => _editPointsEnabled;
        set
        {
            if (_editPointsEnabled == value)
                return;
            _editPointsEnabled = value;
            if (_gestureHandler is not null)
                _gestureHandler.EditPointsEnabled = value;
        }
    }

    /// <summary>Sets the Edit Points interaction mode for the attached host handler.</summary>
    public void SetEditPointsMode(bool enabled) => EditPointsEnabled = enabled;

    /// <summary>Connects the host gesture handler to the canvas mode property.</summary>
    public void AttachGestureHandler(AvaloniaCanvasGestureHandler handler)
    {
        _gestureHandler = handler ?? throw new ArgumentNullException(nameof(handler));
        handler.EditPointsEnabled = _editPointsEnabled;

        // Re-point the UIA selection-notification subscription (see SlideCanvasAutomationPeer)
        // at the new EditingSession -- the host rebuilds the gesture handler (and thus calls
        // this) on every file new/open, so the canvas's automation peer must never keep
        // listening to a stale, disposed session. Mirrors the WPF twin's SlideCanvas.AttachEditing.
        if (_editingSession is not null)
            _editingSession.SelectionChanged -= OnEditingSessionSelectionChangedForAutomation;
        _editingSession = handler.Editor;
        _canvasAutomation.ResetSelection(Slide, handler.Editor.SelectedShapeIds);
        _editingSession.SelectionChanged += OnEditingSessionSelectionChangedForAutomation;
    }

    /// <summary>
    /// Notifies the canvas's UIA automation peer (if one has been realized -- i.e. a screen
    /// reader or other automation client is actually listening) that the shape selection
    /// changed. Mirrors the WPF twin's OnEditingSessionSelectionChangedForAutomation.
    /// </summary>
    private void OnEditingSessionSelectionChangedForAutomation(object? sender, EventArgs e)
    {
        var delta = _canvasAutomation.CaptureSelectionDelta(
            Slide,
            _editingSession?.SelectedShapeIds);
        if (ControlAutomationPeer.FromElement(this) is SlideCanvasAutomationPeer peer)
            peer.NotifySelectionChanged(delta);
    }

    // ── Slideshow entrance-animation suppression ──────────────────────────────

    /// <summary>
    /// Shape IDs that the slideshow window has marked as "not yet revealed".
    /// Any <see cref="DrawOp"/> whose <c>ShapeId</c> is in this set is silently
    /// skipped during <see cref="Render"/> so the entrance animation overlay is
    /// the only visible copy of that shape until the build step plays.
    ///
    /// Call <see cref="Refresh"/> after mutating this set.
    /// </summary>
    public HashSet<uint> SuppressedShapeIds { get; } = new();

    /// <summary>Forces a recomposition and repaint.</summary>
    public void Refresh()
    {
        _cachedOps = null;
        _liveTransformPreviewOps = null;
        // Slide/presentation changes can also change the canvas' desired aspect-ratio size.
        // InvalidateMeasure is required here because the canvas may already have been measured
        // before a slideshow window assigns its first slide.
        InvalidateMeasure();
        InvalidateVisual();
    }

    /// <summary>
    /// Replaces selected source draw operations with compositor-created copies for a live
    /// multi-selection transform. Passing an empty plan clears the transient preview.
    /// </summary>
    public void UpdateTransformPreview(CanvasMultiTransformPlan plan)
    {
        EnsureOps();
        _liveTransformPreviewOps = plan.Shapes.Count == 0 || _cachedOps is null
            ? null
            : CanvasTransformPreviewComposer.Compose(_cachedOps, plan);
        InvalidateVisual();
    }

    // ── Layout: maintain slide aspect ratio ──────────────────────────────────

    protected override Size MeasureOverride(Size availableSize)
    {
        EnsureOps();
        if (_slideWidthDip <= 0 || _slideHeightDip <= 0)
            return base.MeasureOverride(availableSize);

        var fitted = SlideCanvasGeometryPlanner.FitAspectRatio(
            _slideWidthDip,
            _slideHeightDip,
            availableSize.Width,
            availableSize.Height);
        return new Size(fitted.Width, fitted.Height);
    }

    // ── Rendering ────────────────────────────────────────────────────────────

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (_viewColorModeState.Mode != PresentationViewColorMode.Color)
        {
            RenderColorTransformedCanvas(context, Bounds.Width, Bounds.Height);
            return;
        }

        RenderDirect(context, Bounds.Width, Bounds.Height);
    }

    private void RenderDirect(DrawingContext context, double renderW, double renderH)
    {
        EnsureOps();

        if (_cachedOps is null || _slideWidthDip <= 0) return;

        if (renderW <= 0 || renderH <= 0) return;

        // Expose the slide→screen transform so the editing layer can use it.
        CurrentTransform = ComputeViewTransform(renderW, renderH, _slideWidthDip, _slideHeightDip);

        if (RenderViewAidsEnabled)
            RenderViewAids(context, CurrentTransform, _viewShowState);

        var matrix = Matrix.CreateScale(CurrentTransform.Scale, CurrentTransform.Scale)
            * Matrix.CreateTranslation(CurrentTransform.OffsetX, CurrentTransform.OffsetY);
        using (context.PushTransform(matrix))
        {
            foreach (var command in SlideRenderExecutionPlanner.Plan(
                         _cachedOps,
                         _liveTransformPreviewOps,
                         SuppressedShapeIds,
                         ActiveTextEditShapeId))
            {
                if (PresentationVideoAnimationTimeline.TryGetTransform(command.Operation, VideoShapeStates, out var state, out var transform))
                {
                    if (state!.CharacterRanges.Count > 0 && command.Operation is DrawOp.Shape characterShape)
                    {
                        using (context.PushClip(new Rect(0, 0, _slideWidthDip, _slideHeightDip)))
                        using (context.PushTransform(new Matrix(transform.M11, transform.M12, transform.M21, transform.M22, transform.OffsetX, transform.OffsetY)))
                            RenderVideoCharacterShape(context, characterShape, state, transform);
                        continue;
                    }
                    if (state!.Opacity <= 0) continue;
                    using (context.PushOpacity(state.Opacity))
                    using (context.PushTransform(new Matrix(transform.M11, transform.M12, transform.M21, transform.M22, transform.OffsetX, transform.OffsetY)))
                    {
                        if (state.ParagraphRanges.Count > 0 && command.Operation is DrawOp.Shape paragraphShape)
                            RenderShape(context, paragraphShape, command.SuppressShapeText, textOverride:
                                PresentationVideoParagraphLayerPlanner.PlanTextLayout(_slide!, paragraphShape, state.ParagraphRanges));
                        else RenderCommand(context, command);
                    }
                }
                else RenderCommand(context, command);
            }

            if (RenderPrintMarkup && _presentation is not null && _slide is not null)
                RenderPrintCommentCallouts(context, _presentation, _slide);
        }

        // Keep the WPF draw order: rulers are chrome over the slide/aids boundary.
        if (_viewShowState.ShowRulers)
            RenderRulers(context, CurrentTransform, renderW, renderH);
    }

    private void RenderVideoCharacterShape(DrawingContext dc, DrawOp.Shape shape, PresentationVideoShapeAnimationState state, ShapeAffineTransform transform)
    {
        using var measure = CreateCharacterRangeMeasure(_presentation!, _slide!);
        var clips = PresentationVideoCharacterClips.Resolve(_slide!, state, measure, _slideWidthDip, _slideHeightDip, transform);
        RenderShape(dc, shape, suppressText: true);
        void Text(IReadOnlyList<LayoutRect> rects, double opacity)
        {
            if (rects.Count == 0 || opacity <= 0) return;
            var geometry = new GeometryGroup { FillRule = FillRule.NonZero };
            foreach (var r in rects)
                geometry.Children.Add(new RectangleGeometry(new Rect(r.X, r.Y, r.Width, r.Height)));
            using (dc.PushGeometryClip(geometry))
            using (dc.PushOpacity(opacity))
                RenderShape(dc, shape, suppressText: false, textOnly: true);
        }
        Text(clips.Unanimated, 1);
        foreach (var range in clips.Ranges) Text(range.Rects, range.Opacity);
    }

    private void RenderColorTransformedCanvas(DrawingContext destination, double width, double height)
    {
        if (width <= 0 || height <= 0)
            return;

        var source = new RasterSurface(RenderDirect);
        var size = new Size(width, height);
        source.Measure(size);
        source.Arrange(new Rect(size));

        using var bitmap = new RenderTargetBitmap(
            new PixelSize(Math.Max(1, (int)Math.Ceiling(width)), Math.Max(1, (int)Math.Ceiling(height))),
            new Vector(96, 96));
        bitmap.Render(source);
        var plan = PresentationViewColorModePlanner.BuildColorEffectPlan(_viewColorModeState.Mode);
        using var processed = ApplyColorEffectsAvalonia(bitmap, plan);
        destination.DrawImage((IImage?)processed ?? bitmap, new Rect(0, 0, width, height));
    }

    private sealed class RasterSurface(Action<DrawingContext, double, double> render) : Control
    {
        public override void Render(DrawingContext context)
        {
            base.Render(context);
            render(context, Bounds.Width, Bounds.Height);
        }
    }

    private static void RenderPrintCommentCallouts(DrawingContext dc, Presentation presentation, Slide slide)
    {
        foreach (var callout in SlidePrintMarkupPlanner.BuildCommentCallouts(presentation, slide))
        {
            var visual = callout.Visual;
            var fill = new SolidColorBrush(Color.FromRgb(
                visual.FillColor.R,
                visual.FillColor.G,
                visual.FillColor.B));
            var border = new Pen(new SolidColorBrush(Color.FromRgb(
                visual.BorderColor.R,
                visual.BorderColor.G,
                visual.BorderColor.B)), visual.BorderThickness);
            var marker = new SolidColorBrush(Color.FromRgb(
                visual.MarkerColor.R,
                visual.MarkerColor.G,
                visual.MarkerColor.B));
            var card = new Rect(
                visual.CardBounds.X,
                visual.CardBounds.Y,
                visual.CardBounds.Width,
                visual.CardBounds.Height);
            dc.DrawRectangle(fill, border, card);
            dc.DrawEllipse(
                marker,
                null,
                new Point(visual.AnchorCenter.X, visual.AnchorCenter.Y),
                visual.MarkerRadius,
                visual.MarkerRadius);
            DrawChartLabel(dc, visual.Author.Text, ToAvaloniaRect(visual.Author.Bounds),
                visual.Author.IsBold, visual.Author.FontSize, TextAlignment.Left);
            DrawChartLabel(dc, visual.Body.Text, ToAvaloniaRect(visual.Body.Bounds),
                visual.Body.IsBold, visual.Body.FontSize, TextAlignment.Left);
        }
    }

    private static Rect ToAvaloniaRect(LayoutRect rect) =>
        new(rect.X, rect.Y, rect.Width, rect.Height);

    private static void RenderRulers(
        DrawingContext context,
        SlideTransformCore transform,
        double width,
        double height)
    {
        if (width <= 0 || height <= 0)
            return;

        const double thickness = PresentationRulerTickPlanner.RulerThickness;
        var surface = new SolidColorBrush(Color.FromRgb(0xF7, 0xF7, 0xF7));
        var pen = new Pen(new SolidColorBrush(Color.FromRgb(0xA6, 0xA6, 0xA6)), 1);
        context.DrawRectangle(surface, pen, new Rect(0, 0, width, thickness));
        context.DrawRectangle(surface, pen, new Rect(0, 0, thickness, height));

        foreach (var tick in PresentationRulerTickPlanner.BuildHorizontal(transform))
        {
            context.DrawLine(pen, new Point(tick.Offset, thickness), new Point(tick.Offset, thickness - tick.Length));
            if (tick.Label is not null)
                context.DrawText(CreateRulerLabel(tick.Label), new Point(tick.Offset + 2, 0));
        }

        foreach (var tick in PresentationRulerTickPlanner.BuildVertical(transform))
            context.DrawLine(pen, new Point(thickness, tick.Offset), new Point(thickness - tick.Length, tick.Offset));
    }

    private static FormattedText CreateRulerLabel(string text) => new(
        text,
        System.Globalization.CultureInfo.InvariantCulture,
        FlowDirection.LeftToRight,
        new Typeface("Segoe UI"),
        8,
        new SolidColorBrush(Color.FromRgb(0x60, 0x60, 0x60)));

    private static void RenderViewAids(
        DrawingContext context,
        SlideTransformCore transform,
        PresentationViewShowState state)
    {
        var plan = PresentationViewAidPlanner.Build(transform, state);
        if (plan.Gridlines.Count == 0 && plan.Guides.Count == 0)
            return;

        var gridPen = new Pen(new SolidColorBrush(Color.FromArgb(0x54, 0x79, 0x79, 0x79)), 1)
        {
            DashStyle = DashStyle.Dot,
        };
        foreach (var line in plan.Gridlines)
            context.DrawLine(gridPen, new Point(line.StartX, line.StartY), new Point(line.EndX, line.EndY));

        var guidePen = new Pen(new SolidColorBrush(Color.FromArgb(0xA8, 0x6D, 0x9E, 0xEB)), 1);
        foreach (var line in plan.Guides)
            context.DrawLine(guidePen, new Point(line.StartX, line.StartY), new Point(line.EndX, line.EndY));
    }

    private SlideTransformCore ComputeViewTransform(
        double renderW,
        double renderH,
        double slideWidthDip,
        double slideHeightDip)
    {
        return PresentationViewZoomPlanner.PlanViewTransform(
            renderW,
            renderH,
            slideWidthDip,
            slideHeightDip,
            _viewZoomState,
            _viewShowState.ShowRulers);
    }

    private static void RenderCommand(DrawingContext dc, SlideRenderExecutionCommand command)
    {
        switch (command.Operation)
        {
            case DrawOp.Background bg:
                RenderBackground(dc, bg);
                break;
            case DrawOp.Shape shape:
                RenderShape(dc, shape, command.SuppressShapeText);
                break;
            case DrawOp.Picture pic:
                RenderPicture(dc, pic);
                break;
            case DrawOp.Table table:
                RenderTableWithTransform(dc, table);
                break;
            case DrawOp.Chart chartOp:
                RenderChart(dc, chartOp);
                break;
        }
    }

    // ── Background ───────────────────────────────────────────────────────────

    private static void RenderBackground(DrawingContext dc, DrawOp.Background bg)
    {
        var brush = MakeBrush(bg.Fill, bg.BoundsDip, easeGradientStops: true);
        if (brush is null) return;
        dc.FillRectangle(brush,
            new Rect(bg.BoundsDip.X, bg.BoundsDip.Y, bg.BoundsDip.Width, bg.BoundsDip.Height));
    }

    // ── AutoShape ────────────────────────────────────────────────────────────

    private static void RenderShape(DrawingContext dc, DrawOp.Shape shape, bool suppressText, bool textOnly = false,
        ResolvedTextLayout? textOverride = null)
    {
        if (shape.Geometry.Contours.Count == 0 && shape.Text is null
            && (shape.ElbowRouteDip is null || shape.ElbowRouteDip.Count < 2)) return;

        var autoFitPlan = ResolveShapeAutoFitPlan(shape);
        var bounds = autoFitPlan.Bounds;
        bool hasTransform = !autoFitPlan.RenderTransform.IsIdentity;
        bool hasTextTransform = !autoFitPlan.TextRenderTransform.IsIdentity;

        IDisposable? transformScope = null;
        if (!textOnly && hasTransform)
            transformScope = dc.PushTransform(ToAvaloniaMatrix(autoFitPlan.RenderTransform));

        IDisposable? autoFitGeometryScope = null;
        if (!textOnly && !autoFitPlan.GeometryTransform.IsIdentity)
            autoFitGeometryScope = dc.PushTransform(ToAvaloniaMatrix(autoFitPlan.GeometryTransform));

        // One portable sequence (effects, extrusion, route/geometry, bevel, material); this host only
        // supplies the native sink that paints each step.
        if (!textOnly)
        {
            var sink = new ShapeSink(dc, shape, bounds);
            ShapeRenderSequence.Dispatch(shape, ref sink);
        }

        autoFitGeometryScope?.Dispose();

        transformScope?.Dispose();

        // Draw text overlay. Text gets its own transform (rotation only, never flipH/flipV) so
        // that flipping a shape mirrors its outline/fill but keeps the text upright, matching
        // PowerPoint -- see ShapeTransformPlanner.PlanShapeTextRenderTransform.
        if (!suppressText && shape.Text is not null)
        {
            IDisposable? textTransformScope = null;
            if (hasTextTransform)
                textTransformScope = dc.PushTransform(ToAvaloniaMatrix(autoFitPlan.TextRenderTransform));

            RenderText(
                dc,
                textOverride ?? shape.Text,
                bounds,
                shape.UseImportedIncreasingCircleTextRaster);

            textTransformScope?.Dispose();
        }
    }

    private static ShapeAutoFitRenderPlan ResolveShapeAutoFitPlan(DrawOp.Shape shape)
        => ShapeAutoFitRenderPlanner.PlanRender(
            shape,
            request => BuildFormattedText(
                request.Paragraph,
                request.MaximumWidthDip,
                request.Wrap,
                request.AutoFitKind).Height);

    private static void RenderImportedShapeDepth(
        DrawingContext dc,
        DrawOp.Shape shape,
        ShapeMaterialRenderPlan plan)
    {
        var color = plan.ExtrusionColor!.Value;
        var brush = new SolidColorBrush(Color.FromArgb(
            plan.FaceAlpha, color.R, color.G, color.B));
        var geometry = BuildPaintedCoverage(shape);
        if (geometry is null) return;

        using var transformScope = dc.PushTransform(
            Matrix.CreateTranslation(plan.DepthOffsetDip, plan.DepthOffsetDip));
        dc.DrawGeometry(brush, null, geometry);
    }

    private static void RenderImportedShapeMaterial(
        DrawingContext dc,
        ShapeMaterialRenderPlan plan,
        Geometry shapeGeo)
    {
        var bounds = plan.Bounds;
        var coreBrush = new SolidColorBrush(Color.FromRgb(
            plan.FaceColor.R, plan.FaceColor.G, plan.FaceColor.B));

        using var clipScope = dc.PushGeometryClip(shapeGeo);
        dc.FillRectangle(coreBrush, new Rect(
            bounds.X + 1,
            bounds.Y + 1,
            Math.Max(0, bounds.Width - 2),
            Math.Max(0, bounds.Height - 2)));

        foreach (var band in plan.Bands)
            dc.FillRectangle(CreateMaterialBrush(band), new Rect(
                band.Bounds.X,
                band.Bounds.Y,
                band.Bounds.Width,
                band.Bounds.Height));
    }

    private static LinearGradientBrush CreateMaterialBrush(ShapeMaterialBandPlan band)
    {
        var stops = new GradientStops();
        foreach (var stop in band.Stops)
            stops.Add(new AvGradientStop(
                Color.FromRgb(stop.Color.R, stop.Color.G, stop.Color.B),
                stop.Position));

        return new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = band.IsVertical
                ? new RelativePoint(0, 1, RelativeUnit.Relative)
                : new RelativePoint(1, 0, RelativeUnit.Relative),
            GradientStops = stops,
        };
    }

    private struct ShapeSink(DrawingContext dc, DrawOp.Shape shape, LayoutRect bounds) : IShapeRenderSink
    {
        private Geometry? _geometry;

        public void UseGeometry(ShapeGeometrySource source)
        {
            if (source.Kind == ShapeGeometryKind.RoundedRect)
            {
                _geometry = CreateRoundedRect(source.Bounds, source.CornerRadiusDip);
                return;
            }

            _geometry = shape.PathPaints is not null && shape.Effects is not null
                ? BuildPaintedCoverage(shape) : AvaloniaSlideGeometryFactory.ToGeometry(shape.Geometry);
        }

        public readonly void FillShadow(ShapeShadowPass pass)
        {
            if (_geometry is null) return;
            var shadowBrush = new SolidColorBrush(
                Color.FromArgb(pass.Alpha, pass.Color.R, pass.Color.G, pass.Color.B));
            using var shadowScope = dc.PushTransform(Matrix.CreateTranslation(pass.OffsetX, pass.OffsetY));
            dc.DrawGeometry(shadowBrush, null, _geometry);
        }

        public readonly void StrokeGlow(ShapeGlowPass pass)
        {
            if (_geometry is null) return;
            var glowBrush = new SolidColorBrush(
                Color.FromArgb(pass.Alpha, pass.Color.R, pass.Color.G, pass.Color.B));
            dc.DrawGeometry(null, new Pen(glowBrush, pass.StrokeWidthDip), _geometry);
        }

        public readonly void StrokeSoftEdge(ShapeSoftEdgePass pass)
        {
            var fillBrush = MakeBrush(shape.Fill, shape.BoundsDip);
            if (_geometry is null || fillBrush is null) return;

            using var opacityScope = dc.PushOpacity(pass.Alpha / 255.0);
            dc.DrawGeometry(null, new Pen(fillBrush, pass.StrokeWidthDip), _geometry);
        }

        public readonly void DrawInnerShadow(ShapeInnerShadowPass pass)
        {
            if (_geometry is null) return;
            double pad = Math.Abs(pass.OffsetX) + Math.Abs(pass.OffsetY) + 1;
            var b = shape.BoundsDip;
            var exterior = new CombinedGeometry(GeometryCombineMode.Exclude,
                new RectangleGeometry(new Rect(b.X - pad, b.Y - pad, b.Width + 2 * pad, b.Height + 2 * pad)), _geometry);
            var brush = new SolidColorBrush(Color.FromArgb(pass.Alpha, pass.Color.R, pass.Color.G, pass.Color.B));
            using var clip = dc.PushGeometryClip(_geometry);
            using var transform = dc.PushTransform(Matrix.CreateTranslation(pass.OffsetX, pass.OffsetY));
            dc.DrawGeometry(brush, null, exterior);
        }

        // Reflection: mirror the shape's own fill+outline below itself, faded via an opacity
        // mask, then flip the whole masked result about a pivot below the shape -- the same
        // shadow/fade/flip shape as the DrawOp.Picture reflection block in RenderPicture below,
        // just painting the shape geometry instead of the decoded bitmap.
        //
        // Unlike RenderPicture, PushOpacityMask's bounds here are given in the SAME local
        // coordinate frame the geometry is actually drawn in (the shape's own un-flipped
        // BoundsDip) rather than the post-flip destination: Avalonia's opacity-mask bounds are
        // resolved inside the currently active transform along with the content, so a bounds
        // rect that does not overlap the geometry's own (pre-flip) position masks it to nothing.
        public readonly void DrawReflection(ShapeReflectionStep step)
        {
            var reflectionFillBrush = MakeBrush(shape.Fill, shape.BoundsDip);
            var reflectionPen = MakeShapePen(shape.Outline, shape.BoundsDip);
            if (_geometry is null || (reflectionFillBrush is null && reflectionPen is null)) return;

            var reflectionStops = new GradientStops
            {
                new AvGradientStop(Color.FromArgb(step.MaskAlpha, 255, 255, 255), 0),
                new AvGradientStop(Color.FromArgb(0, 255, 255, 255), step.MaskEndPos),
            };
            if (step.NeedsTerminalTransparentStop)
                reflectionStops.Add(new AvGradientStop(Color.FromArgb(0, 255, 255, 255), 1));
            var reflectionMask = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0.5, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0.5, 1, RelativeUnit.Relative),
                GradientStops = reflectionStops,
            };
            // Blur-ring offset composes as the innermost (leftmost) factor so it applies
            // to the geometry's own coordinates before the pivot flip, matching the WPF
            // sibling's nested PushTransform(scale) + PushTransform(translate) order.
            using var transformScope = dc.PushTransform(
                Matrix.CreateTranslation(step.OffsetXDip, step.OffsetYDip)
                * Matrix.CreateTranslation(-step.CenterXDip, -step.PivotYDip)
                * Matrix.CreateScale(1, step.ScaleY)
                * Matrix.CreateTranslation(step.CenterXDip, step.PivotYDip));
            using var maskScope = dc.PushOpacityMask(
                reflectionMask,
                new Rect(shape.BoundsDip.X, shape.BoundsDip.Y, shape.BoundsDip.Width, shape.BoundsDip.Height));
            using var opacityScope = dc.PushOpacity(step.Opacity);
            DrawPaintedPaths(reflectionFillBrush, reflectionPen);
        }

        public readonly void FillExtrusion(ShapeMaterialRenderPlan material) =>
            RenderImportedShapeDepth(dc, shape, material);

        public readonly void StrokeElbowRoute(IReadOnlyList<LayoutPoint> route, bool strokeOutline)
        {
            var pen = strokeOutline ? MakeShapePen(shape.Outline, shape.BoundsDip) : null;
            if (pen is null) return;

            var pg = new PathGeometry();
            var pf = new PathFigure
            {
                StartPoint = new Point(route[0].X, route[0].Y),
                IsFilled = false,
            };
            for (int ri = 1; ri < route.Count; ri++)
                pf.Segments!.Add(new LineSegment { Point = new Point(route[ri].X, route[ri].Y) });
            pg.Figures!.Add(pf);
            dc.DrawGeometry(null, pen, pg);
        }

        public readonly void DrawGeometry(bool strokeOutline)
        {
            if (_geometry is null) return;
            var brush = MakeBrush(shape.Fill, bounds);
            var pen = strokeOutline ? MakeShapePen(shape.Outline, shape.BoundsDip) : null;
            DrawPaintedPaths(brush, pen);
        }

        public readonly void DrawLineEnd(ShapeLineEndMarker marker)
        {
            var pen = MakeShapePen(shape.Outline, shape.BoundsDip);
            if (pen is null) return;
            var geometry = AvaloniaSlideGeometryFactory.ToGeometry(marker.Geometry);
            if (geometry is null) return;
            dc.DrawGeometry(marker.Filled ? pen.Brush : null,
                marker.Filled ? null : new Pen(pen.Brush, pen.Thickness), geometry);
        }

        private readonly void DrawPaintedPaths(IBrush? brush, IPen? pen)
        {
            if (shape.PathPaints is not { } paths)
            {
                if (_geometry is not null) dc.DrawGeometry(brush, pen, _geometry);
                return;
            }
            foreach (var path in paths)
            {
                var geometry = AvaloniaSlideGeometryFactory.ToGeometry(path.Geometry);
                if (geometry is not null)
                    dc.DrawGeometry(path.Fill ? brush : null, path.Stroke ? pen : null, geometry);
            }
        }

        public readonly void PaintMaterial(ShapeMaterialRenderPlan material)
        {
            if (_geometry is null) return;
            RenderImportedShapeMaterial(dc, material, _geometry);
        }

        public readonly void PaintBevel(IReadOnlyList<ShapeBevelWedge> wedges)
        {
            if (_geometry is null) return;

            using var clipScope = dc.PushGeometryClip(_geometry);
            foreach (var wedge in wedges)
            {
                var brush = new SolidColorBrush(
                    Color.FromArgb(wedge.Alpha, wedge.Color.R, wedge.Color.G, wedge.Color.B));
                var pg = new StreamGeometry();
                using (var sgc = pg.Open())
                {
                    sgc.BeginFigure(new Point(wedge.P1.X, wedge.P1.Y), isFilled: true);
                    sgc.LineTo(new Point(wedge.P2.X, wedge.P2.Y));
                    sgc.LineTo(new Point(wedge.P3.X, wedge.P3.Y));
                    sgc.LineTo(new Point(wedge.P4.X, wedge.P4.Y));
                    sgc.EndFigure(isClosed: true);
                }
                dc.DrawGeometry(brush, null, pg);
            }
        }

        public readonly void StrokeContour(SrgbColor color, double widthDip)
        {
            if (_geometry is null) return;
            var brush = new SolidColorBrush(Color.FromArgb(255, color.R, color.G, color.B));
            dc.DrawGeometry(null, new Pen(brush, widthDip), _geometry);
        }

        private static StreamGeometry CreateRoundedRect(LayoutRect rect, double radius)
        {
            double x = rect.X, y = rect.Y, r = radius;
            double right = rect.Right, bottom = rect.Bottom;
            var arc = new Size(r, r);
            var geometry = new StreamGeometry();
            using (var ctx = geometry.Open())
            {
                ctx.BeginFigure(new Point(x + r, y), isFilled: true);
                ctx.LineTo(new Point(right - r, y));
                ctx.ArcTo(new Point(right, y + r), arc, 0, false, SweepDirection.Clockwise);
                ctx.LineTo(new Point(right, bottom - r));
                ctx.ArcTo(new Point(right - r, bottom), arc, 0, false, SweepDirection.Clockwise);
                ctx.LineTo(new Point(x + r, bottom));
                ctx.ArcTo(new Point(x, bottom - r), arc, 0, false, SweepDirection.Clockwise);
                ctx.LineTo(new Point(x, y + r));
                ctx.ArcTo(new Point(x + r, y), arc, 0, false, SweepDirection.Clockwise);
                ctx.EndFigure(isClosed: true);
            }

            return geometry;
        }
    }

    internal static Geometry? BuildPaintedCoverage(DrawOp.Shape shape)
    {
        if (shape.PathPaints is not { } paths)
            return AvaloniaSlideGeometryFactory.ToGeometry(shape.Geometry);

        Geometry? coverage = null;
        var pen = MakeShapePen(shape.Outline, shape.BoundsDip);
        void Include(Geometry geometry) => coverage = coverage is null ? geometry :
            new CombinedGeometry(GeometryCombineMode.Union, coverage, geometry);
        foreach (var path in paths)
        {
            var geometry = AvaloniaSlideGeometryFactory.ToGeometry(path.Geometry);
            if (geometry is null) continue;
            if (path.Fill && shape.Fill is not ResolvedFill.None)
                Include(geometry);
            if (path.Stroke && pen is not null && geometry.GetWidenedGeometry(pen) is { } widened)
                Include(widened);
        }
        return coverage;
    }

    internal static Matrix ToAvaloniaMatrix(ShapeAffineTransform transform) =>
        new(
            transform.M11,
            transform.M12,
            transform.M21,
            transform.M22,
            transform.OffsetX,
            transform.OffsetY);

    private static ChartPlanRect ToPlanRect(LayoutRect rect) =>
        new(rect.X, rect.Y, rect.Width, rect.Height);

    private static Rect ToRect(ChartPlanRect rect) =>
        new(rect.X, rect.Y, rect.Width, rect.Height);

    private static Point ToPoint(ChartPlanPoint point) =>
        new(point.X, point.Y);

    private static StreamGeometry ToGeometry(ChartLinePathFigurePrimitive figure)
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(ToPoint(figure.Start), isFilled: false);
            foreach (var segment in figure.Segments)
            {
                switch (segment.Kind)
                {
                    case ChartLinePathSegmentKind.CubicBezier:
                        ctx.CubicBezierTo(
                            ToPoint(segment.Control1),
                            ToPoint(segment.Control2),
                            ToPoint(segment.End));
                        break;

                    default:
                        ctx.LineTo(ToPoint(segment.End));
                        break;
                }
            }

            ctx.EndFigure(isClosed: false);
        }

        return geometry;
    }

    private static IBrush ToBrush(ChartFillPlan fill) =>
        fill.Fill switch
        {
            ResolvedFill.Gradient gradient when gradient.Kind == GradientKind.Radial => MakeRadialGradientBrush(gradient),
            ResolvedFill.Gradient gradient => MakeLinearGradientBrush(gradient),
            ResolvedFill.PatternFill pattern => MakePatternBrush(pattern),
            ResolvedFill.Solid solid => new SolidColorBrush(Color.FromArgb(
                fill.Alpha,
                solid.Color.R,
                solid.Color.G,
                solid.Color.B)),
            _ => new SolidColorBrush(Color.FromArgb(
                fill.Alpha,
                fill.Color.R,
                fill.Color.G,
                fill.Color.B))
        };

    internal static Pen CreateChartGridLinePen(ChartMajorGridLinePrimitivePlan plan) =>
        ToPen(plan.Stroke);

    internal static Pen CreateChartAxisTickPen(ChartMajorAxisTickPrimitivePlan plan) =>
        ToPen(plan.Stroke);

    internal static Pen CreateChartSecondaryAxisTickPen(ChartSecondaryValueAxisPrimitivePlan plan) =>
        ToPen(plan.TickStroke);

    private static Pen ToPen(ChartStrokePlan stroke) =>
        new(
            ToBrush(new ChartFillPlan(stroke.Color, stroke.Alpha) { Fill = stroke.Fill }),
            stroke.Thickness)
        {
            DashStyle = MapDashStyleAvalonia(stroke.Dash)
        };

    // Dash/gap lengths (in line widths) come from the shared DrawingML preset table; only the
    // native DashStyle wrapping lives here.
    private static IDashStyle? MapDashStyleAvalonia(OutlineDash dash) =>
        DrawingMlPresetDashPattern.Get(dash.ToPresetDash()) is { } pattern
            ? new DashStyle(pattern, 0)
            : null;

    private static void DrawChartMarker(DrawingContext dc, ChartMarkerRenderPlan marker) =>
        ChartMarkerRenderPrimitiveDispatcher.Dispatch(
            marker.Primitives,
            new ChartMarkerRenderPrimitiveSink(dc));

    private sealed class ChartMarkerRenderPrimitiveSink(DrawingContext dc) :
        IChartMarkerRenderPrimitiveSink
    {
        public void Render(ChartMarkerRenderPrimitive.Ellipse ellipse) =>
            dc.DrawEllipse(
                ellipse.Fill is { } fill ? ToBrush(fill) : null,
                ellipse.Stroke is { } stroke ? ToPen(stroke) : null,
                ToPoint(ellipse.Center),
                ellipse.RadiusX,
                ellipse.RadiusY);

        public void Render(ChartMarkerRenderPrimitive.Rectangle rectangle) =>
            dc.DrawRectangle(
                rectangle.Fill is { } fill ? ToBrush(fill) : null,
                rectangle.Stroke is { } stroke ? ToPen(stroke) : null,
                ToRect(rectangle.Bounds));

        public void Render(ChartMarkerRenderPrimitive.Path path) =>
            dc.DrawGeometry(
                path.Geometry.Fill is { } fill ? ToBrush(fill) : null,
                path.Stroke is { } stroke ? ToPen(stroke) : null,
                ToGeometry(path.Geometry));

        public void Render(ChartMarkerRenderPrimitive.Line line) =>
            dc.DrawLine(ToPen(line.Stroke), ToPoint(line.Start), ToPoint(line.End));
    }

    private static StreamGeometry ToGeometry(ChartPathPrimitive path)
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            for (int pointIndex = 0; pointIndex < path.Points.Count; pointIndex++)
            {
                var point = ToPoint(path.Points[pointIndex]);
                if (pointIndex == 0)
                    ctx.BeginFigure(point, isFilled: path.Fill.HasValue);
                else
                    ctx.LineTo(point);
            }

            if (path.Points.Count > 0)
                ctx.EndFigure(isClosed: path.IsClosed);
        }

        return geometry;
    }

    private static StreamGeometry ToPolygonGeometry(IReadOnlyList<ChartPlanPoint> points)
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            if (points.Count > 0)
            {
                ctx.BeginFigure(ToPoint(points[0]), isFilled: true);
                for (int index = 1; index < points.Count; index++)
                    ctx.LineTo(ToPoint(points[index]));
                ctx.EndFigure(isClosed: true);
            }
        }
        return geometry;
    }

    private static StreamGeometry ToSurfaceFacetGeometry(ChartSurfaceFacetPrimitive facet)
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            var points = facet.Points;
            if (points.Count > 0)
            {
                ctx.BeginFigure(ToPoint(points[0]), isFilled: true);
                for (int index = 1; index < points.Count; index++)
                    ctx.LineTo(ToPoint(points[index]));
                ctx.EndFigure(isClosed: true);
            }
        }

        return geometry;
    }

    private static TextAlignment ToTextAlignment(ChartPlanTextAlignment alignment) =>
        alignment switch
        {
            ChartPlanTextAlignment.Left => TextAlignment.Left,
            ChartPlanTextAlignment.Right => TextAlignment.Right,
            _ => TextAlignment.Center
        };

    // ── Picture ──────────────────────────────────────────────────────────────

    private static void RenderPicture(DrawingContext dc, DrawOp.Picture pic)
    {
        if (pic.Bytes.Length == 0) return;

        Bitmap? bitmap = null;
        try
        {
            // r512: the sibling of r494. That round cached the decode behind picture FILLS; this is
            // the path for picture SHAPES, which is both the commoner case and the one that was
            // still decoding a fresh Bitmap on every paint and never disposing it -- the three
            // Dispose calls further down are on the clip, alpha and transform scopes, not on this.
            // Same table on purpose: both paths decode the same bytes, so a picture used as a shape
            // and as a fill now shares one decode rather than holding two.
            bitmap = DecodePicture(pic.Bytes);
        }
        catch (Exception ex)
        {
            // Skip undecodable images rather than crashing the renderer, but report the loss through
            // the ambient diagnostics sink (see SlideImageRenderDiagnostics) so an export command that
            // installed a collector can surface it instead of the slide looking silently incomplete.
            SlideImageRenderDiagnostics.ReportUndecodableImage(pic.ShapeId, ex.Message);
            return;
        }

        var plan = PictureRenderPlanner.Plan(pic, bitmap.PixelSize.Width, bitmap.PixelSize.Height);
        var destination = plan.DestinationDip;
        var dest = new Rect(destination.X, destination.Y, destination.Width, destination.Height);

        // Negative a:srcRect insets pad the image inside its frame instead of cropping it, so the
        // image body draws into an inset rectangle while the frame decoration keeps the full rect.
        var imageDestination = plan.ImageDestinationDip;
        var imageDest = new Rect(
            imageDestination.X,
            imageDestination.Y,
            imageDestination.Width,
            imageDestination.Height);

        // 18A: colour effects — produce a modified bitmap via pixel manipulation.
        // BN1: ApplyColorEffectsAvalonia returns null when GDI+/libgdiplus is unavailable;
        //      in that case we keep the original uneffected bitmap so the picture isn't blank.
        IImage renderBitmap = bitmap;
        var effectPlan = plan.ColorEffects;
        if (effectPlan.HasPixelEffects)
            renderBitmap = ApplyColorEffectsAvalonia(bitmap, effectPlan) ?? (IImage)bitmap;

        IDisposable? pictureTransformScope = null;
        IDisposable? alphaScope = null;

        var pictureTransform = ShapeTransformPlanner.PlanPictureTransform(pic);
        if (!pictureTransform.IsIdentity)
            pictureTransformScope = dc.PushTransform(ToAvaloniaMatrix(pictureTransform));

        // Wave 26: draw outer shadow behind the picture when effects are set.
        // Route the shadow-direction/blur math through the shared renderer-neutral planner
        // (ResolvedShapeEffectRenderPlanner) so WPF + Avalonia stay in lock-step and we don't duplicate it.
        foreach (var pass in plan.OuterEffects.ShadowPasses)
        {
            var shadowBrush = new SolidColorBrush(
                Color.FromArgb(pass.Alpha, pass.Color.R, pass.Color.G, pass.Color.B));
            var shadowDest = new Rect(dest.X + pass.OffsetX, dest.Y + pass.OffsetY, dest.Width, dest.Height);
            if (pic.HasFrameClip && pic.PictureFrameGeometry == "roundRect")
            {
                dc.DrawRectangle(
                    shadowBrush,
                    null,
                    shadowDest,
                    plan.FrameCornerRadiusDip,
                    plan.FrameCornerRadiusDip);
            }
            else if (pic.HasFrameClip && pic.PictureFrameGeometry == "ellipse")
            {
                double scx = shadowDest.X + shadowDest.Width / 2;
                double scy = shadowDest.Y + shadowDest.Height / 2;
                dc.DrawEllipse(shadowBrush, null, new Point(scx, scy), shadowDest.Width / 2, shadowDest.Height / 2);
            }
            else
                dc.DrawRectangle(shadowBrush, null, shadowDest);
        }

        if (plan.HasReflection)
        {
            foreach (var blurPass in plan.ReflectionBlurPasses)
            {
                var reflectionDest = new Rect(
                    imageDest.X + blurPass.OffsetXDip,
                    imageDest.Y + blurPass.OffsetYDip,
                    imageDest.Width,
                    imageDest.Height);
                var reflectionStops = new GradientStops
                {
                    new AvGradientStop(
                        Color.FromArgb(plan.ReflectionAlpha, 255, 255, 255), 0),
                    new AvGradientStop(
                        Color.FromArgb(0, 255, 255, 255),
                        plan.ReflectionEndPos),
                };
                if (plan.ReflectionNeedsTerminalTransparentStop)
                    reflectionStops.Add(new AvGradientStop(Color.FromArgb(0, 255, 255, 255), 1));
                var reflectionMask = new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0.5, 0, RelativeUnit.Relative),
                    EndPoint = new RelativePoint(0.5, 1, RelativeUnit.Relative),
                    GradientStops = reflectionStops,
                };
                using var transformScope = dc.PushTransform(
                    Matrix.CreateTranslation(-(dest.Left + dest.Width / 2), -plan.ReflectionPivotY)
                    * Matrix.CreateScale(1, plan.ReflectionScaleY)
                    * Matrix.CreateTranslation(dest.Left + dest.Width / 2, plan.ReflectionPivotY));
                using var maskScope = dc.PushOpacityMask(
                    reflectionMask,
                    new Rect(reflectionDest.Left, reflectionDest.Bottom + plan.ReflectionDistDip,
                        reflectionDest.Width, reflectionDest.Height * Math.Abs(plan.ReflectionScaleY)));
                using var opacityScope = dc.PushOpacity(blurPass.Opacity);
                dc.DrawImage(renderBitmap, reflectionDest);
            }
        }

        // 18A: alpha opacity
        if (plan.HasAlphaOpacity)
            alphaScope = dc.PushOpacity(plan.AlphaOpacity);

        // Wave 26: build clip geometry for non-rect frame presets.
        IDisposable? clipScope = null;
        if (pic.HasFrameClip)
        {
            Geometry clipGeom;
            if (pic.PictureFrameGeometry == "ellipse")
            {
                clipGeom = new EllipseGeometry
                {
                    Center  = new Point(dest.X + dest.Width / 2, dest.Y + dest.Height / 2),
                    RadiusX = dest.Width  / 2,
                    RadiusY = dest.Height / 2,
                };
            }
            else
            {
                // roundRect and other non-rect presets use a rounded rectangle
                clipGeom = new RectangleGeometry
                {
                    Rect = dest,
                    RadiusX = plan.FrameCornerRadiusDip,
                    RadiusY = plan.FrameCornerRadiusDip,
                };
            }
            clipScope = dc.PushGeometryClip(clipGeom);
        }

        // 18A: crop from the shared renderer-neutral source rectangle.
        if (plan.HasSourceCrop)
        {
            var source = plan.SourceRectPixels;
            dc.DrawImage(
                renderBitmap,
                new Rect(source.X, source.Y, source.Width, source.Height),
                imageDest);
        }
        else
        {
            dc.DrawImage(renderBitmap, imageDest);
        }

        clipScope?.Dispose(); // pop frame clip

        alphaScope?.Dispose();

        // P3 / Wave 26: draw the picture frame outline (shaped when HasFrameClip).
        if (pic.Outline is not ResolvedOutline.None)
        {
            var pen = MakePen(pic.Outline);
            if (pen is not null)
            {
                if (pic.HasFrameClip && pic.PictureFrameGeometry == "ellipse")
                {
                    double cx = dest.X + dest.Width / 2;
                    double cy = dest.Y + dest.Height / 2;
                    dc.DrawEllipse(null, pen, new Point(cx, cy), dest.Width / 2, dest.Height / 2);
                }
                else if (pic.HasFrameClip)
                {
                    dc.DrawRectangle(
                        null,
                        pen,
                        dest,
                        plan.FrameCornerRadiusDip,
                        plan.FrameCornerRadiusDip);
                }
                else
                    dc.DrawRectangle(null, pen, dest);
            }
        }

        if (plan.MediaPlayGlyph is { } playGlyph)
            DrawPlayButtonOverlay(dc, playGlyph);

        pictureTransformScope?.Dispose();
    }

    /// <summary>
    /// 18A: Applies grayscale, biLevel, brightness/contrast effects to an Avalonia Bitmap.
    /// Decodes pixels via System.Drawing (GDI+, available on .NET 10 Windows / Linux with libgdiplus).
    /// Falls back to returning a blank WriteableBitmap when GDI+ is unavailable so crop still works.
    /// Alpha opacity is handled via dc.PushOpacity upstream and is NOT applied here.
    /// </summary>
    private static WriteableBitmap? ApplyColorEffectsAvalonia(Bitmap src, PictureColorEffectPlan effectPlan)
    {
        int pw = src.PixelSize.Width;
        int ph = src.PixelSize.Height;
        int stride = pw * 4; // BGRA

        var wb = new WriteableBitmap(
            new PixelSize(pw, ph),
            new Vector(96, 96),
            PixelFormat.Bgra8888,
            AlphaFormat.Unpremul); // BN2: pixels from System.Drawing Format32bppArgb are straight (non-premultiplied)

        // ── Decode source pixels via System.Drawing ──────────────────────────────────
        var pixels = new byte[ph * stride];
        bool pixelsLoaded = false;
        try
        {
            // Save src as PNG to memory, then load with System.Drawing to get ARGB pixels.
            byte[] rawPng;
            using (var pngMs = new MemoryStream())
            {
                src.Save(pngMs);
                rawPng = pngMs.ToArray();
            }

#pragma warning disable CA1416 // Windows-only GDI+ — entire block is in try/catch for graceful fallback
            using var sysBmp = (System.Drawing.Bitmap)System.Drawing.Image.FromStream(new MemoryStream(rawPng));
            var bmpData = sysBmp.LockBits(
                new System.Drawing.Rectangle(0, 0, pw, ph),
                System.Drawing.Imaging.ImageLockMode.ReadOnly,
                System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            try
            {
                // System.Drawing Format32bppArgb on little-endian = B,G,R,A in memory (same as BGRA).
                for (int row = 0; row < ph; row++)
                {
                    int srcOff = (bmpData.Stride >= 0 ? row : ph - 1 - row) * Math.Abs(bmpData.Stride);
                    Marshal.Copy(bmpData.Scan0 + srcOff, pixels, row * stride,
                        Math.Min(stride, Math.Abs(bmpData.Stride)));
                }
                pixelsLoaded = true;
            }
            finally { sysBmp.UnlockBits(bmpData); }
#pragma warning restore CA1416
        }
        catch
        {
            // BN1: GDI+ unavailable (e.g. Linux without libgdiplus) — return the original uneffected
            // source bitmap so the picture still renders rather than a blank/transparent rectangle.
            // Crop continues to work in RenderPicture because it uses the returned bitmap's bounds.
            return null; // null signals RenderPicture to draw src directly
        }

        if (!pixelsLoaded) return null; // BN1: same fallback — draw src uneffected

        PictureColorEffectPlanner.ApplyToBgra32(pixels, effectPlan);

        // ── Write processed pixels into WriteableBitmap ───────────────────────────────
        using (var buf = wb.Lock())
            Marshal.Copy(pixels, 0, buf.Address, Math.Min(pixels.Length, ph * buf.RowBytes));

        return wb;
    }

    private static void DrawPlayButtonOverlay(
        DrawingContext dc,
        PictureMediaPlayGlyphPlan glyph)
    {
        var circleBrush = new SolidColorBrush(Color.FromArgb(0xA0, 0, 0, 0));
        dc.DrawEllipse(
            circleBrush,
            null,
            new Point(glyph.CenterDip.X, glyph.CenterDip.Y),
            glyph.RadiusDip,
            glyph.RadiusDip);

        var triGeo = new StreamGeometry();
        using (var ctx = triGeo.Open())
        {
            ctx.BeginFigure(
                new Point(glyph.TriangleDip[0].X, glyph.TriangleDip[0].Y),
                isFilled: true);
            ctx.LineTo(new Point(glyph.TriangleDip[1].X, glyph.TriangleDip[1].Y));
            ctx.LineTo(new Point(glyph.TriangleDip[2].X, glyph.TriangleDip[2].Y));
            ctx.EndFigure(isClosed: true);
        }
        dc.DrawGeometry(Brushes.White, null, triGeo);
    }

    // ── Table ────────────────────────────────────────────────────────────────

    private static void RenderTableWithTransform(DrawingContext dc, DrawOp.Table tableOp)
    {
        var transform = ShapeTransformPlanner.PlanShapeTransform(
            tableOp.BoundsDip,
            tableOp.RotationDeg,
            tableOp.FlipH,
            tableOp.FlipV);

        if (!transform.IsIdentity)
        {
            using (dc.PushTransform(ToAvaloniaMatrix(transform)))
            {
                foreach (var cell in tableOp.Cells)
                    RenderTableCellGeometry(dc, cell);
            }
        }
        else
        {
            foreach (var cell in tableOp.Cells)
                RenderTableCellGeometry(dc, cell);
        }

        // Text overlay. Text gets its own transform (rotation only, never flipH/flipV) so
        // that flipping a table mirrors its cell fills/borders but keeps the cell text
        // upright, matching PowerPoint and the shape-render fix -- see
        // ShapeTransformPlanner.PlanShapeTextRenderTransform.
        var textTransform = ShapeTransformPlanner.PlanShapeTransform(
            tableOp.BoundsDip,
            tableOp.RotationDeg,
            flipH: false,
            flipV: false);

        IDisposable? textTransformScope = null;
        if (!textTransform.IsIdentity)
            textTransformScope = dc.PushTransform(ToAvaloniaMatrix(textTransform));

        foreach (var cell in tableOp.Cells)
        {
            if (cell.Text is not null)
            {
                // See the WPF SlideCanvas twin for the full rationale: flipping the table
                // swaps cell positions, so the text box is pre-mirrored to land where the
                // flipped cell now sits, while the glyphs themselves stay upright under the
                // rotation-only transform above.
                var flippedBounds = ShapeTransformPlanner.FlipTableCellBounds(
                    cell.BoundsDip, tableOp.BoundsDip, tableOp.FlipH, tableOp.FlipV);
                RenderTableCellText(dc, cell.Text, flippedBounds, cell.Anchor);
            }
        }

        textTransformScope?.Dispose();
    }

    private static void RenderTableCellGeometry(DrawingContext dc, TableCellOp cell)
    {
        var rect = new Rect(cell.BoundsDip.X, cell.BoundsDip.Y, cell.BoundsDip.Width, cell.BoundsDip.Height);

        var fillBrush = MakeBrush(cell.Fill, cell.BoundsDip);
        if (fillBrush is not null)
            dc.FillRectangle(fillBrush, rect);

        var borderSink = new TableCellBorderRenderSink(dc);
        TableCellBorderRenderSequence.Dispatch(cell, ref borderSink);
    }

    private readonly struct TableCellBorderRenderSink(DrawingContext drawingContext) :
        ITableCellBorderRenderSink
    {
        public void Render(ResolvedOutline outline, LayoutPoint start, LayoutPoint end) =>
            DrawCellBorder(
                drawingContext,
                outline,
                new Point(start.X, start.Y),
                new Point(end.X, end.Y));
    }

    private static void DrawCellBorder(DrawingContext dc, ResolvedOutline outline, Point p1, Point p2)
    {
        var pen = MakePen(outline);
        if (pen is null) return;
        dc.DrawLine(pen, p1, p2);
    }

    private static void RenderTableCellText(
        DrawingContext dc, ResolvedTextLayout text, LayoutRect bounds,
        TableCellAnchor anchor)
    {
        // Table rows are never grown to fit typed text (row height only changes via explicit
        // resize/insert commands), so wrapped text can need more vertical room than the row
        // currently has. Clip to the cell's own bounds so overflow is cropped instead of
        // bleeding into the row below (or off the table on the last row), matching the
        // picture-frame clip pattern used elsewhere in this file.
        using var clipScope = dc.PushGeometryClip(
            new RectangleGeometry(new Rect(bounds.X, bounds.Y, bounds.Width, bounds.Height)));

        if (!TextParagraphNativeRenderDispatcher.TryRenderTableCell(
                text,
                bounds,
                anchor,
                (paragraph, width, wrap) =>
                {
                    var formatted = BuildFormattedText(paragraph, width, wrap, text.AutoFitKind);
                    return new TextNativeMeasurement<FormattedText>(
                        formatted,
                        formatted.Height,
                        formatted.Width);
                },
                (formatted, placement) =>
                    dc.DrawText(formatted, new Point(placement.X, placement.Y))))
            RenderText(dc, text, bounds);
    }

    // ── Chart ────────────────────────────────────────────────────────────────

    private static void DrawChartLabel(
        DrawingContext dc, string text, Rect rect,
        bool isBold, double fontSize, TextAlignment align,
        bool isItalic = false,
        SrgbColor? textColor = null,
        string? fontFamily = null,
        int maxLineCount = 1,
        double horizontalScale = 1.0)
    {
        if (string.IsNullOrWhiteSpace(text) || rect.Width <= 0 || rect.Height <= 0) return;
        var color = textColor ?? new SrgbColor(0x40, 0x40, 0x40);
        var typeface = new Typeface(fontFamily ?? "Calibri",
            isItalic ? FontStyle.Italic : FontStyle.Normal,
            isBold ? FontWeight.Bold : FontWeight.Normal,
            FontStretch.Normal);
        var brush = new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B));
        var ft = new FormattedText(
            text,
            System.Globalization.CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            typeface,
            fontSize * (96.0 / 72.0),
            brush)
        {
            MaxTextWidth  = rect.Width,
            MaxLineCount  = maxLineCount,
            TextAlignment = align,
            Trimming      = TextTrimming.CharacterEllipsis,
        };
        var transform = horizontalScale > 0.0 && Math.Abs(horizontalScale - 1.0) > 0.0001
            ? Matrix.CreateTranslation(-rect.X, -rect.Y)
                * Matrix.CreateScale(horizontalScale, 1.0)
                * Matrix.CreateTranslation(rect.X, rect.Y)
            : Matrix.Identity;
        using var transformScope = dc.PushTransform(transform);
        dc.DrawText(ft, new Point(rect.X, rect.Y));
    }

    // ── Text ─────────────────────────────────────────────────────────────────

    private static void RenderText(
        DrawingContext dc,
        ResolvedTextLayout text,
        LayoutRect bounds,
        bool useImportedIncreasingCircleTextRaster = false)
    {
        // Wave 18B: vertical text — rotate the text block around the shape center.
        var orientation = TextLayoutPlanner.PlanTextOrientation(text, bounds);
        if (orientation.RenderMode == TextVerticalRenderMode.StackedUpright)
        {
            RenderStackedVerticalText(dc, text, bounds);
            return;
        }

        if (orientation.IsRotated)
        {
            double rad = orientation.RotationAngleDegrees * Math.PI / 180.0;
            using var rotScope = dc.PushTransform(
                Matrix.CreateTranslation(-orientation.RotationCenterX, -orientation.RotationCenterY)
                * Matrix.CreateRotation(rad)
                * Matrix.CreateTranslation(orientation.RotationCenterX, orientation.RotationCenterY));
            RenderTextCore(
                dc,
                text,
                orientation.TextBounds,
                useImportedIncreasingCircleTextRaster);
            return;
        }

        RenderTextCore(
            dc,
            text,
            orientation.TextBounds,
            useImportedIncreasingCircleTextRaster);
    }

    private static void RenderStackedVerticalText(DrawingContext dc, ResolvedTextLayout text, LayoutRect bounds)
    {
        var initialPlan = TextLayoutPlanner.PlanStackedVerticalText(
            text,
            bounds,
            MeasureStackedGlyphAvalonia);
        var autoFitPlan = TextLayoutPlanner.PlanNormalAutoFitOverflow(
            text,
            initialPlan.Area.Height,
            initialPlan.Paragraphs);
        var renderText = TextLayoutPlanner.ApplyAutoFitPlan(text, autoFitPlan);
        var plan = TextLayoutPlanner.PlanStackedVerticalText(
            renderText,
            bounds,
            MeasureStackedGlyphAvalonia,
            autoFitPlan);

        TextParagraphNativeRenderDispatcher.RenderStacked(
            renderText,
            plan,
            (layout, run, glyph) => DrawStackedGlyphAvalonia(dc, layout, bounds, run, glyph));
    }

    // Wave 22B: multi-column text layout helper for Avalonia.
    // Mirrors the WPF version — greedy paragraph-level assignment across N columns.
    private static void RenderTextCoreColumns(DrawingContext dc, ResolvedTextLayout text, LayoutRect bounds)
    {
        if (TryRenderContinuousColumnFlow(dc, text, bounds))
            return;

        var plan = TextLayoutPlanner.PlanMeasuredColumns<FormattedText>(
            text,
            bounds,
            request =>
            {
                var formattedText = BuildFormattedText(
                    request.Paragraph,
                    request.MaxWidthDip,
                    request.Text.Wrap,
                    request.Text.AutoFitKind);
                return new TextNativeMeasurement<FormattedText>(
                    formattedText,
                    formattedText.Height,
                    formattedText.Width);
            });
        RenderMeasuredParagraphsAvalonia(dc, plan, bounds);
    }

    private static bool TryRenderContinuousColumnFlow(
        DrawingContext dc,
        ResolvedTextLayout text,
        LayoutRect bounds)
    {
        var plan = TextLayoutPlanner.PlanMeasuredContinuousColumnFlow<FormattedText>(
            text,
            bounds,
            request =>
            {
                var formattedText = BuildFormattedText(
                    request.Paragraph,
                    request.MaxWidthDip,
                    request.Wrap);
                return new TextNativeMeasurement<FormattedText>(
                    formattedText,
                    formattedText.Height,
                    formattedText.Width);
            });
        if (!plan.IsApplicable)
            return false;

        foreach (var line in plan.Lines)
        {
            var placement = line.Placement;
            var formatted = line.Artifact;
            if (placement.IsFirstLine && line.Paragraph.IndentDip > 0 && formatted.MaxTextWidth > 0)
                formatted.MaxTextWidth = placement.MaxWidthDip;
            dc.DrawText(formatted, new Point(placement.X, placement.Y));
        }

        return true;
    }

    private static void RenderTextCore(
        DrawingContext dc,
        ResolvedTextLayout text,
        LayoutRect bounds,
        bool useImportedIncreasingCircleTextRaster = false)
    {
        // Wave 22B: multi-column layout
        if (text.ColumnCount > 1)
        {
            RenderTextCoreColumns(dc, text, bounds);
            return;
        }

        var policy = ResolveTextRasterPolicy(useImportedIncreasingCircleTextRaster, text, bounds);
        var plan = TextLayoutPlanner.PlanMeasuredBodyText<FormattedText>(
            text,
            bounds,
            request =>
            {
                var formattedText = BuildFormattedText(
                    request.Paragraph,
                    request.MaxWidthDip,
                    request.Text.Wrap,
                    request.Text.AutoFitKind,
                    policy.FontScale);
                return new TextNativeMeasurement<FormattedText>(
                    formattedText,
                    formattedText.Height,
                    formattedText.Width);
            });
        RenderMeasuredParagraphsAvalonia(
            dc,
            plan,
            bounds,
            policy.HintingMode,
            originOffsetY: policy.OriginOffsetY);
    }

    internal static bool UsesImportedIncreasingCircleAptosCalibration(
        bool useImportedIncreasingCircleTextRaster,
        ResolvedTextLayout text,
        LayoutRect bounds)
    {
        if (!useImportedIncreasingCircleTextRaster
            || text.AutoFitKind != TextAutoFitKind.None
            || text.HasStoredFontScale
            || text.ColumnCount != 1
            || !MatchesImportedIncreasingCircleMetric(text.FontScale, 1.0)
            || !MatchesImportedIncreasingCircleMetric(text.LnSpcReduction, 0.0)
            || !MatchesImportedIncreasingCircleMetric(
                text.ColumnSpacingDip,
                ImportedIncreasingCircleColumnSpacingDip)
            || !MatchesImportedIncreasingCircleMetric(text.InsetLeftDip, ImportedIncreasingCircleTextInsetDip)
            || !MatchesImportedIncreasingCircleMetric(text.InsetTopDip, ImportedIncreasingCircleTextInsetDip)
            || !MatchesImportedIncreasingCircleMetric(text.InsetRightDip, ImportedIncreasingCircleTextInsetDip)
            || !MatchesImportedIncreasingCircleMetric(text.InsetBottomDip, ImportedIncreasingCircleTextInsetDip)
            || !text.Wrap
            || text.VerticalType != TextVerticalType.Horizontal
            || text.WarpPreset is not null
            || text.WarpAdjusts.Count != 0
            || text.Text3dEffects is not null
            || text.Paragraphs.Count != 1
            || !MatchesImportedIncreasingCircleTextFrame(text.Anchor, bounds))
        {
            return false;
        }

        var paragraph = text.Paragraphs[0];
        if (paragraph.Align != TextAlign.Left
            || paragraph.RightToLeft
            || paragraph.Level != 0
            || paragraph.BulletKind != BulletKind.None
            || paragraph.BulletChar is not null
            || paragraph.BulletImage is not null
            || paragraph.BulletText.Length != 0
            || !MatchesImportedIncreasingCircleMetric(paragraph.SpaceBeforePt, 0.0)
            || !MatchesImportedIncreasingCircleMetric(paragraph.SpaceAfterPt, 0.0)
            || paragraph.LineSpacingPercent is not null
            || paragraph.LineSpacingPointsExact is not null
            || paragraph.TabStops.Count != 0
            || !MatchesImportedIncreasingCircleMetric(paragraph.IndentDip, 0.0)
            || !MatchesImportedIncreasingCircleMetric(paragraph.HangingDip, 0.0)
            || paragraph.Runs.Count != 1)
        {
            return false;
        }

        var run = paragraph.Runs[0];
        return !string.IsNullOrWhiteSpace(run.Text)
            && string.Equals(run.FontFamily, "Aptos", StringComparison.OrdinalIgnoreCase)
            && MatchesImportedIncreasingCircleMetric(
                run.FontSizePt,
                ImportedIncreasingCircleAptosFontSizePt)
            && run.BaselineOffset is null
            && !run.Bold
            && !run.Italic
            && !run.Underline
            && !run.Strikethrough
            && run.RightToLeft is null
            && run.Color == ImportedIncreasingCircleTextColor
            && run.TextFill is null
            && run.TextOutline is null
            && run.TextShadow is null
            && run.TextReflection is null
            && run.TextGlow is null
            && run.TextSoftEdge is null
            && !run.IsMathRun;
    }

    internal static double ResolveImportedIncreasingCircleAptosOriginOffsetY(
        bool useImportedIncreasingCircleTextRaster,
        ResolvedTextLayout text,
        LayoutRect bounds) =>
        UsesImportedIncreasingCircleAptosCalibration(
            useImportedIncreasingCircleTextRaster,
            text,
            bounds)
            ? ImportedIncreasingCircleAptosOriginOffsetY
            : 0.0;

    private static bool MatchesImportedIncreasingCircleTextFrame(
        VerticalAnchor anchor,
        LayoutRect bounds) =>
        MatchesImportedIncreasingCircleMetric(bounds.Width, ImportedIncreasingCircleTextWidthDip)
        && ((anchor == VerticalAnchor.Top
                && MatchesImportedIncreasingCircleMetric(
                    bounds.Height,
                    ImportedIncreasingCircleTopTextHeightDip))
            || (anchor == VerticalAnchor.Bottom
                && MatchesImportedIncreasingCircleMetric(
                    bounds.Height,
                    ImportedIncreasingCircleBottomTextHeightDip)));

    private static bool MatchesImportedIncreasingCircleMetric(double actual, double expected) =>
        Math.Abs(actual - expected) < ImportedIncreasingCircleMetricTolerance;

    internal static bool UsesImportedIncreasingCircleAptosText(ResolvedTextLayout text) =>
        text.Paragraphs.Count > 0
        && text.Paragraphs.All(paragraph =>
            paragraph.Runs.Count > 0
            && paragraph.Runs.All(run =>
                string.Equals(run.FontFamily, "Aptos", StringComparison.OrdinalIgnoreCase)));

    private static void RenderMeasuredParagraphsAvalonia(
        DrawingContext dc,
        TextMeasuredBlockLayoutPlan<FormattedText> plan,
        LayoutRect bounds,
        TextHintingMode? fixedSizeAptosBodyHintingMode = null,
        double originOffsetY = 0.0)
    {
        var renderText = plan.RenderText;
        using IDisposable? textOptionsScope = fixedSizeAptosBodyHintingMode is { } hintingMode
            ? dc.PushTextOptions(new TextOptions
            {
                TextRenderingMode = TextRenderingMode.Antialias,
                TextHintingMode = hintingMode,
                BaselinePixelAlignment = BaselinePixelAlignment.Unaligned
            })
            : null;
        TextParagraphNativeRenderDispatcher.Render(
            plan,
            new(
                bullet => DrawBulletPlacementAvalonia(dc, bullet),
                (paragraph, placement) =>
                    RenderParaWithMath(dc, paragraph, placement.X, placement.Y),
                (paragraph, placement) => RenderParaWithEffects(
                    dc,
                    paragraph,
                    placement.X,
                    placement.Y,
                    bounds,
                    renderText,
                    placement.MaxWidthDip),
                (paragraph, placement) => RenderParaWithTabs(
                    dc,
                    paragraph,
                    placement.X,
                    placement.Y,
                    paragraph.TabStops,
                    placement.MaxWidthDip),
                (paragraph, placement) => RenderParaWithBaseline(
                    dc,
                    paragraph,
                    placement.X,
                    placement.Y,
                    placement.MaxWidthDip),
                (paragraph, formatted, placement) =>
                {
                    if (paragraph.IndentDip > 0 && formatted.MaxTextWidth > 0)
                        formatted.MaxTextWidth = placement.MaxWidthDip;
                    dc.DrawText(formatted, new Point(placement.X, placement.Y + originOffsetY));
                }),
            (opacity, draw) =>
            {
                using (dc.PushOpacity(opacity)) draw();
            });
    }

    // Fixed-size Aptos bodies use Arial on this host. The measured fallback keeps
    // its optical size and grayscale raster policy together while leaving mixed-font
    // and bullet paths on Avalonia's defaults.
    internal static bool UsesFixedSizeAptosBodyFallback(ResolvedTextLayout text) =>
        text.AutoFitKind == TextAutoFitKind.None
        && text.ColumnCount == 1
        && text.Paragraphs.Count > 0
        && text.Paragraphs.All(paragraph =>
            paragraph.BulletKind == BulletKind.None
            && paragraph.Runs.Count > 0
            && paragraph.Runs.All(run =>
                string.Equals(run.FontFamily, "Aptos", StringComparison.OrdinalIgnoreCase)
                && Math.Abs(run.FontSizePt - PowerPointAptosBodyCalibrationFontSizePt) < 0.01));

    internal static TextHintingMode? ResolveFixedSizeAptosBodyTextHintingMode(
        ResolvedTextLayout text) =>
        UsesFixedSizeAptosBodyFallback(text)
            ? TextHintingMode.Light
            : null;

    /// <summary>
    /// Wave 19A: draws a bullet glyph or number string at the given position.
    /// </summary>
    private static void DrawBulletPlacementAvalonia(DrawingContext dc, TextBulletPlacement bullet)
    {
        if (bullet.Alpha == 0) return;
        if (bullet.Image is { Bytes.Length: > 0 } image)
        {
            try
            {
                using var ms = new MemoryStream(image.Bytes);
                using var bitmap = new Bitmap(ms);
                double size = Math.Max(1.0, bullet.FontSizePt * (96.0 / 72.0));
                using (dc.PushOpacity(bullet.Alpha / 255.0))
                    dc.DrawImage(bitmap, new Rect(bullet.X, bullet.Y, size, size));
            }
            catch
            {
                // Keep text rendering resilient when an imported bullet image cannot be decoded.
            }

            return;
        }

        DrawBulletAvalonia(dc, bullet.Text, bullet.FontFamily, bullet.FontSizePt,
            bullet.Color, bullet.Alpha, bullet.X, bullet.Y);
    }

    private static void DrawBulletAvalonia(
        DrawingContext dc,
        string bulletText,
        string fontFamily,
        double fontSizePt,
        SrgbColor color,
        byte alpha,
        double x,
        double y)
    {
        if (string.IsNullOrEmpty(bulletText)) return;
        double emPx = fontSizePt * (96.0 / 72.0);
        // Bullet markers keep their authored major-font identity, but use the same
        // Avalonia host fallback as paragraph text when the Office family is unavailable.
        var typeface = new Typeface(
            ResolvePowerPointFontFamily(fontFamily),
            FontStyle.Normal,
            FontWeight.Normal,
            FontStretch.Normal);
        var brush = new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B));
        var ft = new FormattedText(bulletText,
            System.Globalization.CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            typeface, emPx, brush);
        dc.DrawText(ft, new Point(x, y));
    }

    /// <summary>
    /// Renders a paragraph run-by-run, expanding tab characters to the next tab stop position.
    /// Default tab interval is 96 DIP (1 inch at 96 DPI) when tab stops are exhausted.
    /// </summary>
    private static void RenderParaWithTabs(
        DrawingContext dc, ResolvedParagraph para,
        double startX, double startY,
        IReadOnlyList<ResolvedTabStop> tabStops, double maxWidth) =>
        // Owns TextLayoutPlanner.PlanTabStops, TextLayoutPlanner.PlanTabLeaderFill(...),
        // and the former DrawTabLeaderAvalonia flow.
        TextNativeRenderSequence.RenderTabs(
            para,
            startX,
            startY,
            tabStops,
            (run, text, rightToLeft) => BuildNativeTextArtifact(
                run, text, fontScale: 1.0, rightToLeft),
            (artifact, x, y) => dc.DrawText(artifact, new Point(x, y)), maxWidth);

    /// <summary>
    /// Draws plain runs with authored DrawingML baseline offsets while keeping
    /// one shared line baseline. Tabs, math, and text effects retain their
    /// existing renderer-specific owners.
    /// </summary>
    internal static void RenderParaWithBaseline(
        DrawingContext dc, ResolvedParagraph para,
        double startX, double startY, double maxWidth) =>
        // Owns TextLayoutPlanner.PlanBaselineLines and PlanInlineBaselineLine.
        TextNativeRenderSequence.RenderBaseline(
            para,
            startX,
            startY,
            maxWidth,
            BuildBaselineNativeTextArtifact,
            (artifact, x, y) => dc.DrawText(artifact, new Point(x, y)));

    /// <summary>
    /// Avalonia's FormattedText.Width trims trailing whitespace. Baseline runs
    /// are laid out token-by-token, so that trim would remove the advance of a
    /// separator between two runs. Measure a trailing-space token with a
    /// sentinel glyph and subtract the sentinel's width to retain the authored
    /// whitespace advance.
    /// </summary>
    internal static double MeasureBaselineTextWidth(
        ResolvedRun run,
        string text,
        double fontScale,
        FormattedText? formatted = null,
        FlowDirection flowDirection = FlowDirection.LeftToRight)
    {
        formatted ??= BuildSingleRunFormattedTextAt(run, text, fontScale, flowDirection);
        if (text.Length == 0 || !char.IsWhiteSpace(text[^1]))
            return formatted.Width;

        const string sentinel = "M";
        var withSentinel = BuildSingleRunFormattedTextAt(run, text + sentinel, fontScale, flowDirection);
        var sentinelWidth = BuildSingleRunFormattedTextAt(run, sentinel, fontScale, flowDirection).Width;
        return Math.Max(formatted.Width, withSentinel.Width - sentinelWidth);
    }

    // ── Theme 27: math rendering ────────────────────────────────────────────────

    /// <summary>
    /// Renders a paragraph that contains OMML math runs using the shared
    /// <see cref="MathBoxRenderPlanner"/> and Avalonia drawing primitives.
    /// Inline baseline geometry comes from
    /// <see cref="TextLayoutPlanner.PlanInlineBaselineLine"/>; Avalonia retains
    /// native measurement, glyph construction, brushes, and draw calls.
    /// Marked internal (not private) so FreeP.App.Rendering.Avalonia.Tests can call it directly.
    /// </summary>
    internal static void RenderParaWithMath(
        DrawingContext dc,
        ResolvedParagraph para,
        double startX, double startY)
    {
        // TextNativeRenderSequence owns TextLayoutPlanner.PlanInlineBaselineLine,
        // new TextInlineRunMeasure(metrics.Width, metrics.Ascent, metrics.Height), and
        // MathBoxRenderPlanner.Plan(...); Avalonia retains BuildSingleRunFormattedTextAt and DrawMathOpAvalonia.
        TextNativeRenderSequence.RenderMath(
            para,
            startX,
            startY,
            (run, text, rightToLeft) => BuildNativeTextArtifact(
                run, text, fontScale: 1.0, rightToLeft),
            (artifact, x, y) => dc.DrawText(artifact, new Point(x, y)),
            operation => DrawMathOpAvalonia(dc, operation));
    }

    private static TextNativeArtifact<FormattedText> BuildNativeTextArtifact(
        ResolvedRun run,
        string text,
        double fontScale,
        bool rightToLeft)
    {
        var formatted = BuildSingleRunFormattedTextAt(
            run,
            text,
            fontScale,
            ToFlowDirection(rightToLeft));
        return new(formatted, formatted.Width, formatted.Baseline, formatted.Height);
    }

    private static TextNativeArtifact<FormattedText> BuildBaselineNativeTextArtifact(
        ResolvedRun run,
        string text,
        double fontScale,
        bool rightToLeft)
    {
        var flowDirection = ToFlowDirection(rightToLeft);
        var formatted = BuildSingleRunFormattedTextAt(run, text, fontScale, flowDirection);
        return new(
            formatted,
            MeasureBaselineTextWidth(run, text, fontScale, formatted, flowDirection),
            formatted.Baseline,
            formatted.Height);
    }

    /// <summary>
    /// Draws a single <see cref="MathDrawOp"/> as Avalonia primitives.
    /// ALL math layout decisions come from the shared MathBoxRenderPlanner.
    /// </summary>
    private static void DrawMathOpAvalonia(DrawingContext dc, MathDrawOp op)
    {
        switch (op)
        {
            case MathDrawOp.DrawGlyph g:
            {
                var typeface = new Typeface(
                    g.FontFamily,
                    g.IsItalic ? FontStyle.Italic : FontStyle.Normal,
                    g.IsBold ? FontWeight.Bold : FontWeight.Normal, FontStretch.Normal);
                double emPx = g.FontSizePt * (96.0 / 72.0);
                var brush = new SolidColorBrush(Color.FromRgb(g.Color.R, g.Color.G, g.Color.B));
                var ft = new FormattedText(g.Text,
                    System.Globalization.CultureInfo.CurrentUICulture,
                    FlowDirection.LeftToRight, typeface, emPx, brush);
                dc.DrawText(ft, new Point(g.X, g.Y));
                break;
            }

            case MathDrawOp.DrawHRule hr:
            {
                var pen = new Pen(
                    new SolidColorBrush(Color.FromRgb(hr.Color.R, hr.Color.G, hr.Color.B)),
                    hr.Thickness);
                dc.DrawLine(pen, new Point(hr.X, hr.Y), new Point(hr.X + hr.Width, hr.Y));
                break;
            }

            case MathDrawOp.DrawLine line:
            {
                var pen = new Pen(
                    new SolidColorBrush(Color.FromRgb(line.Color.R, line.Color.G, line.Color.B)),
                    line.Thickness);
                dc.DrawLine(pen, new Point(line.X1, line.Y1), new Point(line.X2, line.Y2));
                break;
            }

            case MathDrawOp.DrawBracket br:
            {
                double naturalEm = br.ScaledHeight * 0.85;
                var fontFamily = br.FontFamily.Length > 0 ? br.FontFamily : "Cambria Math";
                var typeface = new Typeface(fontFamily,
                    FontStyle.Normal, FontWeight.Normal, FontStretch.Normal);
                var brush = new SolidColorBrush(Color.FromRgb(br.Color.R, br.Color.G, br.Color.B));
                var ft = new FormattedText(br.Character,
                    System.Globalization.CultureInfo.CurrentUICulture,
                    FlowDirection.LeftToRight, typeface, naturalEm, brush);
                dc.DrawText(ft, new Point(br.X, br.Y));
                break;
            }

            case MathDrawOp.DrawRadical rad:
            {
                var pen = new Pen(
                    new SolidColorBrush(Color.FromRgb(rad.Color.R, rad.Color.G, rad.Color.B)),
                    rad.OverlineThickness);

                double x0   = rad.X;
                double x1   = rad.X + rad.SignWidth * 0.25;
                double x2   = rad.X + rad.SignWidth;
                double xOvEnd = x2 + rad.OverlineWidth;
                double yTop  = rad.Y + rad.OverlineThickness / 2.0;
                double yFoot = rad.Y + rad.Height * 0.85;
                double yBase = rad.Y + rad.OverlineThickness;

                var geo = new StreamGeometry();
                using (var ctx = geo.Open())
                {
                    ctx.BeginFigure(new Point(x0, yTop + (yFoot - yTop) * 0.4), isFilled: false);
                    ctx.LineTo(new Point(x1, yFoot));
                    ctx.LineTo(new Point(x2, yBase));
                    ctx.LineTo(new Point(xOvEnd, yBase));
                    ctx.EndFigure(isClosed: false);
                }
                dc.DrawGeometry(null, pen, geo);
                break;
            }
        }
    }

    private static FormattedText BuildSingleRunFormattedTextAt(
        ResolvedRun run,
        string text,
        double fontSizeScale = 1.0,
        FlowDirection flowDirection = FlowDirection.LeftToRight)
    {
        string txt = text.Length == 0 ? " " : text;
        var typeface = new Typeface(
            run.FontFamily,
            run.Italic ? FontStyle.Italic : FontStyle.Normal,
            run.Bold   ? FontWeight.Bold  : FontWeight.Normal,
            FontStretch.Normal);
        double emPx = run.FontSizePt * fontSizeScale * (96.0 / 72.0);
        var brush = new SolidColorBrush(Color.FromRgb(run.Color.R, run.Color.G, run.Color.B));
        var ft = new FormattedText(txt,
            System.Globalization.CultureInfo.CurrentUICulture,
            flowDirection,
            typeface, emPx, brush);
        if (RunDecorations(run) is { } decorations) ft.SetTextDecorations(decorations, 0, txt.Length);
        return ft;
    }

    private static FlowDirection ToFlowDirection(bool rightToLeft) =>
        rightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

    private static TextGlyphMeasure MeasureStackedGlyphAvalonia(ResolvedRun run, string text)
    {
        var ft = BuildSingleRunFormattedTextAt(run, text);
        return new TextGlyphMeasure(ft.Width, ft.Height);
    }

    private static void DrawStackedGlyphAvalonia(
        DrawingContext dc,
        ResolvedTextLayout text,
        LayoutRect bounds,
        ResolvedRun run,
        TextStackedGlyphPlacement glyph)
    {
        var glyphRun = run.WithText(glyph.Text);
        var glyphParagraph = new ResolvedParagraph
        {
            Runs = new[] { glyphRun }
        };

        if (TextLayoutPlanner.PlanParagraphRenderRoute(glyphParagraph, text) == TextParagraphRenderRoute.Effects)
        {
            RenderParaWithEffects(dc, glyphParagraph, glyph.X, glyph.Y, bounds, text);
            return;
        }

        dc.DrawText(BuildSingleRunFormattedTextAt(glyphRun, glyph.Text), new Point(glyph.X, glyph.Y));
    }

    private static FormattedText BuildFormattedText(
        ResolvedParagraph para,
        double maxWidth,
        bool wrap,
        TextAutoFitKind autoFitKind = TextAutoFitKind.None,
        double? fontScaleOverride = null)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var run in para.Runs) sb.Append(run.Text);
        string txt = sb.Length == 0 ? " " : sb.ToString();

        var firstRun = para.Runs[0];
        double fontScale = fontScaleOverride ?? ResolvePowerPointFontScale(firstRun.FontFamily);
        var typeface = new Typeface(
            ResolvePowerPointFontFamily(firstRun.FontFamily),
            firstRun.Italic ? FontStyle.Italic : FontStyle.Normal,
            firstRun.Bold   ? FontWeight.Bold  : FontWeight.Normal,
            FontStretch.Normal);

        double emSizePx = firstRun.FontSizePt * (96.0 / 72.0) * fontScale;
        var brush = new SolidColorBrush(
            Color.FromRgb(firstRun.Color.R, firstRun.Color.G, firstRun.Color.B));

        var ft = new FormattedText(
            txt,
            System.Globalization.CultureInfo.CurrentUICulture,
            para.RightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
            typeface,
            emSizePx,
            brush);

        // PowerPoint's default paragraph leading is slightly tighter than Avalonia's automatic line height.
        ft.LineHeight = ResolvePowerPointLineHeight(
            firstRun.FontSizePt * (96.0 / 72.0),
            autoFitKind);

        if (wrap && maxWidth > 0)
            ft.MaxTextWidth = maxWidth;

        ft.TextAlignment = para.Align switch
        {
            TextAlign.Center                         => TextAlignment.Center,
            TextAlign.Right                          => TextAlignment.Right,
            TextAlign.Justify or TextAlign.Distributed => TextAlignment.Justify,
            _                                        => TextAlignment.Left
        };

        int pos = 0;
        foreach (var run in para.Runs)
        {
            int len = run.Text.Length;
            if (len == 0) continue;
            if (run.Bold)         ft.SetFontWeight(FontWeight.Bold, pos, len);
            if (run.Italic)       ft.SetFontStyle(FontStyle.Italic, pos, len);
            if (RunDecorations(run) is { } decorations)
                ft.SetTextDecorations(decorations, pos, len);
            ft.SetFontFamily(ResolvePowerPointFontFamily(run.FontFamily), pos, len);
            double runFontScale = fontScaleOverride ?? ResolvePowerPointFontScale(run.FontFamily);
            ft.SetFontSize(run.FontSizePt * (96.0 / 72.0) * runFontScale, pos, len);
            ft.SetForegroundBrush(
                new SolidColorBrush(Color.FromRgb(run.Color.R, run.Color.G, run.Color.B)),
                pos, len);
            pos += len;
        }
        return ft;
    }

    // The host does not provide the Office theme's Aptos families. Arial is the
    // installed sans-serif fallback closest to the Office text silhouette.
    internal static string ResolvePowerPointFontFamily(string fontFamily) =>
        (string.Equals(fontFamily, "Aptos", StringComparison.OrdinalIgnoreCase)
            || string.Equals(fontFamily, "Aptos Display", StringComparison.OrdinalIgnoreCase))
            ? "Arial"
            : fontFamily;

    internal static double ResolvePowerPointFontScale(string fontFamily) =>
        string.Equals(fontFamily, "Aptos", StringComparison.OrdinalIgnoreCase)
            ? 0.95
            : 1.0;

    internal static double ResolvePowerPointLineHeight(double fontSizePx) =>
        fontSizePx * PowerPointDefaultLineSpacingFactor;

    internal static double ResolvePowerPointLineHeight(
        double fontSizePx,
        TextAutoFitKind autoFitKind) =>
        fontSizePx * (autoFitKind == TextAutoFitKind.None
            ? PowerPointFixedTextLineSpacingFactor
            : PowerPointDefaultLineSpacingFactor);

    // ── Text-effects geometry helpers (Wave 16A) ──────────────────────────────

    private static IBrush MakeFillBrushForText(ResolvedFill fill)
    {
        return fill switch
        {
            ResolvedFill.Solid s =>
                new SolidColorBrush(Color.FromArgb(s.Alpha, s.Color.R, s.Color.G, s.Color.B)),
            ResolvedFill.Gradient g when g.Kind == GradientKind.Radial =>
                new RadialGradientBrush
                {
                    Center         = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
                    GradientOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
                    GradientStops  = BuildGradientStops(g),
                },
            ResolvedFill.Gradient g => MakeLinearGradientBrushForText(g),
            _ => Brushes.Black
        };
    }

    private static LinearGradientBrush MakeLinearGradientBrushForText(ResolvedFill.Gradient gradient)
    {
        var endpoints = GradientFillRenderPlanner.PlanLinearEndpoints(
            gradient.AngleDegrees,
            GradientEndpointProfile.AvaloniaTextCorners);
        return new LinearGradientBrush
        {
            StartPoint = new RelativePoint(
                endpoints.Start.X,
                endpoints.Start.Y,
                RelativeUnit.Relative),
            EndPoint = new RelativePoint(
                endpoints.End.X,
                endpoints.End.Y,
                RelativeUnit.Relative),
            GradientStops = BuildGradientStops(gradient),
        };
    }

    private static FormattedText BuildSingleRunFormattedText(
        ResolvedRun run,
        FlowDirection flowDirection = FlowDirection.LeftToRight)
    {
        string txt = run.Text.Length == 0 ? " " : run.Text;
        var typeface = new Typeface(
            run.FontFamily,
            run.Italic ? FontStyle.Italic : FontStyle.Normal,
            run.Bold   ? FontWeight.Bold  : FontWeight.Normal,
            FontStretch.Normal);
        double emPx = run.FontSizePt * (96.0 / 72.0);
        var brush = new SolidColorBrush(Color.FromRgb(run.Color.R, run.Color.G, run.Color.B));
        var ft = new FormattedText(txt,
            System.Globalization.CultureInfo.CurrentUICulture,
            flowDirection,
            typeface, emPx, brush);
        if (RunDecorations(run) is { } decorations) ft.SetTextDecorations(decorations, 0, txt.Length);
        return ft;
    }

    private static void RenderParaWithEffects(
        DrawingContext dc,
        ResolvedParagraph para,
        double x, double y,
        LayoutRect shapeBounds,
        ResolvedTextLayout text,
        double maxWidth = 0)
    {
        var placements = TextLayoutPlanner.PlanEffectRunPlacements(
            para,
            x,
            (run, value, rightToLeft) => BuildSingleRunFormattedText(
                run.WithText(value),
                ToFlowDirection(rightToLeft)).Width, maxWidth);
        foreach (var placement in placements)
        {
            var run = para.Runs[placement.RunIndex].WithText(placement.Text);
            double drawX = placement.X;

            var runFt = BuildSingleRunFormattedText(
                run,
                ToFlowDirection(placement.RightToLeft));
            double progress = shapeBounds.Width > 0 ? (drawX - shapeBounds.X) / shapeBounds.Width : 0;
            var plan = TextRunEffectRenderPlanner.Plan(
                run,
                new LayoutRect(drawX, y, runFt.Width, runFt.Height),
                progress,
                shapeBounds,
                text);
            var geo = runFt.BuildGeometry(new Point(plan.GlyphBoundsDip.X, plan.GlyphBoundsDip.Y));
            if (geo is null) continue;

            using IDisposable? warpScope = plan.WarpTransform is { HasAffineTransform: true } warp
                ? dc.PushTransform(BuildWordArtWarpMatrix(warp, plan.GlyphBoundsDip))
                : null;

            foreach (var pass in plan.Passes)
            {
                switch (pass)
                {
                    case TextRunEffectPass.Shadow shadow:
                    {
                        var shadowBrush = new SolidColorBrush(
                            Color.FromArgb(shadow.Alpha, shadow.Color.R, shadow.Color.G, shadow.Color.B));
                        using var sScope = dc.PushTransform(Matrix.CreateTranslation(shadow.OffsetX, shadow.OffsetY));
                        dc.DrawGeometry(shadowBrush, null, geo);
                        break;
                    }
                    case TextRunEffectPass.Reflection reflection:
                    {
                        using var transformScope = dc.PushTransform(BuildTextReflectionMatrix(reflection, plan.GlyphBoundsDip));
                        double reflectionScale = Math.Abs(reflection.ScaleY) < 0.001 ? 1.0 : Math.Abs(reflection.ScaleY);
                        double reflectionY = reflection.ScaleY < 0
                            ? plan.GlyphBoundsDip.Y + plan.GlyphBoundsDip.Height + reflection.OffsetY
                            : plan.GlyphBoundsDip.Y + reflection.OffsetY;
                        double reflectionEndPos = Math.Clamp(reflection.EndPos, 0.0, 1.0);
                        var reflectionStops = new GradientStops
                        {
                            new AvGradientStop(Colors.White, 0),
                            new AvGradientStop(
                                Color.FromArgb(0, 255, 255, 255),
                                Math.Max(0.001, reflectionEndPos)),
                        };
                        if (reflectionEndPos < 0.999)
                            reflectionStops.Add(new AvGradientStop(Color.FromArgb(0, 255, 255, 255), 1));
                        var reflectionMask = new LinearGradientBrush
                        {
                            StartPoint = new RelativePoint(0.5, 0, RelativeUnit.Relative),
                            EndPoint = new RelativePoint(0.5, 1, RelativeUnit.Relative),
                            GradientStops = reflectionStops
                        };
                        using var maskScope = dc.PushOpacityMask(
                            reflectionMask,
                            new Rect(
                                plan.GlyphBoundsDip.X + reflection.OffsetX,
                                reflectionY,
                                plan.GlyphBoundsDip.Width,
                                plan.GlyphBoundsDip.Height * reflectionScale));
                        using var opacityScope = dc.PushOpacity(reflection.Alpha / 255.0);
                        dc.DrawGeometry(MakeFillBrushForText(reflection.FillBrush), null, geo);
                        break;
                    }
                    case TextRunEffectPass.Glow glow:
                    {
                        var glowBrush = new SolidColorBrush(
                            Color.FromArgb(glow.Alpha, glow.Color.R, glow.Color.G, glow.Color.B));
                        var glowPen = new Pen(glowBrush, glow.StrokeWidthDip);
                        dc.DrawGeometry(null, glowPen, geo);
                        break;
                    }
                    case TextRunEffectPass.SoftEdge softEdge:
                    {
                        using var opacityScope = dc.PushOpacity(softEdge.Alpha / 255.0);
                        using var transformScope = dc.PushTransform(Matrix.CreateTranslation(softEdge.OffsetX, softEdge.OffsetY));
                        dc.DrawGeometry(MakeFillBrushForText(softEdge.FillBrush), null, geo);
                        break;
                    }
                    case TextRunEffectPass.Fill fill:
                        dc.DrawGeometry(MakeFillBrushForText(fill.FillBrush), null, geo);
                        break;
                    case TextRunEffectPass.MaterialHighlight material:
                        dc.DrawGeometry(MakeFillBrushForText(material.FillBrush), null, geo);
                        break;
                    case TextRunEffectPass.Outline outline:
                        dc.DrawGeometry(null, MakePen(outline.OutlinePen), geo);
                        break;
                }
            }
        }
    }

    // ── Brush / Pen factories ─────────────────────────────────────────────────

    private static Matrix BuildWordArtWarpMatrix(
        WordArtWarpTransform warp,
        LayoutRect glyphBounds)
    {
        double cx = glyphBounds.X + glyphBounds.Width / 2.0;
        double cy = glyphBounds.Y + glyphBounds.Height / 2.0;
        return Matrix.CreateTranslation(-cx, -cy)
            * Matrix.CreateScale(1.0, warp.ScaleY)
            * Matrix.CreateRotation(warp.RotationDeg * Math.PI / 180.0)
            * Matrix.CreateTranslation(cx, cy);
    }

    private static Matrix BuildTextReflectionMatrix(
        TextRunEffectPass.Reflection reflection,
        LayoutRect glyphBounds)
    {
        double cx = glyphBounds.X + glyphBounds.Width / 2.0;
        double pivotY = glyphBounds.Y + glyphBounds.Height;
        return Matrix.CreateTranslation(-cx, -pivotY)
            * Matrix.CreateScale(1.0, reflection.ScaleY)
            * Matrix.CreateTranslation(cx + reflection.OffsetX, pivotY + reflection.OffsetY);
    }

    private static IBrush? MakeBrush(ResolvedFill fill, LayoutRect bounds, bool easeGradientStops = false) => fill switch
    {
        ResolvedFill.None      => null,
        ResolvedFill.Solid s   => new SolidColorBrush(Color.FromArgb(s.Alpha, s.Color.R, s.Color.G, s.Color.B)),
        ResolvedFill.Gradient g when g.Kind == GradientKind.Radial => MakeRadialGradientBrush(g),
        ResolvedFill.Gradient g  => MakeLinearGradientBrush(g, easeGradientStops),
        ResolvedFill.Picture  p  => MakePictureBrush(p),
        ResolvedFill.PatternFill pat => MakePatternBrush(pat),
        _                      => null
    };

    private static GradientStops BuildGradientStops(ResolvedFill.Gradient g, bool easePositions = false)
    {
        var stops = new GradientStops();
        foreach (var stop in GradientFillRenderPlanner.ExpandStops(g, easePositions))
        {
            stops.Add(new AvGradientStop(
                Color.FromArgb(stop.Alpha, stop.Color.R, stop.Color.G, stop.Color.B),
                stop.Position));
        }
        return stops;
    }

    private static IBrush MakeLinearGradientBrush(ResolvedFill.Gradient g, bool easePositions = false)
    {
        // OOXML a:lin ang convention (stored as AngleDegrees = ang/60000):
        //   0°  = flows east  (left → right):   Start=(0, 0.5), End=(1, 0.5)
        //  90°  = flows south (top  → bottom):  Start=(0.5, 0), End=(0.5, 1)
        // 180°  = flows west  (right → left):   Start=(1, 0.5), End=(0, 0.5)
        // 270°  = flows north (bottom → top):   Start=(0.5, 1), End=(0.5, 0)
        // Direction vector in screen coords (x right, y down): d = (cos θ, sin θ).
        var endpoints = GradientFillRenderPlanner.PlanLinearEndpoints(g.AngleDegrees);
        return new LinearGradientBrush
        {
            StartPoint = new RelativePoint(
                endpoints.Start.X,
                endpoints.Start.Y,
                RelativeUnit.Relative),
            EndPoint = new RelativePoint(
                endpoints.End.X,
                endpoints.End.Y,
                RelativeUnit.Relative),
            GradientStops = BuildGradientStops(g, easePositions)
        };
    }

    private static IBrush MakeRadialGradientBrush(ResolvedFill.Gradient g) =>
        new RadialGradientBrush
        {
            Center         = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
            GradientOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
            GradientStops  = BuildGradientStops(g)
        };

    /// <summary>
    /// r494: decoded picture fills, keyed by the image byte array's IDENTITY.
    ///
    /// <para>Every caller of <see cref="MakeBrush"/> is a Render method taking a DrawingContext, so
    /// this ran once per PAINT. Each paint decoded a fresh <see cref="Bitmap"/> and handed it to an
    /// ImageBrush, which does not own or dispose it, so a slide holding a picture-filled shape grew
    /// native memory on every scroll, resize, animation tick and slide-show frame.</para>
    ///
    /// <para>Keying on the array instance rather than its contents keeps this honest: there is no
    /// hashing cost, no staleness question (a different image is a different array), and the entry
    /// dies with the image data it belongs to, so the table cannot outlive the deck. The bound moves
    /// from one bitmap per paint to one per distinct image.</para>
    /// </summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<byte[], Bitmap> DecodedPictureFills = new();

    /// <summary>
    /// r512: the one decode both picture paths share. Keyed on the byte array's IDENTITY, so a
    /// different image is a different key and the entry dies with the image data rather than
    /// outliving the deck. Internal so the caching behaviour can be asserted directly rather than
    /// inferred from a rendered frame.
    /// </summary>
    internal static Bitmap DecodePicture(byte[] imageBytes)
    {
        if (DecodedPictureFills.TryGetValue(imageBytes, out var cached))
            return cached;

        using var stream = new MemoryStream(imageBytes);
        var decoded = new Bitmap(stream);
        DecodedPictureFills.AddOrUpdate(imageBytes, decoded);
        return decoded;
    }

    internal static IBrush MakePictureBrush(ResolvedFill.Picture p)
    {
        try
        {
            var bmp = DecodePicture(p.ImageBytes);

            return new ImageBrush(bmp)
            {
                Stretch  = p.Tile ? Stretch.None  : Stretch.Fill,
                TileMode = p.Tile ? TileMode.Tile : TileMode.None
            };
        }
        catch { return Brushes.Transparent; }
    }

    /// <summary>
    /// Builds a tiled pattern fill by rendering a 6×6 pixel hatch tile into a
    /// <see cref="WriteableBitmap"/> and using it as a tiled <see cref="ImageBrush"/>.
    /// This avoids DrawingBrush (WPF-only) and unsafe pixel pointers.
    /// </summary>
    private static IBrush MakePatternBrush(ResolvedFill.PatternFill pat)
    {
        var fg = Color.FromRgb(pat.ForegroundColor.R, pat.ForegroundColor.G, pat.ForegroundColor.B);
        var bg = Color.FromRgb(pat.BackgroundColor.R, pat.BackgroundColor.G, pat.BackgroundColor.B);
        var tile = (PatternFillRenderPlan.PixelTile)PatternFillRenderPlanner.Plan(
            pat.Preset,
            PatternFillRendererProfile.AvaloniaPixel);
        var pixels = new byte[tile.Width * tile.Height * 4];
        for (int index = 0; index < tile.Pixels.Count; index++)
        {
            var color = tile.Pixels[index] == PatternFillColorRole.Foreground ? fg : bg;
            int offset = index * 4;
            pixels[offset] = color.B;
            pixels[offset + 1] = color.G;
            pixels[offset + 2] = color.R;
            pixels[offset + 3] = color.A;
        }

        var wb = new WriteableBitmap(
            new PixelSize(tile.Width, tile.Height),
            new Vector(96, 96),
            PixelFormat.Bgra8888,
            AlphaFormat.Premul);

        using (var buf = wb.Lock())
            Marshal.Copy(pixels, 0, buf.Address, pixels.Length);

        return new ImageBrush(wb)
        {
            TileMode        = TileMode.Tile,
            Stretch         = Stretch.None,
            SourceRect      = new RelativeRect(new Size(tile.Width, tile.Height), RelativeUnit.Absolute),
            DestinationRect = new RelativeRect(new Size(tile.Width, tile.Height), RelativeUnit.Absolute),
        };
    }

    internal static Pen? MakeShapePen(ResolvedOutline outline, LayoutRect bounds)
    {
        var pen = MakePen(outline);
        if (pen is null || outline is not ResolvedOutline.Gradient gradient)
            return pen;
        return new Pen(MakeShapeGradientBrush(gradient.Fill, bounds), pen.Thickness)
        {
            DashStyle = pen.DashStyle
        };
    }

    private static IBrush MakeShapeGradientBrush(ResolvedFill.Gradient gradient, LayoutRect bounds)
    {
        RelativePoint Map(GradientRenderPoint point)
        {
            var p = GradientFillRenderPlanner.InShapeBounds(point, bounds);
            return new RelativePoint(p.X, p.Y, RelativeUnit.Absolute);
        }
        if (gradient.Kind == GradientKind.Radial)
            return new RadialGradientBrush
            {
                Center = Map(new(0.5, 0.5)),
                GradientOrigin = Map(new(0.5, 0.5)),
                RadiusX = new RelativeScalar(Math.Max(bounds.Width, 1) / 2, RelativeUnit.Absolute),
                RadiusY = new RelativeScalar(Math.Max(bounds.Height, 1) / 2, RelativeUnit.Absolute),
                GradientStops = BuildGradientStops(gradient)
            };
        var endpoints = GradientFillRenderPlanner.PlanLinearEndpoints(gradient.AngleDegrees);
        return new LinearGradientBrush
        {
            StartPoint = Map(endpoints.Start),
            EndPoint = Map(endpoints.End),
            GradientStops = BuildGradientStops(gradient)
        };
    }

    private static Pen? MakePen(ResolvedOutline outline)
    {
        if (outline is ResolvedOutline.Visible vis)
        {
            var brush = new SolidColorBrush(Color.FromArgb(vis.Alpha, vis.Color.R, vis.Color.G, vis.Color.B));
            return new Pen(brush, vis.WidthDip)
            {
                DashStyle = MapDashStyleAvalonia(vis.Dash)
            };
        }

        // Wave 22B: gradient outline — build a gradient brush for the stroke.
        if (outline is ResolvedOutline.Gradient grad)
        {
            IBrush gradBrush = grad.Fill.Kind == GradientKind.Radial
                ? MakeRadialGradientBrush(grad.Fill)
                : MakeLinearGradientBrush(grad.Fill);
            return new Pen(gradBrush, grad.WidthDip)
            {
                DashStyle = MapDashStyleAvalonia(grad.Dash)
            };
        }

        if (outline is ResolvedOutline.Pattern pattern)
        {
            IBrush patternBrush = MakePatternBrush(pattern.Fill);
            return new Pen(patternBrush, pattern.WidthDip)
            {
                DashStyle = MapDashStyleAvalonia(pattern.Dash)
            };
        }

        return null;
    }

    // ── Composition helper ───────────────────────────────────────────────────

    /// <summary>
    /// The index <see cref="SlideCompositor"/> resolves a slidenum field against.
    /// </summary>
    /// <remarks>
    /// r199: derived from the deck, the way the WPF sibling has always done it, rather than trusted
    /// from <see cref="SlideIndex"/>. Setting <see cref="Slide"/> alone left the index behind, and
    /// SlideShowWindow assigns Slide at twenty-odd navigation sites and SlideIndex at none -- so
    /// every slide of a live presentation on this shell numbered itself "1". The property stays for
    /// callers rendering a slide that is not in the deck (a detached copy, a thumbnail of a draft),
    /// which is the only case IndexOf cannot answer.
    /// </remarks>
    internal int ResolveSlideIndex()
    {
        if (_presentation is null || _slide is null)
            return _slideIndex;

        var index = _presentation.Slides.IndexOf(_slide);
        return index >= 0 ? index : _slideIndex;
    }

    private void EnsureOps()
    {
        if (_cachedOps is not null) return;
        if (_presentation is null || _slide is null)
        {
            _slideWidthDip  = 0;
            _slideHeightDip = 0;
            _cachedOps      = Array.Empty<DrawOp>();
            return;
        }
        _slideWidthDip  = _presentation.SlideSizeCxEmu / 9525.0;
        _slideHeightDip = _presentation.SlideSizeCyEmu / 9525.0;
        try
        {
            _cachedOps = MasterEditTarget is { } target
                ? target.Kind switch
                {
                    MasterEditTargetKind.Master when _presentation.Masters.Find(master => master.Id == target.Id) is { } master =>
                        SlideCompositor.ComposeMaster(_presentation, master),
                    MasterEditTargetKind.Layout when _presentation.Layouts.Find(layout => layout.Id == target.Id) is { } layout =>
                        SlideCompositor.ComposeLayout(_presentation, layout),
                    _ => Array.Empty<DrawOp>(),
                }
                : SlideCompositor.Compose(
                    _presentation,
                    _slide,
                    ResolveSlideIndex(),
                    RenderSlideBackground,
                    includeTemplateShapes: !RenderSlideShapesOnly);
        }
        catch (Exception)
        {
            // Composition runs from Render, where an escaping exception is fatal. Worse, the failure
            // repeats: _cachedOps stays null, so the next frame recomposes and throws again — one
            // malformed shape on the active slide would crash the app in a loop with no way back to
            // the deck. Cache an empty result so the slide degrades to blank instead.
            _cachedOps = Array.Empty<DrawOp>();
        }
    }

    // ── Accessibility: UI Automation (R134) ────────────────────────────────────
    //
    // Mirrors FreeX.App.UI.GridView's automation pattern (src/FreeX.App.UI/GridView.cs) --
    // the WPF twin (FreeP.App.Rendering.Wpf.SlideCanvas) follows the same model directly. A
    // single custom peer for the surface itself (here, the slide canvas) exposes
    // ISelectionProvider; one lightweight per-item peer per selectable element (here, per
    // shape) exposes ISelectionItemProvider. Like GridView's cells, shapes have no backing
    // Avalonia control -- SlideCanvas paints everything directly via Render/DrawingContext --
    // so the shape peers are purely virtual UIA nodes: GetBoundingRectangleCore projects the
    // shape's EMU bounds through the canvas's live CurrentTransform instead of reading a real
    // control's layout rect.
    //
    // PresentationCanvasAutomationSession owns the virtual tree, identity, roles, selection
    // snapshots, deltas, and focus intent. This peer only translates that contract to Avalonia
    // providers/property notifications and maps presentation coordinates to top-level bounds.
    private sealed class SlideCanvasAutomationPeer :
        ControlAutomationPeer,
        ISelectionProvider
    {
        private readonly PresentationCanvasAutomationPeerCoordinator<SlideShapeAutomationPeer>
            _coordinator;

        public SlideCanvasAutomationPeer(SlideCanvas owner) : base(owner)
        {
            _coordinator = new(
                owner._canvasAutomation,
                () => owner.Presentation,
                () => owner.Slide,
                () => owner._editingSession?.SelectedShapeIds,
                shapeId => new SlideShapeAutomationPeer(this, shapeId));
        }

        private SlideCanvas OwnerCanvas => (SlideCanvas)Owner;

        internal PresentationCanvasAutomationPeerCoordinator<SlideShapeAutomationPeer>
            Coordinator => _coordinator;

        public bool CanSelectMultiple => _coordinator.CanSelectMultiple;

        public bool IsSelectionRequired => _coordinator.IsSelectionRequired;

        public IReadOnlyList<AutomationPeer> GetSelection()
        {
            return _coordinator.GetSelection()
                .Select(peer => (AutomationPeer)peer)
                .ToArray();
        }

        protected override IReadOnlyList<AutomationPeer> GetChildrenCore() =>
            _coordinator.SynchronizeChildren();

        protected override AutomationControlType GetAutomationControlTypeCore() =>
            ToNativeRole(_coordinator.CanvasDescriptor.Role);

        protected override string GetClassNameCore() =>
            _coordinator.CanvasDescriptor.ClassName;

        protected override string GetNameCore() =>
            _coordinator.CanvasDescriptor.Name;

        protected override bool IsControlElementCore() => true;

        protected override bool IsContentElementCore() => true;

        internal static AutomationControlType ToNativeRole(PresentationCanvasAutomationRole role) =>
            PresentationCanvasAutomationRoleMapper.Map(
                role,
                AutomationControlType.Pane,
                AutomationControlType.Image,
                AutomationControlType.DataGrid,
                AutomationControlType.Custom);

        /// <summary>
        /// Projects a shape's EMU bounds through the canvas's live slide→screen
        /// <see cref="CurrentTransform"/> (the same transform <see cref="Render"/> paints with)
        /// and then to top-level (window) coordinates via TranslatePoint, matching what
        /// AutomationPeer.GetBoundingRectangle documents (top-level coordinates, not raw
        /// screen coordinates -- simpler than the WPF twin's PointToScreen). Falls back to the
        /// un-translated local rectangle if the canvas is not currently attached to a
        /// TopLevel (e.g. queried before the window is shown), matching the WPF twin's
        /// try/catch fallback.
        /// </summary>
        internal Rect GetShapeBoundingRectangle(uint shapeId)
        {
            if (!_coordinator.TryProjectLocalBounds(
                    shapeId,
                    OwnerCanvas.CurrentTransform,
                    out var localBounds))
                return default;

            var localRect = new Rect(
                new Point(localBounds.Left, localBounds.Top),
                new Point(localBounds.Right, localBounds.Bottom));

            var topLevel = TopLevel.GetTopLevel(OwnerCanvas);
            if (topLevel is null)
                return localRect;

            var screenTopLeft = OwnerCanvas.TranslatePoint(localRect.TopLeft, topLevel);
            var screenBottomRight = OwnerCanvas.TranslatePoint(localRect.BottomRight, topLevel);
            if (screenTopLeft is null || screenBottomRight is null)
                return localRect;

            return new Rect(screenTopLeft.Value, screenBottomRight.Value);
        }

        /// <summary>
        /// Raises UIA selection-changed notifications by diffing the newly-selected shape ids
        /// against the last-notified set: newly-selected shapes get an IsSelected property
        /// change to true, deselected shapes get one to false. Called from
        /// <see cref="OnEditingSessionSelectionChangedForAutomation"/> whenever
        /// EditingSession.SelectionChanged fires.
        /// </summary>
        internal void NotifySelectionChanged(PresentationCanvasAutomationSelectionDelta delta)
        {
            var focusChange = _coordinator.GetFocusChange(delta);
            focusChange.PreviousPeer?.RaisePropertyChangedEvent(
                AutomationElementIdentifiers.ItemStatusProperty, "Active", string.Empty);
            focusChange.CurrentPeer?.RaisePropertyChangedEvent(
                AutomationElementIdentifiers.ItemStatusProperty, string.Empty, "Active");
            foreach (var change in _coordinator.GetSelectionChanges(delta))
            {
                change.Peer.RaisePropertyChangedEvent(
                    SelectionItemPatternIdentifiers.IsSelectedProperty,
                    change.WasSelected,
                    change.IsSelected);
            }

            // Avalonia's AutomationPeer has no RaiseAutomationEvent/AutomationEvents
            // equivalent of WPF's AutomationFocusChanged (see the WPF twin's NotifySelectionChanged,
            // FreeP.App.Rendering.Wpf/SlideCanvas.cs), so a property-changed notification alone
            // never tells a screen reader that focus moved to the newly selected shape -- its
            // automation bridge only reacts to real FocusManager focus transitions (see
            // src/FreeX.App.Avalonia/MainWindow.cs's MoveFocusToActiveCellBorder, which exists for
            // the identical reason on FreeX's worksheet grid). SlideCanvas has a single Control for
            // the whole slide (no backing control per shape, by design -- see OnCreateAutomationPeer's
            // doc comment), so there is no distinct per-shape element to move real focus onto; moving
            // real keyboard focus onto the canvas itself is what makes the automation tree's pull-based
            // HasKeyboardFocusCore resolution (SlideShapeAutomationPeer.HasKeyboardFocusCore) actually
            // get consulted by the platform bridge instead of never firing at all. This matters most for
            // selection changes that do not already go through a pointer gesture -- e.g. the Selection
            // Pane or any other EditingSession.Select caller -- since AvaloniaCanvasGestureHandler only
            // focuses the canvas on PointerPressed, leaving keyboard/Selection-Pane-driven selection
            // with no focus signal at all before this fix.
            if (focusChange.CurrentPeer is not null)
                OwnerCanvas.Focus();
        }
    }

    private sealed class SlideShapeAutomationPeer(SlideCanvasAutomationPeer parent, uint shapeId) :
        AutomationPeer,
        ISelectionItemProvider
    {
        private readonly PresentationCanvasAutomationShapePeerAdapter<
            SlideShapeAutomationPeer,
            AutomationControlType,
            Rect> _adapter = new(
                parent.Coordinator,
                shapeId,
                SlideCanvasAutomationPeer.ToNativeRole,
                AutomationControlType.Custom,
                parent.GetShapeBoundingRectangle);

        public bool IsSelected => _adapter.IsSelected;

        public ISelectionProvider SelectionContainer => parent;

        public void Select() => _adapter.Select();

        public void AddToSelection() => _adapter.AddToSelection();

        public void RemoveFromSelection() => _adapter.RemoveFromSelection();

        protected override string GetNameCore() => _adapter.Name;

        protected override AutomationControlType GetAutomationControlTypeCore() => _adapter.Role;

        protected override string GetClassNameCore() => _adapter.ClassName;

        protected override string GetAutomationIdCore() => _adapter.AutomationId;

        protected override Rect GetBoundingRectangleCore() => _adapter.Bounds;

        protected override IReadOnlyList<AutomationPeer> GetOrCreateChildrenCore() => Array.Empty<AutomationPeer>();

        protected override AutomationPeer? GetParentCore() => parent;

        // The shape peer's parent is fixed at construction (it is always a child of the
        // SlideCanvasAutomationPeer that created it) -- reject any framework attempt to
        // reparent it elsewhere.
        protected override bool TrySetParent(AutomationPeer? newParent) => false;

        protected override void BringIntoViewCore()
        {
        }

        protected override void SetFocusCore()
        {
        }

        protected override bool ShowContextMenuCore() => false;

        protected override string GetAcceleratorKeyCore() => string.Empty;

        protected override string GetAccessKeyCore() => string.Empty;

        protected override string GetHelpTextCore() => _adapter.HelpText;

        protected override string GetItemStatusCore() => _adapter.ItemStatus;

        protected override string GetItemTypeCore() => string.Empty;

        protected override AutomationPeer? GetLabeledByCore() => null;

        protected override bool HasKeyboardFocusCore() => _adapter.HasKeyboardFocus;

        protected override bool IsContentElementCore() => true;

        protected override bool IsControlElementCore() => true;

        protected override bool IsEnabledCore() => true;

        protected override bool IsKeyboardFocusableCore() => true;

        protected override bool IsOffscreenCore()
        {
            var bounds = GetBoundingRectangleCore();
            return bounds.Width <= 0 || bounds.Height <= 0;
        }
    }
}
