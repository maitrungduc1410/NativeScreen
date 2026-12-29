namespace NativeScreen.Core;

public enum InspectorTab
{
    Background,
    Cursor,
    CameraLayout,
    CameraStyle,
    Captions,
    Transcript,
    Audio,
    Shortcuts,
    Zoom,
    DeviceFrame,
    Masks
}

public static class InspectorCatalog
{
    public static IReadOnlyList<InspectorTab> Tabs { get; } = Enum.GetValues<InspectorTab>();

    public static string Title(InspectorTab tab) => tab switch
    {
        InspectorTab.Background => "General",
        InspectorTab.Cursor => "Cursor",
        InspectorTab.CameraLayout => "Camera Layout",
        InspectorTab.CameraStyle => "Camera Style",
        InspectorTab.Captions => "Captions",
        InspectorTab.Transcript => "Edit by transcript",
        InspectorTab.Audio => "Audio",
        InspectorTab.Shortcuts => "Keyboard Shortcuts",
        InspectorTab.Zoom => "Animations",
        InspectorTab.DeviceFrame => "Device Frame",
        InspectorTab.Masks => "Masks",
        _ => tab.ToString()
    };

    public static string? Accelerator(InspectorTab tab) => tab switch
    {
        InspectorTab.Background => "Ctrl+1",
        InspectorTab.Cursor => "Ctrl+2",
        InspectorTab.CameraLayout => "Ctrl+3",
        InspectorTab.CameraStyle => "Ctrl+4",
        InspectorTab.Captions => "Ctrl+5",
        InspectorTab.Transcript => "Ctrl+6",
        InspectorTab.Audio => "Ctrl+7",
        InspectorTab.Shortcuts => "Ctrl+8",
        InspectorTab.Zoom => "Ctrl+9",
        InspectorTab.DeviceFrame => "Ctrl+0",
        _ => null
    };
}

public sealed partial class EditorSession
{
    private const double CoalesceWindowMs = 700;

    /// <summary>From this length a solve takes long enough to be felt, so it leaves the UI thread (spec/06 ADR-66).</summary>
    private const double BackgroundSolveMinimumMs = 60_000;
    private readonly PlaybackClock clock;
    private string? coalesceKey;
    private long coalesceAt;
    private bool interactiveEditActive;
    private bool interactiveEditCommitted;
    private ProjectDocument? renderDocument;
    private PlaybackTrajectorySolver? trajectory;
    private string? trajectoryKey;
    private string? trajectoryCursorKey;
    private readonly object solveGate = new();
    private string? wantedTrajectoryKey;
    private (string Key, string CursorKey, ProjectDocument Document)? pendingSolve;
    private bool solving;
    private ProjectDocument? shortcutsDocument;
    private IReadOnlyList<ShortcutCluster> shortcuts = [];

    public EditorSession(ProjectDocument? document = null, double durationMs = 6000, PlaybackClock? clock = null)
    {
        var initial = document ?? new ProjectDocument();
        if (initial.Timeline.Slices.Count == 0)
        {
            initial.Timeline.Slices.Add(new ClipSlice { Id = NewId(), SourceStartMs = 0, SourceEndMs = durationMs });
        }

        // Selection and drags find blocks by id; generated zooms arrive without one.
        foreach (var zoom in initial.Timeline.Zooms.Where(zoom => zoom.Id.Length == 0))
        {
            zoom.Id = NewId();
        }

        VoiceoverTrackLayout.Normalize(initial.Timeline);
        initial.Captions.MigrateTranscriptToCaptionTracksIfNeeded();
        initial.Captions.RemoveEmptyCaptionTracks();
        History = new UndoStack(initial);
        SourceDurationMs = durationMs;
        Mapper = new NLETimeMapper(History.Current.Timeline.Slices);
        this.clock = clock ?? new PlaybackClock();
    }

    /// <summary>The document changed. True when the set of controls or timeline blocks may differ.</summary>
    public event Action<bool>? DocumentChanged;

