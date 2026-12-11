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

The WinUI control uses the existing Win2D dependency to draw bars, a dotted
baseline, elapsed/future styling, and the playback/recording heads. XAML text above
the drawing surface supplies the ruler and status messages, with measurements
at the current text scale passed into the layout model. This avoids allocating a
XAML element for every audio span. Playback caches bar/ruler layout until data or
geometry changes; position updates redraw the head and elapsed styling. Capture
can refresh at up to 20 Hz, independently of audio aggregation. A single automation
peer exposes time; bars never become automation children. Theme resources and
text scaling are resolved by the control. No motion animation is required. The
control neither opens files nor owns a player, capture session, or decoder.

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

Every layer must pass its targeted tests before starting the next. Re-run the
presentation suite for regressions; build the solution after public contracts or
WinUI integration changes. Do not mark product acceptance complete based only on
pure-model tests.

## Starting point and integration dependencies

The original baseline at `4ad5d26d` passes 496 presentation tests. Both ViewModels
expose pixel bars; capture discards callbacks inside a wall-clock 50 ms throttle.
The original editor's nested RIFF reader and captured-history fallback had no
shared timed-data contract. Layer 4a replaces both editor paths, and layer 5a
removes playback scrolling. Capture still uses the previous callback and pixel
projection until the live-data contract is available.

#519 is open and its MP3 decoder is absent from this checkout. This feature must
integrate that work, not add a second decoder or expand into format/export work.
Live CaptureKit callback semantics are a separate integration gate: do not infer
recording-time meaning from an undocumented timestamp or guess the PCM format.

### CaptureKit contract inspection

The pinned CaptureKit.Abstractions 2.0.0 package identifies source commit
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

Layer 4b needs explicit sample encoding and successful-write semantics before it
can promise that live data exactly describes saved media. No CaptureKit files
were modified. The finalized-file adapter reads encoding and timing from the WAV
itself and does not depend on these incomplete live metadata fields.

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
- Layer 4b, #519 integration, capture binding in 5b, and broader layer 6 acceptance
  remain pending. Product acceptance, packaged NativeAOT, broader accessibility/
  scaling, and codec coverage are not claimed complete by these checks.
- Playback polish: fractional timestamps consistently round to two digits, with
  trailing zeroes retained. The playhead triangle remains fully visible at both
  endpoints with physical-pixel-aligned drawing margins. All 570 presentation
  tests pass; desktop checks cover endpoint pixels, waveform alignment, and
  keyboard/drag navigation from playing and paused states.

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
