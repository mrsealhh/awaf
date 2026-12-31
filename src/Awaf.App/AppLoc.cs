using Awaf.Core;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>
/// Reactive UI localization wrapper. Reading <see cref="State"/> / calling <see cref="Loc.T"/> during Build
/// subscribes the component to language changes so the whole tree rebuilds when the language switches.
/// </summary>
public static class AppLoc
{
    public static State<AppLanguage> LanguageState { get; } = CreateLanguageState();

    static State<AppLanguage> CreateLanguageState()
    {
        var previousThread = Reactive.CurrentThreadDispatcher;
        var previousDefault = Reactive.DefaultDispatcher;
        Reactive.CurrentThreadDispatcher = null;
        Reactive.DefaultDispatcher = null;
        try
        {
            return new State<AppLanguage>(Awaf.Core.Loc.FallbackCurrent);
        }
        finally
        {
            Reactive.CurrentThreadDispatcher = previousThread;
            Reactive.DefaultDispatcher = previousDefault;
        }
    }

    public static void Initialize()
    {
        _ = LanguageState.Value;
        Awaf.Core.Loc.CurrentProvider = static () => LanguageState.Value;
    }

    public static void Set(AppLanguage language)
    {
        Awaf.Core.Loc.SetLanguage(language);
        LanguageState.Value = language;
    }
}
