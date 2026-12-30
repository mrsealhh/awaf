using Awaf.Core;

namespace Awaf.Tests;

public sealed class FilenameIndexOverlayTests
{
    static IndexEntry Entry(string name, string folder = "", bool dir = false, FileKind kind = FileKind.Text) =>
        new(name, folder, dir ? null : ".txt", dir, false, false, false, false, dir ? 0 : 4, 0, 0, kind);

    [Fact]
    public void Overlay_AppliesRemovalsUpsertsAndSearchSkipsOverriddenBaseEntries()
    {
        var baseEntries = new[]
        {
            Entry("old_name.txt"),
            Entry("keep.txt"),
            Entry("changed.txt"),
        };
        var index = FilenameIndex.FromEntries(@"C:\overlay", baseEntries);

        var delta = new FilenameIndexDelta();
        delta.Remove("", "old_name.txt");
        delta.AddOrUpdate(Entry("new_name.txt"));
        delta.AddOrUpdate(Entry("changed.txt", kind: FileKind.Markdown));
        var overlay = FilenameIndexOverlay.Empty.Apply(delta);

        SearchOutcome removed = FileSearchService.SearchIndex(index, SearchQuery.Parse("old_name"), false, 50, TimeSpan.Zero, overlay, CancellationToken.None);
        Assert.Empty(removed.Hits);

        SearchOutcome added = FileSearchService.SearchIndex(index, SearchQuery.Parse("new_name"), false, 50, TimeSpan.Zero, overlay, CancellationToken.None);
        Assert.Single(added.Hits);
        Assert.Equal("new_name.txt", added.Hits[0].Entry.Name);

        SearchOutcome changed = FileSearchService.SearchIndex(index, SearchQuery.Parse("changed type:markdown"), false, 50, TimeSpan.Zero, overlay, CancellationToken.None);
        Assert.Single(changed.Hits);
        Assert.Equal(FileKind.Markdown, changed.Hits[0].Entry.Kind);

        // Overlay can be removed again and the base entry disappears/returns correctly.
        var reverted = overlay.Apply(new FilenameIndexDelta().Remove("", "changed.txt"));
        SearchOutcome none = FileSearchService.SearchIndex(index, SearchQuery.Parse("changed"), false, 50, TimeSpan.Zero, reverted, CancellationToken.None);
        Assert.Empty(none.Hits);

        // Materialize overlay into a new snapshot; result matches direct overlay search.
        FilenameIndex compacted = index.ApplyDelta(overlay.ToDelta(), maxEntries: 100);
        SearchOutcome materialized = FileSearchService.SearchIndex(compacted, SearchQuery.Parse("new_name"), false, 50);
        Assert.Single(materialized.Hits);
        Assert.Equal("new_name.txt", materialized.Hits[0].Entry.Name);
    }
}
