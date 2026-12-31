<p align="center">
  <img src="assets/icons/icon.svg" width="112" alt="">
</p>

<h1 align="center">TekiumCommander</h1>

<p align="center">
  <strong>A fast, keyboard-first, dual-pane file manager for macOS, Windows and Linux.</strong>
</p>

<p align="center">
  <a href="https://github.com/mchinchilla/TekiumCommander/actions/workflows/ci.yml"><img src="https://github.com/mchinchilla/TekiumCommander/actions/workflows/ci.yml/badge.svg" alt="CI"></a>
  <img src="https://img.shields.io/badge/.NET-11-512BD4" alt=".NET 11">
  <img src="https://img.shields.io/badge/UI-Avalonia-8B44AC" alt="Avalonia">
  <img src="https://img.shields.io/badge/platforms-macOS%20%7C%20Windows%20%7C%20Linux-2EA0C4" alt="Platforms">
</p>

<p align="center">
  <b>English</b> · <a href="README.es.md">Español</a>
</p>

---

TekiumCommander follows the classic two-panel model: one folder on each side, the function keys along the bottom,
and you can do everything without the mouse. It is written in .NET 11 and Avalonia, and it is judged by how fast it is.
A folder with 100,000 entries appears on screen in about a tenth of a second.

**[Download](https://github.com/mchinchilla/TekiumCommander/releases/latest)** ·
**[User guide](https://github.com/mchinchilla/TekiumCommander/wiki)** ·
[Keyboard shortcuts](https://github.com/mchinchilla/TekiumCommander/wiki/Keyboard-Shortcuts)

## Download

Get the latest version from the [Releases page](https://github.com/mchinchilla/TekiumCommander/releases/latest).
Each release contains:

| System | Files |
|---|---|
| macOS 14 or later | A universal `.pkg` installer, which installs the Apple Silicon or the Intel build automatically; plus a `.zip` (the app, to drag anywhere) and a `.pkg` for Apple Silicon |
| Windows | `Setup.exe` (installs per user, no administrator rights) and a portable `.zip`, for x64 and Arm64 |
| Linux | An `.AppImage` for x64 and arm64 |

Releases are built by GitHub Actions whenever a version tag (`v*`) is pushed. Installed copies update themselves from
GitHub Releases: they check at most once a day, download in the background and install when you restart or quit. The
check can be turned off in Settings.

**First launch on macOS.** The builds are signed ad hoc, not notarized, so macOS blocks the app the first time. Open
it, dismiss the warning, then go to **System Settings › Privacy & Security** and click **Open Anyway**. Or, in the
Terminal: `xattr -dr com.apple.quarantine /Applications/TekiumCommander.app`.

**Windows** builds are not code-signed yet: if SmartScreen stops the installer, choose **More info › Run anyway**.

Step-by-step instructions for each system are in the wiki's
[Installation](https://github.com/mchinchilla/TekiumCommander/wiki/Installation) page.

## Highlights

- **Two panels, keyboard first.** Switch panels with Tab; each panel has tabs, remembered between sessions. Copy, move,
  create and delete with F5–F8; rename with Shift+F6, F2 or the toolbar's Rename button. Mark files with Insert, Space or Shift+arrows (Space on a folder also works out its size), or a whole group by pattern with + (and unmark with −); * inverts, Ctrl/⌘+A marks all. Start typing a name to jump to it,
  filter the view, and go back and forward through your history. Enter opens a file in its usual application. Changes
  other programs make on disk show up in the panel by themselves.
- **Favorites.** Ctrl/⌘+D opens your favorite places (folders, servers, inside archives) as a menu and keeps the
  current folder. Turn on the thin favorites bar in Settings, or from the top strip's right-click menu: click a
  favorite to open it, middle-click for a new tab, drag to reorder, right-click to rename, repoint, move or remove it.
- **One operations queue.** Copy, move, delete and create folders, with progress, cancellation, conflict resolution
  and undo. Bulk copies with conflicts never lose a file.
- **Compare by content.** Ctrl/⌘+Shift+D compares two files byte for byte, on disk, inside archives or over SFTP, and
  says whether they are identical or from which byte they differ. Two text files that differ open side by side, the
  lines that changed marked; F8 and Shift+F8 go from one difference to the next.
- **Compare folders.** Shift+F2, as in Total Commander, marks in both panels the files on one side only and the newer
  of each pair, ready to copy with F5. Alt+Shift+F2 also reads the files of the same size, and leaves out the ones that
  are identical.
- **Archives as folders.** Press Enter on a `.zip`, `.7z`, `.rar`, `.tar`, `.tar.gz`, `.tar.bz2` or `.tar.xz` to browse
  it like a directory. Pack the selection into a zip, tar, tar.gz or tar.bz2 with Alt+F5, unpack with Alt+F9, and
  test archives for damage with Alt+Shift+F9. On macOS, packing can leave out `.DS_Store`, `__MACOSX` and `._` files.
- **Remote over SFTP.** Saved connections (Ctrl/⌘+F) and the hosts of your `~/.ssh/config`, with their keys; SSH
  agent support and host-key verification. Copying many small files runs up to 16 transfers at a time, so on
  high-latency links it beats the OpenSSH client. While a server is in use, a button above the panels lists it, and
  Disconnect (there or in the Connections window) closes the session, forgets its password and takes the panels on it home.
- **Viewers.** F3 shows any text file, whatever its name, images (PNG, JPEG, GIF, BMP, WebP, ICO) upright and
  fitted to the window, PDF documents drawn by PDFium, Word documents (`.docx`) as formatted text reflowed to
  the window, Markdown (`.md`) formatted, with its headings, lists, tables, code and the pictures beside it,
  workbooks (`.xlsx`) as sheets, each value formatted as the workbook says and in your language, and presentations
  (`.pptx`) slide by slide, with their theme, shapes, tables, pictures and notes.
  Large text files show their first screen without being read whole, on disk, inside an archive or over SFTP.
  Copy selected text, a range of cells ready to paste into a spreadsheet, or a whole image with Ctrl/⌘+C.
- **Plugins.** Archive and SFTP support and the viewers are plugins. They load after the first frame and can be
  unloaded cleanly.
- **Made for every language.** Catalogs are plain gettext `.po` files. Plurals follow CLDR rules, the language
  switches without restarting, layouts are ready for right-to-left scripts, and adding a language needs no
  recompilation. English and Spanish are included.
- **Quiet, modern look.** Solid, translucent or blurred materials, adjustable corners and row density, an optional
  toolbar, and a monospaced face for paths and sizes.
- **Self-updating.** Installers for each platform with background updates from GitHub Releases, built with Velopack.

## Documentation

The **[user guide](https://github.com/mchinchilla/TekiumCommander/wiki)** (in English and Spanish) explains how to
install the app and use every feature: the panels, tabs, file operations, archives, viewers, SFTP servers, settings,
languages, and a FAQ.

## Keyboard

The essentials. On macOS, ⌘ replaces Ctrl and Alt is the ⌥ Option key. The
[full list](https://github.com/mchinchilla/TekiumCommander/wiki/Keyboard-Shortcuts), viewers included, is in the wiki.

| Key | Action |
|---|---|
| Tab | Switch panel |
| Enter | Open a folder or archive; other files open in their application |
| Backspace | Go up one level |
| Alt+← · Alt+→ | Back · Forward |
| Insert / Shift+↑↓ | Mark entries |
| Space | Mark the entry; on a folder, also show its size |
| Alt+Shift+Enter | Show the size of every folder (Option+Shift+Enter on a Mac) |
| + · − | Mark · unmark by pattern (`*.jpg;*.png`) |
| * · Ctrl/⌘+A | Invert marks (files and folders) · Mark all |
| *Type a name* | Jump to the matching entry |
| F3 | View the file under the cursor |
| F5 · F6 | Copy · Move |
| Shift+F6 · F2 | Rename the entry under the cursor (also a toolbar button) |
| F7 · F8 | New folder · Move to trash (also Delete on Windows and Linux, ⌘⌫ on macOS) |
| Shift+F8 | Delete permanently (also Shift+Delete on Windows and Linux, ⌘⌥⌫ on macOS) |
| Ctrl/⌘+Z | Undo |
| Alt+F5 · Alt+F9 | Pack · Unpack |
| Alt+Shift+F9 | Test archives |
| Ctrl/⌘+Shift+D | Compare two files by content (two marked, or one in each panel); text files side by side |
| Shift+F2 | Compare folders: mark the files on one side only, or newer |
| Alt+Shift+F2 | Compare folders by content: the same, reading files of the same size |
| Ctrl/⌘+R | Reload (local folders update by themselves; useful over SFTP and network drives) |
| Ctrl/⌘+D | Favorites (open one, or keep the current folder) |
| Ctrl/⌘+F | Connections (saved SFTP servers and the hosts of `~/.ssh/config`) |
| Ctrl/⌘+T · Ctrl/⌘+W | New tab · Close tab (or the × on the tab, or a middle click). With several tabs, a double click on the free part of the strip opens one too; drag a tab to reorder it or take it to the other panel |
| Ctrl+Tab · Ctrl+Shift+Tab | Next tab · Previous tab |
| Ctrl/⌘+, | Settings |
| F10 | Quit |

## Performance

Speed is measured, not assumed. Each budget below is an assertion in the benchmark suite, and a regression fails the run.

| Scenario | Budget | Measured (Apple Silicon) |
|---|---|---|
| First render of a 100,000-entry folder | < 200 ms | ~100 ms, even on a first visit |
| Memory allocated listing 100,000 entries | < 8 MB | ~5 MB |
| Cold start to a usable panel | < 400 ms | ~290 ms |
| Copying a 1 GB file | ≥ 85 % of native `cp` | 183–195 % |
| 100 small files over SFTP at +50 ms RTT | — | 8.1 s, vs. 16.7 s for OpenSSH |

Conditions and methodology are in [PLAN.md §4](PLAN.md).

## Building from source

To build and run it yourself, you need the [.NET 11 SDK](https://dotnet.microsoft.com/download) (pinned in `global.json`).

```bash
git clone https://github.com/mchinchilla/TekiumCommander.git
cd TekiumCommander
dotnet run --project src/Tekium.Commander.Host            # optionally followed by a path
```

A copy run or published this way does not update itself; only the release packages do.

| Task | Command |
|---|---|
| Build (warnings are errors) | `dotnet build` |
| Run the full test suite | `dotnet test` |
| Run the benchmarks and their budgets | `dotnet run -c Release --project tests/Tekium.Commander.Benchmarks` |
| Publish (ReadyToRun composite) | `dotnet publish src/Tekium.Commander.Host -c Release` |
| Package for macOS (`.app`, `.zip`, `.pkg`) | `packaging/macos/build.sh [arm64\|x64]` |
| Package for Windows (Setup + portable) | `packaging/windows/build.sh [x64\|arm64]` |
| Package for Linux (AppImage) | `packaging/linux/build.sh [x64\|arm64]` |

## Architecture

```
Host ─── composition root (Jab) — the only project that knows concrete adapters
 ├─ App          Avalonia views and view models, compiled bindings only
 ├─ Operations   command queue: progress, cancellation, conflicts, undo
 ├─ Core         pure, deterministic logic: sorting, filtering, columns
 ├─ FileSystem   local adapter: native bulk listing, trash, RandomAccess copies
 ├─ Plugins      collectible AssemblyLoadContext host
 └─ Abstractions the shared contract: IFileSystemProvider, results as unions
plugins/ ─ Archives (ZIP, TAR, 7z, RAR) · SFTP · Text viewer · Image viewer · PDF viewer · Word viewer · Workbook viewer · Presentation viewer · Markdown viewer
```

A few rules hold everywhere and are enforced by analyzers and architecture tests:

- **No runtime reflection** in the core. DI, JSON, MVVM and P/Invoke all come from source generators, and the core
  projects are AOT-compatible.
- **Expected I/O outcomes are values, not exceptions.** "Locked", "denied", "conflict" and "not found" are C# 15
  union cases, and every `switch` over them must be exhaustive.
- **No per-item allocations on hot paths.** Structs, spans, `ArrayPool` and `FileSystemEnumerator<T>`; no LINQ.
- **Runtime-async throughout**, and no user-visible string outside the localization catalog.

Every architectural decision is written down with its reasoning in [`docs/adr`](docs/adr) and summarized in
[PLAN.md](PLAN.md).

## Roadmap

| Milestone | Status |
|---|---|
| M0 Scaffolding · M1 Enumeration · M2 Navigation and i18n | ✅ |
| M3 Operations · M4 VFS plugins · M5 SFTP | ✅ |
| M6 Packaging and auto-updates on all three platforms | In progress |
| M7 Indexed search | Only if direct search proves too slow |

## Contributing

Issues and pull requests are welcome. Before you propose a change to the architecture, read [PLAN.md](PLAN.md) and
the ADRs. Performance budgets are never raised to make a build pass: a regression gets investigated. To add a
language, add `lang/<culture>.po`; no code changes are needed (see
[Languages](https://github.com/mchinchilla/TekiumCommander/wiki/Languages) in the wiki).

## License

[MIT](LICENSE). Third-party components keep their own licenses, which ship in the `licenses` folder of every
package.

<p align="center"><sub>Part of the Tekium product family.</sub></p>
