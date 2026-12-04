# Marketing screenshots

From the repository root on an unlocked Windows desktop:

```powershell
.\tools\Update-MarketingScreenshots.ps1
```

The command builds the current app and runner, creates original sample artwork,
and launches six isolated app instances: Home, crop selection, and edited image
in light and dark themes. CaptureKit takes each window screenshot from the runner
process, using the same Windows capture backend as the MCP server. No MCP server
registration, Python installation, or image service is required.

Requirements: the repository's .NET 11 / Windows build prerequisites and a display
work area of at least **1120 × 800 logical pixels**. Keep the desktop unlocked
throughout the run and avoid interacting with the capture windows. The runner
briefly activates and sizes its own app windows, parks the cursor outside them,
and restores the cursor when the run ends.
Display scaling is preserved and recorded; use the same monitor and scaling for
consistent output dimensions. Windows version, fonts, accent color, and hardware
feature availability can also affect pixels between machines.

Outputs go into a new `artifacts/marketing-screenshots/<run>/` directory:

- `capture-home-light.png`, `capture-crop-light.png`, `capture-edit-light.png`
- The corresponding three `*-dark.png` images
- `contact-sheet.png`: all selected scenes, arranged by theme
- `manifest.json`: source commit and dirty status, executable version/hash,
  dimensions, DPI, language, and scene names
- `fixtures/`: deterministic sample content, generated from `DemoArtwork.cs`
- `sessions/`: isolated app data, logs, and the last captured frame for each scene

```powershell
# Choose an empty output directory, a theme, or a build configuration.
.\tools\Update-MarketingScreenshots.ps1 -OutputDirectory .\artifacts\website-review -Theme Light -Configuration Release

# Reuse the last build while adjusting/reviewing captures.
.\tools\Update-MarketingScreenshots.ps1 -SkipBuild
```

The default builds Debug. `-SkipBuild` must use the same configuration as the
previous build; it captures that executable, which may be older than the source.
The manifest hashes both the executable and managed app assembly actually used. Existing
nonempty output directories are rejected so stale files cannot pass as a new run.
Failure returns a nonzero exit code and preserves diagnostics; `manifest.json`
and the contact sheet are produced only after every requested capture succeeds.

Screenshot mode uses the production renderer, edit commands, and feature flags.
It reuses the UI-test launch path only for storage isolation, language, theme,
single-instance bypass, and startup-prompt suppression. It does not install the
test AI providers or pretend unsupported features are available. Home starts
with three sample captures and fixed dates; the runner waits for all thumbnails
to load. Home's ambient background animation stays at its initial frame in
screenshot mode. The editor selects the central 720 × 480 card from the
1200 × 800 fixture. Crop selection shows the handles;
edited image shows that same crop with crop mode closed. The runner waits for
canvas rendering and multiple stable, nonblank frames before saving each PNG.

Personal app data and running instances are untouched. Each scene's process is
closed in a `finally` block, with a bounded fallback for unsaved-edit prompts.
Website and Store assets are not overwritten or published: review the contact
sheet first, then copy the selected images into their destination repositories.

The checked-in Store screenshots use these names (the edited-image filename is
retained for compatibility with the existing assets):

| Generated scene | Light Store asset | Dark Store asset |
| --- | --- | --- |
| `capture-home-*.png` | `StoreAssets/home_light.png` | `StoreAssets/home_dark.png` |
| `capture-crop-*.png` | `StoreAssets/crop-mode_light.png` | `StoreAssets/crop-mode_dark.png` |
| `capture-edit-*.png` | `StoreAssets/image-flip-rotate_light.png` | `StoreAssets/image-flip-rotate_dark.png` |

This first suite captures the main window only. Capturing screen-selection or
recording overlays would additionally require explicit handling of their
`WDA_EXCLUDEFROMCAPTURE` settings; this tool does not change those settings.
