using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using FreeW.Core.Model;

namespace FreeW.Core.IO;

/// <summary>
/// Reads Rich Text Format (<c>.rtf</c>) into a <see cref="TextDocument"/>. Hand-rolled tokenizer over the
/// RTF group (<c>{</c>/<c>}</c>) + control-word grammar with a formatting-state stack that mirrors the
/// nesting: each <c>{</c> pushes a copy of the current run/paragraph state and each <c>}</c> pops it, so
/// formatting scopes exactly as Word's.
///
/// <para>
/// Handles the correctness traps called out in the file-format design doc §5.3:
/// <list type="bullet">
/// <item><c>\'XX</c> hex escapes are decoded against the active code page (<c>\ansicpg</c> / <c>\fcharset</c>).</item>
/// <item><c>\uN</c> Unicode escapes consume the right number of following fallback bytes — the current
/// <c>\ucN</c> skip count — so non-ASCII does not corrupt the following text. <c>N</c> is a SIGNED 16-bit
/// value, so negative params are mapped back to their unsigned code unit.</item>
/// <item>Unknown destination groups (<c>{\*\...}</c>) are skipped wholesale.</item>
/// </list>
/// Maps <c>\b \i \ul \strike \fsN \cfN \fN \super \sub</c> to <see cref="RunFormatting"/>;
/// <c>\par \pard \ql/\qc/\qr/\qj \liN \riN \fiN \sbN \saN</c> to <see cref="Paragraph"/> /
/// <see cref="ParagraphFormatting"/>; and <c>\trowd … \cellxN \cell \row</c> to <see cref="Table"/>.
/// </para>
/// </summary>
public static class RtfReader
{
    static RtfReader()
    {
        // RTF \'XX bytes decode against Windows code pages (\ansicpg/\fcharset); register the provider once
        // so Encoding.GetEncoding(1252)/Shift-JIS/etc. resolve on net10.0 (not in the default provider set).
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public static TextDocument Read(Stream stream)
        => Read(stream, rejectOutOfRangeControlWordParameters: false);

    internal static TextDocument Read(Stream stream, bool rejectOutOfRangeControlWordParameters)
    {
        ArgumentNullException.ThrowIfNull(stream);

        // RTF is a byte stream of 7-bit-friendly ASCII plus raw \'XX bytes; read it as Latin-1 so every byte
        // maps 1:1 to a char and \'XX bytes survive verbatim for later code-page decoding.
        using var reader = new StreamReader(stream, Encoding.Latin1, detectEncodingFromByteOrderMarks: false, bufferSize: 4096, leaveOpen: true);
        var text = reader.ReadToEnd();

        var parser = new Parser(text, rejectOutOfRangeControlWordParameters);
        return parser.Parse();
    }

    [Flags]
    private enum ParagraphBorderTarget { None = 0, Top = 1, Left = 2, Bottom = 4, Right = 8, Between = 16, Bar = 32 }

    private sealed class State
    {
        public RunFormatting Run = RunFormatting.Default;
        public ParagraphFormatting Paragraph = ParagraphFormatting.Default;
        public ParagraphBorderTarget BorderTarget;
        public int Ucskip = 1;
        public Encoding Encoding;
        public bool InTable;
        // True while inside an unknown/ignored destination group whose text must be discarded.
        public bool Ignore;
        // Pending \ls / \ilvl seen in the current paragraph scope (applied at \par / paragraph flush).
        // -1 = not set.
        public int PendingListId = -1;
        public int PendingListLevel = 0;

        public State(Encoding encoding) => Encoding = encoding;

        public State Clone() => new(Encoding)
        {
            Run = Run,
            Paragraph = Paragraph,
            BorderTarget = BorderTarget,
            Ucskip = Ucskip,
            InTable = InTable,
            Ignore = Ignore,
            PendingListId = PendingListId,
            PendingListLevel = PendingListLevel,
        };
    }

    private sealed class Parser
    {
        private readonly string _rtf;
        private readonly bool _rejectOutOfRangeControlWordParameters;
        private int _pos;

        private readonly TextDocument _document = new();
        private readonly Stack<State> _stack = new();
        private State _state;

        // Pending byte buffer for \'XX sequences, flushed (decoded against the active code page) before the
        // next non-hex token so multi-byte (e.g. Shift-JIS) sequences decode together.
        private readonly List<byte> _pendingBytes = new();

        /// <summary>
        /// Reads a signed control-word numeric parameter without overflowing.
        /// <para>
        /// The digit run comes straight from the RTF source — a pasted clipboard payload or an
        /// opened file — and nothing bounds its length, so <c>int.Parse</c> raised OverflowException
        /// on a control word like <c>\f99999999999</c>. That escaped the paste path entirely: its
        /// guard catches InvalidDataException and ArgumentException, and OverflowException derives
        /// from ArithmeticException, so pasting such text crashed the app. File reads retain the tolerant
        /// clamping behavior, while strict boundaries such as clipboard paste reject malformed parameters.
        /// </para>
        /// </summary>
        private int? ResolveParameter(RtfControlWord token)
        {
            if (token.ParameterOutOfRange && _rejectOutOfRangeControlWordParameters)
                throw new InvalidDataException("RTF control-word parameter is outside the supported 32-bit range.");

            return token.Parameter;
        }

        public Parser(string rtf, bool rejectOutOfRangeControlWordParameters)
        {
            _rtf = rtf;
            _rejectOutOfRangeControlWordParameters = rejectOutOfRangeControlWordParameters;
            _state = new State(Encoding.GetEncoding(1252));
            _document.Blocks.Clear();
        }

        // Accumulated content for the current paragraph being built.
        private readonly List<Run> _currentRuns = new();
        private readonly StringBuilder _currentText = new();

        // Table building state.
        private Table? _currentTable;
        private TableRow? _currentRow;
        private TableCell? _currentCell;
        private readonly List<Paragraph> _cellParagraphs = new();
        // Cumulative \cellxN boundary positions (twips) for the current row definition, cleared on \trowd.
        private readonly List<int> _cellxBoundaries = new();

        // Nested-table building state: while parsing a {\nestedtbl ...} group (see BeginNestedTable), the
        // fields above are repurposed to build the NESTED table instead of the outer one. Each frame saves
        // exactly the state needed to resume the containing (outer) table/paragraph build once the group's
        // matching '}' is reached.
        private sealed class NestedFrame
        {
            public required int GroupDepth;
            public required Table? OuterTable;
            public required TableRow? OuterRow;
            public required TableCell? OuterCell;
            public required List<Paragraph> OuterCellParagraphs;
            public required List<int> OuterCellxBoundaries;
            public required List<Run> OuterRuns;
            public required string OuterText;
        }
        private readonly Stack<NestedFrame> _nestedFrames = new();

        // Header tables resolved while parsing: \colortbl entries (the leading bare ';' defines index 0 =
        // auto/null) and \fonttbl names keyed by \fN id.
        private readonly List<string?> _colorTable = new();
        private readonly Dictionary<int, string> _fontTable = new();
        // \listtable: maps \listid → ListKind, populated by ParseListTable.
        private readonly Dictionary<int, ListKind> _listTable = new();
        // meta F3 (round 162): maps \listid → the first level's \levelnfc, translated to ListNumberFormat,
        // for a ListKind.Number list -- so a foreign lower-roman/letter numbered list keeps its counter
        // format instead of being silently normalized to FreeW's decimal default. (A ListKind.Bullet list's
        // actual glyph is NOT captured here: RTF encodes it via \leveltext as a length-prefixed, often
        // Symbol/Wingdings-font-encoded byte string, and decoding that correctly needs a font-cmap mapping
        // this reader has no infrastructure for -- capturing it naively would risk displaying the wrong
        // glyph, which is worse than the existing default.)
        private readonly Dictionary<int, ListNumberFormat> _listNumberFormatTable = new();

        public TextDocument Parse()
        {
            while (_pos < _rtf.Length)
            {
                var c = _rtf[_pos];
                switch (c)
                {
                    case '{':
                        // Close the current run before entering a new formatting scope so text already
                        // accumulated keeps the OUTER formatting.
                        FlushRun();
                        _pos++;
                        _stack.Push(_state);
                        _state = _state.Clone();
                        break;
                    case '}':
                        // Close the current run before leaving this scope so text accumulated inside the group
                        // keeps the INNER formatting, then restore the outer state.
                        FlushRun();
                        _pos++;
                        if (_stack.Count > 0)
                            _state = _stack.Pop();
                        // If this brace closes a {\nestedtbl ...} group (RtfWriter's marker for "the table
                        // just parsed belongs inside the cell being built"), finish that nested table and pop
                        // back to the containing cell's own table-building state. GroupDepth was recorded as
                        // _stack.Count right after the opening '{' was pushed, so the matching close is the
                        // first point _stack.Count returns to GroupDepth-1 -- correct at any nesting depth
                        // because RTF groups are always well-balanced.
                        if (_nestedFrames.Count > 0 && _stack.Count == _nestedFrames.Peek().GroupDepth - 1)
                            EndNestedTableGroup();
                        break;
                    case '\\':
                        ParseControl();
                        break;
                    case '\r':
                    case '\n':
                        _pos++; // raw line breaks in the RTF are not content
                        break;
                    default:
                        FlushPendingBytes();
                        AppendChar(c);
                        _pos++;
                        break;
                }
            }

            // Emit any trailing paragraph that had content but no final \par.
            FlushPendingBytes();
            FinishTableIfOpen();
            if (_currentRuns.Count > 0 || _currentText.Length > 0)
                EndParagraph(emitEmpty: false);

            if (_document.Blocks.Count == 0)
                _document.Blocks.Add(new Paragraph());

            return _document;
        }

        // ---- control words ------------------------------------------------------------------------------

        private void ParseControl()
        {
            _pos++; // consume backslash
            if (_pos >= _rtf.Length)
                return;

            var c = _rtf[_pos];

            // Control symbol (a single non-ASCII-letter char), e.g. \\, \{, \}, \*, \'XX, \~, \-, \_.
            if (!RtfControlTokenizer.TryReadControlWord(_rtf.AsSpan(), _pos, out var token))
            {
                _pos++;
                switch (c)
                {
                    case '\\': FlushPendingBytes(); AppendChar('\\'); break;
                    case '{': FlushPendingBytes(); AppendChar('{'); break;
                    case '}': FlushPendingBytes(); AppendChar('}'); break;
                    case '\'': ParseHexByte(); break;
                    case '~': FlushPendingBytes(); AppendChar(' '); break; // non-breaking space
                    case '-': break; // optional hyphen — no visible glyph
                    case '_': FlushPendingBytes(); AppendChar('‑'); break; // non-breaking hyphen
                    case '*': MarkIgnorableDestination(); break;
                    case '\r':
                    case '\n': FlushPendingBytes(); ParPlain(); break; // \<CR>/\<LF> == \par
                    default: break; // unknown control symbol — ignore
                }
                return;
            }

            // Control word: letters then an optional (signed) numeric parameter, then an optional single space.
            // Strict callers reject out-of-range parameters; tolerant file reads clamp them.
            var word = _rtf.Substring(token.NameStart, token.NameLength);
            var param = ResolveParameter(token);
            _pos = token.End;

            // \uN is handled specially because its fallback bytes must be skipped.
            if (word == "u")
            {
                HandleUnicode(param ?? 0);
                return;
            }

            FlushPendingBytes();
            HandleControlWord(word, param);
        }

        private void MarkIgnorableDestination()
        {
            // \* introduces an ignorable destination: skip the whole enclosing group's content. We are still
            // inside that group (the '{' was already pushed), so mark this scope to discard text. The next
            // control word is the destination name; we simply ignore all content until the matching '}'.
            _state.Ignore = true;
            SkipToGroupEnd();
        }

        private void SkipToGroupEnd()
        {
            // Consume balanced groups until the '}' that closes the current ignorable destination. The opening
            // '{' has already been consumed and its state pushed; on encountering that '}' we pop normally.
            var depth = 1;
            while (_pos < _rtf.Length && depth > 0)
            {
                var c = _rtf[_pos];
                if (c == '\\')
                {
                    // Skip an escaped delimiter so \{ / \} inside the destination do not change depth.
                    _pos += 2;
                    continue;
                }
                if (c == '{')
                    depth++;
                else if (c == '}')
                {
                    depth--;
                    if (depth == 0)
                    {
                        // Pop the state for the destination group's opening '{'.
                        if (_stack.Count > 0)
                            _state = _stack.Pop();
                        _pos++;
                        return;
                    }
                }
                _pos++;
            }
        }

        private void HandleControlWord(string word, int? param)
        {
            if (_state.Ignore)
                return;
            if (HandleParagraphDecoration(word, param))
                return;

            switch (word)
            {
                // ---- header tables we parse (so \fN / \cfN resolve to fonts / colours) ----
                case "fonttbl":
                    ParseFontTable();
                    break;
                case "colortbl":
                    ParseColorTable();
                    break;

                // ---- run font / colour references ----
                case "f":
                    if (param is { } fid && _fontTable.TryGetValue(fid, out var fname))
                        _state.Run = ApplyFlushedFont(fname);
                    break;
                case "cf":
                    if (param is { } cid && cid > 0 && cid < _colorTable.Count && _colorTable[cid] is { } chex)
                        _state.Run = ApplyFlushedColor(chex);
                    else if (param == 0)
                        _state.Run = ApplyFlushedColor(null);
                    break;

                // ---- list table (CC1) ----
                case "listtable":
                    ParseListTable();
                    break;
                // \listoverridetable and other list-related destinations we don't need to parse are skipped.
                case "listoverridetable":
                    _state.Ignore = true;
                    SkipToGroupEnd();
                    break;

                // ---- destinations we deliberately skip whole (header tables, info, etc.) ----
                case "stylesheet":
                case "info":
                case "pict":
                case "object":
                case "header":
                case "footer":
                case "footnote":
                    _state.Ignore = true;
                    SkipToGroupEnd();
                    break;

                // ---- document code page ----
                case "ansicpg":
                    if (param is { } cp)
                        _state.Encoding = SafeEncoding(cp);
                    break;
                case "uc":
                    if (param is { } skip && skip >= 0)
                        _state.Ucskip = skip;
                    break;

                // ---- run formatting ----
                // Each toggle closes the run accumulated so far (it had the OLD formatting) before changing
                // state, so `\b bold\b0 plain` within one group splits into two correctly-formatted runs.
                case "b": FlushRun(); _state.Run = _state.Run with { Bold = param != 0 }; break;
                case "i": FlushRun(); _state.Run = _state.Run with { Italic = param != 0 }; break;
                case "ul": FlushRun(); _state.Run = _state.Run with { Underline = param != 0 }; break;
                case "ulnone": FlushRun(); _state.Run = _state.Run with { Underline = false }; break;
                case "strike": FlushRun(); _state.Run = _state.Run with { Strikethrough = param != 0 }; break;
                case "fs": FlushRun(); if (param is { } half) _state.Run = _state.Run with { FontSizePt = half / 2.0 }; break;
                case "super": FlushRun(); _state.Run = _state.Run with { VerticalAlign = VerticalAlign.Superscript }; break;
                case "sub": FlushRun(); _state.Run = _state.Run with { VerticalAlign = VerticalAlign.Subscript }; break;
                case "nosupersub": FlushRun(); _state.Run = _state.Run with { VerticalAlign = VerticalAlign.Baseline }; break;
                case "plain": FlushRun(); _state.Run = RunFormatting.Default; break;
                // CC2: highlight / caps / rtl run properties.
                case "highlight":
                    FlushRun();
                    if (param is { } hlIdx && hlIdx > 0 && hlIdx < _colorTable.Count && _colorTable[hlIdx] is { } hlHex)
                        _state.Run = _state.Run with { HighlightColorHex = hlHex };
                    else if (param == 0)
                        _state.Run = _state.Run with { HighlightColorHex = null };
                    break;
                case "caps":
                    FlushRun();
                    _state.Run = _state.Run with { AllCaps = param != 0 };
                    break;
                case "scaps":
                    FlushRun();
                    _state.Run = _state.Run with { SmallCaps = param != 0 };
                    break;
                case "rtlch":
                    FlushRun();
                    _state.Run = _state.Run with { Rtl = true, ExplicitlyOff = _state.Run.ExplicitlyOff & ~RunToggleOverrides.Rtl };
                    break;
                case "ltrch":
                    FlushRun();
                    _state.Run = _state.Run with { Rtl = false, ExplicitlyOff = _state.Run.ExplicitlyOff | RunToggleOverrides.Rtl };
                    break;

                // ---- paragraph formatting ----
                case "pard":
                    _state.Paragraph = ParagraphFormatting.Default;
                    _state.BorderTarget = ParagraphBorderTarget.None;
                    // \pard also resets pending list state for this paragraph scope.
                    _state.PendingListId = -1;
                    _state.PendingListLevel = 0;
                    break;
                case "pagebb": _state.Paragraph = _state.Paragraph with { PageBreakBefore = param != 0, PageBreakBeforeIsSet = true }; break;
                case "keepn": _state.Paragraph = _state.Paragraph with { KeepWithNext = param != 0, KeepWithNextIsSet = true }; break;
                case "keep": _state.Paragraph = _state.Paragraph with { KeepLinesTogether = param != 0, KeepLinesTogetherIsSet = true }; break;
                case "ql": _state.Paragraph = _state.Paragraph with { Alignment = TextAlignment.Left }; break;
                case "qc": _state.Paragraph = _state.Paragraph with { Alignment = TextAlignment.Center }; break;
                case "qr": _state.Paragraph = _state.Paragraph with { Alignment = TextAlignment.Right }; break;
                case "qj": _state.Paragraph = _state.Paragraph with { Alignment = TextAlignment.Justify }; break;
                case "li": _state.Paragraph = _state.Paragraph with { IndentLeftPt = TwipsToPt(param ?? 0) }; break;
                case "ri": _state.Paragraph = _state.Paragraph with { IndentRightPt = TwipsToPt(param ?? 0) }; break;
                case "fi": _state.Paragraph = _state.Paragraph with { FirstLineIndentPt = TwipsToPt(param ?? 0) }; break;
                case "sb": _state.Paragraph = _state.Paragraph with { SpaceBeforePt = TwipsToPt(param ?? 0) }; break;
                case "sa": _state.Paragraph = _state.Paragraph with { SpaceAfterPt = TwipsToPt(param ?? 0) }; break;
                // CC1: list identity control words.
                case "ls":
                    // \lsN sets the list-stream reference for the current paragraph. The ListKind is
                    // resolved from _listTable when the paragraph is flushed.
                    if (param is { } lsId)
                        _state.PendingListId = lsId;
                    break;
                case "ilvl":
                    if (param is { } ilvl)
                        _state.PendingListLevel = ilvl;
                    break;

                // ---- binary data ----
                // \binN is followed by exactly N raw binary bytes that must be skipped wholesale;
                // they are not RTF text and must not be parsed as characters or control words.
                case "bin":
                    if (param is { } binCount && binCount > 0)
                        _pos = (int)Math.Min((long)_pos + binCount, _rtf.Length);
                    break;

                // ---- section columns (round 167, F2) ----
                // \colsN / \colsxN are section-level (not run/paragraph-scoped) control words RtfWriter
                // emits once, document-level, for the single implicit section this reader/writer pair
                // models. Restoring PageSettings.ColumnCount here is what makes a \column break run (below)
                // land in a multi-column section again instead of silently falling back to a page break.
                case "cols":
                    if (param is { } colCount && colCount > 0)
                        _document.Page.ColumnCount = colCount;
                    break;
                case "colsx":
                    if (param is { } colsxTwips)
                        _document.Page.ColumnSpacingPt = TwipsToPt(colsxTwips);
                    break;

                // ---- breaks / structure ----
                case "par": ParPlain(); break;
                case "line": AppendChar('\n'); break;
                case "tab": AppendChar('\t'); break;
                case "page": _currentRuns.Add(Run.PageBreak()); break;
                case "column": _currentRuns.Add(Run.ColumnBreak()); break;

                // ---- tables ----
                case "intbl": _state.InTable = true; break;
                case "trowd": BeginRow(); break;
                case "cellx":
                    // Record the cumulative right-edge boundary of the next cell in twips.
                    if (param is { } cellxTwips)
                        _cellxBoundaries.Add(cellxTwips);
                    break;
                case "cell": EndCell(); break;
                case "row": EndRow(); break;
                case "nestcell": EndCell(); break;
                case "nestrow": EndRow(); break;
                // \nestedtbl marks the start of a table nested inside the cell currently being built (see
                // RtfWriter.WriteCellContent). It is always the first control word inside a dedicated
                // {\nestedtbl ...} group; the matching '}' is handled in Parse()'s '}' case above.
                case "nestedtbl": BeginNestedTable(); break;

                default:
                    // Unknown control word — ignored. (Destinations are handled above / via \*.)
                    break;
            }
        }

        private bool HandleParagraphDecoration(string word, int? parameter)
        {
            if (RtfParagraphShading.TryGetHatchToken(word, out var hatch))
            {
                var shading = _state.Paragraph.Shading ?? new ParagraphShading();
                _state.Paragraph = _state.Paragraph with { Shading = shading with { PatternToken = hatch } };
                return true;
            }
            switch (word)
            {
                case "brdrt": _state.BorderTarget = ParagraphBorderTarget.Top; return true;
                case "brdrl": _state.BorderTarget = ParagraphBorderTarget.Left; return true;
                case "brdrb": _state.BorderTarget = ParagraphBorderTarget.Bottom; return true;
                case "brdrr": _state.BorderTarget = ParagraphBorderTarget.Right; return true;
                case "brdrbtw": _state.BorderTarget = ParagraphBorderTarget.Between; return true;
                case "brdrbar": _state.BorderTarget = ParagraphBorderTarget.Bar; return true;
                case "box":
                    _state.BorderTarget = ParagraphBorderTarget.Top | ParagraphBorderTarget.Left
                        | ParagraphBorderTarget.Bottom | ParagraphBorderTarget.Right;
                    return true;
                case "chbrdr": // character borders are not paragraph-border declarations
                case "clbrdrt": case "clbrdrl": case "clbrdrb": case "clbrdrr":
                case "trbrdrt": case "trbrdrl": case "trbrdrb": case "trbrdrr": case "trbrdrh": case "trbrdrv":
                    _state.BorderTarget = ParagraphBorderTarget.None; return true;
                case "brdrnone": UpdateBorder(edge => edge with { StyleToken = "none" }); return true;
                case "brdrs": UpdateBorder(edge => edge with { StyleToken = "single" }); return true;
                case "brdrdb": UpdateBorder(edge => edge with { StyleToken = "double" }); return true;
                case "brdrdot": UpdateBorder(edge => edge with { StyleToken = "dotted" }); return true;
                case "brdrdash": UpdateBorder(edge => edge with { StyleToken = "dashed" }); return true;
                case "brdrth": UpdateBorder(edge => edge with { StyleToken = "thick" }); return true;
                case "brdrwavy": UpdateBorder(edge => edge with { StyleToken = "wave" }); return true;
                case "brdrw":
                    if (parameter is >= 0) UpdateBorder(edge => edge with { WidthPt = TwipsToPt(parameter.Value) });
                    return true;
                case "brsp":
                    if (parameter is >= 0) UpdateBorder(edge => edge with { SpacePt = TwipsToPt(parameter.Value) });
                    return true;
                case "brdrcf":
                    if (parameter is >= 0) UpdateBorder(edge => edge with { Color = DecorationColor(parameter.Value) });
                    return true;
                case "shading":
                    if (parameter is { } amount && RtfParagraphShading.TryGetToken(amount, out var pattern))
                    {
                        var shading = _state.Paragraph.Shading ?? new ParagraphShading();
                        _state.Paragraph = _state.Paragraph with { Shading = shading with { PatternToken = pattern } };
                    }
                    return true;
                case "cfpat":
                case "cbpat":
                    if (parameter is >= 0)
                    {
                        var shading = _state.Paragraph.Shading ?? new ParagraphShading();
                        var color = DecorationColor(parameter.Value);
                        _state.Paragraph = _state.Paragraph with
                        { Shading = word == "cfpat" ? shading with { Foreground = color } : shading with { Background = color } };
                    }
                    return true;
                default: return false;
            }
        }

        private WordParagraphColor? DecorationColor(int index) => index == 0 ? WordParagraphColor.Literal("auto")
            : index < _colorTable.Count && _colorTable[index] is { } hex ? WordParagraphColor.Literal(hex) : null;

        private void UpdateBorder(Func<ParagraphBorderStroke, ParagraphBorderStroke> update)
        {
            if (_state.BorderTarget == ParagraphBorderTarget.None) return;
            var old = _state.Paragraph.BorderDefinition?.Edges ?? new ParagraphBorderEdges();
            ParagraphBorderStroke? Edge(ParagraphBorderStroke? edge, ParagraphBorderTarget target) =>
                (_state.BorderTarget & target) != 0 ? update(edge ?? new ParagraphBorderStroke()) : edge;
            _state.Paragraph = _state.Paragraph with
            {
                BorderDefinition = ParagraphBorder.FromNative(new(
                    Edge(old.Top, ParagraphBorderTarget.Top), Edge(old.Left, ParagraphBorderTarget.Left),
                    Edge(old.Bottom, ParagraphBorderTarget.Bottom), Edge(old.Right, ParagraphBorderTarget.Right),
                    Edge(old.Between, ParagraphBorderTarget.Between), Edge(old.Bar, ParagraphBorderTarget.Bar))),
            };
        }

        // ---- header tables ------------------------------------------------------------------------------

        /// <summary>
        /// Closes a run for a font/colour change, applying the font family. Returns the new run formatting.
        /// </summary>
        private RunFormatting ApplyFlushedFont(string family)
        {
            FlushRun();
            return _state.Run with { FontFamily = family };
        }

        private RunFormatting ApplyFlushedColor(string? hex)
        {
            FlushRun();
            return _state.Run with { ColorHex = hex };
        }

        /// <summary>
        /// Parses a <c>{\fonttbl …}</c> group into <see cref="_fontTable"/>. The opening <c>{</c> and the
        /// <c>\fonttbl</c> control word have already been consumed; this reads each <c>{\fN … FontName;}</c>
        /// sub-group and consumes the table group's closing <c>}</c> (popping the pushed state).
        /// </summary>
        private void ParseFontTable()
        {
            var depth = 1; // we are inside the \fonttbl group
            var currentId = -1;
            var name = new StringBuilder();
            while (_pos < _rtf.Length && depth > 0)
            {
                var c = _rtf[_pos];
                if (c == '\\')
                {
                    _pos++;
                    if (RtfControlTokenizer.TryReadControlWord(_rtf.AsSpan(), _pos, out var fontToken)
                        && fontToken.NameLength == 1 && _rtf[fontToken.NameStart] == 'f'
                        && fontToken.Parameter is >= 0)
                    {
                        // \fN starts a font entry.
                        currentId = ResolveParameter(fontToken)!.Value;
                        _pos = fontToken.End;
                    }
                    else if (_pos < _rtf.Length && _rtf[_pos] == '\'')
                    {
                        // \'XX hex escape inside a font name — decode the byte against the active code page
                        // and append the resulting character(s) to the name, instead of discarding it.
                        // This preserves high-bit characters (e.g. CJK/Windows-1252) in font names.
                        _pos++; // consume "'"
                        if (_pos + 1 < _rtf.Length)
                        {
                            var decoded = RtfControlTokenizer.TryReadHexEscape(_rtf.AsSpan(), _pos, out var b, out var hexEnd);
                            _pos = hexEnd;
                            if (decoded && currentId >= 0)
                            {
                                name.Append(_state.Encoding.GetString(new[] { b }));
                            }
                        }
                    }
                    else
                    {
                        // Skip any other control word/symbol (e.g. \fnil, \fcharsetN, \froman).
                        SkipControlInTable();
                    }
                }
                else if (c == '{')
                {
                    depth++;
                    currentId = -1;
                    name.Clear();
                    _pos++;
                }
                else if (c == '}')
                {
                    depth--;
                    if (currentId >= 0 && name.Length > 0)
                        _fontTable[currentId] = name.ToString().Trim();
                    currentId = -1;
                    name.Clear();
                    _pos++;
                }
                else if (c == ';')
                {
                    if (currentId >= 0 && name.Length > 0)
                        _fontTable[currentId] = name.ToString().Trim();
                    currentId = -1;
                    name.Clear();
                    _pos++;
                }
                else
                {
                    if (currentId >= 0)
                        name.Append(c);
                    _pos++;
                }
            }
            PopAfterTableGroup();
        }

        /// <summary>
        /// Parses a <c>{\colortbl;…}</c> group into <see cref="_colorTable"/>. Index 0 is the implicit auto
        /// colour (a leading bare <c>;</c>). Each subsequent <c>;</c>-terminated entry is built from the
        /// <c>\redN\greenN\blueN</c> triplet seen since the previous <c>;</c>. Consumes the closing <c>}</c>.
        /// </summary>
        private void ParseColorTable()
        {
            int r = 0, g = 0, b = 0;
            var hasComponent = false;
            var depth = 1;
            while (_pos < _rtf.Length && depth > 0)
            {
                var c = _rtf[_pos];
                if (c == '\\')
                {
                    _pos++;
                    var word = string.Empty;
                    var val = 0;
                    if (RtfControlTokenizer.TryReadControlWord(_rtf.AsSpan(), _pos, out var colorToken))
                    {
                        word = _rtf.Substring(colorToken.NameStart, colorToken.NameLength);
                        val = Math.Clamp(ResolveParameter(colorToken) ?? 0, 0, 255);
                        _pos = colorToken.End;
                    }
                    switch (word)
                    {
                        case "red": r = val; hasComponent = true; break;
                        case "green": g = val; hasComponent = true; break;
                        case "blue": b = val; hasComponent = true; break;
                    }
                }
                else if (c == ';')
                {
                    if (hasComponent)
                        _colorTable.Add($"#{r:X2}{g:X2}{b:X2}");
                    else
                        _colorTable.Add(null); // a bare ; is the auto colour / empty entry
                    r = g = b = 0;
                    hasComponent = false;
                    _pos++;
                }
                else if (c == '}')
                {
                    depth--;
                    _pos++;
                }
                else if (c == '{')
                {
                    depth++;
                    _pos++;
                }
                else
                {
                    _pos++;
                }
            }
            PopAfterTableGroup();
        }

        /// <summary>
        /// Parses a <c>{\listtable …}</c> group into <see cref="_listTable"/>. For each <c>\list</c>
        /// sub-group we record: <c>\listid</c> and the number format of the first level (<c>\levelnfc</c>)
        /// to classify as Bullet (nfc 23 = bullet) vs Number/MultiLevel.  Multi-level detection is done
        /// heuristically: if the first level's text has <c>%1.%2</c>-style references to multiple levels we
        /// call it MultiLevel; otherwise it's Number.  Consumes the closing <c>}</c>.
        /// </summary>
        private void ParseListTable()
        {
            // The opening '{' for \listtable has already been pushed. We iterate balanced sub-groups.
            var depth = 1;
            var currentListId = -1;
            var firstLevelNfc = -1;   // \levelnfc of the first \listlevel
            var inListLevel = false;   // true while inside a {\listlevel …} sub-group
            var firstLevelSeen = false;
            var levelDepth = 0;

            while (_pos < _rtf.Length && depth > 0)
            {
                var c = _rtf[_pos];
                if (c == '{')
                {
                    depth++;
                    if (inListLevel)
                        levelDepth++;
                    _pos++;
                }
                else if (c == '}')
                {
                    depth--;
                    if (depth == 0)
                    {
                        // Closing brace of the \listtable group itself — commit the last list and exit.
                        if (currentListId >= 0 && firstLevelNfc >= 0)
                            CommitListEntry(currentListId, firstLevelNfc);
                        if (_stack.Count > 0)
                            _state = _stack.Pop();
                        _pos++;
                        return;
                    }
                    if (inListLevel && levelDepth > 0)
                    {
                        levelDepth--;
                    }
                    else if (inListLevel && levelDepth == 0)
                    {
                        // Closing the {\listlevel} itself — stop tracking level content.
                        inListLevel = false;
                    }
                    else
                    {
                        // Closing a {\list} sub-group — commit and reset.
                        if (currentListId >= 0 && firstLevelNfc >= 0)
                            CommitListEntry(currentListId, firstLevelNfc);
                        currentListId = -1;
                        firstLevelNfc = -1;
                        firstLevelSeen = false;
                    }
                    _pos++;
                }
                else if (c == '\\')
                {
                    _pos++; // consume backslash
                    var word = string.Empty;
                    int val = 0;
                    var hasVal = false;
                    if (RtfControlTokenizer.TryReadControlWord(_rtf.AsSpan(), _pos, out var listToken))
                    {
                        word = _rtf.Substring(listToken.NameStart, listToken.NameLength);
                        var listParam = ResolveParameter(listToken);
                        hasVal = listParam.HasValue;
                        val = listParam ?? 0;
                        _pos = listToken.End;
                    }

                    switch (word)
                    {
                        case "list":
                            // Start of a {\list …} sub-group.
                            currentListId = -1;
                            firstLevelNfc = -1;
                            firstLevelSeen = false;
                            inListLevel = false;
                            levelDepth = 0;
                            break;
                        case "listid":
                            if (hasVal) currentListId = val;
                            break;
                        case "listlevel":
                            // Beginning of {\listlevel …}: track if it's the first level.
                            if (!firstLevelSeen)
                            {
                                inListLevel = true;
                                levelDepth = 0;
                            }
                            break;
                        case "levelnfc":
                        case "levelnfcn":
                            // Only record for the FIRST level (inListLevel true, level not yet recorded).
                            if (inListLevel && !firstLevelSeen && hasVal)
                            {
                                firstLevelNfc = val;
                                firstLevelSeen = true;
                            }
                            break;
                        // All other \control words inside the list table are irrelevant — skip.
                    }
                }
                else
                {
                    _pos++;
                }
            }
        }

        /// <summary>
        /// Resolves a <see cref="ListKind"/> from the list ID and the first-level number format.
        /// The writer uses fixed IDs (1=Bullet, 2=Number, 3=MultiLevel) so we can detect MultiLevel
        /// precisely for our own round-trip. For third-party RTFs where the ID is arbitrary, non-bullet
        /// decimal lists fall back to Number.
        /// </summary>
        private static ListKind ResolveListKind(int listId, int nfc)
        {
            if (nfc == 23)
                return ListKind.Bullet;
            // Our own writer assigns listId=3 to MultiLevel (decimal with per-level dotted text).
            if (listId == RtfWriter.ListIdMultiLevel)
                return ListKind.MultiLevel;
            return ListKind.Number;
        }

        /// <summary>Commits one <c>{\list …}</c> sub-group's resolved kind (and, for a Number list, its
        /// counter format) into <see cref="_listTable"/>/<see cref="_listNumberFormatTable"/>.</summary>
        private void CommitListEntry(int listId, int firstLevelNfc)
        {
            var kind = ResolveListKind(listId, firstLevelNfc);
            _listTable[listId] = kind;
            if (kind == ListKind.Number)
                _listNumberFormatTable[listId] = MapRtfLevelNfc(firstLevelNfc);
        }

        /// <summary>
        /// Maps a <c>\levelnfc</c> value to <see cref="ListNumberFormat"/> (standard RTF numbering-format
        /// codes: 0=Arabic/decimal, 1=upper-case Roman, 2=lower-case Roman, 3=upper-case letter, 4=lower-case
        /// letter; 23=bullet is handled separately by <see cref="ResolveListKind"/>). Anything else falls
        /// back to Decimal.
        /// </summary>
        private static ListNumberFormat MapRtfLevelNfc(int nfc) => nfc switch
        {
            1 => ListNumberFormat.UpperRoman,
            2 => ListNumberFormat.LowerRoman,
            3 => ListNumberFormat.UpperLetter,
            4 => ListNumberFormat.LowerLetter,
            _ => ListNumberFormat.Decimal,
        };

        private void SkipControlInTable()
        {
            // Consume control-word letters + optional numeric param + optional trailing space.
            if (RtfControlTokenizer.TryReadControlWord(_rtf.AsSpan(), _pos, out var token))
            {
                _ = ResolveParameter(token);
                _pos = token.End;
            }
        }

        private void PopAfterTableGroup()
        {
            // The closing '}' of the table group was consumed above; restore the state pushed by its '{'.
            if (_stack.Count > 0)
                _state = _stack.Pop();
        }

        // ---- \uN and \'XX -------------------------------------------------------------------------------

        private void HandleUnicode(int param)
        {
            FlushPendingBytes();

            // \uN takes a signed 16-bit value; negative means the code unit > 32767.
            if (!_state.Ignore)
                AppendChar(RtfControlTokenizer.ToUtf16CodeUnit(param));

            // Skip the configured number of fallback bytes/chars that follow the \uN escape. Each escaped
            // sequence (\'XX, \\, etc.) and each control word counts as ONE skipped unit, as does each literal
            // char — getting this count right is what keeps non-ASCII from corrupting following text.
            var toSkip = _state.Ucskip;
            // The shared tokenizer lexes one fallback unit (\'XX, control symbol, whole control word or one char).
            while (toSkip > 0 && _pos < _rtf.Length)
            {
                var next = RtfControlTokenizer.SkipFallbackUnit(_rtf.AsSpan(), _pos);
                if (next == _pos)
                    break; // group boundaries are never fallback bytes
                _pos = next;
                toSkip--;
            }
        }

        private void ParseHexByte()
        {
            if (_pos + 1 >= _rtf.Length)
                return;
            if (RtfControlTokenizer.TryReadHexEscape(_rtf.AsSpan(), _pos, out var b, out var end))
                _pendingBytes.Add(b);
            _pos = end;
        }

        /// <summary>Decodes accumulated <c>\'XX</c> bytes against the active code page and appends the text.</summary>
        private void FlushPendingBytes()
        {
            if (_pendingBytes.Count == 0)
                return;
            var decoded = _state.Encoding.GetString(_pendingBytes.ToArray());
            _pendingBytes.Clear();
            if (!_state.Ignore)
                _currentText.Append(decoded);
        }

        // ---- content accumulation -----------------------------------------------------------------------

        private void AppendChar(char c)
        {
            if (_state.Ignore)
                return;
            _currentText.Append(c);
        }

        /// <summary>
        /// Closes the current text span into a <see cref="Run"/> carrying the active run formatting, if any
        /// text has accumulated. Called before the run formatting changes or the paragraph ends.
        /// </summary>
        private void FlushRun()
        {
            FlushPendingBytes();
            if (_currentText.Length == 0)
                return;
            _currentRuns.Add(new Run(_currentText.ToString(), _state.Run));
            _currentText.Clear();
        }

        // ---- paragraphs ---------------------------------------------------------------------------------

        private void ParPlain()
        {
            if (_state.InTable)
            {
                // Inside a table cell, \par separates paragraphs within the cell rather than ending a block.
                EndCellParagraph();
                return;
            }
            EndParagraph(emitEmpty: true);
        }

        private void EndParagraph(bool emitEmpty)
        {
            FlushRun();
            if (_currentRuns.Count == 0 && !emitEmpty)
                return;

            // A body paragraph after a table's rows ends that table — commit it to the body first so block
            // order is preserved (table, then this paragraph).
            CommitTableIfComplete();

            var paragraph = new Paragraph { Formatting = BuildParagraphFormatting() };
            foreach (var run in _currentRuns)
                paragraph.Runs.Add(run);
            _currentRuns.Clear();
            // Reset pending list state for the next paragraph.
            _state.PendingListId = -1;
            _state.PendingListLevel = 0;
            _document.Blocks.Add(paragraph);
        }

        private Paragraph BuildCurrentParagraph()
        {
            FlushRun();
            var paragraph = new Paragraph { Formatting = BuildParagraphFormatting() };
            foreach (var run in _currentRuns)
                paragraph.Runs.Add(run);
            _currentRuns.Clear();
            // Reset pending list state for the next paragraph (within cell).
            _state.PendingListId = -1;
            _state.PendingListLevel = 0;
            return paragraph;
        }

        /// <summary>
        /// Builds the <see cref="ParagraphFormatting"/> for the paragraph being completed, merging any
        /// pending <c>\ls</c>/<c>\ilvl</c> list identity into the formatting record.
        /// </summary>
        private ParagraphFormatting BuildParagraphFormatting()
        {
            var f = _state.Paragraph;
            if (_state.PendingListId >= 0
                && _listTable.TryGetValue(_state.PendingListId, out var kind))
            {
                f = f with
                {
                    ListKind  = kind,
                    ListLevel = _state.PendingListLevel,
                    ListNumberFormat = kind == ListKind.Number
                        && _listNumberFormatTable.TryGetValue(_state.PendingListId, out var numberFormat)
                        ? numberFormat
                        : f.ListNumberFormat,
                };
            }
            return f;
        }

        // ---- tables -------------------------------------------------------------------------------------

        private void BeginRow()
        {
            // Starting a new row definition. If a table is already open continue it, otherwise open one.
            _currentTable ??= new Table();
            _currentRow = new TableRow();
            _cellParagraphs.Clear();
            _currentCell = new TableCell();
            _cellxBoundaries.Clear();
        }

        /// <summary>
        /// Enters a <c>{\nestedtbl ...}</c> group (see <see cref="RtfWriter"/>): the table about to be
        /// parsed belongs inside the cell currently being built (<see cref="_currentCell"/>), not as a
        /// sibling row of the outer table. Saves the outer table/paragraph-building state and switches all
        /// the mutable fields those methods read/write over to a fresh, empty table so <see cref="BeginRow"/>
        /// / <see cref="EndRow"/> / <see cref="EndCell"/> build the NESTED table without touching the outer
        /// one. <see cref="EndNestedTableGroup"/> (invoked from the matching '}' in <c>Parse()</c>) attaches
        /// the finished table to the outer cell and restores everything saved here.
        /// </summary>
        private void BeginNestedTable()
        {
            var ownerCell = _currentCell;

            _nestedFrames.Push(new NestedFrame
            {
                GroupDepth = _stack.Count,
                OuterTable = _currentTable,
                OuterRow = _currentRow,
                OuterCell = ownerCell,
                OuterCellParagraphs = new List<Paragraph>(_cellParagraphs),
                OuterCellxBoundaries = new List<int>(_cellxBoundaries),
                // The outer cell's own text accumulated so far (e.g. "OUTER_CELL_TEXT" before this nested
                // table appears) lives in these shared accumulators, NOT yet flushed into _cellParagraphs --
                // it must be set aside so the nested table's own paragraphs don't get merged into it.
                OuterRuns = new List<Run>(_currentRuns),
                OuterText = _currentText.ToString(),
            });

            _currentTable = new Table();
            _currentRow = null;
            _currentCell = null;
            _cellParagraphs.Clear();
            _cellxBoundaries.Clear();
            _currentRuns.Clear();
            _currentText.Clear();
        }

        /// <summary>Leaves a <c>{\nestedtbl ...}</c> group: finishes and attaches the nested table, then
        /// restores the containing (outer) table/paragraph-building state exactly as it stood before.</summary>
        private void EndNestedTableGroup()
        {
            if (_nestedFrames.Count == 0)
                return;
            var frame = _nestedFrames.Pop();

            // Finish any trailing cell/row the nested table's content left open (mirrors FinishTableIfOpen,
            // scoped to the nested table's own building state rather than the outer one).
            if (_cellParagraphs.Count > 0 || _currentText.Length > 0 || _currentRuns.Count > 0)
                EndCell();
            if (_currentRow is { Cells.Count: > 0 } trailingRow)
            {
                _currentTable?.Rows.Add(trailingRow);
                _currentRow = null;
            }
            if (_currentTable is { Rows.Count: > 0 } nestedTable && frame.OuterCell is not null)
                frame.OuterCell.NestedTables.Add(nestedTable);

            // Restore the outer (containing) table/paragraph-building context exactly as it stood before
            // this nested table's group began.
            _currentTable = frame.OuterTable;
            _currentRow = frame.OuterRow;
            _currentCell = frame.OuterCell;
            _cellParagraphs.Clear();
            _cellParagraphs.AddRange(frame.OuterCellParagraphs);
            _cellxBoundaries.Clear();
            _cellxBoundaries.AddRange(frame.OuterCellxBoundaries);
            _currentRuns.Clear();
            _currentRuns.AddRange(frame.OuterRuns);
            _currentText.Clear();
            _currentText.Append(frame.OuterText);
        }

        private void EndCellParagraph()
        {
            // Finish the in-progress paragraph within the current cell.
            _cellParagraphs.Add(BuildCurrentParagraph());
        }

        private void EndCell()
        {
            _currentCell ??= new TableCell();
            _cellParagraphs.Add(BuildCurrentParagraph());
            foreach (var p in _cellParagraphs)
                _currentCell.Paragraphs.Add(p);
            _cellParagraphs.Clear();
            _currentRow?.Cells.Add(_currentCell);
            _currentCell = new TableCell();
        }

        private void EndRow()
        {
            if (_currentTable is null || _currentRow is null)
                return;

            // A cell may have content not yet closed by \cell (some writers omit the final \cell before \row).
            if (_cellParagraphs.Count > 0 || _currentText.Length > 0 || _currentRuns.Count > 0)
                EndCell();

            // Apply per-cell widths from the \cellxN boundary list. The first cell's width is boundary[0]
            // (from the row's left edge at 0); each subsequent cell's width is boundary[i] - boundary[i-1].
            // Width is in points: twips / 20 (20 twips per point, 1440 twips per inch = 72 pt/inch).
            if (_cellxBoundaries.Count == _currentRow.Cells.Count && _cellxBoundaries.Count > 0)
            {
                for (var i = 0; i < _currentRow.Cells.Count; i++)
                {
                    var prev = i == 0 ? 0 : _cellxBoundaries[i - 1];
                    _currentRow.Cells[i].WidthPt = (_cellxBoundaries[i] - prev) / 20.0;
                }
            }

            _currentTable.Rows.Add(_currentRow);
            _currentRow = null;
            _state.InTable = false;

            // The table is committed to the body lazily (when a non-row block follows or the document ends),
            // so consecutive \trowd…\row runs accrue into one Table.
        }

        /// <summary>Commits the open table to the body if it has at least one completed row.</summary>
        private void CommitTableIfComplete()
        {
            if (_currentTable is { Rows.Count: > 0 } table)
                _document.Blocks.Add(table);
            _currentTable = null;
            _currentRow = null;
            _currentCell = null;
            _cellParagraphs.Clear();
        }

        private void FinishTableIfOpen()
        {
            // Commit any open table whose rows are complete, plus any trailing in-progress row.
            if (_currentRow is { Cells.Count: > 0 } row && _currentTable is not null)
            {
                _currentTable.Rows.Add(row);
                _currentRow = null;
            }
            CommitTableIfComplete();
        }

        // ---- helpers ------------------------------------------------------------------------------------

        private static double TwipsToPt(int twips) => twips / 20.0;

        private static Encoding SafeEncoding(int codePage)
        {
            try
            {
                return Encoding.GetEncoding(codePage);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
            {
                return Encoding.GetEncoding(1252);
            }
        }
    }
}
