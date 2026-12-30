using Melville.INPC;
using Melville.StreamInterfaces.Adapters;
using Melville.StreamInterfaces.Mixins;
using Melville.StreamInterfaces.ParsingBuffers;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Melville.StreamInterfaces.ParsingBuffers;

/// <summary>
/// Implements a buffer that can be incrementally filled from a stream and used for parsing.
/// </summary>
public partial class ParsingBuffer: IDisposable
{
    #region CreateAndDispose

    private readonly IRawParsingBuffer source;
    private IDisposable? dependencies;

    /// <summary>
    /// Implements a buffer that can be incrementally filled from a stream and used for parsing.
    /// </summary>
    /// <param name="source">The IAsyncReader to get data from.</param>
    /// <param name="initialBufferSize">The desired initial size of the buffer, opr 0 for a default value</param>
    public ParsingBuffer(IAsyncReader source, int initialBufferSize = 0)
    {
        this.source = source is IHasDataAsReadOnlyMemory ihdrom ?
            new MemoryRawParsingBuffer(ihdrom.AsReadOnlyMemory()):
            new RentedRawBuffer(source, initialBufferSize);
        nextByteSpace = this.source.InitialBufferSize();
        RequireDisposal.ReportCreation(this);
    }

    ///<inheritdoc/>
    public virtual void Dispose()
    {
        GC.SuppressFinalize(this);
        RequireDisposal.ReportDisposal(this);
        source.Dispose();
        dependencies?.Dispose();
    }

    /// <summary>
    /// Detect missed dispose in debg builds.
    /// </summary>
    ~ParsingBuffer() => RequireDisposal.ReportMissedDispose(this);

    /// <summary>
    /// Adds a dependency to be disposes when this is disposed.  Will ignore non IDisposables.
    /// </summary>
    /// <param name="dependency">The dependency to dispose.</param>
    /// <returns>The called parsing buffer.  This allows for fluent creation.</returns>
    public ParsingBuffer WithDisposedDependency(object? dependency)
    {
        dependencies = DisposeNode.Create(dependencies, dependency as IDisposable);
        return this;
    }
    #endregion

    #region Used portions of buffer
    private int firstByte;
    private int nextByteSpace;

    /// <summary>
    /// A memory of the current parsable data
    /// </summary>
    /// <returns></returns>
    public ReadOnlyMemory<byte> PeekMemory() => source.Buffer.Slice(firstByte, CurrentLength);

    /// <summary>
    /// Peek at the unread buffer up to a given number of bytes
    /// </summary>
    /// <param name="bytes">Maximum number of bytes to return</param>
    public ReadOnlyMemory<byte> PeekMemory(int bytes) => PeekMemory()[..Math.Min(bytes, CurrentLength)];

    /// <summary>
    /// This is a simple debugger view it is terribly memory inefficent for production use
    /// </summary>
    /// <returns>The length and ascii interpretation of the current buffer.</returns>
    public override string ToString() => $"({CurrentLength}){Encoding.ASCII.GetString(Peek().TakeMax(50))}{TooLongString()}";
    private string TooLongString() => Peek().Length > 50 ? "..." : "";
   
    /// <summary>
    /// Skip forward to the given relative position.
    /// </summary>
    /// <param name="newRelativePosition">The desired next relative position.</param>
    /// <param name="ct">The cancellation token for the operation</param>
    /// <exception cref="InvalidOperationException">The desired relative position is less than the current position
    /// </exception>
    public ValueTask AdvanceToRelativePositionAsync(long newRelativePosition, CancellationToken ct = default) =>
        AdvanceAsync((int)(newRelativePosition - RelativePosition), ct);

    /// <summary>
    /// Advance the reader forward by a given number of bytes, reading additional data from the source stream
    /// if necessary to do so.  If the underlying stream can seek relative to the current position, the
    /// method may use a Seek call to quickly advance the underlying stream.  If the underlying stream cannot seek
    /// will repeatedly read the stream to advance the right number of bytes.
    /// </summary>
    /// <param name="delta"></param>
    /// <param name="ct"></param>
    /// <returns></returns>
    public ValueTask AdvanceAsync(int delta, CancellationToken ct = default)
    {
        if (TryLocalAdvance(ref delta)) return ValueTask.CompletedTask;
        // at this point the buffer is consumed so we do not need to worry about it.
        RelativePosition += delta;
        return source.SeekForwardByAsync(delta);
    }

