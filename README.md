<div align="center">
  <img src="assets/search.png" alt="Fast Search icon" width="112" />

  <h1>Fast Search for Windows Explorer</h1>

  <p><strong>Instant filename search inside Windows 11 File Explorer.</strong><br />
  Rust-powered. Zero admin rights. Zero system file patches.</p>

  <p>
    <img src="https://img.shields.io/badge/Windows-11%20x64-0078D4" alt="Windows 11 x64" />
    <img src="https://img.shields.io/badge/version-0.1.0-2EA44F" alt="Version 0.1.0" />
    <img src="https://img.shields.io/badge/license-MIT-blue" alt="MIT License" />
    <img src="https://img.shields.io/badge/Rust%20%2B%20.NET%2010-native-orange" alt="Rust and .NET 10" />
  </p>

  <p>
    <a href="https://github.com/priceds/fast-explorer-search/releases/latest/download/FastSearch-0.1.0-win-x64-setup.exe">
      <img src="https://img.shields.io/badge/Download%20for%20Windows%2011%20(x64)-FastSearch%20v0.1.0%20%C2%B7%2054%20MiB-006CAD?style=for-the-badge" alt="Download Fast Search v0.1.0 for Windows 11 x64" />
    </a>
  </p>

  <p>
    <sub>Per-user installer · No UAC prompt · Optional sign-in autostart · Launches right after setup · <a href="https://github.com/priceds/fast-explorer-search/releases/latest/download/SHA256SUMS.txt">SHA256SUMS.txt</a></sub>
  </p>
</div>

---

- ⚡ **Native Explorer Integration** — Type in File Explorer's normal search box (`This PC`, any drive, or any folder) and press `Enter`. Fast Search fills the tab's native Windows Shell Results Folder with real files, preserving selection, opening, drag/drop, and context menus.
- 🔎 **Instant Type-Ahead Panel (`Ctrl+Shift+Space`)** — Multi-word queries, `*.pdf` wildcards, `ext:xlsx` filters, and 1-edit fuzzy typo tolerance. `Enter` opens, `Ctrl+Enter` reveals in Explorer, `Esc` dismisses.
- 🛡️ **Zero Risk, Instantly Reversible** — Runs strictly as your normal user. No Explorer binary edits, no DLL injection, no registry hacks. Toggle it off or exit from the tray to restore stock Windows Search immediately.

## 📊 Benchmark Matrix

Every number below was measured directly against the installed **v0.1.0** release on the same machine, querying across **2,063,325 indexed files and folders** spanning **5 local fixed NTFS drives**.

### File Explorer End-to-End (`This PC`, `Enter` → Matching File Visible)

| Query | Default Windows Explorer Search | Fast Search v0.1.0 (Installed, Warm) | Cold First Query (Scan Starting) | Notes |
| --- | :---: | :---: | :---: | --- |
| Short filename stem (4 chars) | `> 10,000 ms` *(timed out)* | **1,430 ms** *(1,347–1,437 ms)* | 2,167 ms | 2 off runs timed out; 3 warm on runs |
| Underscored filename (12 chars) | `> 10,000 ms` *(timed out)* | **1,434 ms** *(1,278–1,455 ms)* | 1,429 ms | 2 off runs timed out; 3 warm on runs |

> **No fabricated speedup multiplier.** Both baseline Windows Explorer runs exceeded the 10-second test window without returning either target file (`10,000–10,105 ms`), so they are reported honestly as timeouts.
>
> **Why ~1.4 s end-to-end when the engine takes ~18 ms?** File Explorer end-to-end latency includes Explorer initiating its native search, the 200 ms poll detecting the navigation, switching the tab to the Shell Results Folder (`::{2965E715-EB66-4719-B53F-1672673BBEFA}`), and hydrating up to 100 real Shell items via `SHCreateItemFromParsingName` + `IResultsFolder::AddItem`. The optional `Ctrl+Shift+Space` panel skips Shell navigation overhead entirely.

### Rust Engine (`fast-index.exe`) Warm Query Latency (2,063,325 Entries)

| Query | Kind | Median (5 runs) | Range |
| --- | --- | :---: | :---: |
| `random-nonexistent-file-38435` | Miss (no matches) | **11 ms** | 10–11 ms |
| `Cargo.toml` | Exact filename | **17 ms** | 16–18 ms |
| `project` | Common substring | **19 ms** | 18–20 ms |
| `e` | Single character | **28 ms** | 27–30 ms |
| `*.pdf` | Wildcard pattern | **34 ms** | 32–38 ms |

<details>
<summary><strong>🧪 Methodology, Machine Disclosure & Synthetic 1M-Name Benchmark</strong></summary>

