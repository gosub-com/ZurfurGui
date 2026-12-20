# Copilot Instructions

## Project Guidelines
- Prefer avoiding heuristic-based type inference in the ZUI generator; favor explicit concrete type names
  in JSON and deterministic rules (e.g., deriving interface name by prefixing `I`).
- Do not add horizontal rules between sections in Markdown documentation files in this repo. Follow the
  style of existing docs (e.g., architecture.md) which do not use them.
- Split each Markdown document in `docs` with an `<!-- INTERNAL -->` marker (see architecture.md).
  Above it goes what a user of the library needs (usage, rules, known gaps, setup). Below it goes
  a `## Implementation Section` and anything for maintainers (internals, design rationale,
  verification status, pitfalls, future work).
- Prefer setting view properties (e.g. `$hitTest`) in the `*.zui` file rather than in code-behind
  when possible. Keep code-behind for behavior such as events and layout logic.
- Set GUI state that is derived from data (`IsEnabled`, button text, visibility) in one public
  `SetGuiState()` method on the control, and call `View.InvalidateGuiState()` from a data changed
  event when the data changes (it is not automatic). See
  `docs/gui-state.md`. `Button.Click` is an async `Func<Task>` property; use `ClickSync` for
  handlers with no async work.
- ZurfurGui is single threaded. Run CPU bound work on a worker, and do not add `lock` in library
  code, except in low level drivers that deal with real threads. See `docs/architecture.md`.

## Markdown Formatting Guidelines
- Wrap Markdown prose and list items at 100 characters or fewer 
- Tables and lines containing inline backtick code may exceed 100 characters when splitting would reduce
  readability or break formatting.

## Naming Conventions
- For sample control naming, use descriptive button field names such as `buttonOffsetPlus` and
  `buttonOffsetMinus`, with matching PascalCase event handler names like `ButtonOffsetPlus_Click` and
  `ButtonOffsetMinus_Click`.

## Coding Style Guidelines
- Organize code files with the following order:
  1. Using directives
  2. Namespace declaration
  3. Class declaration
  4. Fields
  5. Simple Properties (complex or big properties can go down in the methods section)
  6. Constructors (followed closely by the functions it directly calls and other initialization
     functions like LoadContent, etc.)
  7. Methods (public closer to the top, private more towards the bottom, caller functions above callee
     functions so the general call flow is downwards)
- Use spaces everywhere, no tabs anywhere. Use 4 spaces for indentation.
- When creating or editing `.zui`, `.zth`, or `.cs` files, use spaces only; never use tabs.
- Do not use class inheritance, abstract base classes, or virtual/override methods. Prefer composition and
  interfaces for polymorphic contracts.
- All classes and functions should have comments above them that say what they do and what they are for.
  Public classes and functions should have XML documentation comments.  Private classes and functions
  should have comments, but they don't need to be XML documentation comments. 
- Lines should not exceed 100 characters, but this isn't set in stone if longer lines improve readability.