    bool TryLocalAdvance(ref int delta)
    {
        if (delta is 0) return true;
        var takeable = Math.Min(delta, CurrentLength);
        Advance(takeable);
        delta -= takeable;
        return delta <= 0;
    }
    #endregion

    #region Read additional bytes into the buffer
    /// <summary>
    /// Attempt to ensure that the parsing buffer is at least a given size.
    /// </summary>
    /// <param name="desiredSize">The minimum number of bytes desired in the buffer.</param>
    /// <param name="ct">The cancellation token</param>
    /// <returns>True if the buffer has at least the requested number of bytes, false otherwise.</returns>
    public ValueTask<bool> TryEnsureBytesAsync(int desiredSize, CancellationToken ct = default) =>
        CurrentLength >= desiredSize ?
             ValueTask.FromResult(true) : 
             InnerTryEnsureBytesAsync(desiredSize, ct);

    async ValueTask<bool> InnerTryEnsureBytesAsync(int desiredSize, CancellationToken ct = default)
    {
        await ReadBytesAsync(desiredSize, ct).CA();
        return desiredSize <= CurrentLength;
    }

    /// <summary>
    /// Ensure that the parsing buffer is at least a given size, or throw an exception if unable.
    /// </summary>
    /// <param name="desiredSize">The minimum number of bytes desired in the buffer.</param>
    /// <param name="ct">The cancellation token</param>
    /// <exception cref="EndOfStreamException"></exception>
    public ValueTask<int> EnsureBytesAsync(int desiredSize, CancellationToken ct = default) =>
        CurrentLength >= desiredSize ? //  on the hot path where the bytes are in memory avoid a state machine.
            ValueTask.FromResult(0) :
            InnerEnsureBytesAsync(desiredSize, ct);

    private async ValueTask<int> InnerEnsureBytesAsync(int desiredSize, CancellationToken ct = default)
    {
        var ret = await ReadBytesAsync(desiredSize).CA();
        if (CurrentLength < desiredSize && !ct.IsCancellationRequested)
            throw new EndOfStreamException("Not enough bytes for EnsureBytesAsync");
        return ret;
    }

    /// <summary>
    /// Unconditionally read additional bytes from the source.
    /// 
    /// Prior to reading this function may choose to roll data to the front of the buffer
    /// or expand the buffer if needed to read additional data.
    /// </summary>
    /// <param name="desiredSize">The minimum desired size of the buffer after the read.  This
    /// request may not be fulfilled if the stream runs out of data, but will repeatedly
    /// read the source stream to try and get the requested number of bytes.</param>
    /// <param name="ct">The cancellation token</param>
    /// <returns>Number of new bytes read into the buffer.</returns>
    public async ValueTask<int> ReadBytesAsync(int desiredSize = 0, CancellationToken ct = default)
    {
        (firstByte, nextByteSpace) = source.PrepareForBufferRead(firstByte, nextByteSpace, desiredSize);
        var bytesNeeded = Math.Max(1, desiredSize - CurrentLength);
        return ProcessReadResult(
            await source.GetMoreBytesAsync(bytesNeeded, nextByteSpace, ct).CA());
    }

    private int ProcessReadResult(int ret)
    {
        nextByteSpace += ret;
        DoneReadingSource = ret is 0;
        return ret;
    }

    /// <summary>
    /// Synchronously try to read more data into the stream.  Uses ReadSyncFromAsyncMethods to read the
    /// underlying stream.  As long as the underlying stream actually implements ISyncReader this is safe.
    /// Otherwise you get the risk of synchronously waiting on the threadpool.
    /// </summary>
    /// <returns>The number of bytes read into the buffer.</returns>
    public int DangerousReadBytesSync(int desiredSize = 1)
    {
        (firstByte, nextByteSpace) = source.PrepareForBufferRead(firstByte, nextByteSpace, desiredSize);
        var bytesNeeded = Math.Max(1, desiredSize - CurrentLength);
        return ProcessReadResult(source.DangerousGetMoreBytes(bytesNeeded, nextByteSpace));
        // Use the old array style read call because if we end up inside a SyncFromAsyncReader this call does
        // not have to allocate an external buffer to marshall buffer into the async call.
    }

