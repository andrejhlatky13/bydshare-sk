namespace BydShare.Core;

/// <summary>
/// Small audio jitter buffer. Playback starts once <c>targetMs</c> is buffered (priming); if more than
/// <c>maxMs</c> accumulates, the oldest chunks are dropped down to the target so latency stays bounded.
/// Each chunk carries the sender's capture timestamp (PTS) so the player can tell which moment it plays.
/// The target can be moved at run time (<see cref="SetTarget"/>) and audio can be skipped on purpose
/// (<see cref="DropMs"/>): that is how A/V sync delays or advances the sound.
/// Takes ownership of pushed arrays; discarded ones are handed to the <c>discard</c> callback.
/// </summary>
public sealed class JitterBuffer
{
    private readonly object _lock = new();
    private readonly Queue<(byte[] Data, int Length, long PtsUs)> _queue = new();
    private readonly int _bytesPerMs;
    private int _targetMs;
    private int _maxMs;
    private readonly Action<byte[]>? _discard;
    private int _bytes;
    private bool _primed;

    public JitterBuffer(int bytesPerMs, int targetMs = 50, int maxMs = 150, Action<byte[]>? discard = null)
    {
        if (bytesPerMs <= 0) throw new ArgumentOutOfRangeException(nameof(bytesPerMs));
        if (maxMs < targetMs) throw new ArgumentOutOfRangeException(nameof(maxMs));
        _bytesPerMs = bytesPerMs;
        _targetMs = targetMs;
        _maxMs = maxMs;
        _discard = discard;
    }

    public long DroppedChunks { get; private set; }
    public long Underruns { get; private set; }

    public int TargetMs { get { lock (_lock) return _targetMs; } }
    public int MaxMs { get { lock (_lock) return _maxMs; } }

    public int BufferedMs
    {
        get { lock (_lock) return _bytes / _bytesPerMs; }
    }

    /// <summary>Moves the priming target and the latency cap (A/V sync adds or removes deliberate delay).</summary>
    public void SetTarget(int targetMs, int maxMs)
    {
        if (targetMs < 0 || maxMs < targetMs) throw new ArgumentOutOfRangeException(nameof(targetMs));
        lock (_lock)
        {
            _targetMs = targetMs;
            _maxMs = maxMs;
        }
    }

    public void Push(byte[] data, int length) => Push(data, length, 0);

    public void Push(byte[] data, int length, long ptsUs)
    {
        lock (_lock)
        {
            _queue.Enqueue((data, length, ptsUs));
            _bytes += length;
            if (_bytes / _bytesPerMs <= _maxMs) return;

            while (_bytes / _bytesPerMs > _targetMs && _queue.Count > 1)
                DiscardOldest();
        }
    }

    /// <summary>
    /// Skips up to <paramref name="ms"/> of the oldest queued audio (whole chunks, never the newest one) so the sound
    /// jumps forward. Returns how many ms were actually skipped.
    /// </summary>
    public int DropMs(int ms)
    {
        if (ms <= 0) return 0;
        lock (_lock)
        {
            int droppedBytes = 0;
            int wanted = ms * _bytesPerMs;
            while (_queue.Count > 1 && droppedBytes + _queue.Peek().Length <= wanted)
                droppedBytes += DiscardOldest();
            return droppedBytes / _bytesPerMs;
        }
    }

    private int DiscardOldest()
    {
        var old = _queue.Dequeue();
        _bytes -= old.Length;
        DroppedChunks++;
        _discard?.Invoke(old.Data);
        return old.Length;
    }

    public bool TryPop(out byte[] data, out int length) => TryPop(out data, out length, out _);

    public bool TryPop(out byte[] data, out int length, out long ptsUs)
    {
        lock (_lock)
        {
            data = [];
            length = 0;
            ptsUs = 0;
            if (!_primed)
            {
                if (_bytes / _bytesPerMs < _targetMs) return false;
                _primed = true;
            }
            if (_queue.Count == 0)
            {
                _primed = false;
                Underruns++;
                return false;
            }
            (data, length, ptsUs) = _queue.Dequeue();
            _bytes -= length;
            return true;
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            while (_queue.Count > 0) _discard?.Invoke(_queue.Dequeue().Data);
            _bytes = 0;
            _primed = false;
        }
    }
}
