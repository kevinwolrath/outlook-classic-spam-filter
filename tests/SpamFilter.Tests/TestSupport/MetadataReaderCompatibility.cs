using System.Collections.Generic;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

// Declared in the acceptance-test namespace so the frozen tests see it without edits.
namespace SpamFilter.Tests.Acceptance
{
    /// <summary>
    /// The frozen REQ-10/20 test enumerates <c>reader.ModuleReferences</c>, a member System.Reflection.Metadata does not
    /// expose. This C# 14 extension property supplies it by enumerating the ModuleRef metadata table, leaving the frozen
    /// assertion text and meaning unchanged.
    /// </summary>
    public static class MetadataReaderCompatibility
    {
        extension(MetadataReader reader)
        {
            public IEnumerable<ModuleReferenceHandle> ModuleReferences =>
                Enumerable.Range(1, reader.GetTableRowCount(TableIndex.ModuleRef)).Select(MetadataTokens.ModuleReferenceHandle).ToList();
        }
    }
}
