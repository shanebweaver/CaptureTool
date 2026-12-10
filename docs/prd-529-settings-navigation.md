# Settings navigation and modularization

Issue: [#529 — NavigationView for SettingsPage](https://github.com/shanebweaver/CaptureTool/issues/529)

## Problem and outcome

Settings currently contains roughly 1,200 lines of XAML and an 850-line view model
with more than 30 constructor dependencies. Users must scroll through unrelated
settings, and changes in one area require editing the same large files.

Replace the long page with an adaptive NavigationView and independently maintained
settings areas. Preserve every existing setting, persistence behavior, accessible
name, feature gate, confirmation, and application navigation entry point.

## Information architecture

| Destination | Contents | View model / view |
| --- | --- | --- |
| General (initial selection) | Default capture mode, capture and edit discard warnings, Store review and reminders | GeneralSettingsViewModel / GeneralSettingsView |
| Screenshots | Cursor inclusion, automatic copy, automatic save and destination folder | ScreenshotSettingsViewModel / ScreenshotSettingsView |
| Video | Default device audio, automatic copy, automatic save and destination folder | VideoSettingsViewModel / VideoSettingsView |
| Audio | Default device audio, automatic copy, automatic save and destination folder | AudioSettingsViewModel / AudioSettingsView |
| Appearance | Theme, restart notice; language and its restart notice in Debug only | AppearanceSettingsViewModel / AppearanceSettingsView |
| Privacy | Existing local AI consent and metadata deletion, optional usage data | PrivacySettingsViewModel / PrivacySettingsView |
| Advanced | Temporary files and application-wide Restore defaults | AdvancedSettingsViewModel / AdvancedSettingsView |

Keep folder preferences beside the capture behavior they affect. Keep privacy in
one destination that remains available even when local AI is unsupported. Preserve
the shared CaptureMemoryViewModel observer; section navigation must never create,
dispose, or restart the application-level analysis service.

## Interaction and layout

- Use a flat left NavigationView with `PaneDisplayMode="Auto"`. Its native expanded,
  compact, and minimal modes preserve space in narrow windows. Keep item icons and
  localized labels, keyboard navigation, selection indication, and accessible names.
- Retain a fixed Settings title and Back button above the navigation control. Back
  leaves Settings through the existing use case; changing areas does not add app
  navigation history. Hide NavigationView's redundant built-in Settings/Back items.
- Each destination displays only its own content in a vertically scrollable area
  with a readable maximum width and no horizontal scrolling. Cache section views
  for the lifetime of the Settings page so switching preserves their scroll state.
- In minimal mode, show the selected destination in NavigationView's header so the
  menu button has its own space above the content. Invoking the current destination
  also dismisses an overlaid pane.
- Start every new visit to Settings on General. Switching sections never saves a
  preference, loses a pending change, or reloads theme/language collections.
- Retain existing background/theme/high-contrast styling and card contents.
- Add localized destination labels for every currently supported locale; preserve
  existing setting resource identifiers and UI Automation identifiers.
- Restore defaults stays in Advanced, uses the existing application use case, and
  refreshes every section only after success. It does not change the selected area.
  A failed restore leaves displayed state unchanged.

NavigationView reference: [Microsoft Learn](https://learn.microsoft.com/en-us/windows/apps/design/controls/navigationview).

## Architecture and boundaries

SettingsPage becomes a small navigation host with explicitly constructed, typed
UserControls rather than a second Frame/navigation stack. This keeps section views
out of application routing and avoids reflection-based view selection under AOT.

SettingsPageViewModel composes seven injected section view models. It owns the page
load/disposal lifecycle, Back, and refresh coordination after a successful reset.
Section view models own only their settings, commands, and dependencies. The
Advanced section signals a successful reset to the host; it does not depend on
other sections. Privacy receives the existing singleton CaptureMemoryViewModel
without taking ownership of its lifetime. Section views receive their typed view
models from the page; they do not resolve their own copies from a service locator.

Initialize section state before creating bound controls. Guard control event
handlers against initial binding updates, and restore the committed control value
after an asynchronous mutation fails. Refresh theme/language selections without
duplicating options or causing settings writes.

## Implementation sequence and confidence gates

1. Inventory current bindings, commands, resource IDs, tests, and feature gates;
   record this PRD before implementation.
2. Extract section view models and DI registrations. Keep existing application
   use cases and persisted setting definitions unchanged. Move regression tests
   to the composed API and cover successful/failed cross-section reset, collection
   stability, and shared-observer ownership.
3. Extract matching XAML/UserControls and handlers, retaining each setting's
   content. Introduce the NavigationView host, view cache, localized menu labels,
   and stable navigation/content automation IDs.
4. Update existing desktop tests to select the destination before accessing a
   moved control. Add navigation coverage for every destination, keyboard access,
   narrow/expanded layouts, switching with state retention, reset, and Back.
5. Run presentation and application tests, compile the WinUI app in Debug and
   Release, and run targeted isolated desktop tests where the desktop is available.
   Inspect screenshots of expanded/narrow and light/dark layouts. Check localized
   labels and Release's hidden language section. Record any unavailable checks.

## Acceptance criteria

- All controls in the inventory above remain reachable and preserve existing
  committed-value, folder-picker, consent, review, restart, and reset behavior.
- Each navigation area has a separate XAML view and view model with its own
  dependencies; the host contains no area-specific settings mutation logic.
- Only the selected area's content is in the visual tree. Cached controls reflect
  reset changes when revisited, and switching causes no persistence calls.
- General is selected initially. Every destination works with pointer/keyboard,
  long localized labels, and adaptive pane modes. Back returns to the previous
  application screen without traversing settings destinations.
- Successful reset refreshes all settings areas; failed reset preserves state.
  Language/theme options do not accumulate on refresh. Local AI's shared observer
  survives leaving Settings, and unsupported AI controls keep their current gates.
- Existing regression coverage passes through the new section API; WinUI XAML
  compilation succeeds with warnings treated according to repository policy.

## Scope limits

No new settings, search, deep links, stored section selection, capture-service
changes, persistence schema migration, or new navigation framework. The language
feature remains Debug-only. Existing reset semantics and confirmations remain in
the application layer.

## Validation record

Implemented on 2026-12-10. SettingsPage.xaml is now 195 lines and
SettingsPageViewModel.cs is 79 lines. Each of the seven destinations has a separate
typed view and view model. Every original XAML binding and resource ID was retained;
all seven navigation labels exist exactly once in each of the six resource locales.

Completed checks:

- Presentation tests: **504 passed** (`dotnet test tests/CaptureTool.Presentation.Tests/CaptureTool.Presentation.Tests.csproj -p:Platform=x64`).
- Application tests: **475 passed** (`dotnet test tests/CaptureTool.Application.Tests/CaptureTool.Application.Tests.csproj -p:Platform=x64`).
- Debug and Release x64 WinUI builds passed. The final desktop test build has no
  warnings or errors.
- Release x64 NativeAOT publish passed, including all seven compiled section views.
  `.github/scripts/assert-native-aot-log.ps1` accepted only its four documented
  Betalgo dependency warnings; no new trimming/AOT warnings were reported.
- The navigation desktop scenario passed in **English and German**, against both
  the Debug app and the published NativeAOT app. It covers every area, localized
  names, keyboard navigation, inactive content removal, no writes during navigation,
  persistent section state and scroll position, theme changes, Debug-only language
  controls, compact/minimal resizing, no menu/header overlap, dismissal of the pane
  when invoking the current area, cross-section reset, Back, and initial selection
  on a later visit.
- Seven affected desktop regression cases passed: screenshot-cursor persistence,
  capture-mode persistence, AI compatibility with legacy OCR and with no supported
  AI, consent/metadata deletion after navigation, idle consent across restart, and
  unavailable-storage observation. The last scenario's pre-existing assertion was
  corrected to expect consent **off**, matching its fixture with no saved consent
  and the subsequent explicit-enable step.
- Inspected expanded/light, compact/dark, minimal/dark, localized German, and
  NativeAOT Appearance screenshots. Review caught and fixed the minimal-mode menu
  overlap before completion. Artifacts are under `artifacts/settings-navigation/`;
  desktop results are in `tests/CaptureTool.UiTests/TestResults/settings-529-*.trx`.
- `git diff --check` passed. XML parsing and binding/resource inventory checks passed.

Remaining validation limits:

- `CaptureOnboarding_SharedConsentAndIndependentOcr("en-US")` timed out twice while
  checking the clipboard for `OCR MODE`, before that scenario first opens Settings.
  Its later settings steps could not be exercised by this test. The separate consent,
  deletion, compatibility, persistence, and navigation scenarios above passed.
- ARM64 execution and a live desktop high-contrast switch were not exercised. The
  original high-contrast resource dictionary remains intact; NavigationView uses
  its standard theme resources.