    /// <summary>
    /// Try to synchronously read at least desiredBytes into the buffer.  As long as the underlying
    /// stream actually implements ISyncReader this is safe.
    /// Otherwise you get the risk of synchronously waiting on the threadpool.
    /// </summary>
    /// <param name="desiredBytes">The number of desired bytes.</param>
    /// <returns>True if the desired bytes are read, false if no more bytes are available.</returns>
    public bool DangerousEnsureBytesSync(int desiredBytes)
    {
        while (CurrentLength < desiredBytes && !DoneReadingSource)
        {
            DangerousReadBytesSync(desiredBytes);
        }
        return CurrentLength >= desiredBytes;
    }

    /// <summary>
    /// The source IStream has no more data to read into the buffer.  This is if the last read returned 
    /// 0 bytes.  This setter is public, users can clear the flag to indicate that a previously unproductive
    /// reader might have more bytes to read.
    /// </summary>
    public bool DoneReadingSource { get; set; }
    #endregion

    #region FillExternalBuffer
    /// <summary>
    /// Read a block of data into an external buffer.  If the buffer is larger than data in the reader's buffer
    /// this method will avoid cycling data through the reader's buffer.  If there is not enough data, throw
    /// an exception.
    /// </summary>
    /// <param name="externalBuffer">The buffer to write data into.</param>
    /// <param name="ct">The cancellation token</param>
    /// <exception cref="EndOfStreamException">If there is not enough data in the stream to fill the buffer.</exception>
    public async ValueTask FillExternalBufferAsync(Memory<byte> externalBuffer, CancellationToken ct = default)
    {
        var read = await TryFillExternalBufferAsync(externalBuffer, ct);
        if (read < externalBuffer.Length && !ct.IsCancellationRequested)
            throw new EndOfStreamException("Not enough bytes tof fill buffer");
    }

    /// <summary>
    /// Try to fill an external buffer with bytes from the stream.
    /// </summary>
    /// <param name="externalBuffer">The external buffer to fill</param>
    /// <param name="ct">A cancellation token</param>
    /// <returns>The number of bytes filled in the buffer.</returns>
    public async ValueTask<int> TryFillExternalBufferAsync(Memory<byte> externalBuffer, CancellationToken  ct = default)
    {
        var inMemSource = Peek().TakeMax(externalBuffer.Length, out var inMemLength);
        if (inMemLength > 0)
        {
            inMemSource.CopyTo(externalBuffer.Span);
            Advance(inMemLength);
        }
        if (inMemLength == externalBuffer.Length) return inMemLength;
        var externalLength = await source.ReadAdditionalBytesAsync(externalBuffer[inMemLength..], ct);
        RelativePosition += externalLength;
        return inMemLength + externalLength ;
    }
    #endregion

    #region NumberParsers
    /// <summary>
    /// Remove a group of bytes from the parsing buffer and then advance past them.  
    /// The resulting Memory&lt;byte&gt; is only guaranteed to be valid before the
    /// next ReadBytesAsync operation, which may reorganize the buffer.
    /// </summary>
    /// <param name="bytes"></param>
    /// <returns></returns>
    public async ValueTask<ReadOnlyMemory<byte>> TakeBytesAsync(int bytes)
    {
        await EnsureBytesAsync(bytes);
        var ret = PeekMemory()[..bytes];
        Advance(bytes);
        return ret;
    }

    /// <summary>
    /// Read an unsigned byte from the buffer and advance past it.
    /// </summary>
    [MacroItem(16, 2)]
    [MacroItem(32, 4)]
    [MacroItem(64, 8)]
    [MacroItem(128, 16)]
    [MacroCode("""
          /// <summary>
          /// Read a big endian UInt~0~ from the buffer and advance past it.
          /// </summary>
          public async ValueTask<UInt~0~> GetUInt~0~BigEndianAsync() =>
               BinaryPrimitives.ReadUInt~0~BigEndian((await TakeBytesAsync(~1~)).Span);
          /// <summary>
          /// Read a little endian UInt~0~ from the buffer and advance past it.
          /// </summary>
                   public async ValueTask<UInt~0~> GetUInt~0~LittleEndianAsync() =>
               BinaryPrimitives.ReadUInt~0~LittleEndian((await TakeBytesAsync(~1~)).Span);
          /// <summary>
          /// Read a big endian Int~0~ from the buffer and advance past it.
          /// </summary>
                   public async ValueTask<Int~0~> GetInt~0~BigEndianAsync() =>
               BinaryPrimitives.ReadInt~0~BigEndian((await TakeBytesAsync(~1~)).Span);
          /// <summary>
          /// Read a little endian Int~0~ from the buffer and advance past it.
          /// </summary>
                   public async ValueTask<Int~0~> GetInt~0~LittleEndianAsync() =>
               BinaryPrimitives.ReadInt~0~LittleEndian((await TakeBytesAsync(~1~)).Span);
        """)]
    public async ValueTask<byte> GetUInt8Async(){
        await EnsureBytesAsync(1);
        var ret = Peek()[0];
        Advance(1);
        return ret;
    }

