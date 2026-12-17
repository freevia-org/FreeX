# Excel / FreeX side-by-side end-to-end harness

`tools/FreeX.ExcelE2E` replays the same keyboard input in desktop Microsoft Excel and in the FreeX
WPF host, then compares what each product did. It complements the manual run in
[freex-excel-manual-qa.md](freex-excel-manual-qa.md) and the static inventories next to it: those
record *which* routes exist, this tool checks *what happens* when both products receive the same
route.

It needs desktop Excel, an unlocked interactive Windows session and a Release build of
`src/FreeX.App.Host`. It takes over keyboard focus while it runs. It is not part of any build or test
gate, and its output (`artifacts/excel-e2e/`, git-ignored) must not be committed.

## Running it

```powershell
dotnet build src/FreeX.App.Host -c Release
dotnet build tools/FreeX.ExcelE2E -c Release
tools/FreeX.ExcelE2E/bin/Release/net10.0-windows10.0.19041.0/FreeX.ExcelE2E.exe
```

Useful options:

| Option | Meaning |
| --- | --- |
| `--filter <regex>` | Only scenarios whose name or area matches. |
| `--sweep docs/testing/freex-command-surface.jsonl [--tab Home]` | Generate one scenario per ribbon key-tip route from the command inventory: select B2:C4, press the route, record any dialog/menu, close it with Esc, save, compare. |
| `--skip n --limit n` | Run a slice of a long list. |
| `--no-excel-view` | Skip re-opening both saved files in Excel. |
| `--freex <exe>` | Use another FreeX build. |
| `--list` | Print the scenarios and their steps. |

## What one scenario does

1. Writes `seed.xlsx` (ClosedXML) and copies it to `excel.xlsx` and `freex.xlsx`.
2. Opens `excel.xlsx` in Excel (COM, visible) and replays the steps with `SendKeys`; captures the
   grid (`excel-live.png`); saves through COM.
3. Starts FreeX with `freex.xlsx`, replays the identical keys, captures the grid (`freex-live.png`)
   and saves with Ctrl+S.
4. Compares:
   * **Saved files**: values, formulas, number formats, font, fill, alignment, borders, protection,
     merges, column widths, row heights, hidden/outline state, freeze panes, filters, tables,
     conditional formats, validations, hyperlinks, comments, defined names. Theme colors are
     resolved to RGB so a theme reference and the equivalent RGB compare equal.
   * **Excel's view of both files**: both saved files are reopened in Excel; `Range.Text` of every
     cell is compared and the grids are captured (`excel-renders-*-file.png`). A difference here
     means FreeX wrote something Excel displays differently.
   * **Windows**: after each step, the titled windows (dialogs, prompts, task panes) each product
     shows, including the dialog's text. A FreeX "Command Error" shows up here.
   * **Live pixels**: the two live grid captures cropped to their common size, as a mean pixel
     difference and `live-side-by-side.png`. This number is informational, not a pass/fail gate.
5. Writes `result.json` per scenario and `summary.md` / `summary.json` for the run.

## Writing scenarios

Scenarios are JSON in `tools/FreeX.ExcelE2E/scenarios/` (a file may hold one object or an array).

```json
{
  "name": "home-merge-center",
  "area": "Home/Alignment",
  "seedPreset": "table",
  "steps": [
    { "select": "A1:D1" },
    { "keyTips": "H M C" },
    { "dialog": "accept", "wait": 300 },
    { "select": "A6" }
  ]
}
```

Step fields (all optional, applied in this order): `select` (Go To with Ctrl+G), `keyTips`
(space-separated; the first token is pressed with Alt), `type` (literal text), `keys` (raw SendKeys
syntax), `wait` (ms), `dialog` (`accept` = Enter, `cancel`/`settle` = Esc until closed). `seed`
gives cells per sheet (strings starting with `=` are formulas; objects take `v`, `fmt`, `bold`,
`italic`, `fill`, `color`), or `seedPreset: "table"` uses the shared Item/Qty/Price/Total table in
A1:D5. `ignore` lists fact kinds to skip (for example `colWidth`), and `knownGaps` documents
accepted differences.

For destructive keyboard scenarios, set `verifySelection: true` on a single-cell
`select` step and `requireSelection: "A3"` on the step that starts the operation.
The runner reads the selection from Excel or FreeX and fails the step if it cannot
confirm the address. Set `waitForWindow: "Delete"` on the confirmation step to
require the named dialog to be in the foreground before sending its keys.

End every scenario with a `select` so neither product is left in edit mode before the save.

## Gotchas

* Excel COM only works from a process attached to the interactive desktop. Run the tool from a
  normal console, not as a service or scheduled task without "interactive" logon.
* A run launches FreeX once per scenario, so FreeX's recent-files list collects the temporary paths.
* Ctrl+G is the selection route in both products; the runner waits for the Go To dialog to open and
  close so fast input never lands in the grid.
