using Awaf.App;
using Awaf.Core;

namespace Awaf.Tests;

public sealed class TabActionsTests
{
    [Fact]
    public async Task TabRename_Duplicate_Pin_CloseOthers_AndMenuLifecycle()
    {
        using var ws = new TempWorkspace("tab-actions");
        string a = ws.Dir("Orbit Project");
        string b = ws.Dir("Second");
        ws.Write("Orbit Project/file.txt", "x");
        using var store = new AwafStore(persist: false, restoreSession: false, autoLoad: false);
        Assert.True(await store.NavigateAsync(a));
        Assert.Equal("Orbit Project", store.ActiveTabModel.Title);

        store.PromptRenameTab(0);
        Assert.Equal(DialogKind.Prompt, store.Dialog.Peek()?.Kind);
        await store.SubmitDialogAsync("项目资料");
        Assert.Null(store.Dialog.Peek());
        Assert.Equal("项目资料", store.ActiveTabModel.Title);
        Assert.Equal("项目资料", store.ActiveTabModel.CustomTitle);

        await store.DuplicateTabAsync(0);
        Assert.Equal(2, store.Tabs.Count);
        Assert.Equal(1, store.ActiveTab.Peek());
        Assert.Equal(a, store.ActiveTabModel.Location);
        Assert.Equal("项目资料", store.ActiveTabModel.Title);

        // An empty name (or the automatic title) clears the custom title on the duplicated tab only.
        store.PromptRenameTab(1);
        await store.SubmitDialogAsync("   ");
        Assert.Equal("Orbit Project", store.ActiveTabModel.Title);
        Assert.Null(store.ActiveTabModel.CustomTitle);
        Assert.Equal("项目资料", store.Tabs[0].Title);

        Assert.Equal("固定当前标签页", store.TogglePinTabLabel());
        store.TogglePinTab(1);
        Assert.True(store.Tabs[1].Pinned);
        Assert.Equal("取消固定当前标签页", store.TogglePinTabLabel());

        await store.NewTabAsync();
        Assert.Equal(3, store.Tabs.Count);
        Assert.True(await store.NavigateAsync(b));
        await store.CloseOtherTabsAsync(1);
        Assert.Single(store.Tabs);
        Assert.Equal(0, store.ActiveTab.Peek());
        Assert.Equal(a, store.ActiveTabModel.Location);
        // The kept tab was index 1, whose custom title had been cleared earlier.
        Assert.Equal("Orbit Project", store.ActiveTabModel.Title);
        Assert.Null(store.ActiveTabModel.CustomTitle);

        // Entering the automatic name restores the default title.
        store.PromptRenameTab(0);
        await store.SubmitDialogAsync("Orbit Project");
        Assert.Null(store.ActiveTabModel.CustomTitle);
        Assert.Equal("Orbit Project", store.ActiveTabModel.Title);

        store.OpenTabMenu(0, 100, 120);
        Assert.Equal(0, store.TabMenu.Peek()?.TabIndex);
        store.CloseTabMenu();
        Assert.Null(store.TabMenu.Peek());
    }
}
