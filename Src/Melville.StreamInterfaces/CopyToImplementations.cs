using System;
using System.Buffers;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace Melville.StreamInterfaces;

/// <summary>
/// This union can be a Stream or an ISyncWriter -- something you
/// can synchronously write to.
/// </summary>
[Union]
public readonly struct SyncWriteTarget: IUnion
{
    /// <inheritdoc/>
    public object Value => Writer;

    /// <summary>
    /// This is a delegate to write to thie target.
    /// </summary>
    public Action<byte[], int, int> Writer { get; }

    /// <summary>
    /// Create the SyncWriteTarget
    /// </summary>
    /// <param name="writer">The ISyncWriter to wrap</param>
    public SyncWriteTarget(ISyncWriter writer) => Writer = writer.Write;

    /// <summary>
    /// Create the SyncWriteTarget
    /// </summary>
    /// <param name="writer">The Stream to wrap</param>
    public SyncWriteTarget(Stream writer) => Writer = writer.Write;
}

/// <summary>
/// This is a union that represents an IAsyncWriter or a stream
/// that can be asynchronously writtewn to;
/// </summary>
[Union]
public readonly struct AsyncWriteTarget : IUnion
{
    /// <inheritdoc/>
    public object Value => Writer;

    /// <summary>
    /// This is the delegate to write to the target.
    /// </summary>
    public Func<byte[], int, int, CancellationToken, ValueTask> Writer { get; }

    /// <summary>
    /// Create the AsyncWriteTarget
    /// </summary>
    /// <param name="writer">The IAsyncWriter to wrap</param>
    public AsyncWriteTarget(IAsyncWriter writer) => Writer = writer.WriteAsync;

    /// <summary>
    /// Create the AsyncWriteTarget
    /// </summary>
    /// <param name="writer">The Stream to wrap</param>
    public AsyncWriteTarget(Stream writer) => 
        Writer = (buf, start,length,cancel) => 
        new (writer.WriteAsync(buf,start,length,cancel));
}

/// <summary>
/// Implements copying IReaders to IWriters or Streams
/// </summary>
public static class CopyToImplementations
{
    extension (ISyncReader self)
    {
        /// <summary>
        /// Copy this reader to the giver writer, writing synchronously.
        /// </summary>
        /// <param name="writer">The writer to write to.</param>
        public void CopyTo(SyncWriteTarget writer) => self.CopyTo(writer, self.DesiredCopyBufferSize());

        /// <summary>
        /// Copy this reader to the giver writer, writing synchronously.
        /// </summary>
        /// <param name="wrappedWriter">The writer to write to.</param>
        /// <param name="desiredBuffer">The buffer size to use in the copying.</param>
        public void CopyTo(SyncWriteTarget wrappedWriter, int desiredBuffer)
        {
            var writer = wrappedWriter.Writer;
            var buffer = ArrayPool<byte>.Shared.Rent(desiredBuffer);
            try
            {
                while (true)
                {
                    var read = self.Read(buffer);
                    if (read is 0) return;
                    writer(buffer, 0, read);
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }
    }

    extension (IAsyncReader self)
    {
        /// <summary>
        /// Copy this reader to a writer, writing asynchronously
        /// </summary>
        /// <param name="writer">The writer to write to.</param>
        /// <param name="cancel">A cancellation token</param>
        public ValueTask CopyToAsync(AsyncWriteTarget writer, CancellationToken cancel = default) =>
            self.CopyToAsync(writer, self.DesiredCopyBufferSize(), cancel);

        /// <summary>
        /// Copy this reader to a writer, writing asynchronously
        /// </summary>
        /// <param name="wrappedWriter">The writer to write to.</param>
        /// <param name="bufferSize">Size of buffer to use in the copy operation./</param>
        /// <param name="cancel">A cancellation token</param>
        public async ValueTask CopyToAsync(
            AsyncWriteTarget wrappedWriter, int bufferSize, CancellationToken cancel = default)
        {
            var writer = wrappedWriter.Writer;
            var readBuffer = ArrayPool<byte>.Shared.Rent(bufferSize);
            var writeBuffer = ArrayPool<byte>.Shared.Rent(bufferSize);
            try
            {
                int lastRead = 0;
                do
                {
                    if (cancel.IsCancellationRequested) return;

                    var readTask = self.ReadAsync(readBuffer, cancel);
                    if (lastRead > 0) await writer(writeBuffer, 0, lastRead, cancel);
                    lastRead = await readTask;
                    Swap(ref readBuffer, ref writeBuffer);
                } while (lastRead > 0);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(readBuffer);
                ArrayPool<byte>.Shared.Return(writeBuffer);
            }
        }

    }
    private static void Swap<T>(ref T a, ref T b) => (a, b) = (b, a);

}

internal static class CopyHelpers
{
    // This value was originally picked to be the largest multiple of 4096 that is still smaller than the large object heap threshold (85K).
    // The CopyTo{Async} buffer is short-lived and is likely to be collected at Gen0, and it offers a significant improvement in Copy
    // performance.  Since then, the base implementations of CopyTo{Async} have been updated to use ArrayPool, which will end up rounding
    // this size up to the next power of two (131,072), which will by default be on the large object heap.  However, most of the time
    // the buffer should be pooled, the LOH threshold is now configurable and thus may be different than 85K, and there are measurable
    // benefits to using the larger buffer size.  So, for now, this value remains.
    const long DefaultCopyBufferSize = 81920;

    extension(IStream self)
    {

        public int DesiredCopyBufferSize() =>
            (int)long.Clamp(self.BytesLeft(), 16, DefaultCopyBufferSize);

        public long BytesLeft()
        {
            try
            {
                return self switch
                {
                    IStreamLength sl and IStreamPosition pos => sl.Length - pos.Position,
                    IStreamLength sl => sl.Length,
                    _ => long.MaxValue
                };
            }
            catch (NotSupportedException)
            {
                // some legacy streams throw when you ask their length
                return long.MaxValue;
            }
        }
    }

    extension(ArgumentException exec)
    {
        public static void ThrowIfInvalidBufferSize(
            int value, int inclusiveMax, [CallerArgumentExpression(nameof(value))] string caller = "")
        {
            if ((uint)value > inclusiveMax)
                throw new ArgumentException(
                    $"""
                    "{caller}" should be between 0 and {inclusiveMax} but is {value}.
                    """
                    );
        }
    }
}
