namespace Nilce.Core.Tasks;

public enum JobState { Queued, Running, Done, Failed, Cancelled }

/// <summary>A read-only snapshot of one job for display.</summary>
public sealed record JobRow(int Id, string Name, bool Heavy, JobState State, string Message, TimeSpan Elapsed)
{
    public bool Active => State is JobState.Queued or JobState.Running;
}

public sealed class Job
{
    private readonly object _gate = new();
    private readonly CancellationTokenSource _cts = new();
    private JobState _state = JobState.Queued;
    private string _message = "";
    private DateTime? _started, _finished;

    internal Job(int id, string name, bool heavy) { Id = id; Name = name; Heavy = heavy; Created = DateTime.UtcNow; }
    public int Id { get; }
    public string Name { get; }
    public bool Heavy { get; }
    public DateTime Created { get; }
    internal CancellationToken Token => _cts.Token;
    public void Cancel() => _cts.Cancel();

    public JobState State { get { lock (_gate) return _state; } }
    public string Message { get { lock (_gate) return _message; } }
    internal void Set(JobState s, string? msg = null)
    {
        lock (_gate)
        {
            _state = s;
            if (msg is not null) _message = msg;
            if (s == JobState.Running) _started = DateTime.UtcNow;
            if (s is JobState.Done or JobState.Failed or JobState.Cancelled) _finished = DateTime.UtcNow;
        }
    }
    internal void Note(string msg) { lock (_gate) _message = msg; }

    public JobRow Row()
    {
        lock (_gate)
        {
            var start = _started ?? Created;
            var end = _finished ?? DateTime.UtcNow;
            return new JobRow(Id, Name, Heavy, _state, _message, _state == JobState.Queued ? TimeSpan.Zero : end - start);
        }
    }
}

/// <summary>
/// Runs background jobs. Light jobs run at once, in parallel. Heavy jobs (disk, repair, deep scan, CPU benchmark) run one after
/// another, because two of them at the same time slow each other down and would distort the measurements. Every job can be cancelled.
/// </summary>
public sealed class TaskCenter
{
    public static TaskCenter Shared { get; } = new();

    private readonly SemaphoreSlim _heavy = new(1, 1);
    private readonly List<Job> _jobs = new();
    private readonly object _gate = new();
    private int _nextId;
    private string _heavyOwner = "";

    public event Action? Changed;

    public IReadOnlyList<JobRow> Snapshot()
    {
        lock (_gate) return _jobs.OrderByDescending(j => j.Id).Select(j => j.Row()).ToList();
    }

    public int ActiveCount { get { lock (_gate) return _jobs.Count(j => j.State is JobState.Queued or JobState.Running); } }

    public bool Cancel(int id)
    {
        lock (_gate)
        {
            var j = _jobs.FirstOrDefault(x => x.Id == id);
            if (j is null || j.State is not (JobState.Queued or JobState.Running)) return false;
            j.Cancel();
            return true;
        }
    }

    /// <summary>Runs <paramref name="work"/> and completes when it has finished (or failed, or was cancelled). Never throws for job errors.</summary>
    public async Task<Job> RunAsync(string name, bool heavy, Func<IProgress<string>, CancellationToken, Task<string>> work)
    {
        Job job;
        lock (_gate)
        {
            job = new Job(++_nextId, name, heavy);
            _jobs.Add(job);
            // keep the list short: drop the oldest finished jobs beyond 30
            foreach (var old in _jobs.Where(j => j.State is JobState.Done or JobState.Failed or JobState.Cancelled).OrderBy(j => j.Id).Take(Math.Max(0, _jobs.Count - 30)).ToList())
                _jobs.Remove(old);
        }
        Changed?.Invoke();
        bool holding = false;
        try
        {
            if (heavy)
            {
                string owner; lock (_gate) owner = _heavyOwner;
                if (owner.Length > 0) job.Note($"Waiting for \"{owner}\" to finish (heavy tasks run one at a time)");
                Changed?.Invoke();
                await _heavy.WaitAsync(job.Token);
                holding = true;
                lock (_gate) _heavyOwner = name;
            }
            job.Set(JobState.Running, "Running");
            Changed?.Invoke();
            string result = await work(new Reporter(job, this), job.Token);
            job.Set(job.Token.IsCancellationRequested ? JobState.Cancelled : JobState.Done, result);
        }
        catch (OperationCanceledException) { job.Set(JobState.Cancelled, "Cancelled"); }
        catch (Exception ex) { Log.Error("Task " + name, ex); job.Set(JobState.Failed, ex.Message); }
        finally
        {
            if (holding) { lock (_gate) _heavyOwner = ""; _heavy.Release(); }
            Changed?.Invoke();
        }
        return job;
    }

    private sealed class Reporter : IProgress<string>
    {
        private readonly Job _job; private readonly TaskCenter _owner;
        public Reporter(Job job, TaskCenter owner) { _job = job; _owner = owner; }
        public void Report(string value) { _job.Note(value); _owner.Changed?.Invoke(); }
    }
}
