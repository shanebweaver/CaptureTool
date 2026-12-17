# Capture Tool

[![License: MIT](https://img.shields.io/badge/License-MIT-blue)](LICENSE.md)
[![C# 15](https://img.shields.io/badge/C%23-15-blue)](https://dotnet.microsoft.com/en-us/languages/csharp)
[![.NET 11](https://img.shields.io/badge/.NET-11-blue)](https://dotnet.microsoft.com/)
[![Windows App SDK](https://img.shields.io/badge/Windows%20App%20SDK-2.2-blue)](https://github.com/microsoft/WindowsAppSDK)
[![WinUI 3](https://img.shields.io/badge/WinUI-3-blue)](https://github.com/microsoft/microsoft-ui-xaml)

[![Tests](https://github.com/shanebweaver/CaptureTool/actions/workflows/test.yml/badge.svg)](https://github.com/shanebweaver/CaptureTool/actions/workflows/test.yml)
[![Build](https://github.com/shanebweaver/CaptureTool/actions/workflows/build.yml/badge.svg)](https://github.com/shanebweaver/CaptureTool/actions/workflows/build.yml)
[![Publish to Microsoft Store](https://github.com/shanebweaver/CaptureTool/actions/workflows/publish.yml/badge.svg)](https://github.com/shanebweaver/CaptureTool/actions/workflows/publish.yml)
[![codecov](https://codecov.io/gh/shanebweaver/CaptureTool/branch/main/graph/badge.svg)](https://codecov.io/gh/shanebweaver/CaptureTool)

Capture Tool for Windows lets you take screenshots, record your screen, and
capture system audio and microphone input.

Developed by Shane Weaver

[![Get it from Microsoft](https://get.microsoft.com/images/en-us%20light.svg)](https://apps.microsoft.com/detail/9n7w6j13c4w0)

```
winget install 9N7W6J13C4W0 --source msstore
```

![Home screen](StoreAssets/home_light.png)
![Crop mode](StoreAssets/crop-mode_light.png)

## License

Anyone can use Capture Tool at work, including on commercial projects.
Organizations of any size can deploy it internally. You can publish and
sell the work you create with it. Respect the rights of others and obtain
any required consent before recording or sharing.

The [MIT License](LICENSE.md) lets you use, modify, distribute, and sell
Capture Tool's code. Include the copyright and permission notices in all
copies or substantial portions of the software. [Third-party components](THIRD-PARTY-NOTICES.txt)
have their own licenses.

Read the app's [privacy policy](site/privacy.html) and [terms of use](site/terms.html).

## Website

The static website lives in [`site/`](site/) and is published at
[www.shanebweaver.com/CaptureTool/](https://www.shanebweaver.com/CaptureTool/).
It uses plain HTML, CSS, and native web components for the theme selector and
screenshot viewer. There are no packages to install or build steps. Content,
download links, and links to full-size screenshots work without JavaScript.
The Auto/Light/Dark selector shares the personal site's `shane-theme` preference.
The styles keep a local copy of the personal site's color and typography tokens
so deployment does not depend on loading its CSS.

Website images in `site/assets/` are copies of the repository's Store screenshots
and application icon. Update them alongside future app screenshot refreshes.

Generate fresh Home, crop-selection, and edited-image screenshots in both themes,
plus a contact sheet, from an unlocked Windows desktop:

```powershell
.\tools\Update-MarketingScreenshots.ps1
```

The command builds the app, prepares isolated sample data, and captures each scene
from a separate process. See the [screenshot runner documentation](tools/CaptureTool.MarketingScreenshots/README.md)
for prerequisites, output files, and options. Review the generated images before
replacing website or Store assets.

With Python 3 installed, run this from the repository root and open
<http://localhost:8000/>:

```powershell
python -m http.server 8000 --bind 127.0.0.1 --directory site
```

The [Deploy website workflow](.github/workflows/pages.yml) publishes only `site/`
when its files or the workflow change on `main`. It can also be run manually on
`main`. In repository **Settings > Pages**, the publishing source must be
**GitHub Actions**.

The custom domain belongs to the `shanebweaver.github.io` user site; this project
inherits it at `/CaptureTool/`. Keep the project's custom-domain setting empty.
Use relative asset URLs so the page works under that project path and in local
preview. Use `/CaptureTool/` as the canonical spelling; alternate capitalization
should not be assumed to work. A lowercase alias can be added separately through
the personal site's routing.

## Save and clipboard diagnostics

Existing `ct1_output_completed_*` and `ct1_use_case_completed_*` event names remain
unchanged. Additional `ct1_output_diagnostic_{media}_{operation}_{stage}_{reason}`
and `ct1_use_case_diagnostic_{action}_{stage}_{reason}` events distinguish preparation,
destination selection, rendering, writing, provider completion, clipboard publication,
and clipboard persistence failures. Stages and reasons are allow-listed; paths,
exception messages, and raw HRESULTs are kept out of product telemetry. Detailed
exceptions remain in the opt-in local diagnostic log.

Use the existing completion events to calculate failure rates. Diagnostic events
provide context and must not be added to failure totals: a clipboard flush warning
can accompany a successful copy, and a metadata warning can accompany a successful
save. Picker dismissal and superseded clipboard requests count as cancellation.

Clipboard publication waits briefly for activation and retries temporary contention
on the UI thread. A newer copy supersedes older work. Failure notices preserve the
capture and edits and explain how to retry or choose another destination. Manual
image and video writes use storage-provider transactions; video trimming finishes
in an owned scratch file before committing the destination.

For release validation, exercise the installed NativeAOT package without a debugger:
switch focus during capture, hold the clipboard from another process, use an
unavailable or read-only destination, and save through a cloud provider. Compare
failure rates by package version. Keep the `List<IStorageItem>` clipboard projection
and its WinRT registration: substituting an array caused a historical NativeAOT
marshalling regression during the 2.16.1 development window.

## Overlay launch diagnostics

Existing `ct1_use_case_completed_open_capture_overlay_failed` events remain unchanged.
Additional `ct1_overlay_failed_{surface}_{stage}_{reason}` events identify selection,
toolbar, or border failures during screen capture, native window creation, display
affinity, XAML initialization, view loading, and activation. For example,
`ct1_overlay_failed_toolbar_initialize_xaml_wrong_thread` identifies the surface,
operation, and classified native error. Exception details and HRESULTs stay in the
local diagnostic log; event dimensions use a fixed allow-list.

`ct1_overlay_failed_selection_focus_acquire_foreground_unavailable` means the
selection did not acquire foreground focus within two seconds. The selection stays
open so the user can activate it. This diagnostic can accompany a successful launch;
do not add diagnostic counts to completion-event failure totals. Compare these events
by package version to distinguish focus acquisition from initialization failures.

The desktop regression `VideoOverlay_RepeatedOpenBackAndClose_KeepsNavigationUsable`
is enabled with `CAPTURETOOL_RUN_UI_TESTS=1`. It uses isolated app data and exercises
three selection/toolbar/Back/Close cycles without starting a recording.
