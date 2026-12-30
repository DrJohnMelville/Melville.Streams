using Melville.StreamInterfaces.Adapters;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System;
using System.Buffers;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace Melville.StreamInterfaces.ParsingBuffers;

internal interface IRawParsingBuffer: IDisposable 
{
    ReadOnlyMemory<byte> Buffer { get; }
    /// <summary>
    /// this method presumes that the buffer is invalid, and we just want to advance the underlying reader.
    /// this will use seek if the reader can do it.  If not it will read the underlying stream.  Thus this
    /// will leave an empty bufffer and the underlying reader advanced, but it will trash the buffer if needed.
    /// </summary>
    ValueTask SeekForwardByAsync(int delta);
    (int firstByte, int nextByte) PrepareForBufferRead(int firstByte, int nextByte, int desiredSize);
    ValueTask<int> GetMoreBytesAsync(int desiredBytes, int nextBytye, CancellationToken ct);
    int DangerousGetMoreBytes(int desiredBytes, int nextByte);
    ValueTask<int> ReadAdditionalBytesAsync(Memory<byte> buffer, CancellationToken ct);
    int InitialBufferSize();
}