    /// <summary>
    /// Read a signed byte from the buffer and advance past it.
    /// </summary>
    public async ValueTask<sbyte> GetInt8Async()
    {
        await EnsureBytesAsync(1);
        var ret = (sbyte)Peek()[0];
        Advance(1);
        return ret;
    }

    /// <summary>
    /// Read a specified number of bytes into an unsigned long integer.
    /// 
    /// If you know the size at compile time, the size specific methods are more efficient.
    /// </summary>
    /// <param name="bytes">Number of bytes read</param>
    /// <returns>UInt corresponding to the big endian representation of the byte read</returns>

    public async ValueTask<ulong> GetUIntBigEndianAsync(int bytes)
    {
        var buffer = await TakeBytesAsync(bytes);
        ulong ret = 0;
        foreach(var b in buffer.Span)
        {
            ret <<= 8;
            ret |= b;
        }
        return ret;
    }
    #endregion

    #region Search for sentinal values

    /// <summary>
    /// Advance forward to the first of a given set of characters.
    /// </summary>
    /// <param name="chars">The characters to search for.</param>
    public async ValueTask SkipToAsync(SearchValues<byte> chars) =>
      Advance(await EnsureHasCharAsync(chars).CA());

    /// <summary>
    /// Read more bytes in the buffer until the buffer contains at least one 
    /// the characters to search for.
    /// </summary>
    /// <param name="chars">The characters to search for.</param>
    public async ValueTask<int> EnsureHasCharAsync(SearchValues<byte> chars)
    {
        int index;
        do
        {
            index = Peek().IndexOfAny(chars);
        } while (index < 0 && (await ReadBytesAsync().CA()) > 0);
        return index;
    }

    /// <summary>
    /// Advance forward to the first characer not included in a
    /// given set of characters.
    /// </summary>
    /// <param name="chars">The characters to avoid.</param>
    public async ValueTask SkipOverAsync(SearchValues<byte> chars) =>

        Advance(await EnsureHasNonCharAsync(chars).CA());

    /// <summary>
    /// Read more bytes in the buffer until the buffer contains at least one 
    /// the characters not in th list of characters to search for.
    /// </summary>
    /// <param name="chars">The characters to search for.</param>
    public async ValueTask<int> EnsureHasNonCharAsync(SearchValues<byte> chars)
    {
        int index;
        do
        {
            index = Peek().IndexOfAnyExcept(chars);
        } while (index < 0 && (await ReadBytesAsync().CA()) > 0);
        return index;
    }

    #endregion

    #region
    /// <summary>
    /// The current in memory bytes.
    /// </summary>
    public ReadOnlySpan<byte> Peek() => source.Buffer.Span[firstByte..nextByteSpace];

    [MacroItem(typeof(SearchValues<byte>))]
    [MacroCode(SpanParsingMacros.SingleShotCode)]
    partial void SingleShotHolder();

    [MacroItem(16, 2, "U", "Big")]
    [MacroItem(32, 4, "U", "Big")]
    [MacroItem(64, 8, "U", "Big")]
    [MacroItem(128, 16, "U", "Big")]
    [MacroItem(16, 2, "", "Big")]
    [MacroItem(32, 4, "", "Big")]
    [MacroItem(64, 8, "", "Big")]
    [MacroItem(128, 16, "", "Big")]
    [MacroItem(16, 2, "U", "Little")]
    [MacroItem(32, 4, "U", "Little")]
    [MacroItem(64, 8, "U", "Little")]
    [MacroItem(128, 16, "U", "Little")]
    [MacroItem(16, 2, "", "Little")]
    [MacroItem(32, 4, "", "Little")]
    [MacroItem(64, 8, "", "Little")]
    [MacroItem(128, 16, "", "Little")]
    [MacroCode(SpanParsingMacros.NumberMethods)]
    partial void NumberMethods();

    private void InnerAdvance(int delta) => firstByte += delta;
    #endregion 
}
