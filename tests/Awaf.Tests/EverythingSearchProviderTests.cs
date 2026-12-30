using Awaf.Core;

namespace Awaf.Tests;

public sealed class EverythingSearchProviderTests
{
    [Fact]
    public void SearchGlobal_WithFiltersOrEmptyRoots_DeclinesForBuiltInFallback()
    {
        SearchQuery filtered = SearchQuery.Parse("photo type:image", new DateTime(2026, 1, 1));
        var withFilter = EverythingSearchProvider.SearchGlobal([@"C:\"], filtered, false, 50, null);
        Assert.False(withFilter.Succeeded);
        Assert.False(withFilter.UsedEverything);
        Assert.Null(withFilter.Outcome);

        SearchQuery plain = SearchQuery.Parse("photo", new DateTime(2026, 1, 1));
        var noRoots = EverythingSearchProvider.SearchGlobal([], plain, false, 50, null);
        Assert.False(noRoots.Succeeded);
        Assert.False(noRoots.UsedEverything);

        var empty = EverythingSearchProvider.SearchGlobal([@"C:\"], SearchQuery.Empty, false, 50, null);
        Assert.False(empty.Succeeded);
        Assert.False(empty.UsedEverything);
    }
}
