using System;
using System.Text;

namespace Melville.IntersectionTypes.Generator.CodeGen;

public static class CommentCopier
{
    extension(StringBuilder sb)
    {
        public void CopyIntoCommentBlock(string comment)
        {
            int startIndex = 0;
            while (startIndex < comment.Length)
            {
                var endIndex = comment.IndexOf('\r', startIndex);
                if (endIndex < 0) endIndex = comment.Length - 1;
                if (endIndex + 1 < comment.Length && comment[endIndex + 1] == '\n') endIndex++;
                sb.Append("    ///");
                sb.Append(comment, startIndex, 1 + endIndex - startIndex);
                startIndex = endIndex + 1;
            }
        }

    }
}
