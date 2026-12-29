using NativeScreen.Core;
using NativeScreen.Export;
using NativeScreen.Intelligence;

namespace NativeScreen.App;

/// <summary>
/// Hide sensitive data and Hide faces for one editor (spec/06 ADR-127). Loads what an earlier scan of the recording found, or
/// scans it once, and says what to cover. What was found belongs to the recording, not to the document: turning a switch off
/// and on, undo and redo do not scan again. UI thread.
/// </summary>
internal sealed class PrivateCovers(EditorSession session, string? video, string? file, Action<string> toast)
{
    // One scan at a time in the whole app: each decodes the video and keeps several cores busy.
    private static readonly SemaphoreSlim OneAtATime = new(1, 1);

    private PrivateRegions? regions;
    private Task? loading;
    private string? lastNeed;
    private Scan? textScan;
    private Scan? faceScan;
    private bool closed;

    private sealed class Scan(List<string> phrases)
    {
        public List<string> Phrases { get; } = phrases;
        public CancellationTokenSource Cancel { get; } = new();
        public Task Work { get; set; } = Task.CompletedTask;
        public double Progress { get; set; }

        /// <summary>What was found so far, shown until the scan is done.</summary>
        public List<PrivateRegion>? Partial { get; set; }
    }

    /// <summary>There is more or something else to cover.</summary>
    public event Action? CoverChanged;

    /// <summary>A scan moved on.</summary>
    public event Action? ProgressChanged;

    /// <summary>A scan started or ended.</summary>
    public event Action? ScanningChanged;

    /// <summary>0 to 1 while the recording is scanned for text, null otherwise.</summary>
    public double? TextProgress => textScan?.Progress;

    public double? FaceProgress => faceScan?.Progress;

    private BackgroundConfig Settings => session.Document.Background;

    /// <summary>What to cover right now. While a first scan runs, what it found so far.</summary>
    public PrivateCover? Cover => Settings.HideSensitiveData || Settings.HideFaces
        ? new PrivateCover(
            Settings.HideSensitiveData ? regions?.Text ?? textScan?.Partial : null,
            Settings.HideFaces ? regions?.Faces ?? faceScan?.Partial : null)
        : null;

    private bool HasText => regions?.Text is not null && regions.Phrases.SequenceEqual(Settings.SensitiveDataCustomPhrases);

    /// <summary>
    /// Call after every change of the document. Does something only when the switches or the phrases changed, so a scan that
    /// failed is not started again by every edit.
    /// </summary>
    public void Ensure()
    {
        var need = Settings.HideSensitiveData || Settings.HideFaces
            ? $"{Settings.HideSensitiveData}|{Settings.HideFaces}|{string.Join('\n', Settings.SensitiveDataCustomPhrases)}"
            : null;
        if (need == lastNeed)
        {
            return;
        }

        lastNeed = need;
        Start();
    }

