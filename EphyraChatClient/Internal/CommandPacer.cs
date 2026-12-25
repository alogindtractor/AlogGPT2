namespace EphyraChatClient.Internal;

/// <summary>
/// Decides when the next thing may be sent to the chat host. Leaves a gap between sends, and when the host says
/// rate_limited it holds everything back for a while and widens the gap, so being told off once doesn't turn into
/// being told off over and over until the host hangs up on us (close 4010). The gap narrows again once the host has
/// been taking things without complaint for a while.
/// </summary>
internal class CommandPacer
{
    // How long the host has to have gone without rate limiting us before the gap is allowed to narrow again
    private static readonly TimeSpan QuietPeriod = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan LongestCooldown = TimeSpan.FromSeconds(30);
    // The gap after the first rate limit is at least this, whatever the configured minimum is
    private static readonly TimeSpan IntervalAfterRateLimit = TimeSpan.FromMilliseconds(500);

    private readonly Lock _lock = new();
    private readonly TimeSpan _minInterval;
    private readonly TimeSpan _maxInterval;
    private TimeSpan _interval;
    private DateTime _nextSlot = DateTime.MinValue;
    private DateTime _blockedUntil = DateTime.MinValue;
    private DateTime _lastRateLimit = DateTime.MinValue;
    private int _strikes;

    public CommandPacer(TimeSpan minInterval, TimeSpan maxInterval)
    {
        _minInterval = minInterval;
        _maxInterval = maxInterval < minInterval ? minInterval : maxInterval;
        _interval = minInterval;
    }

    /// <summary>Gap currently being left between sends</summary>
    public TimeSpan Interval
    {
        get
        {
            lock (_lock) return _interval;
        }
    }

    /// <summary>Nothing goes out before this. In the past unless the host rate limited us recently</summary>
    public DateTime BlockedUntil
    {
        get
        {
            lock (_lock) return _blockedUntil;
        }
    }

    /// <summary>
    /// Wait for a turn to send
    /// </summary>
    /// <param name="deadline">If the turn wouldn't come round before this, don't wait for it at all</param>
    /// <param name="ct">Cancellation token</param>
    /// <returns>True when it's fine to send, false if the deadline would have passed first</returns>
    public async Task<bool> WaitAsync(DateTime? deadline, CancellationToken ct)
    {
        while (true)
        {
            DateTime slot;
            lock (_lock)
            {
                slot = DateTime.UtcNow;
                if (_nextSlot > slot) slot = _nextSlot;
                if (_blockedUntil > slot) slot = _blockedUntil;
                if (deadline != null && slot > deadline) return false;
                _nextSlot = slot + _interval;
            }

            // Timers only count whole milliseconds and can come back a hair early. Going out even slightly before a
            // back-off is over would make the host's answer look like it was for something sent before the back-off
            for (var wait = slot - DateTime.UtcNow; wait > TimeSpan.Zero; wait = slot - DateTime.UtcNow)
            {
                await Task.Delay(wait + TimeSpan.FromMilliseconds(1), ct);
            }

            lock (_lock)
            {
                // If the host rate limited us while we were waiting, the turn we had is void and we queue up again
                if (_blockedUntil <= slot) return true;
            }
        }
    }

    /// <summary>
    /// The host said rate_limited. Hold everything back and widen the gap
    /// </summary>
    /// <returns>How long nothing will be sent for</returns>
    public TimeSpan RateLimited()
    {
        lock (_lock)
        {
            var now = DateTime.UtcNow;
            // Nothing has gone out since the last one, so this is the host refusing something that was already on its
            // way. Counting it again would punish us twice for the same thing
            if (now < _blockedUntil) return _blockedUntil - now;
            _strikes++;
            _lastRateLimit = now;
            var cooldown = TimeSpan.FromSeconds(Math.Min(LongestCooldown.TotalSeconds, Math.Pow(2, Math.Min(_strikes - 1, 5))));
            cooldown += cooldown * (Random.Shared.NextDouble() / 4);
            _blockedUntil = now + cooldown;
            _nextSlot = _blockedUntil;
            var widened = _interval * 2;
            if (widened < IntervalAfterRateLimit) widened = IntervalAfterRateLimit;
            _interval = widened > _maxInterval ? _maxInterval : widened;
            return cooldown;
        }
    }

    /// <summary>
    /// The host took something we sent
    /// </summary>
    public void Succeeded()
    {
        lock (_lock)
        {
            _strikes = 0;
            if (_interval <= _minInterval || DateTime.UtcNow - _lastRateLimit < QuietPeriod) return;
            var narrowed = _interval * 0.8;
            _interval = narrowed < _minInterval ? _minInterval : narrowed;
        }
    }
}
