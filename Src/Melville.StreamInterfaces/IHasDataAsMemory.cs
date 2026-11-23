using System;

namespace Melville.StreamInterfaces;

/// <summary>
/// This interface can be implemented by a streaming class that already has the data in a buffer.
/// This lets readers optionally reuse, rather than copying an existing buffer.
/// </summary>
public interface IHasDataAsReadOnlyMemory
{
    /// <summary>
    /// The data for the complete stream from the current position as a sequence.
    /// </summary>
    /// <returns></returns>
    ReadOnlyMemory<byte> AsReadOnlyMemory();
}

/// <summary>
/// This interface can be implemented by a streaming class that already has the data in a buffer.
/// This lets readers optionally reuse, rather than copying an existing buffer.
/// </summary>
public interface IHasDataAsMemory: IHasDataAsReadOnlyMemory
{
    /// <summary>
    /// The data for the complete stream from the current position as a sequence.
    /// </summary>
    /// <returns></returns>
    Memory<byte> AsMemory();
}