    public event Action? SelectionChanged;

    /// <summary>A long recording's motion was solved again, on a background thread. The preview should draw with it.</summary>
    public event Action? TrajectorySolved;

    public UndoStack History { get; }
    public ProjectDocument Document => History.Current;
    public NLETimeMapper Mapper { get; private set; }
    public double SourceDurationMs { get; }
    public double DurationMs => Mapper.TotalTimelineDurationMs;

    /// <summary>The duration at the start of a timeline drag. Resizing a clip changes the real one, and the ruler must hold still until the drop.</summary>
    public double? FrozenPlaybackDurationMs { get; private set; }

    /// <summary>The duration the timeline's width stands for.</summary>
    public double TimelineScaleDurationMs => Math.Max(1000, FrozenPlaybackDurationMs ?? DurationMs);
    public double PlayheadTimelineMs { get; private set; }
    public bool IsPlaying => clock.IsRunning;
    public InspectorTab SelectedTab { get; private set; } = InspectorTab.Background;
    public string? SelectedSliceId { get; private set; }
    public string? SelectedZoomId { get; private set; }
    public string? SelectedMaskId { get; private set; }
    public string? SelectedVoiceoverId { get; private set; }
    public string? SelectedLayoutId { get; private set; }
    public string? SelectedShortcutId { get; private set; }
    public bool IsSplitModeActive { get; set; }

    public ClipSlice? SelectedSlice => Document.Timeline.Slices.Find(slice => slice.Id == SelectedSliceId);

    public CameraLayoutSegment? SelectedLayout => Document.Timeline.CameraLayouts.Find(layout => layout.Id == SelectedLayoutId);

    public ShortcutCluster? SelectedShortcut => SelectedShortcutId is null ? null : Shortcuts().FirstOrDefault(cluster => cluster.Id == SelectedShortcutId);

    public ZoomBlock? SelectedZoom =>Document.Timeline.Zooms.Find(zoom => zoom.Id == SelectedZoomId);

    public MaskItem? SelectedMask
    {
        get
        {
            foreach (var track in Document.Timeline.MaskTracks)
            {
                var hit = track.Items.Find(item => item.Id == SelectedMaskId);
                if (hit is not null)
                {
                    return hit;
                }
            }

            return null;
        }
    }

    public double SourceAtPlayhead => Mapper.SourceTime(PlayheadTimelineMs).SourceMs;

    /// <summary>Telemetry the trajectory is solved from. Empty for a project with no recording.</summary>
    public IReadOnlyList<CursorSampleEvent> CursorEvents { get; init; } = [];

    public IReadOnlyList<ClickEvent> ClickEvents { get; init; } = [];

    public IReadOnlyList<KeyStrokeEvent> KeyEvents { get; init; } = [];

    /// <summary>The capture size in points (cursor tolerances and shake are measured in points, spec/06 ADR-87).</summary>
    public MotionPointSize PointSize { get; init; } = MotionPointSize.Reference;

    public KeycapStyle KeycapStyle { get; init; }

    public bool HasRecordedCamera { get; init; }

    /// <summary>A camera-only recording (spec/06 ADR-77): the camera is the main picture.</summary>
    public bool IsCameraOnly { get; init; }

    /// <summary>Hover highlights read from the screen video (spec/06 ADR-108), in source ms; empty until scanned or loaded.</summary>
    public IReadOnlyList<double> HoverChangeTimesMs { get; private set; } = [];

    /// <summary>Takes the scanned highlights and solves the cursor again around them. UI thread.</summary>
    public void SetHoverChanges(IReadOnlyList<double> times)
    {
        if (times.SequenceEqual(HoverChangeTimesMs))
        {
            return;
        }

        HoverChangeTimesMs = times;
        renderDocument = null;
    }

    /// <summary>The face track once loaded or scanned; camera-only framing and zoom follow it.</summary>
    public FaceTrack? FaceTrack { get; set; }

