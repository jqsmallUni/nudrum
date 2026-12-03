# Wordrum — Architecture Plan

_Written 2026-11-14, updated 2026-11-15 (tempo anchors, what is keyframed, compile output, row assigner, analysis cache, decisions; then web support, per-syllable tracks, syllable sounds, stretch/typewriter transitions, stems, aspect variants; then scope cuts: no built-in separator, web exports mp4 only). Builds on `Docs/wordrum_docs.txt` (product spec) and `Docs/ARCHITECTURE.md` (the code as it is today, at `1711754` plus uncommitted work)._

This is the **target** structure, not the current one. For what exists now, see `ARCHITECTURE.md`.

---

## 1. Summary

Wordrum takes a song (mp3 + lyrics) and builds a **transcription**: the beat grid, syllable timings and drum hits. The user then designs a **visualisation** on top of it: the ruler, lyric styling and drum effects, all of which can change over time. The output is a video.

Five ideas shape the whole design:

1. **Two models, kept apart.** `Song` holds *what happens in the music*. `Visualisation` holds *how it looks*. The visualisation refers to song elements by stable ID and never owns timing data.
2. **One time system.** Every musical position is an integer **tick** (960 per beat). A single `TempoMap` converts ticks to seconds and back. Quantisation, triplets and swing are exact integer arithmetic.
3. **The renderer is a pure function.** `RenderFrame(project, timeSeconds) → pixels`, with no hidden state. The editor preview, scrubbing and video export all call the same code, so the preview matches the export frame for frame.
4. **Manual editing comes first, automation after.** Beat tracking, onset detection and drum transcription all produce ordinary data the user can edit. Each item is marked `Auto` or `Manual`, and re-running analysis replaces only `Auto` items.
5. **All edits go through commands.** The UI never changes model objects directly. That gives undo/redo, saving and cache invalidation in one place.

---

## 2. Solution structure

Split the single project into several. The main rules:

- **Core, Analysis, Layout and Rendering have no Avalonia dependency.** They can be tested headless and used for offscreen export.
- **Only the platform heads touch the operating system.** Everything else goes through interfaces (§2.1), so the same code can run on Windows and in the browser.

```
Wordrum.sln
├─ src/
│  ├─ Wordrum.Core/          Domain model, time maths, commands/undo, persistence. No UI, no Skia.
│  ├─ Wordrum.Audio/         Waveform peak pyramid, resampling; IAudioDecoder / IAudioOutput interfaces.
│  ├─ Wordrum.Analysis/      DSP: onset detection, beat tracking, drum transcription, syllable alignment, pitch;
│  │                         language: syllabification, pronunciation, rhyme suggestions.
│  ├─ Wordrum.Layout/        Ruler geometry, text shaping + fitting, row assignment → CompiledScene. Uses Skia/HarfBuzz for text only.
│  ├─ Wordrum.Rendering/     Frame evaluation + Skia painting, transitions, drum effects. Uses SkiaSharp, not Avalonia.
│  ├─ Wordrum.Export/        Offscreen frame loop → IVideoEncoder.
│  ├─ Wordrum.App/           Shared Avalonia UI: shell, screens, view models, timeline controls, editor overlays.
│  ├─ Wordrum.Desktop/       Windows head (later macOS/Linux): NAudio, FFmpeg process, file system.
│  └─ Wordrum.Browser/       WebAssembly head (Avalonia.Browser): Web Audio, WebCodecs, browser storage.
└─ tests/
   ├─ Wordrum.Core.Tests/     Tempo map, quantise/swing, commands, serialisation round-trips
   ├─ Wordrum.Layout.Tests/   Row assignment and ruler geometry (golden tests)
   └─ Wordrum.Analysis.Tests/ Synthetic click tracks / drum loops with known answers
```

Dependencies only point downwards:

```
Desktop / Browser ──► App ──► Export ──► Rendering ──► Layout ──► Core
                        │                     ▲                    ▲
                        ├──► Analysis ────────┼────────────────────┤
                        └──► Audio ───────────┴────────────────────┘
```

The two heads are small. Each one implements the platform interfaces and starts the shared App.

**Rename.** The project, namespace and folder are still called `rapdrumMAUI`, but the app no longer uses MAUI and the product is now Wordrum. Rename everything to `Wordrum.*` during the restructure in Phase 0, while the change is still cheap.

**Libraries:**

| Need | Choice | Notes |
|---|---|---|
| MVVM | CommunityToolkit.Mvvm | Replaces the hand-written `ViewModelBase`/`RelayCommand` |
| DI | Microsoft.Extensions.DependencyInjection | Only at the App level |
| Audio decode + video encode | Desktop: FFmpeg (bundled binary, used through pipes). Browser: Web Audio + WebCodecs (§2.1) | On desktop, FFmpeg is needed for export anyway, so it also handles decoding |
| Playback | `IAudioOutput`: NAudio (WASAPI) on Windows, Web Audio in the browser | A miniaudio-based library later for macOS/Linux |
| FFT | FftSharp or MathNet.Numerics | For the Analysis project |
| Text shaping | SkiaSharp.HarfBuzz | Kerning, ligatures, clusters (§6.2) |
| Pronunciation | CMUdict (bundled, ~3.5 MB text, BSD-style licence) | Phonemes + lexical stress for rhyme suggestions (§7) |
| Serialisation | System.Text.Json (source-generated) | Versioned schema. Source generation also matters for the trimmed WebAssembly build |

### 2.1 Platforms: Windows first, web as well

**Can this structure run online? Yes.** Avalonia runs in the browser through WebAssembly (`Avalonia.Browser`), and SkiaSharp and HarfBuzz both have WebAssembly builds. That means Core, Layout, Rendering, Analysis and almost all of App can run in a browser tab unchanged. Anything that touches the operating system cannot: a native process (FFmpeg), native audio (NAudio) and the file system. Those sit behind interfaces, and each head provides its own implementation:

| Service | Windows head | Browser head |
|---|---|---|
| `IAudioDecoder` | FFmpeg process → PCM | Web Audio `decodeAudioData` |
| `IAudioOutput` + clock | NAudio (WASAPI) | Web Audio `AudioContext`; its `currentTime` is the master clock |
| `IVideoEncoder` | FFmpeg process (ProRes, H.264) | WebCodecs `VideoEncoder` + a JavaScript mp4 muxer: H.264 mp4 only |
| `IProjectStorage` | Folder or zip on disk | File System Access API where available (Chromium); otherwise import/export a zip, with the working copy in OPFS |
| `ICacheStore` | `cache/` folder, memory-mapped | OPFS or IndexedDB |
| `IBackgroundRunner` | Thread pool | Web Worker, or chunked work on the UI thread (see below) |
| Fonts | Files on disk | Bundled, or uploaded and stored in the project |

The same rule keeps macOS and Linux open: a future macOS head swaps NAudio for a miniaudio-based `IAudioOutput` and changes nothing else. **Starting with NAudio is fine, as long as nothing outside `Wordrum.Desktop` references it.**

Things to watch on the web:

- **Threads.** WebAssembly multithreading in .NET is still limited, and it needs cross-origin isolation headers from the web server. Analysis and compile must not assume a real background thread. Write them as chunked, resumable work that `IBackgroundRunner` can pause between chunks, so the page never freezes. This costs little if it's done from the start and is painful to retrofit.
- **Speed.** .NET on WebAssembly is several times slower than native for DSP. AOT compilation and SIMD help. Analysing a full song may take tens of seconds instead of a few.
- **Export is mp4 only.** The web version exports H.264 mp4 through WebCodecs, which is fast and hardware-accelerated. That covers the combined video, and the text-only and drums-only layers on a background colour (§9). ProRes is desktop-only. If transparent layers are wanted online later, there are two lighter options than ProRes: WebM (VP9) with alpha, which only some browsers can encode, or a zipped PNG sequence, which is slow and large but works everywhere. Neither is planned.
- **Memory.** A browser tab gets a few GB at most. Decoded audio (a four-minute stereo song in float ≈ 85 MB) is fine.
- **Licences for hosting.** Serving an FFmpeg build or model weights publicly means checking their licences (for example, an LGPL-only FFmpeg build).

**Heavy jobs stay off the web.** Anything too heavy for a browser tab, ProRes export for now, is simply not offered there. If that ever changes, a server could run the desktop code for that one job behind the same interface (for example `IVideoEncoder`), but this isn't planned.

**Plan:** develop on Windows, but add the Browser head in Phase 2 as a smoke test that builds and plays a verse. Code that won't work on the web is then caught while it is still cheap to change.

---

## 3. Time model (Core)

### Ticks

```csharp
readonly record struct Tick(long Value);   // 960 PPQ
```

960 divides evenly into every grid the spec mentions: 16th = 240, 32nd = 120, 16th triplet = 160, 32nd triplet = 80, 64th = 60.

The current code stores floats in beats. It also has `startN/startD` rationals in the JSON format. Both convert to ticks without loss.

### TempoMap

The beat grid is a list of **beat sections**, one after the next:

```
TempoMap
  Sections: [ { DownbeatSeconds, BeatSeconds, Numerator, Denominator, Bars, Source } ... ]   in audio order
```

- Beats and bars are **numbered straight through**: section 2's first bar follows section 1's last bar. Tick 0 is the first section's downbeat (bar 1, beat 1), and ticks count quarter notes.
- Each section has its own downbeat time, tempo, time signature and number of bars. A new section starts where the previous one ends, with the same tempo and time signature.
- Sections may leave **gaps** in the audio but must **never overlap** or change order. Edits that would do so are rejected with a message; dragging a beat stops at the limit instead.
- `SecondsAt(Tick)` / `TickAt(seconds)` convert within a section. Before the first section and after the last, time extrapolates at that section's tempo; in a gap, every time maps to the next section's downbeat.
- `BarAt(Tick)` / `FirstBeatOfBar(bar)` walk the sections, so a **verse** (stored in ticks, edited in bars) can span several sections.

**Editing (Beat map stage).** Each section has a card in the inspector: time signature, BPM, downbeat time, bars, Apply taps, "Downbeat here" and "Insert section before" (ending at its downbeat). "Add beat section" adds at the playhead when it is before the first section or in a gap, otherwise after the last. On the timeline, dragging a section's downbeat (ringed) slides the section; dragging any other beat re-times its section with the downbeat fixed. Right-click a bar's first beat to split the section there, or a section's downbeat to merge it into the previous one. Importing audio into a project with no grid creates one 4/4, 120 BPM section covering the song.

**Edits keep the music where it is (`TempoRemap`).** Beats are numbered straight through, so adding, resizing or deleting a section renumbers every bar after it. Every grid edit therefore moves the ticks of verses, syllables, drum hits and keyframes: anything in a section the edit didn't touch keeps its audio time (it is renumbered), anything in the edited section keeps its beat within that section (it follows the corrected grid), and anything else (outside the sections, or in sections merged, split or deleted) keeps its audio time.

`Denominator` only changes labels and ruler subdivisions; a 6/8 bar is 3 quarter-note beats (2880 ticks).

Schema 1 (one marker per beat) and schema 2 (first beat, tempo segments, meter anchors) files upgrade automatically: each point where the tempo or time signature changed starts a section, and the last runs to the end of the audio.

### Quantisation

```
QuantizeGrid { Division: 16th|32nd|8th-triplet|16th-triplet|..., Swing: 0..1 }
Tick Quantize(Tick t, QuantizeGrid g)
```

Swing delays every second grid step by `swing × stepTicks / 2` (or a similar curve). Each item keeps its **raw detected time in seconds** separately from its tick. That way the user can re-quantise with a different grid or swing without losing information.

---

## 4. Domain model (Core)

Every entity has a stable ID (`readonly record struct SyllableId(int Value)`, and so on), allocated by the project.

The current code identifies syllables by list index and keeps rhyme tags across edits by **matching text** (`MergeVerses`). That breaks as soon as the visualisation has to refer to lyrics.

