namespace BossMod.AI;

// Track the receiver of a posted KEYDOWN, not whatever happens to be the
// foreground window set when the physical key comes up. PostMessage is an
// enqueue receipt, not proof that the recipient processed the message.
internal sealed class BroadcastHeldInputs<TKey, TRecipient> where TKey : notnull where TRecipient : notnull
{
    private sealed class Held(TRecipient recipient)
    {
        public readonly TRecipient Recipient = recipient;
        public int FailedReleases;
    }

    private sealed class State
    {
        public bool WasPressed;
        public bool ReleasePending;
        public readonly List<Held> Leases = [];
    }

    private readonly Dictionary<TKey, State> _keys = [];
    public const int MaxReleaseAttempts = 3;

    public int Pending
    {
        get
        {
            int count = 0;
            foreach (var state in _keys.Values) count += state.Leases.Count;
            return count;
        }
    }

    public void Observe(TKey key, bool pressed, Func<IReadOnlyList<TRecipient>> recipients, Func<TKey, TRecipient, bool, bool> post, Action<TKey, TRecipient> abandoned)
    {
        if (!_keys.TryGetValue(key, out var state))
            _keys.Add(key, state = new());
        if (!pressed)
        {
            state.WasPressed = false;
            Release(key, state, post, abandoned);
            return;
        }
        if (state.ReleasePending)
        {
            // Physical key may be re-pressed during a release retry. Resolve
            // the old obligation without starting a new synthetic press.
            state.WasPressed = true;
            Release(key, state, post, abandoned);
            return;
        }
        if (state.WasPressed) return;
        state.WasPressed = true;
        if (state.Leases.Count != 0) return;

        HashSet<TRecipient> sent = [];
        foreach (var recipient in recipients())
        {
            if (!sent.Add(recipient)) continue;
            try
            {
                if (post(key, recipient, true)) state.Leases.Add(new(recipient));
            }
            catch (Exception)
            {
                // A throwing adapter may have posted before it threw. Retain
                // a conservative release obligation, not a second KEYDOWN.
                state.Leases.Add(new(recipient));
            }
        }
    }

    public void ReleaseAll(Func<TKey, TRecipient, bool, bool> post, Action<TKey, TRecipient> abandoned)
    {
        foreach (var (key, state) in _keys)
            Release(key, state, post, abandoned);
    }

    private static void Release(TKey key, State state, Func<TKey, TRecipient, bool, bool> post, Action<TKey, TRecipient> abandoned)
    {
        for (int i = state.Leases.Count - 1; i >= 0; --i)
        {
            var held = state.Leases[i];
            bool released = false;
            try { released = post(key, held.Recipient, false); }
            catch (Exception) { } // bounded obligation retained; no more presses
            if (released)
            {
                state.Leases.RemoveAt(i);
            }
            else if (++held.FailedReleases >= MaxReleaseAttempts)
            {
                state.Leases.RemoveAt(i);
                try { abandoned(key, held.Recipient); }
                catch (Exception) { } // diagnostics cannot prevent other releases
            }
        }
        state.ReleasePending = state.Leases.Count != 0;
    }
}
