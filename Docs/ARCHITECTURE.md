# Rap Drum — Architecture

_Snapshot: 2026-11-14, `main` @ `1711754` ("Migrate verse display to Avalonia") plus uncommitted work (see the end of this file)._

> **Moved in Phase 0 (2026-11-15).** This file describes the legacy verse display. Its code now lives in `src/Wordrum.App/Legacy/VerseDisplay/` under the namespace `Wordrum.App.Legacy`. The app shell, diagnostics and font are in `src/Wordrum.App/`, and the entry point is `src/Wordrum.Desktop/Program.cs`. The paths below are the old ones. For the new structure, see `PLAN.md`.

## What it is

A desktop app that shows rap lyrics laid out on a rhythmic grid. Each syllable has a beat position and a length. It is drawn inside its slot on a bar/beat grid, and its variable-font weight and width are adjusted so the text fills the slot. Syllables can be marked as stressed or tagged with a rhyme colour, which draws a coloured rectangle behind them.

- **Stack:** .NET 9, Avalonia 11.3 (Fluent dark theme), SkiaSharp for all verse drawing.
- **Font:** `Resources/Fonts/RobotoVariable.ttf`, using the variable axes `wght` and `wdth`.
- **Name:** the project, root namespace and folder are still called `rapdrumMAUI`, but it no longer uses MAUI. The last commit moved it to Avalonia.

## Folder map

```
Program.cs, App.axaml(.cs)      Entry point, Avalonia bootstrapping, global dark styles
MainWindow.axaml(.cs)           TabControl: "Verse Display" | "Debug"
Mvvm/ViewModelBase.cs           INotifyPropertyChanged base + RelayCommand / RelayCommand<T>
Diagnostics/                    In-app log (static DebugOutput) + Debug tab view/VM
VerseDisplay/
  VerseDisplay.axaml(.cs)       Main tab: settings side panel + scrollable VerseCanvas
  VerseDisplayViewModel.cs      All settings properties, load commands, rhyme colour list
  Models/
    VerseStream.cs              Syllable + VerseStream (core domain data)
    VerseDocument.cs            Source text + currently loaded VerseStream
    VerseRenderSettings.cs      Immutable snapshot of every render setting
  State/VerseRenderState.cs     Shared hub between the VM and the canvas (Changed event)
  Parsing/
    VerseTextParse.cs           Tagged-text DSL <-> VerseStream, plus tag merging
    VerseJsonParse.cs           JSON "notes" format -> VerseStream
  Controls/VerseCanvas.cs       Avalonia Control that hosts Skia drawing and pointer input
  Interaction/
    VerseEditorUI.cs            Hover animation, click-to-stress, shift-click-to-rhyme, crosshair drag
    VersePointerAction.cs       Pressed / Moved / Released / Cancelled
  Rendering/
    VerseRenderer.cs            Abstract base: shared paint pipeline + hit testing
    VerseRendererSimple.cs      "byRows" layout (fixed rows, wrap at row width)
    VerseRendererByPosition.cs  "byPosition" layout (positions anchored to the crosshair)
    VerseTextStyler.cs          Per-syllable layout and font fitting -> SyllableRenderInfo[]
    FontTypefaceConfiguration.cs Variable-font axis selection and horizontal-scale fitting
    VerseRhymePainter.cs        Rhyme highlight rectangles (static, cached)
Docs/                           plan.txt (early design notes), settings.txt (tuned values), drrum.txt (empty)
```

## How the parts connect