The model is made of **immutable records with immutable collections**. A song holds a few thousand syllables and hits at most, so this is cheap. Undo becomes a stack of snapshots, and the render thread can hold a snapshot without locks. It replaces the `Volatile`/`Interlocked` workarounds in the current renderer.

```
Project
├─ Meta            { Name, SchemaVersion, RandomSeed }
├─ Song
│  ├─ Audio        { Path, ContentHash, DurationSeconds, SampleRate, Stems?: { Vocals?, Drums? } }
│  ├─ TempoMap     (see §3)
│  ├─ Sections     [ { Id, Name ("Verse 1"), Start: Tick, End: Tick, DisplayBreak: Continue|Clear } ]
│  ├─ Lyrics
│  │  └─ Phrases   [ { Id, Words: [Word] } ]
│  │      Word     { Id, Text, Punctuation, Syllables: [Syllable] }
│  │      Syllable { Id, Text, Onset: Tick, Duration: Tick, LeadIn: Tick,
│  │                 SoundOverride?: SyllableSound, DetectedOnsetSeconds?, Source: Auto|Manual }
│  │      SyllableSound { Onset: [Phoneme], Nucleus: Phoneme, Coda: [Phoneme], Stress: 0|1|2 }
│  ├─ Rhymes       [ RhymeGroup { Id, Name, Members: [ { SyllableId, Source: Auto|Manual } ] } ]
│  └─ Drums
│     ├─ Kit       [ DrumVoice { Id, Name ("Kick"), Kind: Kick|Snare|HiHat|Custom, Colour, DetectionProfile? } ]
│     └─ Hits      [ DrumHit { Id, VoiceId, At: Tick, Velocity, DetectedSeconds?, Source } ]
│
└─ Visualisation           (§5; refers to Song entities only by ID)
```

Notes:

- **Phrase → Word → Syllable** is a real hierarchy, not flat syllables with a `ConnectToNext` flag. Row assignment works on words. Animation works on syllables. Clause and phrase boundaries guide line breaking.
- **`LeadIn`** is the "entrance transition period" from the spec. The animation *style* belongs to the visualisation, but the spec lists the period as a timing property of the syllable, so it is stored here. Like `Duration`, it is filled in automatically when not set by hand.
- **One project = one song.** A song can have several verses or other sections. They mark where each verse begins and ends in the audio, and an export renders one section or a custom range. `DisplayBreak = Clear` starts the section on an empty screen. `Continue` keeps scrolling the previous section's rows.
- **Rhymes are a fact about the song, so they live in `Song`.** Which syllables rhyme is stored here; how a rhyme group *looks* is in `Visualisation.RhymeStyles` (§5). A group can therefore guide line breaking (§6.3) without being highlighted. Groups are suggested from the pronunciation dictionary (§7) as `Auto` members and can be edited freely by hand.
- **Every syllable has a sound**: its onset consonants, its nucleus vowel and its coda consonants, plus stress. For example, *block* = onset /B L/, nucleus /AA/, coda /K/, stress 1. Phonemes use ARPAbet, CMUdict's symbol set. Rhyme matching compares the nucleus and coda (§7).
  - By default the sound is **derived** from CMUdict when the project loads. The word's phonemes are split into syllables and matched to the spelling splits.
  - **Every part can be edited by hand**: onset, nucleus, coda and stress. An edit is saved as `SoundOverride` on that syllable and always wins over the dictionary.
  - The main reasons to override are slang, invented words, and a rapper bending a vowel to make a rhyme land.
  - If the user's spelling split gives a different syllable count than the dictionary, the syllables that can't be matched are flagged for the user to fill in.
- **Stems are optional.** Lyric alignment on a full mix is the hardest analysis problem (§7). An optional acapella or drum stem gives much better results and costs very little to support.

**Glyphs are not stored in `project.json`.** Glyph IDs belong to one specific font file. If the font is swapped or updated, stored IDs silently point at the wrong shapes. The text stays the source of truth. The compile stage shapes it into glyphs (§6.2), keeps them in the `CompiledScene`, and can also save them in the cache (§7.2) so projects open faster. If you need per-glyph control, such as colouring one letter, animating letter by letter or nudging a glyph, store it as an override keyed by **character (grapheme cluster) index within the syllable**. That index survives a font change. The glyph shaped from that character is found through HarfBuzz's cluster mapping.

---

## 5. Visualisation model (Core)

There is **one `Visualisation` per project**, and it covers the whole song. Differences between verses are made with keyframes at the section starts.

It has two halves. The split exists so that aspect-ratio variants (§5.3) can share everything except the layout:

- **Layout**: everything tied to the shape of the screen. That is the canvas, the ruler, and the row mode and pinned row of each word.
- **Look**: everything else. That is typography, styles, transitions, rhyme styles, lyric display and drum display.

```
Visualisation
├─ Layout
│  ├─ Canvas       { Width, Height (any aspect; presets 1920×1080 and 1080×1920), Background }
│  ├─ Ruler        (§5.2)
│  └─ WordRows     Dictionary<WordId, { RowMode: Loop|Simple, RowChoice? }>      (only words the user changed)
└─ Look
   ├─ Typography
   │  ├─ Fonts        [ FontRef { Id, Path, ContentHash, IsVariable, Axes } ]
   │  ├─ Styles       [ LyricStyle { Id, Name, FontId, Size, Fill, Shadow, AxisFitting, MaxScaleX, ... } ]
   │  └─ RhymeStyles  [ { RhymeGroupId, Colour, HighlightMode: Text|Descenders|Individual, Padding, Visible } ]
   ├─ LyricDisplay
   │  ├─ Tracks            ParamTracks (§5.1)
   │  ├─ WordOverrides     Dictionary<WordId,     WordDisplay>     { StyleId?, OffsetX/Y }
   │  └─ SyllableOverrides Dictionary<SyllableId, SyllableDisplay> { StyleId?, PreStyle?, ActiveStyle?, PostStyle?,
   │                                                                Transition?, OffsetX/Y, GlyphOverrides? }
   │                       (each value is fixed or keyframed; see §5.1)
   └─ DrumDisplay
      ├─ Tracks        ParamTracks (§5.1)
      ├─ Mappings      [ { VoiceId, EffectPresetId, Anchor: ActiveRow|FixedY(y), Lifetime, Randomness } ]
      └─ EffectPresets [ { Id, Kind: Flash|Shockwave|Particles|Shake|..., Params } ]
```

**Units.** `Canvas` is the design size, and an export can render it at any scale (for example, design at 1080p and export at 4K). Vertical lengths such as font size, row spacing and offsets are **fractions of canvas height**, so they look the same at any resolution. Horizontal positions come from the ruler (`beatPx = width / S`). Changing the aspect ratio therefore keeps text the same size and re-flows the rows. A 9:16 canvas has far less width per beat, so you would normally lower S along with it.

**Resolving a property.** The renderer works out each value through a fixed cascade:

`global defaults → global track at t → style preset → word override at t → syllable override at t`

All of this is in one `Resolver` class. Nothing else reads raw overrides.

**Derived vs stored.** Automatic *layout* choices are computed in the compile stage every time and **never written to the model**. These are which row a word sits on and the automatic ruler placement (§6.4). Only the user's own choices are stored: `RowChoice` and placement keyframes. So editing a syllable can reflow the nearby rows automatically. A "Pin layout" command turns the current automatic choices into stored ones for anyone who wants the layout frozen. Automatic *content* is different: analysis results and rhyme suggestions are stored and marked `Auto`, because the user wants to see them on the timeline and adjust them.

### 5.1 What changes over time (and what doesn't)

Not everything is keyframed. There are three kinds of visual property:

| Kind | How it changes over time | Examples |
|---|---|---|
| **Definitions** | Not at all. Editing one changes it everywhere it is used | Fonts, `LyricStyle`s, rhyme colours, effect presets, canvas size |
| **Tracks** (`ParamTrack`) | Keyframes at ticks | The ruler, which style or transition is active, aging fade, drum intensity |
| **Element overrides** | Attached to one word or syllable. Each one is either a fixed value or **its own track** | Offsets, a one-off style, "this syllable turns gold at bar 24" |

To change a definition partway through, a track switches *which* definition is used ("from bar 17, use style *Loud*"). The font inside a style is never keyframed. That keeps styles reusable and the number of tracks small.

**This works for a single syllable as well as globally.** Any element override can be fixed or keyframed:

```csharp
abstract record Overridable<T>;
record Fixed<T>(T Value) : Overridable<T>;
record Tracked<T>(ParamTrack<T> Track, TimeBase Base) : Overridable<T>;  // Base: Song | SyllableOnset
```

- **Song time** puts keys at absolute ticks, for example "at bar 24 this syllable switches to style *Gold*".
- **Syllable time** puts keys relative to the syllable's own onset, for example "one beat after it's sung, switch to *Faded*". These keys move with the syllable when its onset is edited, so they are usually the right choice for per-syllable effects.
- **Phase styles** (`PreStyle`, `ActiveStyle`, `PostStyle`) cover the most common case, "looks different before, during and after it is sung", without any keyframes. They exist per syllable and as global tracks.
- Selecting several syllables and adding a key adds it to all of them, in one undoable command.

**What a per-syllable switch costs.** Switching to a style with a different font or size changes how the text fills the syllable. The compile stage fits the syllable once for each style it will use, and stores the results as *style segments* on its glyph run (§6.1). The evaluate stage picks the segment for the current time, and can cross-fade or morph at the switch. The syllable's **slot** (its position and width on the ruler) never changes, so the row layout around it stays put. A switch that only changes colour or shadow needs no refit at all.

```csharp
record Keyframe<T>(Tick At, T Value, Interp Interp);    // Step | Linear | EaseInOut | ...
record ParamTrack<T>(ImmutableArray<Keyframe<T>> Keys);  // a single key at tick 0 = constant
```

The tracks:

| Track | Value | Interpolation | Read |
|---|---|---|---|
| Ruler `ScreenWidth` S | beats | Step | per row |
| Ruler `LoopWidth` L | beats | Step | per row |
| Ruler `Placement` | 0..1 of width | Step or ease | per frame |
| Ruler `VerticalPosition` | 0..1 of height | Step or ease | per frame |
| Ruler `Subdivisions`, visibility, colour | enum, colour | Step / linear | per frame |
| Lyric `StyleId` | style ref | Step | per row |
| Lyric `SizeScale` | multiplier | Step | per row |
| Lyric `RowSpacing` | fraction of height | Step or ease | per frame |
| Lyric `PreState`, `PostState`, `Transition` | preset ref | Step | per syllable, at its onset |
| Lyric `AgingFade` (rows of history kept, fade curve) | numbers | Linear | per frame |
| Drum `Intensity` (per voice) | 0..1 | Linear | per hit |
| Background colour | colour | Linear | per frame |

**The "read per row" rule matters most.** Global tracks that change *layout* (S, L, style, size) are read once per row, at the row's start, so the whole row is laid out with one set of values. Otherwise one row could contain text fitted at two different beat widths. Properties that only move or recolour things are read every frame and can animate smoothly. When a layout property changes between two rows, the evaluate stage animates the change: the new row eases in and the ruler marks morph.

Per-syllable style switches are the exception to "read per row". They are handled with style segments, as described above. Only animated transitions such as *Stretch* (§6.6) reshape text during playback, and only for the few syllables animating at that moment. Layout itself never changes per frame.

### 5.2 The ruler: geometry

> Superseded in Phase 5 by the placement regime (`Docs/placement algorithm.txt`, Phase 5 notes in §11). Kept for the ideas Phase 8 builds on.

The ruler is the centre of the display. A precise definition:

| Parameter | Meaning | Today's equivalent |
|---|---|---|
| `ScreenWidth` S (beats) | how many beats span the screen width | `BarsPerRow × 4` |
| `LoopWidth` L (beats) | how far back in time each row above is (usually 2 or 4) | `BarLoopExtent × 4` |
| `Placement` (0..1 of width) | the screen x of the row's origin downbeat | crosshair X |
| `Subdivisions` | which ticks to draw (8ths, 16ths, triplets) and their sizes | beat/bar grid lines |
| `VerticalPosition` | where the ruler sits (lower third by default) | crosshair Y |

