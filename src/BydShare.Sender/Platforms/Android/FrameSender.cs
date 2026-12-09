using System.Buffers;
using System.Diagnostics;
using System.Threading.Channels;
using BydShare.Core;
using BydShare.Protocol;

namespace BydShare.Sender.Cast;

/// <summary>
/// Moves encoded frames from the encoder thread to the socket with simple backpressure: when the writer is
/// behind (more than <see cref="MaxPending"/> frames queued, or one send in flight for too long) non-key frames
/// are dropped; the stream is then "broken" until the next key frame, so a sync frame is requested as soon as
/// the queue has drained. Also exposes link-health samples for the bitrate controller.
/// </summary>
internal sealed class FrameSender : IDisposable
{
    private const int MaxPending = 2;
    private const int MaxPendingBehindKey = 8; // frames may queue up behind a big key frame for a moment
    private static readonly long SlowSendTicks = Stopwatch.Frequency / 10; // 100 ms
    // A key frame is several times larger than a delta frame: on a phone hotspot it can take well over 100 ms to send.
    // Judging it like a delta frame dropped the frames behind it (and asked for yet another key frame) and made the
    // bitrate controller cut the quality at every key frame, so the picture slowly sank to the minimum bitrate.
    private static readonly long SlowKeySendTicks = Stopwatch.Frequency * 2 / 5; // 400 ms

    private readonly PacketWriter _writer;
    private readonly Action _requestKeyFrame;
    private readonly Channel<EncodedFrame> _queue =
        Channel.CreateUnbounded<EncodedFrame>(new UnboundedChannelOptions { SingleReader = false, SingleWriter = true });

    private int _pending;
    private long _inFlightSince; // Stopwatch ticks, 0 = idle
    private volatile bool _inFlightKey; // the frame being sent is a key frame / codec config
    private long _lastKeyStart = long.MinValue / 2; // Stopwatch ticks when the last key frame started sending
    private long _maxSendTicks;  // longest completed delta-frame send since the last sample
    private long _dropped;
    private long _droppedAtLastSample;
    private volatile bool _waitingForKey;
    private volatile bool _syncRequested;

    public long DroppedFrames => Interlocked.Read(ref _dropped);

    public FrameSender(PacketWriter writer, Action requestKeyFrame)
    {
        _writer = writer;
        _requestKeyFrame = requestKeyFrame;
    }

    /// <summary>Called from the encoder drain thread. Takes ownership of the frame's pooled buffer.</summary>
    public void Enqueue(EncodedFrame frame)
    {
        if (frame.IsCodecConfig || frame.IsKeyFrame)
        {
            if (frame.IsKeyFrame) { _waitingForKey = false; _syncRequested = false; }
            Push(frame);
            return;
        }

        if (_waitingForKey || IsBehind())
        {
            _waitingForKey = true;
            Interlocked.Increment(ref _dropped);
            ArrayPool<byte>.Shared.Return(frame.Buffer);
            RequestSyncIfCaughtUp();
            return;
        }
        Push(frame);
    }

    /// <summary>Discards everything queued (used when the encoder is replaced after a size change).</summary>
    public void Reset()
    {
        while (_queue.Reader.TryRead(out var frame))
        {
            Interlocked.Decrement(ref _pending);
            ArrayPool<byte>.Shared.Return(frame.Buffer);
        }
        _waitingForKey = false;
        _syncRequested = false;
    }

    /// <summary>Health of the send path since the previous call (about once a second).</summary>
    public LinkSample TakeSample()
    {
        long dropped = DroppedFrames;
        int droppedDelta = (int)(dropped - _droppedAtLastSample);
        _droppedAtLastSample = dropped;

        long worst = Interlocked.Exchange(ref _maxSendTicks, 0);
        int pending = Volatile.Read(ref _pending);
        long since = Volatile.Read(ref _inFlightSince);
        if (since != 0)
        {
            long inFlight = Stopwatch.GetTimestamp() - since;
            // A key frame still in flight only counts once it is slow even for a key frame.
            if (!_inFlightKey || inFlight > SlowKeySendTicks) worst = Math.Max(worst, inFlight);
            else if (pending <= MaxPendingBehindKey) pending = Math.Min(pending, 1); // short queue behind a key frame is normal
        }
        return new LinkSample(pending, droppedDelta, worst * 1000.0 / Stopwatch.Frequency);
    }

    private bool IsBehind()
    {
        // Within a short grace after a key frame went out, the frames queued behind it are allowed to drain.
        bool afterKey = Stopwatch.GetTimestamp() - Volatile.Read(ref _lastKeyStart) < SlowKeySendTicks;
        if (Volatile.Read(ref _pending) > (afterKey ? MaxPendingBehindKey : MaxPending)) return true;
        long since = Volatile.Read(ref _inFlightSince);
        return since != 0 && Stopwatch.GetTimestamp() - since > (_inFlightKey ? SlowKeySendTicks : SlowSendTicks);
    }

    private void Push(EncodedFrame frame)
    {
        Interlocked.Increment(ref _pending);
        if (!_queue.Writer.TryWrite(frame))
        {
            Interlocked.Decrement(ref _pending);
            ArrayPool<byte>.Shared.Return(frame.Buffer);
        }
    }

    private void RequestSyncIfCaughtUp()
    {
        if (_syncRequested || Volatile.Read(ref _pending) != 0) return;
        _syncRequested = true;
        _requestKeyFrame();
    }

    public async Task RunAsync(CancellationToken ct)
    {
        await foreach (var frame in _queue.Reader.ReadAllAsync(ct).ConfigureAwait(false))
        {
            long start = Stopwatch.GetTimestamp();
            bool isKey = frame.IsKeyFrame || frame.IsCodecConfig;
            _inFlightKey = isKey;
            if (isKey) Volatile.Write(ref _lastKeyStart, start);
            Volatile.Write(ref _inFlightSince, start);
            try
            {
                await _writer.WriteAsync(PacketType.Video, frame.Flags, frame.PtsUs,
                    frame.Buffer.AsMemory(0, frame.Length), ct).ConfigureAwait(false);
            }
            finally
            {
                long took = Stopwatch.GetTimestamp() - start;
                Volatile.Write(ref _inFlightSince, 0);
                long seen;
                while (!isKey && took > (seen = Interlocked.Read(ref _maxSendTicks)) &&
                       Interlocked.CompareExchange(ref _maxSendTicks, took, seen) != seen) { }
                ArrayPool<byte>.Shared.Return(frame.Buffer);
                Interlocked.Decrement(ref _pending);
            }
            if (_waitingForKey) RequestSyncIfCaughtUp();
        }
    }

    public void Dispose()
    {
        _queue.Writer.TryComplete();
        Reset();
    }
}