    public bool HasMicrophoneTrack { get; init; }

    public bool HasRecordedMicrophone => HasMicrophoneTrack || Document.Captions.Segments.Count > 0;

    /// <summary>Whether a sidebar tab can be opened, and the reason shown on it when it cannot.</summary>
    public (bool CanApply, string? DisabledTooltip) TabAvailability(InspectorTab tab)
    {
        switch (tab)
        {
            case InspectorTab.Cursor:
                return CursorEvents.Count > 0 ? (true, null) : (false, "There is no mouse cursor recorded");
            case InspectorTab.CameraLayout when IsCameraOnly:
            case InspectorTab.CameraStyle when IsCameraOnly:
                return (true, null);
            case InspectorTab.DeviceFrame when IsCameraOnly:
                return (false, "Device frames are for screen recordings");
            case InspectorTab.CameraLayout:
                return HasRecordedCamera ? (true, null) : (false, "No camera recorded");
            case InspectorTab.CameraStyle:
                if (!HasRecordedCamera)
                {
                    return (false, "No camera recorded");
                }

                return Document.Camera.Enabled ? (true, null) : (false, "Camera is hidden (see Camera Layout)");
            case InspectorTab.Captions:
                return (true, null);
            case InspectorTab.Transcript:
                return HasRecordedMicrophone ? (true, null) : (false, "No microphone recorded");
            case InspectorTab.Shortcuts:
                var hasShortcuts = KeyEvents.Count > 0 || Document.Captions.CustomShortcuts.Count > 0 || Document.Captions.ShortcutTracks.Count > 0;
                return hasShortcuts ? (true, null) : (false, "No keyboard shortcuts during recording");
            default:
                return (true, null);
        }
    }

    /// <summary>Shortcut clusters of the current document, rebuilt only after an edit.</summary>
    public IReadOnlyList<ShortcutCluster> Shortcuts()
    {
        var (document, _) = RenderSnapshot();
        if (!ReferenceEquals(shortcutsDocument, document))
        {
            shortcutsDocument = document;
            var detected = ShortcutEngine.Detect(document, KeyEvents);
            shortcuts = KeycapStyle == KeycapStyle.Windows ? WindowsKeycaps.Apply(detected) : detected;
        }

        return shortcuts;
    }

    /// <summary>A frozen copy for the render thread, rebuilt only after an edit. On a long recording the motion can lag an edit by one solve.</summary>
    public (ProjectDocument Document, PlaybackTrajectorySolver Trajectory) RenderSnapshot()
    {
        if (renderDocument is null)
        {
            renderDocument = ProjectJson.Clone(Document);
            RequestTrajectory(renderDocument);
        }

        lock (solveGate)
        {
            return (renderDocument, trajectory!);
        }
    }

    // Everything the solver reads from the document, and nothing else. Motion runs on edited time, so slices and the crop count
    // too (ADR-86); a change that leaves cursor and slices alone keeps the solved cursor. Hover highlights count for the cursor.
    private void RequestTrajectory(ProjectDocument document)
    {
        var cursorKey = ProjectJson.Serialize(new object[] { document.Cursor, document.Timeline.Slices, HoverChangeTimesMs });
        var key = cursorKey + ProjectJson.Serialize(new object[] { document.Motion, document.Timeline.Zooms, document.Timeline.IsZoomTrackHidden, document.Canvas.CropRect01 });
        lock (solveGate)
        {
            wantedTrajectoryKey = key;
            pendingSolve = null;
            if (trajectory is not null && key == trajectoryKey)
            {
                return;
            }

            if (trajectory is not null && SourceDurationMs >= BackgroundSolveMinimumMs)
            {
                pendingSolve = (key, cursorKey, document);
                if (!solving)
                {
                    solving = true;
                    _ = Task.Run(SolvePending);
                }

                return;
            }
        }

        var solved = Solve(document, cursorKey);
        lock (solveGate)
        {
            trajectory = solved;
            trajectoryKey = key;
            trajectoryCursorKey = cursorKey;
        }
    }