    /// <summary>
    /// Everything that leaves the app waits for this, and fails rather than let a picture out with nothing covered.
    /// </summary>
    public Task<PrivateCover?> Wait()
    {
        var cover = WaitForScans();
        // An export can end before it gets to this. That is no crash to report.
        _ = cover.ContinueWith(task => task.Exception, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
        return cover;
    }

    private async Task<PrivateCover?> WaitForScans()
    {
        var (needsText, needsFaces) = (Settings.HideSensitiveData, Settings.HideFaces);
        if (video is null || !needsText && !needsFaces)
        {
            return null;
        }

        Start();
        while ((loading ?? (needsText ? textScan?.Work : null) ?? (needsFaces ? faceScan?.Work : null)) is { } work)
        {
            await work;
        }

        if (closed || needsText && !HasText || needsFaces && regions?.Faces is null)
        {
            throw new PrivateScanException();
        }

        return new PrivateCover(needsText ? regions?.Text : null, needsFaces ? regions?.Faces : null);
    }

    public void Close()
    {
        closed = true;
        textScan?.Cancel.Cancel();
        faceScan?.Cancel.Cancel();
    }

    private void Start()
    {
        if (closed || video is null || file is null || !Settings.HideSensitiveData && !Settings.HideFaces)
        {
            return;
        }

        if (regions is null)
        {
            loading ??= Load(video, file);
            return;
        }

        // A scan goes on when its switch is turned off, so turning it on again shows the result at once.
        if (Settings.HideSensitiveData)
        {
            ScanText(video, file);
        }

        if (Settings.HideFaces && regions.Faces is null && faceScan is null)
        {
            var scan = faceScan = new Scan([]);
            scan.Work = Run(scan, file, showsPartial: true, async progress => await PrivateScanner.FacesAsync(video, progress, scan.Cancel.Token), found =>
            {
                regions = regions! with { Faces = found };
                if (found.Count == 0)
                {
                    toast("No faces found");
                }
            });
        }
    }

    private void ScanText(string video, string file)
    {
        var phrases = Settings.SensitiveDataCustomPhrases.ToList();
        if (textScan is not null)
        {
            if (textScan.Phrases.SequenceEqual(phrases))
            {
                return;
            }

            // The phrases changed under a running scan. The earlier result covers the preview until the new one is done.
            textScan.Cancel.Cancel();
            textScan = null;
        }

        if (HasText)
        {
            return;
        }

        var scan = textScan = new Scan(phrases);
        scan.Work = Run(scan, file, showsPartial: regions!.Text is null, progress => PrivateScanner.TextAsync(video, phrases, progress, scan.Cancel.Token), found =>
        {
            regions = regions! with { Text = found, Phrases = phrases };
            if (found.Count == 0)
            {
                toast("No sensitive data found");
            }
        });
    }

    private async Task Load(string video, string file)
    {
        try
        {
            regions = await Task.Run(() =>
            {
                var bytes = new FileInfo(video).Length;
                return PrivateRegions.Load(file, bytes) ?? new PrivateRegions { VideoBytes = bytes };
            });
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            CrashLog.Note("private regions: no video");
        }

        loading = null;
        if (regions is not null && !closed)
        {
            CoverChanged?.Invoke();
            Start();
        }
    }

    // Never throws: a failed scan is a toast, and an export that waits for it sees that the result is missing.
    private async Task Run(Scan scan, string file, bool showsPartial, Func<PrivateScanner.Progress, Task<List<PrivateRegion>?>> work, Action<List<PrivateRegion>> done)
    {
        // Let the caller store the task first.
        await Task.Yield();
        bool IsCurrent() => !closed && (ReferenceEquals(textScan, scan) || ReferenceEquals(faceScan, scan));
        if (IsCurrent())
        {
            ScanningChanged?.Invoke();
        }

        // Created here, so that its reports arrive on the UI thread.
        var progress = new Progress<(double Fraction, List<PrivateRegion> Found)>(report =>
        {
            if (!IsCurrent())
            {
                return;
            }

            scan.Progress = report.Fraction;
            ProgressChanged?.Invoke();
            if (showsPartial)
            {
                scan.Partial = report.Found;
                CoverChanged?.Invoke();
            }
        });
        List<PrivateRegion>? found = null;
        var isFree = false;
        try
        {
            await OneAtATime.WaitAsync(scan.Cancel.Token);
            isFree = true;
            CrashLog.Note("private scan started");
            found = await work((fraction, partial) => ((IProgress<(double, List<PrivateRegion>)>)progress).Report((fraction, partial)));
            CrashLog.Note($"private scan done: {found?.Count ?? -1} regions");
            if (found is null && IsCurrent())
            {
                toast("Windows has no text recognition language installed");
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SharpGen.Runtime.SharpGenException or System.Runtime.InteropServices.COMException or Microsoft.ML.OnnxRuntime.OnnxRuntimeException)
        {
            CrashLog.Note("private scan failed: " + exception.GetType().Name);
            if (IsCurrent())
            {
                toast(Loc.F("Scan failed: %@", exception.Message));
            }
        }
        finally
        {
            if (isFree)
            {
                OneAtATime.Release();
            }
        }

        if (!IsCurrent())
        {
            return;
        }

        if (ReferenceEquals(textScan, scan))
        {
            textScan = null;
        }
        else
        {
            faceScan = null;
        }

        if (found is not null)
        {
            done(found);
            var saved = regions!;
            try
            {
                await Task.Run(() => saved.Save(file));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // It is found again next time.
                CrashLog.Note("private regions not saved: " + exception.GetType().Name);
            }
        }

        if (!closed)
        {
            CoverChanged?.Invoke();
            ScanningChanged?.Invoke();
        }
    }
}
