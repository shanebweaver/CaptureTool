# MP3 development plan for CaptureTool

[Product requirements #354](https://github.com/shanebweaver/CaptureTool/issues/354) · [CaptureKit recording design](https://github.com/shanebweaver/CaptureKit/issues/4)

This is an implementation plan. Each row has its own verification step. The starting point is CaptureTool 2.21.0.0 at `88b8998e` with CaptureKit **2.1.0**. The earlier 2.0.0 references in the issues predate the accepted-frame waveform contract. Keep that contract.

## Delivery order

| Layer | Work and owner | Evidence required to move on |
| --- | --- | --- |
| 1 | [#517](https://github.com/shanebweaver/CaptureTool/issues/517) format model, persistence and Audio settings. In CaptureKit, decouple the sink and make finalization fallible. | Old, missing, malformed and failed settings writes preserve the effective selection. Old WAV callers and the callback tests pass. |
| 2 | [#518](https://github.com/shanebweaver/CaptureTool/issues/518) snapshot the preference, integrate CaptureKit 2.2.0 and exercise all finalized outputs. | Test direct encoding on synthetic PCM and the Windows recording pipeline against isolated local packages. Repeat the clean restore from NuGet.org after publication. |
| 3 | [#519](https://github.com/shanebweaver/CaptureTool/issues/519) prove MP3 decoding and waveform timing, then enable both open pickers. | Tagged CBR and VBR MP3 files reopen after restart. WAV alignment stays green. Decode an actual 192 kbps CaptureKit output. |
| 4 | [#520](https://github.com/shanebweaver/CaptureTool/issues/520) transactional Save for same-format copies, followed by both conversion directions. | Byte comparison, independent decode, cancellation and replacement fault tests. |
| 5 | [#521](https://github.com/shanebweaver/CaptureTool/issues/521) run the acceptance matrix below. | Publish evidence on the tracker and leave unverified rows open. |

Keep the work on the feature branch while MP3 waveform decoding, open pickers and export are in progress. Never change a file's suffix without matching its encoding.

## Settings checkpoint for #517

The format model and Audio capture preference are implemented on the feature branch. The store uses `.wav` and `.mp3` tokens. WAV remains the fallback. The x64 Release build passed with 1,865 managed tests and four focused settings UI tests. UI coverage includes keyboard changes across restarts and compact layouts in English and German. All six resource sets contain the new labels. Screen reader walkthroughs and full device testing remain open.

## Recording checkpoint for #518

The initial recording checkpoint used local CaptureKit 2.2.0 packages from commit `cbb0dfe`. The recorder takes the format from the preference at Start. It calls the SDK's Cancel method to discard a session and waits for Stop to return the finalized file before notifying consumers. MP3 files from recent captures route to the audio editor.

Release builds for x64 and ARM64 passed without warnings. Both sets of managed and native CaptureKit binaries matched the local package hashes in the standard and unpackaged output directories. On x64, 1,895 non-UI tests and three focused UI tests passed. On a Windows audio endpoint with no microphone selected and desktop capture disabled, both formats passed with automatic saving on and off. The test canceled and restarted, paused, changed the preference mid-session, resumed and verified the published file, automatic copy and reloaded catalog. Windows opened the 192 kbps MP3. The clipboard and analysis checks use test doubles. Audible microphone, desktop and mixed recordings and execution on ARM64 still need device testing.

For a local build before publication, use a separate NuGet package cache and a temporary NuGet configuration under ignored `artifacts`. Map `CaptureKit.*` to the SDK's `artifacts/packages` directory and `*` to NuGet.org. Set `NUGET_PACKAGES` and `RestoreConfigFile` in the build shell only. Set `CAPTURETOOL_RUN_AUDIO_INTEGRATION_TESTS=1` to include the Windows endpoint tests. Use a clean cache and the standard sources for release verification.

## Playback checkpoint for #519

Both Windows open filters include WAV and MP3. File → Open uses the combined media filter. The editor keeps the original path for the document and the working copy's extension for decoding. Recent captures follow the same route. The playback clock and seeks still come from MediaPlayer.

The Windows adapter sends WAV files to the existing RIFF reader. For MP3 a worker reads PCM16 from Media Foundation one sample at a time. It measures peaks across channels in 50 ms intervals and merges adjacent intervals at 262,144 bins. Windows trimmed 528 frames from the first decoded packet of both test clips while retaining the compressed timestamps. Counting continuous PCM frames prevents a false gap there. A stream tick followed by a later timestamp still leaves a gap in coverage.

### Local Windows checks

- The x64 endpoint tests decoded finalized CaptureKit 2.2.0 recordings with automatic saving on and off. No microphone or desktop sound was recorded.
- Windows MediaPlayer opened, played muted, paused and sought in both synthetic files under `tests/CaptureTool.Infrastructure.Edit.Windows.Tests/Audio`. The 48 kHz mono file uses 192 kbps CBR. The 44.1 kHz stereo file uses VBR and ID3v2.3, with nine tones in the right channel only. FFmpeg generated the fixtures offline. Building, running and testing the app requires no external encoder.
- The editor opened an uppercase `.MP3` from the persisted recent list. At window widths 800, 1100 and 1400, the midpoint pulse was 3, 0 and 2.5 pixels from the playhead. WAV measured 0 pixels at each width. The UI test checks all nine pulses, including the lighter unplayed bars.
- A separate two-hour 32 kHz mono MP3 yielded 144,001 bins. The peaks started at 1, 3,600 and 7,199 seconds. PCM duration was 7,200.0195 seconds and MediaPlayer reported 7,200.036 seconds. Canceling a second read allowed immediate deletion of its scratch copy.

The open-filter and import tests exercise the filter lists and routing. Manual checks of the native Open dialog, audible playback on different devices, ARM64 execution and packaged Native AOT remain in #521.

## Export checkpoint for #520

Open a WAV or MP3 in the audio editor and press Ctrl+S. Choose a format under **Save as type** and enter a new name. The dialog starts with the open document's format on every save. The document, playhead and recording preference stay in place. Use **Cancel** or Escape during conversion.

With no trim, matching formats preserve the entire file, including tags. WAV to MP3 uses the Windows MP3 encoder at 192 kbps and drains its final frames. MP3 to WAV writes the decoded samples as 16-bit PCM. Conversion does not preserve tags or recover detail lost in compression.

### Audio trimming (#355)

Choose **Trim** and drag either handle on the waveform. With a handle focused, use Left or Right for 0.1-second steps, or hold Shift for one-second steps. Home and End move to the limits. The timestamps refer to the original recording.

Playback, **Copy** and **Save as** use the selected range even after you close the trim controls. **Reset trim** restores the full recording. Copy uses the source format. Save as lets you choose WAV or MP3. Both render the selection from decoded samples, so even a same-format trim drops tags and re-encodes MP3 audio. The original recording stays intact.

The player previews a temporary WAV containing only the selected samples. Changing the selection, resetting it or closing the editor releases the preview. MP3 cuts use the same decoded frame count as the waveform. The decoder reads from the start and discards earlier samples, so cuts near the end of a long MP3 can take longer to prepare. When the complete waveform ends before the duration reported by Windows, the last decoded sample sets the MP3 trim limit.

### Local Windows x64 checks

- Windows decoded both conversion directions. Tests cover 10 ms clips, final tones, mono, stereo, 5.1 downmix, resampling, PCM24, float WAV, and CBR and VBR MP3. The copied files matched byte for byte.
- The x64 Debug run passed 1,934 non-UI tests and eight focused desktop tests. Release x64 passed the 21 export cases and four conversions of fresh, silent CaptureKit recordings with automatic saving on and off. Release ARM64 compiled successfully. Execution on ARM64 remains in #521.
- As an independent check, FFmpeg decoded two files saved through the editor. The WAV input produced 48 kHz mono MP3 at 192 kbps. The VBR MP3 input produced stereo PCM16 WAV at 44.1 kHz. The app and test suite use Windows codecs.
- The desktop UI tests switched formats in the native dialog, checked the resulting files and reopened Save. They declined and then confirmed replacement, and canceled a 30-minute synthetic recording after progress started. The old destination survived cancellation.
- Tests exercised malformed media, locked files, a competing destination, simulated disk-full and access-denied failures, and retry. Physical storage exhaustion and packaged execution remain unverified.

## Release validation for #521

The merged feature branch at `2955d0a6` used fresh local packages from [CaptureKit PR #8](https://github.com/shanebweaver/CaptureKit/pull/8), SDK commit `85aacad`. Both packages declare version 2.2.0 and the MIT license. These SHA-256 values identify the local builds. The publishing workflow builds a fresh pair from the merged SDK commit.

| Local package | SHA-256 |
| --- | --- |
| CaptureKit.Abstractions | `C132B333FF162E3455097621D103663E652E688CB6CCC785CB21E63205EF3C1E` |
| CaptureKit.Windows | `DD646BFF6ED5523F87B4E9E3A1678E87C8EDCAA61C769DDD57CB7BD6104A6025` |

- An isolated restore matched both package hashes. The combined Store bundle contains x64 and ARM64 Native AOT executables. The recording and screenshot DLLs in both packages matched their respective NuGet assets. The package language check verified the format selector, progress, cancellation and error strings in all six languages.
- The x64 Debug suite passed 1,936 tests with muted endpoint checks enabled. Added cases verified that the existing analysis decoder produced non-silent 16 kHz mono PCM16 for CBR and tagged VBR MP3, left the original bytes intact and released its temporary files. These tests do not run an AI model.
- The x64 Native AOT publish passed the repository's warning checks and the hardware and recovery harness. Only the documented Betalgo serializer diagnostics appeared. All eight focused UI checks passed against the unpackaged native executable, including both Save conversions, overwrite and cancellation.

Before release, restore both 2.2.0 packages from NuGet.org in an empty cache. Run the installed package on x64 and ARM64, check playback and microphone, desktop and mixed recordings by ear, and check keyboard and screen-reader navigation. Verify real clipboard behavior and retained media after restart. Keep the issue open for the remaining device and failure scenarios below.

## Encoder evidence

In a Windows x64 experiment for CaptureKit #4 the implicit encoder cut the end off tones and left a 10 ms input with only a metadata tag. Explicitly draining the encoder produced 24 decodable 192 kbps files across four lengths, three rates and two channel counts. See the encoder feasibility section of CaptureKit's `docs/mp3-recording-design.md`. The experiment used synthetic PCM16. It does not establish live recording or export compatibility.

For #519 and #520 include very short clips, end markers and mono bitrate checks. Test the app's export pipeline independently, since its encoder path may differ. Compare waveform positions to decoded playback, and test preservation of the source's final sound separately. If Windows transcoding truncates the final marker or changes the profile, use the explicit transform sequence verified in CaptureKit behind the app's export service.

## Format ownership and settings

Use a small `AudioFileFormat` enum in CaptureTool.Domain.Capture and one mapping for canonical suffixes and case-insensitive extension lookup. Keep these decisions separate.

| Decision | Source of truth | Invalid input |
| --- | --- | --- |
| New recording | Persisted preference at Start | WAV if missing or unrecognized |
| Existing media | Actual file extension, then Windows media inspection | Unknown extensions stay unknown. Reject mislabeled or undecodable input. |
| Save default | Original document's source format | Reject unrecognized media |
| Save target | Confirmed picker choice and matching final extension | Re-prompt on disagreement |

Store stable tokens using `CaptureToolSettings` and the current typed settings store. Do not serialize UI indices or localized captions. Use `TrySetAndSaveAsync` through the settings mutation use case. Only show a committed choice after success. Ignore binding initialization, suppress duplicate changes while saving and restore the prior selection on a failed write. Refresh from storage when returning to Settings. Use the Audio capture section, a labeled keyboard-accessible combo, all six resource files and the existing settings failure surface. Changing the setting has no side effects on the current document, active session or export.

## Recording and retention

1. `AudioCaptureWorkflow` resolves the setting once before reserving a path. Pass it to `AudioCaptureFileNameGenerator` and keep it immutable on `AudioCaptureSession`, separate from mutable routing and mute state. Include it in `AudioCaptureRecordingOptions`. Map to CaptureKit only in `WindowsAudioRecorder`. Set `AudioCaptureOptions.Format` to the matching `AudioRecordingFormat`. Keep the existing empty-file reservation for WAV. For MP3, generate a unique path in the retained directory and leave it absent. CaptureKit stages the recording and creates the final file on successful Stop. Never delete a competing file after a failed start, failed stop or cancellation. Test collisions both before and during capture.
2. Keep the live waveform on the existing accepted PCM callback and frame clock. It measures the mix supplied to the writer. Count no paused time. Never feed compressed bytes into `RecordedAudioWaveformAdapter`.
3. Keep `Finalizing` active through the encoder drain and file close. `StopCapture` must succeed before `NewAudioCaptured`, `AudioCapturePostProcessor.Process`, clipboard, recent catalog or analysis. Discard only the failed attempt's owned file. A later post-processing failure must leave successfully finalized media intact. Cancel discards the session without publishing media. Clean up the owned WAV reservation even if cancellation fails.
4. Derive the automatic copy's extension from the **completed file**. Pass the same finalized bytes to auto-save, clipboard and analysis. Auto-save off still retains a usable recording. Keep the analysis service's own temporary WAV conversion internal.

## Open, decode and timeline

- `CaptureFileTypeDetector` recognizes both formats for retained recordings. Extend the audio and general open filters in `WindowsFilePickerService` once decoding is verified. Verify recent items, drag/open routes, scratch creation and restoration. `MediaWorkingCopy` already preserves the source suffix. Keep the durable source path for naming and the scratch path for I/O.
- Keep the current RIFF reader for PCM and float WAV, including odd final data chunks. Dispatch behind `IAudioWaveformSource` from the Windows composition root. Use a streaming Windows [Media Foundation source reader](https://learn.microsoft.com/en-us/windows/win32/medfound/processing-media-data-with-the-source-reader) adapter for MP3, with an AOT-compatible projection. Select only audio, negotiate PCM16 and validate the returned rate, channels and frame stride. Reuse decoded PCM access for export where useful. Do not depend on analysis, its speech format, or an intermediate WAV.
- On a worker, consume one bounded sample at a time, account for stream ticks, reject partial PCM frames and handle end-of-stream and media type changes explicitly. Use decoded time and frame counts, never compressed bytes or a presumed bitrate. Normalize timestamps to the playback origin, preserve true gaps, and compare actual decoded extent with media duration. Use a bounded peak accumulator with pairwise coarsening if a duration estimate is absent or wrong. Release every buffer and close the reader on completion, cancellation and error.
- Preserve `AudioWaveformSessionViewModel` source generations and dispatched publication checks. A stale result must stay stale even on reopening the same path. Cancel on replacement or unload. MediaPlayer owns transport duration, seeks and the playhead. Preserve the difference between a playable file with unavailable waveform and an unreadable file. Regenerate from the finalized MP3 for playback because encoder delay and padding can shift its endpoints.
- Before enabling the open pickers, use impulses at known times to compare captured, decoded and rendered positions. Measure offset separately from accumulated drift on a two-hour file. Compare playback to the decoded file, including its actual leading and trailing padding. Use the existing four-pixel rendered alignment tolerance.

## Export and overwrite safety

`SaveAudioFileUseCase` calls the audio-specific `IAudioSavePicker`. The Windows dialog returns a path, checks [the selected file type](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nf-shobjidl_core-ifiledialog-getfiletypeindex) against its suffix and asks before replacing an existing file. The export service receives the identity, size and last write time of the confirmed destination. Image and video saves continue to use the generic picker.

1. Hold a document lease. Disable duplicate Save operations before opening the picker. Resolve source and target identity including case, normalized paths and existing file aliases. An identical same-format file is a no-op. Reject accidental overwrite of the original behind a scratch copy. Require explicit confirmation for replacement.
2. Export to a unique, exclusively created sibling of the destination with the target suffix. Use an asynchronous service with a cancellation token and progress. For matching formats copy bytes, including tags and artwork. For conversion probe the source, negotiate the destination and use [Windows transcoding](https://learn.microsoft.com/en-us/windows/apps/develop/media-authoring-processing/transcode-media-files). Verify the produced type and decodability before commit. If the exact profile cannot be prepared, fail without substituting another codec or bitrate.
3. WAV to MP3 uses 192,000 bits/s, mono or stereo, and 32, 44.1 or 48 kHz. Preserve supported rates and mono/stereo. Convert all other rates to 44.1 kHz and downmix additional channels through Windows. MP3 to WAV uses PCM16 at the decoder's rate and channel count. Tags are preserved only for copies. [Encoder constraints](https://learn.microsoft.com/en-us/windows/win32/medfound/mp3-audio-encoder).
4. Close all file handles and check cancellation immediately before commit. Move without overwrite for a new path. If an existing target was explicitly confirmed, recheck identity and use same-volume atomic replacement. Do not delete the old target first or silently fall back to an in-place copy. Reject unsupported storage providers safely. If the destination changed while converting, ask again. The rename is the commit point. A later cancellation cannot turn a completed replacement into a reported rollback.
5. Clean only owned staging files in a finally block. Keep the document open. Restore command availability and report failures through the existing localized error surface. Support keyboard cancellation, accessible progress and cancellation on navigation. Do not mutate the recording setting.

## Release evidence

Record the commit, package hashes, architecture, fixture properties and actual outcome for each row in [#521](https://github.com/shanebweaver/CaptureTool/issues/521). Separate automated, hardware and manual results.

| Boundary | Cases |
| --- | --- |
| Settings | Fresh, upgraded, malformed, both selections across restart, write failure, rapid changes, keyboard and screen reader, all locales |
| Recording | WAV and MP3 × automatic saving on/off, microphone/desktop/mix, pause, live routing, mute, cancel, stop failure, restart and changed preference during capture |
| Playback | Both picker paths, mixed-case extensions, recent and restored scratch copies, mono/stereo, CBR/VBR, ID3, silence, short and long clips, known peaks, seek, stale work, unavailable and malformed media |
| Export | Four format pairs, independent codec/rate/channel verification, byte-equal copies, aliases, existing target, new target appearing mid-save, cancellation, unavailable codec, disk full, access denied, commit failure and retry |
| Distribution | Clipboard, recents and analysis after restart, old WAV callers, isolated signed package restore, packaged Native AOT x64 and ARM64, real device playback and recording |

Keep trimming, audio extraction from video, additional formats and quality controls outside this change.