    private PlaybackTrajectorySolver Solve(ProjectDocument document, string cursorKey)
    {
        PlaybackTrajectorySolver? reusable;
        lock (solveGate)
        {
            reusable = trajectory is not null && trajectoryCursorKey == cursorKey ? trajectory : null;
        }

        return new PlaybackTrajectorySolver(SourceDurationMs, CursorEvents, ClickEvents, document, PointSize, reusable, HoverChangeTimesMs);
    }

    // One worker that always takes the newest edit, so a drag never queues solves behind itself.
    private void SolvePending()
    {
        while (true)
        {
            (string Key, string CursorKey, ProjectDocument Document) job;
            lock (solveGate)
            {
                if (pendingSolve is not { } next)
                {
                    solving = false;
                    return;
                }

                job = next;
                pendingSolve = null;
            }

            var solved = Solve(job.Document, job.CursorKey);
            var current = false;
            lock (solveGate)
            {
                if (job.Key == wantedTrajectoryKey)
                {
                    trajectory = solved;
                    trajectoryKey = job.Key;
                    trajectoryCursorKey = job.CursorKey;
                    current = true;
                }
            }

            if (current)
            {
                TrajectorySolved?.Invoke();
            }
        }
    }

    public void TogglePlayback()
    {
        if (clock.IsRunning)
        {
            PlayheadTimelineMs = Math.Clamp(clock.PositionMs, 0, DurationMs);
            clock.Pause();
            return;
        }

        if (PlayheadTimelineMs >= DurationMs)
        {
            PlayheadTimelineMs = 0;
        }

        clock.PrimeAndStart(PlayheadTimelineMs);
    }

    /// <summary>Source time now, for the render thread. Holds its own mapper, since an edit replaces the session's.</summary>
    /// <summary>While playing, the edited time for the render thread to read each frame (motion is solved on edited time, ADR-86).</summary>
    public Func<double>? LiveTimelineClock()
    {
        if (!clock.IsRunning)
        {
            return null;
        }

        var duration = DurationMs;
        return () => Math.Clamp(clock.PositionMs, 0, duration);
    }

    public void SyncToAudio(double audioTimelineMs) => clock.SyncToAudio(audioTimelineMs);

    public void SamplePlayhead()
    {
        if (!clock.IsRunning)
        {
            return;
        }

        PlayheadTimelineMs = Math.Clamp(clock.PositionMs, 0, DurationMs);
        if (PlayheadTimelineMs >= DurationMs)
        {
            clock.Pause();
        }
    }

    public void Scrub(double timelineMs)
    {
        if (clock.IsRunning)
        {
            clock.Pause();
        }

        PlayheadTimelineMs = Math.Clamp(timelineMs, 0, DurationMs);
    }

    public void SelectTab(InspectorTab tab)
    {
        ClearSelectionState();
        SelectedTab = tab;
        SelectionChanged?.Invoke();
    }

    public void Rename(string name) => Mutate(document => document.Name = name);

    /// <summary>Applies one edit as an undo step. Repeated edits with the same key (a slider drag) share one step.</summary>
    public void Mutate(Action<ProjectDocument> change, string? interactiveKey = null, bool structural = true)
    {
        var now = Environment.TickCount64;
        var coalesced = interactiveKey is not null && interactiveKey == coalesceKey && now - coalesceAt < CoalesceWindowMs;
        var hadCaptionTracks = History.Current.Captions.CaptionTracks.Count > 0;
        var crop = CropValues(History.Current);
        if (coalesced || interactiveEditCommitted)
        {
            change(History.Current);
            SnapChangedCrop(History.Current, crop);
        }
        else
        {
            interactiveEditCommitted = interactiveEditActive;
            var next = ProjectJson.Clone(History.Current);
            change(next);
            SnapChangedCrop(next, crop);
            History.Commit(next);
        }

        coalesceKey = interactiveKey;
        coalesceAt = now;
        renderDocument = null;
        NormalizeMaskTracks();
        NormalizeAnnotationTracks();
        NormalizeCaptionTracks(hadCaptionTracks);
        Mapper = new NLETimeMapper(History.Current.Timeline.Slices);
        PlayheadTimelineMs = Math.Clamp(PlayheadTimelineMs, 0, DurationMs);
        DocumentChanged?.Invoke(structural);
    }

