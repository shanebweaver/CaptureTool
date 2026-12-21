# Export audio from the video editor

Implementation notes for [#351 — Audio from video](https://github.com/shanebweaver/CaptureTool/issues/351).

## User experience

Choose **Export audio** beside **Save as** on the video editor toolbar. In a
narrow window, open the toolbar overflow menu. The Windows save dialog suggests
the Music folder and lets you change the filename, folder, and file type.

| Source video | Save as type | Suggested filename |
| --- | --- | --- |
| `Demo.v2.mp4` | WAV (default) | `Demo.v2.wav` |
| `Demo.v2.mp4` | MP3 | `Demo.v2.mp3` |

Switching formats replaces the extension and keeps any edits to the base name.
Save writes the current trim range, even after the trim controls close. With
no trim, the whole audio track is exported. Playback position, volume, and
mute do not affect the exported audio.

The video stays open with its selection and unsaved changes intact. Dismiss the
dialog or choose **Cancel** during encoding to leave the destination untouched.
If the video has no audio track, the editor explains why it cannot export audio
before opening the picker. A track containing silence is still a valid track.

## Implementation

1. `VideoEditPageViewModel.ExportAudioCommand` captures the working video and
   the same optional trim bounds used by Save as and Copy. The source path
   provides the filename, even during enhanced playback. Export leaves the
   saved video snapshot alone and supports cancellation on navigation or disposal.
2. `ExportVideoAudioUseCase` validates the range and checks for an embedded
   audio track. It calls the audio editor's `IAudioSavePicker` with WAV selected.
   The returned target includes the chosen format, path, and the version of
   any existing file the user confirmed for replacement.
3. `WindowsAudioExportService` implements `IVideoAudioExporter` using the same
   Windows Media Foundation reader, encoders, and file commit logic as audio
   conversion. The reader selects the first audio stream, seeks to the start,
   and clips decoded PCM buffers at complete frame boundaries. The output is
   16-bit PCM WAV or 192 kbps MP3. Export does not depend on speech analysis.
4. The encoder writes a temporary file beside the destination, checks that
   the output decodes, and verifies the destination version before committing
   the rename. Failed or canceled exports remove their temporary files.

## Acceptance checks

- **Picker and naming** — Open a renamed or multi-dot video, switch WAV to MP3
  and back, edit the base name, choose another folder, and cancel. Check the
  visible suggestion and actual saved paths, including with an enhanced preview.
- **Encoded content** — Use a ten-second video with distinct tones inside and
  outside seconds 2–7. Decode both formats, verify the audio codec and absence
  of video, and check for ten seconds untrimmed or five seconds with only the
  selected tone when trimmed. Allow for encoder padding.
- **Failure handling** — Cover a video without audio, an empty range, a missing
  source, a failed encode, a denied write, and cancellation. Verify that failed
  rendering preserves existing files and leaves no partial output or scratch file.
- **Regression coverage** — Test the use case, view model, staged writer, and
  Windows encoder. Exercise the real picker and toolbar overflow in desktop UI
  tests. Confirm video Save as and Copy still honor trims, audio Save as still
  defaults to its source format, and exporting never clears unsaved video changes.