Each of these is a `ParamTrack`, so the ruler can change across the song. **`ScreenWidth` and `LoopWidth` are only ever set by the user**; the program never writes keyframes for them. `Placement` is the one ruler property the program can choose automatically, wherever the user hasn't set it (§6.4).

Rows are indexed by `k` within a section. Row `k` has an **origin beat** `o_k`, the beat drawn at the placement x:

```
o_0     = first downbeat of the section
o_(k+1) = o_k + L_k                       (L_k, S_k = tracks read at o_k; constant L gives o_k = o_0 + k·L)
x(b, k) = P_k·W + (b − o_k) · W / S_k      (W = canvas width)
visible beats of row k:  [ o_k − P_k·S_k ,  o_k + (1 − P_k)·S_k )
```

`P_k` is the placement while row `k` is the active row, either from the user's keyframes or chosen automatically (§6.4). All visible rows are drawn with the *current* placement, so beats stay lined up vertically across rows. When the placement changes, the whole display slides sideways.

A word from beat `b` to `b+len` can appear on every row whose visible range contains it fully. When S > L there are about `⌊(S − len)/L⌋ + 1` such **candidate rows**. That gives the **"2 viable rows"** behaviour from the spec:

- **Loop mode:** the word is drawn on every candidate row.
- **Simple mode:** the word is drawn only on its `RowChoice`.

One ruler mark at x covers every beat that is equal modulo L. With L = 2 in 4/4, a single mark stands for beats 1 and 3. The ruler labels its marks that way.

`VerseRendererByPosition` already does this (rows move up by `lineHeight` and right by `barWidth`), so its maths carries over. The difference is that it becomes an explicit, testable `RulerGeometry` class instead of being spread through the paint loop.

**Ruler adjustments.** Later lines can land at new positions in the bar. Wherever the user hasn't set a placement, the layout picks one for each row so the active row's lyrics sit well on screen, and it moves the placement as rarely as possible (§6.4).

### 5.3 Aspect-ratio variants

**"Create variant…"** (for example, "New 9:16 variant") makes a **new project** with these contents:

- **Copied:** the whole `Song` (beat grid, sections, lyrics, sounds, alignment, rhymes, drums), the whole `Look`, the fonts, and the audio (copied or referenced).
- **New:** the `Layout`. It gets the new canvas size and a starting ruler with S scaled to the new width and rounded to whole beats. `LoopWidth` keyframes are copied unchanged, and the user can change them for the variant. Pinned row choices and placement keyframes are cleared, because they rarely suit a different shape. The row assigner and automatic placement then give a first layout to adjust.

After that, the two projects are independent. Fixing an onset in one doesn't reach the other. To keep them in step:

- `Meta.VariantOf` records the source project (path + project ID).
- **"Pull changes from source"** copies the source's `Song`, and optionally its `Look`, into the variant and keeps the variant's own `Layout`. Everything is keyed by stable IDs, so the variant's layout still lines up. Pinned rows that point at deleted words are dropped and listed.

---

## 6. Display engine (Layout + Rendering)

The engine has two stages.

- **Compile** is slow and runs only when the model changes. It turns the project into a `CompiledScene`: everything about the display that does *not* depend on the current time.
- **Evaluate** runs every frame. It takes the scene and a time and produces a `FrameDescription`, which a simple painter draws.

```
   Project snapshot (immutable)
            │
   ┌────────▼───────────────────────────┐  background thread; each piece cached (§6.5)
   │ Compile (Wordrum.Layout)           │
   │  1. Timing       ticks → seconds   │
   │  2. Row grid     ruler tracks → rows
   │  3. Shape + fit  words → glyph runs│
   │  4. RowAssigner  words → rows + auto placement
   │  5. Assemble     bands, drum events, scroll curve, time index
   │  → CompiledScene                   │
   └────────┬───────────────────────────┘
            │  swapped in atomically; the preview keeps drawing the old scene until then
   ┌────────▼───────────────────────────┐  every frame
   │ Evaluate (Wordrum.Rendering)       │  pure f(scene, tracks, t)
   │  → FrameDescription                │
   └────────┬───────────────────────────┘
   ┌────────▼───────────────────────────┐
   │ Paint (Skia)                       │  draws the FrameDescription, layer by layer
   └────────────────────────────────────┘
```

### 6.1 What compile produces

```csharp
sealed record CompiledScene(
    SceneTiming   Timing,       // every syllable/hit time in seconds, tempo map already applied
    CompiledRow[] Rows,         // the row grid for the whole song
    GlyphRun[]    Runs,         // every drawn copy of every syllable
    RhymeBand[]   RhymeBands,   // highlight shapes, already merged
    DrumEvent[]   DrumEvents,   // sorted by time
    ScrollCurve   Scroll,       // vertical scroll as a function of time
    TimeIndex     Index,        // lookups: "what is visible at t?"
    LayoutIssue[] Issues);      // words that don't fit, etc.; shown in the editor
```

| Piece | Contents | Why precompute |
|---|---|---|
| `SceneTiming` | Per syllable: `LeadInStart`, `Onset`, `End` in seconds. Per hit: seconds | Evaluate never converts ticks |
| `CompiledRow` | `Index`, `SectionId`, `OriginBeat`, `S`, `L`, `Placement`, `BeatPx`, `StyleId`, `SizeScale`, `BaselineY` (in scroll space), `ActiveFrom`/`ActiveTo` in seconds | The values read per row (§5.1) are fixed here |
| `GlyphRun` | `SyllableId`, `WordId`, `Row`, the slot (`X` and `Width` in canvas units within the row), `RhymeGroupId`, offsets, and one or more **style segments**. Each segment has a time range, a style, a typeface key (font + `wght` + `wdth`), size, `ScaleX`, glyph IDs, glyph positions, clusters (glyph → character), ink bounds and a ready-made `SKTextBlob` | All text work happens once. A loop-mode word has one run per row it appears on. Most runs have a single segment; per-syllable style switches (§5.1) add more |
| `RhymeBand` | Rects per row (one band for `Text`/`Descenders`, one per glyph for `Individual`), colour, the runs it belongs to | Bands fade in with their syllables. This replaces the static rhyme cache |
| `DrumEvent` | `Seconds`, `HitId`, `VoiceId`, velocity, preset, anchor, seed, intensity | Evaluate only does a range lookup |
| `ScrollCurve` | For each row: when it becomes the active row, and the scroll value that puts it in the active position | Seeking anywhere is O(log n) |
| `TimeIndex` | Runs sorted by onset; row active intervals | Finding what is visible is a binary search, not a scan |

A three-minute verse has around 1,500 syllables, so a few thousand runs. The whole scene is a few MB at most.

**What evaluate produces.** A `FrameDescription` is a flat list of draw items in layer order:

- glyph runs, each with its final transform (placement, scroll, offsets, transition scale), colour, alpha and clip (for wipes)
- ruler marks
- rhyme bands with alpha
- drum-effect primitives

It also carries the hit-test regions, keyed by ID. Painting is a plain loop over the list. Each item knows its layer, so a text-only or drums-only export just filters the list.

### 6.2 Text shaping and fitting

- **`TextFitter`** is today's `VerseTextStyler` and `FontTypefaceConfiguration`, ported. It keeps the variable-font axis fitting and the typeface cache.
- **Shaping uses HarfBuzz.** Today's code maps one character to one glyph with `GetGlyphs`. HarfBuzz adds kerning, ligatures and correct handling of combining characters.
- **It shapes the whole word, then splits the result into syllables using the cluster map.** Shaping each syllable on its own would lose the kerning across syllable boundaries. Each syllable is then fitted to its own slot (ScaleX, `wght`/`wdth`) and reshaped at its own axis values. The spacing at each boundary is kept from the whole-word pass.
- **It works per style.** Each `LyricStyle` can turn axis fitting on or off and set its own scale cap. Fonts without variable axes fall back to ScaleX only.
- **Results are cached** by word text, font, style and syllable slot widths. Moving one syllable refits one word, not the whole verse.

### 6.3 The row assigner

> Written for the ruler. Since Phase 5, row choice belongs to the placement regime (`StandardRegime`); a cost-based assigner would be a new regime or replace the standard one's rule.

**The problem.** Each word in *simple* mode goes on exactly one of its candidate rows (§5.2), and those choices decide where the visual lines break. The goal is to:

- break where a listener hears a line end: end rhymes, punctuation, phrase ends and clause starts
- never break inside a tight pair like "the | block"
- keep rows reasonably full and neatly aligned

**Inputs**, per section:

- Words `w_1 … w_n` in time order. Each has a beat span `[b_i, e_i)`, from its first syllable's onset to its last syllable's end.
- The row grid, which gives each word a set of candidate rows `K_i`. Rows only move forward in time, so `K_i` is a contiguous range: usually 1–2 rows, more when S is much larger than L.
- Rhyme groups, phrases and punctuation.
- Manual choices. A pinned `RowChoice` narrows `K_i` to that one row, and the assigner fills in the other words around it.
- Loop-mode words are left out, because they are drawn on every candidate row anyway.

**Constraint.** Row numbers never go backwards: `r_(i+1) ≥ r_i`. Choosing rows is then the same as choosing where the line breaks go.

**Algorithm.** It uses dynamic programming over *segments*, as in Knuth–Plass line breaking. A segment is a run of consecutive words that share a row.

```
best[i][r] = lowest cost of placing w_1..w_i, where w_i is the last word on row r

best[i][r] = min over j < i, r' < r:
                 best[j][r'] + rowCost(w_(j+1)..w_i on row r) + skipCost(r' → r)
             where every word j+1..i has r among its candidate rows
```

Backtracking gives the segments and their rows. A segment can hold at most the words that fit in S beats (about 16), and each `K_i` is tiny, so this is roughly `n × 16 × 4` steps. That takes microseconds, so it can run on every compile.

**`rowCost`** is the sum of the terms below. The weights live in one `RowCostWeights` record so they can be tuned.

| Term | Effect |
|---|---|
| Break after the row's last word | **Reward** if the word ends a phrase (strong), ends a sentence with `. ! ?` (strong), has a comma or dash (medium), or is an **end rhyme** (strong). Also a medium reward if the next word opens a clause: *and, but, so, 'cause, when, if, while, that, who…* |
| Clinging last word | **Penalty** for ending a row on *the, a, my, your, to, of, in, on, with, I'm…* |
| End rhyme not at a row end | **Penalty** when a word that ends a rhyme run sits mid-row even though a break was possible |
| Fill | **Penalty** that grows as the row's span falls below about L beats, plus an extra penalty for a one-word orphan row |
| Edges | **Penalty** for words closer than a margin to the left or right screen edge |
| Consistency | Small **penalty** when a row starts at a very different beat in the loop than the row before it. This keeps left edges looking aligned |
| `skipCost` | **Penalty** for leaving a row empty, unless a rest in the vocals explains it |

**What counts as an "end rhyme".** The word's last stressed syllable belongs to a rhyme group in `Song.Rhymes`, whether suggested by the dictionary or set by hand, and the rhyme run stops there: the next syllable does not continue the same group. A multi-syllable rhyme therefore breaks after its last syllable.

**Example.** S = 8, L = 4 and placement 0, so row `k` shows beats `[4k, 4k+8)`:

```
word   beats      candidate rows
Back   4.0–4.5    0, 1
on     4.5–5.0    0, 1
the    5.0–5.25   0, 1
block  5.5–6.5    0, 1      ← rhymes with "clock" later
with   8.0–8.5    1, 2
the    8.5–8.75   1, 2
same   9.0–9.5    1, 2
old    9.5–10.0   1, 2
crew   10.0–11.0  1, 2      ← phrase end, rhymes with "through"
```

There are two sensible layouts:

- **One row:** the whole phrase on row 1, "Back on the block with the same old crew". This scores better on fill.
- **Break after *block*:** "Back on the block" on row 0, then "with the same old crew" on row 1 or 2. This earns the end-rhyme reward and the reward for *with* starting a clause.

The weights decide between them. If the user disagrees, pinning the row of a single word is enough to flip the result.

**When nothing fits.** A word can be longer than the screen, or have no candidate row because of where the ruler is. The word is then split across rows at a syllable boundary, and a `LayoutIssue` is shown in the editor so the user can adjust S or L there.

### 6.4 Automatic placement

> Written for the ruler's placement. Since Phase 5 the camera of the placement regime does this job (see the Phase 5 notes in §11).

**What it's for.** The spec asks for the ruler to adjust across the song so that the lyric currently animating always displays well on the active row. Lines start at different points in the bar and have different lengths. With one fixed placement, some lines would start too close to the right edge or run off it. Shifting the placement, which slides where the downbeat lands on screen, fixes this without changing the rhythm grid.

**Who controls what:**

| Ruler property | Set by |
|---|---|
| `ScreenWidth` S | User only (keyframes) |
| `LoopWidth` L | User only (keyframes) |
| `Placement` | User keyframes where given; chosen automatically everywhere else |
| `Subdivisions`, `VerticalPosition`, colours | User only |

So the user gives S and L keyframes, adds placement keyframes only where they want a specific position, and the program works out the rest.

**How it's chosen.** Placement is chosen *together with* the row choices, in the same dynamic programme as §6.3. The two depend on each other: placement decides which rows a word can go on, and the rows decide which placement is best. Each row gets a placement `p` from a small set of options, about 10 positions aligned to half beats. The state becomes (word, row, placement):

```
best[i][r][p] = min over j < i, r' < r, p':
                    best[j][r'][p'] + rowCost(w_(j+1)..w_i on row r at placement p)
                                    + skipCost(r' → r) + moveCost(p' → p)
```

- **`rowCost`** is the same as in §6.3, with row `r`'s visible range worked out from `p`. The edge penalty is what pushes the solver towards a placement that keeps the active row's words away from the screen edges.
- **`moveCost`** is zero when the placement stays the same. Otherwise it is a fixed cost plus a cost proportional to the distance. Every slide is visually disruptive, so the placement only moves when that clearly helps, and small moves are preferred.
- **User keyframes win.** A row covered by a user placement keyframe has only that one placement option, the same way a pinned row choice works.
- **Cost.** With about 10 placement options this is still only a few million cheap steps for a whole song, which takes milliseconds. It runs on every compile, along with the row assigner.

**Derived, not stored.** Automatic placements are recalculated on every compile and never written to the model, just like automatic row choices (§5). The timeline shows them on the placement lane as ghost keyframes. Dragging one, or using "Pin layout", turns it into a real keyframe owned by the user.

**What it looks like.** When the next row becomes active with a different placement, the whole display slides sideways with an ease. The ease length is configurable, about one beat by default, and it is timed to finish before that row's first syllable starts its lead-in. Older rows slide too, and a word up there may move partly off-screen, where the aging fade takes care of it.

### 6.5 Caching and invalidation

Each compile piece is cached and keyed by the parts of the model it reads, using the `ChangeScope` from §8:

| Piece | Rebuilt when these change |
|---|---|
| Timing | Tempo map, lyric timing, drum hits |
| Row grid | Ruler, style and size tracks; sections |
| Shaping | Word text, fonts, styles |
| Fitting | Shaping, syllable durations, `BeatPx` |
| Row assignment + auto placement | Fitting, rhymes, phrases, row overrides, ruler tracks |
| Rhyme bands | Glyph runs, rhyme styles |
| Drum events | Drum hits, drum mappings |

Compile runs on a background thread. The preview keeps drawing the previous scene until the new one is ready, so editing during playback doesn't stutter.

### 6.6 Per-frame components

- **Transitions** run over a span the user picks: the lead-in, the syllable's duration, or both.

  ```csharp
  interface ITransition
  {
      // progress runs 0 → 1 across the span. SyllableVisual holds per-glyph alpha, colour and transform
      // (found through the cluster map, §6.2), and transitions can add extra primitives such as rectangles.
      void Apply(ref SyllableVisual v, float progress, in TransitionContext ctx);
  }
  ```

  | Preset | What it does |
  |---|---|
  | Fade | Alpha 0 → 1 |
  | Wipe (karaoke) | A clip edge moves left to right across the syllable |
  | **Stretch** | The syllable starts narrow at its onset and grows over its duration until it reaches its full fitted width. Its left edge stays fixed, so the right edge follows the playhead. With a variable font it widens the `wdth` axis first and scales horizontally only for the rest, which looks better than pure scaling. Options: starting width (0–100 %), easing, and whether the height grows too |
  | **Typewriter** | Characters appear one at a time across the span, timed evenly or in proportion to glyph width. A **cursor rectangle** covers the character currently being typed in. Its colour, alpha, padding and fade are configurable, and it uses the rhyme colour by default. Optionally, a block cursor waits just after the last typed character during gaps |
  | Pop / scale, slide-up, colour fill | As named |

  - `PreState` might be hidden, greyed out, or greyed with a "loose" layout that is not yet snapped to the ruler.
  - `PostState` and `AgingFade` control how old rows fade out as they get older.
  - Stretch reshapes text during playback, but only for the syllables stretching at that moment, and the typeface cache's axis rounding keeps this cheap.
- **Drum effects** implement `IDrumEffect`, and each preset kind is a separate class.
  - Randomness comes from `Random(Hash(project.Seed, hit.Id))`. The same hit therefore always looks the same, in the preview, while scrubbing and in the export.
  - Lifetime is short (about 100–400 ms), as the spec asks.
- **Coordinates.** Everything is laid out in canvas units (§5). The preview and the export scale those to their real pixel size, so what you see in the editor is what you export.

### 6.7 Editor overlays

`FrameDescription` also returns hit-test rectangles keyed by entity ID. The App draws its own overlays on top: selection outlines, onset/length handles on syllables, ruler handles and drum anchors. Hit testing uses those rectangles, so the renderer does not need to know the editor exists. Today `VerseEditorUI` and the renderer are tightly coupled; this removes that.

---

## 7. Analysis (Wordrum.Analysis)

Everything runs locally, with no external AI APIs. Each analyser is a background `Task` that reports progress and supports cancellation. It returns a **proposal**. The App applies the proposal as one undoable command, which replaces `Auto` items and leaves `Manual` ones alone.

| Task | Approach | Difficulty |
|---|---|---|
| **Waveform display** | Min/max peak pyramid at several zoom levels | Easy |
| **Onset envelope** | STFT → spectral flux, split into bands (low/mid/high, plus a vocal band) | Easy |
| **Tempo + beats** | Autocorrelation/comb-filter tempo estimate → dynamic-programming beat tracker (Ellis 2007) → beat markers. The downbeat comes from the low-band (kick) energy pattern, and the user confirms it | Medium |
| **Drum transcription** | Start with band-limited onset picking: kick below about 150 Hz, snare about 150 Hz–2 kHz plus noise, hats above 6 kHz. Better: NMF with fixed per-voice spectral templates, which the user can refine from example hits. New custom voices get templates from example hits the user selects | Medium–Hard |
| **Syllabification** | Syllable count from CMUdict (one per vowel phoneme), with hyphenation patterns (TeX/Hunspell style) to place the split in the spelling. The user corrects splits in the lyric editor | Easy |
| **Pronunciation + rhyme suggestions** | Look up each word in CMUdict to get phonemes and lexical stress. Words it doesn't know (slang) get simple letter-to-sound rules and are flagged for the user to check. A syllable's **rhyme key** is its vowel plus the consonants after it. Syllables whose keys match within a window of a few bars are suggested as a group, and so are syllables whose stressed vowels match (assonance or slant rhymes, which are very common in rap). Consecutive matches form multi-syllable rhymes. Suggestions are `Auto` members, and the user can add, remove, merge or split groups | Medium |
| **Syllable onsets** | Onset detection on the vocal signal → dynamic-programming alignment of the syllable sequence to onset candidates. Alignment is limited to each phrase window the user marked, and grid positions are preferred. Length = gap to the next onset (capped). LeadIn = a default based on tempo | **Hard on a full mix** |
| **Pitch** | f0 contour of the vocal (YIN/pYIN) with voicing confidence. This can suggest vertical offsets, since the spec ties vertical offset to relative pitch | Medium (needs a clean vocal) |

**Risk: syllable alignment on a full mix.** Drums and bass produce strong onsets that are not vocals. A clean vocal fixes this, and a clean drum stem makes drum transcription far more accurate too.

**Plan:** stem import (§7.1). Any external separator works, and stems are always optional. For tracks with no stems, mix-only heuristics remain as the last resort: mid-band onsets with the detected drum hits removed.

### 7.1 Stems

The Project stage accepts an acapella and/or a drum stem next to the mix. Stems from any external separator work, such as UVR, or Demucs run by hand. Each stem is checked for length and offset against the mix, with automatic alignment by cross-correlation in case the separator padded the start. This costs almost nothing and gives the best accuracy.

**A built-in separator is out of scope for now**, but since Phase 7 an installed Demucs can be run from the app (see the Phase 7 notes). If it comes back later, the earlier estimate was medium difficulty: an ONNX export of Demucs (`htdemucs`, which separates drums and vocals in one pass), roughly one to three weeks of work for Windows, and an optional model download of about 80–200 MB. It would slot in as one more analysis step that writes stems to the cache, without changing anything else in this plan.

### 7.2 The analysis cache

The cache holds the **expensive intermediate results** of analysis, so that re-running a detector with a new threshold or opening the project again is instant. Sizes below are for a four-minute song.

| Artifact | Contents | Approx. size | Used by |
|---|---|---|---|
| Waveform peaks | Min/max (+RMS) per channel at 128, 512, 2048 and 8192 samples per bin | 1–2 MB | Waveform lanes at any zoom |
| Mel spectrogram | 128 mel bands, ~11.6 ms hop (512 samples at 44.1 kHz), float16 | ~5 MB | Optional spectrogram lane; drum NMF; re-running detectors without another STFT |
| Onset envelopes | Spectral flux for the full band, low, mid, high and vocal bands | ~0.5 MB | Beat tracker; drum and syllable detectors |
| Onset candidates | Peak-picked onsets per band: time and strength | Small | Instant re-thresholding when the user moves a sensitivity slider |
| Tempo analysis | Tempogram; ranked tempo candidates, including half and double tempo; raw beat times with confidence; downbeat phase scores | Small | "Try half/double tempo" and moving the downbeat without re-analysing |
| Drum activations | Per-voice NMF activation curves; raw hits with confidence, before quantisation | ~1 MB | Re-detecting with new thresholds or templates; confidence shading in the drum grid |
| Pitch track | Vocal f0 contour + voicing confidence | Small | Vertical offset suggestions |
| Alignment candidates | Per syllable: ranked onset candidates with scores | Small | Jumping a syllable to its next-best onset with one click |
| Shaped glyphs (optional) | Per word and font hash: glyph IDs, advances, clusters | Small | Faster project open (§6.2) |

Rules:

- **Every artifact is keyed by what it was computed from**: the content hash of its inputs (audio or stem), a hash of its parameters, and the algorithm version. When anything changes, the old entry simply stops matching and is cleaned up later. Nothing has to be invalidated by hand.
- **The cache never holds a user decision.** Accepted proposals live in `project.json`. Deleting the cache folder costs only recomputation time.
- **Decoded audio is not cached.** FFmpeg decodes a four-minute mp3 in about a second.
- **Format:** one file per entry in `cache/`, named by its key (`artifact-inputs-params-vVersion.bin`), so no manifest is needed. Wordrum's own artifacts are a short header (magic, format version, counts), a few doubles, then little-endian float arrays (`CacheBlob`); the speech model's output is PyTorch's own file, which the script saves and loads. Reading an entry marks it used, and past 512 MB the least recently used go. A project with no folder (a Transcriber verse opened read-only) gets a cache in memory for the session (64 MB). Anything unreadable is a miss, never an error.
- The cache is left out when a project is zipped for sharing, unless the user asks to include it.