    /// <summary>
    /// The next edit opens its own undo step, even when it comes within the window that merges slider ticks. Agent calls can
    /// arrive that fast, and each one must undo on its own (spec/06 ADR-52).
    /// </summary>
    public void StartNewUndoStep()
    {
        coalesceKey = null;
        interactiveEditCommitted = false;
    }

    /// <summary>Replaces the whole document as one undo step: a merge patch that was already read back and validated.</summary>
    public void ReplaceDocument(ProjectDocument replacement)
    {
        StartNewUndoStep();
        Mutate(document =>
        {
            foreach (var property in typeof(ProjectDocument).GetProperties())
            {
                if (property.CanRead && property.CanWrite)
                {
                    property.SetValue(document, property.GetValue(replacement));
                }
            }
        });
    }

    /// <summary>Every edit until EndInteractiveEdit (a timeline drag) becomes a single undo step.</summary>
    public void BeginInteractiveEdit()
    {
        FrozenPlaybackDurationMs ??= DurationMs;
        interactiveEditActive = true;
        interactiveEditCommitted = false;
    }

    public void EndInteractiveEdit()
    {
        FrozenPlaybackDurationMs = null;
        interactiveEditActive = false;
        interactiveEditCommitted = false;
    }

    /// <summary>An export is running, started here or by an agent. The project stays as it is until it ends (spec/06 ADR-65).</summary>
    public bool IsExportRunning { get; private set; }

    public void BeginExport() => IsExportRunning = true;

    public void EndExport() => IsExportRunning = false;

    public void Undo()
    {
        if (IsExportRunning)
        {
            return;
        }

        History.Undo();
        AfterHistoryMove();
    }

    public void Redo()
    {
        if (IsExportRunning)
        {
            return;
        }

        History.Redo();
        AfterHistoryMove();
    }

    public void SelectSlice(string? id)
    {
        ClearSelectionState();
        SelectedSliceId = id;
        SelectionChanged?.Invoke();
    }

    public void SelectZoom(string? id)
    {
        ClearSelectionState();
        SelectedZoomId = id;
        SelectionChanged?.Invoke();
    }

    public void SelectMask(string? id)
    {
        ClearSelectionState();
        SelectedMaskId = id;
        SelectedTab = id is null ? SelectedTab : InspectorTab.Masks;
        SelectionChanged?.Invoke();
    }

    public void SelectVoiceover(string? id)
    {
        ClearSelectionState();
        SelectedVoiceoverId = id;
        SelectedTab = id is null ? SelectedTab : InspectorTab.Audio;
        SelectionChanged?.Invoke();
    }

    public void SelectLayout(string? id)
    {
        ClearSelectionState();
        SelectedLayoutId = id;
        SelectedTab = id is null ? SelectedTab : InspectorTab.CameraLayout;
        SelectionChanged?.Invoke();
    }

    public void SelectShortcut(string? id)
    {
        ClearSelectionState();
        SelectedShortcutId = id;
        SelectedTab = id is null ? SelectedTab : InspectorTab.Shortcuts;
        SelectionChanged?.Invoke();
    }

    public void AddCameraLayoutAtPlayhead(CameraTimelineLayoutType type)
    {
        string? id = null;
        var at = SourceAtPlayhead;
        Mutate(document => id = TimelineEdits.AddCameraLayout(document, at, SourceDurationMs, type));
        if (id is not null)
        {
            SelectLayout(id);
        }
    }

