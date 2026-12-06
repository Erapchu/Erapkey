# Erapkey on Rust + Slint (experiment)

An independent prototype of the Erapkey desktop UI written in Rust with [Slint](https://slint.dev).
The goal is to find out how little memory the interface needs without losing its look and smoothness.

It is **only the UI**: no crypto, no vault file, no sync, no .NET. All data is 1000 generated test
entries (plus 15 in Deleted) kept in memory; nothing is written to disk and the real vault is never
opened. The C# projects are not touched or referenced.

## Build and run

Requires Rust 1.95 or newer (`winget install Rustlang.Rustup`).

```powershell
cargo run --release          # optimized build with LTO (about 2.5 min from scratch)
cargo run --profile fast     # optimized, no LTO, incremental: for quick iteration
cargo clippy --all-targets
cargo test
```

The release executable is `target/release/erapkey-slint.exe` (about 15 MB, self-contained, no
installer or runtime needed).

## What is reproduced

- Main window: sidebar with All entries, categories, groups, Deleted and Settings; list with
  search, sort menu (name, created, modified; ascending or descending) and month or letter group
  headers with a sticky header; resizable splitter; details card.
- Entry kinds: password (login), SSH key, bank card (with the brand badges: Visa, Mastercard,
  Maestro, Mir, Amex, UnionPay, JCB, Discover), host with a linked SSH key.
- Details: masked secrets with reveal, copy to clipboard with a status banner, website with the
  highlighted host, notes, group, modified and created dates.
- Edit dialog that grows out of the details card, centered New item dialog, Delete confirmation
  (moves the entry to Deleted); edits change only the in-memory test data.
- Settings: main page, Appearance (System, Light, Dark theme; interface animations), Security, About
  page, with the breadcrumb and the slide transition between pages.
- Fluent colors of the WPF version (.NET 9 Fluent theme) for both light and dark, Segoe UI and
  Segoe MDL2 Assets glyphs.
- Animations of the WPF version with the same durations and easings: page fade and slide (160 ms),
  settings subpage slide (250 ms), modal open and close (180 ms), toggle switch thumb (160 ms) and
  press feedback (90 ms).

## Choices that keep memory low

- **Skia, CPU only.** `BackendSelector` picks the `winit` backend with the `skia-software`
  renderer: no OpenGL, Direct3D or GPU driver is loaded into the process, which is where most of
  the memory of a GPU-rendered window goes. Skia keeps text and vector quality equal to the GPU
  renderer.
- **Minimal Slint features.** `default-features = false` with only `std`, `backend-winit` and
  `renderer-skia-software`: no FemtoVG, no Qt, no software renderer, no AccessKit, no extra image
  formats. `slint-build` is also built without default features.
- **Virtualized list.** The list is a Slint `ListView` over one flat `VecModel<Row>` of group
  headers and entries, so only the visible rows (about 15) exist as items; the 1000 entries are
  plain Rust structs. The sticky header is a binary search over precomputed header offsets.
- **Data stays in Rust.** The UI gets only what it displays: the rows of the current view and the
  fields of the selected entry. Filtering and sorting run in Rust on a cached lowercase key.
- **Release profile.** `opt-level = 3`, fat LTO, one codegen unit, `panic = "abort"`, stripped
  symbols.
- **Simple structure.** One window, one `RefCell` state object, plain callbacks; no async runtime,
  no extra crates besides Slint.

## Measurements

Release build, Windows 10 22H2, AMD Ryzen 7 5700G, 1000x760 window (100 % scale), dark theme,
1000 entries. The script started the exe several times and drove the window with posted messages.

| Metric | Result |
|---|---|
| Startup, process start to visible window | 28–31 ms (first launch of a series: 110 ms; the very first launch after a build: 2 s, while Defender scanned the new exe) |
| Private bytes after start | 10.6 MB |
| Working set after start | 27.3 MB |
| Working set after scrolling 400 notches through the list | 27.8 MB, private 11.0 MB |
| CPU at idle, 10 s | 0 cycles (the process sleeps until an event arrives) |
| CPU while scrolling, about 13 wheel events per second for 7.5 s | about 7 % of one core |
| Threads | 8 |
| Executable size | 15.4 MB |

CPU is measured with `QueryProcessCycleTime`; `GetProcessTimes` (Task Manager, `TotalProcessorTime`)
counts in 15.6 ms ticks and shows almost 0 for these short frames. Capturing the window with
`PrintWindow` raises the working set by about 10 MB (DWM copies the surface), so screenshots were not
taken during the memory runs.

The WPF version was not measured side by side: it opens the real vault on start, and this
experiment must not touch it.

## Known differences from the WPF version

- **Animations follow the Windows setting.** Slint turns all animations off when *Settings →
  Accessibility → Visual effects → Animation effects* is off; the WPF version does the same through
  `UiAnimations.ShouldAnimate`. With that setting off, transitions are instant.
- **No Mica.** The window background is a static gradient close to Mica; Slint has no backdrop API.
- **Title bar.** It follows the system theme, not the theme chosen in Appearance.
- **Glyph ED1A (hide password)** is missing from Segoe MDL2 Assets on Windows 10 and shows as a
  box, as in the WPF version on the same system. Windows 11 has it.
- **Skia features.** On Windows the Skia renderer of Slint always builds `skia-safe` with its `gl`
  and `d3d` features and links `glutin`; they are not used at run time with `skia-software`, but
  they make the build longer and the executable larger. Removing them needs a patched Slint.
- **Groups are read-only**, and the quick-access popup, cloud sync, SSH agent, TOTP and the
  browser extension are not part of this prototype.
- **Clipboard** goes through a hidden `TextInput` (`select-all` and `copy`), because Slint has no
  clipboard API.

## Layout

| Path | Contents |
|---|---|
| `src/main.rs` | Backend selection, the in-memory state, filtering, sorting, list rows, callbacks |
| `src/data.rs` | Test data generator (fixed seed), dates and formatting |
| `ui/app.slint` | Main window, sidebar, page transitions, modal layer, status banner |
| `ui/passwords.slint` | List page: toolbar, virtualized list, sticky header, splitter, menus |
| `ui/details.slint` | Details card, edit form, delete dialog |
| `ui/settings.slint` | Settings pages |
| `ui/controls.slint` | Buttons, toggle switch, navigation buttons, icons, menus |
| `ui/theme.slint` | Fluent color tokens, fonts, durations |
| `ui/state.slint` | Structs and the `Vault` global shared with Rust |