---

## 8. App (Wordrum.App)

### Shell and workflow

The app is a single window with a stage selector, either a left rail or tabs. The stages follow the workflow but can be visited in any order:

| Stage | Purpose | Main surface |
|---|---|---|
| **Project** | New/open project, import mp3 (+ optional vocal/drum stems), import lyrics text, create variant (§5.3) | Forms |
| **Beat grid** | Run beat tracking, drag beat markers, set downbeat/time signature, mark verse sections | Timeline: waveform lane + beat lane + section lane |
| **Lyrics** | Edit text, syllable splits, phrase boundaries, syllable sounds (onset/nucleus/coda/stress) | Text editor with syllable chips and phoneme chips, plus a phrase list |
| **Alignment** | Run onset alignment, then drag syllable onset/length/lead-in | Timeline: waveform + syllable lane |
| **Drums** | DAW-style grid: per-voice lanes, quantise mode + swing, add/remove voices and hits | Timeline: waveform + drum lanes (piano-roll grid) |
| **Verse editor** | The main design screen (below) | Display preview + inspector + scrubber |
| **Export** | Range, resolution, fps, layers, output path, progress | Forms + progress |

### One shared timeline control

The Beat grid, Alignment, Drums and Verse editor scrubber stages are all *time-on-x with lanes*. Build **one** `TimelineView` control:

- shared zoom, scroll and playhead, with the beat grid behind
- pluggable `ITimelineLane` implementations: `WaveformLane`, `BeatMarkerLane`, `SectionLane`, `SyllableLane`, `DrumLane`, `KeyframeLane` (for visualisation parameter tracks)
- snapping driven by the current `QuantizeGrid`

Writing it once instead of four times is probably the biggest saving in the UI work.

### Verse editor layout (from the spec)

```
┌──────────────┬───────────────────────────────────────────┐
│ Mode: [Lyrics│ Drums │ Ruler │ General]                  │
│──────────────│                                           │
│ Inspector    │        Verse display preview              │
│ (context-    │        + editor overlays for the mode     │
│  sensitive   │                                           │
│  to mode and │                                           │
│  selection)  │                                           │
├──────────────┴───────────────────────────────────────────┤
│ Transport ▶ ■  |  TimelineView: waveform, keyframe lanes, playhead │
└──────────────────────────────────────────────────────────┘
```

- **Lyrics mode.** Select syllables or words on the preview. Drag to change onset and length. Split or merge syllables. The inspector sets rhyme group, style, transition, row mode and row choice.
- **Drums mode.** Select a voice to edit its effect preset, anchor and randomness. A button opens the Drums stage.
- **Ruler mode.** Drag the placement, loop width and screen width handles. Each change creates a keyframe at the playhead.
- **General.** Background, default fonts and sizes, typography defaults.

### Playback

A `Transport` service owns the play/pause/seek state. **The audio clock is the master.** The preview calls `TopLevel.RequestAnimationFrame` and reads `Transport.CurrentSeconds` each frame, and the renderer evaluates at that time. Scrubbing just sets the time.

### State, commands, undo

```
ProjectSession
  Current: Project                       (immutable snapshot)
  Execute(IEditCommand cmd)              → new snapshot, push undo, raise Changed(ChangeScope)
  Undo() / Redo()
  ChangeScope: TempoMap | Lyrics | Drums | Visualisation.Ruler | ...   (lets caches invalidate only what is needed)
```

View models read from `ProjectSession.Current` and call `Execute`. Commands are small and named (`MoveSyllableOnset`, `SetRowChoice`, `AddRulerKeyframe`, `ApplyAnalysisProposal`, …). That makes the undo menu readable ("Undo Move Onset") and keeps every edit easy to find.

### Persistence

A `.wordrum` project is a folder, or optionally a zip:

```
MySong.wordrum/
  project.json          versioned schema (SchemaVersion + migrations)
  audio/                copied source audio + stems (or references, user choice)
  cache/                analysis cache (§7.2; safe to delete)
```

---

## 9. Export (Wordrum.Export)

1. Create an offscreen `SKSurface` at the output resolution.
2. For frame n, set `t = rangeStart + n / fps`, then evaluate and paint. This calls the same Rendering code as the preview.
3. Pipe raw BGRA frames to the stdin of `ffmpeg -f rawvideo …`, and mux the audio for the range.

**Size and frame rate.** Any width × height. The canvas (§5) sets the aspect ratio, and the export picks a resolution at that aspect. Presets are 1920×1080 (16:9) and 1080×1920 (9:16). The frame rate is 30 or 60 fps.

**Range.** One section, several sections, or a custom range on the timeline.

**Layers:** text only, drums only, or both, as the spec asks.

| Format | Alpha | Notes |
|---|---|---|
| **ProRes 4444 `.mov`** (default) | Yes | Imports into every editor. Files are large, roughly 2–3 GB per minute at 1080p30 |
| **H.264 mp4 on a background colour** (option) | No | The user picks the colour: black for Add/Screen blending, or a key colour such as green for chroma keying. Files are small |

The audio is muxed into either format unless the user switches it off, which is useful for layer exports headed to an editor that already has the track.

The steps above describe the desktop path. **The web version exports H.264 mp4 only**, through WebCodecs: the combined video, plus the text-only and drums-only layers on a background colour. ProRes is desktop-only (§2.1).

---

## 10. What happens to the current code

### Keep (port into the new structure)

| Current | Becomes | Notes |
|---|---|---|
| `FontTypefaceConfiguration` | `Layout/Text/VariableFontFitter` | Axis-fitting curve and typeface cache kept almost unchanged |
| `VerseTextStyler` (fitting core) | `Layout/Text/TextFitter` | Word-group fitting kept; push/FULL tag logic replaced (below) |
| `VerseRendererByPosition` maths | `Layout/Ruler/RulerGeometry` | The row-loop/upshift geometry is the ruler, made explicit and testable |
| `VerseRhymePainter` vertical modes | `Rendering/RhymeHighlightPainter` | Logic kept; the static cache is dropped (the compile stage caches instead) |
| `VerseCanvas` Skia-lease draw op | `App/Controls/DisplayPreview` | Same `ICustomDrawOperation` pattern, now driven by `RequestAnimationFrame` |
| `Diagnostics/DebugOutput` + Debug tab | `App/Diagnostics` | As is |
| `VerseJsonParse` | `Core/Import/LegacyJsonImporter` | **Temporarily**, so existing verse files can drive the new renderer before analysis exists. Delete once alignment works |
| `Resources/Fonts/RobotoVariable.ttf` | Default font | |

### Remove

| Current | Why | Replaced by |
|---|---|---|
| `Syllable` / `VerseStream` (tags as `(string, float)` tuples) | Untyped, indexed by position, no word/phrase level | Typed `Song.Lyrics` with stable IDs |
| Tag vocabulary `R`, `G`, `PL`/`PR`, `PNL`, `FULL`, `S`, `MUTE`, `ADLIB` | Stringly typed | `R` → membership in `Song.Rhymes`; `G` → word-level fitting; `PL`/`PR` → `OffsetX` (microtiming); `FULL` → `LyricStyle.MaxScaleX`; the rest dropped or made real fields if needed |
| `VerseTextParse` tagged DSL + `MergeVerses` | Timing typed into text is replaced by audio alignment; text matching is replaced by IDs | Lyrics stage + Alignment stage. The `-`/space convention can live on as the syllable-split syntax in the lyric editor |
| `VerseDocument`, `VerseRenderState` | Ad-hoc shared hub with events and in-place mutation | `ProjectSession` |
| `VerseRenderSettings` (flat global settings) | Can't change over time or per element | `Visualisation` + `ParamTrack`s |
| `VerseRenderer` hierarchy + `VerseRendererSimple` ("byRows") | Two layout modes in a class hierarchy; byRows is the S = L special case of the ruler | Compile/evaluate pipeline |
| `VerseEditorUI` | Changes the model directly; mixes hover animation, hit testing and editing | Mode-specific overlay handlers that issue commands |
| `stress` typeface mode / `IsStressed` | Stress was a manual flag | Stress from the syllable's sound (dictionary, or `SoundOverride.Stress` when wrong); a "stressed" `LyricStyle` can use it |
| `SyllableLimit`, crosshair-as-playhead | Debug stand-ins for time | `Transport` time |
| `VerseDisplayViewModel` | One VM with every setting | Per-stage VMs + inspector VMs |
| `Mvvm/ViewModelBase` | Hand-written | CommunityToolkit.Mvvm |
| `Docs/plan.txt`, `Docs/drrum.txt` | Superseded / empty | This document |

---

## 11. Phased roadmap

Each phase ends with something that runs.

**Phase 0 notes (done 2026-11-15).**
- `Wordrum.Analysis`, `Wordrum.Layout` and `Wordrum.Rendering` are created in the phases that first need them, rather than as empty projects now.
- The platform interfaces exist now. Their Windows implementations arrive with the features that use them: audio and the background runner in Phase 1, the video encoder in Phase 3. `FolderProjectStorage` is the exception, because save/load was part of Phase 0.
- The old verse display still runs from `Wordrum.App/Legacy` until Phase 2 replaces it.

**Phase 1 notes (done 2026-11-16).**
- Windows decodes with **Media Foundation** (through NAudio) instead of FFmpeg. It handles mp3, m4a, wav and flac with no extra binary. FFmpeg arrives in Phase 3 for export; `IAudioDecoder` keeps the swap local to the Windows head.
- The peak pyramid is rebuilt when a project opens (a few milliseconds per song). Saving it in the analysis cache waits for Phase 7, when there are expensive artifacts worth caching.
- Regenerating the beat grid renumbers the beats. (Since Phase 3, every grid edit moves ticks so verses keep their audio times; see §3.)
- `Wordrum.App.Tests` drives the workspace and view models through a fake platform, with no window or audio device. The order puts the **primary output (the display) early**, so the risky parts — the visual design and the layout maths — are proven before the analysis work.

**Phase 2 notes (done 2026-11-25).**
- **Verses come from Transcriber files.** *Open verse…* opens a `.json` saved by the Transcriber as an unsaved project: `timing` ([first beat s, final beat s, beats between]) gives a 4/4 beat section; `notes` give syllables (rests skipped) and their colours give rhyme groups; `groupings` add multi-syllable rhyme groups by name; `syllables` give the lines. Word boundaries come from the lyrics `.txt` (matched by spelling, so a verse that starts part-way through the text is found); without it each syllable is a word. Audio is `paths[1]`, or the same file name next to the JSON when the saved path has moved. *Save* turns it into a `.wordrum` package with the audio copied in. Slide, muted and ad-lib flags are dropped for now. This replaces the old verse display, which is deleted.
- **Row choice v1**: a word goes on the row whose loop holds its first syllable; the next word of the same line stays there while it fits, unless punctuation ends the line. Pinned rows and loop mode already work. The cost-based assigner is still Phase 8.
- **Shaping** uses HarfBuzzSharp 8.3.1.1 directly (the version Avalonia 11.3 uses) rather than SkiaSharp.HarfBuzz 4.x, which needs HarfBuzz 14. HarfBuzz shapes at the default axes; advances at the fitted axes come from Skia, with HarfBuzz's kerning carried over. Each syllable is shaped on its own, since every syllable sits in its own slot on the ruler.
- **Display settings are song-wide values** for now (`Visualisation.Look.LyricDisplay`, the first `LyricStyle`, constant ruler tracks), edited in the Lyrics, Ruler and Background inspectors. Keyframes arrive in Phase 5. Transitions: Cut, Fade, Wipe, Pop.
- **Browser head**: `MainWindow` became `MainView` so the browser can show it as a single view. Web Audio decodes and plays (no metronome yet); compile runs inline on the UI thread. *Open verse* takes the JSON with its audio and lyrics picked together, or a link: `?verse=…&audio=…&lyrics=…`. Project packages aren't available in the browser yet. Smoke-tested in headless Chrome: a verse plays in sync.