- **OS:** Microsoft Windows 11 Pro (`10.0.26300.10251`, English)
- **CPU:** AMD Ryzen 7 4800H (8 cores / 16 logical processors)
- **RAM:** 23.4 GiB usable (24 GB installed)
- **Volumes:** 5 ready fixed NTFS drives (`C:`–`G:`), `2,063,325` entries total
- **Initial full scan:** `31 s` (first scoped match returned in `275 ms` while scanning)
- **Change watching:** `0` drives on polling fallback (native OS change notifications active on all 5)
- **Memory (settled after full 5-drive scan):**
  - `fast-index.exe` (Rust worker): `413.7 MiB` working set (`431.6 MiB` private)
  - `FastSearch.exe` (.NET 10 companion): `80.8 MiB` working set (`19.5 MiB` private)
- **Why default Windows Explorer timed out:** Out of the box, Windows Search only deeply indexes selected locations (such as user libraries). Searching from `This PC` across unindexed drives falls back to slow disk enumeration. Fast Search searches a live, in-RAM filename index across all ready local drives.
- **How end-to-end tests were timed:** A UI Automation harness opened a fresh File Explorer tab on `This PC`, entered the query in `FileExplorerSearchBox`, sent `Enter`, and measured wall-clock time via `Stopwatch` until the expected file path appeared in the tab's Shell folder items (100 ms polling, 10,000 ms timeout).
- **Synthetic 1,000,000-name benchmark** (`cargo +stable-gnu test --release --locked --manifest-path engine\Cargo.toml -- --include-ignored --nocapture`):
  - Exact `539872` (1 match): `contains` **13.0 ms** vs `rocketgrep` literal 61.2 ms
  - 1-edit fuzzy `539872` (153 matches): filtered **48.3 ms** vs unfiltered `rocketgrep` 173.6 ms
  - 1-edit fuzzy `539x72` (30 matches): filtered **43.3 ms** vs unfiltered `rocketgrep` 175.5 ms
  - 1-edit fuzzy `projezt` (1,000,000 matches, worst case): filtered **1.48 s** vs unfiltered `rocketgrep` 1.59 s

</details>

## 🚀 Quick Start

1. **Install** — Run **`FastSearch-0.1.0-win-x64-setup.exe`** (per-user install, no administrator prompt). Sign-in autostart is checked by default and can be unchecked during setup; Fast Search launches automatically when setup finishes.
2. **Search as usual** — Open File Explorer on `This PC`, a local drive, or a local folder, type a filename, and press `Enter`. Or press **`Ctrl+Shift+Space`** in Explorer anytime for the instant type-ahead panel (supports multi-word names, `*.pdf`, `ext:xlsx`, and 1-edit fuzzy matching).
3. **Stay in control** — Right-click the **Fast Search** tray icon to disable interception, switch to the optional in-place field mode, rebuild the index, or exit (exiting restores stock Windows Search immediately).

<details>
<summary><strong>🧠 Architecture & How It Works Under the Hood</strong></summary>

Fast Search is split into two small, sandbox-friendly per-user processes communicating over redirected UTF-8 stdin/stdout JSON lines — no background service, no localhost port, no telemetry:

1. **`fast-index.exe` (Rust worker)** — [`engine/`](engine/)
   - Enumerates local drives on first query, prioritizing the active folder so scoped searches return immediately while remaining drives scan in parallel.
   - Maintains an in-RAM folder map updated via `notify` (OS filesystem change notifications). Content writes are dropped before queuing; drives without notifications fall back to a 5-minute rescan.
   - Parallelizes top-100 ranked matching across folders with `rayon`. Cancels obsolete queries immediately on new input via an atomic generation counter.
   - Supports multi-word substring matching, `*`/`?` glob wildcards, `ext:` filters, and 1-edit ASCII fuzzy matching using a half-split `memchr::memmem` prefilter verified by [`rocketgrep::PatternMatcher`](https://github.com/priceds/rocketgrep).
2. **`FastSearch.exe` (.NET 10 WinForms/COM companion)** — [`desktop/`](desktop/)
   - Observes the foreground Explorer window (`CabinetWClass`) and active Windows 11 tab via `Shell.Application` + `IServiceProvider` / `IOleWindow` + UI Automation.
   - When Explorer navigates to a supported `Search Results in ...` location, dispatches the query to `fast-index.exe`. Once matches arrive, navigates that tab to the standard Windows Shell Results Folder and populates real items through `IResultsFolder::AddItem`.
   - When searching again from inside that Results Folder, reads the committed query from the active tab title and re-queries the original remembered scope.
   - Also provides the optional `Ctrl+Shift+Space` type-ahead panel and tray controls.

</details>

<details>
<summary><strong>⚖️ Design Tradeoffs, Security & Known Limits</strong></summary>

- **Why directory enumeration instead of NTFS MFT / USN Journal?** Reading the MFT directly requires Administrator privileges and a persistent Windows service. Ordinary per-user directory enumeration requires zero elevation, works on non-NTFS removable drives, and naturally respects NTFS ACLs (if your user can't list a folder, it isn't indexed).
- **Why is the installer 54 MiB?** It bundles a self-contained .NET 10 Windows Desktop runtime so it works cleanly on any stock Windows 11 x64 PC without installing separate runtimes.
- **SmartScreen warning:** The v0.1.0 installer is currently unsigned (open-source hobby release). Verify the download against [`SHA256SUMS.txt`](https://github.com/priceds/fast-explorer-search/releases/latest/download/SHA256SUMS.txt) or build from source in under a minute.
  - Current v0.1.0 SHA-256: `de251d7427e5f446b5bf654af9c848d2b6aeaf7131e8d4767ec5268629cceba9`
- **What stays with native Windows Search:** Quoted phrases, colon-based Windows filters (`kind:`, `datemodified:`, etc.), document content search, network shares, and queries with zero Fast Search matches.
- **Current limits:**
  - Results in the Explorer view and panel are capped at **100** top-ranked matches.
  - The index lives in RAM until the process exits (no disk snapshot yet).
  - Unreadable folders, reparse points/junctions (not recursed), and non-Unicode names are skipped.
  - Native search-box interception currently observes **English** Windows 11 `"Search Results in ..."` locations. The `Ctrl+Shift+Space` panel works on all display languages.
  - Only one Explorer query is live at a time in the foreground tab. Pressing Back or Refresh on a virtual Results Folder may show native Windows results again.
  - After restarting Fast Search while already sitting inside a virtual Results Folder, start one search from the target folder or `This PC` so it can remember the scope.

</details>

<details>
<summary><strong>🛠️ Build from Source & Run Tests</strong></summary>

**Prerequisites (Windows x64):**
- [.NET 10 SDK](https://dotnet.microsoft.com/) (note: this repo targets `net10.0-windows`)
- [Rust stable](https://rustup.rs/) (`stable-gnu` with MinGW-w64 on `PATH`, or `stable-msvc` with Visual Studio C++ Build Tools & Windows SDK)
- Optional: [Inno Setup 6](https://jrsoftware.org/isinfo.php) (`ISCC.exe`) for building the installer

**Build self-contained publish folder (`target\publish\`):**
```powershell
.\build.ps1
```

**Build publish folder + installer + `dist\SHA256SUMS.txt`:**
```powershell
.\build.ps1 -Installer -Toolchain stable-gnu -Compiler "C:\path\to\ISCC.exe"
```
*(Omit `-Toolchain stable-gnu` if using the default MSVC toolchain.)*

**Run Rust engine unit tests:**
```powershell
$env:CARGO_TARGET_DIR = "$PWD\target\engine"
cargo test --release --locked --manifest-path engine\Cargo.toml
```

**Run the 1,000,000-name synthetic matcher benchmark:**
```powershell
cargo test --release --locked --manifest-path engine\Cargo.toml -- --include-ignored --nocapture
```

**Isolated panel test run (indexes only the specified folder):**
```powershell
.\target\publish\FastSearch.exe "C:\path\to\folder"
```

</details>

## 🚀 Powered by [`rocketgrep`](https://github.com/priceds/rocketgrep)

Fast Search's typo-tolerant (1-edit) filename matching runs on **[`rocketgrep`](https://github.com/priceds/rocketgrep)** ([crates.io](https://crates.io/crates/rocketgrep)), a Rust search library I wrote for fast literal, regex, and approximate matching (`rocketgrep::PatternMatcher`).

If you're building a Rust CLI or search tool and want to try it:

```toml
[dependencies]
rocketgrep = "0.1"
```

## 🤝 Contribute, Test & Feedback

Feedback from real-world Windows 11 setups is the single most valuable thing you can share right now.

- **Try it and report issues** — [Open an issue](https://github.com/priceds/fast-explorer-search/issues) with your Windows 11 build (`winver`), Explorer display language, drive count/types (SSD/HDD/USB), and clear steps to reproduce.
- **Share your benchmarks** — Measure a cold and warm search across your own drives and post your hardware specs, item count, scan time, RAM usage, and query timings in Discussions or Issues.
- **High-impact areas for PRs:**
  - Localized Windows 11 search-box detection (non-English Explorer)
  - Optional privileged NTFS USN Journal / MFT backend
  - Persistent encrypted/per-user index snapshot for instant cold start
  - Screen reader & keyboard accessibility polish
  - Reproducible builds and code signing
- **Contributing with a coding agent or by hand** — Read [`AGENTS.md`](AGENTS.md) first for architecture invariants, the stdin/stdout IPC contract, COM safety rules, and build/test commands.
- **Before opening a PR:**
  - Confirm `.\build.ps1` succeeds cleanly.
  - Confirm `cargo test --release --locked --manifest-path engine\Cargo.toml` passes.
  - Avoid adding personal file paths, test artifacts, or machine-specific scripts to commits.

## 📄 License & Trademark Notice

Licensed under the [MIT License](LICENSE). Bundled third-party crate and .NET runtime notices are generated automatically into `notices\` during build.

*Fast Search is an independent open-source project and is not affiliated with, endorsed by, or sponsored by Microsoft Corporation. Windows and File Explorer are trademarks of Microsoft Corporation.*
