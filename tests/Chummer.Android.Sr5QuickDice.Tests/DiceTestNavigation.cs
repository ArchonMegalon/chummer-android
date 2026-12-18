using System.Reflection;
using Microsoft.Maui;
using Microsoft.Maui.Controls.Internals;

namespace Chummer.Android.Native;

/// <summary>Portable MAUI navigation adapter. Exercises the product action without a device.</summary>
internal sealed class DiceTestNavigation(Application application, ContentPage source) : INavigation
{
    private readonly List<Page> _modals = [];
    internal bool HoldNextPush { get; set; }
    private Page? _pending;
    private TaskCompletionSource? _pushed;
    public IReadOnlyList<Page> ModalStack => _modals;
    public IReadOnlyList<Page> NavigationStack => [source];

    internal static (PlayPage Page, DiceTestNavigation Navigation) Open(RunnerSessionCoordinator coordinator)
    {
        var shell = new Shell();
        var application = new DiceTestApplication(shell);
        var page = new PlayPage(coordinator);
        shell.Items.Add(new ShellContent { Content = page });
        ((IApplication)application).CreateWindow(null);
        var navigation = new DiceTestNavigation(application, page);
        ((NavigationProxy)page.Navigation).Inner = navigation;
        page.Rebuild();
        return (page, navigation);
    }

    internal static (TablePage Page, DiceTestNavigation Navigation) OpenTable()
    {
        var shell = new Shell();
        var application = new DiceTestApplication(shell);
        var page = new TablePage { Content = new Label { Text = "Unsent draft" } };
        shell.Items.Add(new ShellContent { Content = page });
        ((IApplication)application).CreateWindow(null);
        var navigation = new DiceTestNavigation(application, page);
        ((NavigationProxy)page.Navigation).Inner = navigation;
        return (page, navigation);
    }

    internal sealed class TablePage : ContentPage, ISr5QuickDiceHost
    {
        private View? _table;

        public bool TryShowDiceResult(View result, Action dismiss)
        {
            _table = Content;
            Content = result;
            return true;
        }

        public void HideDiceResult(View result, bool ownerCurrent)
        {
            if (!ReferenceEquals(Content, result)) throw new Exception("Retired a different result.");
            Content = ownerCurrent ? _table : null;
            _table = null;
        }
    }

    public Task PushModalAsync(Page page) => PushModalAsync(page, true);
    public Task PushModalAsync(Page page, bool animated)
    {
        Lifecycle(source, "OnDisappearing");
        if (HoldNextPush)
        {
            HoldNextPush = false;
            _pending = page;
            _pushed = new(TaskCreationOptions.RunContinuationsAsynchronously);
            return _pushed.Task;
        }
        AddModal(page);
        return Task.CompletedTask;
    }

    private void AddModal(Page page)
    {
        _modals.Add(page);
        ((NavigationProxy)page.Navigation).Inner = this;
        Lifecycle(page, "OnAppearing");
    }

    internal void CompletePendingPush()
    {
        AddModal(_pending!);
        _pending = null;
        _pushed!.SetResult();
    }

    internal void HideResult() => Lifecycle(_modals[^1], "OnDisappearing");
    internal void RestoreResult() => Lifecycle(_modals[^1], "OnAppearing");

    public Task<Page> PopModalAsync() => PopModalAsync(true);
    public Task<Page> PopModalAsync(bool animated)
    {
        var page = _modals[^1];
        Lifecycle(page, "OnDisappearing");
        _modals.RemoveAt(_modals.Count - 1);
        Lifecycle(source, "OnAppearing");
        // MAUI's Window forwards this notification to Application in the device host.
        typeof(Application).GetMethod("NotifyOfWindowModalEvent", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(application, [new ModalPoppedEventArgs(page)]);
        return Task.FromResult(page);
    }

    public void InsertPageBefore(Page page, Page before) => throw new NotSupportedException();
    public void RemovePage(Page page) => throw new NotSupportedException();
    public Task PushAsync(Page page) => throw new NotSupportedException();
    public Task PushAsync(Page page, bool animated) => throw new NotSupportedException();
    public Task<Page> PopAsync() => throw new NotSupportedException();
    public Task<Page> PopAsync(bool animated) => throw new NotSupportedException();
    public Task PopToRootAsync() => throw new NotSupportedException();
    public Task PopToRootAsync(bool animated) => throw new NotSupportedException();

    // SendAppearing defers to the absent native handler in portable MAUI. Deliver
    // the same virtual lifecycle callback directly; never create a device provider.
    private static void Lifecycle(Page page, string method)
        => typeof(Page).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance,
            binder: null, types: Type.EmptyTypes, modifiers: null)!.Invoke(page, null);

    internal static IEnumerable<Element> Descendants(Element element)
    {
        yield return element;
        if (element is IVisualTreeElement tree)
            foreach (var child in tree.GetVisualChildren().OfType<Element>())
                foreach (var descendant in Descendants(child)) yield return descendant;
    }

    internal static T Find<T>(Element root, string id, bool required = true) where T : Element
    {
        var found = Descendants(root).OfType<T>().SingleOrDefault(e => e.AutomationId == id);
        if (found is null && required) throw new Exception("Missing product control " + id);
        return found!;
    }
}