    public void AddCustomShortcut(string? trackId, double sourceMs, double? endMs = null)
    {
        string? id = null;
        var clusters = Shortcuts();
        Mutate(document => id = TimelineEdits.AddCustomShortcut(document, clusters, trackId, sourceMs, SourceDurationMs, endMs));
        if (id is not null)
        {
            SelectShortcut(id);
        }
    }

    public void ClearSelection()    {
        ClearSelectionState();
        SelectionChanged?.Invoke();
    }

    public void AddZoomAtPlayhead(ZoomPresentation presentation) => AddZoomAt(presentation, SourceAtPlayhead);

    /// <summary>What the timeline's ghost block adds: follows the cursor, starting from where it is mid-range, when one was recorded.</summary>
    public void AddZoomInRange(double startMs, double endMs)
    {
        if (endMs - startMs < 350)
        {
            return;
        }

        var hasCursor = CursorEvents.Count > 0;
        var center = hasCursor ? RenderSnapshot().Trajectory.EvaluateAtSource((startMs + endMs) * 0.5).Cursor.Position01 : Point01.Center;
        var created = new ZoomBlock
        {
            Id = NewId(),
            SourceStartMs = startMs,
            SourceEndMs = endMs,
            Scale = 1.8,
            Mode = hasCursor ? ZoomMode.FollowCursor : ZoomMode.Manual,
            Presentation = ZoomPresentation.Screen,
            ManualCenter01 = new Point01(center.X, center.Y),
            Loupe = new LoupeConfig { Radius01 = 0.35, BevelRatio = 0.25, ChromaticAberration = 0.65 }
        };
        Mutate(document =>
        {
            document.Timeline.IsZoomTrackHidden = false;
            document.Timeline.Zooms.Add(created);
            document.Timeline.Zooms.Sort((a, b) => a.SourceStartMs.CompareTo(b.SourceStartMs));
        });
        SelectZoom(created.Id);
    }

    /// <summary>A new mask on a track takes after the last one there, then the last one anywhere.</summary>
    public void AddMaskInRange(string trackId, double startMs, double endMs)
    {
        if (endMs - startMs < 300)
        {
            return;
        }

        var tracks = Document.Timeline.MaskTracks;
        var reference = tracks.Find(track => track.Id == trackId)?.Items.LastOrDefault() ?? tracks.FirstOrDefault()?.Items.LastOrDefault();
        var type = reference?.Type ?? MaskType.Blur;
        var created = new MaskItem
        {
            Id = NewId(),
            SourceStartMs = startMs,
            SourceEndMs = endMs,
            Type = type,
            Style = reference?.Style ?? MaskStyle.Gaussian,
            Intensity = reference?.Intensity ?? (type == MaskType.Spotlight ? 50 : 36),
            CornerRadius = reference?.CornerRadius ?? 12,
            Keyframes = [new MaskKeyframe { SourceMs = startMs, Rect01 = new Rect01(0.36, 0.43, 0.28, 0.14) }]
        };
        Mutate(document =>
        {
            if (document.Timeline.MaskTracks.Find(track => track.Id == trackId) is { } target)
            {
                target.IsHidden = false;
                target.Items.Add(created);
                target.Items.Sort((a, b) => a.SourceStartMs.CompareTo(b.SourceStartMs));
            }
        });
        SelectMask(created.Id);
    }

    public void AddCameraLayoutInRange(CameraTimelineLayoutType type, double startMs, double endMs)
    {
        if (endMs - startMs < 350)
        {
            return;
        }

        string? id = null;
        Mutate(document => id = TimelineEdits.AddCameraLayoutInRange(document, startMs, endMs, type));
        if (id is not null)
        {
            SelectLayout(id);
        }
    }

