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

CaptureTool consumes both local CaptureKit 2.2.0 packages from commit `cbb0dfe`. The recorder takes the format from the preference at Start. It calls the SDK's Cancel method to discard a session and waits for Stop to return the finalized file before notifying consumers. MP3 files from recent captures route to the audio editor. Until #520, Save only copies files in their original format and rejects a mismatched destination extension.

Release builds for x64 and ARM64 passed without warnings. Both sets of managed and native CaptureKit binaries matched the local package hashes in the standard and unpackaged output directories. On x64, 1,895 non-UI tests and three focused UI tests passed. On a Windows audio endpoint with no microphone selected and desktop capture disabled, both formats passed with automatic saving on and off. The test canceled and restarted, paused, changed the preference mid-session, resumed and verified the published file, automatic copy and reloaded catalog. Windows opened the 192 kbps MP3. The clipboard and analysis checks use test doubles. Audible microphone, desktop and mixed recordings and execution on ARM64 still need device testing.

For a local build before publication, use a separate NuGet package cache and a temporary NuGet configuration under ignored `artifacts`. Map `CaptureKit.*` to the SDK's `artifacts/packages` directory and `*` to NuGet.org. Set `NUGET_PACKAGES` and `RestoreConfigFile` in the build shell only. Set `CAPTURETOOL_RUN_AUDIO_INTEGRATION_TESTS=1` to include the Windows endpoint tests. Use a clean cache and the standard sources for release verification.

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

`SaveAudioFileUseCase` currently calls the generic picker then overwrites via `CopyFile`. Introduce an audio-only target result containing path, validated format and overwrite intent. Avoid changing generic image/video saves. Use a path-only Windows save dialog with an explicit file-type selection, source type initially selected, and overwrite confirmation. Check [the selected file type](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nf-shobjidl_core-ifiledialog-getfiletypeindex) against the suffix. Prove the dialog leaves existing bytes untouched even if the user cancels immediately after picking.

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
