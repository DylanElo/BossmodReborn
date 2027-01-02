namespace BossMod;

// World observations and their subscribers are not transactional. A failed
// callback may have already changed state. Never retry in the same generation.
// Queue ownership is synchronized; execution itself is on the framework thread.
internal sealed class WorldEventDispatch<T>
{
    internal sealed record Failure(string Scope, Exception Error, IReadOnlyList<T> AmbiguousAndUnattempted);
    private readonly object _gate = new();
    private List<T> _global = [];
    private readonly Dictionary<ulong, List<T>> _actors = [];
    private Failure? _failure;
    private bool _draining;
    private long _rejectedAfterFault;

    public Failure? FirstFailure { get { lock (_gate) return _failure; } }
    public long RejectedAfterFault { get { lock (_gate) return _rejectedAfterFault; } }

    public void EnqueueGlobal(T value)
    {
        lock (_gate)
        {
            if (_failure == null) _global.Add(value);
            else ++_rejectedAfterFault;
        }
    }

    public void EnqueueActor(ulong id, T value)
    {
        lock (_gate)
        {
            if (_failure != null) { ++_rejectedAfterFault; return; }
            if (!_actors.TryGetValue(id, out var list))
                _actors.Add(id, list = []);
            list.Add(value);
        }
    }

    private void EnsureCanDrain()
    {
        if (_failure != null)
            throw new InvalidOperationException("World observation generation is invalid", _failure.Error);
        if (_draining)
            throw new InvalidOperationException("Recursive world event dispatch is unsupported");
    }

    public void DispatchGlobal(Action<T> execute)
    {
        List<T> batch;
        lock (_gate)
        {
            EnsureCanDrain();
            if (_global.Count == 0) return;
            _draining = true;
            batch = _global;
            _global = [];
        }
        Dispatch(batch, "global", execute);
    }

    public void DispatchActor(ulong id, Action<T> execute)
    {
        List<T> batch;
        lock (_gate)
        {
            EnsureCanDrain();
            if (!_actors.TryGetValue(id, out var queued)) return;
            _draining = true;
            _actors.Remove(id);
            batch = queued;
        }
        Dispatch(batch, $"actor {id:X}", execute);
    }

    private void Dispatch(List<T> batch, string scope, Action<T> execute)
    {
        int committed = 0;
        try
        {
            for (; committed < batch.Count; ++committed)
                execute(batch[committed]);
        }
        catch (Exception e)
        {
            lock (_gate)
            {
                // Retain the ambiguous operation and untouched suffix, never
                // the conclusively completed prefix. Later arrivals remain
                // quarantined in their own queues, not appended to this batch.
                batch.RemoveRange(0, committed);
                _failure ??= new(scope, e, batch.AsReadOnly());
            }
            throw;
        }
        finally
        {
            lock (_gate) _draining = false;
        }
    }

    // A non-queued world update may also mutate then throw. It invalidates
    // the same generation; any untouched queued events stay quarantined.
    public void Invalidate(string scope, Exception error)
    {
        lock (_gate) _failure ??= new(scope, error, []);
    }

    // Preserve existing unknown-actor diagnostic/drop semantics. An event
    // appended after dispatch for a still-present actor belongs to next frame.
    public List<(ulong Id, int Count)> RemoveUnknownActors(Func<ulong, bool> isPresent)
    {
        lock (_gate)
        {
            if (_failure != null)
                throw new InvalidOperationException("World observation generation is invalid", _failure.Error);
            List<(ulong Id, int Count)> unknown = [];
            foreach (var (id, list) in _actors)
                if (!isPresent(id)) unknown.Add((id, list.Count));
            foreach (var (id, _) in unknown) _actors.Remove(id);
            return unknown;
        }
    }

    public (int Global, int Actor, int AmbiguousAndUnattempted) QuarantinedCounts
    {
        get
        {
            lock (_gate)
            {
                int actorCount = 0;
                foreach (var ops in _actors.Values)
                    actorCount += ops.Count;
                return (_global.Count, actorCount, _failure?.AmbiguousAndUnattempted.Count ?? 0);
            }
        }
    }
}
