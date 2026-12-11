using Melville.INPC;
using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Windows.Markup;

namespace Melville.StreamInterfaces.ParsingBuffers;

/// <summary>
/// Tools for sequentially reading from a ReadOnlySpan of bytes.
/// </summary>
/// <param name="span">The source of data for the buffer</param>
[StructLayout(LayoutKind.Auto)]
public ref partial struct SpanParsingBuffer(ReadOnlySpan<byte> span)
{
    private ReadOnlySpan<byte> span = span;


    private void InnerAdvance(int delta) => span = span[delta..];

    /// <summary>
    /// Peek at the unread buffer
    /// </summary>
    public ReadOnlySpan<byte> Peek() => span;

    [MacroItem("Foo")]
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
}