    public void AddZoomAt(ZoomPresentation presentation, double source)
    {
        var sorted = Document.Timeline.Zooms.OrderBy(zoom => zoom.SourceStartMs).ToList();
        var containing = sorted.Find(zoom => source >= zoom.SourceStartMs && source <= zoom.SourceEndMs);
        if (containing is not null)
        {
            if (containing.Presentation != presentation)
            {
                var id = containing.Id;
                Mutate(document => document.Timeline.Zooms.First(zoom => zoom.Id == id).Presentation = presentation);
            }

            SelectZoom(containing.Id);
            return;
        }

        var availableStart = sorted.LastOrDefault(zoom => zoom.SourceEndMs <= source)?.SourceEndMs ?? 0;
        var availableEnd = sorted.FirstOrDefault(zoom => zoom.SourceStartMs >= source)?.SourceStartMs ?? SourceDurationMs;
        if (availableEnd - availableStart < 400)
        {
            return;
        }

        var duration = Math.Min(3200, availableEnd - availableStart);
        var start = Math.Max(availableStart, Math.Min(availableEnd - duration, source));
        var created = new ZoomBlock
        {
            Id = NewId(),
            SourceStartMs = start,
            SourceEndMs = Math.Min(availableEnd, start + duration),
            Scale = presentation == ZoomPresentation.Loupe ? 2.0 : 1.8,
            Mode = ZoomMode.Manual,
            Presentation = presentation,
            Loupe = new LoupeConfig { Radius01 = 0.35, BevelRatio = 0.25, ChromaticAberration = 0.65 }
        };
        Mutate(document =>
        {
            document.Timeline.IsZoomTrackHidden = false;
            document.Timeline.Zooms.Add(created);
            document.Timeline.Zooms.Sort((a, b) => a.SourceStartMs.CompareTo(b.SourceStartMs));
        });
        SelectZoom(created.Id);
    }

    public void AddMaskAtPlayhead(MaskType type) => AddMaskAt(type, SourceAtPlayhead);

    public void AddMaskAt(MaskType type, double start)
    {
        var end = Math.Min(SourceDurationMs, start + 3000);
        if (end - start < 200)
        {
            return;
        }

        var created = new MaskItem
        {
            Id = NewId(),
            SourceStartMs = start,
            SourceEndMs = end,
            Type = type,
            Style = type == MaskType.Spotlight ? MaskStyle.Dim : MaskStyle.Gaussian,
            Intensity = type == MaskType.Spotlight ? 50 : 36,
            Keyframes = [new MaskKeyframe { SourceMs = start }]
        };
        InsertMaskOnFreeTrack(created);
    }

    /// <summary>Returns false when the time is within 100 ms of a slice edge.</summary>
    public bool SplitSlice(double timelineMs)
    {
        for (var index = 0; index < Mapper.MappedSlices.Count; index++)
        {
            var mapped = Mapper.MappedSlices[index];
            if (timelineMs <= mapped.TimelineStartMs + 100 || timelineMs >= mapped.TimelineEndMs - 100)
            {
                continue;
            }

            var splitSource = mapped.Slice.SourceStartMs + (timelineMs - mapped.TimelineStartMs) * mapped.Slice.Speed;
            var position = index;
            var secondId = NewId();
            Mutate(document =>
            {
                var original = document.Timeline.Slices[position];
                var second = ProjectJson.Clone(original);
                second.Id = secondId;
                second.SourceStartMs = splitSource;
                original.SourceEndMs = splitSource;
                original.Id = NewId();
                document.Timeline.Slices.Insert(position + 1, second);
            });
            Scrub(timelineMs);
            SelectSlice(secondId);
            return true;
        }

        return false;
    }

