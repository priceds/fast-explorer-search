# AGENTS.md — Contributor & Coding Agent Guide

Guidelines for human developers and AI coding agents (Codex, Claude Code, Antigravity, Cursor, Copilot, etc.) working on **Fast Search** (`priceds/fast-explorer-search`).

## 1. Architecture & Hard Invariants

Fast Search consists of two unelevated per-user Windows x64 processes communicating over redirected UTF-8 stdin/stdout JSON lines:

- **`fast-index.exe`** (Rust, [`engine/`](engine/)) — In-RAM filename index, OS change-notification watcher (`notify`), parallel top-100 ranking (`rayon`), and 1-edit ASCII fuzzy matching (`memchr` half-split prefilter + [`rocketgrep`](https://github.com/priceds/rocketgrep)).
- **`FastSearch.exe`** (.NET 10 WinForms/COM, [`desktop/`](desktop/)) — Tray app, Windows 11 File Explorer tab/search observer (`Shell.Application`, `IServiceProvider`/`IOleWindow`, UI Automation), native `IResultsFolder` populator, and optional `Ctrl+Shift+Space` panel.

**Do not violate these invariants:**
1. **Standard user privileges only.** No UAC prompts, no required Windows service, no `explorer.exe` binary patching, no DLL injection, and no persistent registry modifications (except optional user-level Startup shortcut managed by the installer).
2. **Instantly reversible.** Exiting or disabling the tray app must immediately restore stock Windows Search behavior.
3. **Zero network/telemetry at runtime.** Do not add remote calls, analytics, or listening localhost ports.
4. **Safe filesystem traversal.** Never recurse through reparse points/junctions (`FILE_ATTRIBUTE_REPARSE_POINT`, `0x400`). Keep index updates respecting NTFS permissions naturally.
5. **Respect scope and query boundaries.** Never silently widen a folder scope. Keep quoted searches, colon filters (`kind:`, `ext:` in Explorer's box, `datemodified:`), content search, and network shares on native Windows Search.
6. **Protect privacy & repo hygiene.** Never commit personal file paths, test transcripts, `/local/`, `target/`, `dist/`, `.exe`, `.pdb`, or `.log` files.

## 2. Repository Map

```text
engine/
  Cargo.toml              # Rust dependencies (keep permissive licenses only)
  Cargo.lock              # Locked dependency graph (built with --locked)
  src/
    main.rs               # Stdin/stdout JSON loop, scope matching, rayon top-100 search
    index.rs              # Directory walker, notify watcher, 5-min polling fallback
    query.rs              # Multi-word, wildcard (* ?), ext:, and rocketgrep fuzzy ranker
desktop/
  Search.csproj           # net10.0-windows, win-x64, self-contained publish config
  .editorconfig           # C# formatting rules (4 spaces, Allman braces)
  Panel.cs                # Tray app, WinForms panel, hotkey & Explorer polling loop
  Explorer.cs             # Win32/UIA/Shell COM tab resolution and window helpers
  NativeResults.cs        # "Search Results in ..." detection & IResultsFolder::AddItem
  IndexClient.cs          # Child-process lifecycle and JSON IPC client
installer/
  Search.iss              # Inno Setup 6 per-user installer script (v0.1.0)
assets/
  search.ico / search.png # Original application icon assets
build.ps1                 # End-to-end build, third-party notice collector & installer script
```

## 3. IPC Protocol Contract (`engine/src/main.rs` ↔ `desktop/IndexClient.cs`)

If you modify request or response shapes, update **both** files together and keep backward compatibility clear.

- **Worker startup args:** Absolute root paths to watch/index (`fast-index.exe C:\ D:\ ...`).
- **Request (stdin, one JSON line):** `[id, scope, term, fuzzy]`
  - `id`: `usize`/`int` monotonic sequence (`0` pauses live re-ranking while keeping watchers alive).
  - `scope`: Folder path (`""` means all ready local drives).
  - `term`: Query string (requests longer than 256 Unicode chars are ignored).
  - `fuzzy`: `bool` (1-edit ASCII fuzzy match for a single 4–64 char term without wildcards).
- **Response (stdout, one JSON line):**
  ```json
  {
    "id": 1,
    "rows": [{ "name": "file.txt", "parent": "D:\\Docs", "directory": false, "rank": 0 }],
    "count": 2063325,
    "ms": 17,
    "scanning": 0,
    "unwatched": 0
  }
  ```
  - `rows` is capped at **100** items (`LIMIT` in `engine/src/main.rs`).
  - `rank`: `0` = Exact, `1` = Prefix, `2` = Contains, `3` = Fuzzy, `4` = Pattern.
  - Note: `desktop/IndexClient.cs` deserializes with `JsonSerializerOptions.Web` (camelCase / case-insensitive).

## 4. Build, Test & Safe Local Verification

Run commands from the repo root in PowerShell (Windows x64).

**Rust unit tests:**
```powershell
$env:CARGO_TARGET_DIR = "$PWD\target\engine"
cargo test --release --locked --manifest-path engine\Cargo.toml
```
*(If using `stable-gnu` instead of MSVC, prepend `C:\msys64\mingw64\bin` to `PATH` and run `cargo +stable-gnu ...`.)*

**Synthetic 1,000,000-name matcher benchmark:**
```powershell
$env:CARGO_TARGET_DIR = "$PWD\target\engine"
cargo test --release --locked --manifest-path engine\Cargo.toml -- --include-ignored --nocapture
```

**Full self-contained build (`target\publish\`):**
```powershell
.\build.ps1
```
*(Add `-Installer -Toolchain stable-gnu -Compiler "C:\path\to\ISCC.exe"` to also compile `dist\FastSearch-0.1.0-win-x64-setup.exe` and `dist\SHA256SUMS.txt`.)*

**Safe isolated panel check (indexes only the specified directory):**
```powershell
.\target\publish\FastSearch.exe "C:\path\to\test-folder"
```

Note: Do not leave background `FastSearch.exe` or `fast-index.exe` test instances running after automated checks, and keep temporary experiment scripts under `/local/` (which is gitignored).

## 5. Code Style, COM Safety & Legal Hygiene

- **C# (`desktop/`):** Follow [`desktop/.editorconfig`](desktop/.editorconfig) — 4-space indentation, Allman braces (opening brace on its own line), no single-line statement/block bodies.
- **COM interop (`Explorer.cs`, `NativeResults.cs`):**
  - Never reorder unused placeholder methods on `IShellBrowser` / `IFolderView` / `IResultsFolder` interfaces — they preserve exact vtable offsets.
  - Always release raw `IntPtr` interfaces with `Marshal.Release(...)` and RCW objects with `Marshal.ReleaseComObject(...)` inside `finally` blocks.
  - Guard `Shell.Application` / `ShellWindows` enumeration against `COMException` (Explorer tabs can close or navigate mid-loop).
- **Rust (`engine/`):** Keep `Cargo.lock` in sync when adding dependencies; avoid `unsafe` unless strictly justified and documented; handle non-Unicode paths and unreadable directories gracefully without panicking.
- **Dependencies & Licensing:** Only add dependencies with permissive licenses compatible with MIT (MIT, Apache-2.0, Unlicense, BSD, CC0). `build.ps1` automatically collects crate and .NET runtime notices into `notices\`.
- **Trademarks:** Keep the repo/app naming independent of Microsoft marks (do not add Microsoft/Windows logo glyphs or imply affiliation).

## 6. Pre-PR Checklist

- [ ] `cargo test --release --locked --manifest-path engine\Cargo.toml` passes.
- [ ] `.\build.ps1` completes cleanly (and `notices\` builds without errors).
- [ ] IPC changes (if any) are updated in both `engine/src/main.rs` and `desktop/IndexClient.cs`.
- [ ] `git status` shows only intended files — no local paths, binaries, or scratch scripts.
- [ ] Describe what was tested (including Windows 11 build and Explorer display language if touching `NativeResults.cs` or `Explorer.cs`).
