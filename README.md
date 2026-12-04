# Capture Tool

[![License: Polyform Noncommercial](https://img.shields.io/badge/License-PolyForm%20Noncommercial-blue)](https://polyformproject.org/licenses/noncommercial/1.0.0/)
[![C# 15](https://img.shields.io/badge/C%23-15-blue)](https://dotnet.microsoft.com/en-us/languages/csharp)
[![.NET 11](https://img.shields.io/badge/.NET-11-blue)](https://dotnet.microsoft.com/)
[![Windows App SDK](https://img.shields.io/badge/Windows%20App%20SDK-2.2-blue)](https://github.com/microsoft/WindowsAppSDK)
[![WinUI 3](https://img.shields.io/badge/WinUI-3-blue)](https://github.com/microsoft/microsoft-ui-xaml)

[![Tests](https://github.com/shanebweaver/CaptureTool/actions/workflows/test.yml/badge.svg)](https://github.com/shanebweaver/CaptureTool/actions/workflows/test.yml)
[![Build](https://github.com/shanebweaver/CaptureTool/actions/workflows/build.yml/badge.svg)](https://github.com/shanebweaver/CaptureTool/actions/workflows/build.yml)
[![Publish to Microsoft Store](https://github.com/shanebweaver/CaptureTool/actions/workflows/publish.yml/badge.svg)](https://github.com/shanebweaver/CaptureTool/actions/workflows/publish.yml)
[![codecov](https://codecov.io/gh/shanebweaver/CaptureTool/branch/main/graph/badge.svg)](https://codecov.io/gh/shanebweaver/CaptureTool)

Capture, edit, and share screenshots—fast.

Capture Tool is a lightweight and efficient screen capture utility designed for Windows. Whether you're grabbing a quick screenshot or preparing an image for sharing, Capture Tool helps you get it done with ease.

Developed by Shane Weaver

[![Get it from Microsoft](https://get.microsoft.com/images/en-us%20light.svg)](https://apps.microsoft.com/detail/9n7w6j13c4w0)

```
winget install 9N7W6J13C4W0 --source msstore
```

![Home screen](StoreAssets/home_light.png)
![Crop mode](StoreAssets/crop-mode_light.png)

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