    public void DeleteSelected()
    {
        if (SelectedCaptionId is { } captionId)
        {
            DeleteCaption(captionId);
        }
        else if (SelectedVoiceoverId is { } voiceoverId)
        {
            DeleteVoiceover(voiceoverId);
            SelectVoiceover(null);
        }
        else if (SelectedZoomId is { } zoomId)
        {
            Mutate(document => document.Timeline.Zooms.RemoveAll(zoom => zoom.Id == zoomId));
        }
        else if (SelectedAnnotationId is { } annotationId)
        {
            DeleteAnnotation(annotationId);
        }
        else if (SelectedMaskId is { } maskId)
        {
            Mutate(document =>
            {
                foreach (var track in document.Timeline.MaskTracks)
                {
                    track.Items.RemoveAll(item => item.Id == maskId);
                }
            });
        }
        else if (SelectedLayoutId is { } layoutId)
        {
            Mutate(document => document.Timeline.CameraLayouts.RemoveAll(layout => layout.Id == layoutId));
        }
        else if (SelectedShortcut is { } cluster)
        {
            var clusters = Shortcuts();
            Mutate(document => TimelineEdits.DeleteShortcut(document, cluster, clusters));
        }
        else if (SelectedSliceId is { } sliceId && Document.Timeline.Slices.Count > 1)        {
            Mutate(document => document.Timeline.Slices.RemoveAll(slice => slice.Id == sliceId));
        }
        else
        {
            return;
        }

        ClearSelection();
    }

    public static string NewId() => Guid.NewGuid().ToString().ToUpperInvariant();

    private void AfterHistoryMove()
    {
        coalesceKey = null;
        renderDocument = null;
        Mapper = new NLETimeMapper(History.Current.Timeline.Slices);
        PlayheadTimelineMs = Math.Clamp(PlayheadTimelineMs, 0, DurationMs);
        if (SelectedZoom is null)
        {
            SelectedZoomId = null;
        }

        if (SelectedMask is null)
        {
            SelectedMaskId = null;
        }

        if (SelectedAnnotationId is { } annotationId && Annotation(annotationId) is null)
        {
            SelectedAnnotationId = null;
        }

        if (SelectedLayout is null)
        {
            SelectedLayoutId = null;
        }

        if (SelectedSlice is null)
        {
            SelectedSliceId = null;
        }

        if (SelectedShortcut is null)
        {
            SelectedShortcutId = null;
        }

        DocumentChanged?.Invoke(true);
    }

    private static (double, double, double, double) CropValues(ProjectDocument document)
    {
        var crop = document.Canvas.CropRect01;
        return (crop.X, crop.Y, crop.Width, crop.Height);
    }

    private void SnapChangedCrop(ProjectDocument document, (double, double, double, double) before)
    {
        if (CropValues(document) != before)
        {
            SnapCrop(document);
        }
    }

    // Also runs when a project opens: crops saved before ADR-132 can end between two pixels. Never without the real source size.
    private void SnapCrop(ProjectDocument document)
    {
        if (sourceWidth is { } width && sourceHeight is { } height)
        {
            document.Canvas.CropRect01 = document.Canvas.CropRect01.SnappedToPixels(width, height);
        }
    }

    private void NormalizeMaskTracks()
    {
        var tracks = History.Current.Timeline.MaskTracks;
        tracks.RemoveAll(track => track.Items.Count == 0);
        for (var index = 0; index < tracks.Count; index++)
        {
            tracks[index].Name = index == 0 ? "Masks" : $"Masks {index + 1}";
        }
    }

    private void NormalizeCaptionTracks(bool hadTracks)
    {
        var captions = History.Current.Captions;
        captions.RemoveEmptyCaptionTracks();
        if (hadTracks && captions.CaptionTracks.Count == 0)
        {
            // Words without tracks read as a project saved before tracks existed: the next load would bring the deleted captions back.
            captions.Segments.Clear();
        }
    }

    private void ClearSelectionState()
    {
        SelectedCaptionId = null;
        SelectedSliceId = null;
        SelectedZoomId = null;
        SelectedMaskId = null;
        SelectedLayoutId = null;
        SelectedShortcutId = null;
        SelectedVoiceoverId = null;
        SelectedAnnotationId = null;
    }
}
