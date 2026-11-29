namespace Trifora.Core;

/// <summary>
/// Reads pieces of a file that may be of any size, keeping the last pieces
/// read: the viewer asks for the same rows again and again as it scrolls.
/// The file is opened for each read, so it can be written, renamed or
/// deleted meanwhile (a log being followed).
/// </summary>
/// <remarks>As Bifora's <c>FileReader</c> in <c>ViewerWindow</c>'s support code.</remarks>
public sealed class FileReader(string path)
{
    private const int ChunkSize = 64 * 1024;
    private const int KeptChunks = 64;
    private readonly Dictionary<long, byte[]> _chunks = [];
    private readonly LinkedList<long> _order = new();
    private readonly Lock _lock = new();

    public string Path { get; } = path;

    /// <summary>The bytes from <paramref name="start"/> up to <paramref name="end"/>, or fewer where the file ends.</summary>
    public byte[] Bytes(long start, long end)
    {
        if (end <= start)
        {
            return [];
        }
        var result = new byte[end - start];
        var filled = 0;
        var offset = start;
        while (offset < end)
        {
            var chunkStart = offset / ChunkSize * ChunkSize;
            var chunk = Chunk(chunkStart);
            var within = (int)(offset - chunkStart);
            if (within >= chunk.Length)
            {
                break;
            }
            var count = (int)Math.Min(chunk.Length - within, end - offset);
            Array.Copy(chunk, within, result, filled, count);
            filled += count;
            offset += count;
            if (chunk.Length < ChunkSize)
            {
                break;
            }
        }
        if (filled < result.Length)
        {
            Array.Resize(ref result, filled);
        }
        return result;
    }

    /// <summary>Forgets what was read from <paramref name="offset"/> on: the file grew or changed there.</summary>
    public void Forget(long offset = 0)
    {
        lock (_lock)
        {
            foreach (var key in _chunks.Keys.Where(k => k + ChunkSize > offset).ToList())
            {
                _chunks.Remove(key);
                _order.Remove(key);
            }
        }
    }

    private byte[] Chunk(long start)
    {
        lock (_lock)
        {
            if (_chunks.TryGetValue(start, out var known))
            {
                _order.Remove(start);
                _order.AddFirst(start);
                return known;
            }
        }
        byte[] bytes;
        try
        {
            using var stream = new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.RandomAccess);
            stream.Position = start;
            var buffer = new byte[ChunkSize];
            var read = stream.ReadAtLeast(buffer, ChunkSize, throwOnEndOfStream: false);
            bytes = read == ChunkSize ? buffer : buffer[..read];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
        lock (_lock)
        {
            _chunks[start] = bytes;
            _order.AddFirst(start);
            while (_order.Count > KeptChunks)
            {
                _chunks.Remove(_order.Last!.Value);
                _order.RemoveLast();
            }
        }
        return bytes;
    }
}