**Phase 3 notes (done 2026-11-25).**
- **FFmpeg is found, not bundled.** Search order: a path chosen with *Locate FFmpeg…* (remembered in `%APPDATA%\Wordrum\settings.json`), next to `Wordrum.exe`, PATH, winget's package folder, `C:\ffmpeg\bin`. Install with `winget install Gyan.FFmpeg`.
- `FrameExporter` (Export) renders frame n at `start + n / fps` offscreen with the preview's evaluate/paint code and pipes BGRA to `FfmpegVideoEncoder` (Desktop): H.264 `.mp4` (CRF 18, AAC) or ProRes 4444 `.mov` (PCM). The range's audio goes through a temporary WAV. The video lasts a whole number of frames. Cancelling or failing deletes the partial file.
- The Export page offers each verse or the whole song as the range (start/end editable), 720p–4K at the canvas's aspect, 30/60 fps, audio and ruler lines on or off. Exporting the same range twice gives bit-identical frames (tested). A 37 s verse at 1080p30 exports at about 4× real time.
- Not yet: export in the browser (WebCodecs). Text-only and drums-only layers came in Phase 6.
- **Beat grid edits keep verses in place** (`TempoRemap`, §3): adding, resizing or deleting a beat section moves every tick so verses in other sections keep their audio times. Sections can now be inserted before existing ones. The "lead-in and duration" transition span was removed (schema 4 migrates it to lead-in).

