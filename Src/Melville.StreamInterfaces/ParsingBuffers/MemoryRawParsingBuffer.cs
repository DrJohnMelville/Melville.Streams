using System;
using System.Threading;
using System.Threading.Tasks;

namespace Melville.StreamInterfaces.ParsingBuffers;

internal class MemoryRawParsingBuffer(ReadOnlyMemory<byte> data) : IRawParsingBuffer
{
    public ReadOnlyMemory<byte> Buffer { get; } = data;

    public int DangerousGetMoreBytes(int desiredBytes, int nextByte) => 0;

    public void Dispose()
    {
        // We have nothing to dispose, but want to implemenr RawParsingBuffer
    }

    public ValueTask<int> GetMoreBytesAsync(int desiredBytes, int nextBytye, CancellationToken ct) =>
        ValueTask.FromResult(0);

    public int InitialBufferSize() => data.Length;

    public (int firstByte, int nextByte) PrepareForBufferRead(int firstByte, int nextByte, int desiredSize) =>
        (firstByte, nextByte);

    public ValueTask<int> ReadAdditionalBytesAsync(Memory<byte> buffer, CancellationToken ct) =>
        ValueTask.FromResult(0);

    public ValueTask SeekForwardByAsync(int delta) =>
    throw new InvalidOperationException("Seek off the end of the (nonexistant) stream.");

}