```
 VerseDisplay (UserControl, code-behind)
   │ creates one VerseRenderState and passes it to both sides
   ├──► VerseDisplayViewModel ──Publish()──► VerseRenderState.Update(doc, settings, colours, selected)
   │        │ LoadVerse(): parse text/JSON ──► VerseRenderState.SetLoadedVerse(verse)
   │                                                   │
   │                                            Changed event
   │                                                   ▼
   └──► VerseCanvas ◄────────────────────────────────── HandleVerseInfoChanged
           │ creates VerseRenderer (Simple | ByPosition) and VerseEditorUI
           │ Render() ► ICustomDrawOperation ► Skia lease ► Paint(SKCanvas)
           ▼
        VerseRenderer.PaintVerse
           ├─ VerseTextStyler.StyleVerse  → SyllableRenderInfo[] (x, length, scaleX, wght, wdth, bounds)
           ├─ VersePreStyling (subclass)  → grid lines + row baselines
           ├─ VerseRhymePainter.PaintVerse → coloured rectangles
           └─ PaintSyllable × N           → text
        VerseEditorUI.PaintHoveredSyllable / PaintCrosshair (overlays)
```

### Ownership and data flow

- **`VerseRenderState` is the single shared hub.** The view model writes to it and the canvas listens to its `Changed` event. Neither side holds a reference to the other. The view code-behind does the wiring: it creates the state, passes it to the VM, calls `VerseCanvas.SetRenderState`, and supplies a file-picker delegate (`SelectJsonFileAsync`) to the VM.
- **Settings are snapshotted on every change.** Each VM setting goes through `SetSetting`, which rounds floats to 2 decimal places and then calls `Publish()`. `Publish()` builds a new immutable `VerseRenderSettings` and pushes it to the state. That means every slider movement triggers a full repaint.
- **Loading a verse creates a new `VerseStream`.** On load, `VerseTextParse.MergeVerses` copies the `R`, `S`, `MUTE` and `ADLIB` tags from the previous verse onto syllables in the new one whose text matches (an in-order greedy match). Rhyme colouring therefore survives edits to the text.
- **Interactive edits change the live `VerseStream` directly.** `VerseEditorUI` calls `renderer.ToggleStress` and `renderer.TryToggleRhymeColour`, which change the `Syllable` objects themselves. These edits are not written back into the source text box.
- **Swapping renderers:** when `Settings.RendererType` changes, `VerseCanvas` builds a new renderer and a new `VerseEditorUI`. The crosshair position resets as a result.
- **Canvas height** is controlled by the renderer. `GetContentHeight()` returns the height the content needs, and `RequestCanvasHeight` applies it on the UI thread with coalescing (`Interlocked`). The canvas sits inside a vertical `ScrollViewer`.

## Domain model

**`Syllable`**
- `Text`
- `BeatPosition` and `LengthInBeats` (both in beats, with 4 beats per bar via `VerseStream.beatsPerBar`)
- `IsStressed`
- `ConnectToNext` (true when joined to the next syllable with `-`)
- `Tags`: `List<(string, float)>`
- Derived values: `Bar` and `BeatPositionInBar`

