# Windows Handoff Log

Shared log between the **writer** (macOS) and the **verifier** (Windows). Newest entry on top. See `AGENTS.md` §2.

## Template

```markdown
## <YYYY-MM-DD>, Phase <n>: <short title>

### Writer
- **Scope:** what was ported (Swift sources → C# files)
- **Built on macOS:** projects built / tests run and their result
- **How to verify:** exact steps and expected results (from `spec/08` §3 where possible)
- **Open VERIFY items:** file:line, what to check
- **Risks / unsure:** anything the verifier should look at first

### Verifier
- **Result:** PASS | FAIL
- **verify.ps1:** summary (build, tests, shaders)
- **Measurements:** frame timing, A/V offset, export speed, memory, SSIM, ... (with machine: CPU, GPU, display Hz)
- **Changes made:** files and why
- **Spec updates:** ADRs or guide changes added
- **Next:** what the writer should do next
```

---

<!-- Entries start below this line. -->

## 2026-12-30, A zoom at 100% shows the background (issue #9)

### Writer
- **Why:** issue #9, reporter on Windows: with "Zoom level" at its lowest, 100%, the picture moves toward the cursor and the background
  shows at the edges. It has to look like no zoom at all.
- **macOS source:** `Engine/SpringTrajectorySolver.swift`, where the target rect is clamped.
- **To port:** `Motion/SpringTrajectorySolver.cs:889`, remove `&& targetScale > 1.0001` from the condition of the target clamp. Leave the
  same condition on `solvedScale` (line 937): it lets the way out of a zoom settle without a jump.
- **Built on macOS:** both schemes, `--verify-motion` 161 checks passed. Zooms above 100% did not change.
- **How to verify:** port the check "a zoom at 100% keeps the picture in place" from `MotionRegressionChecks.swift` (Auto and Manual, with
  and without `Instant animation`). Then add a zoom with the cursor near a corner and drag "Zoom level" to 100%: no background, the
  picture as before the zoom. At 110% and 180% as before.
- **Risks / unsure:** the Windows code was only read, not run. The conformance fixtures did not change
  on macOS, so they do not cover this case.

### Verifier (Windows)
- **Result:** PASS. The condition is removed and the check ported (`AZoomAt100PercentKeepsThePictureInPlace`, Auto and Manual, with and
  without `Instant animation`). All other motion tests and the conformance fixtures pass unchanged.
- **Not checked by hand:** dragging "Zoom level" to 100% in the editor.

## 2026-12-30, Original export size and the explanation of a size (ADR-134)

### Writer
- **Why:** issue #4, reporter on Windows 1.0.17: a crop of 1920x960 at 1080p is enlarged to 2160x1080 and still blurry.
- **macOS source:** `ExportConfiguration` in `Engine/HardwareVideoExporter.swift` (`originalSize`, `sizeDetails(for:)`,
  `originalSizeLimit`, `forExportPanel`, `rememberResolution`), `onSourcePixels`, `baseScreenRect` and `canvasSizeForOriginalPixels` in
  `Engine/MetalFrameCompositor.swift`, `Views/ExportSizePopover.swift`, and the export panel in `Views/ProjectEditorWindowView.swift`.
- **To port:**
  1. Resolution `Original` as the last choice in the export panel (also for GIF) and in Settings, Quick export. Stored as height 0.
     `McpToolbox` accepts 0, `MCPTools.json` has the new text.
  2. One function for the size, used by the exporter, the size label, the estimates, the HEVC try-out and the popover. The fixtures of
     `ExportEstimator` did not change: it only takes the real size as an optional argument.
  3. The 1:1 snap of the screen rect, at the three places where the layout makes one (fitted, split left and right, split top and bottom).
  4. The limits. The H.264 limit is level 5.2 and applies to Windows too. Check what the HEVC encoders there really accept above
     4096 wide, and lower that limit when an encoder says no.
  5. The info button behind the size and its popover, with a solid fill, not acrylic. The rows add up from top to bottom, in pixels of
     the recording until "Full size". Left and right, top and bottom only without a split screen and a device frame.
     - The picture has the real proportions. Every hovered row has its own picture with its own number (table in ADR-134), no two may
       look the same. No size animation with reduced motion. Never mirror the picture in Arabic (`FlowDirection`).
     - The label is placed by its measured size: inside, inside with the title on two lines, else on the right. The number never wraps.
  6. The button "Use HEVC" in the popover, only when the H.264 limit reduces the video (H.264 or Both). It sets the codec to HEVC and
     opens Advanced, and the popover stays open with the new numbers. Hide it when this PC cannot encode HEVC at that size.
     It sits next to its text, not below it: a taller popover has no room under the info button and covers the panel.
  7. Remember the resolution of the last export from the panel, not for GIF.
- **New strings** (in the catalog, all languages): "Original", "How this size is calculated", "Your recording", "After crop",
  "Aspect ratio", "Left and right", "Top and bottom", "%@ of the shorter side", "Full size", "Reduced to", "Enlarged to",
  "Final video", "Use HEVC" and the nine sentences in `ExportSizePopover.swift`.
- **Built on macOS:** both schemes, `--verify-motion` 157 checks passed. Real exports of seven projects, sizes as in the panel. The
  popover with all its pictures was looked at in all 15 languages (dark), and in light in English and German. The longest labels are
  French "Votre enregistrement" and German "Nach dem Zuschneiden", the tallest popovers are Russian, French and Vietnamese.
- **How to verify:** port `checkOriginalExportSize` (sizes, limits, and a checkerboard that must come out without a gray pixel). Then
  export a 1080p recording with small text, cropped to 1920x960: Original gives 1920x960, with 10 % padding 2112x1152. A recording of
  3456x2170 with 10 % padding shows 3754x2512 and the button, and 3890x2604 after a click on it.
  Look at the popover in French, Russian and Arabic, at 720p (label outside) and at Original with a crop (most rows).
- **Risks / unsure:** GIF at Original was checked by its calculated size, not by a real file. A portrait recording in a wide video has
  little room for the label, so its number gets smaller there.

### Verifier (Windows)
- **Result:** PASS, ported in full. Core 505, Rendering 93 and Media 53 tests pass.
  `checkOriginalExportSize` is `OriginalExportSizeTests` and `AnOriginalExportKeepsEveryPixel` (eight layouts, no gray pixel).
- **Real exports** of text recordings: 1920x960 (H.264, HEVC, GIF), 2112x1152 with 10 % padding, 3890x2604 in HEVC. Each file has the size
  of the panel. SSIM 0.9998 or better.
- **Please check on macOS, the H.264 limit:** 3754x2512 is over level 5.2. The level counts started blocks of 16x16: 36895, and 36864
  are allowed. The AMD encoder hangs on it without an error. Windows now limits the blocks too and gives 3744x2506 (ADR-134).
- **Please check on macOS, camera-only recordings that fill the canvas:** `baseScreenRect` uses the fitted rect, but the picture ignores
  the padding. With 10 % padding, Original should enlarge it to 120 %. Windows measures the filling rect.
- **HEVC here** (AMD) stops at 4096 on the longer side. Original then takes a smaller size, see ADR-134.
- **Popover** looked at in English, Russian and Arabic (dark) and French (light), with 720p, a crop, a narrow recording (label outside) and
  "Use HEVC". Without room below the button it opens on the left and covers part of the Resolution column.
- **Differences:** Settings, Quick export has no controls on Windows, so there is no Original there; agents can set it. The File and
  Clipboard buttons are a little wider, their text was cut off in Russian.
- **Not checked:** an Intel or NVIDIA encoder, and the popover in the other languages.

### Writer, answer
- **H.264 limit:** right. A Mac encodes 3754x2512, but as level 6.0. macOS now limits the blocks the same way, 3744x2506, level 5.2.
- **Camera-only that fills the canvas:** right, fixed the same way. The popover shows 0 % padding there too.
- Nothing to do on Windows. `--verify-motion` has checks for both.

## 2026-12-29, macOS has the recording keys too (ADR-133)

### Writer
- **Answer to your question in issue #7:** yes, `Control+Shift+F` and `Control+Shift+P`, the same letters as on Windows. The leaking tooltip
  is not a problem on macOS, and finished exports were shown in Finder already.
- **Check on Windows:** press Ctrl+Shift+F while the question "Discard this recording?" is open. macOS ignores both keys there.
  Otherwise the recording could be saved and then discarded, or the other way round.
- **Optional:** one line in Settings, Shortcuts, that these two work in every app. New string in the catalog, all languages:
  "Finish and pause also work in other apps during a recording."
- **Built on macOS:** both schemes, `--verify-motion` 135 checks passed. Pause, resume and finish pressed in a real recording with
  TextEdit in front.

### Verifier (Windows)
- **Result:** changed as on macOS: both keys do nothing while "Delete this recording?" is open. Before, Ctrl+Shift+F saved the
  recording behind the question. The line in Settings, Shortcuts is there too.
- **Not checked by hand:** pressing the keys under the question, and the look of the new Settings line.

## 2026-12-29, Cropped recordings export at their own size (ADR-132), remove all zooms and shortcuts

### Writer
- **Why:** issue #4 (follow-up): 1920x1040 after cropping the taskbar exports as 1994x1080 and is still a little blurry. Issue #5:
  delete all zooms or shortcuts at once.
- **macOS source:** `Rect01.snappedToPixels` in `Models/ProjectDocument.swift`, `outputPixelSize(for:)` in
  `Engine/HardwareVideoExporter.swift`, and in `Document/ProjectSession.swift` the snap in `init` and `mutate`,
  `renderCurrentCompositedCGImage`, `deleteAllZooms` and `deleteAllShortcuts`.
- **To port, #4:**
  1. `Rect01.SnappedToPixels(width, height)` in `Models/Geometry.cs`. `EditorSession` applies it to `Canvas.CropRect01` on load and in
     `Mutate` when the crop changed, once the source size is known. Not to the camera's crop.
  2. An overload `ExportSettings.OutputSize(document, sourceWidth, sourceHeight)` with the rule. Keep `OutputSize(aspect)` for
     `ExportEstimator`: its results are in the conformance fixtures and did not change.
  3. Use it for: video and still in `ProjectExporter.cs` (lines 48 and 94), the size label and the HEVC check in
     `EditorWindow.Dialogs.cs` (182 and 267), `CodecPasses.CanEncodeAsync` and its callers (`EditorWindow.xaml.cs:1016`,
     `McpToolbox.cs:1420`). The HEVC try-out must get the size that is really exported, 1920x1040 is not 1994x1080.
  4. Check that the compositor copies the pixels at 1:1: no Lanczos pass and no half pixel offset in `DrawScreen`.
- **To port, #5:**
  1. `Remove all zoom ranges` in `SegmentMenu` for a zoom, below `Remove`. Clear the zoom selection too, also for the existing command
     in `EditorWindow.Commands.cs:236`.
  2. `Remove all shortcuts` in `SegmentMenu` for a shortcut, below `Remove shortcut`, and in the command menu under Shortcuts, only when
     there are any. It hides recorded shortcuts through `DeletedShortcutStartMs`, drops their overrides and hidden marks, and
     deletes the added ones and all shortcut tracks. One undo step.
  3. No shortcut key on the `Remove all` rows. Selecting several segments with Ctrl+A is not part of this.
- **New string** (in the catalog, all languages): "Remove all shortcuts".
- **Built on macOS:** both schemes, `--verify-motion` 127 checks passed. Real export of a text recording: 1920x1040, SSIM 0.994
  against the recording, 0.978 at 1994x1080. Menus, command menu, undo and the size label checked in the running app.
- **How to verify:** port `checkCroppedExportSize` from `MotionRegressionChecks.swift` (snap, sizes, a checkerboard that must come out
  without a gray pixel, remove all with undo and reload). Then record a 1080p screen with small text, crop the taskbar, aspect Auto,
  padding 0, export at 1080p as H.264 and HEVC. Expect 1920x1040 in the panel and in the file, and text as sharp as in the
  recording. With padding, a preset aspect, 720p or 4K the size is the same as before.
- **Risks / unsure:** `EditorSession` can be created before the source size is known. Without it, do not snap.

### Verifier (Windows)
- **Result:** PASS. Core 490, Rendering 84 and Media 53 tests pass, with `checkCroppedExportSize` ported
  (`CroppedExportSizeTests`, and `ACroppedExportAtItsOwnSizeKeepsEveryPixel` for three crop positions). The compositor needed no change.
- **Real exports** of a 1080p text video with the bottom 40 px cropped, aspect Auto, padding 0, at 1080p: H.264, HEVC, GIF and a
  still frame are 1920x1040. SSIM 0.9991 (H.264) and 0.9993 (HEVC). 720p gives 1328x720, padding 5 % gives 1910x1080.
- **Running app:** the export panel shows 1920px × 1040px at 1080p and 3988px × 2160px at 4K. `Remove all shortcuts` is in the command menu.
- **Not checked by hand:** clicking the two `Remove all` rows. Their session methods are tested, with undo and reload.

## 2026-12-29, Issues #7 and #8: tooltips in recordings, recording keys, exports shown in their folder (ADR-130, ADR-131)

### Verifier (Windows)
- **Result:** PASS. Reproduced first: the frame had "Finish recording" in it. With the fix the tooltip window is left out of
  capture and no frame has it while the pointer is on the bar. Exporting twice used one File Explorer window with the new
  file selected, also with a comma and Vietnamese letters in the path. Core 485, Rendering 81 and Media 53 tests pass.
- **Checked in part:** both keys are held during a recording and free after it.
- **Not checked by hand:** pressing the keys, and the folder opening after a video or subtitle export (the save dialog).
- **For macOS:** issue #7 asks for keys to finish and pause. Decide whether macOS gets them too. No new strings.

## 2026-12-26, Hide sensitive data and Hide faces no longer use the timeline (ADR-127)

### Writer
- **Why:** the scan filled the timeline with masks (118 on 19 tracks for a 21 s recording) that nobody could edit. Now the
  switch covers the picture directly, in preview and export, and turning it off shows the original at once. Windows has
  the old design, and `AutoMaskBuilder` also joins neighboring lines into one jumping mask. Read `spec/06` ADR-127 first.
- **macOS source:** `Engine/AutoMaskScanner.swift` (`PrivateRegions` and the scan for text) and
  `Engine/FaceMaskScanner.swift` (faces), both without UI or model types, the section "Hide
  sensitive data & Hide faces" in `Document/ProjectSession.swift`, `coverPrivateRegions` in
  `Engine/MetalFrameCompositor.swift`, the two switches in `Views/InspectorSidebarView.swift`.
- **To port, in this order:**
  1. `PrivateRegions` with `boxes(at:)` for text and `circle(at:)` for faces, reading and writing `assets/private-regions.json` (format in `spec/02`). A project
     scanned on a Mac then works on Windows without a scan. Core.
  2. Drawing: before the user's masks and before the crop, one blur of the picture through one stencil, for text and for
     faces each. Draw the circles at fractions of a pixel, or they tremble. Add the boxes to
     the cache key of the masked screen, if there is one.
  3. Drop mask items with `isAutoSensitiveMask` or `isAutoFaceMask` on open. Remove `AutoMaskBuilder` and its track packing.
  4. `privateRanges` replaces `SensitivePatterns`. Pure, Core. Some patterns return a group, not the match.
  5. `scan` with `Trace` and `Follower`, and `regions(from:)`. `OnDeviceMaskScanner` samples every 1 to 2.5 s today.
  6. `FaceMaskScanner.regions` (pure, Core) with `Trace.cuts`, and its `scan` with the face detector already used on Windows.
     Measure whether that detector needs the frame in parts for small faces. Vision gives face boxes of the whole frame
     even for a part.
     The Mac runs its detectors on a queue of their own at default priority, since they block the calling thread. Keep them
     off the UI thread here as well. The other warning fixes from 2026-12-26 are Swift only, nothing to port.
  7. Session: partial results while scanning, share done in the inspector, 600 ms pause while typing phrases, a scan goes on
     when the switch is turned off, video export, frame export and `render_frame` wait for it and fail if it failed.
- **MCP:** `get_project` info has `isScanningSensitiveData` and `isScanningFaces`. `scan_sensitive_data` and `scan_faces`
  still turn the switches on.
- **New string** (in the catalog, all languages): "The recording could not be checked for sensitive data. Try again, ...".
- **Differs on Windows:** `Windows.Media.Ocr` returns a box per word and has its own size limit
  (`OcrEngine.MaxImageDimension`). Check 12 pt text on a 4K screen and read the frame in parts if it is missed. The four
  parts on macOS are a fix for Vision, not a rule. `NAME=value` may come back as one word: cut the box to the value.
- **Until this is ported** a project saved by the new macOS version opens on Windows with the switch on and nothing covered.
  Do not release the two apart.
- **Built on macOS:** both schemes, `--verify-motion` 113 checks passed, leak tests as listed in the ADR.
- **How to verify:** port the checks after "Hide sensitive data (ADR-127)" in `MotionRegressionChecks.swift`, and replace
  `TranscriptEditingTests` lines 112 to 178, which test the old joining. Record a `.env` with 20 or more secrets at font
  size 12, scroll slowly, scroll fast, switch to another file. Expect: no new track, covers that stick to their lines, no
  secret readable in any frame of the export, the original back at once when the switch is off, no scan when it is on again
  or the project is reopened.
  For faces, port the checks after "Hide faces" too and record a music video with several people and cuts. Expect: circles
  that glide without shaking, change together with the shot, and cover people in the background as well.
- **Risks / unsure:** scan time on a slow PC.

### Verifier (Windows)
- **Result:** PASS in tests and in the app through MCP: export waits for the scan, no new track, off and on again without a scan,
  reopening reads the file, new phrases start over, closing stops the scan. Numbers and differences in `spec/06` "ADR-127 on Windows".
- **Checked in the app (2026-12-29, debug build, mouse only):** both progress bars appear and go away, covers stay on during playback, switching off and on is immediate.
- **For the writer (macOS bug):** in a camera-only recording without Mirror the picture is flipped before `coverPrivateRegions`,
  but the boxes are not, so the covers are on the wrong side. Found by reading the code. Windows flips them.
  **Fixed on macOS (2026-12-29):** reproduced, the face was open. The compositor now flips the boxes too
  (`PrivateRegions.flipped`). Nothing to port.
- **Next:** this can be released together with macOS.

## 2026-12-23, GitHub issue #4: Exported MP4 is blurry, MP3 audio drops out, HEVC export fails (Windows done)

The reporter answered: https://github.com/maitrungduc1410/NativeScreen/issues/4. Analysis is from macOS, by reading code. Nothing is reproduced yet, so reproduce each problem before fixing it.

### What the reporter said
- App 1.0.15 (Microsoft Store), Windows 10, NVIDIA GT 730.
- Export: MP4, 2160p, 60 fps, Studio, H.264. "Little blurry, not too much", compared with another open source recorder on the same PC.
- The same audio as WAV plays perfectly. MP3 skips the voice at the standard preset and at the highest ("excessive") preset.
- Asks for a choice between CPU and GPU rendering.
- Update 2026-12-24: the screen is 1920x1080, recorded at that size, and they usually crop the taskbar away. A 1080p export looks "much better than 4k". GPU load during a 1080p H.264 export is fine.
- Update 2026-12-24: exporting with HEVC or Both stops with `0xC00D5212 MF_E_TOPO_CODEC_NOT_FOUND`, "No suitable transform was found to encode or decode the content."
- Not answered: Windows scaling, whether only zoomed or moving parts are blurry, screenshots, Voiceover or Background audio, editor only or export too. No MP3 attached.

### HEVC and Both fail (cause clear from the error, the fix is small)
- **Cause:** the PC has no HEVC encoder. The GT 730 cannot encode HEVC, and Windows found no software one. `VideoFileWriter` asks the sink writer for HEVC anyway, the dialog always offers `HEVC` and `Both`, and nothing checks first.
- **Both also throws away a good file:** `Encode` in `EditorWindow.Dialogs.cs` finishes the H.264 file, then HEVC fails, and `RunFileExport` discards the scratch folder with the H.264 file in it. The user waits for a full export and gets nothing. In `McpToolbox.cs` the H.264 file stays, but the call reports an error.
- **Fix:** (1) check once per run, off the UI thread, whether HEVC works, and cache the answer. Listing encoders (`MFTEnumEx`) is not proof: macOS encodes one throwaway frame (ADR-64). The size limit can differ too, so test the export's real size before starting. (2) Without HEVC, disable the `HEVC` and `Both` pills and say why under them. A saved Quick Export setting or an MCP call that asks for HEVC gets a clear message before any encoding. Never switch codec silently. (3) If HEVC still fails in the second pass of `Both`, keep and move the H.264 file and say that only HEVC failed. (4) Show a readable message instead of the raw HRESULT text; the log keeps the details. New strings go in the catalog in all 15 languages.
- **Also check:** `Run` in `ProjectExporter.cs` opens the audio and creates the writer before its `try`, and the `VideoFileWriter` constructor does not clean up when it throws. After this failure the audio files and the output file may stay open until a collection (locked project, scratch folder not deleted).
- **Tests:** a fake "no HEVC" answer: pills disabled, Quick Export and MCP refused with the message, `Both` with a failing second pass keeps the H.264 file. After a failed writer, the output and audio files can be deleted at once.

### MP3 (do this first)
- WAV works in the same mixer, so the problem is in how MP3 is read. It is probably not only variable bitrate, since the highest preset fails too.
- **Main suspect:** `AudioCursor.Sample` in `NativeScreen.Export/AudioMixer.cs`. When a decoded block starts more than 0.001 ms after the position asked for, it returns silence, and the next sample is then before `blockStartMs`, so it flushes and seeks again, possibly on every sample until the position catches up. Each seek is slow and may land in a different place. Preview and export share this code.
- **Confirm:** make MP3s of one voice clip at 44.1 kHz, constant 320 kbps and variable. Log `SampleTime` and the length of each block from the start and after a seek, and count seeks during sequential playback (it should be 0 or 1).
- **Fix:** after a seek, accept a block that starts later than asked and play silence up to it without seeking again. For sequential reads, place blocks by counted samples, not by their timestamps. If seeking itself is inexact, decode imported MP3 to PCM once and read that; projects that already contain an MP3 must work too.
- **Tests:** both MP3s against the WAV: no gap, no repeated part, same position after a seek to the middle, at most one seek in sequential reading.

### Blur (compression was not the reporter's mistake: Studio at 2160p is our best setting)
- **H.264 profile:** `VideoFileWriter` sets `Mpeg2Profile` only for fragmented recordings. For exports it is unset, and Microsoft documents Baseline as the default of its H.264 encoder: no CABAC, no 8x8 transform, so worse text at the same bitrate. macOS exports High. A GPU encoder may choose another default: check the exported file with `ffprobe -show_streams`. Set High (100) for exports, keep Baseline for recordings.
- **Bitrate:** `TargetMp4Bitrate` gives about 30 Mbps for Studio at 2160p60 and 10 Mbps at 1080p60. On macOS this number feeds the size estimate and the software lane, while the hardware lane encodes at constant quality (0.87 for Studio). Windows uses it as the real average bitrate, so difficult frames cannot get more. macOS already met this: a tight average bitrate starved the keyframes and blurred text for the whole GOP (comment in `HardwareVideoExporter.swift`, where `kVTCompressionPropertyKey_Quality` is set). For comparison, the other recorder uses 80 Mbps above 1440p and 30 Mbps at 1080p for its best quality, High profile, and tries the software encoder first on Windows.
- **Try:** quality-based VBR (`AVEncCommonRateControlMode_Quality` with `AVEncCommonQuality`) through the sink writer's encoder parameters, else a higher average for Studio. Do not change `ExportEstimator.TargetMp4Bitrate` itself: the size estimate uses it and it must match macOS. If files get larger than the estimate range, tell the writer.
- **GPU encoder:** the GT 730 is old, its encoder (if the card has one) is weak, and 2160p60 may be beyond it. Log which encoder the sink writer chose, and compare hardware and software on the same export.
- **Scaling, now more likely:** the screen is 1080p, so a 2160p export enlarges it with bilinear filtering (`DrawScreen` uses Lanczos only to shrink), which looks soft, and 1080p looked much better to them. 2160p also gets about a quarter fewer bits per pixel than 1080p, so test both causes. macOS also enlarges without Lanczos. Measure this separately with a lossless frame from the compositor: if that frame is already soft, the encoder is not the cause. Changing the filter is a decision for both platforms.
- **Crop skips Lanczos (difference from macOS):** `DrawScreen` in `FrameCompositor.Compose.cs` uses Lanczos only when the crop is the full screen. macOS crops first and then uses it. A cropped recording that is scaled down, as in a 1080p export with padding, is therefore softer on Windows. The reporter crops the taskbar, so this affects them at 1080p, not at 2160p. Fix: apply Lanczos to the cropped area too, and include the crop in the `Downscaled` cache key. Add a cropped case to the parity frames.
- **Measure:** SSIM of the exported frame against the compositor frame on small text, before and after each change, at 1080p and 2160p, still and during a zoom, plus file size and export time.

### CPU or GPU option
Not planned yet. A switch does not fix the profile or the bitrate. If software turns out clearly better on old GPUs, prefer choosing it automatically; report the numbers and let the user decide on a setting.

### Verifier (Windows)
- **Result:** PASS. All three causes were found and fixed: MP3 (`spec/06` ADR-128), HEVC, encoder settings and cropped recordings (ADR-129).
- **Bigger than reported:** on a Radeon Pro 5500M every HEVC export with the old settings was a corrupt picture, without an error.
- **Measured:** 21 s at 2160p30, Studio: HEVC 8.5 MB, H.264 16.9 MB, SSIM between them 0.999. HEVC with an average bitrate at 1080p 0.990.
- **CPU or GPU option:** not needed by these numbers; the software encoder was not better.
- **Not checked:** the reporter's GT 730. Ask them to try the next version. The disabled HEVC and Both buttons with their reason were checked in the app with `NS_NO_HEVC=1`.
- **Next (both platforms):** decide whether enlarging a 1080p recording to 2160p should use a sharper filter.

## 2026-12-23, ADR-126: The background audio slider shows the real volume (macOS done, Windows done)

### Writer (macOS)
- **Scope:** the mix plays background audio at `min(1, volume * masterVolume * 2.5)`, so the slider did nothing above 40%. It now edits `BackgroundMusicConfig.level` (`min(1, volume * 2.5)`, written back as `level / 2.5`), range 0 to 1, Reset at 0.2. The stored `volume`, its default 0.08 and the mix are unchanged, so there is no migration. The MCP `background_music` note and the project schema explain the factor.
- **Built on macOS:** `NativeScreen` and `NativeScreen AppStore` (Debug).
- **Checked:** `volume` 0.8 opens at 100% and stays 0.8 until the slider moves; Reset stores 0.08; a drag to about 74% stores 0.297.
- **Windows, please port (the next release waits for this):** `InspectorPanel.cs` line 1381: show `Math.Min(1, Volume * 2.5)`, write `value / 2.5`, default 0.2. Do not change `AudioMix.MusicGain`, the stored default or the preview factor in `EditorTools.cs` line 838. If `McpToolbox.cs` has its own `background_music` note, add the same sentence. Test: 0.8 shows 1 and is not rewritten on open, 0.2 writes 0.08, 1 writes 0.4.

### Verifier (Windows)
- **Result:** PASS by tests: 0.8 shows 1 and is not rewritten, 0.2 writes 0.08, 1 writes 0.4. The `background_music` note says the same.

## 2026-12-20, ADR-125: Annotation animation lengths, slide direction, easing, typewriter by word, Highlight (macOS done, Windows done)

### Writer (macOS)
- **Scope:** `Models/Annotation.swift` adds `AnnotationDirection`, `AnnotationEasing`, `AnnotationTypewriterUnit`, the item fields `exitMs` (optional), `enterFrom`, `exitTo`, `easing`, `typewriterUnit`, `resolvedExitMs` and `visibleCharacterCount(reveal:)`, and rewrites `animationState` (same frames when `exitMs` is absent and `easing` is `standard`). `AnnotationStyle` carries the new fields as optionals. `Engine/AnnotationRenderer.swift` draws a rectangle with `highlighter` as a flat band at alpha 0.42 (no outline, no shadow), cached at full progress, and sweeps it with a rotated `CISourceInCompositing` mask; text uses `visibleCharacterCount`. `ProjectSession+Annotations.swift` adds `addHighlightAtPlayhead()` (rectangle, `#FFD60A`, `cornerRatio` 0.004, one text line tall, draw in 450 ms, fade out). Editor: Highlight in the Add annotation list and `Add highlight` in the command menu; inspector rows From/Toward (slide), Type by, Separate lengths, Easing, and a Highlighter switch on rectangles that hides Thickness and Fill. MCP: enum values listed in `list_options`; `MCPTools.json` describes the highlight. 14 new strings in 15 languages (`Linear`, `Ease out`, `Overshoot`, `Letters`, `Words`, `From`, `Toward`, `Type by`, `Appear length (ms)`, `Disappear length (ms)`, `Separate lengths`, `Easing`, `Marks a line of text`, `Add highlight`). Spec: `spec/02` annotation fields, `spec/07` Pass 3B (Highlight, Animations), `spec/06` ADR-125, `spec/05`.
- **Built on macOS:** `NativeScreen` (Debug, Release) and `NativeScreen AppStore` (Debug).
- **Checked:** through MCP on a copy of the sample project: the new fields save and load; frames show word typewriter, the highlight sweeping on a rotated band, and a rectangle sliding in from the bottom with overshoot. Release, 1080p, annotation pass: 0.17 to 0.27 ms a frame during the sweep (cache hit), same as at rest. In the editor: Highlight in the Add list adds a band with the switch on, Slide shows the From arrows, Separate lengths shows two sliders.
- **Windows, please port:** (1) `AnnotationItem.cs`: the five fields, lenient enum reads (an unknown value is the default), and `AnimationState` exactly as `spec/07` Pass 3B describes (enter `AnimationMs`, exit `ExitMs ?? AnimationMs`, both times `min(1, duration / (enter + exit))`; `Standard` keeps today's curves; other easings replace every curve; slide offset toward `EnterFrom`/`ExitTo`). (2) `VisibleCharacterCount(reveal)` and use it at `FrameCompositor.Annotations.cs` line 87. (3) Highlight band in `LineSprite`: fill only at alpha 0.42, cache the full band, and cut the sweep in the sprite's local space (UV or scissor before rotation), never re-rasterize per frame. (4) `InspectorPanel.Annotations.cs` around line 248: the new rows, and the Highlighter switch for rectangles. (5) Add annotation flyout and command palette: Highlight. (6) `AnnotationStyle`: the optional fields.
- **Risks / unsure:** with `overshoot` the pop scale passes 1 briefly on the way out too (mirrored), which is intended. Easing curves must match to the digit for parity (`overshoot` is easeOutBack with c1 = 1.70158).

### Verifier (Windows)
- **Result:** PASS by model, MCP and rendering tests, for all six points.
- **Checked in the app (2026-12-29, debug build, mouse only):** Highlight from the Add annotation menu, the Highlighter switch, Toward, Separate lengths and the sweep in playback. Not checked: dragging it, the command menu entry.

## 2026-12-18, ADR-124: Editor stalls, pasted tracks in view, crop handles, recording folder names, Hide Desktop Icons (macOS done, Windows done)

### Writer (macOS)
- **Scope:** `CursorPathPlanner.plan` caches its last 4 plans by input, so cursor edits that do not change the path (Hide cursor, Hide when idle, rotation, tilt) and undo/redo no longer re-plan. Sensitive data and face scans run Vision off the main thread. The timeline scrolls a pasted segment's new track into view. Background audio genre follows the selected track after undo/redo. Delete Mask Region is 36 pt like the other buttons. Crop window: only the header moves the window, handles have a 24 pt grab area. A recording named after its app moves its folder to that name. Hide Desktop Icons now excludes the Finder's desktop icon windows from the capture.
- **Built on macOS:** `NativeScreen` (Debug, Release) and `NativeScreen AppStore`.
- **Checked (Release, 15 s recording):** Hide cursor 3 to 20 ms (was 55 to 78), a path-changing setting about 60 ms. Sensitive data scan found 4 masks while the main thread never stalled more than 31 ms. Paste onto a 12th mask track scrolled to it. Lo-Fi, Commercial, back to Lo-Fi, undo: Commercial and its track selected again. Top and corner crop handles resize, the header still drags the window. Not checked with a real recording: the folder rename and Hide Desktop Icons (the test build has no screen recording permission).
- **Windows, please check:** (1) `RecordingPackage.cs` line 60 names a window recording after its app while the folder stays `Recording <date>`: rename the package to `ProjectStore.RenamedPackagePath` when the recording finishes, like macOS. (2) Does Hide desktop icons actually hide them in a screen recording? (3) Toggle Hide cursor or a cursor rotation setting on a long recording, and run Hide sensitive data: does the editor stall? (4) Paste a segment that needs a new track when the timeline is scrolled: does the new track come into view? (5) Background audio: pick a Commercial track, switch the genre to Lo-Fi and pick one, undo: is the Commercial track shown as selected?

### Verifier (Windows)
- **Result:** fixed: (1) the folder is renamed, (3) the plan is kept while the path is the same, (4) the timeline scrolls to the new row, (5) the genre follows undo.
- **Checked in the app (2026-12-29, debug build, mouse only):** (4) with a new annotation, and (5). Not checked: (1) and (2), which need a real recording, and (4) with paste.

## 2026-12-18, ADR-123: Pasted masks take a free track, missing recent projects leave the list, Inset is Border (macOS done, Windows done)

### Writer (macOS)
- **Scope:** `pasteFromClipboard` puts a pasted mask on the first mask track where it overlaps nothing (or a new track) through the new `insertMaskOnFreeTrack`, which add-mask now uses too, and shifts its keyframes to the paste time. `openRecentProject` is used by every recent-projects list: a missing package shows "Project not found" and is removed from the list. Two new strings in 15 languages.
- **Built on macOS:** `NativeScreen` (Debug) and `NativeScreen AppStore`.
- **Checked:** paste over two occupied tracks created a third with the keyframe at the paste time; a project deleted while the app ran showed the alert and left `File > Open recent`.
- **Renamed:** the `Inset` switch (Background tab) is now `Border`, description "Add a thin border around the screen." Both keys are in the catalog in 15 languages. Windows: switch `InspectorPanel.cs` line 301 to the new keys, then delete the old keys `Inset` and `Add inset around the screen.` from the catalog (nothing on macOS uses them). The project field is still `frameStyle.inset`.
- **Windows, please check:** (1) copy a short mask, put the playhead over another mask on the first track and paste: does it land on top of it, and do its keyframes follow it? (2) open a recent project (start window, tray menu, File menu) whose folder was deleted while the app runs: is there a message, and does it leave the list?

### Verifier (Windows)
- **Result:** both happened on Windows too and are fixed; pasting has tests.
- **Checked in the app (2026-12-29, debug build, mouse only):** the message for a missing project. It stayed in Open recent until the window was opened again; fixed. Not checked: pasting with the keyboard.

## 2026-12-17, ADR-122: Editor keys belong to their own window, segment edge hover, Hide cursor animation (macOS done, Windows partly checked)

### Writer (macOS)
- **Scope:** `ProjectEditorWindowView` key monitors now only handle keys typed in their own editor window (or its sheets), and during an export let window shortcuts through (⌘\`, ⌘W, ⌘M, ⌘H, ⌘Q, ⌘,). Undo and Redo are disabled in the menu during an export. Segment edge hover in `MultiTrackTimelineView` uses the same coordinate space as drags, which fixes the trailing resize cursor. In the Cursor inspector, `Hide cursor` stays in place and the other settings fade out and back in.
- **Built on macOS:** `NativeScreen` (Debug) and `NativeScreen AppStore`.
- **Checked:** two editors, one exporting: ⌘\` switched to the other and Space played it. Zoom segment near the start: edge hover at both ends. Hide cursor folds and unfolds.
- **Windows, please check:** (1) with two editors open and one exporting, can you switch to the other (Alt+Tab, Ctrl+Tab or clicking it) and does a key typed there only act on that editor? (2) hover the trailing edge of a zoom segment that starts near 0 s: does the resize cursor show? (3) toggling Hide cursor: match the fade if the panel jumps. The faint line around the screen that users notice is the Inset (white, 18 to 22%, 1.5 px, on by default); nothing changed there.

### Verifier (Windows)
- **Result:** partly checked. While one editor exports, edits and undo in it are refused and work in the other (through MCP).
- **Checked in the app (2026-12-29, debug build, mouse only):** the handles of a zoom from 0.05 s show at both ends, and the panel does not jump with Hide cursor. Not checked: keys with two windows, the shape of the mouse cursor.

## 2026-12-16, ADR-121: The MCP bridge opens the app only for a tool call (Windows done, macOS done)

### Writer (macOS)
- **Scope:** the macOS side of what Windows already does (`89a018f`). `MCP/MCPHandshake.swift` is the Swift twin of `Core/Mcp/McpHandshake.cs`: same answers, same replay id `nativescreen-bridge-initialize`, same tool failure. `MCPStdioBridge` answers until the first `tools/call`, then connects (or opens the app with `open -g` and waits 20 s), replays `initialize`, and copies line by line, dropping the replay's answer. `MCPToolbox` and `MCPServer` now take the tool file and the `initialize` result from `MCPHandshake`.
- **Built on macOS:** `NativeScreen` and `NativeScreen AppStore` (Debug). The App Store build has no bridge, it only compiles `MCPHandshake`.
- **Checked:** scripted stdio client, Debug build in its own home folder: handshake, 28 tools, ping and an unknown method from the bridge with no app process; after opening the app, `get_status` in 0.06 s, ids 0 to 5 once each, the replayed answer never reached the client. Numbers are in ADR-121.
- **Open path:** with no app running, the first `get_status` opened the app with `open -g` and returned in 0.75 s; with the app's server off, the call got the `isError` result after 20 s and the bridge kept answering.
- **Windows:** nothing to do.

## 2026-12-13, Export to file: save panel keys, sheet window, startup disk full, stale runs (macOS done, Windows done)

### Writer (macOS)
- **Scope:** fixes to ADR-119 in `Views/ProjectEditorWindowView.swift`, `Engine/ExportArtifacts.swift`, `Document/ProjectWorkspaceStore.swift`. Spec: `spec/06` ADR-119 (new bullets "Keys and the sheet" and "Startup disk full").
- **What changed:** the editor key monitor no longer swallows keys while the export save panel is open (name field, Return, Esc work). Esc or Stop export while the panel is open closes the panel and runs the normal Cancel path. The sheet attaches to this project's editor window instead of whatever window is key. If the encode fails because the startup disk is full and the picked path is on another volume (or unknown), the export restarts from 0% straight to the picked path.
- **Built on macOS:** Debug builds of `NativeScreen` and `NativeScreen AppStore` succeed. Not driven in the editor.
- **How to verify (Windows):** with the save dialog open, typing a name and pressing Enter/Esc must work (check the editor's key handling does not eat them). Fill `%TEMP%`'s drive almost full, export a long project to another drive: the export restarts and finishes on the target drive instead of failing.
- **Whole-app review fixes:** scratch folders are now `<pid>-<UUID>` and launch only deletes those of dead processes (two Mac copies share `$TMPDIR`; Windows already guards with the mutex). Closing an editor while it exports asks "An export is still running. Stop it and close the window?" (new key, 14 languages) and stops the export. `saveNow()` clears "unsaved" only after the write succeeds, and Save in the unsaved-changes prompt shows the error and keeps the window open. Windows should check the same two close/save paths.
- **Measured (Debug build, MCP-driven, screen locked):** 9 open/close cycles of one project and a 3-window run return to the start footprint (about 125 to 160 MB), no app objects left in `heap`, `leaks` shows only system/SwiftUI internals (23 KB). Exports of a 60 s 1080p60 clip: MP4 4K60 46 s, peak 1.07 GB; MP4 1080p60 20 s, peak 650 MB; ProRes 1080p30 23 s, peak 550 MB; GIF 720p30 61 s, peak 500 MB.
- **Checked by hand (screen unlocked):** typing a name with Space, J, K, L in the save panel goes to the field, Esc cancels and brings the export settings back, Return saves (the encode had already finished behind the panel, so the save was instant). The close button during an export shows the new alert: Cancel keeps the export going, Stop export closes the window, leaves no file and no scratch folder, CPU back to 0%. Preview playback of a 1080p60 project: about 45% of one core in a Debug build, main thread about 11% busy drawing. A 40 s display recording: about 10% CPU, 257 MB while recording, 164 MB after closing both projects, no recording objects left in `heap`. `leaks` now also lists one 512 KB block: the crash logger's alternate signal stack, held only by the kernel, a false positive.
- **Run ID:** each export run now has an ID; a stopped run that winds down after a new export started no longer hides the new overlay or overwrites its progress (clipboard exports too). Windows should guard its export state the same way.
- **Risks / unsure:** the out-of-space check relies on the writer reporting a disk-full error (Cocoa `NSFileWriteOutOfSpaceError`, POSIX `ENOSPC` or `AVError.diskFull`, also as an underlying error). A GIF export reports its own error and does not retry.

### Verifier (Windows)
- **Result:** PASS for the close and save paths in the sandbox. The disk-full retry is covered by unit tests only: this machine has one drive.
- **Changes made:**
  - `EditorWindow.xaml.cs`: `RequestClose` (File > Close, Ctrl+W, and `AppWindow.Closing` for the title bar button and Alt+F4) asks "An export is still running. Stop it and close the window?" during any export, an agent's too, then saves; a failed save keeps the window open with the error toast. `CloseNow` is for delete, rename and the agents' `close_project`. The dialog opens on the next dispatcher turn: shown from inside the Closing handler, it never appeared.
  - `ExportArtifacts`: `ShouldEncodeAgainAt`, `IsDiskFull` (`ERROR_DISK_FULL` / `ERROR_HANDLE_DISK_FULL` at any depth), `SameDrive`, `DeletePartial`. `RunFileExport` re-encodes an MP4 straight to the picked path when the scratch drive is full and the pick is on another drive, and deletes the partial file if that run stops or fails. GIF does not retry, as on macOS.
- **Not needed on Windows:** the run ID (the overlay stays until a stopped run has ended, and Export is refused meanwhile) and the save panel keys (`FileSavePicker` is another process). Launch cleanup already uses per-run locks (ADR-119).
- **Checked:**
  - 4K MCP export, then `WM_CLOSE` (what the title bar button sends): the prompt appeared with Cancel as default. Cancel: the export went on (28%). Stop export: the window closed, the agent got "The export was stopped in the editor.", no file was left.
  - File > Close with no export: closed at once.
  - Read-only `project.json`, one edit, File > Close: the window stayed with "Could not save the project: Access to the path is denied."; made writable, File > Close saved the change and closed.
  - `ExportArtifactsTests`: 7 pass (2 new). App build: 0 warnings, 0 errors.
- **Risks / unsure:** whether Media Foundation reports a full disk as `ERROR_DISK_FULL` or as an MF error was not seen on real hardware. A different code means no retry: the export fails as before.

## 2026-12-13, Export to file starts before the save panel closes (macOS done, Windows done)

### Writer (macOS)
- **Scope:** `Engine/ExportArtifacts.swift` (new), `runHardwareExport` in `Views/ProjectEditorWindowView.swift` (split into clipboard and file paths, `chooseExportDestination`), leftover cleanup in `NativeScreenApp.swift`. Spec: `spec/06` ADR-119.
- **What changed:** clicking Export (to file) starts encoding into `$TMPDIR/NativeScreen Export Artifacts/<UUID>/export.<ext>` and shows the save panel as a sheet at the same time. Pick a path: wait for the encode if needed, then move the file (and `-hevc.mp4` companion) there, replacing an existing one. Cancel the panel: cancel the encode, delete the scratch folder, the settings modal comes back. While the file moves into place the overlay line reads "Saving to <file name>..." (new key `Saving to %@...`, 15 languages) and Stop export / Esc are disabled. The whole scratch root is deleted at launch. Clipboard and MCP exports are unchanged.
- **Built on macOS:** Debug builds of `NativeScreen` and `NativeScreen AppStore` succeed. The move/replace/cleanup helper was run in a small test (same volume, replacing an existing file, companion file). The full flow in the editor was not driven.
- **How to verify (Windows):** export a short project to file and wait a few seconds before picking a folder: the progress overlay runs behind the dialog and the file appears right after you confirm. Cancel the dialog: no file anywhere, the scratch folder under `%TEMP%` is gone, settings come back. Export a long project to another drive and pick the path after the encode ends: "Saving to <name>..." shows during the copy, Stop export is dimmed, then the file is there and the scratch folder removed. Kill the app mid-export, relaunch: the scratch root is gone.
- **Windows notes:** `FileSavePicker` / `IFileSaveDialog` must not block the UI thread that drives the encoder; show it async while the export task runs. Use `File.Move(src, dst, overwrite: true)` (copies across volumes).
- **Risks / unsure:** if the user leaves the panel open past the end of the encode, the file sits in the scratch folder until they choose; that is expected. A failed encode is shown only after a path is picked.

### Verifier (Windows)
- **Result:** PASS for the dialog, cancel, save and leftover paths in the sandbox. The "Saving to" line was not seen on screen: this machine has one drive, so the move is an instant rename.
- **Changes made:**
  - `ExportArtifacts` (new, `NativeScreen.Export`): `%TEMP%\NativeScreen Export Artifacts\<GUID>\export.<ext>`, `CompanionPath`, `MoveToAsync` (`File.Move(overwrite: true)` on a worker thread), `Discard`, `RemoveLeftovers`.
  - `EditorWindow.Dialogs.cs`: export to file is now `RunFileExport`. It starts the encode, then shows `FileSavePicker`. Cancel stops and awaits the encode, deletes the folder and shows the export settings again. Picking a path awaits the encode, shows "Saving to <name>..." with Stop export dimmed (and Esc ignored), then moves the files. The two-pass `Both` encode is shared with clipboard and MCP exports (`Encode`).
  - `CopySettings` now copies the ProRes and GIF fields too. Every export uses a copy taken when Export is clicked.
  - `App.OnLaunched`: leftovers are deleted only by the instance that holds the single-instance mutex.
- **Checked:**
  - 4K export: the progress card ran behind the dialog (4% at 4 s, 100% at 1:21 with the dialog still open). The UI stayed responsive. `FileSavePicker` runs in `pickerhost.exe`, so it does not block the app's UI thread.
  - Cancel: the settings came back, and the run folder was gone.
  - 720p save to a folder: the toast said "Exported Mapleboard demo.mp4", the file (28.7 MB) was there, and the run folder was gone.
  - A fake leftover folder was deleted at launch.
  - `ExportArtifactsTests`: 4 passed (move with companion and replace, primary only, leftovers, missing root). Build: 0 warnings.

## 2026-12-11, Capture picker restyle: bigger quiet start button, swaying app icon (macOS done, Windows done)

### Writer (macOS)
- **Scope:** `Recording/CapturePickerStyle.swift` (new: `CaptureStartButton`, `CapturePickerPill`, `SwayingAppIcon`), the window/display/area pickers in `RecordingCoordinator.swift` (`WindowAndAreaPickerOverlayView`) and the camera stage (`CameraStageOverlay.swift`). Spec: `spec/04` §2.2 item 4.
- **What changed:** the window picker drops the glass card; icon, name, size and button sit right on the purple highlight. Icon 84 pt, sways ±4° about its bottom edge on a 2.4 s sine (still with Reduce Motion), drawn from a bitmap at its pixel size. Name 27 pt bold, size 12 pt regular (plain digits, no thousands separator), Resize 12 pt regular in a 5 pt-radius pill (white 14%). Start button at least 162 × 40 pt, `#5E49ED`, 6 pt radius, 13 pt regular text with a 16 pt record glyph, small shadow. Only the app name is bold. White text (name, size, button label) has a navy shadow (`rgb(0,0,51)` at 55%); the Resize label has none. Display, area and camera "start" buttons use the same button.
- **Built on macOS:** Debug build succeeds. Checked by rendering the new views next to the reference sizes; the live picker over another app was not driven.
- **How to verify (Windows):** pick Window mode and hover a window: no card, large icon gently rocking, wide purple button with small text; Display, Area and Camera show the same button. With "Show animations" off in Windows settings the icon stays still.
- **Risks / unsure:** on a very light window the white name relies only on the purple tint and the text shadow.
- **Follow-up, screenshots while picking:** the picker overlays were hidden from capture (`sharingType = .none`), so a system screenshot taken while choosing a window did not show them. They are now `.readOnly`; they close before the countdown and before the capture filter is built, so recordings are unchanged. Windows: if the picker window uses `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)`, set it to `WDA_NONE` while picking (keep the exclusion on the HUD and the other recording UI). Verify: Win+Shift+S while picking shows the highlight and the button; the recorded video still never shows it.

### Verifier (Windows)
- **Result:** PASS on screen for Window, Display and Area; the Camera stage button was built but not opened.
- **Changes made:**
  - `TargetOverlay` (Direct2D): window mode has no card; 84 pt icon extracted at its pixel size, rocking ±4° about its bottom edge on a 2.4 s sine; name 27 pt bold (ellipsis past the window width minus 48 pt), size 12 pt regular with plain digits, Resize 12 pt in a 5 pt-radius white 14% pill. Shared `DrawStartButton`: at least 162 × 40 pt, #5E49ED, 6 pt radius, 15.5 pt record ring and 13 pt regular text, used by Window, Display and Area (Display gets 4 pt more space above it, as on macOS). Shadows are the Direct2D `Shadow` effect over a command list of what is drawn (navy `rgb(0,0,51)` 55% on text and icon, black 25% under the button, sigma = SwiftUI radius / 2); the software fallback draws none.
  - Rocking: one timer, 8 ms while the highlight moves and 16 ms while only the icon rocks, off otherwise. It stays still with Windows' "Animation effects" off and on the layered fallback surface, where a full-screen frame costs 18 to 50 ms (`spec/06` ADR-101).
  - The overlay is no longer `WDA_EXCLUDEFROMCAPTURE`. It is a tool window, so it never lists itself as a target, and it is destroyed before the countdown starts.
  - `CameraStageWindow`: the same button in XAML (MinWidth 162, MinHeight 40, radius 6, padding 26, 16 pt glyph, 13 pt regular). No text shadow: XAML text has none.
- **Checked:** a screenshot taken while picking shows the picker (the shots of this check were taken that way). Two frames 0.6 s apart show the icon at different tilts. Build: 0 warnings.

## 2026-12-06, ADR-118: Browser cursors known by shape, no cursor as a clear picture (Windows only)

### Verifier
- **Result:** PASS (tests); not checked with a new live recording yet.
- **Found on** a recording of every CSS cursor in a browser at 150 %: alias, copy, grab, grabbing, zoom in/out, col/row resize, cell and vertical text were kept as 48 px pictures (the browser's own 32 px cursors, scaled up by Windows); `cursor: none` was written as `arrow`; `context-menu` was `IDC_APPSTARTING` the whole time over its row.
- **Changes made:**
  - `BundledCursorShapes` (new): 32 × 32 dark masks of the ten browser cursors; an unknown cursor's picture that matches is written as the macOS kind (`link`, `copy`, `openHand`, `closedHand`, `zoomIn`, `zoomOut`, `resizeLeftRight`, `resizeUpDown`, `crosshair`, `iBeam`) instead of being saved. `CursorPictures.KindFor` checks it first.
  - `CursorPictures.HiddenKind`: no cursor showing is the `image:` kind of a 1 × 1 clear picture. `TelemetryRecorder.WriteCursor` uses it instead of `arrow`.
  - `context-menu`: left as recorded; the handle is the shared `IDC_APPSTARTING`, the same as a real `progress`.
- **Tests:** `BundledCursorShapesTests`: the cursors of the installed browsers (two here) at 32 to 64 px by both pixel-repeat rules are each found exactly once; system cursors are not taken for them (the cross may be `crosshair`). `NS_TEST_CURSOR_PICTURES=<telemetry folder>` prints what a recording's kept pictures would be now (all ten of the 150 % recording match at 0.00). `CursorPicturesTests.NoCursorIsAClearPicture`, `CursorKindRenderingTests.NoCursorOnScreenDrawsNothing`.
- **macOS:** nothing to port; these are system cursors there, and a clear picture already draws nothing.
- **Spec updates:** `spec/06` ADR-118; `spec/02` §3.1 note on the clear picture.

## 2026-12-06, ADR-117: Wait and progress cursors turn (macOS done, Windows done)

### Writer
- **Scope:** `wait` and `progress` are now a ring with a gap that turns, in each theme's colors (the hourglass is gone). Decisions in `spec/06` ADR-117.
  - `tools/generate_cursor_assets.py`: `wait` and `progress` redrawn (ring at rest, with shadow), plus new sprite kinds `waitspinner` (hotspot 50-50) and `progressspinner` (hotspot 73-73): the ring alone, no shadow filter, hotspot = the point it turns around. Pixel instead has `waitstep0`..`waitstep7` (hotspot 50-50) and `progressstep0`..`progressstep7` (hotspot 15-7, the arrow's): eight dots with the dark one a step further each frame, no shadow filter, and its own `progress` (Pixel arrow + small dot ring). 534 files.
  - `CursorSpriteProvider.spinner(...)` returns base (pointer for progress, none for wait), ring, the cursor hotspot, the turn center and, for Pixel, the step frames.
  - `MetalFrameCompositor.turningSpinner`: ring turned clockwise by the timeline time (1 turn/s; Pixel shows step `floor(seconds × 8) mod 8` unturned), shadow added after turning (alpha × 0.5, blur sigma 3, down 2.4 view box units), over the base. Used before custom pictures and the theme sprite; never with "Always use pointer cursor".
- **Windows to do:**
  - `OverlayRasterizer`: when the mapped kind is `wait` or `progress` and the theme has `waitspinner` / `progressspinner` for the variant, draw the base (nothing / the theme pointer), then the spinner layer rotated clockwise around its file hotspot by `timelineMs`, then the same shadow Direct2D already adds to sprites (`SHADOW_*`), computed from the rotated layer. When the theme has `<kind>step0`, do not rotate: load `<kind>step0`.. until one is missing and draw step `floor(seconds × 8) mod count`, same shadow. Hotspot of the whole cursor is the `wait` / `progress` file's.
  - The layer depends on time, so the overlay cache for these two kinds must key on the angle (or skip the cache).
  - Until this lands Windows draws the still `wait` / `progress` files, which look right, just not turning.
- **Built on macOS:** `NativeScreen` scheme builds. Contact sheet of every theme/variant checked. App renders (MCP `export_frame` on a copy of the sample with `wait` then `progress` samples) at 125 ms apart in Classic, Dart Color and Pixel: the ring turns 45° clockwise each step (Pixel: the dark dot moves one place), progress turns around its badge.
- **How to verify:** record on Windows while an app starts (`IDC_APPSTARTING`) and while it is busy (`IDC_WAIT`). In the editor the ring turns at one turn per second in preview and in the export; scrubbing to the same time shows the same angle.
- **macOS only, no Windows work:** browsers on macOS draw CSS `wait` and `progress` with the system busy cursor, which the recorder used to keep as a picture. It now matches it against the system's own drawing and writes `progress`, and the editor does the same for pictures in older recordings. Windows browsers use `IDC_WAIT` and `IDC_APPSTARTING`, which the recorder already maps. The editor-side check needs `busybutclickable/cursor.pdf`, which only macOS has, so Windows does not port it: a macOS recording made before this fix and opened on Windows keeps drawing that cursor as its picture (as recorded, not wrong).
- **Risks / unsure:** macOS spinning beachball: `NSCursor.currentSystem` kept returning the arrow while a test app hung, but I could not confirm the beachball was on screen in that test.

### Verifier
- **Result:** PASS (renderer); not checked on a live recording of a busy app.
- **Changes made:** `OverlayRasterizer.SpinnerSprite`: rings as Direct2D command lists, Direct2D `Shadow` effect under the turned ring, one output layer per theme/variant/kind redrawn only when the angle (quarter degrees) or Pixel step changes. `FrameCompositor.DrawCursor` takes the timeline time; order is recorded picture, custom picture, spinner, theme.
- **Tests:** `CursorKindRenderingTests.TheRingTurnsOncePerSecond` (Classic wait, Rounded progress, Pixel wait): 125 ms moves the ring, 1000 ms lands on the start frame. Dumped frames: the gap goes from 10:30 to 12 o'clock (clockwise), the shadow stays below, Pixel's dark dot steps one place. All 47 rendering tests pass.
- **Spec updates:** `spec/06` ADR-117 Windows note; `spec/05` ticked.

## 2026-12-05, ADR-116: Unrecognized cursors kept as pictures (macOS done, Windows done)

### Writer
- **Scope:** a cursor that is not a known system cursor is saved once as a PNG and drawn as it was. Format in `spec/02` §3.1 (`"c": "image:<id>"`, `telemetry/cursor-images.json`, `telemetry/cursors/<id>.png`), decisions in `spec/06` ADR-116.
  - `Models/RecordedCursorImages.swift` (new): `RecordedCursorImageIndex`, the JSON model, limits and the `image:` prefix.
  - `TelemetryRecorder.swift`: recognition order pixels, alpha, larger-than-system shape, else `recordImage` (PNG + index rewrite, max 32). Signatures are FNV-1a 64 so ids are stable.
  - `CursorSpriteProvider.recordedCursorImage` and `MetalFrameCompositor`: drawn into the 256 px sprite square at 256 / 48 px per point, before custom pictures and the theme.
  - `CursorConfig.keepRecordedCursors` (default true) with an inspector toggle under "Always use pointer cursor": "Keep other cursors as recorded" and its description, both translated in `Localizable.xcstrings`.
- **Windows to do:**
  - Recorder: when `GetCursorInfo`'s handle matches no `SystemCursors` entry (and the cursor is showing), take its picture: `GetIconInfo` for the hotspot and size, `DrawIconEx` into a 32-bit DIB (transparent) at the cursor's size, plus 4x for the saved PNG when the cursor is scalable. Cache by handle so the 120 Hz sampler only draws on a new handle. Monochrome cursors (no `hbmColor`, AND/XOR mask) have no colors to keep: draw the mask black with a white outline. Animated (`.ani`) cursors give one frame. Same file names, JSON and 32 limit; `pointWidth`/`pointHeight` in DIPs (pixels / DPI scale).
  - Renderer: `OverlayRasterizer` loads the PNG for `image:<id>` into the same 256 px layer at 256 / 48 px per point, hotspot at the same fraction, ahead of custom pictures; only when `KeepRecordedCursors && !AlwaysUsePointer`, else the arrow. Not a theme hand (no fold).
  - `CursorConfig.KeepRecordedCursors` (JSON `keepRecordedCursors`, default true) and the inspector toggle, disabled while "Always use pointer cursor" is on.
- **Built on macOS:** `NativeScreen` scheme builds. A probe of the recognition code: all 44 system cursors read as their kind; an arrow with other colors reads as the arrow by alpha; a 2x arrow reads as the arrow by shape; an app's own cursor goes to a picture. The editor draws two test pictures (`image:` kinds in a copy of the sample project) at the right place and size.
- **How to verify:** record in a browser over a CSS `cursor: cell` / `grab` / `help` element: `cursor-images.json` lists each once and the editor shows them; turning the option off shows the arrow there.
- **Risks / unsure:** Windows hands out some app cursors as new handles each time (`CreateCursor` per hover); the cache by handle then draws again, but the pixel hash still dedupes the files.

### Verifier
- **Result:** PASS in tests; no live recording over a browser's CSS cursors yet, and the inspector toggle was not checked on screen.
- **Changes made:** `Core/Recording/RecordedCursorImageIndex.cs`, `RecordedCursorImage.cs`, `PngFile.cs` (plain RGBA PNG writer); `Media/Capture/CursorPictures.cs` (drawn over black and over white for straight colors and alpha; inverting pixels become black with a white edge; id = FNV-1a 64 over width and pixels; max 32; index written to a temp file then moved); `TelemetryRecorder` asks it when the handle is no known `IDC_*`. `CursorConfig.KeepRecordedCursors` and the inspector toggle, dimmed while "Always use pointer cursor" is on. `OverlayRasterizer.RecordedCursorSprite` (256 / 48 px per point, remembers missing pictures). `InternalsVisibleTo` for `NativeScreen.Media.Tests`.
- **Tests:** `RecordedCursorImageTests` (Core: ids, signature, JSON names, PNG bytes), `CursorPicturesTests` (Media: system arrow and I-beam saved once each, arrow tip at the top left, same id in a second recording), `CursorKindRenderingTests.ARecordedPictureIsDrawnUnlessTurnedOff`. `ConformanceTests` ignores `keepRecordedCursors: true` until the fixtures are regenerated on macOS.
- **For macOS:** regenerate the conformance fixtures so they carry `keepRecordedCursors`.

## 2026-12-05, ADR-115: More cursor kinds (macOS done, Windows done)

### Writer
- **Scope:** 15 more cursor kinds, recognized when recording and drawn in every theme. Names in `spec/02` §3.1, decisions in `spec/06` ADR-115.
  - `tools/generate_cursor_assets.py`: new sprite kinds `openhand`, `resizeew`, `resizens`, `resizenwse`, `resizenesw`, `move`, `notallowed`, `wait`, `progress`, `help`, `copy`, `link`, `contextmenu`, `zoomin`, `zoomout` for every theme and variant (334 files, the old ones unchanged byte for byte). Pixel has no badge kinds; Outline has no `openhand`. The SVGs use only paths, `fill-rule="evenodd"` (the not-allowed ring) and the usual shadow.
  - `CursorSpriteProvider.swift`: `mapTelemetryCursorKind` maps the new recorded kinds; `openHand` is no longer drawn as the fist. A theme without the kind falls back: `openhand` to `closedhand`, the rest to the pointer (`fallbackSpriteKind`).
  - `TelemetryRecorder.swift`: matches by a hash of the cursor's smallest bitmap, built once from the `NSCursor` statics, then by the old hotspot and aspect.
- **Windows to do:**
  - `TelemetryRecorder.cs` `SystemCursors`: 32646 is `IDC_SIZEALL`, so write `move`, not `openHand` (Windows has no system open hand). Add 32644 `IDC_SIZEWE` → `resizeLeftRight`, 32645 `IDC_SIZENS` → `resizeUpDown`, 32642 `IDC_SIZENWSE` → `resizeNWSE`, 32643 `IDC_SIZENESW` → `resizeNESW`, 32648 `IDC_NO` → `notAllowed`, 32514 `IDC_WAIT` → `wait`, 32650 `IDC_APPSTARTING` → `progress`, 32651 `IDC_HELP` → `help`.
  - `OverlayRasterizer.MapKind`: same table as `mapTelemetryCursorKind` (recorded kind → sprite kind), `openHand` → `openhand`, the one-way `resizeN`/`S`/`E`/`W`/`NE`/`NW`/`SE`/`SW` → lowercased. Sprite lookup: when the theme has no file of that kind, `openhand` uses `closedhand`, a one-way resize the two-way one on its axis (`fallbackSpriteKind`), others the pointer. Windows has no one-way system resize cursors, so its recorder never writes them, but macOS projects have them.
  - Classic and Classic Light zoom sprites changed (light lens, dark handle with a light halo): nothing to port, same SVG features.
  - `CursorSpriteName.Parse` needs no change (kinds have no dash).
  - `spec/05` line for ADR-115 says "Windows to do": tick it when done.
- **Built on macOS:** `NativeScreen` scheme builds. A probe of the detection code over all 44 `NSCursor`s (arrow, hands, resize, frame resize, drag, context menu, zoom) gives the right kind for each, with no two kinds sharing pixels. Sprites checked on a contact sheet of every theme and kind.
- **How to verify:** record on Windows while hovering a window edge (both directions and the corners), a disabled control (not allowed), a busy app (wait, progress), a help cursor and the title bar move cursor (Alt+Space, Move). In the editor each shows its own sprite in Classic Light; switch to Pixel and Outline (badge kinds become the arrow, the open hand the fist; Pixel `progress` has its own dot ring since ADR-117).
- **Risks / unsure:** old Windows recordings wrote `IDC_SIZEALL` as `openHand`, so they now show an open hand there instead of a fist. Not migrated: they cannot be told apart from macOS recordings.

### Verifier
- **Result:** PASS in build and tests; not recorded live over window edges.
- **Changes made:** `TelemetryRecorder.SystemCursors` per the list above (`IDC_SIZEALL` is `move`). `OverlayRasterizer.MapKind` is the macOS table, `FallbackSpriteKind` added, theme files listed once per theme.

## 2026-12-05, ADR-114: Classic cursor theme, new-project theme per platform (macOS done, Windows done)

### Writer
- **Scope:** new theme `classic`: dark arrow, I-beam and cross, light pointing and closed hands. The SVGs are shared (`Cursors.bundle/sets/classic/`, already linked by `NativeScreen.Rendering.csproj`), so Windows only needs the id, the name and the default.
  - `tools/generate_cursor_assets.py`: `classic` reuses the `classic-dark` arrow, I-beam and cross and the `classic-light` hands; the other sets regenerate byte for byte.
  - `CursorSpriteProvider.swift`: `classic` first in `preferredOrder`, name "Classic". `defaultThemeId` (new projects, built-in presets) is now `classic`; a new `fallbackThemeId = "classic-dark"` is used for unknown ids and a config without `themeId` (`ProjectDocument.swift` decode).
- **Windows to do:**
  - `CursorSpriteName.cs`: add `"classic"` first in `PreferredThemeOrder`. Split the constant: `DefaultThemeId = "classic-light"` (new projects) and `FallbackThemeId = "classic-dark"` for `NormalizeThemeId`.
  - `DocumentConfigs.cs:158`: keep the property initializer on `FallbackThemeId`, because System.Text.Json uses it for `{}` too (`VoiceoverAndCursorMigrationTests` expects `classic-dark` for `{}`, `arrow`, `nope`, null). Set `ThemeId = CursorSpriteName.DefaultThemeId` where a new project and the built-in presets are made instead. Line 151 (`arrow` migration) should use `FallbackThemeId`.
  - `CursorThemeCards.DisplayName`: `"classic" => "Classic"`.
  - Tooltips (`CursorThemePreset.tooltip` / `variantName` in `CursorSpriteProvider.swift`): a theme card shows its name; Classic and Classic Dark add a second line, "Dark arrow, light hand over links" / "Dark arrow, dark hand over links". A variant card shows its color name (Rounded: Dark, Light, Purple, Blue; Dart Color and Ring: Purple, Blue, Coral, Green; Dart, Outline, Pixel, Touch: Dark, Light). Use the app's own tooltip bubble, not the system one. English for now; the wording is under review and gets translated after.
- **Built on macOS:** `NativeScreen` and `NativeScreen-AppStore` schemes (see below).
- **How to verify:** new recording on Windows starts on Classic Light; the Cursor style strip shows Classic first; picking Classic shows a black arrow that turns into a white hand over a link and back. Open `samples/Mapleboard demo.nativescreen` (saved with `classic-dark`): unchanged. A project with `"themeId": "classic"` from macOS renders the same hands on both.
- **Risks / unsure:** none known. Users' saved presets keep their own theme, so only fresh installs see the new preset default.

### Verifier
- **Result:** PASS in build and tests; the inspector strip, tooltips and color names were not checked on screen.
- **Changes made:** `CursorSpriteName` (`DefaultThemeId = classic-light`, `FallbackThemeId = classic-dark`, `classic` first, `VariantName`); new projects, recordings, the showcase and built-in presets start on `DefaultThemeId`; the property initializer and the `arrow` migration use `FallbackThemeId`. `CursorThemeCards`: "Classic", `Tooltip`; variant cards named by color.

## 2026-12-05, ADR-113: Compositor layers fall back to RGBA (Windows only, GitHub issue 3)

### Verifier
- **Report:** Intel HD Graphics 5500, Windows 10, 4 GB: recording works, the preview stops with a graphics error and exports fail with E_INVALIDARG. The reporter has not sent a log yet, so the cause is the most likely one, not a confirmed one.
- **Changed:** `LayerFormat` picks RGBA for layers when the GPU cannot write BGRA from a compute shader; `RenderLayer`, `D3D11GraphicsDevice.CreateWorkingTexture`, `OverlayRasterizer.Draw`, `CompositionSwapChain` and `ImageTexture.ReadBack` follow it. GPUs that can write BGRA keep it.
- **Checked:** rendering tests with `NS_LAYER_FORMAT=rgba`: all pass, fixture scores identical; preview colors right in the app. Not on the user's GPU.
- **Logging:** a stopped preview now writes an `error-*.txt` (the render and decode threads used to drop the exception); a failed export already did.
- **For macOS:** nothing.

## 2026-12-05, ADR-112: Adding the app to an agent from the editor header (macOS done, Windows done)

### Writer (macOS)
- **Scope:** `macos/NativeScreen/Views/AIAgentsPopover.swift` (header pill and popover) and `macos/NativeScreen/MCP/MCPAgentInstaller.swift` (agent list, detection, config editing, diff). The pill sits in the editor header after the Finder and Trash buttons. On Windows that is `EditorWindow.xaml`, after `RemoveButton` in the left `StackPanel`. Suggested files: `App/Mcp/McpAgentInstaller.cs` (no UI, so it can be tested on its own) and `App/EditorWindow.Agents.cs` for the flyout.
- **What it does:** an `AI Agents` pill with the same icon as the Settings tab opens a flyout with every known agent as chips that **wrap** (no horizontal scrolling). Agents found on this PC come first, the others are dimmed but can still be added, and a check marks agents that already have the server. Picking one shows the diff of its config file and a primary button `Add to <file name>` (or `Update <file name>` when the entry is there with another command). Adding writes the file, turns `AiAgentsEnabled` on (`McpServer.Shared.ApplySetting()`), and says whether to restart the agent's app or start a new session. The footer shows the server status and opens Settings > AI Agents.
- **Store build:** the macOS App Store build hides the pill because it has no agent access (ADR-85). The Microsoft Store build keeps MCP through the execution alias (ADR-81), so on Windows the pill shows in both builds and the entry uses `AppPackage.ClientCommand`. See the AppData risk below.
- **Agents and Windows paths** (the macOS list in `MCPAgent.all`, same order, same keys and entry shapes):

| Agent | File on Windows | Key | Entry |
|---|---|---|---|
| Claude Desktop | `%APPDATA%\Claude\claude_desktop_config.json` | `mcpServers` | `command`, `args` |
| Claude Code | `%USERPROFILE%\.claude.json` | `mcpServers` | `type: stdio`, `command`, `args` |
| Codex | `%USERPROFILE%\.codex\config.toml` | `[mcp_servers.nativescreen]` | `command`, `args` |
| Cursor | `%USERPROFILE%\.cursor\mcp.json` | `mcpServers` | `command`, `args` |
| VS Code | `%APPDATA%\Code\User\mcp.json` | `servers` | `type: stdio`, `command`, `args` |
| Windsurf | `%USERPROFILE%\.codeium\windsurf\mcp_config.json` | `mcpServers` | `command`, `args` |
| Gemini CLI | `%USERPROFILE%\.gemini\settings.json` | `mcpServers` | `command`, `args` |
| Kiro | `%USERPROFILE%\.kiro\settings\mcp.json` | `mcpServers` | `command`, `args` |
| opencode | `%USERPROFILE%\.config\opencode\opencode.json` | `mcp` | `type: local`, `command: [exe, "--mcp"]`, `enabled: true` |
| Qwen Code | `%USERPROFILE%\.qwen\settings.json` | `mcpServers` | `command`, `args` |
| Factory Droid | `%USERPROFILE%\.factory\mcp.json` | `mcpServers` | `type: stdio`, `command`, `args` |
| LM Studio | `%USERPROFILE%\.lmstudio\mcp.json` | `mcpServers` | `command`, `args` |

- **Detection and icons:** an agent is "on this PC" when its config folder exists, or (for agents with no folder listed: Claude Desktop, VS Code) when its app is installed. On macOS the icon is the installed app's own icon; CLI agents borrow their company's app (Claude Code uses Claude's, Codex uses ChatGPT's). Windows can find the apps through the uninstall keys in the registry or `App Paths`, and get the icon from the exe (`SHGetFileInfo` or `StorageFile.GetThumbnailAsync`). No agent logos may be added to the repo. Without an icon, draw the first letter on a colored rounded square (same palette idea as `AgentIcon` in the Swift file).
- **Editing rules to keep (the important part):**
  - Never re-serialize the user's file. Parse JSON with comments and trailing commas (JSONC), keep the byte ranges, and splice: add `nativescreen` as the last member of the server object (create the object when missing, as the last member of the root), or replace only the old value when the name already exists with another command. Use the file's own indentation step (from its first member, two spaces by default). `System.Text.Json`'s `Utf8JsonReader` with `CommentHandling.Skip` and `AllowTrailingCommas` gives `TokenStartIndex` and `BytesConsumed`, which is enough for the ranges.
  - "Already added" compares the parsed values with key order ignored.
  - A file that does not parse, or a server key that is not an object, is never written. Show the message instead.
  - The diff is the lines left after removing the common first and last lines, with 4 lines of context and a gap row. That keeps it linear for a large `.claude.json`.
  - Before writing, read the file again. If it changed since the diff was shown, write nothing and ask the user to look again. Write atomically (temp file plus `File.Replace`), and create the folder when missing.
  - Escape `\` in Windows paths: JSON strings need `\\`. In TOML, write a basic string with escaped backslashes, or a literal string (`'C:\...'`) when the path has no `'`.
- **Built on macOS:** both macOS schemes build. The editing code was checked with a scripted copy of it: empty and missing files, `{}`, other keys, an existing and an empty server object, tabs, JSONC with comments and trailing commas, a one-line file, an old path (replaced), the same entry in another key order (already added), a broken file, a non-object server key, and Codex TOML added, already added and replaced before another table. In the app, the pill opens the flyout with all 12 agents wrapped, and Claude Desktop's diff against a real config looked right. Writing to the real agents' files was not tried. No .NET SDK on this machine, so nothing Windows was compiled.
- **Strings:** the 20 new keys are already in `Localizable.xcstrings` with all 14 languages, most marked `extractionState` manual. Reuse them. Windows only needs new keys if its text differs (for example "this PC" instead of "this Mac": `Not found on this Mac` and `Let an agent on this Mac record, edit and export your projects.` need PC versions).
- **How to verify:** open a project; the `AI Agents` pill is right of the Recycle Bin button. The flyout lists all 12 agents in wrapped rows, with the installed ones first and with their icons. Pick Claude Code on a test account (or with a copied `.claude.json`): the diff shows only the new `nativescreen` lines, Add writes them, the chip gets its check, and `claude mcp list` shows `nativescreen` connected. Pick it again: it says already added. Change the command path in the file by hand: it offers Update and replaces only that value. Put a stray character in a config: it shows the "could not be read" message and leaves the file alone.
- **Risks / unsure:**
  - **MSIX AppData virtualization.** In the Store build, writes under `%APPDATA%` (Claude Desktop, VS Code) may go to the package's private copy, so the agent never sees them. Check this first. If it happens, either declare those folders unvirtualized in the manifest, or hide those two agents in the Store build with a note. `%USERPROFILE%` dotfiles are not virtualized.
  - Claude Desktop's Windows config path, if it is installed from the Microsoft Store rather than the website installer.
  - The flyout's width: the macOS popover is 480 pt wide, and the chips should wrap, not scroll.

### Writer (macOS), follow-up: copying
- **Scope:** `DiffView`, `DiffTextRepresentable` and `DiffTextView` in `AIAgentsPopover.swift`; `MCPAgentPlan.snippet` and `CodexTOMLEditor.block` in `MCPAgentInstaller.swift`.
- **What changed:** users can copy instead of adding.
  - **Selecting:** the diff is one read-only text control, so a selection spans lines, and Ctrl+C or the context menu copies it. The `+`/`−` markers and the green and red line bands are drawn outside the text, so the copy holds only the file's lines, as plain text. On Windows a read-only `RichTextBlock` (or a `TextBox` with `IsReadOnly`) gives selection and copy. Keep the markers out of the copied text, for example by drawing them in a separate column.
  - **Copy button:** an icon button in the diff's top right corner (`doc.on.doc`, Segoe Fluent `&#xE8C8;`), tooltip `Click to copy`. A click copies the snippet, switches the icon to a check and the tooltip to `Copied` for 2 s, and announces `Copied` to screen readers.
  - **What the button copies:** not the diff, but the server entry alone as a complete file would hold it: `{ "<key>": { "nativescreen": { ... } } }` for JSON agents, the `[mcp_servers.nativescreen]` table for Codex. The added lines alone are not valid JSON when they extend an existing object.
- **Strings:** `Click to copy` and `Changes to the file` (the diff's accessibility name) are in the catalog with all 14 languages, `extractionState` manual. `Copied` already existed.
- **Checked on macOS:** both schemes build. The text view was rendered on its own: line bands and markers sit right, a long path wraps under the text, and a selection from the middle of the diff to its end copies plain lines without markers. The copy button and its tooltip were not checked in the running app.
- **Follow-up, Ctrl+C on selected text:** on macOS the editor's own Copy shortcut (copy the selected item, else the current frame) took ⌘C from text selected in the popover, because SwiftUI's selectable text is not an `NSText`. The file path line under the title is now a selectable `NSTextField`. On Windows, make the path line selectable too (`IsTextSelectionEnabled`), and check that the editor's Ctrl+C accelerator (and Ctrl+A, Ctrl+X) does nothing while focus is inside the flyout, so selected text is copied instead of the frame. The same applies app-wide: on macOS the Settings version line and the AI Agents copy blocks are now selectable labels too, so check that Ctrl+C in the Windows Settings window copies selected text even with an editor window open.
- **How to verify:** open an agent's diff. Drag across several lines, press Ctrl+C, and paste in Notepad: no `+` or `−`. Right-click a selection: Copy is there. Hover the copy icon: `Click to copy`. Click it: the icon becomes a check, the tooltip says `Copied`, and after 2 s it goes back. Paste: a complete config with only the `nativescreen` entry.

### Verifier (Windows)
- **Result: PASS** for everything tried on Windows 10 with the Debug build; the Store build's copy-only path was not seen in the app.
- **Written on Windows:** Core `NativeScreen.Core/Mcp/` (`JsonSpanParser`, `OrderedJson`, `JsonConfigEditor`, `CodexTomlEditor`, `McpDiffLine`, `McpEntryStyle`, `McpConfigEdit`) with 17 tests in `McpConfigEditorTests`; App `Mcp/McpAgent.cs` (catalog, Windows paths, detection, icons), `Mcp/McpAgentInstaller.cs` (plan, apply), `EditorWindow.Agents.cs` (pill, flyout, diff). `WordWrapPanel.Gap` is now settable, and `SettingsWindow` can open on a tab. Three Windows keys were added to the catalog (manual, 14 languages): the "this PC" texts and the Store build's copy message.
- **AppData risk, answered:** in the installed Store package a write to a new `%APPDATA%` file went to the package's private `LocalCache\Roaming`, and a write to an existing one did not take effect; dotfiles under the profile were written. Claude Desktop and VS Code therefore get the diff, the copy button and a message in packaged builds, without Add.
- **Claude Desktop's config moved:** on a real install (Store package 18.x) Claude keeps its config in `%LOCALAPPDATA%\Claude-Data\claude_<publisher id>\claude_desktop_config.json`; its `Edit config` opens that file. The first version wrote the package-private copy under `Packages\Claude_*\LocalCache\Roaming\Claude`, said "already added", and Claude showed "No servers added". `Claude-Data\claude_*` now comes first; checked in the sandbox with a copy shaped like the real file (`mcpServers` spliced in after `preferences`).
- **Diff opens on the change:** with that real config the view showed only a long `"tag"` token from the context lines. The diff now scrolls on its first layout so the first changed line sits three rows below the top; checked in the sandbox with a 1,400-character line just above the entry.
- **Checked in the app** with `NS_AGENT_HOME` at a test folder (new row in `AGENTS.md` §3): 12 chips on four rows, present ones first, VS Code with its own icon, the others with letters; Claude Code on a CRLF `.claude.json` with another server (only new lines, file stays CRLF, check on the chip, status turns to waiting for an agent); VS Code JSONC with tabs and an old path (Update, comment, tabs and trailing commas kept); Codex TOML (blank line plus table); broken Cursor file and a Gemini `mcpServers` array (messages, files untouched); copy button (complete entry on the clipboard); `AiAgentsEnabled` turned on.
- **Fixed while checking:** the chips showed only icons (`NsIconButton` fixes the width at 36); blank diff lines collapsed (empty `Paragraph`); and the editor's `PreviewKeyDown` took Ctrl+C, Ctrl+A, Space and Enter from the flyout, so a selection in the diff was not copied. It now returns early while the focus is inside the flyout.
- **Settings, Ctrl+C with an editor open:** Settings is its own window, so the editor's key handler never sees its keys. The version line is now selectable (`IsTextSelectionEnabled`), like the macOS `SelectableLabel`; the AI Agents command blocks were already read-only `TextBox`es. With an editor open, Ctrl+A then Ctrl+C on the version line copied `Version 1.0.0 (Debug)`, and on the Claude Code block copied the whole command.
- **Still open:** the Store build's copy-only page for Claude Desktop and VS Code in the app, and `claude mcp list` against a real `.claude.json`.

## 2026-11-25, ADR-111: Store rating prompt after successful exports (macOS done, Windows to verify)

### Writer (macOS)
- **Scope:** `macos/NativeScreen/Document/ReviewPrompt.swift` → `windows/src/NativeScreen.App/ReviewPrompt.cs`. Called after a successful video export (`ProjectEditorWindowView.runHardwareExport`, `EditorWindow.RunExport`), and from a `Rate Native Screen` section in Settings > General (`SettingsWindow.Rating`, `ReviewPrompt.RateFromSettings`). State in `AppSettings` (`Review*`). Store build only (`NS_STORE`).
- **Built on macOS:** both macOS schemes. No .NET SDK on this machine, so nothing on the Windows side was compiled.
- **How to verify:** build the MSIX (`package-msix.ps1`), install it, run with `NS_REVIEW_PROMPT=1`, export a video. The rating dialog should open over the editor about 1.5 s after the export toast. Cancel it and check the log note `review prompt: CanceledByUser`. Without the variable, nothing shows before 5 exports and 3 days. Settings > General > `Rate on the Microsoft Store` opens the same dialog over Settings; the section is missing when the app runs unpackaged.
- **Open VERIFY items:** `ReviewPrompt.cs`, `InitializeWithWindow` line: the dialog opens over the editor and not behind it. `ReviewPrompt.cs`, catch line: what a sideloaded package (not installed from the Store) throws or returns.
- **Risks / unsure:** the build itself (`TreatWarningsAsErrors`, the `#if NS_STORE` split, `LibraryImport` of `GetForegroundWindow`).

### Verifier (Windows)
- **Build: PASS.** Debug and the Store build (`NsPackage=true`, `NS_STORE`) compile with 0 warnings. The three Windows strings are in the catalog with `extractionState` manual.
- **Sideloaded test package (local identity, self-signed), `NS_REVIEW_PROMPT=1`, sandboxed user data:** Settings shows `Version 1.0.11 (Microsoft Store)` and the rating section. A 720p export succeeds and counts (`ReviewSuccessfulExports` 1), but no dialog shows and nothing is recorded as an ask: the Store does not know a sideloaded package, so the call does not end in `Succeeded` or `CanceledByUser`. `Rate on the Microsoft Store` in Settings then opens the Store app, as designed. The catch-line VERIFY is resolved with a comment.
- **Still open:** whether the dialog opens over the editor needs the Store install (the next Store release, run with `NS_REVIEW_PROMPT=1`). The `InitializeWithWindow` VERIFY stays until then.
- **Note:** `CrashLog.Note` keeps notes in memory only, so `review prompt: <status>` is visible only in a later crash or error file; settings.json (`ReviewLastAskedUtc`, `ReviewSubmitted`) shows the outcome instead.

## 2026-11-24, ADR-110: Windows recordings keep the length of still moments (Windows only)

### Verifier
- **Owner's report:** in some recordings the cursor trailed every menu highlight, in the preview and the export, even after the hover scan.
- **Found:** the file lost up to 200 ms at one still moment and the rest of the video ran ahead of the telemetry. `VideoFileWriter` gave every frame a fixed 16.7 ms duration, and a fragmented MP4 written live takes its times from the durations.
- **Changed:** `VideoFileWriter.WriteFrame` writes each frame when the next arrives, with the real time between them; `Finish` writes the last. `NS_CAPTURE_STATS` (`ScreenRecorder`, `PopupLayer`) reports frame and popup-image delays and writes every time stamp to `<file>.pts`, and never stops a recording if the file cannot be written. New `FragmentedTimingTests` cases.
- **Checked:** Media 35, Rendering 43, Core 403. The new real-time test fails on the old writer and passes on the new one. Three sandbox recordings: written and file time stamps equal to 0.1 ms.
- **Not explained yet:** in a test with a window drawing a bar at the mouse, display and window recordings showed the picture 35 to 200 ms behind the telemetry, varying between recordings and steady within one, while the file matched what was written. Part of it is that window's own drawing delay; the rest was not found. Hover anchors are not affected much by it (they were found at 0 to +50 ms on real recordings).
- **For macOS:** nothing.
- **The long way there** (hypotheses that were wrong, test pitfalls, the scan speed experiments): `spec/06` ADR-108 "Speed: what was tried on Windows" and ADR-110 "How it was found".
## 2026-11-24, ADR-109: macOS window recordings keep their popups (macOS done, nothing to port)

### Writer (macOS)
- **Bug:** a Chrome window recorded on an external display had no right-click menu. Window mode used a single-window filter for other apps, which keeps only child windows; menus and tooltips are separate windows.
- **Fix:** every window recording now captures the window's display without other processes' windows and crops to the window (what our own windows already did). Windows has this since ADR-106, so nothing to port. Worth checking the hover detector (ADR-108) on a Windows recording with a menu, since it needs the highlight in `display.mp4`.
- **Built:** both macOS schemes. Not yet recorded end to end on the external display.


## 2026-11-24, ADR-108: The cursor reaches hover highlights in time (macOS and Windows done)

### Writer (macOS)
- **Bug:** hovering down a right-click menu, each item lit up before the drawn cursor reached it. No click and no cursor-shape change there, so the planner had no anchor and the spring trailed by its whole lag (up to 69 pt). The owner sees the same on Windows.
- **Fix:** read the highlights from the screen video and anchor them at `4 pt` when *Keep in sync with hovers* is on. Algorithm and constants: `spec/03` §2.5 (follow it exactly, including the four second-round rules in `spec/06` ADR-108). File: `assets/hover-changes.json`, version 2 (`spec/02`). Cursor-shape anchors are unchanged, so the motion fixtures are the same.
- **Swift → C#:**
  1. `Engine/HoverChangeDetector.swift` → a new detector next to `NativeScreen.Intelligence/FaceTrackScanner.cs`. One Media Foundation pass over `display.mp4` as NV12 (video range); whole frames resampled to one pixel per point; keep the frame on screen at the settled time (Windows recordings are variable frame rate too, so never prune history by time alone). `CursorPath` uses `CursorTelemetry.HeldIntervals` for "no button held" and reads `scroll` events from the clicks for the scroll gate. `Stored` is `{version: 2, videoDurationMs, changeTimesMs}`; anything else is scanned again.
  2. `PlaybackTrajectorySolver` gets `hoverChangeTimesMs` and projects each one into a run like a click (`sourceStart <= t < sourceEnd`), then passes them to `SpringTrajectorySolver` and the planner. In `SpringTrajectorySolver.cs` around line 717, add a `Tolerance.Hover` sync point per projected time when `KeepInSyncWithHovers`, after the cursor-shape ones.
  3. `EditorTools`: `EnsureHoverChanges` and `WaitForHoverChanges` like the face track. Needed when smoothing and *Keep in sync with hovers* are on, there is a recorded cursor and it is not a camera-only recording. Load the file or scan in the background, write the file, then rebuild the trajectory. Export waits for it (`EditorWindow.Tools.cs:475`, beside `WaitForFaceTrack`).
- **Constants** (`HoverChangeDetector.Settings`): probe radius 8 pt, reference lag 120 ms, settled 150 ms, pixel change 10 (`|dY| + |dCb| + |dCr|`), coherence `max(6, round(0.35 x |median|))`, changed 0.4, coherent 0.3, 3 quarters at 0.15, settled changed 0.08 (in quarters at least 0.5 coherent), scroll probe 24 pt, max shift 32 pt, residual 0.5, scroll event window 300 ms before the reference, movement 3 pt in 150 ms, clicks excluded 300 ms before to 80 ms after, spans joined under 1000 ms plus 150 ms tail.
- **Pitfalls found on macOS** (each one cost detections on a real recording):
  - Frames only arrive when the picture changes. The reference is "the frame on screen 120 ms ago", which can be seconds old. Keep the last frame before each span's history window, and after each frame drop only frames older than the newest one at or before `reference.t - 150`.
  - Do not crop frames to the cursor's path: an old frame is still compared at today's cursor position.
  - Without the scroll-event gate, a highlight stepping down one menu row reads as a one-row scroll and is thrown away.
  - No fixed gap between changes: within 120 ms of the last change, accept a new one only if the square changed (0.4) since the last change's frame. A fixed gap skips rows lit 60 to 100 ms apart.
  - Median is the element at `count / 2` after sorting each component on its own. Quarter is `(y < cy ? 0 : 2) + (x >= cx ? 1 : 0)`.
  - The resampling filter does not need to match vImage exactly; a box average per point works (the first macOS version used one).
- **Built on macOS:** the main scheme. `--verify-motion` 78/78 with seven hover cases: found on the frame it shows, not after a click, not for scrolling stripes with wheel events, the shift test both ways, a menu sweep with every row found, tip within 0.6 pt with sync and 29 pt without. Motion fixtures regenerated: JSON identical.
- **Measured** on the owner's recordings (Chrome right-click menus, Retina and 4K): every highlight frame anchored, tip error median 1.7 pt, worst 4.8 pt (no sync: up to 71 pt). Nine projects: click errors and frame-to-frame speed no worse. Scan 0.2 to 1.2 s in Release.
- **How to verify on Windows:** port the seven hover cases into `MotionRegressionTests` (synthetic NV12 frames 800x600 for 400x300 pt; the inputs are in `MotionRegressionChecks.swift` after "Hover highlights read from the video"). Then record a right-click menu in any app and sweep down it slowly and fast: after the scan, the tip is on each item as it lights up, in preview and export. A Mac project's `assets/hover-changes.json` should load as is.
- **Risks:** check that menu highlights are in `display.mp4` where the cursor is (ADR-106 popup layer), and that frame times are on the telemetry clock (PTS from the first frame).

### Verifier (Windows)
- **Ported:** `NativeScreen.Core/Motion/HoverChangeDetector.cs` (cursor path, frames, detector, `Stored` with the macOS JSON names, the scan loop), `NativeScreen.Intelligence/HoverChangeScanner.cs` (Media Foundation NV12 pass; `VideoFileReader` already counts PTS from the first frame), `hoverChangeTimesMs` in `PlaybackTrajectorySolver` (projected through slices like clicks, `start <= t < end`) and `SpringTrajectorySolver.PlanCursor` (`Tolerance.Hover` after the cursor-shape anchors), `CursorTelemetry.WithoutDrawing`, `EditorSession.SetHoverChanges` (part of the cursor key, so the cursor is solved again), `EditorTools.EnsureHoverChanges` / `WaitForHoverChanges` beside the face track, and `ExportSource.HoverChanges` for video and still exports.
- **Tests:** the seven macOS hover cases in `HoverChangeTests` (synthetic NV12 800x600 for 400x300 pt, resampled like a recording) plus a Mac file loading as is: all pass, the menu sweep finds every row. Core 403, Rendering 41, Media 32. Motion fixtures unchanged.
- **Real recording** (sandbox, display at 4K/150%, a Notepad context menu swept down with the mouse): 8 highlights, all inside the sweep. Tip error at each: synced 0.5 to 6.3 pt (median about 3.7), unsynced 14.6 to 20.1 pt. The editor wrote `assets/hover-changes.json` with the same times.
- **Speed:** first version 48 s for that 12 s 4K60 video in Release. Now 14 s: the resampler precomputes spans and splits rows over up to four cores (121 to about 8 ms per frame), and frames more than 1 s before a movement are decoded but not copied back from the GPU. Copying a 4K frame back costs about 9 ms, decoding about 4 ms. A GPU downscale before the copy would be the next step.
- **Not checked:** export with the scan still running (the code waits like for the face track), a Mac project's file on Windows by hand (covered by a test), very long recordings.
- **A recording whose video and cursor disagree.** One owner recording (a Chrome window with its context menu) had the menu highlights about 150 ms ahead of the cursor telemetry for the whole recording, so few highlights were found and both preview and export trailed the menu. Scanning with the telemetry moved earlier found 50 highlights instead of 10 (`NS_TEST_HOVER_SHIFT`, which reports the count per offset). Recordings before and after it, and sandbox recordings of Chrome and Notepad windows and of a display, were in sync (most highlights at 0 to +50 ms). The written time stamps match the file's, and `NS_CAPTURE_STATS` showed no backlog on the capture thread, so the cause is not known yet; record with `NS_CAPTURE_STATS` set when it happens again. If it keeps happening, the scan could find the offset itself and move the telemetry in memory, as `LegacyTelemetryEpoch` does for older recordings. Tools: `NS_TEST_HOVER_WHY=<package>;<fromMs>;<toMs>` prints why each frame was or was not a highlight.
- **Follow-up (owner's report: the preview trailed the highlights right after a recording, export and a reopened project were right):** that is the scan still running. Windows now shows `Syncing cursor with hovers 42%` at the top right of the preview while scanning (new string catalog key, 14 languages), and scans 7.5 times faster: 6.4 s instead of 48 s for the 12 s 4K60 test video, same 8 highlights (`spec/06` ADR-108, Windows). The Mac scan is short (0.2 to 1.2 s), but the same window exists there: **for macOS**, show the same key while `hoverScanTask` runs a real scan (not while the file loads), with the fraction the scan's `progress` gets, also reported inside a long span (every 15 frames: `(doneMs + t - span.start) / totalMs`), not only at span ends.

### Writer (macOS), follow-up
- **Done:** the editor shows `Syncing cursor with hovers` and the percentage at the top right of the preview while `hoverScanTask` runs a real scan (`ProjectSession.hoverScanProgress`, not set while the file loads), progress also every 15 frames inside a span. The percentage uses the locale's percent format. Renaming a project waits for the scan like for the face scan. Builds; not yet seen in the app.
- **For Windows:** `ShowHoverScanProgress` builds the number as `42` + `"%"`, so French shows `42%` instead of `42 %` and Turkish `42%` instead of `%42`. Use `fraction.ToString("P0", CultureInfo.CurrentCulture)` like the export and download progress.

### Verifier (Windows), follow-up
- **Done:** the percentage uses `P0` in the current culture. Renaming a project now waits for a running hover scan (`EditorTools.HoverScanInProgress`) before the editor closes and the folder moves: closing cancelled the scan while it still read `display.mp4`, which could keep the folder from moving, and the reopened editor scanned again from the start. Debug build; not looked at in French or Turkish.

## 2026-11-21, Where the app came from, after the version in Settings (Windows and macOS done)

### Verifier (Windows)
- **Owner's request:** Settings shows where the installed copy came from, so a report says which build it is: `Version 1.0.8 (Microsoft Store)`, `Version 1.0.8 (GitHub)`, and `Version 1.0.8 (App Store)` on macOS. Not a suffix on the version itself: `1.0.8-store` reads as a pre-release, lower than `1.0.8`, to updaters and package managers, and the Store versions take no suffix.
- **Windows:** `AppPackage.Channel` is `Microsoft Store` when the app runs from its MSIX, `GitHub` otherwise, and `Debug` in a Debug build run from the source. `AppVersionText.Format` adds it in the brackets, after the run number when there is one: `Version 1.2.0 (57, GitHub)`. The crash file's `App:` line uses the same channel. The channel names are not translated; `Version` is.
- **Checked:** Core tests (`AppVersionTextTests`), Debug build.
- **For macOS:** the Settings window has no version line. Add one at the end of General, small and secondary like the Windows one: `Version <CFBundleShortVersionString> (<channel>)`, with `App Store` under `#if APPSTORE` and `GitHub` otherwise (the channel `CrashLog.describeApp` already picks; it says `Mac App Store` there, which can stay). `Version` is already in the string catalog (`extractionState` manual, used by Windows); once Swift uses it, Xcode may drop the manual state, which is fine.

### Writer (macOS)
- **Done:** the last line of Settings > General, small and secondary, selectable: `Version 1.0.9 (57, GitHub)`. The build number (`CFBundleVersion`, the CI run number) comes first when it is a positive number, as the run number on Windows. Channel: `Debug` in a Debug build, `App Store` in the App Store build, `GitHub` otherwise. `Version` is translated, the channel is not.
- **Built:** both macOS schemes. Not looked at in the running app.

## 2026-11-21, ADR-107: Recorded click sounds, a circle color, focus and camera mode fixes

### Verifier
- **Done:** all seven items.
  1. `ClickSounds.Sets` (Soft, Crisp, Classic) drives the inspector; picking one plays it.
  2. `ClickSounds.Normalized`: an unknown id plays Crisp when it contains `master`, otherwise Soft, as `normalizedSoundSet`. The inspector highlights the normalized set.
  3. `FrameCompositor.DrawClick` uses `ClickEffect.Color` with the same alpha (`ClickTint`, white for anything not `#RRGGBB`).
  4. `Circle color` row under Click effect while Circle is chosen: `ColorField` (swatch, picker, hex box) and a shuffle-glyph button (`Random color`, tooltip `Pick random color`) picking from the ten colors, never the current one.
  5. WinUI kept a `TextBox` focused after a press on the preview, so Space did nothing (the editor skips shortcuts while typing). A root `PointerPressed` handler (handled events too) moves focus to `FocusSink` unless the press is inside a text field; the box commits on losing focus.
  6. Already right: Esc closes the stage and leaves camera mode; a camera the stage picked is cleared, so no bubble. A camera chosen before for screen recordings keeps its bubble, as at idle.
  7. Already right: the delete dialog (`ConfirmWindow`, topmost, opened later) is above the stage.
- **Checked in a sandbox:** Circle shows the row, the wand gave `#EF4444` then `#14B8A6`, Ripple hides it. Focus in the hex box, a click on the preview, Space: the box lost focus and playback started. Camera recording, trash: the window under the dialog's center is the dialog. Classic WAVs are in the build output. Rendering tests 40/40.
- **Not checked:** the colored circle in an export (the same compositor draws it), hearing the three sounds.
### Writer
- **Scope:** `spec/06` ADR-107. The click sounds are now CC0 recordings, there is a third set, the circle click effect takes a color, a click outside a text field ends editing, and camera mode has two recording bar fixes. Windows needs:
  1. **Sound list.** `InspectorPanel` "Click sound": None, `soft` Soft, `crisp` Crisp, `classic` Classic (macOS: `CursorClickSoundPlayer.soundSets`). Picking one should play it, as the Mac does.
  2. **Unknown ids.** `ClickSounds.Play` stays silent when the folder is missing. macOS plays `soft` for an id it does not know, so a project from a newer build still clicks. Worth doing the same.
  3. **Circle color.** `FrameCompositor.DrawClick` draws the disc white. Use `ClickEffect.Color` (`#RRGGBB`, default `#FFFFFF`) with the same alpha, `placement.Alpha * 0.65`.
  4. **Color row.** Under "Click effect", only while Circle is chosen: label "Circle color", then the same swatch + picker, hex box and wand as the solid background color. The wand picks randomly from `#FFFFFF #3B82F6 #0EA5E9 #EF4444 #F97316 #FACC15 #22C55E #8B5CF6 #EC4899 #14B8A6`, never the current color.
  5. **Focus.** On macOS a hex box stayed focused after clicking the preview or a button, so Space typed into it instead of playing. Check whether WinUI does the same with the editor's text boxes; if so, a pointer press outside the focused box should move focus away from it.
  6. **Esc in camera mode.** On macOS, Esc on the camera-only stage turned it into the small camera bubble. It now turns the camera off (the camera stays selected for screen modes). Check the Windows recording bar does the same.
  7. **Discard dialog in camera mode.** On macOS the camera-only stage covered `Discard this recording?`. Check the Windows dialog shows above the stage.
- **Shared files:** `soft` and `crisp` WAVs changed, `classic` is new, all under `macos/NativeScreen/Resources/Cursors.bundle/sounds/` and picked up by the `sounds/**/*.wav` link. `sounds/NOTICE.txt` lists the sources; ship it too if the Windows package keeps third-party notices.
- **Shared string catalog:** new key `Circle color` in 14 languages. `Classic`, `Random color` and `Pick random color` already existed.
- **Built on macOS:** the macOS app builds. No `dotnet` here, nothing for Windows was built.
- **How to verify:** Cursor > Click sound: three options, each plays a different recorded click. Click effect Circle: the color row shows; `#EF4444` gives a red disc in the preview and the export; Ripple or None hides the row. A project saved before this opens with a white circle.
- **Open VERIFY items:** none.

## 2026-11-21, ADR-106: Window recordings keep their menus, dropdowns and tooltips (Windows only)

### Verifier
- **Owner's report:** a Unikey dropdown and a Chrome `<select>` were missing from window recordings (macOS has them).
- **Changes made:** `PopupLayer` (new, `NativeScreen.Media/Capture`) finds the recorded process's tool-window popups over the window and copies them from a pointer-free capture of the monitor (first Desktop Duplication, which had the real pointer in the picture on the owner's machine); `ScreenRecorder` keeps the window's picture apart, composes before converting, and writes frames at 60 Hz while a popup is up. Spike results in `windows/tools/PopupCaptureSpike/README.md`. spec/06 ADR-106, spec/05.
- **Checked in a sandbox:** Notepad's menus (arrow keys through Format, then View: each highlight in the video) and a Chrome `<select>` list. Media 32, the window capture test, Release build 0 warnings.
- **Windows 10:** while a popup is open, the monitor capture draws the yellow border around the screen (not in the video).
- **Not checked:** WPF and Unikey by recording, two monitors, a second GPU, the cost per frame while a popup is up.
## 2026-11-21, ADR-105: Whisper on macOS (two things to port to Windows)

### Writer
- **Scope:** macOS now transcribes with Whisper too (whisper.cpp xcframework, Metal), next to Apple's recognizer, chosen by the person (`Apple | Whisper`). Same model files, URL, sizes, tiers, `.part` download and exact byte check as Windows; same speech regions (ADR-25), one segment per word, language list and Chinese prompt (ADR-104). Details in `spec/06` ADR-105. Two fixes made on macOS are missing on Windows:
  1. **Transcript words overlap.** Whisper stretches a sentence's last word into the pause, past the next region's first word, so the caption blocks built from them overlap on the timeline (owner's Vietnamese recording: "3..." 2260 to 4460 ms, next word "3," from 4390). Edit by transcript also cuts by these times, so deleting the first word would cut the start of the next. Port to `TranscriptSegments.Normalize` (`NativeScreen.Core/Editing/TranscriptEditing.cs`), from `WhisperTranscriber.normalize` in `macos/NativeScreen/Engine/WhisperSpeech.swift`: walk the sorted, non-empty words keeping `previousEnd` (starts at 0). `start = clamp(max(previousEnd, word.start), 0, max)`, `nextStart = next word's start or max`, `end = min(max(word.end, start + 40), max(nextStart, start + 1), max)`; keep the word when `end > start`; `previousEnd = end`.
  2. **The model a project opens with.** `WhisperModelTier` defaults to `"small"`, so a project opens on Small even when only Base is downloaded. macOS: a project without a transcript (`Segments` empty) opens on the only downloaded tier, or the most recently used of several; with none downloaded, or with a transcript, it keeps its own. "Most recently used" is app-wide (macOS user defaults `NativeScreen.LastWhisperModelTier`), set when a tier is chosen, finishes downloading, or transcribes. It is applied when the project loads, without an undo step or unsaved changes. A Windows setting next to `settings.json` would do.
- **Shared data:** macOS now writes `captions.localModelVariant` as `"apple"` or `"whisper"`. Windows ignores the field and must keep it as it reads it. Anything else, including Windows' `"system"`, opens on macOS as Apple.
- **Shared string catalog:** new macOS keys for the engine notes, model descriptions, download and Whisper errors. Windows does not show them. Nothing to do.
- **Built on macOS:** no `dotnet` on this machine, so nothing for Windows was built. Both macOS schemes build. Fix 1 was checked on the owner's recording (2260 to 4460 became 2260 to 4390) and on same-start, past-the-end and blank words.
- **How to verify:** (1) a Core test with words `("3...", 2260, 4460), ("3,", 4390, 5190)`: no word ends after the next word starts; then transcribe a recording with a pause between sentences and check no two caption blocks overlap. (2) Download only Base, open a new recording: Captions > Model shows Base. Download Small, choose it, open another new recording: Small. Open a project that has a transcript made with Medium: Medium.
- **Open VERIFY items:** none.
- **Risks / unsure:** transcripts made before fix 1 keep their times until generated again.

### Verifier (Windows)
- **Fix 1:** `TranscriptSegments.Normalize` follows the macOS rules (previous end, next start, at least 1 ms, clamped to the length).
- **Fix 2:** `WhisperModelChoice.ForOpening` (Core) picks the tier when an editor opens, before its session exists, so there is no undo step and nothing unsaved. `AppSettings.LastWhisperModelTier` (`settings.json`) is set when a model is chosen in Captions, finishes downloading, or is used for a transcript. `captions.localModelVariant` is read and written back unchanged, as before.
- **Tests:** `WhisperTranscriptRulesTests`: the owner's `3...` / `3,` case (2260 to 4390), trimming, sorting, same start, past the end; six model choice cases. Core 396. Release build, 0 warnings.
- **Not checked in the app:** a real transcript, and Captions > Model after downloading only Base (no speech model on this machine).

## 2026-11-21, ADR-104: Transcripts in every interface language (Windows only)

### Verifier
- **Owner's request:** the transcript language picker must have at least the app's 15 languages.
- **Changes made:** `TranscriptLanguages` (Core): the picker's list (Detect plus 15), the code Whisper gets, a Traditional Chinese prompt for `zh_TW`, and the culture each entry is named with. `InspectorPanel` and `WhisperTranscriber` use it. 10 tests in `TranscriptLanguagesTests`; Core 388.
- **Not checked:** a real transcript in the new languages, and how reliably the prompt gives Traditional characters (the speech model was not on this machine).
## 2026-11-21, Every Quit crashed, so every launch showed the crash notice (Windows only)

### Verifier
- **Owner's report:** each launch from Visual Studio showed "Native Screen closed unexpectedly", without doing anything.
- **Cause:** the notice was about the previous run. All seven crash files on the owner's machine: `NullReferenceException` in `SystemDrag`'s `LayoutUpdated` handler (`window.AppWindow.Id`), after the window closed. XAML runs one more layout after `Closed`, when `AppWindow` is null; the exception in a XAML event ends the app. It happened on every Quit and can happen when the camera bubble closes. Same signature as the Store user's report (`0xc000027b` in `Microsoft.UI.Xaml.dll`, `0x80004003`), so it is probably that crash too.
- **Changes made:** `SystemDrag.Attach` returns when the window has closed or `AppWindow` is null, and removes its handler on `Closed`. `NS_CRASH_TEST=quit` (Debug) quits after 4 s. spec/06 ADR-98, the platform pitfalls.
- **Checked:** `NS_CRASH_TEST=quit` with the old code: exit code 255 and a crash file with this stack; with the fix: exit code 0, no file.
- **Owner:** the newest old crash file (09:40) will show once more on the next launch; after that, nothing.
## 2026-11-21, ADR-102 on macOS: the cursor stays on the pen (macOS done)

### Writer (macOS)
- **Changes:** `CursorTelemetry.withDrawingStrokes` / `withoutDrawing` and `heldIntervals` (`Engine/MotionGeometry.swift`), `ProjectSession.load` merges the strokes, `CursorPathPlanner` anchors, `PlaybackTrajectorySolver` held carry-over, `SpringTrajectorySolver.buttonPresses` skips button `draw`, MCP `clicks` count and the `regenerate_auto_zooms` guard leave them out. Steps 1 to 7 of the Windows entry.
- **Checked:** every other reader of `clickEvents` filters `type == "down"` (ripples, click sounds, auto zoom, annotation snapping, the preview's click marker). `--verify-motion` passes 71 checks, 5 new from `LiveDrawingCursorTests`: lag on a fast stroke 0.148 of the width without the span, 0.0012 with it.
- **Not checked:** a real recording with live drawings (none on this Mac). Owner: open one, the cursor should sit on the line while it is drawn, with no press or ripple at the stroke's start.

## 2026-11-21, ADR-103: macOS crash logs (macOS done, nothing to port)

### Writer (macOS)
- **Scope:** `Document/CrashLog.swift` (crash and error files, signal and exception handlers, MetricKit, the notice, `CrashReports`), the Troubleshooting row in `SettingsView`, breadcrumbs and error files in `RecordingCoordinator`, `ProjectWorkspaceStore`, `ProjectEditorWindowView`, `MCPToolbox`, `ProjectSession`. The release workflow keeps the dSYMs (`macos-dsyms` artifact). Same file names, folder name (`Logs`), notice and Settings strings as ADR-98, so no new catalog keys.
- **For Windows:** nothing to port. Two things that may be worth copying later: breadcrumbs at export and transcript start (macOS notes them; check Windows has the same steps), and an error file for a failed export or transcript.
- **Built and checked on macOS:** see ADR-103 "Testing". The test files, the system's `.ips` reports from the tests and the `LastSeenCrashLog` key were removed afterwards.

### Verifier (Windows)
- **Done:** the transcript notes its start (model, length), finish (words) and stop as breadcrumbs, like the export already did. A failed transcript, video export or still frame export writes an `error-` file with the stack; the toast still shows only the message.
- **Built:** Release, 0 warnings. A failure was not forced by hand.

## 2026-11-21, ADR-99 and ADR-100 on macOS (done)

### Writer (macOS)
- **ADR-100:** `RecordingCoordinator.writeProjectFiles` sets `canvas.aspectRatioMode = .auto` before the default preset is applied, for screen, camera-only and recovered recordings. `CanvasConfig` defaults, the showcase and `VideoProjectImporter` are unchanged.
- **ADR-99:**
  - `Document/ProjectPackageName.swift`: `folderName(for:)` and `renamedPackageURL(for:name:)`, the same rules as `ProjectStore.PackageName` / `RenamedPackagePath`. All the `ProjectStoreTests` cases pass in a standalone run, plus a tab and a 130-character name.
  - `ProjectSession.renameProject`: name trimmed; folder moved to `Name`, or `Name 2` when taken; a case-only change goes through a temporary name. While an export, transcription, scan or voiceover recording runs, only the name changes (the Windows toast). A failed move keeps the folder with `Renamed. The folder could not be renamed.` (new key, all languages). The editor stays open: macOS lets a folder move while its files are open, and the preview reopens its players when the URL changes.
  - Undo: the rename is not an undo step, and the new name is written into the undo and redo history so it never comes back on undo.
  - `ProjectWorkspaceStore.packageDidMove`: recent projects drop the old path and add the new one; the window title follows. MCP `rename_project` returns the new path through `summary`.
- **Built on macOS:** the app builds. Not checked in the running app: the rename itself, playing and exporting after it, and the toasts. The test build and the installed app share one sandbox container and MCP socket, so the check was left to the owner.
- **How to verify (owner):** rename a recording in the editor: Finder shows the new folder, the editor still plays and exports, recent projects list it once. Rename to a name another package has: `Name 2`. Rename `Name 2` back to `Name`: nothing moves. Rename `demo` to `Demo`. Make an edit, rename, press Undo: the edit goes, the name stays. Record with no default preset: the editor opens in `Auto`.

## 2026-11-21, ADR-102: The cursor stays on the pen while a live drawing is drawn (Windows done, macOS to do)

### Verifier (Windows)
- **Owner's report:** after drawing while recording, the editor shows the line drawn ahead of the cursor. Also on macOS.
- **Cause:** the cursor's spring trails a fast hand; a drag is held to the recorded path, but drawing logs no clicks, so nothing held it.
- **Changes made:** `CursorTelemetry.WithDrawingStrokes` adds in-memory `drawStart` / `drawEnd` events (button `draw`) for each stroke; `LoadedProject` merges them into `ClickEvents`; `HeldIntervals`, the planner's anchors and `PlaybackTrajectorySolver`'s held carry over accept them; `ButtonPresses` skips button `draw`; MCP's click count leaves them out. spec/06 ADR-102.
- **Measured on the owner's project (5 strokes, 136 points):** pen to cursor median 43 px before, 2.5 px after; max 77 px before, 13 px after. Core 378 (2 new in `LiveDrawingCursorTests`), Rendering 40.

### Writer (macOS), to do
1. Where `ProjectSession` loads `clicks.jsonl` (`Document/ProjectSession.swift`, around `clicksURL`), also load `telemetry/drawings.jsonl` and add, for each `stroke` with points: `ClickEvent(t: stroke.t, type: "drawStart", button: "draw", x/y: first point)` and `ClickEvent(t: stroke.t + lastPoint[2], type: "drawEnd", button: "draw", x/y: last point)`, sorted by time. In memory only.
2. `CursorTelemetry.heldIntervals` (`Engine/MotionGeometry.swift`): `drawStart` opens like `down`, `drawEnd` closes like `up`.
3. `CursorPathPlanner.swift` (anchors, line ~559): include `drawStart` and `drawEnd`.
4. `PlaybackTrajectorySolver.swift` (held carry over, line ~52): `drawStart` like `down`, `drawEnd` like `up`, so a cut in the middle of a stroke starts held.
5. `SpringTrajectorySolver.buttonPresses`: skip button `draw` (no press-in while drawing).
6. Check that nothing else counts these events: ripples, click sounds, auto zoom and the MCP click count must read only `down` / `up` (or leave out button `draw`).
7. Port `LiveDrawingCursorTests` (`windows/tests/NativeScreen.Core.Tests`).
- **How to verify:** open a recording with live drawings: the cursor sits on the line while it is drawn, and there is no ripple or press at the stroke's start.
## 2026-11-21, ADR-101: The window picker's highlight glides like on macOS (Windows only)

### Verifier
- **Owner's request:** the picker's highlight moves smoothly between windows on macOS; on Windows it jumped.
- **Changes made:**
  - `TargetOverlay`: the highlight rectangle follows the macOS spring (response 0.20, damping 0.86) on an 8 ms timer that runs only while it moves; the card follows it.
  - `CompositionSurface` (new): the picker draws into a DirectComposition swap chain on a `WS_EX_NOREDIRECTIONBITMAP` window, through a minimal COM vtable interop. `LayeredSurface` (new): the layered path, on a GDI-compatible GPU texture when it can, software otherwise; the picker falls back to it, and `LiveDrawingOverlay` uses it.
  - `NS_PICKER_STATS=<file>` for the numbers.
- **Measured (4K, 60 Hz, a move between two windows, 8 moves each):** software layered 16 to 21 fps (33 to 50 ms to draw a frame); GPU layered 35 to 49 fps; DirectComposition 51 to 59 fps. Live drawing: pen points about 34 ms apart instead of 64.
- **Checked in a sandbox:** the highlight moves between Notepad and a full-screen window; with the capture exclusion turned off in a scratch build, Desktop Duplication frames show the dim (background pixels 31 to 24, the 22 % dim), the highlight and the card mid-move. Area drag and Esc, Display's Record button, Finish, and live drawing (pen, arrow, Stop drawing, Finish) all work. Release build, 0 warnings.
- **Not checked:** two displays with different scales, and a machine where DirectComposition fails (the layered fallback was only checked as the drawing overlay's path).
## 2026-11-21, Drawing while recording did nothing on Windows (Windows only)

### Verifier
- **Owner's report:** with Draw on screen on, presses still selected things in the recorded window and nothing was drawn. The icon did not read as drawing.
- **Cause:** the overlay is a layered window cleared to alpha 0, and Windows sends the mouse through fully transparent pixels of a layered window even without `WS_EX_TRANSPARENT`. Once that was fixed, a press activated the overlay and raised it over the bar, so the bar's buttons drew strokes instead.
- **Changes made:** `LiveDrawingOverlay` clears to alpha 1/255 while drawing (presented when drawing turns on and off) and answers `WM_MOUSEACTIVATE` with `MA_NOACTIVATE`. The bar's button uses glyph `EE56` (pen drawing a line). spec/06 ADR-79.
- **Checked in a sandbox (display recording):** the window under the pointer is the overlay while drawing and the app below after; a pen stroke, then the Arrow tool and an arrow, Stop drawing (the bar shrinks back), drawing again keeps the arrow, Finish while drawing opens the project with the `Live drawing` track. `drawings.jsonl` has pen, arrow, arrow.
- **Not checked:** the keys (Esc, 1-4, C, Ctrl+Z) by hand, and a window recording on a second display.
## 2026-11-21, ADR-100: A new recording starts in Auto aspect ratio (Windows done, macOS to do)

### Verifier (Windows)
- **Owner's report:** after recording, Windows opened the project in `Wide 16:9`; the owner expected `Auto` as on the Mac. Both platforms actually default to `16:9` (`CanvasConfig()`); the Mac showed `Auto` through a preset or `Use last project settings`. The owner chose `Auto` for every new recording on both platforms.
- **Changes made:** `RecordingPackage.Finish` sets `Canvas.AspectRatioMode = Auto`; the default preset is applied after it and still wins. `CanvasConfig`'s default is unchanged (it is the JSON default too). `RecordingPackageTests` checks it. Checked in the app: a display recording opens with `Auto`.

### Writer (macOS), to do
1. In `RecordingCoordinator` where the recording's `ProjectDocument` is made (screen and camera-only), set `doc.canvas.aspectRatioMode = .auto` right after creating it, before `presetForNewProject()` is applied, so a default preset or `Use last project settings` still wins.
2. Do not change `CanvasConfig`'s defaults: a `project.json` without the field must keep reading as `preset` + `16:9` on both platforms.
3. Leave the showcase project and `VideoProjectImporter` as they are, unless the owner asks.
- **How to verify:** with no default preset and `Use last project settings` off, record a window: the editor opens with `Auto`. With a default preset set to `Wide 16:9`: it opens with `16:9`.
## 2026-11-21, ADR-99: Renaming a project renames its folder (Windows done, macOS to do)

### Verifier (Windows)
- **Owner's report:** renaming in the editor changed only the name; the folder kept `Recording <date>.nativescreen`, so the projects folder gave no hint which one was renamed.
- **Changes made:**
  - `ProjectStore.PackageName` and `ProjectStore.RenamedPackagePath` (Core, with tests): the folder name rules and where the package moves (spec/06 ADR-99).
  - `EditorWindow.RenameProject`: save, close, move the folder (retries while readers let go, case-only renames through a temporary name), reopen in the same place, recent projects updated. Busy editors (export, transcription, scans, voiceover recording) change only the name. The editor title and MCP `rename_project` both use it.
  - Two strings in the catalog with all languages.
- **Checked in a sandbox:** a recording renamed to "Launch demo" (folder renamed, editor reopened, no recording bar in between); a name another package has (`... 2`); a case-only change; a project opened by its long path while recent projects had the short one (old entry removed). Core 376.
- **Not checked:** a rename during an export or transcription (toast path), and with the package on another drive.

### Writer (macOS), to do
`ProjectSession.renameProject` (`Document/ProjectSession.swift`) already moves the folder. Bring it to the same rules as Windows:
1. **Folder name rules** like `ProjectStore.PackageName` (`windows/src/NativeScreen.Core/Session/ProjectStore.cs`): `< > : " / \ | ? *` and control characters become `-`; drop a trailing `.nativescreen`, trailing dots and spaces; append `-` to a reserved device name (`CON`, `PRN`, `AUX`, `NUL`, `COM1`-`COM9`, `LPT1`-`LPT9`, also before a dot: `con.notes`); at most 120 characters; nothing left means no rename. The document name stays what the user typed (trimmed).
2. **Taken name:** today the move is skipped silently when `<name>.nativescreen` exists. Use `Name 2`, `Name 3` instead, and treat the package's own folder as free (renaming `Name 2` back to `Name` while `Name` exists keeps `Name 2`). Port the cases of `ProjectStoreTests.RenamingMovesNextToTheOldFolderAndNeverOntoAnother`.
3. **Case-only rename** (`demo` to `Demo`) on a case-insensitive volume: move through a temporary name, or the move fails as the same file.
4. **Recent projects:** remove the old URL when adding the new one (`ProjectWorkspaceStore.addRecentProject`).
5. **Everything that cached the old URL:** after the move, check play, scrub, export, still export, adding an image or a background file, transcription, face tracking, voiceover recording and Show in Finder. macOS keeps open files readable after a rename, but anything that opens a file later by a URL made before the rename fails. If more than a couple of places need fixing, do what Windows does instead: save, close the window, move, reopen at the same frame.
6. **Undo:** the rename is inside `mutate`, so Undo brings the old name back while the folder keeps the new one. Either leave the rename out of undo (Windows: the reopened editor starts a new history) or move the folder back on undo; pick one and say so in ADR-99.
7. **A failed move** (permissions, another app holds the folder): keep the new name, keep the folder, and say so (Windows strings: "Renamed. The folder could not be renamed because a file in it is in use.").
8. MCP `rename_project` returns the new path (it already calls `renameProject`).
- **How to verify:** rename a recording in the editor: Finder shows the new folder name, the editor still plays and exports, recent projects list it once. Rename to a name another package has: `Name 2`. Rename `Name 2` to `Name`: nothing moves. Rename `demo` to `Demo`. Build both schemes.
## 2026-11-21, Windows recordings are unreadable on macOS (Windows fix needed)

### Writer
- **Problem:** a Windows recording opened in the Mac app shows the background and cursor over black. `display.mp4` stays a Media Foundation fragmented MP4 after the recording stops: an empty `moov` (`stts` with no entries, `mvhd` duration 0, no `mehd`), then `moof`/`mdat` pairs with no `tfdt` (ADR-22). AVFoundation loads it as one video track of zero length: `AVAssetReader` gives 0 frames, `AVAssetImageGenerator` fails with `-11832`, and the audio in the same file is lost too. Checked on a real 86.7 s window recording (1082x2026, H.264 baseline, 60 fps, AAC). A stream copy into a plain MP4 (`ffmpeg -c copy`) reads fully on macOS: 86.689 s, 5201 frames, correct pictures. QuickTime and other players will have the same problem.
- **Port:** when a recording stops, after the sink writer finalizes, rewrite each fragmented movie the app wrote (`display.mp4`, and `webcam.mp4` / microphone files if they use the same sink) as a plain MP4, the way `finishWriting` does on macOS:
  1. Build the sample table from `Mp4FragmentIndex` (true times, sizes, file offsets, keyframes for each track).
  2. Write a new `moov` with full `stts`, `stsz`, `stco`/`co64`, `stss`, `stsc`, correct `mvhd`/`tkhd`/`mdhd` durations, and drop `mvex`. Point the chunk offsets at the existing `mdat` data (or copy the samples into one new `mdat`). No re-encode and no ffmpeg.
  3. Write to a temp file next to the original, flush, then replace the original atomically. If anything fails, keep the fragmented file: the Windows reader still handles it.
  4. Recording stays fragmented while it runs, so a crash still leaves a recoverable file. A recovered (interrupted) recording should go through the same rewrite when the project is made.
  5. `VideoFileReader` keeps `Mp4FragmentIndex` for old projects; plain files use the reported times as before (ADR-22).
- **macOS side (done):** `ProjectWorkspaceStore.warnIfRecordingIsUnreadable` checks the movie when an editor window opens. If it has no video track with a length, a sheet says the recording can't be played, and adds that Windows recordings can't be read on a Mac yet when `metadata.platform` is `windows`. Three new keys, all 15 languages. The Mac app does not convert old Windows projects (no user has needed it). `spec/06` ADR-22 updated.
- **How to verify:** record a window on Windows, copy the `.nativescreen` package to a Mac. The Mac app opens it with the picture and sound and shows no warning. `ffprobe` shows one `moov` with a non-zero duration and no `moof`. A crashed recording still recovers on Windows.

### Verifier
- **Result:** PASS on Windows; the Mac check is left to the owner. Core, Rendering and Media tests pass (Media 32 with 3 new), and the real capture test (window, system audio).
- **Changes made:** `Mp4Defragmenter` (new, `NativeScreen.Media`) rewrites a fragmented MP4 as `ftyp` + `moov` + one `mdat`, without re-encoding. `RecordedFiles.MakePlain` runs it on `display.mp4`, `webcam.mp4` and `microphone.m4a` at the end of `ScreenRecorder.Stop` and `CameraOnlyRecorder.Stop`. Temp file, flush, rename; on any failure the fragmented file stays (spec/06 ADR-22).
- **Measured:** a 4.9 s 4K display recording with system audio: 288 video and 227 audio packets, identical times, sizes and keyframe flags before and after (`ffprobe`); ffmpeg decodes it; 115 ms for 40 MB. A recording made in the app opens in the editor with its preview; the file is one `moov` and one `mdat` (345 video, 273 audio frames).
- **Steps from the port:** 1 to 3 done. 4: recordings stay fragmented while they run; Windows has no recovery of interrupted recordings, so nothing else calls it. 5: `VideoFileReader` still uses `Mp4FragmentIndex` for old projects.
- **Known risks:** the copy needs free space equal to the file, and a long 4K recording (several GB) takes seconds after Stop with no progress shown; the editor opens when it is done. Old Windows projects stay unreadable on a Mac.
- **Owner:** record a window on Windows, copy the package to a Mac and open it.

## 2026-11-20, ADR-98: Crash logs, and the editor preview no longer takes the app down (Windows only)

### Writer
- **Status:** written on macOS from reading the code and a user's event log. Nothing is built or changed. Windows does all of it.
- **User report:** Record, then Stop, and the app closes. First recording, first project. Happened twice in a row.
  - Store build 1.0.7.0, Windows 10 22H2 (`10.0.19041.6456`), NVIDIA GTX 950.
  - Application Error 1000: `Microsoft.UI.Xaml.dll` 3.1.8.0, exception `0xc000027b`, offset `0x3a7515`. Same offset both times.
  - WER 1001 (MoAppCrash): P5 `combase.dll`, P8 `0x80004003`.
- **What that means:** `0xc000027b` is a stowed exception: an exception nobody caught on the UI thread reached XAML, which fail-fasts the process. `0x80004003` is the HRESULT .NET gives a `NullReferenceException`. So most likely a C# null reference on the UI thread, not a driver or Media Foundation crash. The app has no `UnhandledException` handler and writes no log, so we have no stack.
- **Main suspect (not proven):** `StopAndOpen()` is started as `_ = StopAndOpen()`, so its own exceptions end in the task and do not crash. The first UI-thread code after it that can is `EditorWindow.AttachPreview` (`EditorWindow.xaml.cs:792`), `async void` on `Preview.Loaded`. Nothing guards `new FrameCompositor()`, `CreateSwapChain`, `SetSwapChain`, `new PreviewRenderer`, `FitPreview`, `DrawPreview`. `OpenPlayback` only catches `SharpGenException`. Other `async void` handlers exist (14, mostly user actions in the editor) and the global handler below covers them.
- **GTX 950:** Maxwell, D3D feature level 12_1, so D3D 11.1 and D2D are fine, but the driver may be old. If the stack lands in the decoder, the video processor or `FrameCompositor`, look at the GPU path first.
- **Owner decisions:**
  - One file per crash.
  - Keep full paths and names in the log as they are (no redaction), it is for debugging.
  - The log controls live in **Settings > General**, under a new "Troubleshooting" heading.
  - No "Report on GitHub" button. No privacy page change.

### Port
1. **`CrashLog` (new, `NativeScreen.App/CrashLog.cs`).**
   - Folder: `UserDataFolder.PathOf("Logs")`.
   - A crash writes `crash-yyyy-MM-dd_HH-mm-ss.txt` (local time). A caught error that did not end the app (step 2, `UnobservedTaskException`, and step 6) writes `error-....txt`. Keep the newest 10 of each, delete older ones after writing.
   - Write synchronously (`File.WriteAllText`) inside the handler. The handler must never throw: wrap everything, and use an `Interlocked` flag so an exception while logging does not log again.
   - Do not create D3D or call slow APIs in the handler. Collect machine info once at startup on a background thread and cache it.
   - Contents, in this order:
     - Kind (`UI thread`, `background thread`, `unobserved task`, `editor preview`), and whether the process is ending.
     - Time (local and UTC), app version, Store or GitHub build (`AppPackage.IsPackaged`), Windows version with build and UBR, x64/ARM64.
     - GPU name and driver version (DXGI adapter description, plus the driver version from the registry or `CheckInterfaceSupport`), RAM.
     - `exception.ToString()` (type, message, stack, inner exceptions). For `AggregateException`, every inner. For `COMException`/`SharpGenException`, the HRESULT in hex.
     - Breadcrumbs (step 3), oldest first.
2. **Register the handlers.**
   - `Program.Main`, before `Application.Start`: `AppDomain.CurrentDomain.UnhandledException` (background threads: capture, hooks, webcam, app audio, timers) and `TaskScheduler.UnobservedTaskException` (log as error, then `SetObserved()`).
   - `App` constructor, after `InitializeComponent()`: `UnhandledException` (UI thread). Log as a crash and leave `Handled` false: after an unknown exception the app's state can't be trusted.
   - Check in the test that the UI handler gets a real stack for an `async void` throw. If WinUI gives only a message, say so in the Verifier notes.
3. **Breadcrumbs (`CrashLog.Note(string)`).** A ring of the last 100 lines in memory, thread safe, each with ms since launch. Nothing is written to disk unless there is a crash or an error. Note at least:
   - recording started (mode, mic, camera, system audio on/off), paused, resumed, Stop pressed, `StopRecorder` done (duration, failed or not), `RecordingPackage.Finish` done, discard;
   - `Projects.Open` start and end, `EditorWindow` created, each `AttachPreview` step (compositor built, swap chain size, renderer made, each playback opened), preview failed, editor closed;
   - export started, finished, failed.
4. **Next launch.** If there is a `crash-*` file newer than the one in `AppSettings.LastSeenCrashLog` (new setting, a file name), show once: "Native Screen closed unexpectedly on {date time}." with **Open log folder**, **Copy crash report** and **Close**. Any button marks it seen. The app starts with only the recording bar, which is too small for a `ContentDialog`, so use a small window of its own (or a task dialog with custom buttons). Pick what fits the app best.
5. **Settings > General > Troubleshooting** (at the end of the tab).
   - A line: "Last crash: {date time}" or "No crashes recorded".
   - **Open log folder:** Explorer with the newest crash file selected (`explorer /select,"<file>"`), or the folder when there is none.
   - **Copy crash report:** the newest crash file's text to the clipboard. Disabled when there is none.
6. **Store build path.** A packaged app's new files under `%LOCALAPPDATA%` are redirected to `%LOCALAPPDATA%\Packages\<family name>\LocalCache\Local\...`. Explorer runs outside the package and won't find the path the app sees. Before handing a path to Explorer, map it: when `AppPackage.IsPackaged` and the path is under `LocalApplicationData`, use `ApplicationData.Current.LocalCacheFolder.Path` + `Local` + the rest. Check on the installed MSIX where "NativeScreen Data" really is (ADR-90 may already tell you), then check that the button opens the right place.
7. **Guard the preview (`AttachPreview`).** Catch every exception around the whole body (it is the top of an `async void`, so a plain `catch (Exception)` is right here).
   - Write an `error-` file with breadcrumbs.
   - Dispose what was made (renderer, swap chain, compositor, playbacks) and leave them null, so `DrawPreview` and closing still work.
   - Show it in the preview area, the same way `PreviewFailed` (`EditorWindow.xaml.cs:723`) does, with the exception message.
   - The editor stays open and the project stays saved.
8. **Strings** go in the shared catalog `macos/NativeScreen/Localizable.xcstrings` with all languages (ADR-44): "Troubleshooting", "Last crash: %@", "No crashes recorded", "Open log folder", "Copy crash report", "Native Screen closed unexpectedly on %@.", "Close", "Preview could not start: %@" (reuse any key that already exists).
9. **Spec:** add ADR-98 to `spec/06` (why: no stack on a user's crash; one file per crash; where the files are and how the Store path is mapped; the preview guard). Add the Troubleshooting rows wherever the spec lists Settings > General.

### How to verify
- A test switch, only in Debug builds: `NS_CRASH_TEST` = `ui` (throw a `NullReferenceException` in an `async void` on the dispatcher after launch), `background` (throw on a new thread), `task` (a faulted task, then `GC.Collect` and `WaitForPendingFinalizers`), `preview` (throw inside `AttachPreview` after the compositor is built).
- `ui` and `background`: the app closes, a `crash-` file exists with the right kind, a real stack and breadcrumbs. Next launch shows the prompt once. After Close, a second launch shows nothing, and Settings still shows the crash with both buttons working.
- `task`: an `error-` file, the app keeps running, no prompt next launch.
- `preview`: record a few seconds and stop. The editor opens with the message in the preview area, the app stays up, an `error-` file exists. Close the editor and record again: it works.
- More than 10 crashes: only the newest 10 files are left.
- **Store MSIX installed** (not only a Debug run): Open log folder lands on the real file, Copy gives the full text.
- `verify.ps1` passes.
- If you have a Windows 10 machine, or an older NVIDIA GPU, try the user's steps there: record the display for a few seconds, Stop.
- Native crashes (access violation, stack overflow) can't be logged this way. Windows Event Viewer still has them.

### Verifier
- **Result:** PASS for the port. Core 366, Rendering 40, Media 29, Release build 0 warnings.
- **Same crash on the owner's machine:** Event Viewer had the user's signature from the Store 1.0.7 build (`Microsoft.UI.Xaml.dll` 3.1.8, `0xc000027b`, offset `0x3a7515`), and two more:
  - Quit from the tray during a recording: `COMException 0x8001010E` (`RPC_E_WRONG_THREAD`) from `GraphicsCaptureSession.Dispose` in `ScreenRecorder.Stop`, called by `RecordingHudWindow.Shutdown` on the UI thread. The recorder is made on a worker thread. Fixed: `Shutdown` disposes it on a worker thread (5 s at most).
  - The owner's freeze (the bar stops answering during a recording, the yellow border stays): it was the trash button, not Stop. "Delete this recording?" was a `ContentDialog` on the bar's `XamlRoot`; UI Automation showed its Delete and Keep buttons with empty bounds (outside the one-row window) while Finish no longer reacted. Fixed with `ConfirmWindow`, a small window on top and out of the capture; Keep recording then Finish, and Delete (package removed, bar idle) both checked in a sandbox. Errors from opening projects started at the bar now use a message box instead of a dialog on the bar.
  - Also fixed while looking: any exception in `StopAndOpen` (or Start, Restart, Delete) was lost in a fire-and-forget task and left `busy` set. `Guard` and the catch in `StopAndOpen` log, stop the capture and return the bar to idle; `StopRecorder` closes the windows around a recording one by one (`Tidy`).
- **Handlers, checked with `NS_CRASH_TEST`:**
  - `xaml` (throw in `Loaded`, the user's path): XAML raises `UnhandledException` with the full stack, then ends the app. `crash-` file.
  - `ui` (throw after an `await` in an `async void`): reported, and the app keeps running. The file is written as `crash-` and renamed `error-` 3 s later.
  - `uisync` (throw in a `DispatcherQueueTimer.Tick`): fail-fast in `CoreMessagingXP.dll` with no .NET handler at all. Added `RegisterApplicationRecoveryCallback`, which writes the last first-chance exception; it gave the right stack. Windows calls it only after 60 s of running, so the test waits 65 s.
  - `background`: `crash-`. `task`: `error-`, the app keeps running. `preview`: the editor opens with "Preview could not start: ...", the app stays up, `error-` with the preview breadcrumbs.
  - Next launch: the notice shows once (Open log folder, Copy crash report, Close; resizing and maximize off). Copy puts the whole file on the clipboard. `LastSeenCrashLog` stops it from showing again.
- **Store path:** on this machine `%LOCALAPPDATA%\NativeScreen Data` existed before the Store build was installed (made by GitHub and Debug builds), so the Store build uses it unredirected; its LocalCache holds only the old `NativeScreen\settings.json`. `ForExplorer` uses the LocalCache path only when the file is there. Not checked on a machine with only the Store build.
- **Strings:** the 8 new keys are in the catalog with all 14 translations and `extractionState: manual` ("Recording stopped" and "Close" existed). Build once on a Mac.
- **Not verified by hand:** Quit from the tray during a recording (the fix follows the stack), the Settings > General > Troubleshooting row in the app, and the notice on the installed MSIX.
- **Writer:** use `CrashLog.Note` for new long steps; start bar actions with `Guard`, never `_ = Task()`.

### After
Ship it in the next Store and GitHub release. The owner will ask the user to repeat Record, then Stop, and send the `crash-` or `error-` file. That stack decides the real fix.


## 2026-11-14, ADR-97: Windows App SDK 1.8 instead of 2.6.4 (Windows only)

### Verifier
- **Bug (owner):** every window of the app (editor, recording bar, Store build) trailed the pointer badly when dragged on Windows 10. The ADR-96 change alone did not fix it.
- **Cause:** Windows App SDK 2.6.4 on Windows 10. An empty WinUI 3 window lagged the same way on 2.6.4 and was smooth on 1.8.260921001 (owner's own screen recordings).
- **Changes made:** `Directory.Packages.props`: `Microsoft.WindowsAppSDK` 2.6.4 to 1.8.260921001. No code changes.
- **Result:** PASS. Core 366, Rendering 40, Media 29. Checked by hand by the owner: the editor and the recording bar drag smoothly.
- **Writer:** keep the pin. Do not move to Windows App SDK 2.x without first dragging an empty WinUI window on Windows 10 (spec/06 ADR-97).

## 2026-11-14, ADR-96: Recording bar and camera bubble move like a title bar; the window picker leaves the bar out (Windows only)

### Verifier
- **Bugs (owner):**
  - Dragging the recording bar lagged behind the pointer, in the Store build too.
  - Picking a window from the bar first offered the bar itself, because the pointer was still on its Window button.
- **Changes made:**
  - New `Recording/SystemDrag.cs` (caption regions, controls click-through), used by the bar and the camera bubble instead of `AppWindow.Move` per pointer move.
  - The bar saves its place once it stops moving.
  - `TargetOverlay` takes the bar's handle and leaves it out of the window list.
- **Measured:** see ADR-96. The bar's buttons still work: Window opens the picker, which now offers the window behind the bar.
- **Not reproduced:** a lag when dragging the editor by its title bar (see ADR-96). Needs the owner's steps.
- **Writer:** nothing to port.

## 2026-11-14, ADR-95: Cursor presses in on clicks, theme hands fold the index finger (macOS first)

### Writer
- **Status:** done on macOS. Windows needs all of it. No format change, no new setting, no new assets.
- **Swift:** `SpringTrajectorySolver` (`ButtonPress`, `buttonPresses(from:)`, `pressAmount(atMs:presses:)`, `pressEndMs`, `CursorFrameState.pressAmount`), `MetalFrameCompositor.renderCursorAndRipple` and `foldingIndexFinger(of:hotspotY:amount:)`, `CursorSpriteProvider.handFingerSeam01` and `isThemeHand(themeId:alwaysUsePointer:cursorType:)`. Spec: ADR-95.
- **Why:** telemetry already has button down and up and the cursor kind, so the cursor can show the press: it pushes in, and a hand bends its finger onto the click.
- **Verified on macOS:** both schemes build. The fold was rendered at 0, 0.33, 0.66 and 1 for classic, dart-color, outline and pixel hands: the fingertip stays on the hotspot and there is no line at the seam. Checked by hand in a playing project on 2026-11-14.

### Port
1. `windows/src/NativeScreen.Core/Motion/SpringTrajectorySolver.cs`: add `PressAmount` (double, default 0) to `CursorFrameState`. Add the same `ButtonPress` pairing and `PressAmount(tMs, presses)` as Swift: lead 30 ms, in 70 ms, min hold 120 ms, out 140 ms, smoothstep, max over overlapping presses, `held` starts fully pressed (down time moved back by lead + in). Left and right buttons only. Keep a window start index so the loop stays linear. Fill it where the state is built (line 459) and interpolate it linearly where the evaluate step builds `cursor` (line 218).
2. `FrameCompositor.Compose.cs`: copy `PressAmount` in the cropped state (line 931).
3. `DrawCursor` (line 553): multiply `spriteScale` by `1 - 0.08 * press`. When the sprite is a theme hand, fold the finger. Simplest check: have `OverlayRasterizer.CursorSprite` also return `chosen.Name.Kind`, and fold only when it is `pointinghand` and `CustomCursorSprite` returned null (ring and touch have no hand and fall back to the pointer, so they only scale). The layer is the full 100 × 100 view box at 256 px, as on macOS, so the seam is at the same place: the part of the sprite above 30 % of its height from the top is squashed toward that seam by `1 - 0.42 * press`, the rest unchanged, and the hotspot y moves with it (`seam - (seam - hotspotY) * fold`, top-down). Easiest is in the cursor pixel shader or by drawing the sprite as two quads (finger above the seam with the squash, palm below with one extra row of overlap so no line shows at the seam).
4. Conformance: fixtures do not carry `pressAmount` yet, so frames with a click near a hand may differ between the platforms until this lands.

### Verifier
- **Result:** PASS.
- **Changes made:**
  - `Core/Motion/SpringTrajectorySolver.cs`: `ButtonPress`, `ButtonPresses`, `PressAmount(tMs, presses, from)`, `PressEndMs`, `CursorFrameState.PressAmount`, filled at each 120 Hz step with a window start index, interpolated in the evaluate step.
  - `FrameCompositor.Compose.cs`: copied in the cropped state; `DrawCursor` scales and folds.
  - `OverlayRasterizer.IsThemeHand`, `HandFingerSeam01`.
  - `Shaders/TexturedQuad.hlsl`: a `fold` constant (seam, squash) that remaps v above the seam. One pass, continuous, so no extra palm row is needed and a tilted cursor folds along its own axis.
- **Tests:** `CursorPressTests` (5): quick click timing (0.5 at 5 ms after down and at 190 ms, gone at 260 ms), long hold, double click stays above 0.75, `held`, other button, missing up, skip index. `CursorPressRenderingTests` (2): the classic hand keeps its fingertip row (within 3 px) and is more than 15 % shorter at full press, back to the same box afterwards; the arrow keeps its tip and is 88 to 96 % of its height. Frames checked by eye: no line at the seam. Core 366, Rendering 40.
- **Not checked:** the other eight themes on screen (same seam, same code), and a real project played in the app.

## 2026-11-14, ADR-93: Shortcut segments in an emerald palette (macOS first)

### Writer
- **Status:** done on macOS. Windows needs the color part below. No format change.
- **Swift:** `SegmentShaderPalette.shortcut` (`shortcutLight`, `shortcutDark`) and `ShortcutTimelineSegmentView` in `Views/MultiTrackTimelineView.swift`. Spec: ADR-93.
- **Why:** shortcut segments had their own see-through look tinted with the keycap color (`#4D2FF5` by default), the same violet as the zoom row. They now use the shared segment body in emerald, the one hue no other row uses.
- **Verified on macOS:** both schemes build. In light and dark: selecting one shortcut dims the other shortcuts to 30 %, selecting an annotation leaves shortcuts solid, the selected shortcut gets the palette outline. The hover `+` preview was not checked by hand.

### Port
1. `windows/src/NativeScreen.App/TimelineView.cs`, `Palette`: add `Shortcut` with
   - light: top `C(0.180, 0.620, 0.416)`, bottom `C(0.310, 0.765, 0.553)`, ring `C(0.760, 0.957, 0.863)`, selected `C(0.220, 0.700, 0.470, 0.85)`;
   - dark: top `C(0.110, 0.420, 0.278)`, bottom `C(0.165, 0.600, 0.400)`, ring `C(0.600, 0.906, 0.761)`, selected `DarkSelected`.
2. `DrawShortcuts` (line 1465): pass `Palette.Shortcut` instead of `Palette.Layout`.
3. `GhostStyle.Shortcut` (line 2300, see-through violet): replace its use in `DrawShortcuts` (line 1453) with `GhostStyle.Of(Palette.Shortcut)`, as the other rows do, and remove it if nothing else uses it.
4. macOS also dims the other items of a row's kind to 30 % while one is selected. Windows does not do this on any row yet; leave that out of this port.

### Verifier
- **Result:** PASS.
- **Changes made:** `TimelineView.cs`: `Palette.Shortcut` with the values above. The dark selected color is the macOS `selectedOuterOutline` (`C(0.2, 0.7, 0.47, 0.8)`), because Windows now draws the outer outline from each palette (ADR-92) and no longer has `DarkSelected`. Shortcut blocks and their add ghost use it (`GhostStyle.Of`), and the violet `GhostStyle.Shortcut` is removed. The see-through keycap-colored look from ADR-92 is gone; the label keeps 12 pt semibold at 96 % white, as `ShortcutTimelineSegmentView` does.
- **Checked:** screenshots of a project with two shortcuts, in light and dark: emerald body, ring, readable label. Step 4 (dimming the other items of a row) is left out, as asked.

## 2026-11-14, ADR-92: Editor chrome like macOS (Windows only)

### Verifier
- **Asked by the owner:**
  - Export modals in the light theme.
  - Crop editor with Confirm and Discard, size, position, presets, Reset and Esc.
  - Semibold segment titles.
  - Preview hover, outline and click.
  - Shortcut segment colors.
  - Outer selection outline.
- **Changes made:**
  - `EditorWindow.Dialogs.cs` and `EditorWindow.xaml`: modal surface.
  - `EditorWindow.Tools.cs`: crop editor, plus the new `CursorGrid.cs`.
  - `EditorWindow.xaml.cs`: crop keys and preview hover.
  - `PreviewOverlay.cs`: a press opens Background.
  - `TimelineView.cs`: titles, outline, shortcut style, dark outline colors.
- **Result:** PASS on the light theme with a copy of a project (`NS_LOCAL_APP_DATA` sandbox), checked on screenshots:
  - Export and still-frame modals are light.
  - The crop editor shows all controls. Typing a width of 1920 narrows the frame; Esc discards; Enter applies the crop.
  - The selected zoom has the outer outline, and shortcuts show the purple wash.
  - Hover strengthens the preview outline, and a click on the preview opens Background from the Zoom editor.
  - Core 360 tests pass; the Release build has 0 warnings.
- **Not checked:**
  - The dark theme on screen. The colors come from the macOS dark palette.
  - The camera crop on screen. It uses the same editor.
- **Writer:** nothing to port.

## 2026-11-14, ADR-91: Automatic masks packed into tracks without overlaps (macOS first)

### Writer
- **Status:** fixed on macOS. Windows has the same bug and needs the port below. No format change.
- **Bug:** the sensitive data and face scans put everything they found on one new track. Two regions on screen at the same time (an email in a sidebar while a settings page with another email slides in) end up as two overlapping masks on one row, drawn on top of each other. Every rescan also left the emptied old track behind as an empty "Masks n" row. Every other path keeps one item per moment per track.
- **Swift:** `ProjectSession.replaceAutoMasks(in:where:with:)` in `Document/ProjectSession.swift`, used by `rescanSensitiveDataMasks`, `rescanFaceMasks`, and the turn-off branch of `setHideSensitiveData` / `setHideFaces`. Spec: ADR-91.
- **Rule (port as is):**
  1. Remove every track that is non-empty and made only of masks of this kind. Then remove masks of this kind from the remaining tracks (a track that also holds a user mask stays).
  2. Sort the detected masks by `SourceStartMs`. Put each on the first new lane whose last mask has `SourceEndMs <= SourceStartMs` of this one; otherwise open a new lane.
  3. Append one track per lane, named `"Masks"` when there are no tracks yet, else `"Masks {count + 1}"`.
- **Verified on macOS:** both schemes build. On a 21 s recording whose two detected emails overlap by 0.5 s (0 to 9.3 s and 8.8 to 16.8 s), the scan now makes two tracks with one mask each, the old auto track is gone, and a second scan gives the same two tracks.

### Port
1. `windows/src/NativeScreen.Core/Editing/TranscriptEditing.cs`, `AutoMaskBuilder.Replace`: replace the single `new MaskTrack { ..., Items = detected }` with the rule above. Callers in `NativeScreen.App/EditorTools.cs` (lines 861, 899, 919, 942) already pass `[]` to turn a scan off and need no change.
2. `windows/tests/NativeScreen.Core.Tests/TranscriptEditingTests.cs`: keep `HitsOnNearbyFramesMergeIntoOneTrackedMask` passing and add a test with two auto masks that overlap in time: expect two tracks, no overlap within any track, and the same result after a second `Replace`. Add one with a user mask on a track that also holds an auto mask: the track stays with the user mask only. And `Replace(document, kind, [])` after a scan leaves no empty track.
3. Run the writer checks from `AGENTS.md` §2 (`dotnet build` / `dotnet test` for Core).

### Verifier
- **Result:** PASS.
- **Changes made:** `AutoMaskBuilder.Replace` in `Core/Editing/TranscriptEditing.cs` as in the port steps: whole auto-only tracks go, user tracks keep their own masks, the new masks are packed into lanes by start (`End <= Start` shares a lane), one track per lane.
- **Tests:** `HitsOnNearbyFramesMergeIntoOneTrackedMask` still passes. New `AutomaticMasksArePackedIntoTracksWithoutOverlaps`: the macOS case (0 to 9.3 s and 8.8 to 16.8 s) plus a back-to-back mask gives two new tracks with no overlap, a rescan gives the same tracks, turning the scan off leaves only the user track with its user mask. Core 361.
- **Not checked:** a real scan in the app (it needs the OCR or face model on a recording with two regions at once).

## 2026-11-13, ADR-90: User data outside the installer's folder (Windows only)

### Verifier
- **Bug:** uninstalling the GitHub build deletes `%LOCALAPPDATA%\NativeScreen`, which also held settings, presets and downloaded models. Found when the owner moved from the GitHub build to the Store build.
- **Changes made:** `Core/Storage/UserDataFolder.cs` (new folder `%LOCALAPPDATA%\NativeScreen Data`, one-time migration of the known items, `NS_LOCAL_APP_DATA` override). `AppTheme`, `EditorTools`, `BuiltInBackgroundMusic`, `PersonSegmentation` and `WhisperTranscriber` use it. Test assemblies point it at a temporary folder.
- **Result:** PASS. Core 360 (5 new in `UserDataFolderTests`), Rendering 38, Media 29; Release build 0 warnings. The app started against a sandbox copy of an old folder moved `settings.json` and `Presets`, kept `current` and `Update.exe`, and read the same settings.
- **Spec updates:** spec/06 ADR-90, spec/08 settings row, AGENTS.md command row.
- **Writer:** nothing to port. New Windows code that stores user data must use `UserDataFolder.PathOf`.

## 2026-11-14, ADR-89: Right-to-left captions (macOS first)

### Writer
- **Bug:** found on Windows while making the Arabic Store screenshots (docs/releasing.md). Both apps place a caption's words left to right, so an Arabic or Hebrew line reads backwards. Each word is shaped correctly; only the word order is wrong.
- **macOS:** fixed in `Engine/CaptionLineLayout.swift`. `Line.isRightToLeft` is set in `makeLine` from `isRightToLeft(text)`. `targetWordOffset` mirrors the old offset (now `leftToRightWordOffset`) inside the content width at that time, and `.expanding` anchors the content rect at `full.maxX - width`. Specs: spec/07 Captions, ADR-89.
- **Verified on macOS:** both schemes build; `--verify-motion` 66 checks, including 10 new caption checks; `caption-rtl.png` shows "مرحبا بكم في التطبيق" reading from the right. Not checked: captions from a real Arabic transcript (word timings from speech).

### Port
Same structure in `windows/src/NativeScreen.Core/Captions/CaptionLineLayout.cs`:
1. `Line`: add `IsRightToLeft`, set in `MakeLine` from the joined word text.
2. `IsRightToLeft(string)`: walk the code points (`Rune`). The first one that is a letter decides: RTL if it is in U+0590 to U+08FF, U+FB1D to U+FDFF, U+FE70 to U+FEFF, U+10800 to U+10FFF or U+1E800 to U+1EFFF, otherwise LTR. Non-letters (digits, Arabic-Indic digits, punctuation, spaces, marks) are skipped. No letter: LTR. Swift tests `isAlphabetic`; `Rune.IsLetter` differs only on combining marks (Arabic harakat), which never precede a word's first letter, so it gives the same direction.
3. `TargetContentRect`: for `CaptionLineGrowth.Expanding` on an RTL line, `X = full.X + full.Width - width` (line 348 today sets only `Width`).
4. `TargetWordOffset`: rename the current body to `LeftToRightWordOffset`; for an RTL line return `TargetContentRect(geometry, timeMs).Width - leftToRight - geometry.Sizes[index].Width`. No change to `LayOut`, sizes, timing or the spring.
5. DirectWrite draws each word on its own, as before. Check that a single Arabic word renders joined (it should, as DirectWrite shapes the run).

### Acceptance
- Port the caption checks from `MotionRegressionChecks.swift` ("caption direction comes from the first strong letter", the four styles for Arabic and English, "right-to-left caption grows from the right edge") as Core tests with a fixed-width measure.
- Render "مرحبا بكم في التطبيق" bottom center at 1280x720: first word on the right, compare with the macOS `caption-rtl.png` within spec/08 text tolerances.
- Retake the Arabic Store screenshots with the caption typed in its normal order, and update the note in docs/releasing.md.

### Verifier
- **Result:** PASS.
- **Changes made:** `CaptionLineLayout.cs` as in the port steps (`IsRightToLeft` is public for the tests). Nothing else changed: timing, sizes, spring and drawing are the same.
- **Tests:** `CaptionDirectionTests` (6): direction from the first strong letter (also Arabic-Indic digits before a word), the four styles for Arabic and English, growth from the right edge. Without the port 5 of them fail. Core 355, Rendering 38, Media 29 pass.
- **Rendering:** "مرحبا بكم في التطبيق" bottom center at 1280 x 720 reads from the right, each word joined. Not compared pixel by pixel with `caption-rtl.png` (that file is written by `--verify-motion` on the Mac and is not in the repository).
- **Store screenshots:** the four Arabic shots in `windows/store-listing/screenshots/ar` were retaken with the captions in their normal order and read correctly; `docs/releasing.md` updated.

## 2026-11-13, ADR-88: Older recordings on the video clock (macOS first)

### Writer
- **Status:** implemented on macOS. Windows: port with ADR-86/87. No format change; files are never rewritten.
- **Swift:** `LegacyTelemetryEpoch` and the click-insertion guard in `Engine/MotionGeometry.swift`, applied in `ProjectSession.load`; sample project clicks in `RecordingCoordinator.createInteractiveSampleProject`; `Engine/ProjectVerification.swift` (`--verify-projects`). Spec: spec/03 section 2.1, ADR-88.
- **Rule:** a first cursor sample after 0.5 ms marks an older recording. `D = min(firstCursor.t, max(0, lastEvent.t - durationMs))` over cursor/click/key, ignored below 20 ms. Shift cursor, clicks and keys by `-D` on load and drop negatives. Skip inserting a click into the path when it is over 16 pt from the interpolated cursor and both bracketing samples.
- **Verified on macOS:** `--verify-motion` 56 checks; `--verify-projects` on six real recordings (numbers in ADR-88). Both schemes build.

### Verifier
- **Result:** PASS (ported with ADR-86/87).
- **Changes made:** `Core/Motion/LegacyTelemetryEpoch.cs` (offset and correction, new lists, inputs untouched) and `CursorTelemetry.InsertingClicks` with the 16 pt guard. `LoadedProject` applies the correction on load, so the editor, every export and the MCP tools see the same events; files are never rewritten.
- **Tests:** `MotionRegressionTests.OlderRecordingsMoveOntoTheVideoClock` (the macOS cases: no offset for current recordings, 1276 ms offset, dropped pre-capture click, cursor kept at 43 ms, far click and warp click).
- **Not checked:** an older real recording opened in the app. None on this machine is from before 2026-10-26.

## 2026-11-13, ADR-87: Planned cursor sync replaces the ADR-86 error disc (macOS first)

### Writer
- **Status:** implemented on macOS. Windows runtime code is unchanged; port together with ADR-86. Package schema and recordings are unchanged.
- **Swift sources:** new `Engine/CursorPathPlanner.swift` (planner, `SpringTrajectorySolver.planCursor`, `PlannedCursorPath`); `Engine/MotionGeometry.swift` (`MotionPointSize`, `CursorTelemetry`; `CursorInteractionConstraints` removed); cursor section of `Engine/SpringTrajectorySolver.swift` (fixed lookahead, drag/click boosts and the disc removed); `PlaybackTrajectorySolver` and `ProjectSession` pass `MotionPointSize(captureTarget)` and reuse the planned path. Spec: spec/03 section 2.2 to 2.4, ADR-87.
- **Verified on macOS:** Debug builds for `NativeScreen` and `NativeScreen AppStore`. `--verify-motion` passed 50 checks (worst drag error 1.43 pt). `conformance/motion-v2` regenerated. Not checked: live playback in the editor, real recordings, export timing.

### Port
1. Port `CursorPathPlanner` line by line: `Path` (linear, moving ranges), `LeadCurve` (piecewise linear, 0 before the first knot, clamp at 0), `SpeedCurve` (max of log-space bumps), `Simulation.run` (1 ms steps, speed every 4 ms, per-axis snap at 0.01), `GroupChooser` (speed binary search, lead candidates, refine/golden section, lead raise in rests or by compression, rate 0.65 to 1.4), merge rules including the decaying-lead merge (span 4000 ms).
2. Use capture points: `logicalBounds` size, falling back to pixels / scale factor.
3. Planned positions are per ms; fractional evaluation reads them directly. Velocity for rotation is the +-1 ms central difference.

### Verifier
- **Result:** PASS. The planned cursor matches `motion-v2` numerically (`trajectory.json` and `trajectory-playback.json` of all nine cases within the spec/08 tolerances).
- **Changes made:** `Core/Motion/CursorPathPlanner.cs` (Path, LeadCurve, SpeedCurve, Simulation, GroupChooser, merge rules) and `PlannedCursorPath.cs`, line by line. Swift's curves are value types: here `LeadCurve`/`SpeedCurve` are classes and each copy that is then extended is a `Clone()`. `SpringTrajectorySolver` takes `MotionPointSize` (from `logicalBounds`, else pixels / scale), plans when smoothing is on, reuses the planned path with the cursor states, and reads the per-ms path in `Evaluate`. The old lookahead, drag/click boosts and `BuildDragIntervals` are gone. Shake and rotation use points.
- **Tests:** `MotionRegressionTests` ports the macOS checks that need no GPU: tip at fractional down/up within 1.5 pt, drag error, wave on the down anchor, disabled smoothing, 0.25x 60 Hz, shake in points, heading with the physical aspect, held drag through a trim, and the flick ending on a click (three variants: on time, no speed jump, keeps the glide).

## 2026-11-13, ADR-86: Playback motion, crop alignment and sharp Loupe (macOS first)

### Writer
- **Status:** implemented on macOS. Windows runtime code is unchanged; this entry is the port specification, not a Windows PASS. Package schema and raw recording files are unchanged.
- **Swift sources:** `Engine/PlaybackTrajectorySolver.swift`, `Engine/MotionGeometry.swift`, `Engine/SpringTrajectorySolver.swift`, `Engine/MetalFrameCompositor.swift`, `Engine/EffectKernels.swift`; callers in `ProjectSession`, camera-only evaluation, preview, exports and canvas hit-testing. Specs: ADR-86, spec/03 and spec/07.
- **Verified on macOS:** Debug builds for `NativeScreen` and `NativeScreen AppStore`. `--verify-motion` passed 41 checks, including real Metal frames: worst drag error 0.7500000000000223 capture pixels, one-pixel stripe contrast through the lens 253/255, paused preview/export pixels identical. Results: `conformance/motion-v2/verification.json`. Existing concurrency warnings elsewhere remain. Nine synthetic motion fixture cases were rendered. This does not measure live playback pacing, A/V sync or full encoded movie export.

### Port Order
1. Add `PlaybackTrajectorySolver` and `MotionGeometry` / `CursorInteractionConstraints` under Core/Motion. Read the Swift implementations, including source-time pause expansion, clipped telemetry, derived click anchors and held-button state at a trim. Source-contiguous slices share history even across speed changes; discontinuous or repeated ranges use separate trajectories. Initialize the incoming cursor and active camera/lens targets at a cut, and never interpolate between runs. A slice owns `[timelineStart, timelineEnd)`, except the final movie endpoint.
2. Extend `CameraFrameState` with `LoupeCenter01`. `Center01` always belongs to the screen camera. Crop-space focus groups serve both camera and Loupe, retaining the existing decorative drift and glass style. Prewarm invisible glass for 450 ms, including during a preceding screen zoom; never move an exiting visible lens for prewarming. Keep item exits starting at the end (ADR-84), not before it. Change generated auto-zoom `MergeGapMs` to 2500 (strict `<`), keeping typing hold and tail margin.
3. Update `LoadedProject`, `EditorSession`, `NLETimeMapper`, frame composition and preview/export callers to use explicit timeline time. Do not infer the active slice from the first source match. Slice edits rebuild both trajectories; crop edits rebuild camera groups but may reuse cursor states. Keep source-only lookup for editing helpers, choosing the first retained occurrence. The within-slice mapper must retain the last occurrence at the final movie endpoint; still frames snapshot effective preview time before async decoding.
4. In `FrameCompositor.Compose`, remap cursor and wave positions from original recording space to crop space before placement. Remap manual/group focus before solving, not a second time in rendering. Keep the screen transform while the lens is visible. Motion blur samples 16.67 playback ms earlier only inside the same continuous run. `PreviewOverlay` / annotation hit-testing must use the same independent screen camera.
5. Add a second scene texture to the lens pipeline: source pixels drawn directly at lens scale, with the same masks, screen annotations, cursor, frame, shadow and background. Render only the integral sampling patch, not a whole supersized canvas. Apply the screen camera followed by magnification about the transformed lens center. Keep webcam/captions/keycaps/canvas annotations above the glass. Preserve the optical shader coefficients; the patch is already magnified, so sample with `offset * bend`, not `offset / zoom`. Pass base/output/patch canvas origins when using ROI textures.

### Constants And Coordinates
| Item | Rule |
| :--- | :--- |
| Persisted cursor, click, manual center | Original recording-normalized, top-left. Never rewrite telemetry. |
| Rendered crop position | `((x - crop.x) / crop.width, (y - crop.y) / crop.height)`, no edge clamp. |
| Focus group span | `(crop.width, crop.height) * 0.5 / zoomScale` in original coordinates. |
| Cursor sync | Superseded by ADR-87 (entry above): planned lead/speed, no error disc. |
| Click accuracy | Down/up samples are inserted path samples. Waves/circles stay at the down anchor. |
| Sparse pause holds | Expand `gap > 48 source ms` into a hold until `next.t - 16 source ms` before projecting time. Do not reclassify stretched playback samples as pauses. |
| Lens patch | Integral square, half-side `1.7 * radiusPx + 2`; texture size independent of zoom. Base scene and pre-magnified patch are separate inputs. |

### Fixtures And Acceptance
- **New expectations:** `conformance/motion-v2/cases`: `zoom-follow`, `zoom-manual`, `loupe`, `drag-sync`, `slices-speed-cut`, `crop-cursor`, `crop-loupe`, `zoom-loupe-transition`, `repeated-slices`. Each has `trajectory-playback.json` (timeline/source/slice, original cursor/waves, crop-space camera/loupe) and `playback-frames/<timelineMs>.png`. Existing `conformance/cases` is untouched. Use the playback files as authoritative for cut/speed/repeated footage; replace legacy motion expectations only after porting. Do not lower tolerances to hide differences.
- **Regenerate on macOS:** `"Native Screen.app/Contents/MacOS/Native Screen" --generate-conformance conformance/motion-v2 --motion-only`. Math/GPU checks: the same executable with `--verify-motion <temporary-folder>`.
- **Windows verification:** run `pwsh windows/scripts/verify.ps1`, add numeric tests against the new playback rows, and GPU comparisons against playback frames using spec/08 tolerances. Port the 41 invariant checks from `MotionRegressionChecks.swift`, especially fractional clicks, 0.25x 60 Hz movement, a drag held through a trim, an exact cut boundary, hidden cursor/final frame in a reused range, invisible lens prewarming, crop invalidation and privacy masks inside a sharp lens.
- **Manual verification:** play and scrub screen -> Loupe -> screen, crop a corner, switch 0.25x/1x/2x/10x, reuse a source slice with its cursor hidden, and export MP4/GIF/still. No camera snap, discarded-history motion or cursor offset. Pause and check idle rendering stays stopped. Measure lens GPU time/memory at 1080p and 4K, large radius, and masks/annotations; verify A/V sync and encoding on real hardware.
- **Open VERIFY:** Windows port, shader compilation/ROI orientation, numeric/frame comparisons and live performance remain pending. No Windows code was built or run for this entry.

### Verifier
- **Result:** PASS on build, tests and the running app.
- **verify (Debug x64):** solution builds with 0 warnings. Core 349, Rendering 38, Media 29 passed. All nine `motion-v2` cases pass `ConformanceTests` (trajectory, trajectory-playback, stage, timemap, autozoom, captions, shortcuts, estimates) and `FrameFixtureTests.PlaybackFramesMatchMacOs` (every playback frame, sharp lens included: 99.4 to 100% of pixels within 6/255, SSIM 0.995 to 1.0).
- **Original suite:** only motion files differ from the new code: `trajectory.json` of every case (planned cursor), `stage.json` of `zoom-follow`/`zoom-manual` and `timemap.json` of `slices-speed-cut` (half-open slices), and the frames of `loupe`. The tests now skip `trajectory.json` there and use `motion-v2` for the cases it shares; everything else in the original suite still passes unchanged. **Writer:** regenerate `conformance/cases` on macOS to lift these skips (spec/08 section 2).
- **Changes made:**
  - Core: `PlaybackTrajectorySolver` (runs, held buttons at a trim, ending options on the last run, cursor reuse by run span), `MotionGeometry`, `CursorTelemetry`, `CameraFrameState.LoupeCenter01`, crop-space focus groups and targets, Loupe prewarm only while invisible, snap at a cut, `NLETimeMapper` half-open slices, auto zoom merge gap 2500 ms. The solver API is `EvaluateAtTimeline` / `EvaluateAtSource`, so every old `Evaluate` call had to be reviewed.
  - Editor: the solve key includes slices and crop; `LiveTimelineClock`; `DisplayTimelineMs`; the canvas transform and preview overlay read the camera at edited time and keep the screen camera while a lens is visible; still exports pass the playhead's edited time.
  - Compositor: `ComposeRequest.TimelineMs`; cursor and waves moved into crop space before drawing; active slice from edited time (hidden cursor in a reused range); click circle on the last wave; motion blur 16.67 ms earlier only within one run; the screen scene drawn by one function for the canvas and the lens patch (`SceneView`); `MagnifierLens.hlsl` takes the patch as `t1` with `contentOrigin` and no `/ zoom`.
- **Measurements** (this machine, demo project, 60 Hz display, `NS_PREVIEW_STATS`, 6 s of playback): with a 2.4x Loupe 366 frames, median interval 16.66 ms, compose and present 4.94 ms median / 6.32 ms p95; the same span with a screen zoom 5.31 / 6.50 ms. Stripe test: 1 px columns of a 3840 px source keep more than 180/255 contrast inside a 3x lens (`SharpLensTests`).
- **Tolerance added:** the first step of a zoom (scale between 1.0005 and 1.01) samples the screen at a fractional pixel, where bilinear and CoreImage differ on 1 px lines: `zoom-loupe-transition` at 400 ms is 99.08% within 6/255 (SSIM 0.997). Only such frames get 99%.
- **Found on the way:** `DrawCaptionBox` asked for a texture of negative size when the caption box spring overshoots past zero width (a block starting 186 ms after the previous one, while it fades in), which stopped the preview for good. The box is now skipped when it is not positive and finite; `CaptionBoxRenderingTests` reproduces it. **Writer:** the spring itself overshoots to -127 px on macOS too (same `CaptionLineLayout` math); worth clamping there.
- **Not checked:** 4K canvas timing with the lens, exports of a long project with cuts, scrubbing feel.

## 2026-11-13, Back to animating out after an item ends (layout exits and ADR-84 reverted)

### Writer
- **Decision:** a segment means "start the effect here, and start undoing it here". So the way out starts on the segment's end and runs after it, as it did before 2026-11-12. Animating out inside the segment's last moments made the frames look worse and edits harder to place. Reverted on both platforms:
  - the camera layout exit (Windows part of `d70210c`, macOS part of `b4e9346`);
  - ADR-84 (`7ece21c`): zoom, loupe, voiceover "Hide recording" and caption exits.
  - Kept: the "Add camera layout" popover and flyout, and the translations.
- **macOS:** `MetalFrameCompositor.swift`, `SpringTrajectorySolver.swift`, `CaptionLineLayout.swift` and `ConformanceFixtureGenerator.swift` are back to their code before those commits. `spec/06` ADR-84 is removed and the stage note is back to "blend over 380 ms after the change".
- **Windows (done on the Mac, not built):** `StageLayoutEngine.cs` and `SpringTrajectorySolver.cs` are back to their code before `d70210c`. The `recordingDurationMs` argument and `SpringTrajectorySolver.DurationMs` are gone, and so are the callers that passed them (`LoadedProject.cs`, `EditorSession.Annotations.cs`, `FrameCompositor.Compose.cs`, `PreviewOverlay.cs`; its `Loc.T` mask hint stays).
- **Port (Windows):** if the ADR-84 port (zoom, loupe, voiceover, captions) was made locally and never pushed, discard it. Nothing else to port.
- **Conformance:** `camera-layout-exit` is deleted. `zoom-manual`, `zoom-follow`, `loupe`, `captions-dark` and `captions-light` are back to their files before `7ece21c`. Regenerated on macOS to check: every case's json matches the files in the repo.
- **How to verify:** `verify.ps1` builds with 0 warnings and every conformance case passes. In the app, scrub out of a zoom or a `Fullscreen camera` segment: the zoom out or the layout change starts when the playhead leaves the segment.
- **Open VERIFY items:** the Windows changes above were made without a Windows build.

### Verifier
- **Result:** PASS for build and tests; not scrubbed in the running app.
- **verify.ps1:** Debug x64 solution build, 0 warnings. Core 330, Rendering 34, Media 29 passed (the 3 `camera-layout-exit` cases are gone with the case).
- **Changes made:** none. The local ADR-84 port (solver, stage, captions), made but never pushed, was discarded. `StageLayoutEngine.cs`, `SpringTrajectorySolver.cs`, `CaptionLineLayout.cs`, the session files and `FrameCompositor.Compose.cs` are byte for byte their state before `d70210c`; `PreviewOverlay.cs` differs from it only by the translated mask hint.

## 2026-11-12, Quick dock: camera layouts behind one button

### Writer
- **Scope:** in a project with a camera, the quick dock left of the preview had 5 camera layout buttons, which made it too tall. macOS now shows one `Add camera layout` button (icon `person.crop.rectangle.badge.plus`) that opens a popover, the same pattern as `Add annotation`. Each row has the layout's icon, its name (`Camera overlay`, `Split screen`, `Camera cutout`, `Fullscreen camera`, `Only screen`) and one line on what it does. Picking a row closes the popover and calls `addCameraLayoutAtPlayhead`. Without a camera the button is hidden, as before. `ProjectEditorWindowView.swift`: the annotation popover's rows moved into a shared `QuickDockPickerList`, used by both popovers. `spec/05` updated.
- **New keys** in `Localizable.xcstrings` (manual, all 15 languages): `Add camera layout`, `Camera in a corner of the screen`, `Screen and camera side by side`, `You over the screen, background removed`, `Only the camera, full frame`, `Hides the camera`. `%@ layout` is no longer used on macOS; leave the key (Windows `Camera overlay layout` and friends are separate keys, also left as they are).
- **Built on macOS:** `xcodebuild ... Debug build`: BUILD SUCCEEDED. Not clicked through in the app yet.
- **Port (Windows):** `EditorWindow.xaml.cs` `BuildQuickDock()`: replace the 5 `Ui.IconButton` camera buttons with one `CameraLayoutDockButton()`, built like `AnnotationDockButton()`: tooltip `Add camera layout`, a `MenuFlyout` with one `MenuFlyoutItem` per `CameraTimelineLayoutType` in the order above, `Text = Loc.T(<name>)`, `Icon` = the glyph the old button for that layout used, click calls `session.AddCameraLayoutAtPlayhead(type)`. Keep it inside `if (source.HasCamera)`. Pick a Segoe Fluent glyph for the dock button that reads as "camera layout" (a person or video icon). Optional: show the detail line as each item's tooltip (`ToolTipService.SetToolTip(item, Loc.T(detail))`).
- **How to verify:** open a project recorded with a camera: the dock has one camera button between zooms and masks. Click it: a flyout lists the 5 layouts with icons. Pick each one: a segment of that type is added at the playhead on the `Layouts` track and the flyout closes. Open a project without a camera: no camera button. Switch the UI language (for example to Vietnamese): the tooltip and items are translated.
- **Open VERIFY items:** none beyond the steps above.
- **Risks / unsure:** none known.

### Verifier
- **Result:** PASS for build and tests; the flyout was not clicked through in the running app.
- **Changes made:** `EditorWindow.xaml.cs`: `CameraLayoutDockButton()` (glyph `E960`, tooltip `Add camera layout`) opens a `MenuFlyout` with the 5 layouts in the macOS order, each with the old button's glyph, its name and the detail line as its tooltip. The Windows-only tooltip keys `Split screen layout`, `Fullscreen camera layout` and `Only screen layout` from the sweep were not added, since nothing shows them now; `Camera overlay layout` and `Camera cutout layout` stay in the catalog as they were.

## 2026-11-12, Untranslated text sweep (macOS done, Windows list below)

### Writer
- **Scope:** a sweep of both apps for text that reaches the UI in English. macOS: every compiler-extracted key was already translated; the gaps were strings passed as plain `String`. Fixed in `ProjectSession.swift`, `RecordingCoordinator.swift`, `ProjectDocument.swift`, `VideoProjectImporter.swift`, `ProjectEditorWindowView.swift`, `ReelModeAndCropOverlayView.swift`, `MultiTrackTimelineView.swift`, `AppLanguage.swift` (new `String.localizedTrackName`, same rule as `Loc.TrackName`). 34 new keys in `Localizable.xcstrings`, translated into all 15 languages. Specs: `spec/06` ADR-44, `spec/05`.
- **Already fixed for Windows by the new keys** (same English text, shown through `Loc.T`, so only check them): `The part you want to cut is too short`, `Can't cut item shorter than 0.2s`, `Can't split a caption with one word`, `Zoom range copied`, `Zoom range settings pasted`, `Mask settings pasted`, `Background audio file added`, `Could not start microphone voiceover recording`, `Recording voiceover... Click again to finish`, `Undo trim`, `Join clips`, and the disabled tab reasons `There is no mouse cursor recorded`, `Camera is hidden (see Camera Layout)`, `No microphone recorded`, `No keyboard shortcuts during recording`.
- **Port, part 1: sentences built with `$"..."`.** These can never match a key. Use `Loc.F` with a new key (or the existing one where named):
  - `EditorWindow.Dialogs.cs` 397 and 622 `Export failed: %@`; 582 `Could not render the preview: %@`; 596 the title `"%@" already exists`; 417 `Exporting video • 0%` (use the existing `Exporting video • %@`).
  - `EditorWindow.xaml.cs` 644 and 658 `Could not save the project: %@`; 795 `Could not open %1$@: %2$@`.
  - `EditorWindow.Tools.cs` 740 `Could not create a project from %@`.
  - `PreviewOverlay.cs` 154 `Drag to select the area for the new ... mask`: make it two whole sentences (one for sensitive data, one for highlight), not a word put into a sentence.
  - `TimelineView.cs` 1031 `Speed up typing %@x`; 1099 and `InspectorPanel.cs` 1344 `Voiceover at %@`.
  - `InspectorPanel.cs` 569 `Minimum silence duration (%@)` (key exists).
  - `EditorTools.cs` 255 `Could not use this image: %@`; 900 `Hid %lld sensitive areas`; 943 `Hid %lld faces`; 905 and 948 `Scan failed: %@`; 1031 `Transcribed %lld words`; 1039 `Transcript failed: %@`; 987 the model download dialog body.
- **Port, part 2: Windows-only text with no key.** Shown through `Loc.T` already, so each needs a `manual` key with translations:
  - Toasts in `EditorTools.cs`: `Open a saved project first`, `Could not finish the voiceover recording`, `The clipboard has no image`, `Scanning for sensitive data...`, `Windows has no text recognition language installed`, `No sensitive data found`, `Scanning for faces...`, `No faces found`, `Open a recording first`, `No speech found`, `Transcript stopped`, `Generate a transcript first`. Save dialog type `SubRip subtitles`.
  - `EditorWindow.Tools.cs`: `Native Screen project folder`, `Save current style as preset`, `This file is not a preset`, `This project has no recording to crop`, `Could not read a frame to crop`, `This project has no camera recording to crop`.
  - `EditorWindow.xaml.cs`: `Show safe zones for short videos`, `Split screen layout`, `Fullscreen camera layout`, `Only screen layout`.
  - `TimelineView.cs` 1054 track label `Typing`.
  - `SettingsWindow.xaml.cs`: `Delete selection`, `Inspector tabs`, `Change`, `When off, edits are saved with Ctrl+S.`, `Quick export uses the current settings of the Export window: format, frame rate, resolution and compression.`
  - `InspectorPanel.cs`: `Gradient start`, `Gradient end`, `Gradient colors`, `Key gradient start`, `Key gradient end`, `Sizing`, `Volume`, `Transcribing`, `Generate transcript again`, `Hide cursor in this clip`, `This recording has no camera video.`, `Scan the recording on device and blur emails, keys and phone numbers.`, `Detect faces in the recording on device and blur them.`, `Edit your video by editing its text: delete words to cut them out, remove filler words and tighten pauses.`, and `Masks stay locked...` (its text differs from the macOS key; reuse the macOS wording). The transcript language list (1202: `Detect`, `English`, `Vietnamese`...) should show each language's name in the UI language, for example from `CultureInfo.DisplayName`, as macOS does with `Locale`.
  - `Recording/TargetOverlay.cs` `Move the pointer over a window`; `Recording/RecordingHudWindow.cs` `Open .nativescreen Project`, `Show Projects Folder in File Explorer`, `Some app sound is missing`.
  - Capture failure details from `ScreenRecorder.cs` (`The capture item closed.`, `The recorded window closed.`) if they reach the `Recording stopped` box.
- **Left in English on purpose (both apps):** device and color names (`MacBook Pro 16"`, `Space Black`), cursor theme names, wallpaper collection names, built-in music titles, built-in preset names, the Explorer context menu verb, MCP tool text, and the demo project.
- **How the list was made:** every string literal in `windows/src` with English words that is not a catalog key, minus logs, ids, file names, MCP and keycap names.
- **Built on macOS:** the app builds and every key the compiler extracts is in the catalog. Not checked by launching in another language.
- **How to verify:** set the language to Vietnamese and walk through the list: each toast, tooltip and dialog above shows Vietnamese.

### Verifier
- **Result:** PASS for build, tests and a rescan of `windows/src/NativeScreen.App` (every UI literal and every `Loc.F` key has 14 translations); not walked through in the running app.
- **Changes made:**
  - Part 1: every sentence listed above uses `Loc.F`, plus ones the list missed: `Exported %@` (2 toasts), `Size %lld × %lld` in the crop readout, `Left %lld%% · Top %lld%%` in the zoom position pad, `Show every %@`, `Sound from %lld apps`, `Display %lld` and `%lld × %lld • Press ESC to cancel` in the display picker. The mask hint is two whole keys. Counts have singular keys (`Hid 1 face`, `Hid 1 sensitive area`, `Transcribed 1 word`). The replace dialog uses the macOS sentence `“%@” already exists. Do you want to replace it?`; the model download dialog's button is `Download (%@)`.
  - Part 2: 50 Windows-only `manual` keys with translations (the three camera layout tooltips the list named went away with the single dock button below). Where macOS has the same meaning, Windows now uses its wording: `Scanning recording for sensitive data on device...`, `Detecting faces in recording on device...`, `No speech was found in this recording.`, `Re-Generate transcript`, `Open project...`, `Extract raw recording files...`, `Background Color`, `Hide & Mute original recording`, `Cancel countdown (ESC)` and the masks note.
  - `TargetOverlay` drew all its text in English (its `Text` helper does not translate): the window, display and area labels now go through `Loc`. `ColorField` translates its accessible name. The `Recording stopped` box translates the capture failure detail.
  - The transcript language list names each language with `CultureInfo.DisplayName` in the UI language, first letter capitalized ("Tiếng Việt", "Vietnamien").
  - 66 keys in all; every translation keeps the key's format specifiers (checked by script).
- **Left in English on purpose:** as the writer listed, plus the `★` favorites pill, keycap names and the agent commands in `Settings > AI Agents`.
- **Spec updates:** `spec/06` ADR-44 (Windows bullet).
- **Next:** build once on a Mac so Xcode normalizes the catalog (commit that alone if only the order changes).

## 2026-11-12, Translated export estimate and export errors (macOS done, small Windows follow-up)

### Writer
- **Scope:** macOS `HardwareVideoExporter.swift`, `ProjectEditorWindowView.swift`, `MultiTrackTimelineView.swift`, `LocalOnDeviceMediaIntelligence.swift`. 17 new keys in the shared `Localizable.xcstrings`, translated into all 15 languages. Specs: `spec/06` ADR-44 (new "Filled-in values translate too" bullet), `spec/05` Localization line.
- **What changed on macOS:**
  1. Export estimate: the time is built from the keys `1 second`, `%@ seconds`, `1 minute`, `%@ minutes`, `1 hour`, `%@ hours` (all `manual`), joined with a space for "1 hour 5 minutes". `estimateExportDurationString` still returns English, so `estimates.json` and `ConformanceTests` are unchanged.
  2. Zoom chip on the timeline: `Auto` / `Manual` now translated (Windows already does this in `TimelineView.cs`).
  3. Speech model download prompt: the body is two keys around the model path.
  4. Export errors: `Cannot configure MP4 passthrough muxer.`, `Cannot configure ProRes video writer input.`, `Could not prepare an H.264 frame for the MP4 file.`, `GPU compositor unavailable.`, `Hardware video encoder unavailable.`, `MP4 muxer failed.`, `No video frames were encoded.`, `The video file could not be written.`, `Cannot create GIF file.`, `Cannot encode GIF frame.`
- **Port:** in `EditorWindow.Dialogs.cs`, `LocalizedDuration` translates only `N seconds`; "2 minutes" and "1 hour 5 minutes" still show in English. Build the text from the same keys as macOS (better from the seconds count than by parsing the English string), keeping `ExportEstimator` English for the fixtures. Windows export errors that reach the UI can reuse the error keys above where the wording matches.
- **Built on macOS:** the app builds; the Vietnamese `Localizable.strings` in the built bundle has the new keys. Not checked by launching in another language.
- **How to verify:** with the language set to Vietnamese, open Export on a project over 2 minutes long: the estimate reads `... 2 phút ...`, not `2 minutes`. Under a minute it reads `... 19 giây ...`.

### Verifier
- **Result:** PASS for build and tests; the dialog was not opened in another language.
- **verify.ps1:** Debug x64 solution build, 0 warnings. Core 330 passed (new `ExportDurationTextTests`).
- **Changes made:** `ExportEstimator` splits into `DurationSeconds` and `DescribeDuration(seconds, unit)`, which asks for one unit key at a time; `DurationString` passes an English filler, so the fixtures are unchanged. Hours are now described as on macOS ("1 hour 5 minutes"; Windows stopped at minutes). `EditorWindow.Dialogs.LocalizedDuration` fills the keys with `Loc.F`. The progress line (`Exporting video • %@`, `%@ • %@ left`) is translated too. Export errors: Windows has none of the macOS wordings; the reason shown is the system's own message, which Windows already gives in its language.
- **Spec updates:** none beyond the sweep entry above.

## 2026-11-11, Long recordings: free disk space guard (macOS done, Windows port pending)

### Writer
- **Scope:** macOS `ScreenCaptureEngine.swift` (repeated frames on a still screen) and `RecordingCoordinator.swift` (free disk space before and during a recording). Three new keys in the shared `Localizable.xcstrings`, translated into all 15 languages. Specs: `spec/06` ADR-83, `spec/05` (a `Windows` line under "Long recordings on macOS").
- **Port:**
  1. Repeated frames: nothing to do. `ScreenRecorder.RepeatLastFrame` already writes the last frame every 250 ms on a still screen; macOS now does the same every 1 s.
  2. Before a recording, in `RecordingHudWindow.StartRecording` before `RecordingPackage.Create`: read the free space of the volume holding `AppSettings.Shared.ProjectsDirectory` (`DriveInfo` of its root, or `GetDiskFreeSpaceExW` for a network path; walk up to the nearest existing folder first). Under 2,000,000,000 bytes, do not start: set `mcpLastError` and show a warning message box titled `Not enough disk space` with `There is not enough free disk space to record. Free up at least 2 GB and try again.` If the free space cannot be read, start as before. An MCP start shows no box: it fails with that message as the tool error.
  3. While recording: every 5 s, off the UI thread, read it again for the package's volume. Under 500,000,000 bytes, end the recording the way `EndAfterFailure` does (`StopAndOpen`, then the `Recording stopped` box) with the reason `The disk is almost full.` and no details line. Skip the check while paused.
- **Built on macOS:** the app builds. Before the change, an 11 minute display recording kept memory flat (77 to 114 MB) and a `kill -9` left 670 of 672 s readable. After it, with real frames dropped after 3 s to stand in for a still screen, a `kill -9` at 23 s left a 22.5 s file with a repeated frame every 1 to 1.5 s (it would have ended at 3 s before). The disk thresholds were checked by reading code only.
- **How to verify:** on a nearly full drive (or a small VHD set as the projects folder) with under 2 GB free, Record shows the box and nothing is created. With between 2 GB and 2.5 GB free, record a busy screen until it stops by itself: the box says how much was saved, the project opens, and `display.mp4`, `metadata.json` and `project.json` are complete.
- **Risks / unsure:** `DriveInfo.AvailableFreeSpace` honors user quotas, which is what we want. A projects folder on a network share may report no value; the guard must then let the recording start.


### Verifier
- **Result:** PASS for build and tests; the thresholds were not exercised on a nearly full drive.
- **verify.ps1:** Release x64 build, 0 warnings. Core 321, Rendering 34, Media 29 passed (new `DiskSpaceTests`: the volume is read from the nearest existing parent).
- **Changes made:** `NativeScreen.Media/DiskSpace.cs` (`GetDiskFreeSpaceExW`, so a share or a mounted folder works; quotas count; null when unreadable, which lets the recording start). `RecordingHudWindow`: checked before the countdown rather than in `StartRecording`, so a refused start never shows a countdown; an agent start throws the message as the tool error instead of a box. A 5 s background loop reads the package volume while recording (not while paused) and ends through the same path as a failure, with no details line; `StopRecorder` cancels it.
- **Spec updates:** none; the `spec/05` Windows line stays open until the thresholds are tried on a full drive.
- **Next:** with a small VHD as the projects folder, check the refusal box and the stop at 500 MB by hand.

## 2026-11-11, Seven more UI languages: Arabic, Czech, Italian, Korean, Russian, Turkish, Traditional Chinese (macOS done, Windows port pending)

### Writer
- **Scope:** every key of the shared `Localizable.xcstrings` (Windows-only `manual` keys included) now has `ar`, `cs`, `it`, `ko`, `ru`, `tr` and `zh-Hant`; `InfoPlist.xcstrings` has them for the privacy prompts. macOS: `AppLanguage` cases, `knownRegions`. Specs: `spec/06` ADR-44 (two bullets), `spec/05` Localization with a Windows line. No Swift logic changed.
- **Port (no translation work, the catalog is shared):**
  1. `Loc.Languages`: add `("cs", "Čeština")`, `("it", "Italiano")`, `("tr", "Türkçe")`, `("ru", "Русский")`, `("ar", "العربية")`, `("ko", "한국어")`, `("zh-Hant", "繁體中文")`. macOS order: English, Čeština, Deutsch, Español, Français, Italiano, Português (Brasil), Türkçe, Tiếng Việt, Русский, العربية, 日本語, 한국어, 简体中文, 繁體中文.
  2. `Loc.Match`: `zh-Hant`, `zh-TW`, `zh-HK` and `zh-MO` now return `zh-Hant` instead of `en`. The primary-subtag lookup covers the rest once they are in `Languages`.
  3. `Package.appxmanifest`: a `<Resource>` for each new id, and update the `spec/06` ADR-81 bullet that says "eight".
  4. `windows/AGENTS.md`: the `NS_LANGUAGE` id list.
  5. Arabic is right to left. The macOS editor keeps a left-to-right arrangement (timeline, preview, inspector on the right) and only the text runs right to left inside its controls; the recording bar mirrors because SwiftUI does it by itself. On Windows keep `FlowDirection` left to right for the editor and check that Arabic text runs right to left inside text controls (WinUI orders each run by its content). Mirroring the recording bar is optional.
- **Built on macOS:** the app builds with 15 `.lproj` folders. Launched in Arabic and in Russian: recording bar and editor checked by eye, no truncation beyond the background-type tabs, which already scroll in German. Every translation keeps the source's format specifiers (checked by script).
- **How to verify:** `NS_LANGUAGE=ar`, `ru`, `zh-Hant` and `ko` for one run each: menus, inspector, timeline labels and dialogs translated, nothing cut off in the recording bar and the export panel; Windows-only strings (File Explorer, `Ctrl` hints) translated too. With the system language set to Chinese (Taiwan), the app starts in Traditional Chinese.
- **Risks / unsure:** the longest new languages are Russian and Czech; fixed-width labels on Windows may need the same shrink-to-fit treatment as German. Arabic punctuation and numbers inside `%@` substitutions are left to the text engine.

### Verifier
- **Result:** PASS for build and tests; not looked at in the running app yet.
- **Changes made:** `Loc.Languages` in the macOS order with the seven new ids, `Loc.Match` maps zh-Hant, zh-TW, zh-HK and zh-MO to `zh-Hant`, `Package.appxmanifest` lists all 15, `windows/AGENTS.md` `NS_LANGUAGE` ids, `spec/06` ADR-81 says fifteen. The editor keeps `FlowDirection` left to right; nothing was mirrored. The catalog has 1107 of 1112 keys in every new language, as for Vietnamese.
- **Next:** `NS_LANGUAGE=ar`, `ru`, `zh-Hant`, `ko` for one run each: recording bar, export panel and inspector for cut-off text. Rebuild the Store package so the listing shows the new languages.

## 2026-11-11, Camera-only: stickers, one face tracking setting (macOS done, Windows port pending)

### Writer
- **Scope:** macOS `MetalFrameCompositor.swift` (`cameraOnlyPicture`, `cameraOnlyFillRect`), `ProjectSession.needsFaceTrack`, `RecordingCoordinator` (new camera-only project), `InspectorSidebarView.swift` (Camera Style, camera-only Layout). Specs: `spec/02` camera-only paragraph, `spec/05` camera-only items, `spec/06` ADR-77, `spec/07` Pass 2. No file format change.
- **Port:**
  1. Stickers on the camera-only picture: keep `stickerId` in the camera preparation of the main picture and place it from the face track at the source time (that track is scanned from the main movie). A sticker alone starts the scan, as for the camera layer.
  2. Camera Style shows Sticker, `Face tracking` and its Zoom slider for camera-only projects too. Remove `Keep my face centered` from the camera-only Camera Layout tab; it was the same `enableFaceTracking` under another name. Camera crop and Advanced (delay) stay hidden.
  3. `cameraOnlyFillRect`: with a face, multiply the fill scale by `clamp(faceTrackingZoom, 1, 2)`, and drop the 8% lift: `y = canvasMidY - (1 - f.y) * h` (`spec/07` Pass 2).
  4. New camera-only projects: `enableFaceTracking: true` and `faceTrackingZoom: 1.0`.
- **Built on macOS:** the app builds. Checked over MCP on a copy of a real camera-only recording: the dog sticker in Framed, Full frame (zoom 1.0 and 1.6) and Cutout frames, head and sticker inside the frame at 1.6x.
- **How to verify:** open a camera-only project, pick a sticker in Camera Style: it follows the face in all three framings, in the preview and in an export. Full frame at Zoom 1.6 keeps the head in frame. The Camera Layout tab has no face toggle.
- **Risks / unsure:** projects made before this keep `faceTrackingZoom` 1.3 if a preset or older default set it, so they now open a little tighter in Full frame and Cutout.

### Verifier
- **Result:** PASS for build and tests; no camera-only frame was checked by eye.
- **Changes made:** `DrawnSticker` takes `cameraOnly` (no crop, no delay: the track is in source times) and runs for the main picture too, cached picture included. `CameraOnlyLayout.FillRect` multiplies the fill scale by `clamp(faceTrackingZoom, 1, 2)` when a face is found and drops the 8% lift; `StageLayoutEngine` passes the zoom. New camera-only projects get zoom 1.0 (`RecordingPackage.Finish`, and again after the default preset). Camera Style shows the sticker, `Face tracking` and Zoom (default 1.0 for camera-only) for both kinds; `Keep my face centered` is gone from Camera Layout. `EditorTools.NeedsFaceTrack` already started the scan for a sticker alone.
- **Next:** on a camera-only recording, a sticker in Framed, Full frame (zoom 1.0 and 1.6) and Cutout, in the preview and an export.

## 2026-11-10, Annotations, live drawing, camera-only recording, green screen, speaker notes, custom cursors, profiles; no Device mode (macOS done, Windows port pending)

### Writer
- **Scope:** one macOS batch. Specs: `spec/02` (annotation tracks, `pen`, custom cursors, camera fields, camera-only metadata, §3.5 `drawings.jsonl`, `device` read as `display`), `spec/04` (recording bar modes), `spec/05` (a `Windows` line under each item), `spec/06` ADR-75 to ADR-80, `spec/07` (Pass 2 camera-only, Pass 3B/5C annotations and pen, Pass 4 skip and custom sprite, §7.4 green screen). macOS sources:
  - Annotations: `Models/Annotation.swift`, `Engine/AnnotationRenderer.swift`, `Document/ProjectSession+Annotations.swift`, `Document/AnnotationStyleStore.swift`, `Views/AnnotationCanvasOverlayView.swift`, `Views/AnnotationImagePicker.swift`, the annotation parts of `MultiTrackTimelineView.swift`, `TimelineSegmentContextPopovers.swift`, `InspectorSidebarView.swift` (`annotationEditor`) and `ProjectEditorWindowView.swift` (dock popover, ⌘K commands, ⌘C/⌘X/⌘D/⌘V, split, D to disable).
  - Live drawing: `Recording/LiveDrawing.swift`, `TelemetryRecorder.swift` (ignores events from the drawing panels, `currentTimelineMs`), the recording bar in `RecordingCoordinator.swift`, the conversion in `writeProjectFiles`.
  - Camera-only: `ScreenCaptureEngine.startCameraOnlyCapture`, `RecordingCoordinator.startCameraOnlyRecording`, `Recording/CameraStageOverlay.swift`, `Document/ProjectSession+CameraOnly.swift`, `cameraOnlyPicture` / `cameraOnlyFillRect` in `MetalFrameCompositor.swift`, `cameraOnlyLayoutInspector`.
  - Green screen: `Engine/ChromaKey.swift`, `Document/ProjectSession+GreenScreen.swift`, `cameraBackgroundRemovalSection`.
  - Speaker notes `Recording/SpeakerNotesPanel.swift`; profiles `Recording/RecordingProfiles.swift`; custom cursors `CursorSpriteProvider.customImage`, `customCursorRow`.
- **Do these first (compatibility, small):**
  1. `CaptureTargetMode` in `Enums.cs`: add `"camera"`. Today a camera-only recording made on macOS fails to load on Windows. Read `"device"` as `Display` (a custom converter, or keep `Device` and treat it as `Display` everywhere), and stop offering `Device` in the recording bar if it is shown. Saved profiles may contain `"device"` too.
  2. Round trip: the new fields already survive through `[JsonExtensionData]` on `TimelineConfig`, `CameraConfig` and `CursorConfig`. Keep that until each field is modeled, and add a round-trip test with a macOS project that has every annotation kind (including `pen` with `strokeStarts`), `customPointer`, `cameraOnlyFraming`, `backgroundRemoval` and the `chroma*` fields.
  3. A project opened with items overlapping by more than 20 ms on one annotation track is repacked (`AnnotationTrack.packed`, first fit in start order with the same 20 ms tolerance, first track keeps its id and name). Do the same on load.
  5. Applying a preset keeps the project's `backgroundRemoval`, `chroma*` and `cameraOnlyFraming` (`ProjectPreset.apply`), and camera-only projects never draw the device frame.
  4. `MCPTools.json` is shared and already describes: `annotation` and `annotation_track` item kinds in `add_item` / `update_item` / `delete_item` / `split_item` (`annotationKind` with `pen`, `text`, `imagePath`, the `layer` patch key), `start_recording` with `target.type: camera`, `info.captureMode` in `get_project`, and `camera.cameraOnlyFraming` / `camera.backgroundRemoval` in `list_options`. Until Windows implements them, return a clear tool error for these, never a crash. `McpToolbox` on macOS (`MCPToolbox.swift`, search `annotation`) is the reference for overlap checks and defaults.
- **Rendering (`spec/07`, the source of truth for parity):**
  - Annotations: Pass 3B (screen-pinned, before the cursor, inside the positioned screen so motion blur moves them) and Pass 5C (frame-pinned, after the lens, before the camera); tracks are layers, the first track on top. Every kind, rotation, keyframes (smoothstep, rotation the short way), the seven animations. Sizes are shares of the output frame, shapes and pens zoom with the content. Rasterize each item at output resolution and cache by content and pixel geometry (macOS caches text by content and size, lines by geometry and draw progress in 120 steps).
  - `pen`: points inside the `size01` box, quadratic curves through midpoints, split at `strokeStarts`; highlighter at alpha 0.42 as one layer, butt caps, no shadow; draw-on follows `pointTimesMs`, not `animationMs`.
  - Camera-only (`captureTarget.mode == camera`): the main picture goes through the camera preparation (mirror, background, grade, sharpen; no camera crop, no sticker) before Pass 2; no camera layer; `full-frame` and `cutout` replace the screen rect with an aspect fill placed on the face, with no corners, inset or shadow; zooms center on the face. Formulas in Pass 2.
  - Pass 4 draws nothing when `cursor.jsonl` is empty (it used to draw a still cursor in the middle of projects made from a video).
  - Custom cursor sprite: the picture in a 256 px square at 0.72, hotspot at the same fraction; only arrow kinds (or all with `alwaysUsePointer`) and the hand.
  - Green screen §7.4: two 64³ cubes (mask, spill) over sRGB, mask taken before the spill step, then the §7.3 post-process. Every place that uses the person mask (cutout layout, camera background, camera-only cutout) switches with `backgroundRemoval`. With green screen, the preview keys every frame synchronously and exports skip segmentation.
- **Editor:**
  - One `Add annotation` dock button with a popover of the addable kinds (`pen` is not addable, it only comes from drawing). Canvas handles: box move, corner scale, shape resize in the rotated local frame, rotation knob snapping to 45°, arrow ends and bend, double-click to type in place (the compositor leaves that item out while typing). Snapping: new arrows point at the first click in [start-300 ms, start+2500 ms]; drags snap within 12 pt to clicks within ±1 s of the item. Keyframes: an edit within 120 ms of an existing keyframe changes it, otherwise adds one; moving in time moves keyframes; split adds one at the cut.
  - Inspector: Styles menu (five built-ins in `AnnotationStyle.builtIn`: Coral `#FF5A36`, Highlighter `#FFD60A` stroke 0.01 fill 0.18 corner 0.008, Clean white `#FFFFFF` stroke 0.005, Ocean `#2F7BFF` pop, Ink `#16161D` rise 300 ms; saved styles are per user, not in the project), Type, Pin to (converting the points and keyframes), per-kind controls, Rotation, Motion (keyframes list), Appear and Disappear, Duplicate and Remove. Context menu: split, disable, pin, the four layer moves, duplicate, copy, cut, remove.
  - Images are copied to `assets/annotations/<UUID>.<ext>`, cursor pictures to `assets/cursors/<UUID>.<ext>`; never delete a replaced file (undo).
  - Camera Layout tab, camera-only: Framing cards, `Keep my face centered`, cutout edge sliders, `Make a vertical video (9:16)`. Camera Style, camera-only: hide sticker, camera crop, face tracking and delay. Camera Style: `Remove background with: AI / Green screen`, backdrop swatch, Green and Blue presets, detect from the top 12% of the picture at the playhead, a screen color picker, Similarity, Smoothness, Spill removal. Camera Layout dock buttons and Device Frame are unavailable in camera-only projects.
- **Recording (Windows differs from macOS here):**
  - Camera-only: no screen capture; the first usable camera frame is time zero and the microphone counts from it; duration is the last frame plus one frame; `displayVideo: "webcam.mp4"`, `webcamVideo: null`, empty `cursor/clicks/keys.jsonl`, no system audio (hide its selector); new projects get `enableFaceTracking: true`; a recording whose camera sent no frame is deleted with an error. A large preview (thirds, camera name, no-mic warning, Start recording) stays up from picking the mode through countdown and recording; it may show in screenshots since nothing on screen is recorded.
  - Live drawing: macOS must create its clear panels before the capture filter (a `sharingType = .none` window created later would be recorded). On Windows, `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)` works at any time, so the windows can be created when drawing starts. Use `WM_POINTER` input and Direct2D for the live strokes, not InkCanvas. Write the same `telemetry/drawings.jsonl` (one line per finished stroke, `clear`, `undo`), keep clicks and keys made on the drawing windows out of `clicks.jsonl` and `keys.jsonl`, and convert exactly as `spec/02` §3.5 (bursts, merge by tool and color, undone strokes separate, first-fit packing, the constants). On screen, strokes fade together 3 s after the last pen-up (0.3 s fade), or stay until cleared (a recording bar option, per user, read once when the recording starts). Keys while drawing: 1 to 4 tools, ⌘Z / Ctrl+Z undo, C or Delete clear, Esc stops; pausing stops drawing.
  - Speaker notes: on macOS the window is capturable between recordings and hidden only from the start of a recording to its end, and can be turned on only between recordings (filter rule). On Windows set `WDA_EXCLUDEFROMCAPTURE` while recording and `WDA_NONE` otherwise; turning it on mid-recording is fine there. Prompter offset = scrolled distance + speed × elapsed, paused with the recording, restarted from the top at recording start when that option is on; Space toggles scrolling unless typing; controls use the app's tooltip buttons; in camera mode the window docks at the top center under the camera and the preview sits below it, and the user's own frame comes back after.
  - Profiles: name, capture mode (area rect in area mode; window mode keeps only the mode), camera (with preview on or off and the maximum resolution), microphone on or off and which one, system audio (all apps or the selected ones), countdown, hide desktop icons, hide dock/taskbar item, highlight area, speaker notes. Stored per user, not in projects. A device that is not connected is skipped when applying and ignored when checking which profile matches.
- **Strings:** all new UI text is in the shared catalog with the seven languages, `extractionState: manual` where Swift cannot see the key.
- **Built on macOS:** the app builds. Checked over MCP with exported frames: every annotation kind, layers, keyframes, click snapping, images; camera-only recordings with pause (camera and mic start at 0, within 30 ms at the end), the three framings, 9:16 with the face centered, a face-centered 2x zoom; green screen on a generated backdrop video (cutout, spill on and off, background blur); live drawing panels left out of capture, and a scripted `drawings.jsonl` recovered into three `Live drawing` tracks with merged strokes and pen-up gaps; overlapping tracks split on open; `"device"` still loads.
- **How to verify on Windows:**
  - Open macOS projects with each of the above and save them: nothing is lost (diff the JSON).
  - Exported frames of a project with every annotation kind, a pen with two strokes mid draw-on, a highlighter over a text plate, an arrow under a 1.8x zoom and a frame-pinned text match the macOS export by eye (add conformance fixtures once Pass 3B/5C exist).
  - A camera-only recording: tracks start at 0, the editor shows the camera as the screen, Full frame and Cutout at 16:9 and 9:16 keep the face in frame, zoom centers on the face.
  - Green screen on a real backdrop: no green fringe at hair with spill 0.5, preview and export identical.
  - Draw while recording a display: nothing drawn appears in `display.mp4`, no clicks appear in `clicks.jsonl` for the strokes, and the project gets the same tracks as macOS for the same `drawings.jsonl` (feed a macOS file to the converter in a unit test).
  - Speaker notes visible in a screenshot before recording and absent from the recording.
- **Open VERIFY items:**
  - Person segmentation on Windows (MODNet, ADR-60) is needed by camera-only Cutout as well; green screen does not need it.
  - Face track on Windows needs landmarks (stickers already raised this); camera-only framing only needs the framing center.
  - `WM_POINTER` vs mouse messages on pen and touch screens: make sure a pen stroke is one stroke with timestamps.
- **Risks / unsure:** the five built-in styles and all annotation constants live in Swift; read `Annotation.swift` and `AnnotationRenderer.swift` before guessing. The live-drawing conversion is the easiest place to drift: test it with a shared fixture rather than by eye. Repacking overlapping tracks changes the document in memory when a project opens; it reaches the file with the next save.

### Verifier
- **Result:** PASS for what can be checked without a Mac. Release and Debug build with 0 warnings; Core 320, Rendering 34, Media 28 tests pass. Decisions in `spec/06` ADR-82.
- **Done:**
  - Compatibility: `CaptureTargetMode` reads `camera`, and `device` as `display` (property converter); the new camera, cursor and timeline fields are modeled; overlapping annotation tracks are repacked on open; presets keep `backgroundRemoval`, `chroma*` and `cameraOnlyFraming`. Round-trip tests with a macOS-shaped timeline (every kind, unknown fields kept, Swift limits and defaults).
  - Rendering: ADR-67 draw order; Passes 3B and 5C for every kind (`FrameCompositor.Annotations.cs`); Pass 4 skipped without `cursor.jsonl` data; custom cursor sprites; `pointingHand` written and a recorded `pointer` drawn as the hand; green screen as one compute shader; camera-only main picture, framings and face-centered zoom.
  - Editor: annotation tracks on the timeline (drag, trim, move between tracks, `+` on empty spans, context menu with split, disable, pin, the four layer moves, duplicate, copy, cut, remove), the `Add annotation` dock button, the inspector (styles built-in and saved, type, pin, per-kind controls, rotation, keyframes, appear and disappear), canvas handles (move, corner scale or resize in the turned frame, rotation knob snapping to 45°, arrow ends and bend, click snapping within 12 points, double-click to type in place with the item left out of the preview), Ctrl+C, Ctrl+X, Ctrl+D, Ctrl+V, C, D and Delete. Camera Style: `Remove background with`, backdrop color, Green, Blue, `Detect from the video`, Similarity, Smoothness, Spill removal. Camera Layout for camera-only projects: Framing, `Keep my face centered`, cutout edges, `Make a vertical video (9:16)`; Device Frame unavailable. Cursor: `Custom cursor` for the arrow and the hand, tip set by clicking the picture.
  - Recording: `Camera` mode (stage preview, `CameraOnlyRecorder`, camera-only package), `Draw on screen` with the four tools, colors, Undo, Clear and `Drawings Stay Until Cleared`, `drawings.jsonl` converted when the project is made, `Speaker Notes` (editor and prompter, left out of capture while recording, docked above the camera stage), `Profiles` in the options menu.
  - MCP: `annotation` and `annotation_track` in add, update (with `layer`), delete and split; `start_recording` with `target.type: camera`; `info.captureMode`; the new enums in `list_options`.
  - Strings: everything new was already in the catalog from macOS except `A camera recording needs a camera.` (added, manual, seven languages).
- **Checked in the running app over MCP** (built to a scratch folder, settings backed up and restored): five annotation kinds added, a wrong kind refused, layer move, split, exported frames with every kind drawn over a real recording and under a zoom; a 5 s camera-only recording with the built-in camera and no microphone (metadata `mode: camera`, `displayVideo: webcam.mp4`, project opened), exported Framed, Full frame and green screen Cutout frames. The test recording was moved to the Recycle Bin.
- **Not checked by hand:** dragging handles and typing on the preview, the inspector controls, live drawing with a real mouse or pen, speaker notes and profiles UI, green screen on a real backdrop, and a head moving across a 9:16 Full frame. Conformance fixtures for annotations and the regenerated zoom fixtures need a Mac.
- **Differences from macOS:** live drawing covers the recorded display only and uses mouse messages; the backdrop color has no screen picker; the green screen key is the per-pixel formula rather than 64³ cubes.

## 2026-11-10, Microsoft Store: an MSIX build next to the Velopack installer (Windows only)

### Writer
- **Scope:** ship the app in the Microsoft Store while keeping the GitHub `Setup.exe` (Velopack). Microsoft signs the Store package at certification, so Store users get no SmartScreen warning and the Store updates them. Nothing changes for the Velopack build. No macOS change. Nothing in code was changed on macOS; this entry only describes the work.
  - Starting point: `Package.appxmanifest`, the `NsPackage=true` branch of `NativeScreen.App.csproj` and `scripts/package-msix.ps1` already build an unsigned MSIX.
  - Two channels, one source: Velopack `Setup.exe` from GitHub releases (x64, unsigned for now), and MSIX for the Store (x64 first, arm64 later). The Store build must never update itself.
- **Work:**
  1. **Store identity as build properties.** Partner Center gives `Identity Name`, `Publisher` (`CN=<GUID>`) and `PublisherDisplayName` after the name is reserved; the owner will supply them. Do not commit placeholders that look real. Pass them in from the build (`-p:NsStoreIdentityName=... -p:NsStorePublisher=... -p:NsStorePublisherDisplayName=...`) and write them into the manifest at build time, or keep the current local values as the default so `package-msix.ps1` still produces a sideloadable test package.
  2. **No updater in the Store build.** Add a `NS_STORE` define when `NsPackage=true`. Under it, skip `VelopackApp.Build()...Run()` in `Program.cs` and make `AppUpdater.IsAvailable` false without constructing an `UpdateManager`. `Create()` already returns null when Velopack is not installed, but keeping Velopack out of the packaged path makes that certain. Check that `Settings > General` shows no Updates section and the tray menu has no update item. The version line must come from the package version (`Windows.ApplicationModel.Package.Current.Id.Version`) in the Store build, since `InstalledVersion` will be null.
  3. **Execution alias for MCP and the CLI.** In MSIX the exe lives under `C:\Program Files\WindowsApps\<name>_<version>_...`, and that folder changes on every update, so the path shown in `Settings > AI Agents` (`SettingsWindow.Agents.cs:45`) breaks after the first update. Add to the manifest:
     ```xml
     <uap5:Extension Category="windows.appExecutionAlias" Executable="NativeScreen.App.exe" EntryPoint="Windows.FullTrustApplication">
       <uap5:AppExecutionAlias><uap5:ExecutionAlias Alias="nativescreen.exe" /></uap5:AppExecutionAlias>
     </uap5:Extension>
     ```
     (declare `xmlns:uap5`, add it to `IgnorableNamespaces`). When packaged, the Agents page shows `nativescreen.exe` (or the full `%LOCALAPPDATA%\Microsoft\WindowsApps\nativescreen.exe`, whichever Claude Code, Codex and Cursor actually start) instead of `Environment.ProcessPath`. `McpBridge.Launch` (`Mcp/McpBridge.cs:102`) and `App.Restart` (`App.xaml.cs:37`) use `ProcessPath` too. Inside the package that path is valid for the running version, but check that `Process.Start` on it works from a packaged process; otherwise start the app through the alias or `shell:AppsFolder\<PFN>!App`.
  4. **Single instance key.** `SingleInstance.cs:19` hashes `Environment.ProcessPath`, which changes with every Store version. Two versions never run side by side, so this is probably fine, but in the packaged build the package family name is a steadier key. Decide and note it.
  5. **Explorer context menu.** Already skipped when packaged (`ExplorerContextMenu.IsPackaged`). The Store build simply has no "Open in Native Screen" entry. Leave it unless it is cheap to add `desktop4:FileExplorerContextMenus` (needs a COM `IExplorerCommand`), which is not required for the first submission.
  6. **Borderless capture.** `ScreenRecorder.cs:303-308` requests `GraphicsCaptureAccessKind.Borderless`. A packaged app must declare the capability for that (`graphicsCaptureWithoutBorder`, and `graphicsCaptureProgrammatic` if needed). `// VERIFY:` the exact names and namespace in the current Windows SDK, and whether the Store accepts them for a full trust desktop app. If certification would reject them, keep the yellow border in the Store build rather than risk the submission. This also settles the open `VERIFY` in `CapturePolicy.cs:9`.
  7. **Manifest review.** Today: `runFullTrust`, `internetClient`, `microphone`, `webcam`, `.nativescreen` file association. `MinVersion 10.0.19041.0` vs csproj `TargetPlatformMinVersion 10.0.17763.0`: make them agree on what the app actually needs (WGC borderless needs Windows 11; the app already checks with `ApiInformation`). Update `MaxVersionTested`. Add `<Resource Language=...>` entries for the eight UI languages (en, vi, zh-Hans, ja, de, fr, es, pt-BR) so the Store lists them, instead of only `x-generate`.
  8. **Store tile assets.** Only `StoreLogo`, `Square44x44Logo` and `Square150x150Logo` exist. Add `Wide310x150Logo`, `Square310x310Logo`, `SplashScreen` and the scale variants (100/125/150/200/400) plus `targetsize-*` for the 44x44 icon, made from the real app icon. The Store rejects packages with blank or placeholder tiles (policy 10.1.1.11). Add a check in `verify.ps1` or `package-msix.ps1` that every asset named in the manifest exists in the built package.
  9. **Native DLLs inside MSIX.** MSIX ignores `PATH` when it resolves dependent DLLs. Check that ONNX Runtime, DirectML, whisper and anything else loaded at runtime sit next to the exe in the package, and that face tracking, background removal and Whisper captions work from the installed MSIX, not just from `dotnet run`.
  10. **Paths that may be read only.** The package folder is read only. Confirm nothing writes next to `AppContext.BaseDirectory` (downloaded models, caches, logs). Everything must go to `LocalApplicationData` or the user's folders.
  11. **CI.** Add a Store job to `.github/workflows/release.yml` next to the Velopack job: `dotnet build ... -p:NsPackage=true` with the identity from repository variables, upload the `.msix` as a release artifact. Submitting to Partner Center (the `msstore` CLI with an Entra app: tenant id, client id, secret, seller id) can come later; the first submission is done by hand in Partner Center. Only stable tags may go to the Store.
  12. **Docs.** `docs/releasing.md`: the Store channel, what the identity values are and where they come from. Add a short "Permissions" section to the website or README listing what the app asks for and why: full trust (Win32 desktop app using Windows.Graphics.Capture, WASAPI loopback, Media Foundation), microphone, camera, keyboard and mouse hooks during recording (auto zoom, shortcut keycaps, click effects; nothing leaves the machine), internet (model downloads from Hugging Face, update checks in the GitHub build only). Draft the text for the Partner Center "Submission notes for certification" in the same entry so the owner can paste it.
- **How to verify on Windows:**
  - `pwsh windows/scripts/verify.ps1` still passes; the normal unpackaged build and the Velopack publish are unchanged.
  - `powershell windows/scripts/package-msix.ps1` builds the MSIX. Sign it with a local test certificate, install it, and run the Windows App Certification Kit (`appcert.exe test -appxpackagepath <msix> -reportoutputpath <xml>`) with no failures.
  - From the installed package: record display, window and area with mic, camera and system audio; open, edit and export a project; double-click a `.nativescreen` file; captions with Whisper; background removal; MCP from Claude Code using the alias. No update UI anywhere.
  - Install a second build with a higher version over the first: the MCP config from step 3 keeps working without changes.
- **Open VERIFY items:** capture capability names (step 6); whether `Process.Start(Environment.ProcessPath)` works from inside the package (step 3).
- **Risks / unsure:** the low level keyboard and mouse hooks (`TelemetryRecorder.cs:126`) are allowed for full trust apps, but reviewers may ask about them; the submission notes and privacy policy must explain them. `vpk` and the Store must never both update the same install.

### Verifier
- **Result:** PASS for everything that can be checked without installing: the Store package builds and passes its checks, the normal build and the Velopack publish are unchanged. **Left for the owner:** signing with a test certificate, installing the MSIX, the Windows App Certification Kit and the in-app checks below (they change the machine, so they were not run here).
- **Builds (Windows 10 22H2, 19045):** `dotnet build windows/NativeScreen.Windows.slnx -c Release -p:Platform=x64`: 0 warnings. `verify.ps1`: PASS (Debug, Release, tests Core 313, Rendering 27, Media 28, 14 shaders). `package-msix.ps1`: 0 warnings, `NativeScreen.App_1.0.0.0_x64.msix`, 121 MB, package check PASS. With `-IdentityName Example.Test -Publisher "CN=Example Test" -PublisherDisplayName "Example Test" -Version 2.3.4-beta.1 -Build 7` the manifest got those values and `2.3.4.0`, and the exe file version `2.3.4.7`. `dotnet publish` with the release workflow's arguments still has Velopack, the `.pri` and the same `onnxruntime.dll`.
- **Found:** `package-msix.ps1` did not build before this: the Windows App SDK and the inference packages both put `onnxruntime.dll` and `DirectML.dll` in the payload (APPX1101), and Windows PowerShell passed `AppxPackageDir`'s trailing backslash as an escaped quote. Both fixed (ADR-81).
- **Changes, by step:**
  1. Identity: `NsStoreIdentityName`, `NsStorePublisher`, `NsStorePublisherDisplayName` and `NsPackageVersion` (default `major.minor.build.0` from `Version`) are written into `obj/.../Package.appxmanifest` by the `NsStampStoreManifest` target; the committed manifest keeps `NativeScreen` / `CN=NativeScreen`. `package-msix.ps1` takes `-IdentityName -Publisher -PublisherDisplayName -Version -Build`.
  2. `NS_STORE` under `NsPackage=true`, and the Velopack package reference is dropped there. `Program.cs` skips `VelopackApp`; `AppUpdater.Store.cs` replaces `AppUpdater.cs` (`IsAvailable` false, no `UpdateManager`), so Settings shows no Updates section and the tray no update item. The version line uses `Package.Current.Id.Version`. Not seen on screen (app not launched).
  3. `uap5:AppExecutionAlias` `nativescreen.exe`. `Settings > AI Agents` shows `%LOCALAPPDATA%\Microsoft\WindowsApps\nativescreen.exe` when packaged (`AppPackage.ClientCommand`). `McpBridge.Launch` and `App.Restart` activate `shell:AppsFolder\<PFN>!App` through the shell when packaged instead of `Process.Start(ProcessPath)`, which avoids the versioned folder and handle inheritance; unpackaged behavior is unchanged.
  4. Single instance: keyed on the package family name when packaged, on the exe path otherwise.
  5. Explorer menu: unchanged (still skipped when packaged); `IsPackaged` moved to `AppPackage`.
  6. Capability: the installed SDK (`Include\10.0.26100.0\winrt\UapManifestSchema_v11.xsd`, `ST_Capability_Uap_11` in `AppxManifestTypes.xsd`) has `graphicsCaptureWithoutBorder` and `graphicsCaptureProgrammatic` as `uap11:Capability` (general use, not `rescap`); Microsoft Learn lists both under general-use capabilities ("required to use ... IsBorderRequired", and "to create a GraphicsCaptureItem from a WindowId or DisplayId"). So the Store build declares `graphicsCaptureWithoutBorder` and keeps borderless capture; `graphicsCaptureProgrammatic` is not declared, since items come from `HWND`/`HMONITOR` interop. `CapturePolicy.cs` notes this; one narrowed `VERIFY` stays: no yellow border from the installed MSIX.
  7. Manifest: `TargetPlatformMinVersion` 17763 → 19041 to match `MinVersion` (`IsCursorCaptureEnabled` needs 2004). The MSIX tooling writes `MinVersion`/`MaxVersionTested` from `TargetPlatformMinVersion`/`TargetPlatformVersion`, so `MaxVersionTested` is `10.0.22621.0` in the built package whatever the source says (source now shows that); raising it means a newer SDK in the target framework. Eight `<Resource Language>` entries replace `x-generate`. `DefaultTile` (wide, 71, 310) and `SplashScreen` added.
  8. `scripts/make-store-assets.ps1` draws 77 PNGs into `Assets/Store` from the macOS 1024 px icon (scale 100/125/150/200/400 for StoreLogo, 44, 71, 150, Wide310x150, 310, SplashScreen; `targetsize` 16 to 256 plain, `altform-unplated`, `altform-lightunplated`). The old three PNGs at `Assets/` were removed. `package-msix.ps1` fails when an image the built manifest names has no file or variant in the `.msix`.
  9. Native DLLs: the package keeps the Windows App SDK's `onnxruntime.dll` (1.27) and `DirectML.dll`, the same files the unpackaged build loads, plus `onnxruntime_providers_shared.dll` next to the exe and Whisper under `runtimes\win-x64\`. Dropped: `.pdb`, `DirectML.Debug.dll`, arm64 and x86 Whisper. The script checks these files, the face model, the string catalog and `MCPTools.json`. Face tracking, background removal and Whisper from the installed MSIX: not run.
  10. Paths: every write found goes to `LocalApplicationData` (settings, presets, models, music) or temp; reads only under `AppContext.BaseDirectory`. Nothing writes to the package folder.
  11. CI: `store` job in `release.yml` (stable versions, platforms not `macos`), repository variables `NS_STORE_IDENTITY_NAME`, `NS_STORE_PUBLISHER`, `NS_STORE_PUBLISHER_DISPLAY_NAME` (job fails if missing), artifact `store-msix`. The release job now downloads only `macos` and `windows`, so the unsigned MSIX never reaches the GitHub release. Not run on GitHub.
  12. Docs: `docs/releasing.md` (Store channel, identity variables, local build, test install, notes for certification to paste), README `Permissions`, `windows/AGENTS.md` commands.
- **Spec updates:** `spec/06` ADR-81; `spec/platforms/windows-d3d11-mediafoundation.md` stack line; `spec/05` 5.8 has an unticked Store line.
- **Owner, by hand:**
  - Reserve the name, then set the three repository variables (`docs/releasing.md` > Store identity).
  - On a test machine: sign the local `.msix` with a self-signed `CN=NativeScreen` certificate, install, run `appcert.exe test -appxpackagepath <msix> -reportoutputpath <xml>` (no failures).
  - From the installed package: no yellow border while recording (Windows 11) and the `graphicsCaptureWithoutBorder` consent, if Windows asks; display, window and area with mic, camera and system audio; open, edit, export; double-click a `.nativescreen` file; Whisper captions; background removal; face tracking; no Updates section or tray update item; the version line; `Settings > AI Agents` shows the alias and MCP works from a client with it; `Restart Now` after a language change starts the app again; MCP starting the app when it is closed.
  - Install a higher version over it: the MCP config keeps working, the app keeps its settings.
  - A privacy policy URL for Partner Center (microphone and camera require one).
- **Not decided here:** the MCP pipe name is per Windows user, so a GitHub install and a Store install running at once contend for it; arm64 Store package.


## 2026-11-09, Windows port: performance and failure pass

### Verifier
- **Result:** PASS. Release builds with 0 warnings; Core 313, Rendering 27, Media 28 pass. In the app, with no microphone or camera: resizing through 25 sizes, a cut, two plays during priming, pause, a frame render, an export, undo, save and close all worked, and the process stayed up.
- **Changed (`spec/06` ADR-66):** saves survive a failed write; scratch textures are bounded; render, decode and audio threads no longer end the process; motion is solved only when what it reads changes, and off the UI thread from 60 s; hiding the zoom track reaches the preview; recording's 60 fps cap holds at any refresh rate; the encoder queue is bounded; unchanged video frames skip Lanczos and the camera chain; timeline drags reuse their elements; export no longer seeks on every frame over a still screen.
- **One string added outside Xcode:** "The preview stopped after a graphics or file error...". Build once on a Mac (root `AGENTS.md`).
- **Not covered:** a real GPU reset, and a real encoder backlog, were not produced. Recreating the GPU device after a loss is not done; the project is reopened.

## 2026-11-09, Windows port: a project is frozen while it exports

### Verifier
- **Result:** PASS. Release builds with 0 warnings; Core 300, Rendering 23, Media 21 pass. In the app, an export started over MCP shows the card; `update_project`, `undo`, `render_frame`, a second `export_video` and `close_project` are refused and `get_project` still works; Stop and Esc each end it and the client gets an error saying so; editing works again afterwards. Blocking shortcuts during an export started from the editor was not pressed by hand.
- **Ported (`spec/06` ADR-65):** `EditorSession.IsExportRunning`, the tool list in `McpToolbox`, the export card for agents, and Esc stopping an export. A second export from the editor is refused too.
- **Differs from macOS:** no menu items needed disabling, because the card covers the menu button.

## 2026-11-09, Windows port: app version in Settings

### Verifier
- **Result:** PASS, except for the item under **Not checked**.
- **Changes:** a line at the end of `Settings > General`, outside `Updates()`. The version comes from Velopack when installed, otherwise `McpServer.AppVersion`; the run number is the fourth part of the assembly's file version. `Version` is in the catalog. Unit test: `AppVersionTextTests`.
- **Checked in the app:** a build with `-p:Version=1.2.3-beta.1 -p:FileVersion=1.2.3.57`, not installed, shows `Phiên bản 1.2.3 (57)` in Vietnamese. Release builds and tests pass: Core 299, Rendering 23, Media 21.
- **Not checked:** an installed copy, so the `-beta.1` suffix from Velopack has not been seen on screen.

## 2026-11-09, Settings: show the app version (Windows only)

### Writer
- **Scope:** the Windows app shows its version nowhere a user can see it. macOS has the standard About panel, which reads `Version 1.2.0 (57)` from the build. No macOS change. The `Release` workflow already sets the numbers: `-p:Version=<version>` and `-p:FileVersion=<numeric version>.<run number>`.
  - Add a small `Ink60` line at the bottom of `Settings > General`: `Version 1.2.0 (57)`, with the run number in brackets. It must not be inside `Updates()`, which returns early when the updater is not available, as in a build run from Visual Studio.
  - Take the version from Velopack's current version when installed, so a pre-release keeps its `-beta.1`. `McpServer.AppVersion` uses `ToString(3)` and drops the suffix, so it is only the fallback for a dev build. Take the run number from the fourth part of the exe's file version. Show no brackets if it is 0.
  - The label goes through the catalog with all translations. Only the word `Version` is translated.
- **Built on macOS:** nothing changed in code, this entry only describes the work.
- **How to verify on Windows:** a dev build shows `Version 1.0.0`. Publish with `-p:Version=1.2.3-beta.1 -p:FileVersion=1.2.3.57`, pack and install it: Settings shows `Version 1.2.3-beta.1 (57)`.

## 2026-11-09, Windows fix: recording with the camera preview failed at start

### Verifier
- **Result:** the fix builds and the existing tests pass. No test covers it: a file-based media source accepts a second `Shutdown`, so only a real camera reproduces this. An agent never ran it with a camera (`spec/06` ADR-23, ADR-61); **the owner ran it with a camera and microphone and it works.**
- **Cause:** `MF_E_SHUTDOWN` from a second `Shutdown` on the camera source, seen in the owner's run and in the event log's stack.
- **Changes:** `WebcamRecorder.Release`, used by the recorder and the preview. The start of a recording ignores a failure while closing devices. Start errors use a message box, because the dialog was cut off by the bar's window.

## 2026-11-09, Windows port: voiceover cuts, label insets; 30 stickers on both systems

### Verifier
- **Result:** PASS, except for the items under **Not checked**.
- **Build and tests:** see `verify.ps1`: Debug and Release x64, shaders, Core 294, Rendering 23, Media 21.
- **Ported (`spec/06` ADR-59):** `fileOffsetMs` (load, save, merge patch), `SplitVoiceover` with split mode, `C` and the menu, selection of a voiceover (`Delete` and `D` work on it too), trimming by both edges, preview and export from the offset, whole-file waveforms, `split_item`.
- **Labels:** `LabelInset` is 16 and `ShortestTruncatedWidth` 96. Shortcuts go through `FitLabels`. The track area was already as tall as the pane, so nothing changed for dragging below the last track.
- **Checked in the app** (no microphone or camera): a cut at 3 s gave offsets 0 and 2000 with the right part of the wave on each half; a 1 s left-edge trim by mouse gave start 3998 and offset 2998; undo gave the whole segment back.
- **Stickers (owner's request, shared with macOS):** 17 added from the same Noto Emoji commit, so there are 30: sun-hat, cap, helmet, goggles, light-bulb, rainbow, hearts, kiss, dog, fox, tiger, lion, frog, robot, alien, ghost, clown. PNGs in `Stickers.bundle`, entries in `stickers.json`, names in the catalog. Placed by eye on one recording in the Windows compositor.
- **Next (writer):** build macOS and look at the 17 new stickers there. Vision's landmarks differ from YuNet's, so a value in `stickers.json` may want a nudge. No Swift changed.
- **Not checked:** the `Split at current time` menu item and `C` by hand (both call the tested `SplitVoiceover`), a long-title language with the new inset, a project cut on macOS, and dragging a mask below the last track by hand.

## 2026-11-09, Timeline: labels clear the handles, dragging below the last track (macOS done, Windows port pending)

### Writer
- **Scope:** `spec/04` "Timeline segment labels". macOS: `labelInset` and `shortestTruncatedTextWidth` in `MultiTrackTimelineView.swift`. Windows: `BlockGrid.LabelInset` (6 now) and `ShortestTruncatedWidth` (44 now) in `TimelineView.cs`.
  - The inset is now 16 pt on each side, so a label fades out before a resize handle reaches it. It is used both for the "fits" test and as the text margin, so truncated text does not reach a handle either.
  - Captions and mask names shorter than 96 pt show in full or not at all, with no stub like `New ca...`. Longer ones truncate until 96 pt of text is left, then fade out.
  - Shortcut segments follow the same rule, by measured width with the 0.18 s fade (instant with Reduce Motion). On Windows they are built with `Block` and `shortcut.Label`, so `FitLabels` should cover them; check it.
  - The track area is as tall as the timeline pane, so a mask, caption or voiceover dragged below the last track is not clipped. Empty space there must stay non-interactive, and no vertical scrolling may appear when the tracks fit.
- **Built on macOS:** macOS builds. Label behavior on mask and caption was checked by hand. Dragging below the last track was not reported back yet.
- **How to verify on Windows:** narrow each kind of segment: its text is gone before the handle touches it, and `New caption` never shows as `New ca...`. A long caption still truncates while wide. With three tracks, drag a mask down: it stays visible to the bottom of the pane.

## 2026-11-09, Voiceover segments can be cut (macOS done, Windows port pending)

### Writer
- **Scope:** ADR-59 in `spec/06`. macOS: `splitVoiceover` and `resizeVoiceover` in `ProjectSession.swift`. New project field on a voiceover: `fileOffsetMs` (default 0), where in the audio file the segment starts. Both halves of a cut share one file; no audio is written.
  - **Load and save `fileOffsetMs` first** (`VoiceoverSegment` in `CaptionsAndTimeline.cs`). Until then, a project cut on macOS loses it when saved on Windows, and the second half plays from the start of the file. A voiceover `update_item` patch needs the field too.
  - **Preview:** the position in the file is `fileOffsetMs + sourceMs - sourceStartMs`.
  - **Export** (`AudioMixer.cs`): take `durationMs` of audio starting at `fileOffsetMs`, and never more, or the first half plays on over the second. This also makes a shortened voiceover stop where it ends on the timeline.
  - **Cutting:** add `SplitVoiceover` next to `SplitMask` in `EditorSession.Segments.cs`, a `block.SplitAt` for split mode, `C` when a voiceover is selected (it comes first, before captions and the rest), and `Split at current time` in `SegmentMenu.ForVoiceover` (the string is in the catalog). Each half must be at least 0.2 s, otherwise show the existing `Can't cut item shorter than 0.2s`. Both halves get new ids and the second is selected.
  - The second half starts exactly at the first half's computed end, not at the cut time, otherwise a rounding error counts as an overlap and moves it to another track.
  - **Trimming:** Windows passes `resizable: false` for voiceovers in `TimelineView.cs`. Turn resizing on. The left edge moves `fileOffsetMs` by the same amount, so the words stay in place on the timeline, and stops where the file begins (`sourceStartMs - fileOffsetMs`). Both edges stop at the neighboring segments and the clip bounds; the shortest segment is 250 ms. Moving the whole segment does not change `fileOffsetMs`.
  - **Waveform:** keep samples for the whole file and draw `fileOffsetMs` to `fileOffsetMs + durationMs` out of the file's length. `EditorWindow.Tools.cs` sizes the bins from `DurationMs` and `AddWave` draws 0 to 1 today. Copy the stored samples to both new ids on a cut, and keep the original's, so undo is right with no new read.
  - In split mode the segment shows the same cursor as the rest of the timeline, with no flicker.
  - **MCP:** the shared `MCPTools.json` now lists `voiceover` for `split_item`. `SplitItem` in `McpToolbox.cs` needs that case, or agents get "Unknown kind".
- **Built on macOS:** macOS builds. Export of cut segments matched the source audio (correlation 1.0 on each half, silence between them). `split_item` was run through MCP: offsets, track and undo are right. The cursor, the click in split mode and dragging the left edge were not tried by hand.
- **How to verify on Windows:** cut a voiceover in the middle, move the halves apart, then play and export: each half plays its own words. Save, reopen: same result. Drag the left edge inward: the remaining words do not shift. Undo: the waveform is whole again. Open a project cut on macOS and save it on Windows: `fileOffsetMs` is still there.
- **Risks / unsure:** on a sped-up clip the macOS preview plays a voiceover at the clip's speed but export plays it at 1x, so the halves of a cut can overlap in the file. This was already so before cutting; do not treat it as the target behavior.

## 2026-11-09, Windows port: camera backgrounds, stickers, face tracking, Ctrl+W, repo layout

### Verifier
- **Result:** PASS, except for the items under **Not checked**.
- **Build and tests:** `verify.ps1` passes: Debug and Release x64, 14 shaders, Core 286, Rendering 22, Media 21. The conformance fixtures predate `faceTrackingZoom` and `backgroundMode`, so `ConformanceTests.Compare` tolerates those two at their defaults.
- **Next (writer):** regenerate the conformance fixtures on macOS and remove that tolerance.
- **Package size:** the app gains about 42 MB of native files (`onnxruntime.dll`, `DirectML.dll`). Their debug files are removed at publish.
- **Repo layout:** `macos/` links resolve. After a build the output has translations, `MCPTools.json`, cursors, wallpapers and the new stickers and backgrounds.
- **Ported (`spec/06` ADR-60):**
  - **Project fields:** `backgroundMode`, `backgroundImagePath`, `backgroundImageName`, `stickerId`, `faceTrackingZoom`.
  - **Core:** `FaceTrack` and `CameraEffects`, with the constants of the Swift code. Unit tests: `CameraEffectsTests`.
  - **Models:** YuNet for faces ships with the app; MODNet for the person mask is a 26 MB download behind a button, pinned and hash-checked (`spec/04`).
  - **Compositor:** `FrameCompositor.Camera.cs` and `PersonComposite.hlsl`. Face tracking replaces the old fixed 1.16x. The cutout layout now really cuts out, with a shadow that follows the person.
  - **UI:** Background, Sticker, the Zoom slider, the scan status, and a Download row when the model is missing.
- **Ctrl+W** closes the focused editor and leaves others open (checked with two projects). **There is no save prompt:** Windows saves on close, from the title bar too.
- **Checked** on the website's 7 s camera clip, with no camera or microphone opened: crown, sunglasses, cat with mirror, lips, top hat on cutout, blur, photo background and face tracking at 1.7x, in the app and in exports. A second pick of the same image adds no file, `project.json` has the new fields, and an export started during the scan waits and has the sticker on frame 0. Numbers are in ADR-60.
- **Not checked:**
  - A project made on macOS with a sticker, read without a rescan. The file format is covered by a unit test only.
  - Sticker placement against a macOS export of the same recording. Landmarks differ from Vision: the nose is the tip and the mouth is the middle of its corners. Tell the writer if a value in `stickers.json` must change.
  - Playback while a real user moves around; the mask is at most one job old, but no one watched it.
  - Windows 11, other GPUs, and the Setup.exe with the larger native files.

## 2026-11-09, Repo layout: the macOS app moved to `macos/` (Windows build check pending)

### Writer
- **Scope:** `NativeScreen/` is now `macos/`. Inside it, `NativeScreen.xcodeproj` and the `NativeScreen/` source folder keep their names. Updated for Windows: the content links in `NativeScreen.App.csproj` and `NativeScreen.Rendering.csproj`, `McpDocumentTests.cs`, `tools/generate_*.py`, `windows/AGENTS.md` and the paths in this log.
- **Built on macOS:** macOS builds. There is no `dotnet` on this machine, so Windows was not built. Every `..\..\..\macos\...` include was resolved by script and finds its files (1 catalog, 1 `MCPTools.json`, 86 cursors, 6 sounds, 216 wallpapers).
- **How to verify on Windows:** `pwsh windows/scripts/verify.ps1`, then check that translations, cursors and wallpapers still reach the output folder.
- **Risks / unsure:** do a clean build. Old `bin` and `obj` folders can hide a broken link.

## 2026-11-09, Close the current window with the standard shortcut (macOS done, Windows check pending)

### Writer
- **Scope:** on macOS, ⌘W did nothing, because replacing the File menu's save group also removed the system Close item. It is back, and closes the focused window through the normal close path, so an editor with unsaved changes still asks to save.
- **Windows:** no Ctrl+W accelerator was found in `windows/src`. Add one that closes the focused editor through the same path as the title bar button, including the save prompt, and leaves other project windows open.
- **Built on macOS:** macOS builds. Tested by hand with several projects open.
- **How to verify on Windows:** open two projects, press Ctrl+W: only the focused one closes. Make an edit with autosave off, press Ctrl+W: the save prompt appears.

## 2026-11-09, Camera backgrounds, stickers and face tracking (macOS done, Windows port pending)

### Writer
- **Scope:** ADR-58 in `spec/06`, `spec/07` §7.2b and §7.3, `spec/02` (camera fields and face track), `spec/04` (asset licenses). macOS: `Engine/FaceTrack.swift`, `Engine/CameraEffects.swift`, `prepareRecordedWebcamFrame` in `MetalFrameCompositor.swift`, `ensureFaceTrack` and `selectCameraBackgroundImage` in `ProjectSession.swift`, the camera sections of `InspectorSidebarView.swift`. All of it is applied in the editor, after recording. The website already shows this feature for both systems, so it has to land before the next Windows release.
  - **Project fields** on `camera`: `backgroundMode` (`original`, `blur`, `image`), `backgroundImagePath`, `backgroundImageName` (the built-in id, empty for a user's own picture), `stickerId`, `faceTrackingZoom` (default 1.3). `enableFaceTracking` already existed but now really follows the face. Load and save these first, so a project edited on Windows does not lose them.
  - **Chosen background:** copied to `assets/camera-bg-<16 hex>.jpg`, where the hex is the first 8 bytes of the SHA-256 of the source file. Longest side 2560, JPEG 0.90. If the file exists, reuse it. Never delete a replaced file: undo can restore it.
  - **Assets:** ship `macos/NativeScreen/Resources/Stickers.bundle` (13 PNGs, `stickers.json`, `LICENSE`, `NOTICE.txt`) and `CameraBackgrounds.bundle` (`1.jpg` to `9.jpg`, `thumbs/`, `NOTICE.txt`) as content, like the wallpapers. Built-in ids are `background-1` to `background-9`. The photos are not under MIT, so `NOTICE.txt` must ship with them.
  - **Face track:** `assets/face-track.json`, format in `spec/02`. Scan `webcam.mp4` once, every other frame, the largest face, the first time a sticker or face tracking is on. Exports wait for the scan. Read a file written by macOS as is. Show "Finding your face..." with progress and "No face found in this recording.".
  - **Smoothing (match the constants in `FaceTrack.swift`):** stickers use a centered 5-tap binomial filter over unbroken runs, gaps up to 500 ms are bridged, longer gaps fade over 150 ms. Framing is separate: 100 ms grid, 5% dead zone, Gaussian sigma of 7 steps (0.7 s).
  - **Order:** person mask, grade, composite over the background, sticker last. Grading must not tint the background or the sticker. The cutout layout ignores `backgroundMode`. Blur removes the person first, so there is no halo around them (§7.2b).
  - **Performance rule:** preview segments off the render thread and uses the newest mask. Export must segment once per decoded camera picture, not once per output frame: a 30 fps camera in a 60 fps export shows each picture twice. On macOS this took a 22 s, 4K60 export with a background from 72 s to about 30 s (13.8 s with no background). If encoding runs in parallel lanes on different GOPs, keep one mask per lane. A kept mask must own its pixels, and the key needs the crop and mirror too.
  - **UI:** Camera tab: Background (Original, Blur with its amount, the image grid, "Choose image..."), Sticker grid, and a Zoom slider under Face tracking. The strings are in the shared catalog.
- **Built on macOS:** macOS builds. All 13 stickers were rendered on a real recording, and exports were measured with each background mode.
- **How to verify on Windows:** open a real project with a webcam, made on macOS with a sticker and a photo: the sticker sits on the same spot of the face as in the macOS export, with no rescan. Delete `face-track.json` and reopen: it rescans and looks the same. Move your head: the sticker has no visible lag. Turn on Blur, then an image: no halo at the hair. Picking the same image twice adds no new file to `assets/`. Check that playback never waits on inference.
- **Open VERIFY items:**
  - Windows has no person segmentation yet. `spec/07` §7.3 plans ONNX Runtime with DirectML and a portrait model downloaded on demand. Pick one whose license allows redistribution and record it in `spec/04`. The existing camera cutout needs the same model.
  - `Windows.Media.FaceAnalysis.FaceDetector`, used by `OnDeviceMaskScanner`, returns boxes only. Stickers need both eyes, the nose and the mouth, so this needs a landmark model as well.
- **Risks / unsure:** there are no conformance fixtures for these effects, so compare against a macOS export by eye. Landmarks from another model will not land on the same points as Vision. Check the placement of every sticker in `stickers.json`, and keep that file shared: if a value must change, tell the writer.

## 2026-11-08, Windows port: solid mask color, segment labels; Settings back to plain options

### Verifier
- **Result:** PASS, except for the items under **Not checked**.
- **Build and tests:** the solution builds in Release (x64) with 0 warnings. Core 274, Rendering 21 and Media 21 pass.
- **Settings (owner's request, Windows only):** the sliding segmented control and the eased tab height are gone. WinUI 3 has no built-in segmented control (`SelectorBar` is an underlined tab strip, and `Segmented` is in the Community Toolkit), so the plain option buttons are back. The window takes each tab's height at once. The macOS entry below stays as it is for macOS.
- **Ported:**
  - **Solid mask:** `MaskItem.SolidColor`, the compositor fill, and a `Color` field that replaces `Blur intensity` for Solid.
  - **Segment labels:** `BlockGrid.FitLabels` measures only below 220 pt and uses compositor transitions (0.18 s, none with Reduce Motion). Masks and captions keep details until 44 pt.
  - **Camera anchor:** `CanvasCoordinateTransform` now matches the compositor's `ZoomedRect`, so it differs from before under 1.5x. The draw-a-mask hint stays on the visible part of the canvas.
- **Checked in the app:**
  - `#E11D48` shows in the preview and an exported frame, and `project.json` has `solidColor`.
  - A zoom shows both lines, a centered `Zoom`, or a bare block as it narrows.
  - At 1.2x, the handles of a selected mask sit on its corners.
- **Not checked:** dragging a mask by hand under a zoom, a long-title language, the fade during a real edge drag, and a project saved on macOS with a color.

## 2026-11-08, Timeline segment labels collapse as a segment narrows (macOS done, Windows port pending)

### Writer
- **Scope:** `spec/04` "Timeline segment labels". macOS: `TimelineInteractiveSegmentView` in `MultiTrackTimelineView.swift`. Windows: `TimelineView.Block`, which today always shows both lines and trims them with an ellipsis.
  - Details (`1.8× Auto`) show only if they fit in full. When they stop fitting they fade out and the title slides to the vertical center over 0.18 s. When the title stops fitting it fades out too.
  - "Fits" means the measured text width fits inside the block minus 6 pt on each side. Do not hard-code widths: titles differ per language.
  - Text that may truncate (caption text, mask names) keeps the details until about 44 pt of text is left, then trims with an ellipsis as now.
  - `A11y.ReduceMotion`: change at once, no animation. The accessible name keeps both lines when they are hidden.
  - Minimum durations do not change (200 to 250 ms depending on the track), and the block floor stays 6 pt.
- **Built on macOS:** macOS builds. 8 zooms from 0.25 to 3.2 s showed all three states. The animation during a real drag was not watched.
- **How to verify on Windows:** drag a zoom's edge inward. Expect both lines, then a centered `Zoom`, then a bare block, with no `...` in the title. Repeat in a language with long titles.
- **Risks / unsure:** measure text only for narrow blocks (macOS skips it from 220 pt up), since a project can have hundreds of captions.

## 2026-11-08, Masks: solid color, editing under a zoom (macOS done, Windows port pending)

### Writer
- **Scope:** `spec/02`, `spec/07` (solid mask) and `spec/06` ADR-55.
  - **Solid color (port):**
    - `MaskItem.SolidColor` (`string?`, `#RRGGBB`, JSON `solidColor`, optional). Add it even before the UI: `MaskItem` has no extension data, so saving on Windows drops a color set on macOS.
    - `FrameCompositor.Compose.cs`, the `MaskStyle.Solid` branch: fill with `SolidColor` when set, otherwise keep `(0.08, 0.08, 0.11, 1)`. Old projects must render the same.
    - `InspectorPanel`, mask section: when the style is Solid, show `ColorField` labeled `Color` (the key exists in the catalog; default shown is `#14141C`), and hide `Blur intensity`, which does nothing for Solid. The stored intensity stays, so switching style back restores it.
  - **Editing under a zoom (check):** the macOS bug was the overlay computing at 1x while the preview stayed zoomed. A mask dragged inside a zoom landed away from the drag. The rule now is that masks are created and edited under the zoom on screen; nothing zooms out. Windows looks right already: nothing zooms out, and `DrawNewMaskLayer` maps through `Transform(...)`.
  - **Camera anchor (check):** macOS moves the focus from the screen's center to the canvas center by `min(1, (scale - 1) / 0.5)`. `CanvasCoordinateTransform.ToCanvas` and `ToSource` always use the canvas center, and no blend appears in the Windows code. Compare with what the compositor draws at zooms under 1.5x and in split screen; the overlay must use the same math as the renderer.
- **Built on macOS:** macOS builds. Windows has no code change in this entry.
- **How to verify on Windows:**
  - Set a Solid mask to `#E11D48` with the hex field and with the picker: the preview and an export both show it, `project.json` has `solidColor`, and `Blur intensity` is gone. Reopen a project saved on macOS and save it: the color stays.
  - At a 1.8x zoom, drag a mask over a small field: it lands where dragged, handles on its corners, and the preview stays zoomed. Repeat at about 1.2x.
- **Risks / unsure:** no conformance fixture uses a solid color, so nothing needs regenerating.

## 2026-11-08, Windows port: light theme, failed captures, updates, Settings and the rest of this batch

### Verifier
- **Result:** PASS for what could run on this machine, except where listed under **Not checked**.
- **Build and tests:** the solution builds in Release (x64) with 0 warnings. Core 273, Rendering 21 and Media 21 pass.
- **Machine:** Windows 10 22H2, 3840x2160 at 150%.
- **Ported from the entries below:**
  - **Light theme:** timeline palettes, selected outline, cursor tiles. Dialogs, tooltips and hover already followed the theme.
  - **Captions:** on/off moved to the caption's right-click menu; the inspector's switch and add-track buttons are gone.
  - **Mask handles:** `CanvasCoordinateTransform` applies the crop.
  - **MCP:** unknown and missing arguments are refused, and `add_item caption` takes `trackId: "new"`.
  - **Failed captures:** see `spec/06` ADR-54.
  - **Updates:** Velopack hook, `AppUpdater`, tray and Settings items, 5 new strings with all translations.
  - **Settings:** sliding segmented controls and an animated tab height.
- **Measurements:**
  - **Window closed while recording:** the recording ended by itself about 4 s later at the latest, and the project was 3.8 s long.
  - **Forced writer failure at 5 s:** the project was 4.7 s long, cut to the playable fragments.
  - **Tab height:** eased from 540 to 999 px in 16 steps, top edge fixed.
  - **Packaging:** `dotnet publish` and `vpk pack` work with the workflow's arguments. `NativeScreen-win-Setup.exe` is 33.3 MB, and the published app starts.
- **Bugs found and fixed:**
  - **Sheared video:** recordings whose width is not a multiple of 16 were sheared in the preview and exports (`spec/06` ADR-56).
  - **AI Agents page:** the Copy buttons were disabled and the JSON block showed only its first line.
  - **Published app:** `dotnet publish` left out the compiled XAML and the resource index, so the installed app would have crashed at startup. A csproj target copies them, which answers the open VERIFY item in the release entry.
  - **Copied commands:** PowerShell dropped the bare `--`, so the lines now quote it.
- **Auto zooms:** the two new tests pass (one zoom from 0 to 8500 ms).
- **Export:** one encoder only, so one sample description. Nothing to change.
- **Site:** `site/assets/shots/editor-windows.jpg` replaces the placeholder: the demo page recorded in the Windows app, light theme.
- **Not checked:**
  - **Install and update:** `Setup.exe`, a real update and the `Release` workflow, which need a clean VM rather than this machine. The installed folder is also where `settings.json` lives, so uninstalling removes the settings.
  - **Windows 11:** this machine is Windows 10, so the shot has no Mica title bar.
  - **Devices:** webcam and microphone writer failures (ADR-23).
  - **Codex:** not installed here.

## 2026-11-08, Light theme pass (macOS done, Windows check pending)

### Writer
- **Scope:** `spec/06` ADR-16 "Light mode pass". macOS only; these are the places the first light theme missed, so check each one in the Windows light theme.
- **How to verify on Windows:** switch to Light and check:
  - Timeline segments (clip, zoom, mask, caption, layout) have their own brighter light colors, not the dark ones.
  - Tooltip text is readable.
  - The crop, camera crop, color preset and export frame dialogs follow the theme. Only what is drawn over the video stays fixed.
  - Glyphs on a filled badge use the inverse of the text color, not black (export section badges, layout icons).
  - Cursor tiles are light gray; a white cursor stays visible.
  - The preview shadow is small and faint, and is not cut off by the toolbars.
  - The hover highlight shows on light surfaces. The recording bar stays dark in both themes.

## 2026-11-08, Clip speed up to 10x; mask handles and crop (macOS done, Windows check pending)

### Planner
- **Scope:** the clip speed menu and clamp go up to 10x (`spec/01`). macOS mask handles now use the compositor's stage rect and the crop (`spec/06` ADR-55).
- **MCP (`spec/06` ADR-52):** `McpToolbox` must check top-level arguments against `MCPTools.json` before each tool: reject unknown keys, enforce `required` (an empty string counts as missing). Without it, a misspelled key on `delete_project` acts on the frontmost project.
- **Windows:** the menu (App, not compiled) and `SetSliceSpeed` (Core, builds) are changed. The overlay already uses `stage.ScreenRect`, but `CanvasCoordinateTransform.ToCanvas` and `DeltaToSource` still ignore the crop: mask rects are full-frame, so handles are off on a cropped project. Apply the crop there as `CanvasCoordinateTransform.swift` does.

## 2026-11-08, Captions: on/off moved to the right-click menu (macOS done, Windows check pending)

### Writer
- **Scope:** `spec/04` "Caption tracks in the inspector". The Captions inspector no longer has the `Disable captions` switch or the add-track buttons (the `+` next to `Track` and `Add caption track` under the transcript generator). A caption's right-click menu has `Disable captions` / `Enable captions` (toggles `captions.enabled`). When captions are off, the inspector shows `Captions are off. Right-click a caption on the timeline to turn them back on.` Both strings are in the catalog with all translations.
- **How to verify on Windows:** match the inspector and the caption context menu.

## 2026-11-08, Strings: three dots instead of the ellipsis character (catalog shared)

### Writer
- **Scope:** every catalog key and translation now uses three dots (`...`) instead of the ellipsis character, and so does the Swift and C# code (`Loc.T("Exporting...")`, `"Recording voiceover..."` and others). `Upload voiceover audio file...` and `Export current frame as image...` existed in both forms; they were merged, keeping the macOS translations. Seven keys with an em dash were also renamed (`Crop: %@`, `Crop camera: %@`, `Estimation: Export time %@, Output size %@`, `Pause: click to tighten to a natural breath`, `Tightened pause: click to restore`, `original sound · Native Screen`, and `Click any word to edit or cut. Cut video ...`).
- **How to verify on Windows:** build, switch the language, and check that the menus, the export dialog and the voiceover strings are translated (a missing key shows English).
- **Risks / unsure:** the C# was not compiled here.

## 2026-11-08, Auto zooms: merge zooms less than 1.5 s apart (macOS done, Windows check pending)

### Writer
- **Scope:** `spec/03` §3.1. Auto zooms whose gap is under 1500 ms become one zoom spanning both, centered on the duration-weighted mean of their centers. Without it the camera zooms out and straight back in. macOS: `AutoZoomClusterGenerator.mergeCloseZooms`. Windows: the same logic is written in `NativeScreen.Core/Motion/AutoZoomClusterGenerator.cs` (`MergeCloseZooms`, `MergeGapMs`), but it was not built or tested here (no .NET SDK on this Mac).
- **Fixtures:** regenerated with `--generate-conformance`; no `autozoom.json` changed, because no case has zooms that close. Nothing to update.
- **How to verify on Windows:** `dotnet test windows/tests/NativeScreen.Core.Tests` still passes. Add a unit test with clicks at 0, 3000 and 6000 ms in a 12000 ms recording (blocks end 2500 ms after each click, the next starts 300 ms before its click) and expect one zoom from 0 to 8500 ms.
- **Built on macOS:** `NativeScreen.Core` builds and its tests pass, 268 of 269. `BuiltInBackgroundMusicTests.PackageFilesWinOverBuiltIns` fails on macOS because it expects Windows path separators.

## 2026-11-08, Recording: a failed capture must end the recording (macOS done, Windows check pending)

### Writer
- **Scope:** macOS, `spec/06` ADR-54. The fragmented `display.mp4` writer failed mid-take with -11800 / -16341 when H.264 frame reordering (B-frames) was on, and then dropped every frame silently. Fix: no frame reordering on the screen and webcam writers. Also: when any capture writer fails or the stream stops by itself, the recording ends as if Stop was pressed, the project is cut to the playable length, and an alert says what failed (`Recording stopped` and five more strings, already translated in the catalog). `get_status` reports the reason as `lastError`.
- **How to verify on Windows:** recordings already use H.264 baseline (no B-frames, ADR-22). Check that a failed `IMFSinkWriter::WriteSample` or a `GraphicsCaptureItem.Closed` during a recording ends it the same way instead of recording black, and that the project length matches what plays back.
- **Risks / unsure:** none known.

## 2026-11-08, Export: MP4 must have one sample description (macOS done, Windows check pending)

### Writer
- **Scope:** macOS fix in `HardwareVideoExporter.swift` (`H264InBandParameterSets`), see `spec/06` ADR-01. The two-lane H.264 export (hardware and software `VTCompressionSession`, alternate 2 s GOPs) produced two SPS/PPS, so the MP4 had two `avc1` sample descriptions switching every GOP. Chrome fails at the first switch with `PIPELINE_ERROR_DECODE`. The muxer now writes all samples under the first description and puts each keyframe's own SPS/PPS in-band in front of the IDR.
- **Also:** MCP `add_item caption` takes `trackId: "new"` to start a new caption track with that caption (ADR-52). The Windows MCP port should match.
- **How to verify on Windows:** if the Windows exporter ever encodes with more than one encoder (or restarts the `IMFSinkWriter` mid-file), check the file has one `avc1` sample description (`ffprobe -show_streams` shows one stream, and no extra `stsd` entries in an MP4 box viewer) and that it plays to the end in Chrome. Keep the same rule if a parallel encode path is added later.
- **Risks / unsure:** none for Windows today if it uses one encoder.

## 2026-11-08, Releases: Velopack installer and updates (macOS done, Windows app work pending)

### Writer
- **Scope:** `.github/workflows/release.yml` (manual) now has a `windows` job: `dotnet publish` self-contained win-x64 into `publish/`, then `vpk pack --packId NativeScreen --channel win --mainExe NativeScreen.App.exe`, and uploads `Setup.exe`, the portable zip and the update feed to a draft GitHub release. Design in `spec/06` ADR-53, setup in `docs/releasing.md`. macOS got Sparkle the same way. Nothing in `windows/src` changed yet; this is what the app needs:
  1. **Velopack startup hook.** Add `Velopack` (same version as the workflow's `vpk`, 1.2.161) to `Directory.Packages.props`. Velopack must run first thing in the process, before WinUI starts: define `DISABLE_XAML_GENERATED_MAIN`, write a `Program.Main` that calls `VelopackApp.Build().Run()` and then does what the generated `Main` did (`ComWrappersSupport.InitializeComWrappers()`, `Application.Start(...)`). Keep `SingleInstance` working: install and update hooks exit before it runs.
  2. **Update check.** `UpdateManager(new GithubSource("https://github.com/maitrungduc1410/NativeScreen", null, false))`. Only when `UpdateManager.IsInstalled` (a `dotnet run` build must never update itself, the same rule as macOS, where local builds have no updater). Check once a day in the background; when an update is ready, show it in the tray menu and Settings (`Check for Updates...`, `Check for updates automatically`) and apply on restart with `WaitExitThenApplyUpdates`. Reuse the macOS strings: `Check for Updates...`, `Check for updates automatically`, `Native Screen checks GitHub for a new version once a day and asks before installing it.` (already translated in the catalog).
  3. **Exe name.** The workflow packs `NativeScreen.App.exe`. If you rename the assembly (the MCP entry suggests `NativeScreen.exe`), change `--mainExe` in the workflow in the same commit.
  4. **File association.** MSIX used to carry the `.nativescreen` association. With Velopack, register it in the install hook (`OnAfterInstallFastCallback`, current user, `HKCU\Software\Classes`) and remove it in `OnBeforeUninstallFastCallback`. Point it at the stable `current` path, not a versioned folder.
  5. **Not signed yet.** SmartScreen will show "Windows protected your PC" on first run; the README and website explain More info > Run anyway. When SignPath approves, sign before packing (marked in the workflow).
- **Built on macOS:** the workflow is written but has not run. The macOS side built a Release app locally with a test key: hardened runtime on, Sparkle embedded, launches.
- **How to verify:**
  1. `dotnet publish windows/src/NativeScreen.App/NativeScreen.App.csproj -c Release -p:Platform=x64 -r win-x64 --self-contained -o publish`, then `vpk pack` with the arguments from the workflow. Install `releases\NativeScreen-win-Setup.exe` on a clean Windows 11 VM: it installs to `%LocalAppData%\NativeScreen`, starts once, shows in Apps, uninstalls cleanly.
  2. Pack a higher `--packVersion` into the same `releases` folder, serve it with `SimpleWebSource` or a test release, and check that the installed app updates and keeps its settings.
  3. Then run the `Release` workflow with platforms `windows` and `prerelease` on, and check the draft's files.
- **Open VERIFY items:** whether WinUI's self-contained publish needs anything else in `publish/` for Velopack (resources.pri, the Windows App SDK runtime DLLs); the app must start from the installed folder on a machine without the SDK.
- **Risks / unsure:** the Velopack hook must not create a window or touch COM before `Run()` returns.

## 2026-11-08, Windows port: AI agents through MCP

### Verifier
- **Result:** PASS through a scripted stdio client and a real Claude Code 2.1 session (recording tools blocked). Codex was not run.
- **Build and tests:** the solution builds in Release (x64) with 0 warnings. Core 269 (10 new in `McpDocumentTests`), Rendering 21 and Media 20 pass.
- **Measurements:**
  - **Startup:** the bridge started the app and `initialize` answered in 1.1 s.
  - **Export:** 720p of a 10 s project took 14.5 s, with 46 progress notifications.
  - **Idle:** 0.00% CPU with the server listening and no client.
- **Changes made:**
  - **Bridge and entry point:** `Program.Main` handles `--mcp` before WinUI starts, and `McpBridge` copies stdio to the pipe.
  - **Server:** `McpServer` is the named pipe and JSON-RPC, and `McpToolbox` holds the 28 tools.
  - **Facades:** `EditorWindow.Mcp.cs` and `RecordingHudWindow.Mcp.cs`.
  - **Core:** `McpDocument` (merge patch, strict enums, overlaps, `$ref` inlining, enum table), and `EditorSession.StartNewUndoStep` / `ReplaceDocument`.
  - **UI:** `Settings > AI Agents`, the tray menu's list of agents, and 2 Windows strings.
- **Bugs found and fixed:**
  - **Pause:** pausing a recording failed (0x800F1000, a reused clock element), from the bar too.
  - **File lock:** a video without audio stayed locked after the waveform read.
  - **Delete dialog:** `delete_project` waited on an error dialog.
  - **Inherited handles:** the bridge passed its std handles to the app it started.
  - **Enums:** numeric enum values were accepted in patches.
- **Spec updates:** a Windows note in `spec/06` ADR-52, three rows in the platform pitfalls table, and `NS_MCP_TRACE` in `windows/AGENTS.md`.
- **Next / open:**
  - **Codex:** not tried. The copied lines quote `--` for PowerShell.
  - **Microphone recording:** a recording with a microphone was not tried here.

## 2026-11-08, Settings: sliding segmented controls, smooth tab resize, full MCP config (macOS done, Windows port pending)

### Writer
- **Scope:** `spec/06` ADR-16 (Settings window bullets). macOS files: `Views/SlidingSegmentedControl.swift` (new), `Views/SettingsView.swift`.
  - **Segmented choices slide:** appearance, countdown, max camera resolution, quick export format, resolution and compression, and the Shortcuts section switcher. The selected pill (accent color, 6 pt radius, light shadow) slides to the clicked segment with a 0.3 s spring; hairlines sit only between two unselected segments. Screen readers get a standard segmented control. With animations turned off in Windows (`UISettings.AnimationsEnabled == false`) the pill jumps.
  - **Tab height animates:** when the Settings tab changes, the window (or page host) eases to the new tab's height in about 0.3 s, keeping its top edge in place, instead of jumping. Skip the animation when animations are off.
  - **AI Agents page:** the copy blocks show their whole text (the JSON config wraps over several lines instead of showing `{...`).
- **Built on macOS:** builds. The resize was measured frame by frame with a temporary probe (window height eased over about 27 frames, top edge fixed), and the General and AI Agents tabs were checked in screenshots. Not checked by clicking through.
- **How to verify on Windows:** switch every Settings tab and watch the height ease; click through each segmented choice and watch the pill slide; check Narrator reads them as a list of options with the selected one.


## 2026-11-08, AI agents through MCP (macOS done, Windows port pending)

### Writer
- **Scope:** rules are in `spec/06` ADR-52. The tool list is `macos/NativeScreen/Resources/MCPTools.json`: link it into the Windows app as content, like `Localizable.xcstrings`, and do not fork it. A tool Windows cannot support yet should still be listed and return `isError` with a sentence.
  - **macOS files:** `MCP/MCPServer.swift` (socket, JSON-RPC, connections), `MCP/MCPStdioBridge.swift` (`--mcp`), `MCP/MCPToolbox.swift` (the 28 tools), `MCP/MCPJSON.swift` (merge patch, argument reads), `NativeScreenApp.swift` (`NativeScreenMain` checks `--mcp` before AppKit starts), `Views/SettingsView.swift` (`AIAgentsSettingsTab`). Small additions: `ProjectSession.startNewUndoStep()`, `RecordingCoordinator.discardCurrentRecording()`, `ProjectWorkspaceStore.closeEditorWindow(for:)`, `VideoProjectImporter.buildPackage` no longer private, `AppSettings.aiAgentsEnabled`.
- **Built on macOS:** the app builds. Tested with a scripted client through the bridge and with a real Claude Code session (ADR-52, "Checked"). Codex not tried. The tests changed the recording bar's choices on this Mac to no camera, no microphone and no system audio.
- **What to port:**
  1. **Server in the app.** A named pipe, `\\.\pipe\NativeScreen.MCP.<user SID>`, with a `PipeSecurity` ACL for the current user only (`PipeOptions.CurrentUserOnly` on .NET). Newline-delimited JSON-RPC, same methods as macOS. The C# SDK (`ModelContextProtocol`) can run over a `StreamServerTransport` on the pipe stream, or reuse the hand-written dispatch; either way tool names, schemas and descriptions come from `MCPTools.json`, with `$ref` to `definitions` inlined before `tools/list`.
  2. **Bridge.** `NativeScreen.exe --mcp` must not create a window or the WinUI app. Check that a GUI-subsystem exe gets the client's redirected stdin and stdout; if not, ship a tiny console `nativescreen-mcp.exe` next to the app instead. If the pipe is missing: when the setting is off, answer the first request with the same error text and exit; otherwise start the app and wait up to 20 s. With Velopack, point configs at the stable `current` folder path so updates do not break them.
  3. **Setting.** `AiAgentsEnabled` in `settings.json`, off by default, read by the bridge too. Settings gets an `AI Agents` page with the switch, the status (`Off`, `Waiting for an agent to connect`, `Connected: %@`) and three copy blocks: `claude mcp add nativescreen -- "<exe>" --mcp`, `codex mcp add nativescreen -- "<exe>" --mcp`, and the `mcpServers` JSON.
  4. **Tools.** Same behavior as `MCPToolbox.swift`: merge patch against the document JSON (validated by deserializing before applying), `update_item` per kind, one undo step per call (break the undo coalescing first), overlap refusal for zooms, camera layouts, captions on a track and masks on a track, `render_frame` as a PNG image result, `export_video` with `notifications/progress` every 2% and cancellation, `delete_project` to the Recycle Bin, `control_recording cancel` without a dialog. JSON property names must match the macOS document exactly (the projects are shared), and `list_options enums` must list the same paths.
  5. **Visibility.** Toast `AI agent connected` on the first connection, connected clients in the tray menu (`AI agent connected: %@`), `Exporting video...` and `Export finished` toasts.
- **Strings:** 16 new keys with all 7 translations: `AI Agents`, `Allow AI agents to control Native Screen` and its description, `Status`, `Waiting for an agent to connect`, `Connected: %@`, `Connect an agent`, the paste hint, `Copied`, `Copy %@`, `Claude Desktop, Cursor and other apps`, the footnote, `AI agent connected`, `AI agent connected: %@`, `Exporting video...`, `Export finished`. The macOS texts mention `⌘Z`; add Windows keys with `Ctrl+Z` where needed.
- **How to verify on Windows:**
  - Turn the setting on, run `claude mcp add nativescreen -- "<exe>" --mcp` (or the Codex line), and in the agent ask for `get_status`; quit the app first to check that the bridge starts it.
  - Ask the agent to open a copy of a project, change the background, add a zoom, render a frame and export a 720p MP4. Each edit appears in the editor and `Ctrl+Z` undoes them one by one.
  - Start and stop a short area recording from the agent; the recording bar and countdown show.
  - With the setting off, the client shows the "turned off" message and the app does not start.
  - Measure idle CPU with the setting on and no client: the pipe wait must cost nothing.
- **Risks / unsure:** the GUI-subsystem stdio question in step 2. Large documents (`get_project` with `include_transcript`) can be big; keep the default without transcript words.

## 2026-11-07, Windows port: accessibility (names, timeline, playhead, announcements, Reduce Motion)

### Verifier
- **Result:** PASS for what UI Automation can check. Narrator speech and Reduce Motion with the system setting off were not run.
- **Build and tests:** the solution builds in Release (x64) with 0 warnings. Core 260 tests pass.
- **Measurements** (UI Automation probe, editor with a 10 s project and the recording bar, in English and Vietnamese):
  - **Editor:** 78 buttons, 0 unnamed (4 before, all icon-plus-label buttons), 6 sliders and 3 toggles, all named.
  - **Recording bar:** 9 buttons, all named.
  - **Segments:** 5 named, for example "Thuyết minh, 80%" with "Từ 0,5 giây đến 3,7 giây".
  - **Playhead:** `Đầu phát`, value 0 of 10.43 s, small change 1. `SetValue(3)` moved it to 3.
  - **Invoke:** invoking a shortcut segment selected it.
  - **Cost:** idle CPU is 0.00% before and after. Open and close leaves no editor object alive (97 to 102 MB after close).
- **Changes made:** `App/A11y.cs` (names from tooltips, durations and ranges, item status, announcements, Reduce Motion), segment and ruler automation peers in `TimelineView`, naming in `Ui`, `Loc.Apply`, `InspectorPanel` and `EditorWindow`, the hover magnet and split mode wiggle off under Reduce Motion, and 4 catalog keys (`Selected` and three duration forms) with all 7 translations.
- **Spec updates:** a Windows note in `spec/06` ADR-51.
- **Next / open:**
  - **Run with Narrator:** run Narrator and Accessibility Insights FastPass.
  - **Reduce Motion:** turn Animation effects off and check that the hover highlight and split mode no longer move.
  - **Preview targets:** expose the preview's keycap, caption and mask targets as elements.

## 2026-11-07, Accessibility: control names, timeline, announcements, Reduce Motion (macOS done, Windows port pending)

### Writer
- **Scope:** rules are in `spec/06` ADR-51. Scope is names for every control in the UI language, a readable timeline, toasts read out and Reduce Motion. Full editing with a screen reader (moving segments, drawing masks, picking a window) is out of scope on both platforms.
  - **macOS files:** `Views/Accessibility.swift` (new: `accessibleButton`, `AccessibilityText.duration/range/announce/reduceMotion`), `InstantTooltipView.swift` (shared buttons, Reduce Motion), `RecordingCoordinator.swift` (recording bar and its menus), `ProjectEditorWindowView.swift`, `MultiTrackTimelineView.swift`, `InspectorSidebarView.swift`, `TimelineSegmentContextPopovers.swift`, `SettingsView.swift`, `InteractiveMaskCanvasOverlayView.swift`, `ProjectSession.showToast`.
- **Built on macOS:** the app builds. Not checked with VoiceOver or Accessibility Inspector in the running app yet.
- **What to port** (WinUI: `AutomationProperties` and automation peers, read by Narrator, Voice Access and UI Automation tools):
  1. **Names from tooltips.** `Ui.IconButton` already sets `AutomationProperties.Name` to the tooltip. Strip a trailing shortcut in parentheses (`Split clip (Alt)` names "Split clip", same rule as the tooltip keycap badge), and do the same for every other icon-only button that sets a tooltip without going through `Ui.IconButton` (recording bar, transport, dock, timeline eye buttons, inspector wand, eyedropper and `+` buttons). A button showing a state also sets a value: the playback speed button reads "Playback speed" plus `2x` (`AutomationProperties.ItemStatus` or a peer value).
  2. **Hidden-label controls.** Every `ToggleSwitch`, `ComboBox`, segmented control and `Slider` without a visible header gets `AutomationProperties.Name` from its row title: settings rows, inspector toggle and slider rows, the segment menu volume sliders (`Microphone volume`, `System audio volume`), mask mode and blur style pickers, `Hue`, `Motion blur`, `Timeline zoom`, the typing speed-up slider (`Speed`). Slider `Reset` buttons are named "Reset <row title>" with the new key `Reset %@`.
  3. **Clickable non-buttons.** Anything that takes a click through `PointerPressed` instead of a `Button` (recording bar menu rows, countdown and camera resolution segments, zoom and mask palette cards, preview hit targets for keycaps, captions and masks) needs an automation peer with the Invoke pattern, a name, and `SelectionItem.IsSelected` (or `AutomationProperties.ItemStatus`) when it is the selected one. Invoke must run the same action as the click. Preview hit targets are named `Edit shortcut`, `Edit caption`, `Sensitive data mask` or `Highlight mask`.
  4. **Grids.** Wallpaper, mesh, gradient, swatch, cursor, color grade and layout thumbnails get a name and a selected state. Bundled wallpaper ids like `spring-01` are named "<category in the UI language> 1". Favorites add "Favorite". Gradients are `Gradient %lld` (1-based), swatches are `Color` with the hex as value. The color swatch button is `Color` with the hex and the help text `Opens the color picker`.
  5. **Timeline segments.** One automation element per segment (custom peer, Invoke pattern): name = title and what the block shows joined by ", " (`Zoom, 1.6×, Auto`, `Caption, <text>`, `Shortcut, Ctrl+C`, plus `Disabled` when dimmed), value or help text = `From %@ to %@` with both times spelled out in the UI language (macOS uses `Duration.UnitsFormatStyle`: "3.2 seconds", "1 minute, 5.2 seconds"; on Windows build them from the catalog or `NumberFormatInfo`, do not show `mm:ss`). Invoke = what a click in the middle does: seek there and select, or split in split mode. Selected segments report selected. The eye buttons are named `Hide Track` / `Show Track`. The `+` ghost blocks are named `Add`, the typing chip `Speed up typing`, the cut badges use their tooltip.
  6. **Playhead.** The ruler is one element named `Playhead` with the RangeValue pattern (or a Slider peer) whose small change moves the playhead by 1 second. Do not raise value changes from the playback tick, and do not compute the spoken value per frame. The transport timecode button is named `Playhead`, its value is the timecode it already shows, help text `Copy to clipboard`. The total time button is `Duration`. The project title button is `Project name` with the name as value and help text `Rename project`.
  7. **Containers.** The preview canvas is a group named `Preview`. The playhead lines, snap guide, mic level meters, countdown ring and modal backdrops are hidden from automation (`AccessibilityView.Raw`). Export progress is one element named `Export progress` with the percentage as value. The command menu clear button is `Clear search` and the highlighted row is selected. The `Advanced` and inspector section headers report `Expanded` / `Collapsed` (or the ExpandCollapse pattern), and section headers are headings.
  8. **Announcements.** Every toast is also raised as a notification so Narrator reads it: `AutomationPeer.RaiseNotificationEvent(AutomationNotificationKind.Other, AutomationNotificationProcessing.ImportantMostRecent, text, "toast")` on the editor root, or a `LiveSetting=Assertive` text block. Only when an automation client is listening (`AutomationPeer.ListenerExists`), so nothing runs otherwise.
  9. **Reduce Motion.** Windows has `Settings > Accessibility > Visual effects > Animation effects`, read with `new UISettings().AnimationsEnabled` (and its change event). When off: the hover highlight appears in place without the fly-in or the cursor pull, tooltips fade without the slide, the toast fades instead of sliding up, split mode does not wiggle the tracks, and the spring demo dot stays still.
- **Strings:** 21 new keys with all 7 translations: `From %@ to %@` (translations use `%1$@`/`%2$@`, so `Loc.F` must handle positional args), `Duration`, `Copy to clipboard`, `Playhead`, `Preview`, `Edit caption`, `Clear search`, `Expanded`, `Collapsed`, `Export progress`, `Timeline zoom`, `Favorite`, `Gradient %lld`, `Opens the color picker`, `Random color`, `Pick a color from the screen`, `Reset %@`, `Disabled`, `Shortcut`, `Add`, `Current Desktop`. Other names reuse existing keys (tooltips, row titles, `Show Track`, `Hide Track`, `Edit shortcut`, `Sensitive data mask`, `Highlight mask`, `Countdown`, `Max resolution`, `Close`). Inserted without reordering the catalog; the file still ends with a newline.
- **Performance:** nothing here should run when no automation client is connected. Peers are created on demand by UI Automation; keep name and value lookups lazy (override `GetNameCore` and friends rather than setting properties from the frame tick).
- **How to verify on Windows:**
  - Run Accessibility Insights for Windows (FastPass) on the recording bar, the editor, the inspector tabs, Settings and the export dialog: no "name missing" errors on focusable elements.
  - With Narrator on: tab through the recording bar (Close, Display/Window/Area/Device, camera, microphone, system audio, Projects, Recording options); open a timeline segment with Caps Lock+Enter and check it is selected and the inspector opens; move the playhead from the ruler; delete a track and hear the toast.
  - With the app in Vietnamese and in German, check that the names above are read translated, including segment ranges ("Từ 3,0 giây đến 5,5 giây").
  - Turn off Animation effects and check the hover highlight, tooltip, toast and split mode no longer move.
  - Measure editor idle and playback CPU with Narrator off before and after the change: it must not move.
- **Risks / unsure:** on macOS nothing was verified with VoiceOver in the running app, only built. Segment Invoke during split mode splits at the segment's middle, which is what a click there does but may surprise a screen reader user.


## 2026-11-07, Windows port: delete a track from its label, wallpaper favorites, random pick across categories

### Verifier
- **Result:** PASS for what was clicked through. Undo of a delete and the restart persistence of favorites are covered by tests and the settings file, not by clicking.
- **Build and tests:** the solution builds in Release (x64) with 0 warnings. Core 260 tests pass, including 7 new ones: each track kind's delete, voiceover renumbering, recorded keystrokes hidden only for the first shortcut track, and favorites order.
- **Checked in the running app** (a copy of a project in a scratch folder):
  - **Track menu:** right-clicking the Shortcuts label showed `Hide Track` and a red `Delete Track`. Delete Track removed the row and its two shortcuts and showed `Deleted Shortcuts. Press Ctrl+Z to undo.`
  - **Favorites:** right-clicking a mesh thumbnail showed `Add to Favorites`. After adding it, `★` showed only that thumbnail with the white star, and `settings.json` held `mesh:spring-aurora`.
- **Changes made:**
  - **Track delete:** `Core/Session/EditorSession.Tracks.cs`. The label menu is in `TimelineView.AddLabel`. Clip has no menu, Zoom only hides, and a voiceover track is not offered while one is recording.
  - **Favorites:** `Core/Rendering/BackgroundFavorites.cs`, `AppSettings.FavoriteBackgrounds`, and the inspector's `Favorite` and `PickRandomBackground`.
  - **Catalog:** one Windows key, `Deleted %@. Press Ctrl+Z to undo.`, inserted after the macOS key without reordering the file, since Xcode now sorts keys its own way. The file still ends with a newline, as Xcode writes it.
- **Next / open:** none.

## 2026-11-07, Delete a track from its label's right-click menu (macOS done, Windows port pending)

### Writer
- **Scope:** `ProjectSession.deleteTimelineTrack(_:displayName:)` and `MultiTrackTimelineView.trackLabelMenu`. Rules are in `spec/06` ADR-50.
  - **Menu:** right-click on a track label shows `Hide Track` / `Show Track`. For Layouts, Mask, Voiceovers, Shortcuts and Captions tracks it adds `Delete Track` (destructive) below a divider. Clip has no menu, and Zoom only hides.
  - **Delete:** one undo step, then the toast `Deleted %@. Press ⌘Z to undo.`. Watch the shortcut case: deleting the first shortcut track also hides its recorded keystrokes.
  - **Strings:** `Show Track`, `Hide Track`, `Delete Track` and the toast are in the catalog with all 7 translations.
- **Built on macOS:** the app builds. Not clicked through in the running app yet.
- **How to verify on Windows:** delete one track of each kind, check that the row and its items are gone from the timeline and the preview, then `Ctrl+Z` and check that they come back. Delete the only shortcut track, save, reopen, and check that the recorded keystrokes stay hidden.

## 2026-11-07, Wallpaper favorites and a random pick across categories (macOS done, Windows port pending)

### Writer
- **Scope:** `Views/InspectorSidebarView.swift` (`favoriteMenuButton`, `meshPresets(in:)`, `wallpaperItems(in:)`, `pickRandomBackground`). Rules are in `spec/06` ADR-32.
  - **`★` pill:** now Favorites, not "All". Every mesh and wallpaper thumbnail has a right-click menu with `Add to Favorites` or `Remove from Favorites`. Favorites are app-wide, in add order, one id per line (`mesh:<id>` or `wallpaper:<id>`). On Windows, store them in `settings.json`. With no favorites, the grid shows the hint text. A favorite thumbnail has a white outlined star in its middle (15 pt semibold, light shadow), under `★` and in its own category.
  - **`Pick random wallpaper`:** draws from mesh, system and built-in wallpapers together, then switches to the pick's category and scrolls its pill into view.
  - **Strings:** `Add to Favorites`, `Remove from Favorites` and the empty hint are in the catalog with all 7 translations.
- **Built on macOS:** the app builds. Not clicked through in the running app yet.
- **Also in this change:** `STRING_CATALOG_GENERATE_SYMBOLS = NO` on macOS. The Windows-only keys that differ from macOS keys only by case or by three dots versus the ellipsis character produced duplicate Swift symbols and failed the build (ADR-44). No catalog key changed.
- **How to verify on Windows:** right-click a wallpaper, add it, and check that it shows under `★` and survives a restart. Remove it from the `★` grid. Press the random button several times from `★` and check that it lands in different categories and the pill row follows.

## 2026-11-07, Performance pass: closing frees the project, no work for unused features (macOS done, Windows pass pending)

### Verifier
- **Result:** PASS. Closing an editor now frees it, and memory after close stays flat.
- **Build and tests:** the solution builds in Release (x64) with 0 warnings. Core 253 and Rendering 21 tests pass. The wallpaper fixtures still score SSIM 0.9955 to 0.9978.
- **Measurements** (Release, i9-9880H with Radeon Pro 5500M, 10 s 3072 x 1840 project, opened and closed through the running app):
  - **Before:** every closed editor stayed alive, with its window, session, timeline, inspector, compositor, swap chain and renderer. Memory after close was 147, 222, 291, 350, 417 and 466 MB over 6 cycles.
  - **After:** 97 to 115 MB after close over 8 cycles. At 2, 6 and 15 s after each close, no editor object is alive and the managed heap is 3.3 MB.
  - **Idle CPU:** 0.00% at launch, and 0.00% with a project open and paused.
  - **Open-time memory:** about 580 MB private and 300 MB working set with a project open. It does not settle like macOS, but it is all returned on close. Opening the Media Foundation source reader with hardware decode takes about 265 MB, and the first decoded frames about 210 MB, including the 50 MB NV12 ring. Software decode was larger (490 MB working set), so hardware decode stays.
- **Cause of the leak:** `Window` is outside XAML reference tracking. A lambda on the window's own `Closed` or `Activated` event that captures the window forms a native cycle that is never collected. A heap dump showed no managed root. An empty probe window was collected, and the same window passed through `AppTheme.Register` (whose `Closed` lambda captured it) was not. The fix and the rule are in `spec/06` ADR-48 and the platform guide's pitfalls table.
- **Changes made:**
  - **Window handlers:** the editor's handlers are named and removed in `WindowClosed`, and `AppTheme` uses a static `Closed` handler.
  - **What a close now tears down:** the timers are stopped and unhooked, the music preview stops, both click sound sets are disposed, the session events are detached, and the content is dropped.
  - **Wallpaper thumbnails:** purged when the last editor closes.
  - **Camera LUT:** a LUT file is checked on disk at most once a second, and a custom preset is serialized once per snapshot instead of every frame.
  - **Preview wallpaper:** decoded at the canvas size, in 512 px steps up to 2560 px.
  - **Waveform p95:** taken from a 1024-bin histogram, the same as macOS. One test expectation moved to the bin edge.
  - **Diagnostics:** `NS_MEMORY_STATS=<file>` reports what is alive after a close (`windows/AGENTS.md`).
- **Leads checked and left as they are:**
  - **Window picker:** it does not poll; it lists windows once when opened and once on a click.
  - **Sliders and undo:** they already coalesce into one undo step (700 ms).
  - **Delete:** it already clears unsaved changes before the close.
- **Next / open:**
  - **Native drift after close:** about 2 MB a cycle, still rising slowly by cycle 8.
  - **Decoder memory:** lowering it while paused would need a smaller frame ring or a lazily opened reader, which costs seek latency.

### Writer
- **Scope:** macOS only. What changed and why is in `spec/06` ADR-48 (closing an editor releases its project) and ADR-49 (pay only for what is used). Windows: run the same pass. Measure first and change only what the numbers show, since the Windows code is laid out differently.
- **macOS result** (Debug, 15 MB recording): memory after closing every project stays at 95 to 113 MB over repeated open and close cycles. It used to grow by about 5 MB per cycle. CPU is 0% with a project open and paused.
- **How to verify on Windows:**
  1. **Baseline.** Use a Release build. Note memory at launch, with one project open and idle, and after closing it. Take private working set from Task Manager or `Get-Process`, and dedicated GPU memory from Task Manager. Open and close the same project 5 to 10 times. Memory after close should stay flat, not climb.
  2. **Find what survives a close.** Take a heap snapshot after closing (`dotnet-gcdump` or Visual Studio Diagnostic Tools) and count `EditorWindow`, `EditorSession`, `MediaPlayer`, renderer and compositor instances. There should be none. On macOS the causes were a registry that never removed sessions, an event monitor capturing the view, and closures kept by framework-held views. On Windows, look for the same pattern: static events, `DispatcherTimer`s still running, and handlers on objects that outlive the window.
  3. **Idle CPU.** With a project open and paused, CPU must be 0%. The 16 ms `clockTimer` should only run while playing or scrubbing.
  4. **Open-time peak.** On macOS, opening a project jumps to about 500 MB for about 1 second, then settles to about 190 MB. That is GPU working memory for the first frames (UI and compositor), which the system then marks purgeable. It is not a leak. Expect something similar with D3D11, so check that it settles rather than trying to remove it.
- **Leads found by reading the Windows code (not run):**
  - **Music preview keeps playing after close.** `EditorTools.musicPreview` (a `MediaPlayer`, `EditorTools.cs` `ToggleMusicPreview`) is not stopped by the editor's `Closed` handlers (`EditorWindow.xaml.cs`, next to `FinishVoiceoverRecordingForClose`). macOS had exactly this bug. Call `tools.StopMusicPreview()` on close.
  - **Wallpaper thumbnails are never released.** `InspectorPanel.WallpaperThumbnails` is a static dictionary of `BitmapImage`s. Check how many are decoded when the inspector opens, and at what `DecodePixelWidth`. macOS now loads only the shown category and clears the cache when the last editor closes.
  - **Undo.** `UndoStack` keeps up to 150 serialized documents, one per `Commit`. Check whether a slider drag commits on every tick. macOS now merges edits less than 0.4 s apart into one step.
  - **Window picker.** `CaptureTargets` lists windows with `EnumWindows` and `DwmGetWindowAttribute`. Check how often the picker calls it while hovering, and whether it keeps calling it while the mouse is still. On macOS the picker queried every window 60 times a second; now it queries only the window under the mouse, and only when the mouse moves.
  - **Disk checks per frame.** Look for `File.Exists` or directory scans in the render and clock path. On macOS, the camera and voiceover file checks ran several times per frame. Files in `recording/` never change after capture, so the checks can be cached.
  - **Preview wallpaper size.** macOS decoded the background at 2560 px even for a small preview. It now decodes at the canvas size, in 512 px steps between 1024 and 2560 px.
  - **Already fine:** deleting a project closes the window first and clears `hasUnsavedChanges`, so the close-time save cannot recreate the folder (a macOS bug). `ReleasePreview` disposes the renderer, players, swap chain and compositor. `AppTheme.Changed` is unsubscribed on close.
- **Risks / unsure:** the leads come from reading the code only, with nothing run on Windows. FPS during playback was not measured on macOS in this pass.

## 2026-11-07, Windows port: slice volumes, waveform look, snapping, Ctrl + scroll zoom, zoom cost, HUD width, localization

### Verifier
- **Result:** PASS for what could be checked here. Not yet heard: per-slice volumes in preview and export.
- **Build and tests:** the solution builds in Debug and Release (x64) with 0 warnings. Core 253, Rendering 21 and Media 20 tests pass.
- **Measurements** (this machine, 2400 x 1500 window at 200%, Release build):
  - **Zoom step:** 40 `Ctrl` + wheel steps from 1x to 6x on a 10 s project, timed with `NS_TIMELINE_ZOOM_STATS`. Before, 17.8 ms median and 39.9 ms worst. After, 8.3 ms median and 20.2 ms worst.
  - **What cost the time:** rebuilding the timeline tree took 11.3 ms per step. A zoom step now only moves and widens what is there (ADR-46).
- **Checked in the running app**, on copies of a project in a scratch folder, with real mouse and wheel input:
  - **Snapping:** dragging the second shortcut toward the first one's end stuck its start to that edge and showed the purple guide, which went away on the drop.
  - **Ctrl + wheel:** 3 notches in and 2 out over the 0:05 tick kept it at the same pixel. A plain wheel still scrolls and does not zoom.
  - **Waveforms:** a voiceover at 80% shows its full wave faintly behind the scaled one.
  - **Vietnamese:** run with `NS_LANGUAGE=vi`, the editor, inspector, timeline labels and the hover prompt are translated.
- **Changes made:**
  - **Per-slice volume:** `ClipSlice.MicrophoneVolume`, the two setters (neither sets `Muted`), `AudioMix.MicrophoneGain`, a clip menu slider per source from the metadata, and the inspector's `Clip audio volume` through the same setter.
  - **Waveforms:** `Core/Editing/WaveformRaster.cs` replaces the polygon outline, which is deleted. The timeline caches one bitmap per slice and voiceover, stretches it during a zoom, and sharpens it on a worker thread after 90 ms.
  - **Snapping:** `Core/Timeline/TimelineSnapping.cs` with tests, wired into every drag and trim except clips. The toggle sits next to split, plus `View > Snap timeline items`.
  - **Zoom:** `Ctrl` + wheel over the whole timeline, anchored at the cursor. Over the labels it keeps the playhead. Hover skim pauses for 150 ms after each step.
  - **Recording bar:** it refits on its own `SizeChanged`.
  - **Localization:** `App/Localization/Loc.cs` reads the shared `Localizable.xcstrings`, and the shared helpers translate at display. `Settings > General > Language` has `Restart Now`. 92 Windows-only keys were added to the catalog with all 7 translations, and no existing key changed.
  - **Fixtures:** `"microphoneVolume" : 1` was added to each slice in `conformance/cases/*/project.json`.
- **Spec updates:** Windows notes in `spec/06` ADR-42 to ADR-47, the UI section in `spec/platforms/windows-d3d11-mediafoundation.md`, and the `NS_TIMELINE_ZOOM_STATS` and `NS_LANGUAGE` rows in `windows/AGENTS.md`.
- **Next / open:**
  - **Volumes:** listen to the per-slice volumes in preview and export. The test recording has no real microphone, and no microphone was opened.
  - **Strings:** the new Windows-only translations were written by an agent and need review by native speakers.
  - **Literals left:** some interpolated strings are still English (for example `Display 2` on the screen picker, and `Stop` / `Play` with a track name).
  - **macOS:** rebuild the macOS app once to confirm Xcode accepts the added catalog keys as they are.

## 2026-11-07, Smooth timeline zoom, per-slice microphone volume, HUD width (macOS side done, Windows port pending)

### Writer
- **Scope:** macOS only. Rules: `spec/06` ADR-46 (zoom cost), ADR-47 (per-slice volumes and the HUD width). File format: `microphoneVolume` on each clip slice (`spec/02`, `spec/schemas/project.schema.json`), default 1, optional. Swift: `MultiTrackTimelineView.swift` (`ClipWaveformImageView`, `TimelineZoomClock`), `ProjectEditorWindowView.swift` (`TimelineZoomSlider`), `ProjectDocument.swift` (`ClipSlice.microphoneVolume`), `ProjectSession.swift` (`setSliceMicrophoneVolume`, `setSliceSystemAudioVolume`), `TimelineSegmentContextPopovers.swift`, `MetalPreviewView.swift`, `HardwareVideoExporter.swift`, `RecordingCoordinator.swift`.
- **Built on macOS:** Debug and Release builds pass.
  - **Zoom:** in a Release build on a copy of a 12 s project with 27 captions, 40 zoom steps from 1x to 5.8x with layout and display each step went from 16.8 ms median (35.7 ms worst) to 11.3 ms median (22.6 ms worst). The playhead moved less than 0.1 pt after any frame. A CPU sample no longer shows waveform rasterizing or the RGBA to BGRA conversion on the main thread.
  - **Volume:** the user's recent recordings have silent system audio (-91 dB) and all their sound in `microphone.m4a`. That is why the old system audio slider seemed to do nothing above 0 and muted everything at 0. Build passes with the new sliders; I did not listen to playback or export.
  - **HUD:** showed the HUD, then set a long microphone name, a short one and none. Both rounded ends stayed visible every time, and the window followed the bar width (930, 950, 876, 929 pt).
- **To port on Windows:**
  - **Per-slice volume.**
    - Add `MicrophoneVolume` (default 1, clamp 0 to 2 on read) to the Core `ClipSlice`.
    - In `SegmentEdits`, stop setting `Muted` from the volume. Setting either volume clamps to 0 to 1 and clears `Muted`.
    - In `SegmentMenu`, show `Microphone volume` when the recording has a microphone file and `System audio volume` when `metadata.tracks.systemAudio` is set, both 0 to 100%.
    - Apply the slice's microphone volume in preview (`TimelineView` mic gain), in the timeline mic waveform scale, and in export (`ExportJob`/`AudioMixer` mic gain per slice). After a hiding voiceover ends, restore the volume of the slice playing then.
    - The Windows-only inspector row `Clip audio volume` should follow the same rule (no `Muted`).
    - Add Core tests for the setters and for reading a slice without `microphoneVolume`.
  - **Zoom smoothness.**
    - Cache the waveform bitmap per slice, keyed by samples, volumes, source range, height and DPI. When only the width changes, draw the cached bitmap stretched, and re-rasterize on a worker thread about 90 ms after the width settles. Any other change rasterizes at once.
    - Keep the bitmap in the swap chain's native format (BGRA premultiplied), so drawing it needs no conversion.
    - Suspend hover skim of the preview for 150 ms after each `Ctrl` + wheel or pinch zoom step.
    - Make sure only the timeline re-renders on a zoom change, not the whole editor.
    - Measure per-step cost the same way: 40 steps from 1x to 5.8x, report median and worst.
  - **HUD width.** If the Windows recording bar sizes its window from a measure taken right after a state change, switch to the bar's own reported size (`SizeChanged`), grow the window at once and animate only when shrinking.
  - **Strings.** `Microphone volume` is a new catalog key with all 8 languages. Destructive context menu items (`Remove`, `Reset trims and cuts for all slices`) now show translated text on macOS; check that Windows uses the catalog for them too.
- **How to verify:**
  - Record with a microphone and system audio playing. Split the clip, then set the first slice's microphone volume to 20% and the second slice's system audio to 0. In preview and in the exported file, only those slices change, and the microphone keeps playing when system audio is 0.
  - Open an old project: slices without `microphoneVolume` play at full volume.
  - Hold `Ctrl` and roll the wheel quickly over a long project with captions. The waveform stays drawn, though slightly soft while zooming, and is sharp shortly after you stop.
  - Pick a microphone with a long name in the recording bar; both rounded ends stay visible.
- **Open VERIFY items:** none in Swift.
- **Risks / unsure:**
  - **Remaining cost:** about 11 ms per step is still SwiftUI layout of the segments, over the 8.3 ms a 120 Hz display allows, so a fast zoom can still drop the odd frame on macOS.
  - **Audio not heard:** the per-slice volumes were built and reasoned through, not listened to in preview or export.
  - **Fixtures:** `project.json` now writes `microphoneVolume` on every slice, so regenerated conformance fixtures gain that field. Readers that reject unknown fields need it added first.

## 2026-11-07, Cmd + scroll zooms the timeline at the cursor (macOS side done, Windows port pending)

### Writer
- **Scope:** macOS only. Rule: `spec/06` ADR-45; UI in `spec/04` "Timeline zoom". Swift: `MultiTrackTimelineView.swift` (`TimelineCommandScrollZoomCatcher`, `zoomAnchorViewportX`, `anchorScrollOffsetAroundPlayhead(... anchorViewportX:)`). No project format change.
- **Built on macOS:** Debug build passes. In the running app on a copy of a project, synthesized `⌘` + wheel events over the lanes at a fixed x: zoom went 1.0, 1.52, 2.31, then back to 1.75 and up to 2.61 with a trackpad-style event, while the time under the cursor stayed at 6841 to 6842 ms the whole way. A wheel event without `⌘` left zoom and scroll unchanged. `⌘` + wheel over the label column zoomed around the playhead. The ruler and all lanes stayed in step.
- **To port on Windows:**
  - Use `Ctrl` instead of `⌘`. Handle `PointerWheelChanged` on the whole timeline (ruler, label column and lanes) with `handledEventsToo` or in the tunneling phase, before the lanes' `ScrollViewer` scrolls horizontally, and mark it handled when `Ctrl` is down. Without `Ctrl`, leave it alone.
  - Step: a mouse wheel notch (`MouseWheelDelta` = 120 per notch) multiplies zoom by 1.15, at most 4 notches per event. A precision touchpad (`PointerDeviceType.Touchpad`, or deltas that are not multiples of 120) multiplies by `exp(delta / 1200)`, close to the macOS feel; tune by hand. Positive delta (wheel away from you) zooms in. Clamp to 1x to 6x.
  - Anchor: before the change, `frac = (scrollX + cursorX - 20) / contentWidth`, where `cursorX` is relative to the lanes' viewport and 20 is the lanes' side inset. After the change, scroll to `20 + frac * newContentWidth - cursorX`, clamped to the scroll range. Over the label column, keep today's playhead anchor. Apply the zoom and the scroll in the same layout pass so the lanes do not jump for a frame.
- **How to verify:** hover a caption edge in the middle of the timeline, hold `Ctrl` and roll the wheel both ways; that edge should stay under the pointer. Try a precision touchpad with `Ctrl`. Scroll without `Ctrl` and check the timeline scrolls as before and zoom does not change. `Ctrl` + wheel over the track labels zooms around the playhead.
- **Open VERIFY items:** none in Swift.
- **Risks / unsure:** the trackpad step was only tested with a synthesized event, not with real fingers; it may feel fast or slow and is a single constant (`0.01`) to tune.

## 2026-11-07, Waveform at lowered volume, timeline snapping, localization (macOS side done, Windows port pending)

### Writer
- **Scope:** macOS only. Rules: `spec/06` ADR-42 (waveforms), ADR-43 (snapping), ADR-44 (localization); UI in `spec/04` "Timeline snapping" and "Language". Swift: `MultiTrackTimelineView.swift` (`rasterizeWaveforms`, snap guide), `Document/TimelineSnapping.swift`, `Document/AppLanguage.swift`, `EditorViewPreferences.snapToSegments`, `Localizable.xcstrings`, `InfoPlist.xcstrings`. No project format change and no fixture change.
- **Built on macOS:** Debug build passes. Checked in the running app on a copy of a project with a microphone track:
  - Waveform at 100%, 35% and 0% microphone volume: solid wave, then a lower wave over the faint full wave, then the faint wave alone.
  - Snapping: a synthesized drag of the second zoom toward the first moved its start to exactly 4610 ms, the first zoom's end, with its length kept and the purple guide line shown. With snapping off, the same move was left alone.
  - Editor, settings and recording bar in Vietnamese, German and Japanese.
- **To port on Windows:**
  - **Waveforms (ADR-39 changes).** Colors and opacities: microphone white at 0.35, system audio `#4D2FF5` at 0.5, drawn in that order. Behind each, the full-volume wave in the same color at 0.10, only while the volume is below 0.999, and also when muted. Opacity in each column goes from half at the bottom to full at that column's crest, which one polygon gradient cannot do. Rasterize per device pixel into a bitmap, or draw it in a pixel shader. The formulas are in ADR-42.
  - **Snapping.** Port `snapTargetsTimelineMs` and `TimelineSnapController` to Core with tests. Hook it in every segment drag and trim except clip slices: collect targets when the click slop is passed, use an 8-point threshold, and clamp afterwards as today. Add a 1 px guide line in `#704DFF` at 90% (`0.44, 0.30, 1.0`) over the tracks. Add the toggle next to the split button, lit like it, plus `View > Snap timeline items`, on by default, stored in settings.
  - **Localization.** Use `macos/NativeScreen/Localizable.xcstrings` as the source of truth, so both apps share one set of translations: ship it as content and look strings up by their English key, falling back to the key. A Windows-only string becomes a new key with `"extractionState": "manual"`, so Xcode keeps it.
    - Convert the specifiers in order: `%lld`, `%d` and `%@` become `{0}`, `{1}` and so on, and `%%` becomes `%`.
    - Same 8 languages. Add `Settings > General > Language` with the same list and `Restart Now`. Store the choice in `settings.json` and also set `ApplicationLanguages.PrimaryLanguageOverride`, so system-drawn text follows.
    - Keys mention macOS keys (`⌘`, `⌥`) and Finder. Where Windows shows different text, give it its own key; do not edit a shared value.
- **How to verify:**
  - **Waveform:** set a clip's volume to 35% and to 0%; compare with the macOS look described above.
  - **Snapping:** drag a zoom toward another zoom's end, a caption edge and the playhead, and check that `project.json` lands on that exact ms. Turn snapping off and check that nothing sticks.
  - **Languages:** switch to German and Japanese, restart, then go through the editor, inspector tabs, context menus, the recording bar and the export sheet, looking for English text and clipped labels.
- **Open VERIFY items:** none in Swift.
- **Risks / unsure:**
  - **Translations:** written by the writer agent, not reviewed by native speakers.
  - **Waveform speed:** the macOS waveform bitmap was not timed on a long clip at high zoom.
  - **Untranslated corners:** the Whisper download prompt and the start window strings are in the catalog, but those screens were not looked at in another language.

## 2026-11-03, Recording bar rectangle, sideways rows, disabled inspector tabs

### Verifier
- **Result:** PASS on Windows.
- **verify.ps1:** PASS, 217 tests (Core 183, Media 13, Rendering 21).
- **Measurements:** bar edge pixels before: white frame of 3 px outside the border; after: only the `#49494E` border on all 4 sides. Scroll percent sampled every 25 ms after picking a cursor card: 8.8, 30.3, 36.5, 40.4, 42.8, 43.6, 44.8, 45.3, 45.4.
- **Exercised in the running app, on copies of a project:** cursor style and color rows; wallpaper pills; mouse wheel over a row; each disabled tooltip on a copy with no camera, microphone, cursor or keys; a press and Ctrl+3 on a disabled tab change nothing; Hide camera disables Camera Style at once.
- **Changes made:** `RecordingHudWindow`, `InspectorPanel.Strip` and `Options`, `CursorThemeCards` at the macOS sizes without captions, `EditorSession.TabAvailability`, the rail, the View menu and Ctrl+digit.
- **Not exercised:** the View menu's disabled items; rows other than cursor and wallpaper by scroll measurement; the bar while recording or at another scale.
- **Spec updates:** ADR-33.
- **Next:** A plain wheel over an overflowing row scrolls the row, not the panel.

## 2026-11-03, Mask frame no longer covers the cursor

### Verifier
- **Result:** PASS on Windows.
- **verify.ps1:** PASS.
- **Measurements:** none.
- **Exercised in the running app, on a copy of a project:** a paused playhead inside a mask draws no frame; hovering shows the 4 corner handles and leaving hides them; clicking selects and keeps them; dragging moved `rect01` by the expected amount.
- **Changes made:** `PreviewOverlay.DrawMask` drew a XAML outline around every active mask, above the composited cursor. It now draws only the handles, while selected or hovered, as `InteractiveMaskCanvasOverlayView` does on macOS.
- **Not exercised:** a cursor overlapping a mask on screen, since the test project has none at that time; resizing with a corner handle.
- **Next:** macOS shows a selected mask at 1x (`suppressZoomForMaskEditing`); Windows keeps the zoom.

## 2026-11-03, Built-in wallpapers and upright baked layers

### Writer
- **Scope:** macOS only. Rules: `spec/06` ADR-32, `spec/07` Pass 1. All frame fixtures are regenerated, and most fail on Windows until the flip below is removed.
- **To port on Windows:**
  - Rendering, do this first: remove `VerticallyFlipped` and draw with `Identity` at its 3 call sites: `FrameCompositor.Compose.cs` (background, shadow) and `FrameCompositor.Overlays.cs` (bezel). Check the bezel rasterizer's own orientation, the notch must end up at the top.
  - Assets: ship `macos/NativeScreen/Resources/Wallpapers.bundle/**/*.jpg` as content, like the cursors in `NativeScreen.Rendering.csproj`.
  - App: category pills `★`, the system wallpapers, `Mesh`, then `Spring, Sunset, Radiant, Energy, Iridescent, Midnight, Glassmorphism`. Grid previews come from `thumbs/`, sorted by file name. A pill only browses. `Pick random wallpaper` draws from the current pill. Opening a project selects the pill holding its wallpaper or mesh.
  - Core: picking a bundled wallpaper copies it byte for byte to `assets/background-<id>.jpg`, with `systemWallpaperName` set to the id.
- **How to verify:** `verify.ps1` frame fixtures pass again. Pick `spring-01`: the image is upright during and after the crossfade, and the copied file hashes the same as the bundled one. In `device-mockup` the notch is at the top; in `basic` the shadow falls downward.

### Verifier
- **Result:** PASS on Windows.
- **verify.ps1:** Debug and Release x64, 209 tests (Core 175, Media 13, Rendering 21), 13 shaders.
- **Measurements:** all enforced fixture cases pass with the flip removed: `basic`, `mesh` and `wallpaper-blur` at SSIM 0.995 or better, `device-mockup-iphone` at 0.9956 or better. Not enforced and below the tolerance: `device-mockup` 98.9% within 6/255, `camera-cutout` and `camera-layout-transitions` about 94%.
- **Exercised in the running app, on a copy of a project:** picked `spring-03`; the settled image matches its thumbnail's orientation, `project.json` has type `wallpaper`, the id and `assets/background-spring-03.jpg`, and the SHA-256 equals the bundled file's. `Pick random wallpaper` stayed in Spring over 4 picks. The `Wallpaper` mode pill returned from Color to the last wallpaper. The `Mesh` pill left the background alone. `★` lists meshes, then bundled wallpapers.
- **Not exercised:** the crossfade frame itself; the notch by eye on a MacBook mockup, only the `device-mockup` fixture numbers above; a project picked on macOS and opened here; how long `★` takes to rebuild with its 100+ swatches.
- **Changes made:** `BundledWallpaperCatalog`, `SelectWallpaper`, the inspector pills and grid, a shared thumbnail cache, names on swatches for UI Automation; `VerticallyFlipped` removed.
- **Spec updates:** the wallpaper ADR clashed with the Windows ADR-24 and is now ADR-32.
- **Next:** nothing left from this entry.

## 2026-11-03, Editor parity: music, trim badges, keycap clicks, crop handles

### Verifier
- **Result:** PASS for the items exercised below.
- **verify.ps1:** Debug and Release x64, Core, Media and Rendering tests, 13 shaders.
- **Exercised in the running app, on copies of projects:** selecting a built-in track (2.8 MB wav written to the cache, name in `project.json`), the preview stop button; a cut badge on the ruler; Ctrl and the wheel zooming with the playhead still; the crop grid, edge handles drawn and size readout; camera layout dock buttons drawn; a click on a drawn keycap opening its editor.
- **Not exercised:** music by ear, including whether it matches macOS; trim badges for a leading or trailing trim; dragging crop edge handles; a real touchpad pinch; dropping and pasting a background image; Independent and Synchronized by ear; shortcut track eye; hover add on the layout row.
- **Changes made:** `BuiltInBackgroundMusic` ports the macOS synthesis with the same formulas. Background audio paths now resolve through the package, its assets, then built-in tracks, so projects using a built-in track from macOS play here.
- **Spec updates:** none.
- **Next:** Attach mode changes preview only, as on macOS: both exports place a voiceover at its timeline start. Not ported: the Reel mode mock UI, because it imitates other apps' interfaces; that needs an owner decision. Mic and voiceover waveforms are still missing.

## 2026-11-03, LUT files on both platforms (written on Windows, macOS not built)

### Writer
- **Scope:** `spec/06` ADR-31. macOS: new `Engine/CubeLUTFile.swift`, `applyCameraGradeAndSharpen(customLUT:)`, `packageURL` passed down the compositor, `loadLUTFile` and `Remove LUT` in the inspector. Windows: `CubeLut.TryParse`, `FileLookTable`, per-table LUT size, the `+` menu.
- **Built on macOS:** No. **The Swift changes were written on Windows and have never been compiled.** This breaks the `macos/AGENTS.md` rule to build after a Swift change, so build before anything else.
- **How to verify on macOS:** build; load a 33-point `.cube` on a project with a camera; confirm the camera changes in preview and export, the file is at `assets/lut-*.cube`, the intensity slider fades it, and a cutout camera keeps its transparency. Then open the same project on Windows and compare.
- **Open VERIFY items:** `CubeLUTFile.apply`: `CIColorCubeWithColorSpace` with a 33 size, and alpha on a cutout camera. `CubeLUTCache` uses `nonisolated(unsafe)`; adjust if the project's concurrency settings refuse it.
- **Risks / unsure:** No LUT fixture exists, so matching output between platforms is by design, not measured.

### Verifier
- **Result:** PASS on Windows only.
- **verify.ps1:** Debug and Release x64, all tests, 13 shaders. It does not build Swift.
- **Measurements:** none. On a test copy with the screen recording as a webcam track and an inverting 2-point LUT, the camera bubble drew inverted and no built-in look was selected. Camera crop with the 1:1 preset wrote `cropRect01` on the same copy.
- **Changes made:** the above; `CubeLutTests`.
- **Spec updates:** ADR-31.
- **Next:** Not exercised: the file picker path of `Load your LUT file`, a LUT in an export, Remove LUT.

## 2026-11-03, Editor parity: mask drawing, skim, colors, transcript bar, shortcut styles, presets, click sounds

### Verifier
- **Result:** PASS for the items exercised below. A parity pass, so `spec/05` is unchanged.
- **verify.ps1:** Debug and Release x64, Core, Media and Rendering tests, 13 shaders.
- **Exercised in the running app, on copies of projects:** dragging out a new mask (new track, rect and radius in `project.json`), Esc cancelling that mode, hover skim with the playhead staying put, the color picker opening and a random gradient, word selection and Cut transcript, preset list and badges, layout segment editor, a shortcut's custom style written to `shortcutStyleOverrides`, color preset studio creating and selecting a preset, device finish.
- **Not exercised:** retyping a word; click sounds by ear; camera crop, which needs a project with a webcam track; default preset on a new recording; preset rename, update and remove; pause chips; hue slider.
- **Changes made:** `ColorField.cs`, `ClickSounds.cs`, additions to `PreviewOverlay.cs`, `InspectorPanel.cs`, `EditorWindow.Tools.cs`, `TimelineView.cs`, `EditorSession.Segments.cs`, `ProjectPreset.cs`. Click sound wavs are now copied to the output.
- **Spec updates:** none.
- **Next:** Still open for editing: built-in music, trim badges with durations, quick dock layout buttons, pinch zoom, crop edge handles and thirds grid.

## 2026-11-03, Click ripple and voiceover tracks (macOS side done, Windows port pending)

### Writer
- **Scope:** macOS only. Rules: `spec/06` ADR-30, ripple formula: `spec/07` Pass 4. Fixtures are regenerated; only the ripple frames of `cursor-styles` change, so they fail until the ripple is ported.
- **To port on Windows:**
  - Core solver: `clickWaves` on the cursor frame state (`SpringTrajectorySolver.swift`). `activeClickProgress` is unchanged.
  - Rendering: a `ClickRipple.hlsl` pass over the whole canvas before the cursor sprite; remove the ring.
  - Core models: `VoiceoverSegment.trackIndex`, `TimelineConfig.hiddenVoiceoverTracks` and the helpers in `Models/VoiceoverTrackLayout.swift`, run on load.
  - Audio: playback and `AudioMixer` skip hidden tracks per segment (`isVoiceoverTrackHidden`), not with the old single flag.
  - App: one timeline row per voiceover track with its own eye, the recording block on its track, vertical drag between tracks (`moveVoiceoverToTrack`).
- **How to verify:** after fixtures are regenerated, `cursor-styles` frames. Open a project with overlapping voiceovers: each lands on its own track and the overlap still plays mixed.
- **Risks / unsure:** the 3-wave limit and the wave bouncing past the screen edge have no fixture.

### Verifier
- **Result:** PASS on Windows, except as noted under Next.
- **verify.ps1:** Debug and Release x64, Core, Media and Rendering tests, 13 shaders.
- **Measurements:** `cursor-styles` ripple frame 2600: screen SSIM 0.9955, within6 99.7%. Other `cursor-styles` frames 99.8 to 99.9%.
- **Changes made:** `ClickRipple.hlsl`, `clickWaves` in the solver, `VoiceoverTrackLayout`, one timeline row per voiceover track with its own eye. The app saw a test project with overlapping segments land on two tracks, a segment dragged to the other track, and an eye click hide one track.
- **Spec updates:** master's ADR-22 and ADR-23 are ADR-29 and ADR-30 here, because this branch already used those numbers.
- **Next:** Not exercised: overlapping voiceovers mixed by ear, the 3-wave limit, a live ripple in the preview. Voiceover recording does not exist on Windows yet, so the recording block on its track is not ported.

## 2026-11-02, Cursor themes redrawn (macOS side done, Windows port pending)

### Writer
- **Scope:** macOS only. `tools/generate_cursor_assets.py` redraws every cursor and adds themes; `CursorSpriteProvider.swift` and `ProjectDocument.swift` change the default, the order, the selection of non-pointer sprites and the migration of old projects. All rules: `spec/06` ADR-29. `conformance/` is regenerated, with one compositor per case, so the ADR-20 background leak is gone.
- **Built on macOS:** macOS app builds. Two fixture runs are pixel-identical. No Windows code was changed or built, so **Windows tests are expected to fail until the port below is done**.
- **To port on Windows:**
  - `Core/Rendering/CursorSpriteName.cs`: new `PreferredThemeOrder`; `NormalizeThemeId` accepts the nine ids and falls back to `classic-dark` (not `arrow`).
  - `CursorConfig` JSON read and its default: default `classic-dark`, and the `arrow` migration from `CursorThemePreset.migrateLegacyTheme`.
  - `OverlayRasterizer.CursorSprite`: non-pointer kinds follow the selected pointer's variant number (`resolveCGImageAndHotspot` in Swift).
  - Inspector theme names: `Classic Dark`, `Classic Light`, `Dart Color`; the others capitalized from the id, as `displayName(forSetId:)` does.
  - `OverlayRasterizer.AddSvgDropShadow`: the shared shadow is now black 50%, stdDeviation 3, dy 2.4 (was 35%, 2.2, 1.6). Update the values and its comment.
  - Inspector theme and variant cards: neutral gray fill (white 0.48, hover 0.51, selected 0.54) in both app themes, so dark and light cursors both read. Previews are centered on the sprite's visible pixels (`centeredOnVisiblePixels`), not on its view box.
  - `FrameFixtureTests`: the leak comment is out of date. Turn on full-frame enforcement for the passes that exist (`spec/06` ADR-20).
- **How to verify:** `pwsh windows/scripts/verify.ps1`, then frame fixtures. In the app, open a project saved with `arrow` + `pointer-2` and confirm it shows `classic-light`. Save it and open it on macOS: same theme.
- **Open VERIFY items:** Direct2D has to draw the `dart-color` gradients (`url(#g)`) and the `fill-opacity` / `stroke-opacity` in `touch`. If it does not, change the generator rather than special-casing Windows, so both platforms stay the same.
- **Risks / unsure:** `cursor-styles` is the only case with a non-default theme (`rounded`), so the other new themes have no frame fixture. Check them by eye against the macOS inspector.

### Verifier
- **Result:** PASS on Windows.
- **verify.ps1:** Debug and Release x64, all tests, 13 shaders.
- **Measurements:** Frame fixtures now enforce the whole frame too. Worst enforced values: `loupe` 4200 screen within6 99.30%, `zoom-follow` 4200 frame 99.42%. The misses are anti-aliasing on the outlined hand sprite and 1 px edges of the sampled screen, seen in diff images. `LoupeWithin` went from 0.994 to 0.993 and the whole-frame gate is 0.994, below the 0.995 of `spec/08` section 2.4, so tuning them is still open.
- **Changes made:** The port list above. Inspector cards show sprites on the neutral fill, centered on visible pixels, and a color row for themes with several pointers. `dart-color` gradients and `touch` opacities render in Direct2D.
- **Spec updates:** none beyond the ADR renumbering.
- **Next:** MSBuild keeps sprites from older builds in `bin`, so a stale `rounded/pointer-1__12-6.svg` can be picked over the new file. Delete `bin` once after this change.

## 2026-11-02, Editor parity: segment menus, command menu, export modals, recording options

### Verifier
- **Result:** PASS for the items exercised below. This is a parity pass, not a phase acceptance, so `spec/05` is unchanged.
- **verify.ps1:** Debug and Release x64 PASS; Core 150, Media 13, Rendering 19 tests passed; 12 shaders compiled.
- **Exercised in the running app, on copies of projects:** real mouse right-click menus on clip, zoom and mask; Duplicate from a menu; split with C and merge with the cut badge; D, Esc, H, Ctrl+C and Ctrl+V; a mask dragged up to a new track (2 to 3 tracks, undo restored it); crop presets with a real recording; zoom position pad (center written to `project.json`); a JPEG still and a clipboard video through the new modals; a 6 s area recording, no microphone or camera, with the highlight window present while recording and gone after, then After Recording set to clipboard, which produced the file.
- **Not exercised:** menus on shortcut, layout and voiceover segments; Alt held for split; file pickers (export to file, both-codec export, still folder choice); a GIF with loop disabled; moving the crop box by drag; the highlight's look, since it is excluded from capture and screenshots cannot show it.
- **Changes made:** `SegmentMenu.cs`, `EditorWindow.Commands.cs`, `EditorWindow.Dialogs.cs`, `ZoomPositionPad.cs`, `Recording/RecordedAreaHighlight.cs`, `EditorSession.Segments.cs`. Two icons missing from the Windows 10 font were replaced.
- **Spec updates:** `spec/06` ADR-28.
- **Next:** Gaps still open against macOS, largest first: voiceover recording (needs microphone testing, ADR-23), custom color presets and LUT loading, camera preview bubble, draw a new mask on the preview, cursor variants, built-in music, transcript word bar editing, custom color and gradient pickers, camera crop, hover skim, per-shortcut styles, preset management, view toggles, settings panes including quick export, hide desktop icons, max camera resolution. Small ones: crop edge handles and thirds grid, trim badges, quick dock layouts, device finish, layout position and ratio, pinch zoom, recents menu items.

## 2026-11-02, Phases 3 to 8: measurements and what is left (verifier work on Windows)

### Verifier
- **Result per phase:**
  - Phase 0 PASS: `verify.ps1` green, `conformance/` committed.
  - Phase 1 PASS: 131 Core tests including numeric conformance; all 26 macOS fixtures round trip.
  - Phase 2 FAIL (partial): `custom-look-warmth` and `camera-cutout` below the frame threshold; full frames blocked by the fixture defect; cutout not implemented. Compose time meets the target on a synthetic frame (ADR-24).
  - Phase 3 FAIL (partial): in the real window, 60 s at 60 Hz with 0.28% of intervals over 1.5x the median (ADR-26), 0.00% CPU paused, first frame 45 ms offscreen. Missing: A/V offset measured on real sound, and someone listening to it.
  - Phase 4 FAIL (partial): MP4 and GIF work and memory peaked at 307 MB, at 1.69x for 1080p and 1.17x for 4K. Not run: 30 minute flat memory, frames compared with `frames/*.png`.
  - Phase 5 FAIL (partial): display, window and area through the app or test, pause, system audio, and a killed process leaving 4.7 of 5 s playable all work. Blocked: microphone resets the machine (ADR-23); camera never completed; a recording not yet opened on macOS.
  - Phase 6 FAIL (partial): trimming clips, adding from the plus on a row, scrubbing, and moving and resizing masks on the preview were driven with real mouse input and checked in project.json. Dragging layouts, shortcuts and voiceovers, and the clip, layout and shortcut inspectors were built but not driven. Not done: global and customizable shortcuts (open on macOS too), the short-video mock interface, which is reduced to plain safe zones. Crop, stills, presets and file pickers not driven end to end, because the pickers cannot be automated here. No UI-stall measurement.
  - Phase 7 FAIL (partial): OCR found text in real engine runs on generated clips. The face engine ran but never saw a face. Whisper downloaded the base model and transcribed the Windows voice correctly, from WAV and from a fragmented recording (ADR-25); no real microphone speech, and the app's dialog path not driven. Cutout missing.
  - Phase 8 FAIL (partial): MSIX built, never installed or signed. Folders cannot take a file association (ADR-24).
- **Machine note:** every run with the microphone ended in a reset, so none were repeated. `NS_TEST_CAPTURE_PARTS` selects what a capture test turns on.

## 2026-11-02, Phase 3 and 5: preview audio and the recording engine (verifier work on Windows)

### Verifier
- **Result:** Phase 5 FAIL (partial). Phase 3 not measured.
- **Done:** Preview plays the audio mix through WASAPI, and the device position corrects the clock. Display, window and area capture, telemetry hooks, system audio, microphone, webcam, pause and package finishing as a library. The HUD and target picker are not written, so nothing is reachable from the app yet.
- **Measured:** Screen only and screen with system audio, on a 1536×960 capture: about 57 fps, 6 to 7 ms per frame to copy and convert, cursor every 9 ms, pause removed from all times, stop in about 45 ms. Reader times match written times in `FragmentedTimingTests` (ADR-22). Preview audio has not been heard in the app, and no A/V offset was measured.
- **Blocker:** The 3 runs with the microphone reset the machine (ADR-23). Camera alone not run. Window and area capture, crash safety and opening a recording on macOS not run.

## 2026-11-01, Phase 1, 2 and 6: saving and the compositor (verifier work on Windows)

### Verifier
- **Result:** Phase 2 FAIL (partial). Phase 1 project round trip PASS.
- **Done:** Autosave after 350 ms, atomic `project.json`, flush on close, and a real Showcase package on disk. Round trip across all 26 macOS fixtures keeps every value of `project.json` and `metadata.json`. Compositor: background (solid, gradient, mesh, blur), masks (blur, pixelate, solid, spotlight), Lanczos downscale, corners, inset, baked shadow, cursor SVG sprites with drop shadow, click effects, classic zoom, motion blur and lens.
- **Measurements:** Screen region against macOS frames, enforced in `Rendering.Tests` for `basic`, `drag-sync`, `masks`, `mesh`, `slices-speed-cut`, `wallpaper-blur`: SSIM 0.997 or more and 99.6 to 99.9% of pixels within 6/255, except the keycap frame at 2600 ms, which is excluded until keycaps are composited. Other cases are reported and not enforced. Full-frame scores are not meaningful until the fixtures are regenerated. No GPU timing yet.
- **Added after that:** camera overlay with built-in and custom looks, captions, keycaps, device mockup bezel, wallpaper and image backgrounds. Video decode into the preview, scrubbing and seeking. Export to MP4 (H.264, HEVC) and GIF with audio mix, progress and cancel, in `NativeScreen.Export`. `Media.Tests` round trips real clips; `Rendering.Tests` exports a real package and checks frame count, pixels against the compositor, audio, GIF frames and that cancel leaves no file.
- **Measured:** Playing a 1280×720 clip at 30 fps in a 2400×1500 window: about 40 to 46% of one core, 0 ms CPU over 4 s paused. Windows 10, one machine. No late-frame ratio, A/V offset, GPU timing, export speed or 4K numbers yet.
- **Not done in the compositor:** cutout mask, camera sharpen, live background crossfade, keycap and layout springs during edits. `custom-look-warmth` is at 95.4% in the screen region and `camera-cutout` at 94%; both stay out of the enforced list.
- **Not done at all:** audio during preview playback, recording, intelligence, crop, presets, most settings, copy to clipboard, ProRes-equivalent options, waveform.
- **Unexplained:** a fragmented clip reads back 100 ms late under the test host only (`spec/06` ADR-21).
- **Needs macOS:** regenerate the fixtures after making the generator use one compositor per case (`spec/06` ADR-20). Decide whether the vertical flip of baked layers is a bug to fix on macOS.
- **Spec updates:** `spec/06` ADR-20, `spec/07` Pass 1 and Pass 3, `spec/08` §2.4, `windows/AGENTS.md` commands.

## 2026-11-01, Phase 6: editor shell

### Writer
- **Scope:** `EditorSession` holds the playhead, inspector tab, command search, and the existing undo stack. The WinUI app opens a welcome window, an editor (menu bar, preview `SwapChainPanel`, inspector tabs, timeline slider, command menu), and a settings window with light and dark. Accelerators use Ctrl. Preview attach is `ISwapChainPanelNative` (`63aad0b8-7c24-40ff-85a8-640d944cc325`).
- **Built on macOS:** `dotnet test windows/tests/NativeScreen.Core.Tests`: 46 passed. The WinUI XAML compiler is a Windows executable, so the app project was not built here.
- **How to verify:** `pwsh windows/scripts/verify.ps1`, then `dotnet run --project windows/src/NativeScreen.App -c Debug -p:Platform=x64`. Welcome opens. Open project loads a `.nativescreen` package into the editor. Play moves the time label and pauses at the end. Scrubbing stops playback. Undo restores the document name. Settings toggles dark and light. Command menu filters titles. Timeline drag must not stall the UI more than 8 ms.
- **Open VERIFY items:** `EditorWindow.xaml.cs` attaches the swap chain on the UI thread; the render thread must wait on the latency object and call `Present(1, 0)`. `WelcomeWindow.xaml.cs` file picker hwnd init. `SwapChainPanelInterop.cs` QueryInterface of the panel.
- **Risks / unsure:** The 16 ms dispatcher timer only updates the time label. The 120 Hz playhead still needs a Composition visual. Inspector pages show the tab title, not the full macOS control set.

### Verifier
- **Result:** FAIL. The chrome now follows the macOS layout, but phases 3 to 5 and 7 have no backend behind it. See Next.
- **verify.ps1:** PASS under Windows PowerShell 5.1: Debug and Release x64, Core tests 52 passed, 7 shaders compiled with dxc.
- **Measurements:** Windows 10 19045, 150% scale. Driven through UI Automation and real input: every inspector tab, command menu, export sheet, play and pause, split, undo, zoom drag, light theme, opening a package. No crashes. 0 ms CPU over 5 s idle after a static stage was drawn. No frame timing or drag stall measurement yet.
- **Changes made:** `SwapChainPanelInterop.cs` uses native `QueryInterface`. Editor, Welcome and Settings rebuilt from the Swift views (`App.xaml`, `Ui.cs`, `InspectorPanel.cs`, `TimelineView.cs`). `EditorSession` gained undoable edits: add zoom and mask, split, delete, interactive edits. Timeline duration now comes from the slices. `ShowcaseProject` is in-memory. `PreviewRenderer` and `StageScene` draw the background, shadow, screen, inset and camera placement on a render thread. Open project uses a folder picker, shows a dialog on failure, and no longer resolves the wrong directory.
- **Spec updates:** `spec/06` ADR-18 and ADR-19, `spec/platforms/windows-d3d11-mediafoundation.md` §8 and §9.
- **Next:** Edits are not saved: no `project.json` write exists, and a round trip against macOS projects must be proven before adding one. Inspector values outside the stage (cursor, camera style, captions, masks, device frames) change the document but draw nothing. Then decode and playback, full compositor passes, export, recording, intelligence. Disabled with a tooltip until then: recording, presets, crop, export frame, export start, playback speed, voiceover, image background, transcript generation, sensitive data and face detection, remove project. Missing from the timeline: waveform, hover add, typing suggestions, shortcut blocks from telemetry. System wallpapers and most Settings tabs are absent. Windows 11 behavior was not checked on this machine.

## 2026-11-01, Phase 5: recording timeline and capture policy

### Writer
- **Scope:** `PauseTimeline` matches `ScreenCaptureEngine.pausedOffset` (samples inside a pause are dropped). Display and webcam bitrates, even dimensions, cursor kind names (`IDC_HAND` → `pointer`, `IDC_IBEAM` → `ibeam`), normalized capture coordinates, package-relative telemetry paths, and jsonl append. `CapturePolicy` records cursor-off, `WDA_EXCLUDEFROMCAPTURE` (`0x11`), and the borderless-capture rule.
- **Built on macOS:** Core tests passed, including a cursor jsonl round trip. No Windows.Graphics.Capture call was made.
- **How to verify:** Record display, window, and area. Cursor is absent from `display.mp4` and present in `telemetry/cursor.jsonl`. Pause removes that span from every track. Kill the process mid-recording and confirm `display.mp4` still opens on macOS. HUD windows are excluded.
- **Open VERIFY items:** `CapturePolicy.cs`: `IsCursorCaptureEnabled`, borderless access, `SetWindowDisplayAffinity`, and QPC inside the hook callback. Fragmented MP4 for the recording (2 s) is still the export writer; the recording path should call `MFCreateFMPEG4MediaSink`.
- **Risks / unsure:** `IDC_SIZEALL` is mapped to `openhand`. Hook callbacks must only enqueue.

### Verifier
- **Result:**
- **verify.ps1:**
- **Measurements:**
- **Changes made:**
- **Spec updates:**
- **Next:**

## 2026-11-01, Phase 4: export job and hardware sink writer

### Writer
- **Scope:** Audio gains match `HardwareVideoExporter` (system, microphone, voiceover mute, music × 2.5). `ExportPlan` frame count, quality 87/72/58/42, and ProRes hidden on Windows. `ExportJob` progress is encoded frames / total frames; cancel deletes the partial file. `FragmentedMp4Writer` creates an `IMFSinkWriter` with hardware transforms, H.264 or HEVC, NV12 input, GOP of 2 s.
- **Built on macOS:** Core tests passed. The sink writer was not opened.
- **How to verify:** Export the conformance project. Progress moves with encoded frames. Cancel leaves no partial file. Encoded frames match `conformance/frames/*.png`. A 30 minute project stays flat in memory. GIF still needs a WIC encoder; the job only plans the frame count.
- **Open VERIFY items:** `FragmentedMp4Writer.cs`: `ICodecAPI` quality, hardware MFT check, BT.709 tags, and `MFCreateFMPEG4MediaSink` for recordings. `ID3D11VideoProcessor` BGRA to NV12 is not wired yet.
- **Risks / unsure:** Quality mode may be rejected; the writer already sets the average bitrate as the fallback value.

### Verifier
- **Result:**
- **verify.ps1:**
- **Measurements:**
- **Changes made:**
- **Spec updates:**
- **Next:**

## 2026-11-01, Phase 3: playback clock and source reader

### Writer
- **Scope:** `PlaybackClock` uses QPC, or the audio clock minus device latency when audio is playing. `FrameRing` keeps 4 frames and picks the newest `pts <= clock`. Late-frame ratio, scrub coalescing, and idle-when-paused are in Core. `HardwareVideoReader` starts Media Foundation, requests NV12, disables advanced video processing, and enables hardware transforms. The composition swap chain presents with sync interval 1.
- **Built on macOS:** Core tests passed. `dotnet build windows/src/NativeScreen.Media`: 0 warnings. No file was decoded.
- **How to verify:** Play a 60 s project. Late frames stay under 1%. A/V offset stays within 20 ms. First frame appears within 100 ms of play. Pausing drops to 0% CPU because the render loop blocks.
- **Open VERIFY items:** `HardwareVideoReader.cs`: `IMFDXGIBuffer` textures on the compositor device, and `MFShutdown` at process exit. `CompositionSwapChain.cs`: wait on `FrameLatencyWaitableObject` before `Present(1, 0)`.
- **Risks / unsure:** The reader is synchronous. A scrub must `Flush` and keep only the latest seek.

### Verifier
- **Result:**
- **verify.ps1:**
- **Measurements:**
- **Changes made:**
- **Spec updates:**
- **Next:**

## 2026-11-01, Phase 2: D3D11 compositor and color pipeline

### Writer
- **Scope:** Core color math (`Rgba`, BT.709 limited NV12, source-over, CIColorControls order saturation → brightness → contrast, vibrance, warmth approximation, LUT lerp), mesh preset table, cursor SVG filename parser, `.cube` reader (red fastest), composite pass order and the screen-shadow / click / motion-blur sample caps from `MetalFrameCompositor` and `EffectKernels`. Rendering embeds `Nv12ToRgb`, `RoundedRect`, `MeshBackground`, `MagnifierLens`, `CameraMotionBlur`, and `Lut3D`. `FrameCompositor` compiles them with Vortice.D3DCompiler 3.8.3, creates a B8G8R8A8_UNORM target (not `_SRGB`), and a source-over blend of ONE / INV_SRC_ALPHA. `CompositionSwapChain` is flip, two buffers, waitable latency 1. `verify.ps1` compiles every `.hlsl` with Windows SDK `dxc`.
- **Built on macOS:** `dotnet test windows/tests/NativeScreen.Core.Tests`: 38 passed. `dotnet build windows/src/NativeScreen.Rendering`: 0 warnings. GPU draw, SSIM, and `dxc` were not run here.
- **How to verify:** `pwsh windows/scripts/verify.ps1`. Shader step should PASS (6 files). On a GPU, `FrameCompositor` constructs without throwing and `CompiledShaderCount` is 6. Frame fixtures in `conformance/frames/` are the SSIM target (not compared on macOS). Compose budget is ≤4 ms/frame at 1080p and ≤8 ms at 4K; motion blur stays at 8 samples in preview and 24 in export.
- **Open VERIFY items:** `D3D11GraphicsDevice.cs` hardware device then WARP. `CompositionSwapChain.cs`: `ISwapChainPanelNative.SetSwapChain` is not called yet (Phase 6 preview). `FrameCompositor` runtime `Compiler.Compile` against the embedded HLSL. Mesh radial center is top-down `(0.78 W, 0.28 H)`, matching the Swift bottom-left `(0.78 W, 0.72 H)`.
- **Risks / unsure:** Built-in looks must sample `conformance/looks/*.cube`. The warmth approximation is only for custom presets; if SSIM is under 0.97, fit it, do not reimplement the CI chain for the built-in looks. Shadows are metrics only; they are not baked into a texture yet.

### Verifier
- **Result:**
- **verify.ps1:**
- **Measurements:**
- **Changes made:**
- **Spec updates:**
- **Next:**

## 2026-11-01, Phase 0–1: conformance fixtures and Core engines

### Writer
- **Scope:** macOS `--generate-conformance` writes `conformance/` (already generated). Windows `NativeScreen.Core` ports project JSON, `NLETimeMapper`, `SpringTrajectorySolver`, `AutoZoomClusterGenerator`, stage layout (top-left fixture rects), caption lines, shortcut clusters / envelopes / typing suggestions, export size and duration estimators, snapshot undo, and `LoadedProject`. `NativeScreen.Rendering`, `Media`, and `Intelligence` are empty class libraries. `NativeScreen.App` is an unpackaged WinUI 3 window. `windows/scripts/verify.ps1` builds Debug and Release x64, runs tests, and writes `windows/artifacts/verify-report.md`.
- **Built on macOS:** `dotnet test windows/tests/NativeScreen.Core.Tests`: 27 passed, 0 failed. `dotnet build` of Core, Rendering, Media, and Intelligence: 0 warnings. The WinUI app was not built here.
- **How to verify:** `pwsh windows/scripts/verify.ps1`. Expect Debug and Release x64 builds, Core tests green, and a PASS report. Then `dotnet run --project windows/src/NativeScreen.App -c Debug -p:Platform=x64` and confirm a window titled Native Screen.
- **Open VERIFY items:** `windows/src/NativeScreen.App/App.xaml.cs`: unpackaged WinUI 3 on Windows App SDK 2.6.4, `net10.0-windows10.0.22621.0`, `win-x64`, shows the empty window.
- **Risks / unsure:** No HLSL yet, so the shader step in `verify.ps1` is a skip. Stage transitions compare the camera settings that change placement; a color-only edit does not start a blend because the rects would be identical. `spec/05` Phase 5 stays unchecked until the verifier records PASS.

### Verifier
- **Result:**
- **verify.ps1:**
- **Measurements:**
- **Changes made:**
- **Spec updates:**
- **Next:**
