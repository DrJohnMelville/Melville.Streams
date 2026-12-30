using Melville.StreamInterfaces.Adapters;
using System;
using System.Buffers;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Melville.StreamInterfaces.ParsingBuffers;

internal class RentedRawBuffer : IRawParsingBuffer
{
    private readonly IAsyncReader reader;
    private byte[] buffer;

    public ReadOnlyMemory<byte> Buffer => buffer;
    public int InitialBufferSize() => 0;

    #region Construction
    public RentedRawBuffer(IAsyncReader reader, int initialBufferSize)
    {
        this.reader = reader;
        buffer = ArrayPool<byte>.Shared.Rent(DesiredBufferLength(reader, initialBufferSize));

    }
    private const int defaultBufferSize = 8 * 1024;
    private static int DesiredBufferLength(IStream source, int initialBufferSize) =>
        initialBufferSize > 1 ? initialBufferSize : BufferSizeToContainStream(source);

    private static int BufferSizeToContainStream(IStream source) =>
        source.BytesLeft() switch
        {
            < 1 or > defaultBufferSize => defaultBufferSize,
            var measuredBytes => (int)measuredBytes
        };

    public void Dispose()
    {
        ArrayPool<byte>.Shared.Return(buffer);
        buffer = [];
    }
    #endregion

    #region Seek forward.
    public ValueTask SeekForwardByAsync(int delta)
    {
        try
        {
            if (reader is ISeekableStream iss)
            {
                iss.Seek(delta, SeekOrigin.Current);
                return ValueTask.CompletedTask;
            }
        }
        catch (InvalidOperationException)
        {
        }
        return ReadForwardAsync(delta);
    }
    async ValueTask ReadForwardAsync(int delta)
    {
        while (delta > 0)
        {
            var dest = buffer.AsMemory().TakeMax(delta);
            delta -= await reader.ReadAsync(dest).CA();
        }
    }
    #endregion

    #region SlideBuffer
    public (int firstByte, int nextByte) PrepareForBufferRead(int firstByte, int nextByte, int desiredSize)
    {
        int bufferLength = buffer.Length;
        var currentLength = nextByte - firstByte;
        return currentLength switch
        {
            _ when desiredSize > bufferLength =>
                ExpandBufferSizeMoreThan(desiredSize, firstByte, nextByte),
            _ when currentLength == bufferLength =>
                ExpandBufferSizeMoreThan(bufferLength * 2, firstByte, nextByte),
            0 => (0, 0),
            < 17 => SlideToFrontOfBuffer(firstByte, nextByte),
            _ when
            firstByte + desiredSize > bufferLength ||
            firstByte > bufferLength / 2 ||
            bufferLength - nextByte < 1 =>
                SlideToFrontOfBuffer(firstByte, nextByte),
            _ => (firstByte, nextByte)
        };
    }
    (int firstByte, int nextByte) ExpandBufferSizeMoreThan(int newSize, int firstByte, int nextByte)
    {
        var newBuffer = ArrayPool<byte>.Shared.Rent(newSize);
        var ret = CopyToNewBuffer(buffer.AsSpan()[firstByte..nextByte], newBuffer);
        buffer = newBuffer;
        return ret;
    }

    (int firstByte, int nextByte) SlideToFrontOfBuffer(int firstByte, int nextByte) =>
        CopyToNewBuffer(buffer.AsSpan()[firstByte..nextByte], buffer);

    (int firstByte, int nextByte) CopyToNewBuffer(Span<byte> source, Span<byte> destination)
    {
        source.CopyTo(destination);
        return (0, source.Length);
    }

    #endregion

    #region RefillBuffer
    public ValueTask<int> GetMoreBytesAsync(int desiredBytes, int nextByte, CancellationToken ct) =>
        reader.ReadAtLeastAsync(buffer.AsMemory(nextByte), desiredBytes, ct, false);
    public int DangerousGetMoreBytes(int desiredBytes, int nextByte) =>
        reader.AsISyncReader().ReadAtLeast(buffer.AsSpan(nextByte), desiredBytes, false);
    public ValueTask<int> ReadAdditionalBytesAsync(Memory<byte> buffer, CancellationToken ct) =>
        reader.ReadExactAsync(buffer, ct, false);
   #endregion
}