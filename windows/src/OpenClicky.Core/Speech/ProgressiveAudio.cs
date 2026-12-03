// A spoken piece whose samples are still being generated (0.13.0): PCM16 mono appended as the engine writes it,
// played from the first fraction of a second instead of after the whole piece. The bytes are the engine's own,
// unchanged: only the moment the player starts reading them moves.

namespace OpenClicky.Core.Speech;

public sealed class ProgressiveAudio
{
    private readonly object stateLock = new();
    private readonly List<byte[]> chunks = [];
    private readonly TaskCompletionSource completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private byte[] pending = [];
    private long length;
    private Exception? failure;
    private bool isComplete;
    /// <summary>Raised (outside the lock) after each append and at the end, to wake a waiting reader.</summary>
    private SemaphoreSlim? dataArrived = new(0, int.MaxValue);

    public ProgressiveAudio(int sampleRate)
    {
        SampleRate = sampleRate;
    }

    public int SampleRate { get; }

    /// <summary>PCM16 mono: two bytes a sample.</summary>
    public const int BytesPerSample = 2;

    /// <summary>Completes when the engine has written the last sample; faults with its failure.</summary>
    public Task Completion => completion.Task;

    /// <summary>Whole samples received so far, in bytes.</summary>
    public long Length
    {
        get { lock (stateLock) return length; }
    }

    public bool IsComplete
    {
        get { lock (stateLock) return isComplete; }
    }

    public TimeSpan Duration => TimeSpan.FromSeconds(Length / (double)(SampleRate * BytesPerSample));

    /// <summary>New bytes from the engine; a trailing half sample waits for its other half.</summary>
    public void Append(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty) return;
        lock (stateLock)
        {
            if (isComplete) return;
            var joined = new byte[pending.Length + bytes.Length];
            pending.CopyTo(joined, 0);
            bytes.CopyTo(joined.AsSpan(pending.Length));
            var whole = joined.Length - joined.Length % BytesPerSample;
            if (whole > 0)
            {
                chunks.Add(joined[..whole]);
                length += whole;
            }
            pending = joined[whole..];
        }
        Signal();
    }

    /// <summary>The engine finished: no more bytes.</summary>
    public void Complete()
    {
        lock (stateLock)
        {
            if (isComplete) return;
            isComplete = true;
        }
        completion.TrySetResult();
        Signal();
    }

    /// <summary>The engine failed: a reader that has played everything so far throws it.</summary>
    public void Fail(Exception error)
    {
        lock (stateLock)
        {
            if (isComplete) return;
            isComplete = true;
            failure = error;
        }
        completion.TrySetException(error);
        Signal();
    }

    /// <summary>
    /// Copies bytes from <paramref name="position"/> into <paramref name="buffer"/>, waiting up to <paramref name="wait"/> for
    /// them when none are there yet. Returns the count (whole samples), 0 at the end; throws the engine's failure.
    /// </summary>
    public int Read(long position, Span<byte> buffer, TimeSpan wait, CancellationToken cancellationToken = default)
    {
        var deadline = DateTime.UtcNow + wait;
        while (true)
        {
            lock (stateLock)
            {
                if (position < length) return CopyFrom(position, buffer);
                if (failure is not null) throw new InvalidOperationException("La voix s’est interrompue.", failure);
                if (isComplete) return 0;
            }
            var remaining = deadline - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero) return -1;
            var signal = dataArrived;
            if (signal is null) return 0;
            try { signal.Wait(remaining < TimeSpan.FromMilliseconds(50) ? remaining : TimeSpan.FromMilliseconds(50), cancellationToken); }
            catch (ObjectDisposedException) { return 0; }
        }
    }

    /// <summary>Waits until at least <paramref name="bytes"/> are there or the engine finished (or failed).</summary>
    public async Task WaitForAsync(long bytes, CancellationToken cancellationToken)
    {
        while (true)
        {
            lock (stateLock)
            {
                if (length >= bytes || isComplete)
                {
                    if (failure is not null && length == 0) throw failure;
                    return;
                }
            }
            var signal = dataArrived;
            if (signal is null) return;
            await signal.WaitAsync(TimeSpan.FromMilliseconds(50), cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>The whole piece as a WAV (for a player that cannot read progressively); waits for the engine.</summary>
    public async Task<byte[]> ToWavAsync(CancellationToken cancellationToken)
    {
        await Completion.WaitAsync(cancellationToken).ConfigureAwait(false);
        byte[] pcm;
        lock (stateLock)
        {
            pcm = new byte[length];
            var offset = 0;
            foreach (var chunk in chunks)
            {
                chunk.CopyTo(pcm, offset);
                offset += chunk.Length;
            }
        }
        return Wav(pcm, SampleRate);
    }

    /// <summary>A canonical 44-byte header followed by <paramref name="pcm16"/> (mono, 16-bit).</summary>
    public static byte[] Wav(byte[] pcm16, int sampleRate)
    {
        var wav = new byte[44 + pcm16.Length];
        "RIFF"u8.CopyTo(wav);
        BitConverter.TryWriteBytes(wav.AsSpan(4), 36 + pcm16.Length);
        "WAVEfmt "u8.CopyTo(wav.AsSpan(8));
        BitConverter.TryWriteBytes(wav.AsSpan(16), 16);
        BitConverter.TryWriteBytes(wav.AsSpan(20), (short)1);
        BitConverter.TryWriteBytes(wav.AsSpan(22), (short)1);
        BitConverter.TryWriteBytes(wav.AsSpan(24), sampleRate);
        BitConverter.TryWriteBytes(wav.AsSpan(28), sampleRate * BytesPerSample);
        BitConverter.TryWriteBytes(wav.AsSpan(32), (short)BytesPerSample);
        BitConverter.TryWriteBytes(wav.AsSpan(34), (short)16);
        "data"u8.CopyTo(wav.AsSpan(36));
        BitConverter.TryWriteBytes(wav.AsSpan(40), pcm16.Length);
        pcm16.CopyTo(wav, 44);
        return wav;
    }

    private int CopyFrom(long position, Span<byte> buffer)
    {
        long chunkStart = 0;
        var copied = 0;
        foreach (var chunk in chunks)
        {
            var chunkEnd = chunkStart + chunk.Length;
            if (position < chunkEnd && copied < buffer.Length)
            {
                var from = (int)(position - chunkStart);
                var count = Math.Min(chunk.Length - from, buffer.Length - copied);
                chunk.AsSpan(from, count).CopyTo(buffer[copied..]);
                copied += count;
                position += count;
            }
            chunkStart = chunkEnd;
            if (copied == buffer.Length) break;
        }
        return copied - copied % BytesPerSample;
    }

    private void Signal()
    {
        try { dataArrived?.Release(); }
        catch (Exception error) when (error is SemaphoreFullException or ObjectDisposedException) { }
    }
}
