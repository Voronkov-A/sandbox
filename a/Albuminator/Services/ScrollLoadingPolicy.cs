namespace Albuminator.Services;

public sealed class ScrollLoadingPolicy
{
    public static readonly TimeSpan IdleDelay = TimeSpan.FromMilliseconds(180);
    private TimeSpan? _lastActivity;
    private TimeSpan _sampleStart;
    private double _distance;
    public bool IsDeferred { get; private set; }

    public void RecordInput(TimeSpan now)
    {
        if (_lastActivity is null || now - _lastActivity.Value >= IdleDelay)
        {
            _sampleStart = now;
            _distance = 0;
            IsDeferred = true;
        }
        _lastActivity = now;
    }

    public void RecordScroll(double distance, TimeSpan now)
    {
        if (distance <= 0 || !double.IsFinite(distance)) return;
        RecordInput(now);
        _distance += distance;
        if (distance >= 24) IsDeferred = true;
        var elapsed = now - _sampleStart;
        if (elapsed < TimeSpan.FromMilliseconds(100)) return;
        var speed = _distance / elapsed.TotalSeconds;
        if (speed <= 120) IsDeferred = false;
        else if (speed >= 240) IsDeferred = true;
        _sampleStart = now;
        _distance = 0;
    }

    public void ResumeIfIdle(TimeSpan now)
    {
        if (_lastActivity is { } last && now - last >= IdleDelay) Reset();
    }

    public void Reset() { _lastActivity = null; _distance = 0; IsDeferred = false; }
}
