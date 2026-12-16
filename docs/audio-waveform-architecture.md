# Responsive audio waveform: implementation layers

Tracks [#522](https://github.com/shanebweaver/CaptureTool/issues/522) and its
supporting requirements #523–#526. This document is the development plan and
validation record; the product issues remain the acceptance authority.

## Architecture

```text
Mixed recorded PCM / existing WAV and MP3 decoding
    -> timed, absolute-level envelope (Domain.Audio)
    -> source-scoped waveform preparation (Application.Abstractions.Audio)
    -> immutable source/media/waveform state (Presentation.Features.Audio)
    -> responsive layout and interaction model (Presentation.Features.Audio)
    -> shared WinUI waveform control
    -> navigation intents -> page/media adapter -> confirmed media position
```

Audio data contains non-overlapping half-open recording-time spans and normalized
linear peaks. A peak of zero means measured silence; an absent span means unknown
data. There is no per-file normalization. Decoders and recording adapters supply
time; neither a UI timer nor the number of notifications establishes time. A peak
represents its whole source span, so preparation should use spans at most 50 ms
where practical. Summarizing cannot reconstruct timing within a source span.

The immutable envelope copies its inputs and indexes range maxima and coverage.
Layout can preserve brief peaks without rescanning the entire recording on every
frame. Its cost is O(bars * log(source spans)), and storage is O(source spans).
At 50 ms, two hours contains 144,000 spans. The initial target is under 16 MiB of
envelope storage for that case, at most 2,048 displayed bars and 64 ruler labels.
These are implementation budgets, not claims about measured native rendering.
The WAV preparation adapter caps its envelope at 262,144 spans, coarsening longer
files while retaining peaks, and streams PCM through a 64 KiB buffer. Future
decoder integrations must preserve these bounds. The editor's shared control
queries these spans directly and creates at most 2,048 drawing bars; the editor
ViewModel no longer projects a pixel object for each source span.

The page's state distinguishes source identity, mode, known duration, confirmed
position, media state, and waveform availability. A preparation request carries
the source generation; cancellation and a generation check are both required,
including when the same path is reopened. Waveform failure never changes media
readiness. A valid media duration permits navigation with no envelope. Empty data
must not silently become a successful silent waveform.

Geometry belongs to the shared control's layout model. Playback maps exactly
zero through the confirmed duration to the available width. Capture uses 48 DIPs
per second with a centered head: wider views expose more history. Negative time
has no labels or bars, future time has no bars, and pause simply retains the same
media-time position. The initial compact/standard/spacious thresholds are 480 and
960 DIPs. Bar spacing and ruler density change at those thresholds. Actual label
measurement at the active font/text scale governs collision avoidance; endpoints
take precedence over intermediate labels. Very narrow surfaces require a stacked
endpoint treatment, not overlapping labels.

All waveform timestamps share one formatter. Fractional seconds round to two
digits and retain trailing zeroes (15.3 becomes 0:15.30); whole-second labels stay
compact. Rounding affects text only, including duration endpoints and hover
previews, and never changes the underlying time or geometry. Ruler intervals do
not imply precision finer than a hundredth of a second.

The drawing surface extends slightly beyond both timeline endpoints so the
playhead triangle remains whole. This margin snaps to physical pixels; drawing
coordinates and accessibility bounds retain the original timeline alignment.

The interaction model owns preview time and the original position/play state of
a gesture. It emits begin/commit/cancel intents; the page adapter pauses, seeks,
and restores transport state. Only media acknowledgements update the confirmed
position. Resize cannot emit an intent or reset an active preview. Source change
abandons the old gesture without resuming the old media. Unknown duration and
unavailable media prohibit navigation. Keyboard and accessibility requests use
the same clamping rules as pointer input.

The WinUI adapter assigns each pointer gesture to its first contact and consumes
additional contacts so their default handling cannot steal focus or end the
gesture. During a drag it tracks horizontal movement in physical screen space.
Stationary touch updates and release after reflow retain the preview time; only
new horizontal movement maps through the resized viewport. Pointer cancellation
and focus loss restore the original position and transport state.

The WinUI control uses the existing Win2D dependency to draw bars, a dotted
baseline, elapsed/future styling, and the playback/recording heads. XAML text above
the drawing surface supplies the ruler and status messages, with measurements
at the current text scale passed into the layout model. This avoids allocating a
XAML element for every audio span. Playback caches bar/ruler layout until data or
geometry changes; position updates redraw the head and elapsed styling.

Capture publishes accepted audio at up to 20 Hz, independently of display motion.
Its bars use fixed recording-time intervals, so completed peaks translate without
being regrouped into screen columns. The renderer caches five-second Win2D tiles
and redraws only tiles receiving new audio. History tiles outside the visible
window are disposed. Ruler labels are reused with one tile of overscan on each
side, and text measurement occurs when that range or the geometry changes.

The Windows compositor applies the same translation to history and ruler text,
beneath a stationary head. A presentation-only clock starts with a 100 ms buffer
and is capped by confirmed recorded frames. Each publication retargets a short
linear segment from the compositor's actual current value to accepted audio.
This preserves continuity while preventing a long-running animation clock from
drifting away from the recording. Tile and label anchors also use compositor
translations, avoiding independent XAML layout rounding at fractional scaling.
If samples stop arriving, scrolling freezes at the last recorded frame. A moderate
backlog catches up at a nominal rate of up to 1.25×. A gap of more than one second
resynchronizes the view to recent confirmed audio. Pause and finalization settle
at the exact recorded position. The control resets the local coordinate origin
about once a minute to retain precision in long recordings. Unloading the control
or changing the source clears the previous animation.

A single automation peer exposes authoritative recorded/media time; animated
presentation time never emits seek intents or accessible tick notifications.
Bars never become automation children. Theme resources and text scaling are
resolved by the control. The control neither opens files nor owns a player,
capture session, or decoder.

## Delivery and gates

1. **Timed data**: immutable envelope, coverage-aware peak queries, cancellable
   format-neutral preparation contract. Test silence versus gaps, peaks at bin
   boundaries, defensive copying, malformed input, and the two-hour case.
2. **Responsive layout**: pure viewport, peak aggregation, and ruler layout.
   Test exact endpoints, 19.14-second reference times, compact/spacious density,
   gaps, two-hour data, text measurement, and centered capture history.
3. **State and navigation**: source-scoped state plus silent drag and keyboard
   intents. Test commit/cancel, playing/paused restoration, source replacement,
   unknown duration, media failure, and resize during a gesture.
4. **Preparation adapters and ViewModels**:
   - **4a, finalized files**: extract the existing WAV reader behind the timed
     contract; add source generations, cancellation, media-state projection, and
     independent waveform status/retry. Remove the editor's untimed history
     shortcut; finalized media is authoritative. Replace the adapter with #519's
     Windows decoder for WAV/MP3 once that implementation is available.
   - **4b, live capture**: verify CaptureKit's timestamp, PCM format, saved-mix
     callback, and pause semantics before adapting live data. Aggregate every
     accepted audio frame before throttling UI notifications.
5. **Shared control and page integration**:
   - **5a, playback**: draw the envelope with Win2D and measured XAML ruler labels;
     remove editor pixel bars and the duplicate transport slider. Keep transport
     actions and position/duration readouts. Wire pointer, keyboard, accessibility,
     and transcript navigation through the shared state and intent model.
   - **5b, capture**: bind the capture page to the same control after 4b provides
     trustworthy timed live data. Remove the capture ViewModel's pixel projection.
6. **Windows acceptance**: UI automation plus visual/manual checks for pointer,
   touch, keyboard, screen reader, themes, minimum/default/maximized layouts,
   details-pane resizing, display/text scaling, and packaged NativeAOT. Exercise
   microphone/system mixes, mute, pause, cancel, finalization, WAV and mono/stereo
   CBR/VBR MP3. Coordinate codec compatibility evidence with #521.
   - **6a, status and accessibility**: expose recording state without depending on
     color, distinguish visualization loss from capture failure, and provide
     readable accessible time/state without announcements on every display tick.
     Check the recording page at the current minimum window size, and retain
     existing playback/capture interaction regression coverage.
   - **6b, touch and interruption**: exercise actual Windows touch frames for
     silent drag, stationary resize/release, additional contacts, cancellation,
     focus loss, silence taps, and boundary clamping from playing/paused states.
     Keep capture touch interaction observational and verify the same stationary
     resize/release behavior with a mouse.
   - Subsequent gates cover themes and scaling, manual screen-reader behavior,
     packaged NativeAOT, and real source mixes; MP3 integration depends on #519.

Every layer must pass its targeted tests before starting the next. Re-run the
presentation suite for regressions; build the solution after public contracts or
WinUI integration changes. Do not mark product acceptance complete based only on
pure-model tests.

## Starting point and integration dependencies

The original baseline at `4ad5d26d` passes 496 presentation tests. Both ViewModels
expose pixel bars; capture discards callbacks inside a wall-clock 50 ms throttle.
The original editor's nested RIFF reader and captured-history fallback had no
shared timed-data contract. Layer 4a replaces both editor paths, and layer 5a
removes playback scrolling. Live capture now consumes accepted-frame metadata
and uses the same timed control.

#519 is open and its MP3 decoder is absent from this checkout. This feature must
integrate that work, not add a second decoder or expand into format/export work.
Live CaptureKit callback semantics are a separate integration gate: do not infer
recording-time meaning from an undocumented timestamp or guess the PCM format.

### CaptureKit contract inspection

The originally pinned CaptureKit.Abstractions 2.0.0 package identifies source commit
`debe1ef1da86d59528c3f791f3a711a63f18829d`. Inspection of that revision found:

- `AudioSampleData` exposes frame count, sample rate, channels, bits per sample,
  and a timestamp, but no integer/float encoding discriminator. Both PCM32 and
  float32 are supported by the native mixer, so bits per sample cannot decide.
- `WindowsAudioCaptureSession::SetupAudioCallback` delivers the mixed buffer
  after attempting to write it. Paused/inactive sessions skip the callback. A
  failed write disables capture but still delivers that buffer to subscribers.
- `WindowsWaveSinkWriter::WriteAudioSample` ignores the supplied timestamp and
  appends sample bytes. Saved recording time therefore follows accepted frames
  divided by sample rate, rather than wall time or the callback timestamp.
- The WAV writer omits padding after a final odd-length data chunk. The extracted
  reader accepts that producer convention and still validates payload bounds.

CaptureKit commit `426e53b` supplies the missing contract through the additive
`IRecordedAudioCaptureSession.SampleRecorded` event. It identifies PCM versus
float (including extensible valid-bit precision), numbers only accepted frames,
excludes pause time, and drains callbacks on stop/unregistration. Failed writes
stop publication and report failure from `Stop()`. Existing callback layouts are
unchanged. The finalized-file adapter still reads encoding and timing from the WAV
itself; live display history is never a substitute for the finalized file.

### Live capture integration

`WindowsAudioRecorder` consumes the borrowed native buffer synchronously. It splits
large buffers on 50 ms frame boundaries, measures every channel, and forwards
`AudioCaptureFrameBlock` values with the recording identity. No raw pointers reach
the UI. Unsupported formats and nonfinite samples produce unknown spans, not
invented silence; 32-bit encoding is never inferred from sample values.

The workflow announces its source identity before native Start can emit a buffer.
It forwards accepted frames during Resume and finalization, including frames that
arrive before the corresponding UI state update. Stale recording identities are
rejected in the recorder, workflow, and presentation session.

`AudioWaveformCaptureBuffer` keeps at most five minutes / 8,192 recent bins. Every
accepted frame is aggregated before a 20 Hz display timer requests publication;
at most one UI publication is queued. The capture clock uses the accepted frame
position divided by sample rate. Pause preserves that position, finalization holds
the last view, and cancellation/failure/restart invalidate queued work. Waveform
failure does not stop recording or its clock. The capture page uses the shared
control at 48 DIPs/second with a centered head and no seeking. The old untimed
history service, bar ViewModel, sample-format heuristic, and wall-clock timer are
removed.

### Status and accessibility

The capture page projects ready/recording/paused/finalizing/failed state as
localized text and changes the pause action to Resume when appropriate. Loading
and missing waveform data are separate from recording errors. The capture session
tracks missing accepted-frame measurements independently of bounded display
history, so normal history eviction does not produce a false warning. Cancelling
or starting a new source clears that history and its warning together.

The shared automation peer exposes capture as an enabled, read-only text readout,
and playback as the existing keyboard-accessible range. It supplies localized
state through ItemStatus and formatted recorded time or position/duration through
a read-only Value pattern alongside the numeric RangeValue seeking pattern.
WinUI automatically announces changes to ItemStatus, so running time must never
be part of that property.
Time remains queryable during recording/playback; only media-state transitions
and explicit seeks raise accessibility property-change events. Bars and ruler
labels remain absent from the automation children. Automated UIA checks verify
these contracts; they do not replace a full manual screen-reader acceptance pass.

### Local CaptureKit packages

This branch references **2.1.0-waveform.1**, a local preview, not a published NuGet
release. Build the native assets from CaptureKit commit `426e53b`, then pack both
managed projects with `-p:CaptureKitVersion=2.1.0-waveform.1 -o artifacts/packages`.
Restore CaptureTool using the preview directory as an additional source:

```powershell
dotnet restore CaptureTool.slnx "-p:RestoreAdditionalProjectSources=<CaptureKit checkout>/artifacts/packages"
```

The repository's normal NuGet source remains configured. A clean checkout/CI needs
these local packages until matching versions of both CaptureKit packages are
published and the central version is updated. Local integration does not publish
packages or change the release version in CaptureKit.

## Validation record

- Baseline: 496 presentation tests pass (Release, x64).
- Layer 1: timed envelope and the format-neutral preparation contract implemented;
  11 targeted tests pass, including the two-hour allocation budget and randomized
  comparisons against a linear peak/coverage reference.
- Layer 2: responsive viewport, aggregation, and measured ruler layout implemented;
  12 tests pass, including two-hour layout allocation below 256 KiB at 1,200 DIPs
  and preserved peaks near both recording endpoints.
- Layer 3: immutable source/media/waveform state and navigation intents implemented;
  26 targeted tests pass, including silent preview, commit/cancel, source changes,
  unavailable data/media, resize, and keyboard boundaries.
- Foundation checkpoint: all 545 presentation tests pass (49 new cases), with a
  clean Release/x64 solution build. Committed as `b78209c2`.
- Fetched and merged `origin/main` at `1b24e0d7` (adaptive Settings, #531), with no
  conflicts. Merge checkpoint `a7d35bf0` passes all 553 presentation tests.
- Layer 4a: the editor now consumes timed WAV data through
  `IAudioWaveformSource` and `AudioWaveformSessionViewModel`. Generation checks run
  inside dispatched publication callbacks, including reopening the same path.
  Unload/dispose cancels reads, and each media open owns a player whose queued
  events cannot confirm a different source. Waveform retry preserves media state.
- Reader tests cover absolute PCM8/16/24/32 and float32 levels, extensible headers,
  mono/stereo frame timing, short reads, cancellation, truncated data, CaptureKit's
  unpadded final byte, and bounded five-hour envelopes with the final peak intact.
- Session/editor tests cover same-path reopen, cancellation-ignoring providers,
  already-queued stale results, disposal, failure/retry while playing, and distinct
  empty/partial/silent data. A decoded duration alone does not enable seeking.
- Desktop checks preserve 0.0-pixel alignment error at all three widths. A real
  malformed RIFF fixture that Windows can play independently exercises waveform
  failure and retry without resetting the confirmed five-second media position.
  Four existing audio/video About-and-back navigation cases also pass.
- Final layer 4a regression: 562 presentation tests, 466 infrastructure tests
  (including 18 reader cases), and six desktop cases pass. The full Release/x64
  solution build finishes with zero warnings and zero errors.
- Layer 5a rendering gate: all 560 presentation tests pass after removing two
  obsolete pixel-projection tests. Pulse alignment and waveform-only retry pass
  against the shared renderer; peak centers are within 3.5 physical pixels of the
  head at the three tested widths. Range-based seeking and fitted overviews also
  pass for 19.14-second and two-hour WAV files.
- Windows Media Foundation confirms an interior seek in the 10 ms WAV fixture at
  zero. The short-clip check follows that confirmed clock position when checking
  the rendered head, rather than requiring sub-frame native seek precision.
- Layer 5a interaction checks pass from both playing and paused states: silent
  drag preview, commit, Escape cancellation, resize during drag, silence clicks,
  boundary clamping, keyboard increments, and Home/End. The desktop checks also
  verify one accessible time control, preview readouts, exact natural-end display,
  replay, and details-pane resizing without a seek.
- Final layer 5a regression: 560 presentation tests and all 17 targeted desktop
  cases pass. The desktop set includes transcript navigation, recording rename,
  hidden media tabs, and audio/video About-and-back navigation. The Release/x64
  solution build finishes with zero warnings and zero errors. Test input now uses
  a single click for Home's single-click recording action, actual pointer movement
  for captured drags, and extended-key flags for Shift+Arrow.
- Playback polish: fractional timestamps consistently round to two digits, with
  trailing zeroes retained. The playhead triangle remains fully visible at both
  endpoints with physical-pixel-aligned drawing margins. All 570 presentation
  tests pass; desktop checks cover endpoint pixels, waveform alignment, and
  keyboard/drag navigation from playing and paused states.
- Layers 4b and 5b: CaptureTool consumes the local CaptureKit
  `2.1.0-waveform.1` packages and binds the live page to the shared control.
  Adapter tests distinguish declared integer/float encodings, preserve short
  peaks and frame offsets, and reject malformed descriptors before reading
  native memory. Session tests cover coalesced publication, stale callbacks,
  pause/resume, final in-flight frames, cancellation, failure, and disposal.
  The two-hour capture-buffer test retains bounded recent history without
  allocating per appended block.
- A real CaptureKit/Windows integration test runs two recordings with microphone
  and system content disabled. Accepted silent frames remain contiguous through
  pause/resume, restart at zero, and exactly match the finalized WAV data size.
  No frames arrive after stop. This checks the local package's native/managed
  boundary and writer timing without recording user audio.
- Five desktop cases pass: live pulse alignment at widths 720/1100/1400, frozen
  pause and read-only capture interaction, discard-confirmed cancel/restart,
  successful finalization with matching playback duration, recoverable stop
  failure, and existing playback alignment/navigation from paused/playing states.
  Live pulse fixtures replace only the CaptureKit service boundary; the production
  recorder, workflow, ViewModels, file reader, and WinUI control remain in use.
- Final live integration regression: 589 presentation tests, 476 application
  tests, 63 Windows capture tests (including the real native integration), and
  all five targeted desktop cases pass. The Release/x64 solution build finishes
  with zero warnings and zero errors. CaptureKit commit `426e53b` is local and
  clean; no package has been published.
- #519 decoder integration and broader layer 6 acceptance remain pending.
  Packaged NativeAOT, manual microphone/system mixes, broader accessibility/
  scaling, and codec coverage are not claimed complete by these checks.
- Live integration checkpoint committed as `f394b291` before beginning layer 6a.
- Layer 6a: localized capture status, Pause/Resume action names, loading/missing
  visualization notices, and accessible state/formatted time are implemented.
  Four new model tests cover state transitions, notification stability, missing
  data versus verified silence, localization, restart cleanup, and normal history
  eviction without a warning. All 593 presentation tests pass.
- Windows UIA tests initially detected 15–16 ItemStatus notifications during
  half a second of recorded time. Keeping ItemStatus limited to media state and
  exposing formatted time through a read-only Value pattern eliminates these
  repeated notifications. Tests now verify quiet recording and playback ticks,
  pause-state notifications, explicit seek notifications, and queryable time.
- Eight desktop cases pass, including normal/missing live visualization, capture
  and playback alignment, failure/retry, pause/cancel/restart, and playing/paused
  keyboard/drag navigation. Capture status and warnings fit at 500×374, 720×540,
  and 1100×760 requested window sizes without changing paused time. The unavailable
  live visualization fixture still finalizes into playable, seekable audio.
- The layer 6a Release/x64 solution build and updated desktop test build finish
  with zero warnings and zero errors. Manual screen-reader behavior, touch,
  themes/text/display scaling, packaged NativeAOT, real mixed-source acceptance,
  and #519/#521 codec integration remain subsequent gates. No NuGet publication
  or remote branch changes were made.
- Status/accessibility checkpoint committed as `98ae2db6` before layer 6b.
- Layer 6b: actual Windows touch injection reproduced a second-contact release
  stealing focus and canceling the first drag. The control now consumes extra
  contacts. Stationary touch updates and pointer release after resize retain the
  selected time instead of mapping it again through the changed geometry.
- Playing and paused touch cases pass for silence taps, silent preview, held
  resize/release, additional fingers, OS cancellation, focus loss, and endpoint
  clamping. Mouse cases also commit the preserved preview after a stationary
  resize/release. Capture touch taps and drags remain read-only at three widths.
  The touch driver maintains stationary contacts on a timer and applies physical
  pixel DPI awareness on that thread; these checks ran at 125% display scaling.
- All 593 presentation tests pass. Six playback desktop cases pass, including
  alignment, failure/retry, mouse/keyboard navigation, and touch. Four live cases
  pass after correcting fixture setup to invoke Home's recording button through
  UIA; a background-window click had initially prevented navigation. The live
  set retains quiet accessible ticks, missing-visualization handling, pause,
  cancel/restart, finalization, and stop-failure coverage.
- The full Release/x64 solution build and final desktop-test build finish with
  zero warnings and zero errors. Broader theme/text/display-scale acceptance,
  manual screen-reader behavior, packaged NativeAOT, real mixed-source recording,
  and #519/#521 integration remain pending. Packages remain local.
- Smooth capture follow-up: fixed recording-time bins, cached five-second tiles,
  reused ruler labels, and compositor translation replace the stepped capture
  redraw. Seven new model cases cover stable peaks at three widths, interpolation,
  jitter, starvation, bounded catch-up, pause/resume, source changes, long-recording
  precision, and suspension recovery. All 600 presentation tests pass.
- Three desktop motion cases sample presented screen pixels under regular and
  uneven (10–65 ms) callback delivery and during a recording crossing one minute.
  They check movement between publications, no backward jumps or prolonged holds,
  synchronized ruler text, and exact paused alignment. The final runs measured
  137–143 distinct peak positions over approximately 1.2 seconds at 125% display
  scaling; ruler/peak movement differed by at most 1.12 physical pixels. These are
  screen measurements, not a claim that every device sustains a particular FPS.
- The longer motion check exposed drift when relying on a continuous animation
  clock. Short segments retargeted from the compositor's actual current value
  keep motion synchronized to newly accepted audio. Subpixel tile/label anchors
  also remain in the compositor, avoiding separate XAML layout rounding.
- Final scrolling regression: all 600 presentation tests and 13 desktop cases
  pass (three motion cases plus the ten existing playback, capture, accessibility,
  mouse/keyboard, and touch cases). The full Release/x64 solution build finishes
  with zero warnings and zero errors.

## Playback alignment correction in the existing editor

A reported audio/playhead mismatch was reproduced with a ten-second WAV containing
pulses centered at each whole second. Paused at exactly five seconds, the fifth
pulse appeared 13, 50, and 29.5 physical pixels ahead of the head at window widths
of 1,100, 800, and 1,400 pixels on the test desktop. This demonstrates a geometry
error independently of playback refresh latency or capture callback timing.

The existing ItemsRepeater measured bars on the display's physical-pixel grid,
while track length and the playhead used fractional, unsnapped widths. Rounding
accumulated over the bars. The correction snapped bar width and spacing once using
the current rasterization scale and used that same pitch for the track and its
time mapping. Display-scale changes also recomputed the layout. The playback clock
and recording data were unchanged by this correction.

`AudioWaveform_KnownPulsesAlignWithPlaybackPosition` is an isolated desktop
regression that compares the actual rendered pulse and playhead pixels at all
three widths. Its four-pixel tolerance covers antialiasing and the narrow bar/head
artwork. It failed before the correction and measured 0.0 pixels of error at all
three widths afterward. Layer 5a subsequently replaced that editor renderer with
the shared control. The historical zero-error
measurements above describe the corrected ItemsRepeater; the shared renderer
instead aggregates timed intervals to bounded display detail.
