using Awaf.App;
using Awaf.Core;

namespace Awaf.Tests;

public sealed class UncPathTests
{
    [Theory]
    [InlineData(@"\\10.18.172.56", @"\\10.18.172.56")]
    [InlineData(@"\\10.18.172.56\", @"\\10.18.172.56")]
    [InlineData("//10.18.172.56", @"\\10.18.172.56")]
    [InlineData(@"\\fileserver\share", @"\\fileserver\share")]
    [InlineData("//fileserver/share/", @"\\fileserver\share")]
    [InlineData(@"\\fileserver\share\docs\2026\", @"\\fileserver\share\docs\2026")]
    public void TryNormalize_CanonicalizesServerRootShareAndFolders(string input, string expected)
    {
        Assert.True(UncPath.TryNormalize(input, out string normalized, out string error), error);
        Assert.Equal(expected, normalized);
    }

    [Theory]
    [InlineData("")]
    [InlineData(@"\\")]
    [InlineData("//")]
    [InlineData(@"\server\share")]
    [InlineData(@"\\server\bad:share")]
    public void TryNormalize_RejectsMalformedUnc(string input)
    {
        Assert.False(UncPath.TryNormalize(input, out _, out string error));
        Assert.NotEqual("", error);
    }

    [Fact]
    public void ServerRoot_And_ShareRoot_AreParsed()
    {
        Assert.True(UncPath.IsServerRoot(@"\\10.18.172.56", out string server));
        Assert.Equal("10.18.172.56", server);
        Assert.False(UncPath.IsServerRoot(@"\\10.18.172.56\share"));

        Assert.True(UncPath.IsShareRoot(@"\\10.18.172.56\share"));
        Assert.False(UncPath.IsShareRoot(@"\\10.18.172.56\share\docs"));
        Assert.True(UncPath.IsUnc(@"\\10.18.172.56\share\docs"));

        Assert.True(UncPath.TryParse(@"\\10.18.172.56\share\docs\2026", out string parsedServer, out string share, out string[] segments));
        Assert.Equal("10.18.172.56", parsedServer);
        Assert.Equal("share", share);
        Assert.Equal(["docs", "2026"], segments);
    }

    [Fact]
    public void PathUtil_HandlesServerRootAndUncCrumbs()
    {
        Assert.True(PathUtil.TryNormalize(@"\\10.18.172.56", null, out string root, out _));
        Assert.Equal(@"\\10.18.172.56", root);
        Assert.Equal("10.18.172.56", PathUtil.GetDisplayName(root));
        Assert.Equal("", PathUtil.GetParent(root));
        Assert.True(PathUtil.IsDriveRoot(root));

        Assert.True(PathUtil.TryNormalize(@"\\10.18.172.56\share\docs", null, out string shareFolder, out _));
        Assert.Equal("docs", PathUtil.GetDisplayName(shareFolder));
        Assert.Equal(@"\\10.18.172.56\share", PathUtil.GetParent(shareFolder));
        Assert.Equal(@"\\10.18.172.56", PathUtil.GetParent(PathUtil.GetParent(shareFolder)));
        Assert.Equal("share", PathUtil.GetDisplayName(@"\\10.18.172.56\share"));

        var crumbs = PathUtil.SplitSegments(shareFolder);
        Assert.Equal(["10.18.172.56", "share", "docs"], crumbs.Select(c => c.Label).ToArray());
        Assert.Equal([@"\\10.18.172.56", @"\\10.18.172.56\share", @"\\10.18.172.56\share\docs"], crumbs.Select(c => c.Path).ToArray());

        var serverCrumbs = PathUtil.SplitSegments(root);
        Assert.Single(serverCrumbs);
        Assert.Equal(@"\\10.18.172.56", serverCrumbs[0].Path);
    }

    [Fact]
    public void NetworkShareService_RejectsMissingServer()
    {
        var result = NetworkShareService.EnumerateShares(@"\\");
        Assert.False(result.Success);
        Assert.NotEqual("", result.Error);
    }

    [Fact]
    public void Headless_Home_ShowsEditableAddressBar()
    {
        AwAUI.UI.Reactive.CurrentThreadDispatcher = null;
        AwAUI.UI.Reactive.DefaultDispatcher = null;
        using var ws = new TempWorkspace("home-address-bar");
        string folder = ws.Dir("Docs");
        using var store = new AwafStore(persist: false, restoreSession: false, autoLoad: false);
        using var app = HeadlessApp.Start(store);

        Assert.True(store.IsHome);
        var input = app.RequireById("address-input");
        Assert.Equal("地址栏", input.GetAttribute("aria-label"));

        app.Click(input);
        app.Pump(1);
        app.SendText(@"\\10.18.172.56");
        app.Pump(2);
        Assert.Equal(@"\\10.18.172.56", store.AddressDraft.Peek());

        // Escape clears the draft and keeps the home dashboard.
        store.CancelEditAddress();
        app.Pump(2);
        Assert.Equal("", store.AddressDraft.Peek());
        Assert.True(store.IsHome);
        Assert.NotNull(app.FindById("address-input"));

        Assert.True(app.Navigate(folder));
        app.Pump(3);
        Assert.False(store.IsHome);
        Assert.Null(app.FindById("address-input"));

        Assert.True(app.Navigate(Locations.Home));
        app.Pump(3);
        Assert.True(store.IsHome);
        Assert.NotNull(app.FindById("address-input"));
        Assert.Equal(0, app.ErrorCount);
    }
}
