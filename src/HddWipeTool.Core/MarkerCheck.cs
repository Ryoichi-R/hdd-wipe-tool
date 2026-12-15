namespace HddWipeTool;

public record MarkerResult(long BytesRead, long? MatchOffset);

public static class MarkerCheck
{
    public static MarkerResult Scan(Stream source, long size, byte[] marker, CancellationToken token)
    {
        if (marker.Length != 32 || size < marker.Length || !source.CanRead || !source.CanSeek)
            throw new ArgumentException("検査条件が不正です");
        if (source.Seek(0, SeekOrigin.Begin) != 0) throw new IOException();
        const int chunk = 1024 * 1024;
        var buffer = new byte[chunk + 31];
        long total = 0;
        int carry = 0;
        while (total < size)
        {
            token.ThrowIfCancellationRequested();
            int length = (int)Math.Min(chunk, size - total);
            source.ReadExactly(buffer, carry, length);
            int found = buffer.AsSpan(0, carry + length).IndexOf(marker);
            if (found >= 0) return new(total + length, total - carry + found);
            total += length;
            int end = carry + length; carry = Math.Min(31, end);
            buffer.AsSpan(end - carry, carry).CopyTo(buffer);
        }
        token.ThrowIfCancellationRequested();
        return new(total, null);
    }
}