**Phase 4 notes (done 2026-11-25).**
- **Rhythm first, as in the Transcriber.** `Song.Rhythm` is a list of notes (start, length, rest, slide). The lyrics' syllables are poured into the sung notes in order, so the rhythm is built by subdividing bars (2–9 split evenly, 1 merges, 0/R makes a rest) and the words follow. Older projects get a rhythm built from their syllable timing on the first edit. Transcriber files keep their rests and slide. By default every bar of a verse that has no notes is one sung note (`RhythmCommands.Effective`), so lyrics pour straight into new or lengthened verses; notes can't be deleted (make them rests, or merge and re-split). Buttons above the grid jump to each verse's start.
- **Slide** (off-grid timing) is stored per note in ticks, a fraction of a beat, so it follows tempo changes; it is edited in ms (arrow keys 1 ms, Shift 10 ms), with interpolate / copy previous / reset, and a Syllables timeline lane that drags slide against the audio is built but hidden for now (`TimelinePanel.ShowSyllableLane`). The Syllables page has no timeline; every other page's timeline scrolls vertically (Shift + wheel) when its lanes don't fit. A syllable is lit at its sung time (grid + slide) but laid out on the grid. Showing slide on the ruler (the Transcriber's View mode) is left for Phase 5.
- **CMUdict came forward from Phase 7** (`Wordrum.Analysis`, 0.9 MB compressed, BSD licence). The lyrics are typed as text (one line per phrase, '-' joins syllables). New words are split automatically and every syllable gets a sound (onset, nucleus, coda, stress). Unknown words go through rap-spelling normalisation (goin' → going sung with -in, tha → the, plurals and possessives), then a spelling-based guess that is flagged under "To check". Splitting matches the user's own Transcriber splits for 98% of words in syllable count (86% exactly); the exact boundary inside a word is a display choice the user can change.
- **Fixes are made once.** Changing a word's split in the text, or its sound with "Whole word", records it in the song's word list (`Song.WordList`) and applies it to every occurrence; "Also add to my shared word list" or "Share word" puts it in the user's list for all songs (`%APPDATA%\Wordrum\wordlist.json` on desktop). "This syllable" changes one occurrence only (`SoundOverride`), e.g. a bent vowel.
- **Stems**: vocal and drum stems are imported in Project settings, copied into the package, lined up with the mix automatically (onset-envelope cross-correlation, to 1 ms) and shown as waveform lanes; the offset can be nudged by hand.
- Not yet: lead-in editing on the lane (the global lead-in setting still applies), and automatic alignment (Phase 7).

**Phase 5 notes (done 2026-11-28).**
- **The ruler was replaced by a placement regime** (`Docs/placement algorithm.txt`; `Wordrum.Layout/Placement`). A regime decides where things go and how the camera moves; the scene compiler gathers words and timing, asks the regime, then fits text, styles and rhyme bands. There is one regime, **Standard**: a grid with x in beats and y in rows, (0, 0) at each section's first downbeat. Rows come from a list of layouts (width, shift, repeat; the last repeats), and widths and shifts may be fractions of a beat: row k+1 starts `shift` beats left of where row k ended. The camera is a width plus left and right padding (in beats), as many rows tall as fit the screen, with the active row at a set height. It follows the rows alone, never the lyrics: it scrolls down to each row a lead-in before its first beat, and moves sideways only when a row's beat would leave its width. Row choice (pins win, phrases stay together, punctuation ends a line) is the Phase 2 rule moved into the regime; a pinned word no longer pushes later words onto its row. Simple/Loop is one setting for the whole regime; loop copies go on every row of the section where the camera shows the word while that row is on screen, including after sideways moves. The Ruler page is now the Placement page. §5.2, §6.3 and §6.4 describe the old ruler and are kept for Phase 8's ideas.
- **Beat lines and the beat ruler.** Beat lines are drawn behind the text at each beat of the row the ruler is reading, within the camera's width (not its padding), bolder on each bar's downbeat; colours and thicknesses are placement settings. The beat ruler is a strip along the bottom (from the "Music ruler FINAL" designs): half-beat ticks, beats numbered by their place in the bar (the downbeat as 1, or the bar's number), the row's syllables as ticks rising from the bottom (stressed ones twice as tall) and a playhead. It moves to the next row only as that row's first syllable starts entering. Its colours, size and margins are placement settings.
- **Styles and fonts.** Named styles (font, size, colour, weight, axis fitting) with a base style; a style for stressed syllables; a style per selected syllable. Fonts are installed families (the font menu shows each name in its own font) or font files, which are copied into the package's `fonts/` folder (on pick, or on the next save for files elsewhere on disk). Variants copy fonts with the audio.
- **Selection and handles.** Click, Shift+click and double-click select syllables and words on the display. The Selection panel pins rows (Up/Down buttons and arrow keys, which may move words to rows that are off screen), splits and merges notes, sets a syllable's style and its rhyme group. Dragging a selected syllable's edges moves its note's start and end (quarter and triplet snapping, Shift for 1/48 beat). Rhyme groups are created, coloured and edited by hand, with one song-wide highlight padding.
- **Transition and lead-in per selection.** The Selection panel gives selected syllables their own transition (`SyllableDisplay.Transition`) and lead-in (`Syllable.LeadIn`), each defaulting to the song's Entrance settings.
- **Stress.** The Syllables page has a Stressed toggle (S) for the selected notes, stored as each syllable's own correction; stressed notes have an amber bar in the rhythm grid.
- **Show slide** draws syllables where they're sung (grid + slide) rather than on the grid; rows are still chosen from the grid. **Stretch** and **Typewriter** transitions were added in Phase 4.
- **Variants**: *Create variant* makes a new package for another canvas shape (camera width scaled, row layouts kept, pins cleared) linked to its source; *Pull changes* copies the source's song (and optionally its look) in as one undoable change.
- **Full screen** hides everything but the top bar (Esc to leave).
- **Switched off for now** (`Wordrum.Core.Features`; code, model and tests kept, the hidden controls marked in the XAML): keyframes (every setting is one value for the whole song; the timeline keyframe lane was removed with the ruler) and phase styles (entering / sung / after styles; a syllable keeps one style). Per-syllable keyframes were not built.
- **Persistence.** Schema 6 turns the ruler into the standard regime (its starting values become one row layout, the camera and padding; later keys are dropped) and moves the row mode from words to the regime; schema 7 splits the padding into left and right. The model's properties are `{ get; set; }`, not `init`: the source-generated reader set missing `init` properties to zero, so settings added after a file was saved came back as 0 or null.
- Not yet: rhyme highlights sized for a syllable's other looks (moot while phase styles are off), and the proposals in §12, Future additions.

**Phase 6 notes (in progress, 2026-11-28).**
- **Drums page.** The kit (kick, snare and hi-hat to start; custom voices added freely), one lane per voice on the timeline, a quantise grid with swing, and hits added, selected, moved, quantised and deleted. Dragging across empty lane space selects every hit in that time range on all voices. *Repeat* copies the selected hits' whole bars left or right N times, each copy clearing its target bars first; Ctrl+C / Ctrl+V paste at the start of the grid step the playhead is in. The page shows a short seekable mix strip instead of the full waveforms, and the space below the kit scrubs too. Velocity is stored and drawn but has no editor yet (Phase 7's detection fills it in).
- **Drum overlay** (`VisualLook.DrumOverlay`; replaced the first try, short splash effects, which wasn't what was wanted). The drum transcript is drawn into the lyrics as the song plays, after the user's sketch (the *Drum Overlays* design canvas, "DRUM OVERLAY ANIMATED"). Every hit is a small symbol at its beat on the row of words holding that beat, at its voice's height against the words, moving with the row as the display scrolls. Symbols: dot, square, diamond, star or line, filled or outlined, optionally inverting what's behind them (a difference blend). Defaults follow the sketch: the kick a solid square below the words, the snare an open diamond above them, the hi-hat a small inverted white dot through them; other voices a star, each further down. Sizes, heights and in velocities are in text sizes (the lyrics' base font size), so the overlay keeps its place against the words. Animation: it appears as its hit plays (fading in over 50 ms and swelling by its *pop*, settling over 160 ms), comes in moving at its *in velocity* (vertical by default: rising into place) and slows to a stop over its *in time*, holds, then fades over the last quarter of its *lifetime* (4 beats by default). Velocity dims softer hits. Edited on the Drum overlay page (the Verse editor's Drums mode); *Same for all voices* copies the animation, keeping each voice's symbol and place. Drawn over the text and under the beat ruler. At the default row spacing (0.09 of the height, about 1.1 text sizes) there's little room above and below the words; the sketch has about 3.
- **The drum hit animation designs** (Figma: *Wordrum – Drum Hit Animations (test)*) are the defaults. Snare: a white eight-pointed cog with a hole near the top of the words; kick: a white dot on the baseline; both invert what's behind them (a difference blend, glow included), glow softly (35%, about 0.04 text sizes) and are slightly blurred. Hi-hat: a thin rounded tick at 65% opacity in the colour of the word being sung (its rhyme colour, else its text colour), with a faint glow. They pop in (from 15% to past full size, a dip under, settled in about 0.2 s), the snare also spinning in from −25°, slide in from the lower left, and leave with their row (fading over 0.2 s as the next row starts). Each of these is a per-voice setting: word colour, opacity, glow and its size, blur, spin, leave with the row, and the cog shape.
- **Grid ruler** (`BeatRulerSettings.Look`, the default; the strip is still there). Faded lines at every beat, 8th and 16th of the active row (finer ones dropped when they'd be under 6 px apart), stretched up behind the words and fading out at both ends, the downbeat's longest and brightest; beat numbers below the words (the downbeat in the accent colour); and a mark under each syllable as it's sung, springing up and sliding in: ticks (stressed tall and light, the rest short and grey), diamonds (stressed ones glow) or none. Measured in text sizes; it replaces the beat lines.
- **Rhymes as blocks or coloured words** (`LyricDisplay.RhymeLook`): a block of the rhyme's colour behind the words, as before, or the words themselves in it.
- **Which row a symbol shows on.** By default, of the rows holding its beat, the one being sung when it plays (else the active row). In Drum overlay mode the user clicks symbols on the display (Shift+click for more) and moves them to the row before or after (*Move right* / *Move left*, or the arrow keys), where the beat shows further right or left. A move applies to the selected symbols, or to the same hit (same voice, same place in its row) in every row, or in this and later rows. Moves are stored per hit in `VisualLayout.DrumRows`, as rows relative to the default.
- **Layer export.** Lyrics and drums, lyrics only, or drums only; with ProRes the background can be left clear (on by default for a single layer), otherwise it's the canvas colour.
- No schema change: `drumOverlay` is a new property with defaults, so older files open unchanged.

**Phase 7 notes (in progress, started 2026-11-28).** Phase 7 started from Phase 5 while Phase 6 (drums) went on in its own branch; Phase 6 was merged in on 2026-12-02.
- **Beat detection** (`Wordrum.Analysis/Dsp`, `/Beats`). Onset envelopes: an STFT (own radix-2 FFT, ~46 ms window, 11.6 ms hop) → log-magnitude spectral flux in four bands (full, low < 150 Hz, mid 150 Hz–2 kHz, high > 6 kHz), with a one-second running mean removed. Tempo: autocorrelation weighted by a log-normal prior at 120 BPM, one octave wide, giving ranked candidates that always include half and double time. Beats: Ellis's dynamic-programming tracker (tightness 100). Grid: runs of beats on one steady line (35 ms tolerance; every beat is numbered by where it falls on the line, so a missed or doubled beat doesn't break a run) become beat sections from a least-squares fit; the first section reaches back to 0 s and the last one to the end of the audio in whole bars. Downbeat: the beat of the bar with the strongest low-band (kick) onsets. Against the user's 41 Transcriber verses this beat every mix of kick and snare cues; it is right in 20 of them and lands on beat 3 in most of the rest.
- **Results on those 41 verses**: tempo within 0.5% in 36 (ignoring half/double), beats lined up in 32–33. The prior picks the double tempo for trap beats the user counts in half time (~65 BPM), so *Half time* is one click.
- **Applied as a proposal.** *Detect beats* (Beat map page) analyses the drum stem when there is one (corrected by its offset), otherwise the mix, and applies the result straight away as one undoable edit (`TempoMapCommands.ApplyDetected`). By default the detected grid replaces everything; with "Keep my sections" on, manual sections stay and detected sections are cut around them in whole bars. Half time, Double time, other candidate tempos, and moving the downbeat one beat earlier or later each re-run the cheap part from the kept analysis. Editing a section in the inspector makes it manual. The placeholder 120 BPM grid made on audio import is automatic, so detection replaces it. Section cards show "(auto)".
- **Rhyme suggestions** (`Wordrum.Analysis/Language/RhymeSuggester`; *Suggest rhymes* in the Visualise page's Rhymes panel). They follow how the user colours rhymes in the Transcriber, which is by vowel: each verse's stressed syllables join the group of their vowel when another syllable with that vowel is sung within two bars and they sound alike enough: within a bar, or the same coda class (nasal, stop, fricative…), or both at line ends, or both starting a two-syllable rhyme. The syllables after a two-syllable rhyme (dia-*mond*, is-*land*) get a group of their own. Function words (I, the, like) and repeats of the same word (a hook) never make a rhyme. Against the user's 48 coloured verses: 69% of suggested syllables are ones the user marked, and 70% of the user's are found. Suggestions are automatic members (`VerseCommands.ApplyRhymeSuggestions`, one undoable edit): re-running replaces them and reuses their groups' colours; manual members stay, and a suggestion overlapping a user's group adds to it. *Clear suggested* removes them. Not yet: remembering "Not a rhyme" on a suggested syllable, so re-running doesn't bring it back.
- **Importer fix**: a file's "no rhyme" colour is found by chroma, not HSV saturation, so a near-black default (`#080c11`) is no longer imported as one big rhyme group.
- **Stem separation with Demucs** (desktop only; `IStemSeparator`, `DemucsStemSeparator`). Like FFmpeg, it is found, not bundled: a remembered path (*Locate Demucs…*, `demucs.exe` or the `python.exe` that has it), Wordrum's own environment `%LOCALAPPDATA%\Wordrum\demucs` (the recommended install: `python -m venv` there, then `pip install demucs soundfile`; it must be a python.org Python, since the Microsoft Store one silently redirects AppData writes into its sandbox), PATH, then Python installs (`Scripts\demucs.exe` or the package in site-packages, run as `python -m demucs`). On the dev machine: Demucs 4.1.0, CPU PyTorch 2.6 (torchaudio after 2.8 changes saving, which Demucs relies on), 1.4 GB. *Separate with Demucs* (Project page, Stems) writes the mix *as Wordrum decoded it* to a WAV, runs `htdemucs` on it, reads its progress bar, and imports vocals and drums through the normal stem import with offset 0: the stems are sample-aligned by construction (decoders differ in how much mp3 padding they drop, so separating the mp3 itself could be tens of ms out). Speed on an i5-1335U running on battery (capped at 1.3 GHz): 0.35–0.36× real time (a 3:23 song in 9.5 min). `-j 4` (parallel jobs) looked faster on a short clip but was no faster on a whole song and stops Demucs's progress bar, so it isn't used. Desktop settings are now one shared file, so remembering one tool keeps the other.
- **Verses only** (on by default; a checkbox under *Separate with Demucs*): only the verses marked on the Beat map, each with a second either side, go to the separator, joined into one clip with a second of silence between them (`AudioExcerpt` in Wordrum.Audio). The separated pieces are put back at their times in stems as long as the song and silent elsewhere, so offsets stay 0. With no verses marked, the whole song is separated. On Nas "It Ain't Hard to Tell" (one 37 s verse) it took 3 min instead of 9.5, on battery.
- **Beat analysis timing** (on battery): decoding an mp3 about 3 s, the analysis (STFT, onsets, tempo) 4.6–5.8 s for a 3.5-minute song, tracking and fitting 0.01–0.1 s. A GPU wouldn't help much; spreading the STFT over cores or a faster FFT would.
- **Beats from a drum stem aren't always better.** On Nas "It Ain't Hard to Tell" the mix and the Demucs drum stem both gave a perfect grid. On Kendrick "good kid" the drum stem locked to 117 BPM (4:3 of the true 88, a triplet feel in the kick and snare as well as the hats; estimating tempo from the low and mid bands alone didn't change it), while the mix gave 88. 88 is offered under *Other tempos*. Worth revisiting: try both sources and keep the steadier grid.
- **Stem aligner rewritten** (`StemAligner`): waveform cross-correlation (FFT at ~4 kHz over the first minute, then sample-exact at the full rate), since a stem is part of the mix. The onset-envelope version was right for drums but 56 ms out for a Demucs vocal; the new one gets vocals, drums, bass and other exactly, and finds padding of +123.4 ms and −56.7 ms added to a real vocal stem. Loading an ONNX model in-process (MDX-Net for vocals, an exported Demucs for drums) can come later behind the same interface.
- **Syllable alignment (in progress)** by forced alignment, not onset matching. Matching syllables to vocal onsets in order (dynamic programming with grid and line priors) failed against the user's verses: with no idea which onset is which syllable, one slip shifts every later syllable (median errors of a second or more, even with the verse boundaries given). Forced alignment with a speech model fixes that: `Scripts\align_syllables.py` (shipped with the desktop app, run by `DesktopVocalAligner` with the Demucs environment's Python) aligns the verse's letters with torchaudio's wav2vec2 English model (`WAV2VEC2_ASR_BASE_960H`, downloaded on first use, ~360 MB) and `forced_align`; each syllable starts at its first letter. On Demucs vocal stems of 15 of the user's verses: median error 38 ms, 61.5% within 50 ms, 89% within 100 ms. Three verses were a steady +70–76 ms off for every syllable, from the hand timing (two verses of the same song differ by 50 ms), so the true accuracy is better. A constant bias correction and snapping to the grid both made it worse, so the raw times are used. *Align to vocal* (Syllables page) aligns the verse at the playhead against the vocal stem (or the mix) and rewrites its rhythm (`RhythmCommands.AlignVerse`, one undoable edit): each note on the nearest sixteenth or triplet, its slide set to the found time, notes lasting to the next (at most a beat) with rests in longer gaps. The window starts two beats before bar 1: starting it a quarter beat before was no better (slightly worse on four of 15 verses). On 19 verses the median error is 33 ms, 66% within 50 ms, 90% within 100 ms.
- **Which lines a verse sings.** The aligner is offered lyrics lines and candidate first and last lines, and every pair is scored by how likely its alignment is (`VerseAlignmentPlan` builds the request). The verse's first line is the one after the syllables earlier verses hold; up to two lines before it are offered as context, so vocals just before the verse can go on them (their syllables aren't timed). A verse still on its starting rhythm (a note per bar) searches for its last line (up to two lines per bar, plus four) and takes that many syllables, and later verses' syllables move along; a verse with a written rhythm keeps its syllables. The raw score always prefers fewer lines (every letter costs probability even when sung: about 1 per letter for a sung line, about 17 for a line that isn't there), so each letter earns a reward of 1.5 when comparing. Before any reward, 13 of 20 verses chose exactly the right last line given four either side (four went too short, two a line too long); tuned on the saved scores of 27 verses, rewards of 1–1.5 got it right in 21–22, 4 in 19 (too long in 8, which pushed their first syllables early). One CTC Viterbi pass per candidate first line scores every last line at once (`PrefixViterbi`, checked against torchaudio's `forced_align`: same scores to 0.001 and the same paths), instead of one alignment per pair. Trying candidate start times (the audio before counted as silence) didn't stop early first syllables. What did: the per-letter reward lets the line before the verse be chosen as context, so a hook's last line goes there (Big Pun V2's first syllables went from 2.9 s early to about 0.2 s). How far before bar 1 to look, on 27 verses (stems extended back two bars): 2 beats everywhere had 8 verses whose first five syllables averaged over 300 ms out and 62.2% of syllables within 50 ms; 6 beats, 13 and 61.5% (more audio means more vocals to grab when they aren't the lines offered); ¼ beat, 5 and 61.0%. Context only helps when the lyrics have lines before the verse, so the app looks 2 beats back when they do and ¼ beat when the verse starts the lyrics (5 and 61.0% on these verses). A near-tie can still flip a verse's first syllables (Rakim: two placements 2 s apart scored the same, and a 1 ms change in the window start chose the other), and jumanji, Rakim and Switch it Up stay wrong at every setting.
- **Why those three failed, and a wildcard.** Rakim and Switch it Up start the lyrics, so there's no context line for the vocals before them; Rakim's first syllables were stretched back over them (1–2 s early). The aligner now puts a wildcard before the lines: a symbol scored at each frame as the likeliest letter minus a penalty (1.0), so unlisted singing has somewhere to go. Rakim's first five syllables went from 866 ms early on average to 2 ms; no other verse changed, and penalties 0–3 gave the same results (on 27 verses: 61.8% within 50 ms; verses with early first syllables 4 → 3). Words in square brackets (`[censored]`) give the aligner no letters; their syllables are spread out by the app. Still wrong: Switch it Up's opening "Uh huh" (an ad-lib written as lyrics, matched to an earlier grunt, 2.7 s early; the rest of the verse is 79% within 50 ms), A$AP Rocky "New Choppa" V2's first line (stretched up to 1.5 s back, even with context lines), and jumanji's mumbled phrases (62% within 50 ms; 12 syllables over 150 ms out, scattered through the verse). jumanji's "-in'" words sung as one syllable were mostly within 130 ms, so they aren't the cause.
- **The analysis cache** (§7.2; `ICacheStore`, `FolderCacheStore`, `MemoryCacheStore`) holds the two slow artifacts so far. Beat detection's onset envelopes (about 5 s for a 3.5-minute song) are keyed by the mix's or drum stem's content hash. The speech model's output for an alignment window is keyed by the vocal's hash and the window's samples. Aligning the same verse again skips the model: on a 32 s window 12.8 s instead of 26.9 s, with identical times; most of what's left is starting Python and importing PyTorch (about 4.5 s) and the line search. An entry is about 170 KB per 30 s of vocal, and the envelopes about 0.5 MB per song. Waveform peaks aren't cached: they take milliseconds.
- **Fixed syllables guide re-alignment.** A rhythm note whose timing the user set (moved its start, nudged or set its timing, or pressed F; a teal corner on the Syllables grid) is fixed (`RhythmNote.IsFixed`). Aligning the verse again sends the fixed syllables as anchors: in the one Viterbi pass, an anchored syllable's first letter must start within 100 ms of its time, so mistakes can't pull syllables across it, and the note itself comes back exactly as it was (`RhythmCommands.AlignVerse` keeps it). Anchors whose letters can't fit between them are dropped; if none fit together, the verse is aligned without them. Placeholder words (`[censored]`) are now a wildcard, so whatever is sung there has somewhere to go and the word gets a time. Tested by fixing, on 27 verses, every syllable more than 150 ms out (330 of 7093) at its hand-timed time and aligning again: the other syllables kept their accuracy (64.8% → 64.9% within 50 ms), with a window of ±40 ms 11 of them were pulled more than 150 ms out, ±100 ms 2, ±200 ms none. Holding the letter exactly at the hand time was worse: hand timing and the model's letter starts can differ by 100–200 ms (consonant-heavy "-es" and "-in'" endings), and forcing the letter there dragged whole phrases into the pause before (Switch it Up "Gotta shout out", 0.5 s). Fixing only the first syllable of each wrong stretch (138) put 24 of the remaining 192 wrong syllables right: most errors are single syllables, and a drift like Future Monster's end (later and later, up to 8.8 s) needs a fixed syllable near the end of the stretch too.
- **Doubtful syllables are flagged** (`RhythmNote.IsDoubtful`: an orange dashed outline on the Syllables grid; N and Shift+N step through them; fixing a note clears it). Fixing syllables rarely puts their neighbours right (most mistakes are single syllables), so the useful help is finding the mistakes. The script scores each syllable by how well the model hears its letters (their mean probability over the frames they hold) and how stretched it is against the verse's usual syllable length, since a mistake drags syllables over sound that isn't theirs: −4 × probability + ln(length ÷ median length), flagged from −0.1, plus any syllable with no time. Tested on 27 verses against the hand timing: it flags 5% of syllables (a median of 8 per verse; 60 in Future Monster's drifting end) and catches 33% of those more than 150 ms out and 47% of those more than 300 ms out; one flagged syllable in three is wrong, against one in twenty overall. Either signal alone did worse (probability 26%, stretch 30% at 5%); the letters' margin below the likeliest letter and averaging over neighbours added nothing. Many of the misses are 150–300 ms disagreements with the hand timing that sound fine.
- **Drum transcription, first version** (`Wordrum.Analysis/Drums/DrumDetector`; *Detect drums* on the Drums page). Peaks of the full-band onset envelope (from the cache) are the hits, plus strong low-band peaks the full band missed (a kick with no click under loud hats). Each hit is labelled by where its new energy lands (the power spectrum over the four frames from the onset, less the three before): a kick with 30% or more below 150 Hz, else a hi-hat with more above 2 kHz than in 150 Hz–2 kHz, else a snare. A kick also gets a hat when its energy above 6 kHz is at least 0.4 of the song's typical hat (needs 8 hats to compare). The band-limited picking in §7 failed: drums leak into each other's bands, so a kick's click fired a snare and a snare's rattle a hat on the same hit. Fitting per-song templates to each hit (a small NMF) didn't find hats under kicks either, because the kick template learned the hats that usually play with it. Hits go on the grid as one undoable edit (`DrumCommands.ApplyDetected`): each on the kit's first voice of its kind (added if missing), snapped to the Drums page grid from the time it was heard (kept, so re-quantising loses nothing), velocity from the hit's energy in its own band. Earlier detected hits are replaced; hand-placed, moved or velocity-edited hits stay, and a detected hit landing on one is left out. It uses the drum stem when there is one (moved by the stem's offset), otherwise the mix. **There is no ground truth yet**: checked only on Demucs drum stems of six verse clips by whether each drum's hits fall on the same 16ths bar after bar in the expected places. Nas, Biggie, DMX and Kendrick look right (snares on 2 and 4, Nas's hats on every eighth including under the kicks); hits sit 15–42 ms off the Transcriber grid by a constant per song, identical on the stem and the mix, so that's the hand grid, not Demucs. Trap is weak: in jumanji and Bad and Boujee claps are taken for hats and most 808s are missing (Demucs probably puts them in the bass, not the drums). The low-band candidates added about 19 of jumanji's kicks, all in its pattern, but also 16 stray kicks to Biggie and 6 to Nas. The user found it far too eager on every project they tried: on the mixes it heard 4–7.5 snares and 5–10 kicks a bar where the beats have about 2 and 4–5. Bleed from the bass and vocal recurs on the 16ths too, so how often a place in the bar is hit doesn't tell it apart, but it is weak (on Nas's mix a "kick" on the same 16th of every bar averaged velocity 0.27, the real kicks 0.8–0.96). So by default (*Only hits that fit the pattern*) `DrumPattern` keeps a drum's hits only on the 16ths it plays in at least half of the bars, at least half as hard as its strongest place, judged over 8 bars around each hit so a beat that changes is followed; hits elsewhere, fills included, are dropped. On the mixes this kept 170 of 275 hits for Nas, 149 of 281 for Biggie and 115 of 224 for DMX, leaving patterns that match their stems; Kendrick's mix snares are still partly misplaced, and the two trap songs are still messy. Next: a few hand-transcribed bars per song to measure against, a clap voice, and looking for 808s in the bass.
- **Drum detectors are pluggable** (`IDrumTranscriber`; a *Detector* picker on the Drums page). Each declares its licence and whether commercial use is allowed; a non-commercial one shows an orange warning. The built-in one (`SignalDrumTranscriber`, the detector above) works everywhere. On desktop, `PythonDrumTranscriber` runs a trained model through `Scripts	ranscribe_drums.py` in the Demucs environment: the script holds the models by id (`MODELS`), so another model (a commercially licensed one, or one trained on trap drums) is a new entry there plus a `PythonDrumTranscriber.Model` naming its licence. Hits are cached per audio file and model. The first model is **ADTOF** (Zehren et al.; trained on 359 hours of real music; kick, snare, hi-hat, toms, cymbals) through the ADTOF-pytorch port. Its weights are CC BY-NC-SA 4.0, so it may not be used in anything sold, and ADTOF-pytorch states no licence. It's picked first when installed (in PowerShell: `& "<Demucs python>" -m pip install librosa pretty_midi git+https://github.com/xavriley/ADTOF-pytorch`; it keeps PyTorch 2.6 and NumPy as they are). Its own peak-picking thresholds are used, and velocity comes from its confidence. Trained models keep fills (*Only hits that fit the pattern* defaults off for them). Only kick, snare and hi-hat go into the kit for now; toms, cymbals and claps are detected and already map to their own lanes (`DrumsViewModel.DrumsUsed`). Not yet measured against hand-labelled bars.
- Not yet: measured drum accuracy (above). The pitch track moved to the potential features (§11), at low priority.

