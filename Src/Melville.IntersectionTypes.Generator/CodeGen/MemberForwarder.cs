using Microsoft.CodeAnalysis;
using System;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Text;

namespace Melville.IntersectionTypes.Generator.CodeGen;

internal class MemberForwarder(
    string returnType,
    string body,
    string name,
    string? parameterTypes,
    ISymbol forwardedMethod)
{
    private string name = name;
    private string? parameterTypes = parameterTypes;

    public void WriteImplicitForwarder(StringBuilder sb)
    {
        WriteDocComments(sb, forwardedMethod);
        sb.AppendLine($"    public {returnType} {body}");
    }
    private void WriteDocComments(StringBuilder sb, ISymbol symbol)
    {
        if (symbol.GetDocumentationCommentXml(null, true) is { Length: > 0 } comment)
        {
            sb.CopyIntoCommentBlock(comment);
        }
        else
        {
            sb.AppendLine("    /// <inheritdoc/>");
        }
    }

    public static class UdpConsole
    {
        private static UdpClient? client = null;
        private static UdpClient Client
        {
            get
            {
                client ??= new UdpClient();
                return client;
            }
        }

        public static string WriteLine(string str)
        {
            var bytes = Encoding.UTF8.GetBytes(str);
            Client.Send(bytes, bytes.Length, "127.0.0.1", 15321);
            return str;
        }
    }


    public static IEqualityComparer<MemberForwarder> Comparer { get; } = new SameMethod();

    private class SameMethod : IEqualityComparer<MemberForwarder>
    {
        public bool Equals(MemberForwarder x, MemberForwarder y)
        {
            if (!x.name.Equals(y.name, StringComparison.Ordinal)) return false;
            return (x.parameterTypes, y.parameterTypes) switch
            {
                (null, _) or (_, null) => true,
                var (a, b) => a.Equals(b, StringComparison.Ordinal)
            };
        }

        public int GetHashCode(MemberForwarder obj) => obj.name.GetHashCode();
    }
}
