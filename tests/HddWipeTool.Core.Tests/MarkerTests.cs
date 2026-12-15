using Xunit;
namespace HddWipeTool;

public class MarkerTests
{
    private readonly byte[] marker = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
    [Theory]
    [InlineData(0)]
    [InlineData(1048575)]
    [InlineData(1048644)]
    public void Match(int offset)
    {
        var data = new byte[1048676];
        marker.CopyTo(data, offset);
        using var input = new MemoryStream(data);
        Assert.Equal(offset, MarkerCheck.Scan(input, data.Length, marker, default).MatchOffset);
    }

    [Fact]
    public void CompleteOrError()
    {
        using var input = new MemoryStream(new byte[1048577]);
        Assert.Equal(new MarkerResult(input.Length, null), MarkerCheck.Scan(input, input.Length, marker, default));
        Assert.Throws<EndOfStreamException>(() => MarkerCheck.Scan(input, input.Length + 1, marker, default));
        Assert.Throws<OperationCanceledException>(() => MarkerCheck.Scan(input, input.Length, marker, new(true)));
    }
}
