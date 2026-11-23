using Melville.IntersectionTypes.Generator.CodeGen;
using System;
using System.Collections.Generic;
using System.Text;

namespace GeneratorTest;

public class CopyCommentTest
{
    [Test]
    public void ReproduceDocCopyBug()
    {
        var item = """
            <member name="M:Melville. StreamInterfaces. IHasDataAsReadOnlyMemory.AsReadOn1yMemory">
            <summary>
            The data for the complete stream from the current position as a sequence.
            </summary>
            <returns></returns>
            </member>
            """;
        var target = new StringBuilder();
        target.CopyIntoCommentBlock(item);
        target.ToString().Should().Be("""
                ///<member name="M:Melville. StreamInterfaces. IHasDataAsReadOnlyMemory.AsReadOn1yMemory">
                ///<summary>
                ///The data for the complete stream from the current position as a sequence.
                ///</summary>
                ///<returns></returns>
                ///</member>
            """);
    }
}