**Tag vocabulary** (a tag's float carries its value):

| Tag | Set by | Meaning |
|---|---|---|
| `R` | JSON colour / shift-click | Index into the verse's rhyme colour list |
| `G` | `( … )` | Starts a group; the value is the index of the group's last syllable |
| `PL` / `PR` | `<` / `>` | Push left/right count; multiplied by `PushExtent` |
| `PNL` | parser | The next syllable pushes left (set but currently unused) |
| `FULL` | trailing `.` | Disables the 1.3× horizontal-scale cap |
| `S` | JSON | Slide amount (stored, not rendered) |
| `MUTE`, `ADLIB` | JSON | Stored, not rendered |

**`VerseStream`** holds the list of syllables and the list of rhyme colour strings.
**`VerseDocument`** pairs the editable source text with the loaded stream.

## Input formats

### Tagged text (`VerseTextParse.ParseTaggedVerse`)

| Syntax | Meaning |
|---|---|
| space / `-` | Syllable separator; `-` sets `ConnectToNext` (same word) |
| `%a/b%` | Sets the default syllable length from here on (starts at 1/4 beat) |
| `N*` prefix | Multiplies the length of this syllable only |
| `_` | Rest (advances time, no syllable) |
| `( … )` | Group: all its syllables are fitted together as one word |
| `<` / `>` (repeatable) | Nudge into the neighbouring gap |
| trailing `.` | `FULL`: allow stretching beyond 1.3× |

`VerseStreamToParsedText` does the reverse: it turns a stream back into this DSL, finding the smallest timing modifiers that reproduce it. It is used to fill the text box after a JSON load. It does not save stress or rhyme tags.

### JSON (`VerseJsonParse.Parse`)

`{ "notes": [ [text, startN, startD, lenN, lenD, stressed, colour, slide|muted, ["muted"|"adlib", …]], … ] }`

Position = `startN/startD` and length = `lenN/lenD` beats. Each colour that isn't white is assigned an `R` index, and the verse's rhyme colours are replaced by the ones found in the file.

## Rendering pipeline

1. **`VerseCanvas.Render`** queues a custom draw operation. That operation borrows the Skia canvas (`ISkiaSharpApiLeaseFeature`) and calls `Paint`. `Paint` applies the left/right padding (fractions of the width) and passes the crosshair position plus the last syllable's beat position into the renderer.
2. **`VerseRenderer.PaintVerse`** computes `beatWidth = width / (4 × BarsPerRow)` and then runs the styler. `SyllableLimit` (0 = all) limits how many syllables are drawn.
3. **`VerseTextStyler.StyleVerse`** produces one `SyllableRenderInfo` per syllable:
   - **Groups** are measured and scaled as a single string. The syllables are then spaced at their natural widths, starting from the group's first beat.
   - **Pushes** (`PL`/`PR`) move the start and change the length, and the neighbouring syllable shrinks to make room.
   - `WordSpacing` (in beats) is subtracted at word boundaries.
   - `ScaleX` is capped at 1.3 unless the syllable is `FULL`, pushed right, or connected to the next syllable.
4. **`FontTypefaceConfiguration.ScaleFont`** picks the variable-font axes:
   - **`scaling` mode:** the axes depend on how much the text must stretch or squash. The scale needed at the default font is mapped through an ease curve (`1-(1-t)^ScaleFactor`): `wght` runs from 300 up to `Weight` and `wdth` runs from 100 down to 75. `ScaleX` is then measured again against the adjusted font.
   - **`stress` mode:** `wght` is `StressedWeight` or `UnstressedWeight`, and `wdth` is `Settings.Width`.
5. **Layout** is set by the subclass. It overrides `VersePreStyling` (grid plus baselines), `GetSyllableBounds` (one or more screen rects per syllable) and `GetRowBaselines`:
   - **`VerseRendererSimple` ("byRows").** Row = `floor(beat / beatsPerRow)`, and baselines are spaced by `FontSize + LinePadding`. Each row's width covers `BarsPerRow` bars. A word that crosses a row edge is also drawn on the adjacent row, so it appears on both. The crosshair works as a playhead: syllables after it, on its row or below, are hidden.
   - **`VerseRendererByPosition` ("byPosition").** The crosshair's (x, y) is the screen position of the last syllable's beat. Earlier syllables are placed to the left, and when they run past the left edge they move up one row and right by `barWidth` (`= bar × BarLoopExtent`). Each syllable keeps repeating up and to the right until it leaves the canvas, which gives a scrolling, looping view. The grid moves in step with the crosshair. Bounds are cached once per frame.
6. **`VerseRhymePainter`** (static, cached) draws a rectangle behind each `R`-tagged syllable. The cache is keyed on renderer, crosshair position and source text, and anything else must call `InvalidateCache()`. Rectangle heights depend on `RhymeRectVerticalMode`:
   - `text`: one band per row, from the row's highest glyph top down to the baseline
   - `descenders`: the same band, extended by the font's descent
   - `individual`: each glyph's own bounds
7. Each syllable is drawn by **`PaintSyllable`**, using a cached typeface that matches its `wght`/`wdth`. Steps 3–4 run only when the layout inputs have changed; otherwise the previous `SyllableRenderInfo[]` is reused.
8. **`VerseEditorUI`** draws overlays: a 50 ms colour fade for hover (driven by a 60 fps `DispatcherTimer` that runs only during animation) and the draggable crosshair.

### Interaction

| Action | Effect |
|---|---|
| Hover | Fades the syllable to `HoverTextColor` |
| Click | Toggles `IsStressed`, which is only visible in `stress` typeface mode |
| Shift+click | Toggles the selected rhyme colour (`R` tag) |
| Drag near crosshair (14 px) | Moves the playhead/anchor |

## Diagnostics

`DebugOutput.WriteLine` is a static, thread-safe ring buffer holding the last 1000 lines. The Debug tab shows it and refreshes through `Dispatcher.UIThread.Post`. Render exceptions are caught in `VerseCanvas.Paint` and logged there, so they don't crash the app.

## Settings reference (`VerseRenderSettings`)

| Group | Settings |
|---|---|
| Typeface | `TypefaceMode` (scaling/stress), `Weight`, `ScaleFactor`, `UnstressedWeight`, `StressedWeight`, `Width` |
| Layout | `PaddingLeft/Right` (fraction of width), `BarsPerRow`, `WordSpacing` (beats), `PushExtent` (beats), `FontSize`, `LinePadding`, `LineHorizontalOffset` (grid only), `SyllableLimit`, `RendererType`, `BarLoopExtent` (byPosition only) |
| Rhyme | `RhymeColourPadding`, `RhymeRectVerticalOffset`, `RhymeRectVerticalMode` |
| Colour | `BackgroundColor`, `TextColor`, `HoverTextColor` (hex strings) |

The defaults are in `VerseRenderState.Settings`. Hand-tuned "landscape" values are in `Docs/settings.txt`.

## Known quirks and loose ends

- **Fixed: crash in `ParseTaggedVerse` on empty syllables.** Input such as a lone `(` or `<` used to throw. Syllables left empty now go through `RemoveAll`, and `G` group indices are remapped to the syllables that remain. One quirk is still there: an unmatched `)` exits the group loop early, so later groups are ignored.
- **`Width` slider mostly has no effect.** It is visible in both modes but only applies in `stress` mode; `scaling` mode calculates `wdth` itself.
- **Duplicate load commands.** `LoadTextCommand` and `LoadJsonCommand` both call `LoadVerse`, which branches on `InputMode`.
- **Partly fixed: heavy work every frame.** Typefaces are now cached in `FontTypefaceConfiguration.GetTypeface`, keyed by weight (rounded to 1) and width (rounded to 0.5). The cache owns them, so callers must not dispose them. `VerseRenderer` now restyles only when the verse, `VerseRenderSettings.GetStylingKey()`, `beatWidth` or the styling version changes, and `ToggleStress` bumps that version. Remaining: each frame still creates a new `SKFont` per syllable and draws each one with `DrawText`; per-syllable `SKTextBlob`s would avoid that. A renderer that is replaced is not disposed, because the render thread may still be painting with it, so its typeface cache is left for the garbage collector to clean up.
- **Static rhyme cache.** `VerseRhymePainter` is static, so a second `VerseCanvas` would share its cache.
- **Stored but unused.** The tags `S` (slide), `MUTE`, `ADLIB` and `PNL` are parsed and kept but have no effect on drawing.
- **Inconsistent namespaces.** Code is spread across `rapdrumMAUI`, `.Models`, `.State`, `.ViewModels`, `.Views` and `.Controls`, and these don't match the folders. For example, `Syllable`, `VerseStream`, the parsers and the renderers all live in the root namespace.
- **No tests, no persistence.** Settings and edits are lost when the app closes.
- **`Docs/plan.txt` describes parts that were never built**, namely a `verseDirector` that reads a render-instruction file and looped image/video renderers. The current pair of renderers is the start of the "verseRenderer interface" idea in that plan.

## Uncommitted work in progress (as of this snapshot)

- Removed the `ScaleX` setting and its slider.
- Added `BarLoopExtent` (default 1, range 0.5–2). It is used in `VerseRendererByPosition` (`barWidth = beatWidth × beatsPerBar × BarLoopExtent`), and its slider is shown only when the renderer is `byPosition`.
- Default font size changed from 60 to 52. Slider ranges are now 32–96 for font size and −20…20 for line offset, and `Docs/settings.txt` records these scales.
