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
Future decoder work must impose a source-span budget (coarsen longer files while
retaining peaks) and stream PCM instead of buffering an entire decoded file.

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

The interaction model owns preview time and the original position/play state of
a gesture. It emits begin/commit/cancel intents; the page adapter pauses, seeks,
and restores transport state. Only media acknowledgements update the confirmed
position. Resize cannot emit an intent or reset an active preview. Source change
abandons the old gesture without resuming the old media. Unknown duration and
unavailable media prohibit navigation. Keyboard and accessibility requests use
the same clamping rules as pointer input.

The WinUI control will use the existing Win2D dependency to draw bars, a dotted
baseline, elapsed/future styling, and the playback/recording heads. XAML text above
the drawing surface will supply the ruler and status messages, with measurements
at the current text scale passed into the layout model. This avoids allocating a
XAML element for every audio span. Playback caches bar/ruler layout until data or
geometry changes; position updates redraw the head and elapsed styling. Capture
can refresh at up to 20 Hz, independently of audio aggregation. A single automation
peer exposes time; bars never become automation children. Theme resources and
text scaling are resolved by the control. No motion animation is required. The
control will neither open files nor own a player, capture session, or decoder.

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
4. **Preparation adapters and ViewModels**: consume the timed contract using
   #519's existing Windows decoder for WAV/MP3. Verify CaptureKit's timestamp,
   PCM format, saved-mix callback, and pause semantics before adapting live data.
   Aggregate every audio callback before throttling UI notifications. Remove the
   untimed capture-history shortcut; finalized decoded media is authoritative.
5. **Shared control and page integration**: bind both pages to the same control;
   remove pixel bars from ViewModels and the duplicate transport slider. Keep
   transport readouts/actions. Add independent waveform loading/error/retry,
   cancellation on unload, stale media-event guards, and transcript navigation.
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

The baseline at `4ad5d26d` passes 496 presentation tests. Both current ViewModels
expose pixel bars; capture discards callbacks inside a wall-clock 50 ms throttle.
The editor's nested RIFF reader and captured-history fallback have no trustworthy
shared timed-data contract. Long playback can scroll. These paths remain active
until their replacement has passed its integration gate.

#519 is open and its MP3 decoder is absent from this checkout. This feature must
integrate that work, not add a second decoder or expand into format/export work.
Live CaptureKit callback semantics are a separate integration gate: do not infer
recording-time meaning from an undocumented timestamp or guess the PCM format.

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
- Final regression run: all 545 presentation tests pass (49 new cases).
- Full Release/x64 solution build passes with zero warnings and zero errors.
- No production pages consume these new types yet. Async preparation cancellation
  and stale-result publication guards belong to layer 4; a source identity in an
  intent is not itself a decoder cancellation mechanism.
- Layers 4–6: pending; no product acceptance checkboxes are complete yet.

## Playback alignment correction in the existing editor

A reported audio/playhead mismatch was reproduced with a ten-second WAV containing
pulses centered at each whole second. Paused at exactly five seconds, the fifth
pulse appeared 13, 50, and 29.5 physical pixels ahead of the head at window widths
of 1,100, 800, and 1,400 pixels on the test desktop. This demonstrates a geometry
error independently of playback refresh latency or capture callback timing.

The existing ItemsRepeater measured bars on the display's physical-pixel grid,
while track length and the playhead used fractional, unsnapped widths. Rounding
accumulated over the bars. The editor now snaps bar width and spacing once using
the current rasterization scale and uses that same pitch for the track and its
time mapping. Display-scale changes also recompute the layout. The playback clock
and recording data are unchanged by this correction.

`AudioWaveform_KnownPulsesAlignWithPlaybackPosition` is an isolated desktop
regression that compares the actual rendered pulse and playhead pixels at all
three widths. Its four-pixel tolerance covers antialiasing and the narrow bar/head
artwork. It failed before the correction and measured 0.0 pixels of error at all
three widths afterward. This fixes the existing editor while the shared-control
integration remains pending.
