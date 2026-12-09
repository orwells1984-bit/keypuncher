using Keypuncher.Core;
using Keypuncher.Director;

namespace Keypuncher.Pictures;

/// <summary>Where the background fetching has got to, for the grown-ups' page.</summary>
/// <param name="Queued">Things waiting their turn.</param>
/// <param name="Fetching">The thing being fetched now, or null.</param>
/// <param name="Tried">Fetches finished since the toy started.</param>
/// <param name="Pictured">Of those, how many put a picture in play.</param>
/// <param name="Last">What the last finished fetch came to, as a line.</param>
public sealed record PictureJobsStatus(int Queued, string? Fetching, int Tried, int Pictured, string? Last);

/// <summary>
/// The toy's one background worker for pictures: real things are queued as the director picks them, and the
/// worker fetches each in turn on a low-priority thread, so play never waits on the network. Each thing is tried
/// once per run of the toy unless asked again; the wanted list remembers across runs. When a picture lands,
/// <see cref="Landed"/> is raised on the worker thread with the thing's name, and the caller marshals to the UI
/// thread before telling the renderer. Fetching can be switched off by the grown-ups: then things are still noted
/// as wanted, and fetched when it is on again.
/// </summary>
public sealed class PictureJobs : IDisposable
{
    private readonly PictureFolder _folder;
    private readonly IPictureFetcher _fetcher;
    private readonly Func<bool> _enabled;
    private readonly Action<string>? _note;
    private readonly Func<DateTime> _clock;
    private readonly Lock _lock = new();
    private readonly Queue<(string Name, RealCategory Category)> _queue = new();
    private readonly HashSet<string> _tried = [];
    private readonly SemaphoreSlim _signal = new(0);
    private readonly CancellationTokenSource _stop = new();
    private readonly Thread _worker;
    private string? _fetching;
    private int _finished, _pictured;
    private string? _last;

    /// <param name="enabled">Read before each fetch: the grown-ups' switch; always on when null.</param>
    /// <param name="note">Where lines about each fetch go, for the director log.</param>
    public PictureJobs(PictureFolder folder, IPictureFetcher fetcher, Func<bool>? enabled = null, Action<string>? note = null, Func<DateTime>? clock = null)
    {
        _folder = folder;
        _fetcher = fetcher;
        _enabled = enabled ?? (() => true);
        _note = note;
        _clock = clock ?? (() => DateTime.Now);
        _worker = new Thread(Run) { IsBackground = true, Name = "pictures", Priority = ThreadPriority.BelowNormal };
        _worker.Start();
    }

    /// <summary>Raised on the worker thread with the name of a thing whose picture has just landed.</summary>
    public event Action<string>? Landed;

    /// <summary>Raised on the worker thread with the name of a thing whose fetch has just finished, whatever it came
    /// to, so a page showing the pictures can refresh. Not raised for a fetch stopped because the toy is closing.</summary>
    public event Action<string>? Finished;

    public PictureJobsStatus Status
    {
        get { lock (_lock) return new PictureJobsStatus(_queue.Count, _fetching, _finished, _pictured, _last); }
    }

    /// <summary>Whether a fetch is running or waiting.</summary>
    public bool Busy
    {
        get { lock (_lock) return _fetching is not null || _queue.Count > 0; }
    }

    /// <summary>Whether a fetch for this thing is running or waiting its turn.</summary>
    public bool IsPending(string name)
    {
        var slug = Slugs.For(name);
        lock (_lock) return (_fetching is { } f && Slugs.For(f) == slug) || _queue.Any(q => Slugs.For(q.Name) == slug);
    }

    /// <summary>Asks for a picture of a thing. Nothing happens when it has one already and nobody asked for another,
    /// or when it was tried this run (unless <paramref name="again"/>). Returns whether it was queued.</summary>
    public bool Enqueue(string name, RealCategory category, bool categoryGuessed = false, bool again = false)
    {
        var slug = Slugs.For(name);
        WantedEntry? wanted;
        try
        {
            // A guess gives way to what is known: the kind a grown-up chose, or one the director said before. Every start
            // used to queue the world's things by guess and fetch a plastic straw and a safari jeep as animals.
            wanted = _folder.Wanted.Get(slug);
            if (categoryGuessed && (_folder.Cards.Get(slug)?.Category ?? (wanted is { CategoryGuessed: false } ? wanted.Category : (RealCategory?)null)) is { } known)
                (category, categoryGuessed) = (known, false);
            if (wanted is null)
            {
                if (_folder.HasPicture(slug) || _folder.IsHidden(slug)) return false;
                _folder.Wanted.Add(name, category, _clock(), categoryGuessed);
            }
            else if (!categoryGuessed)
                _folder.Wanted.Add(name, category, _clock());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The wanted list could not be written (the folder read-only, the file held): noted, never fatal to play.
            _note?.Invoke($"could not note {name} as wanted: {e.Message}");
            Log.Warn("pictures", $"could not note {name} as wanted", e);
            return false;
        }
        if (!again && wanted is { Reason: PictureChecks.OnlyRemains })
        {
            Log.Debug("pictures", $"{name} not queued: its photos show only its remains, so it waits to be drawn");
            return false;
        }
        if (!again && wanted is not null && Resting(wanted, _clock()))
        {
            Log.Debug("pictures", $"{name} not queued: tried {wanted.Tries} times ({wanted.Reason}), last on {wanted.LastTry:d MMM}; resting until {wanted.LastTry + RestFor:d MMM}");
            return false;
        }
        if (!_enabled())
        {
            Log.Debug("pictures", $"{name} not queued: fetching pictures is switched off");
            return false;
        }
        lock (_lock)
        {
            if (again) _tried.Remove(slug);
            if (_tried.Contains(slug) || _queue.Any(q => Slugs.For(q.Name) == slug) || _fetching == name) return false;
            _queue.Enqueue((name, category));
            Log.Debug("pictures", $"{name} queued as {category}{(categoryGuessed ? " (category guessed)" : "")}; {_queue.Count} waiting");
        }
        _signal.Release();
        return true;
    }