| Phase | Deliverable | Contents |
|---|---|---|
| **0. Foundation** ✅ | Same app, new skeleton | Rename to Wordrum; split into projects, including the `Desktop` head and the platform interfaces (§2.1); Core model + ticks + `TempoMap`; `ProjectSession` + commands/undo; `.wordrum` save/load; legacy JSON importer; test projects |
| **1. Audio + beat grid (manual)** ✅ | Load mp3, see waveform, play, place beats | FFmpeg decode, peak pyramid, `Transport`, `TimelineView` with waveform/beat/section lanes, tap-tempo + drag markers |
| **2. Display engine v1** ✅ | A verse plays back in sync | `RulerGeometry`, ported `TextFitter`, simple row choice, scroll, 2–3 transitions, rhyme highlights; driven by legacy-imported syllables + manual beat grid. **`Browser` head smoke test**: the same verse plays in a browser tab |
| **3. Export v1** ✅ | mp4 out | Offscreen frame loop → FFmpeg, combined layer with audio. Done early to prove that the renderer gives identical results every time |
| **4. Lyrics + manual alignment** ✅ | New songs without legacy JSON | Lyrics stage (syllabification, phrases, editable syllable sounds), stem import, `SyllableLane` with onset/length/lead-in editing |
| **5. Verse editor** ✅ | The main design screen | Mode switching, inspectors, selection and handles, the placement regime (rows, camera, beat lines, beat ruler), styles and fonts, stress, manual rhyme group editing, row mode/choice, Stretch and Typewriter transitions, create variant. Keyframes and phase styles built, then switched off |
| **6. Drums** | Drum lanes + visual effects | Kit/voices, DAW grid, quantise + swing, effect presets with seeded randomness, drum layer export (ProRes/PNG alpha) |
| **7. Analysis** | Automatic first pass | Beat tracking, drum transcription, syllable alignment (stem first), CMUdict pronunciation + rhyme suggestions; all as proposals. (The pitch track moved to the potential features below.) |
| **8. Automatic layout** | Good defaults with no manual layout work | `RowAssigner` dynamic programming (rhymes/clauses) with automatic placement (§6.4), as a placement regime |

Phases 6 and 7 can run in either order, or overlap.

### Potential features

Not scheduled; picked up when there's room.

| Feature | What it would do | Priority |
|---|---|---|
| **Pitch detection** | An f0 contour of the vocal stem (YIN/pYIN) with voicing confidence, shown as a lane; it could suggest each syllable's vertical offset, since the spec ties vertical offset to relative pitch (§7). Needs a clean vocal, which Demucs now gives | Low |

---

## 12. Decisions

### Made (2026-11-15)

| Topic | Decision | Where |
|---|---|---|
| Layer export format | ProRes 4444 `.mov` by default; H.264 mp4 on a user-chosen background colour as an option | §9 |
| Export size and rate | Any width × height, with 16:9 (1920×1080) and 9:16 (1080×1920) presets; 30 or 60 fps | §5, §9 |
| Project scope | One song per project, which can hold several verses/sections; one `Visualisation` covering the song | §4, §5 |
| Rhymes | CMUdict suggestions, with full manual assignment and editing | §4, §7 |
| Time signature changes | Meter entries anchored to beat indexes; no separate first-downbeat field | §3 |
| Per-syllable switching | Any syllable or word override can be fixed or keyframed (song time or syllable time), plus phase styles | §5.1 |
| Syllable sounds | Each syllable has onset, nucleus, coda and stress, derived from CMUdict and fully editable | §4 |
| Glyphs | Shaped glyphs live in the compiled scene and the cache, not in `project.json` | §4, §6.2 |
| Platforms | Windows first, with NAudio confined to the `Desktop` head; a WebAssembly `Browser` head from Phase 2; macOS/Linux later through the same interfaces | §2.1 |
| Vocal isolation | Stem import only (vocals and drums, from any external separator); no built-in separator for now | §7.1 |
| Web scope | Heavy jobs left out online; web exports are H.264 mp4 only (layers on a background colour) | §2.1, §9 |
| Aspect-ratio variants | "Create variant" copies `Song` + `Look` into a new project with a fresh `Layout`; "Pull changes from source" keeps them in step | §5.3 |

### Still open

None at the moment. Revisit transparent layer export on the web (WebM with alpha or PNG sequence) and a built-in separator only if they turn out to be needed.

### Future additions (proposed, not scheduled)

- **Placement handles on the display.** Since the ruler's handles went with the ruler (Phase 5), the placement regime is edited only in the inspector. Handles on the Placement page could drag the camera's width and its left and right padding, and a row's width and shift, with a guide and label while dragging (as the note-edge handles do).
- **More placement regimes**, and switching between regimes during a song (the placement spec allows several per verse).
- **Keyframes and phase styles back on** (`Wordrum.Core.Features`), with per-syllable keyframes.
