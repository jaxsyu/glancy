using Glancy.Files;

namespace Glancy.Reading;

// One candidate per edition. A table or collapsed details block consumes
// first place without authorizing a speculative load of the next picture.
internal sealed record FirstPicture(int Block, ImageAddress Address)
{
    // Preparation happens off-thread, before manual choices from an
    // earlier revision have been mapped into this window.
    internal bool Eligible(ReadingDocument? document, HtmlFolds? folds) =>
        document != null && (uint)Block < (uint)document.Blocks.Count &&
        folds?.Hidden(document.Blocks[Block].Html?.Owner) != true;

    // A preference toggle can retry an interrupted prefetch. Once displayed,
    // the same reference can only load again when it is near the viewport.
    internal FirstPicture? AfterDisplay(ImageAddress shown) => Address == shown ? null : this;

    internal static FirstPicture? Find(ReadingDocument document)
    {
        if (!document.SourceText.Contains("//", StringComparison.Ordinal)) return null;
        for (int index = 0; index < document.Blocks.Count; index++)
        {
            var block = document.Blocks[index];
            if (block.Kind == ReadingBlockKind.Html && block.Literal?.Contains("//", StringComparison.Ordinal) == true)
                return null;
            foreach (var span in block.Inlines)
            {
                if (span.ImageUrl is not { } raw) continue;
                var address = ImageAddress.Parse("", raw);
                if (address.Origin != ImageOrigin.Remote || ImageOriginPolicy.Parse(address.Value) == null)
                    continue;
                return block.Kind == ReadingBlockKind.Table || block.Html?.Owner?.InitiallyHidden == true
                    ? null : new(index, address);
            }
        }
        return null;
    }
}
