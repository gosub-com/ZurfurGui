# ZurfurGui

While working on [Zurfur](https://github.com/gosub-com/Zurfur) and
porting the GUI from WinForms to Avalonia, I got to thinking what it would be
like to implement a GUI without using inheritance.  I also wanted to see how big
a minimal C# WebAssembly GUI would be.  So far, the full download is only about 
4 megabytes of compressed data.  

See the [live demo](https://gosub.com/zurfurgui).

This project is exploring **MDV** as an alternative to **MVVM**.  

## Using with AI Assistants

To give AI coding assistants (Cursor, Windsurf, Copilot, Claude, etc.) complete context
on ZurfurGui's MDV architecture, ZUI JSON5 syntax, and controls:

* **Single-file context (recommended):** Point your AI or `@Docs` indexer to
  [`llms-full.txt`](https://github.com/gosub-com/ZurfurGui/blob/main/llms-full.txt)
* **Lightweight index:** Point your AI to
  [`llms.txt`](https://github.com/gosub-com/ZurfurGui/blob/main/llms.txt)


## Documentationm

- [Architecture](docs/architecture.md) — **MDV** architecture overview and documentation map
- [Windows, Dialogs, and the Main App Window](docs/windows-and-dialogs.md) - The main app window, floating windows, modal dialogs, and message boxes
- [Controls](docs/controls.md) — basic application setup and control usage
- [ZUI Format](docs/zui-format.md) — ZUI/ZTH file syntax and naming conventions
- [Property Binding](docs/property-binding.md) — Property binding system
- [Styles and Themes](docs/styles-and-themes.md) — Style and theme system (style sheets, selectors, pseudo-classes, and
  property resolution)
- [GUI State](docs/gui-state.md) - Enabling and disabling views, async buttons, and `SetGuiState`
- [Input and Pointer Events](docs/input-events.md) — Pointer input ingress, hit testing, capture,
  routing, and clicks
- [Gesture Recognizer](docs/gesture-recognizer.md) — Gesture recognizer system and gesture events
- [ScrollViewer](docs/scroll-viewer.md) — ScrollViewer control: usage, styling, and internals
- [ListBox](docs/list-box.md) — ListBox control: usage, generic item types, styling, and internals
- [ComboBox](docs/combo-box.md) — ComboBox control: usage, generic item types, styling, and internals
- [Workers](docs/workers.md) — Background workers (Windows thread, browser web worker), `[WorkerMethod]`, and known gaps
- [Audio](docs/audio.md) - Stereo audio output from a synthesizer on a worker (Windows and browser)
- [TreeView](docs/tree-view.md) — TreeView control: hierarchical data, selection, expansion, and styling
- [Code Generation](docs/code-generation.md) — Source generator behavior, outputs, and diagnostics
- [Initialization](docs/initialization.md) — Startup and initialization procedure for applications using
  ZurfurGui
- [Future Plans and Improvements](docs/future-improvements.md) — Future plans, improvements, known issues,
  and random cleanup work

## Design Goals

Zurfur Gui is an experiment to see what a minimal C# WebAssembly `Canvas` GUI might look like:

* Runs in browsers and natively on Windows
* Quick and easy to whip up small GUI applications (tools, etc.)
* Uses **JSON5** instead of XML
* Small download — uses the built-in platform drawing API (i.e. `Canvas`)

## Model Data View (MDV)

Zurfur Gui uses a **Model Data View (MDV)** pattern.  The view **(V)** declares the data it needs
in the ZUI JSON `$data` section, and then build-time code generation via the `ZurfurGuiGen` source
generator creates a strongly-typed data class **(D)**.  You can use **(D)** directly (for example,
deserialize JSON into it) or extend it as a partial class that maps to/from the domain model. This
makes the view's data requirements explicit and keeps bindings compile-time checked.