    /// <summary>How long a thing the photo sources keep failing is left alone before it is tried again.</summary>
    public static readonly TimeSpan RestFor = TimeSpan.FromDays(7);
    /// <summary>How many failed tries put a thing to rest.</summary>
    public const int RestAfterTries = 3;

    /// <summary>Whether a wanted thing is resting: it failed <see cref="RestAfterTries"/> times or more for a reason that
    /// is not the network or a missing cut-out model, and the last try was less than <see cref="RestFor"/> ago. Every
    /// start used to look up all 19 leftovers again (made-up names like "viking rose", and things whose every photo had
    /// been turned down), and none ever found a picture. A grown-up's Fetch wanted pictures now still tries them, and
    /// the console tool's <c>nightly</c> draws them with the image model.</summary>
    public static bool Resting(WantedEntry wanted, DateTime now) =>
        wanted.Tries >= RestAfterTries && wanted.Reason is not ("offline" or PhotoFetcher.ModelMissing)
        && wanted.LastTry is { } last && now - last < RestFor;

    /// <summary>Queues everything on the wanted list that has not been tried this run; returns how many.</summary>
    public int RetryWanted(bool again = false) =>
        _folder.Wanted.All().Count(w => Enqueue(w.Name, w.Category, w.CategoryGuessed, again));

    /// <summary>Waits until the queue is empty and nothing is being fetched, for tools and tests; the toy never waits.</summary>
    public bool WaitIdle(TimeSpan limit)
    {
        var until = DateTime.UtcNow + limit;
        while (Busy)
        {
            if (DateTime.UtcNow > until) return false;
            Thread.Sleep(10);
        }
        return true;
    }

    private void Run()
    {
        // Nothing may escape this thread: an exception here would end the whole toy.
        try { Work(); }
        catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException && _stop.IsCancellationRequested) { }
        catch (Exception e) { Log.Error("pictures", "the picture worker stopped; no more pictures are fetched this run", e); }
    }

    private void Work()
    {
        while (!_stop.IsCancellationRequested)
        {
            try { _signal.Wait(_stop.Token); }
            catch (OperationCanceledException)
            {
                Log.Debug("pictures", "the picture worker stopped: the toy is closing");
                return;
            }
            (string Name, RealCategory Category) job;
            lock (_lock)
            {
                if (!_queue.TryDequeue(out job)) continue;
                _fetching = job.Name;
            }
            var outcome = "skipped: fetching is switched off";
            var started = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                if (_enabled())
                {
                    lock (_lock) _tried.Add(Slugs.For(job.Name));
                    var result = _fetcher.FetchAsync(job.Name, job.Category, _stop.Token).GetAwaiter().GetResult();
                    outcome = result.ToString();
                    if (result == FetchOutcome.Pictured)
                    {
                        lock (_lock) _pictured++;
                        Landed?.Invoke(job.Name);
                    }
                }
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested)
            {
                Log.Debug("pictures", $"fetching {job.Name} was stopped: the toy is closing");
                return;
            }
            catch (Exception e)
            {
                outcome = $"failed: {e.Message}";
                _note?.Invoke($"picture of {job.Name} failed: {e}");
                Log.Error("pictures", $"picture of {job.Name} failed", e);
            }
            finally
            {
                lock (_lock)
                {
                    _fetching = null;
                    _finished++;
                    _last = $"{job.Name}: {outcome}";
                }
            }
            _note?.Invoke($"picture of {job.Name}: {outcome}");
            Log.Info("pictures", $"picture of {job.Name} ({job.Category}): {outcome} after {started.Elapsed.TotalSeconds:0.0} s");
            try { Finished?.Invoke(job.Name); }
            catch (Exception e) { Log.Warn("pictures", $"telling the page that {job.Name} finished failed", e); }
        }
    }

    /// <summary>Stops the worker; a fetch under way is cancelled and the queue dropped. The wanted list keeps the rest.
    /// Waits two seconds at most, and returns whether the worker stopped in that time: when it did not, a fetch that
    /// would not be cancelled is still running on it, and what it uses must be left to it.</summary>
    public bool Dispose()
    {
        _stop.Cancel();
        _signal.Release();
        var stopped = Thread.CurrentThread == _worker || _worker.Join(TimeSpan.FromSeconds(2));
        _stop.Dispose();
        _signal.Dispose();
        return stopped;
    }

    void IDisposable.Dispose() => Dispose();
}
