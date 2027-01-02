using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Chummer.Android.Native;
using Chummer.Contracts.Characters;

internal static class Bootstrap
{
    private static Task<int> Main()
    {
        // Optional retained assemblies let this exact-page harness run without rebuilding Core/Android.
        if (Environment.GetEnvironmentVariable("CHUMMER_MANAGED_REFERENCES") is { Length: > 0 } root)
            AssemblyLoadContext.Default.Resolving += (_, name) =>
            {
                string path = Path.Combine(root, name.Name + ".dll");
                return File.Exists(path) ? AssemblyLoadContext.Default.LoadFromAssemblyPath(path) : null;
            };
        return StartAsync();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Task<int> StartAsync() => Program.RunAsync();
}

internal static partial class Program
{
    internal static async Task<int> RunAsync()
    {
        int failures = 0, count = 0;
        foreach (string culture in new[] { "en", "de", "es" })
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
            await Case($"{culture}: contacts show only eligible actions and retain read-only details",
                () => OnContactsUiThreadAsync(ContactActionAvailabilityAsync));
            foreach (bool identityEditable in new[] { false, true })
                await Case($"{culture}: contact draft preserves field eligibility (identity={identityEditable})",
                    () => OnContactsUiThreadAsync(() => ContactDraftEligibilityAsync(identityEditable)));
            await Case($"{culture}: interrupted contact save keeps recovery on the refreshed runner",
                () => OnContactsUiThreadAsync(InterruptedContactSaveAsync));
            await Case($"{culture}: contacts refuse a saved revision from a stale activation",
                () => OnContactsUiThreadAsync(StaleContactActivationAsync));
            foreach (bool confirmed in new[] { false, true })
                await Case($"{culture}: pending contacts retain only recovery (confirmed={confirmed})",
                    () => OnContactsUiThreadAsync(() => ContactPendingActionsAsync(confirmed)));
            foreach (bool confirmed in new[] { false, true })
                await Case($"{culture}: contacts recover without a projection (confirmed={confirmed})",
                    () => OnContactsUiThreadAsync(() => ContactJournalRecoveryAsync(confirmed)));
            foreach (string route in new[] { "spell", "complex form", "complex form recovery" })
                await Case($"{culture}: {route} result before catalog refresh",
                    () => OnContactsUiThreadAsync(() => LearningSavedBeforeRefreshAsync(route)));
            foreach (bool beforeTop in new[] { false, true })
                await Case($"{culture}: initial spell cancellation (before top={beforeTop})",
                    () => OnContactsUiThreadAsync(() => SpellInitialCancellationAsync(beforeTop)));
            foreach (bool edit in new[] { false, true })
                foreach (string recovery in new[] { "clear", "unknown", "pending" })
                    await Case($"{culture}: {(edit ? "edit" : "add")} preview failure / {recovery} journal",
                        () => PreviewFailureRetainsDraftAsync(edit, recovery));
            foreach (string failure in new[] { "list", "actions", "actions-null" })
                await Case($"{culture}: saved mutation / {failure} failure / read-only retry",
                    () => SavedReadFailureAsync(failure));
            await Case($"{culture}: initial list read failure / retry", () => InitialReadFailureAsync(false));
            await Case($"{culture}: initial actions read failure / retry", () => InitialReadFailureAsync(true));
            await Case($"{culture}: lifestyle save followed by a failed read and reload", LifestyleSaveAsync);
            await Case($"{culture}: lifestyle initial read failure and reload", LifestyleReadAsync);
            await Case($"{culture}: lifestyle pending result never displays as saved", LifestylePendingAsync);
            await Case($"{culture}: lifestyle change did not apply", LifestyleNotAppliedAsync);
            await Case($"{culture}: saved payment survives list failure and read-only reload", PaymentSavedConfirmAsync);
            await Case($"{culture}: recovered payment survives payment-state failure", PaymentSavedRecoveryAsync);
            foreach (string read in new[] { "payment", "list" })
                await Case($"{culture}: refused payment survives {read} refresh failure", () => PaymentNotAppliedAsync(read));
            await Case($"{culture}: uncertain payment stays pending without another write", PaymentPendingAsync);
            await Case($"{culture}: failed payment preparation followed by fresh journal read", PaymentPreparationFailureAsync);
            await Case($"{culture}: unknown payment state clears after read-only reload", PaymentInitialReadFailureAsync);
            foreach (var kind in GearKinds)
            {
                await Case($"{culture}: gear {kind} duplicate labels, reordered chooser and retired review",
                    () => OnContactsUiThreadAsync(() => GearDuplicateItemsAsync(kind)));
                foreach (var outcome in new[] { CareerGearSaleStatus.Saved, CareerGearSaleStatus.NotApplied })
                    await Case($"{culture}: gear {kind} {outcome} before stopped inventory wait",
                        () => OnContactsUiThreadAsync(() => GearStopInventoryWaitAsync(kind, outcome)));
                foreach (string refresh in new[] { "throw", "missing", "success" })
                    await Case($"{culture}: gear {kind} saved / {refresh} catalog / read-only retry",
                        () => GearSavedAsync(kind, refresh));
                foreach (var status in new[] { CareerGearSaleStatus.Pending, CareerGearSaleStatus.NotApplied })
                    await Case($"{culture}: gear {kind} {status} never displays success",
                        () => GearUnsuccessfulAsync(kind, status));
            }
            await Case($"{culture}: gear descriptors use only available saved evidence", GearDisplayEvidenceAsync);
        }
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        foreach (string change in new[] { "render", "owner", "workspace", "revision", "covered", "modal", "departure", "return" })
            await Case($"retained contact Add/Edit/Remove / {change}",
                () => OnContactsUiThreadAsync(() => RetainedContactActionsAsync(change)));
        foreach (bool actionsRead in new[] { false, true })
        {
            string read = actionsRead ? "actions" : "list";
            await Case($"held initial contacts {read} read shares navigation and renders loading",
                () => OnContactsUiThreadAsync(() => HeldContactsAppearanceAsync(actionsRead)));
            foreach (bool failure in new[] { false, true })
                await Case($"contacts Close and return during held {read} read (stale failure={failure})",
                    () => OnContactsUiThreadAsync(() => HeldContactsReturnAsync(actionsRead, failure)));
        }
        foreach (string change in new[] { "owner", "workspace", "revision", "departure" })
            await Case($"retained contact draft / {change} during reload", () => RetainedDraftChangeAsync(change));
        foreach (string change in new[] { "owner", "workspace" })
        {
            foreach (bool actionsRead in new[] { false, true })
            {
                string read = actionsRead ? "actions" : "list";
                await Case($"{change} switch while {read} reload is pending", () => IdentityChangeAsync(change, false, actionsRead));
                await Case($"{change} switch then failing {read} reload", () => IdentityChangeAsync(change, true, actionsRead));
            }
        }
        await Case("spell read failure and retry", SpellReadRetryAsync);
        await Case("spell chooser paging, filters and detached rows", SpellChooserAsync);
        await Case("spell review date, cancellation and exact confirmation", SpellReviewAsync);
        foreach (bool beforeTop in new[] { false, true })
            foreach (bool held in new[] { false, true })
                await Case($"spell navigation (before top={beforeTop}, held={held})",
                    () => OnContactsUiThreadAsync(() => SpellNavigationAsync(beforeTop, held)));
        await Case("spell navigation preserves active preview", () => OnContactsUiThreadAsync(SpellNavigationDuringPreviewAsync));
        foreach (bool reenter in new[] { false, true })
            foreach (bool failure in new[] { false, true })
                await Case($"spell departure (reentry={reenter}, late failure={failure})",
                    () => OnContactsUiThreadAsync(() => SpellDepartureAsync(reenter, failure)));
        foreach (string change in new[] { "owner", "workspace", "revision" })
            await Case($"spell identity change / {change}", () => OnContactsUiThreadAsync(() => SpellIdentityChangeAsync(change)));
        foreach (string change in new[] { "owner", "workspace", "revision" })
            await Case($"complex form return before navigation attachment / {change}",
                () => OnContactsUiThreadAsync(() => ComplexFormReturnBeforeAttachmentAsync(change)));
        await Case("complex form read failure and retry", ComplexFormReadRetryAsync);
        await Case("complex form chooser paging, filters and detached rows", ComplexFormChooserAsync);
        await Case("complex form review date, retained input, cancellation and exact confirmation", ComplexFormReviewAsync);
        await Case("departure during reload rejects late completion", DepartureAsync);
        foreach (var selection in new[] { "owner", "workspace", "revision", "departure" })
            await Case($"lifestyle {selection} change during reload", () => LifestyleStaleAsync(selection));
        foreach (string selection in new[] { "owner", "workspace", "revision", "departure" })
            foreach (string read in new[] { "payment", "list" })
                foreach (bool failure in new[] { false, true })
                    await Case($"payment {selection} change during {read} reload (failure={failure})",
                        () => PaymentStaleReloadAsync(selection, read, failure));
        await Case("payment receipt does not follow a newer runner revision on reload", PaymentRevisionReloadAsync);
        foreach (var kind in GearKinds)
            foreach (bool failure in new[] { false, true })
                await Case($"gear {kind} owner switch during reload (failure={failure})",
                    () => GearOwnerSwitchAsync(kind, failure));
        foreach (var kind in GearKinds)
            await Case($"{kind} reopens without a damaged selection and retains pending work",
                () => DamagedGearSelectionAsync(kind));
        Console.WriteLine($"RESULT: {count - failures}/{count} passed; {failures} failed.");
        return failures == 0 ? 0 : 1;

        async Task Case(string name, Func<Task> run)
        {
            ++count;
            try { await run(); Console.WriteLine("PASS " + name); }
            catch (Exception error) { ++failures; Console.WriteLine("FAIL " + name + ": " + error.Message); }
        }
    }

    // Android resumes page awaits on its UI context. A console runner otherwise lets
    // appearance and both navigation callbacks mutate the same MAUI tree in parallel.
    // Pump callbacks on this thread; already completed reads still complete inline.
    private static Task OnContactsUiThreadAsync(Func<Task> test)
    {
        var previous = SynchronizationContext.Current;
        using var context = new ContactsUiContext();
        SynchronizationContext.SetSynchronizationContext(context);
        try
        {
            var task = test();
            _ = task.ContinueWith(_ => context.Complete(), CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            context.Drain();
            task.GetAwaiter().GetResult();
            return Task.CompletedTask;
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
    }

    private sealed class ContactsUiContext : SynchronizationContext, IDisposable
    {
        private readonly System.Collections.Concurrent.BlockingCollection<(SendOrPostCallback Callback, object? State)> _callbacks = new();
        public override void Post(SendOrPostCallback callback, object? state) => _callbacks.Add((callback, state));
        internal void Complete() => _callbacks.CompleteAdding();
        internal void Drain()
        {
            foreach (var (callback, state) in _callbacks.GetConsumingEnumerable()) callback(state);
        }
        public void Dispose() => _callbacks.Dispose();
    }

    private static async Task<CareerContactsPage> OpenAsync(RunnerSessionCoordinator coordinator)
    {
        var page = new CareerContactsPage(coordinator, coordinator.Current);
        _ = new Microsoft.Maui.Controls.NavigationPage(page);
        Lifecycle(page, "OnAppearing");
        await page.AppearanceRead.WaitAsync(TimeSpan.FromSeconds(5));
        await page.CompleteInitialNavigationAsync();
        Equal(1, coordinator.ListReadCount, "initial appearance/navigation must share one list read");
        return page;
    }

    private static TaskCompletionSource HoldContactsRead(RunnerSessionCoordinator coordinator,
        bool actionsRead, string name)
    {
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var screen = new CareerContactsScreen(coordinator.Current,
            new(1, [RunnerSessionCoordinator.Contact(name)]));
        if (actionsRead)
        {
            coordinator.ListReads.Enqueue(() => screen);
            coordinator.AsyncActionsReads.Enqueue(async () => { await held.Task; return new(screen, null); });
        }
        else coordinator.AsyncListReads.Enqueue(async () => { await held.Task; return screen; });
        return held;
    }

    private static Microsoft.Maui.Controls.Button AssertContactsLoading(CareerContactsPage page)
    {
        var loading = Find<Microsoft.Maui.Controls.ActivityIndicator>(page, "sr5-career-contacts-loading");
        Check(loading.IsVisible && loading.IsRunning, "pending appearance shows running progress");
        var close = Button(page, "sr5-career-contacts-close");
        Check(close.IsVisible && close.IsEnabled, "Close remains visible and enabled during the read");
        Equal(PhoneStrings.Get("CommonClose", "Close"), close.Text!, "Close has its accessible localized label");
        Check(!Views(page).Any(x => x.AutomationId is "sr5-career-contacts-add"
            or "sr5-career-contacts-reload" or "sr5-career-contacts-unavailable"
            or "sr5-career-contacts-mutations-unavailable"), "pending read is not rendered as unavailable");
        return close;
    }

    private static async Task CloseContactsAsync(CareerContactsPage page,
        Microsoft.Maui.Controls.NavigationPage navigation, Microsoft.Maui.Controls.Button close)
    {
        // Close bypasses the action gate. Observe the real stack/current-page change;
        // the headless NavigationPage has no native handler to report Popped.
        var stack = navigation.Navigation.NavigationStack;
        int remaining = stack.Count - 1;
        var destination = stack[^2];
        var popped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void ObservePop()
        {
            if (ReferenceEquals(navigation.CurrentPage, destination)
                && navigation.Navigation.NavigationStack.Count == remaining
                && !navigation.Navigation.NavigationStack.Contains(page)) popped.TrySetResult();
        }
        void OnCurrentPageChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(Microsoft.Maui.Controls.NavigationPage.CurrentPage)) ObservePop();
        }
        navigation.PropertyChanged += OnCurrentPageChanged;
        try
        {
            ((Microsoft.Maui.Controls.IButtonController)close).SendClicked();
            ObservePop();
            await popped.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally { navigation.PropertyChanged -= OnCurrentPageChanged; }
        // This headless harness drives lifecycle explicitly, as OpenAsync does.
        Lifecycle(page, "OnDisappearing");
        Check(!navigation.Navigation.NavigationStack.Contains(page), "Close returns to the preceding page");
        Check(!Views(page).OfType<Microsoft.Maui.Controls.Label>().Any(), "departure clears contacts controls");
    }

    private static async Task HeldContactsAppearanceAsync(bool actionsRead)
    {
        var coordinator = new RunnerSessionCoordinator();
        var held = HoldContactsRead(coordinator, actionsRead, "Current contact");
        var page = new CareerContactsPage(coordinator, coordinator.Current);
        var navigation = new Microsoft.Maui.Controls.NavigationPage(new Microsoft.Maui.Controls.ContentPage());
        await navigation.PushAsync(page, animated: false);
        Lifecycle(page, "OnAppearing");
        var appearance = page.AppearanceRead;
        var close = AssertContactsLoading(page);
        var initialNavigation = page.CompleteInitialNavigationAsync();
        var duplicateNavigation = page.CompleteInitialNavigationAsync();
        Check(!appearance.IsCompleted && !initialNavigation.IsCompleted && !duplicateNavigation.IsCompleted,
            "appearance and both navigation callbacks wait for the held read");
        Equal(1, coordinator.ListReadCount, "initial appearance and navigation share one list read");
        Equal(actionsRead ? 1 : 0, coordinator.ActionsReadCount, "only the held read can advance to actions");
        Check(ReferenceEquals(close, AssertContactsLoading(page)), "shared read does not rerender loading controls");

        held.SetResult();
        await Task.WhenAll(appearance, initialNavigation, duplicateNavigation).WaitAsync(TimeSpan.FromSeconds(5));
        Equal(1, coordinator.ListReadCount, "completion cannot reread the list");
        Equal(1, coordinator.ActionsReadCount, "completion reads actions exactly once");
        Check(VisibleText(page).Contains("Current contact"), "current held result becomes visible");
        Check(!Views(page).Any(x => x.AutomationId == "sr5-career-contacts-loading"), "completion removes progress");
        Check(Button(page, "sr5-career-contacts-add").IsEnabled, "completed actions enable editing");
        ((Microsoft.Maui.Controls.IButtonController)close).SendClicked();
        Check(ReferenceEquals(navigation.CurrentPage, page), "detached loading Close cannot pop completed controls");
        await CloseContactsAsync(page, navigation, Button(page, "sr5-career-contacts-close"));
        Equal(0, coordinator.Previews + coordinator.Confirms + coordinator.Recoveries + coordinator.Cancels
            + coordinator.Writes.Count, "appearance and Close never mutate contacts");
    }

    private static async Task HeldContactsReturnAsync(bool actionsRead, bool failure)
    {
        var coordinator = new RunnerSessionCoordinator();
        var oldRead = HoldContactsRead(coordinator, actionsRead, "Stale contact");
        var page = new CareerContactsPage(coordinator, coordinator.Current);
        var navigation = new Microsoft.Maui.Controls.NavigationPage(new Microsoft.Maui.Controls.ContentPage());
        await navigation.PushAsync(page, animated: false);
        Lifecycle(page, "OnAppearing");
        var oldAppearance = page.AppearanceRead;
        var initialNavigation = page.CompleteInitialNavigationAsync();
        var oldClose = AssertContactsLoading(page);
        Check(!initialNavigation.IsCompleted, "the menu callback waits for the current Contacts read");
        await CloseContactsAsync(page, navigation, oldClose);
        await initialNavigation.WaitAsync(TimeSpan.FromSeconds(5));
        Check(!oldRead.Task.IsCompleted && !oldAppearance.IsCompleted,
            "Close releases the menu callback while the old coordinator read is still held");

        var currentRead = HoldContactsRead(coordinator, actionsRead, "Returning contact");
        await navigation.PushAsync(page, animated: false);
        Lifecycle(page, "OnAppearing");
        var currentAppearance = page.AppearanceRead;
        await page.CompleteInitialNavigationAsync().WaitAsync(TimeSpan.FromSeconds(5));
        var currentClose = AssertContactsLoading(page);
        Equal(2, coordinator.ListReadCount, "return starts exactly one fresh list read");
        Equal(actionsRead ? 2 : 0, coordinator.ActionsReadCount, "initial navigation cannot start another return read");
        ((Microsoft.Maui.Controls.IButtonController)oldClose).SendClicked();
        Check(ReferenceEquals(navigation.CurrentPage, page), "previous appearance's Close cannot pop the returned page");

        if (failure) oldRead.SetException(new IOException("private stale appearance error"));
        else oldRead.SetResult();
        await oldAppearance.WaitAsync(TimeSpan.FromSeconds(5));
        Check(!currentAppearance.IsCompleted, "stale completion cannot complete the return read");
        Check(ReferenceEquals(currentClose, AssertContactsLoading(page)), "stale completion cannot replace current controls");
        Check(!VisibleText(page).Contains("Stale contact") && !VisibleText(page).Contains("private"),
            "stale completion cannot restore old contacts or diagnostics");
        Equal(2, coordinator.ListReadCount, "stale completion cannot restart reads");
        Equal(actionsRead ? 2 : 0, coordinator.ActionsReadCount, "stale list completion cannot request actions");

        await CloseContactsAsync(page, navigation, currentClose);
        currentRead.SetResult();
        await currentAppearance.WaitAsync(TimeSpan.FromSeconds(5));
        Check(!Views(page).OfType<Microsoft.Maui.Controls.Label>().Any(), "late return completion keeps departed page cleared");

        await navigation.PushAsync(page, animated: false);
        Lifecycle(page, "OnAppearing");
        Check(page.AppearanceRead.IsCompletedSuccessfully, "unheld return completes synchronously");
        await page.AppearanceRead.WaitAsync(TimeSpan.FromSeconds(5));
        await page.CompleteInitialNavigationAsync();
        Equal(3, coordinator.ListReadCount, "next synchronous appearance still reads once");
        Equal(actionsRead ? 3 : 1, coordinator.ActionsReadCount, "only admitted list results request actions");
        Check(VisibleText(page).Contains("Before save"), "synchronous return displays current contacts");
        Check(!Views(page).Any(x => x.AutomationId == "sr5-career-contacts-loading"), "synchronous return leaves no progress");
        Check(Button(page, "sr5-career-contacts-add").IsEnabled, "synchronous return retains available actions");
        ((Microsoft.Maui.Controls.IButtonController)currentClose).SendClicked();
        Check(ReferenceEquals(navigation.CurrentPage, page), "detached return Close cannot pop a later appearance");
        await CloseContactsAsync(page, navigation, Button(page, "sr5-career-contacts-close"));
        Equal(0, coordinator.Previews + coordinator.Confirms + coordinator.Recoveries + coordinator.Cancels
            + coordinator.Writes.Count, "return and stale completion never mutate contacts");
    }

    private static async Task ContactActionAvailabilityAsync()
    {
        var coordinator = new RunnerSessionCoordinator();
        CharacterContactSummary[] contacts =
        [
            RunnerSessionCoordinator.Contact("Editable contact"),
            RunnerSessionCoordinator.Contact("Nondeletable contact") with { CanDelete = false },
            RunnerSessionCoordinator.Contact("Protected identity") with { IdentityEditable = false },
            RunnerSessionCoordinator.Contact("Unverified ratings") with
                { EditSemanticsExact = false, CustomName = "Custom unverified", GroupName = "Read-only group" },
            RunnerSessionCoordinator.Contact("Invalid identity") with { Guid = "not-a-guid" },
            RunnerSessionCoordinator.Contact("Empty identity") with { Guid = Guid.Empty.ToString() },
            RunnerSessionCoordinator.Contact("Missing identity") with { Guid = "" }
        ];
        coordinator.ListReads.Enqueue(() => new(coordinator.Current, new(contacts.Length, contacts)));
        var page = await OpenAsync(coordinator);
        Check(Button(page, "sr5-career-contacts-add").IsEnabled, "available contact actions retain Add");
        for (int index = 0; index < contacts.Length; index++)
        {
            string suffix = index.ToString(CultureInfo.InvariantCulture);
            var contact = contacts[index];
            var details = Views(Find<Microsoft.Maui.Controls.VerticalStackLayout>(page, "sr5-career-contact-" + suffix))
                .OfType<Microsoft.Maui.Controls.Label>().Select(label => label.Text).ToArray();
            Check(new[] { contact.Name, contact.CustomName, contact.Role, contact.Location, contact.GroupName, contact.Notes }
                    .Where(value => !string.IsNullOrWhiteSpace(value)).All(details.Contains),
                "read-only contact details survive unavailable editing");
            AssertContactAction(page, "sr5-career-contact-edit-" + suffix, index < 3);
            AssertContactAction(page, "sr5-career-contact-remove-" + suffix, index is 0 or 2);
            if (index == 3)
            {
                Equal(Sr5CareerFlowStrings.Text("This contact's ratings could not be verified."),
                    Find<Microsoft.Maui.Controls.Label>(page, "sr5-career-contact-ratings-unavailable-" + suffix).Text!,
                    "unverified ratings keep their explanation");
                Check(!Views(page).Any(x => x.AutomationId == "sr5-career-contact-connection-" + suffix
                    || x.AutomationId == "sr5-career-contact-loyalty-" + suffix), "unverified ratings are not presented as facts");
            }
            else
            {
                Check(Find<Microsoft.Maui.Controls.Label>(page, "sr5-career-contact-connection-" + suffix).IsVisible
                    && Find<Microsoft.Maui.Controls.Label>(page, "sr5-career-contact-loyalty-" + suffix).IsVisible,
                    "verified ratings remain readable even without a usable identity");
            }
        }
        await ClickAsync(page, Button(page, "sr5-career-contact-remove-0"));
        Equal(new CharacterCareerContactChange(Guid.Parse(contacts[0].Guid), CharacterCareerContactChangeKind.Remove),
            coordinator.PreviewChanges.Single(), "eligible Remove previews the exact original identity");
        await ClickAsync(page, Button(page, "sr5-career-contact-cancel-review"));
        await ClickAsync(page, Button(page, "sr5-career-contacts-add"));
        Check(Button(page, "sr5-career-contact-preview").IsEnabled, "eligible Add opens an editable draft");
        await ClickAsync(page, Button(page, "sr5-career-contact-cancel-draft"));
        Equal(0, coordinator.Confirms + coordinator.Writes.Count, "viewing and canceling never saves a change");

        var empty = new RunnerSessionCoordinator();
        empty.ListReads.Enqueue(() => new(empty.Current, new(0, [])));
        var emptyPage = await OpenAsync(empty);
        Check(Find<Microsoft.Maui.Controls.Label>(emptyPage, "sr5-career-contacts-empty").IsVisible,
            "an available empty list retains its explanation");
        AssertContactAction(emptyPage, "sr5-career-contacts-add", true);
    }

    private static async Task ContactDraftEligibilityAsync(bool identityEditable)
    {
        var coordinator = new RunnerSessionCoordinator();
        var contact = RunnerSessionCoordinator.Contact("Protected contact") with
        {
            IdentityEditable = identityEditable, CanDelete = false,
            ConnectionEditable = !identityEditable, LoyaltyEditable = identityEditable,
            GroupEditable = !identityEditable, FamilyEditable = identityEditable, BlackmailEditable = !identityEditable
        };
        coordinator.ListReads.Enqueue(() => new(coordinator.Current, new(1, [contact])));
        var page = await OpenAsync(coordinator);
        await ClickAsync(page, Button(page, "sr5-career-contact-edit-0"));
        var identity = new CharacterCareerContactIdentity("Edited name", "Edited role", "Edited location", "Edited notes",
            "Edited custom name", "Edited metatype", "Edited gender", "Edited age", "Edited type", "Edited payment",
            "Edited hobbies", "Edited personal life", "Edited group name");
        foreach (var field in new[]
        {
            ("name", identity.Name), ("role", identity.Role), ("location", identity.Location), ("notes", identity.Notes),
            ("custom-name", identity.CustomName), ("metatype", identity.Metatype), ("gender", identity.Gender),
            ("age", identity.Age), ("contact-type", identity.ContactType), ("payment", identity.PreferredPayment),
            ("hobbies", identity.HobbiesVice), ("personal-life", identity.PersonalLife), ("group-name", identity.GroupName)
        })
        {
            var entry = Find<Microsoft.Maui.Controls.Entry>(page, "sr5-career-contact-draft-" + field.Item1);
            Equal(identityEditable, entry.IsEnabled, "identity field retains its exact eligibility");
            entry.Text = field.Item2; // Programmatic/retained input must also respect the disabled gate.
        }
        foreach (var field in new[] { ("connection", "4", !identityEditable), ("loyalty", "5", identityEditable) })
        {
            var entry = Find<Microsoft.Maui.Controls.Entry>(page, "sr5-career-contact-draft-" + field.Item1);
            Equal(field.Item3, entry.IsEnabled, "rating field retains its exact eligibility");
            entry.Text = field.Item2;
        }
        foreach (var field in new[] { ("group", !identityEditable), ("family", identityEditable), ("blackmail", !identityEditable) })
        {
            var check = Find<Microsoft.Maui.Controls.CheckBox>(page, "sr5-career-contact-draft-" + field.Item1);
            Equal(field.Item2, check.IsEnabled, "flag field retains its exact eligibility");
            check.IsChecked = true;
        }
        await ClickAsync(page, Button(page, "sr5-career-contact-preview"));
        Equal(new CharacterCareerContactChange(Guid.Parse(contact.Guid), CharacterCareerContactChangeKind.Edit,
            Identity: identityEditable ? identity : null, Connection: identityEditable ? null : 4,
            Loyalty: identityEditable ? 5 : null, IsGroup: identityEditable ? null : true,
            Family: identityEditable ? true : null, Blackmail: identityEditable ? null : true),
            coordinator.PreviewChanges.Single(), "preview preserves supported edits, locked fields and exact identity");
        await ClickAsync(page, Button(page, "sr5-career-contact-cancel-review"));
        Equal(0, coordinator.Confirms + coordinator.Writes.Count, "field editing and preview do not save");
    }

    private static async Task StaleContactActivationAsync()
    {
        var coordinator = new RunnerSessionCoordinator();
        var page = await OpenAsync(coordinator);
        Lifecycle(page, "OnDisappearing");
        coordinator.Current = coordinator.Current with
        {
            Revision = coordinator.Current.Revision + 1,
            ActivationGeneration = coordinator.Current.ActivationGeneration + 1
        };
        Lifecycle(page, "OnAppearing");
        await page.AppearanceRead.WaitAsync(TimeSpan.FromSeconds(5));
        Equal(1, coordinator.ListReadCount, "a stale activation cannot adopt the saved revision or read contacts");
        AssertEditingUnavailable(page);
        Equal(0, coordinator.Writes.Count, "a stale activation cannot send a contact command");
    }

    private static async Task InterruptedContactSaveAsync()
    {
        var coordinator = new RunnerSessionCoordinator { InterruptAfterSave = true };
        var page = await OpenAsync(coordinator);
        await ClickAsync(page, Button(page, "sr5-career-contact-edit-0"));
        Find<Microsoft.Maui.Controls.Entry>(page, "sr5-career-contact-draft-name").Text = "Updated broker";
        await ClickAsync(page, Button(page, "sr5-career-contact-preview"));
        var confirm = Button(page, "sr5-career-contact-confirm");
        await ClickAsync(page, confirm);
        Equal(2, coordinator.ListReadCount, "read the updated projection before offering recovery");
        Check(VisibleText(page).Contains("Updated broker"), "the current revision is visible");
        AssertEditingUnavailable(page);
        var recover = Button(page, "sr5-career-contact-recover");
        await ClickAsync(page, confirm);
        await ClickAsync(page, recover);
        Equal(1, coordinator.Confirms, "a retained confirm button cannot send another command");
        Equal(1, coordinator.Recoveries, "the current page can check the original command");
        Check(coordinator.CheckedPending is { CommandDigest: "confirmed-digest" } pending
            && pending.Command == coordinator.Writes.Single(), "check the exact original pending change");
    }

    private static async Task ContactJournalRecoveryAsync(bool confirmed)
    {
        var coordinator = new RunnerSessionCoordinator();
        var entry = coordinator.Current;
        var request = new CharacterCareerContactsRequest(default, Guid.NewGuid(),
            new(Guid.NewGuid(), CharacterCareerContactChangeKind.Add));
        var binding = new CharacterCareerContactsBinding(entry.OwnerKey, default, entry.Revision,
            "source", "auxiliary", "rules", "runtime", "target");
        var pending = new CareerContactsPending(new(request, binding, ExpectedPreviewDigest: "preview",
            ExplicitlyConfirmed: confirmed), "journal-command", true);
        coordinator.ContactsJournal = pending;
        coordinator.ListReads.Enqueue(() => throw new IOException("private projection failure"));
        var page = await OpenAsync(coordinator);
        AssertEditingUnavailable(page);
        Check(!VisibleText(page).Contains("Before save"), "journal recovery has no contact projection");
        var recover = Button(page, "sr5-career-contact-recover");
        Check(recover.IsEnabled, "journal recovery remains available without contact data");
        Equal(0, coordinator.ActionsReadCount, "journal recovery does not require edit authority");
        await ClickAsync(page, recover);
        Equal(1, coordinator.Recoveries, "journal recovery dispatches once");
        Check(ReferenceEquals(pending, coordinator.CheckedPending), "recover the exact journal command");
        Equal(0, coordinator.Previews + coordinator.Confirms + coordinator.Writes.Count,
            "journal recovery cannot preview, confirm or save");
        Check(confirmed ? coordinator.ContactsJournal == pending : coordinator.ContactsJournal is null,
            "confirmed recovery retains uncertainty; unconfirmed recovery discards the journal");
        await ClickAsync(page, recover);
        Equal(1, coordinator.Recoveries, "retired recovery cannot dispatch again");

        var admitted = await coordinator.LoadCareerContactsRecoveryAsync(coordinator.Current, () => true, default);
        Check(confirmed ? admitted is not null : admitted is null,
            "only a remaining journal command admits another recovery");
        if (confirmed)
        {
            Check(await coordinator.LoadCareerContactsRecoveryAsync(coordinator.Current, () => false, default) is null,
                "inactive page cannot acquire recovery");
            Check(await coordinator.LoadCareerContactsRecoveryAsync(coordinator.Current, () => true,
                new CancellationToken(true)) is null, "canceled page cannot acquire recovery");
            Check(admitted is not null, "confirmed pending command can be read again");
            Check(await coordinator.RecoverCareerContactsAsync(new CareerContactsRecovery(coordinator.Current, pending),
                () => true, default) is null, "fabricated recovery is rejected");
            coordinator.ContactsOwnerContext = (coordinator.Current with { OwnerGeneration = 99 }).Owner;
            Check(await coordinator.LoadCareerContactsRecoveryAsync(coordinator.Current, () => true, default) is null,
                "shell owner context mismatch blocks recovery admission");
            Check(await coordinator.RecoverCareerContactsAsync(admitted!, () => true, default) is null,
                "shell owner context mismatch blocks retained recovery");
            coordinator.ContactsOwnerContext = null;
            coordinator.Current = coordinator.Current with { Revision = coordinator.Current.Revision + 1 };
            Check(await coordinator.RecoverCareerContactsAsync(admitted!, () => true, default) is null,
                "revision drift blocks retained journal recovery");
            var held = new TaskCompletionSource<CareerContactsPending?>(TaskCreationOptions.RunContinuationsAsynchronously);
            coordinator.RecoveryReads.Enqueue(() => held.Task);
            var read = coordinator.LoadCareerContactsRecoveryAsync(coordinator.Current, () => true, default);
            coordinator.Current = coordinator.Current with { OwnerGeneration = coordinator.Current.OwnerGeneration + 1 };
            held.SetResult(pending);
            Check(await read is null, "owner generation change rejects a late journal result");
        }
    }

    private static async Task ContactPendingActionsAsync(bool confirmed)
    {
        var coordinator = new RunnerSessionCoordinator();
        var page = await OpenAsync(coordinator);
        var retained = new[] { Button(page, "sr5-career-contacts-add"), Button(page, "sr5-career-contact-edit-0"),
            Button(page, "sr5-career-contact-remove-0") };
        var request = new CharacterCareerContactsRequest(default, Guid.NewGuid(),
            new(Guid.NewGuid(), CharacterCareerContactChangeKind.Add));
        var binding = new CharacterCareerContactsBinding(coordinator.Current.OwnerKey, default,
            coordinator.Current.Revision, "source", "auxiliary", "rules", "runtime", "target");
        // Presence-only journal fixture: this verifies page availability, not Core command admission.
        var pending = new CareerContactsPending(new(request, binding, ExpectedPreviewDigest: "preview",
            ExplicitlyConfirmed: confirmed), "command", true);
        Lifecycle(page, "OnDisappearing");
        coordinator.ActionsReads.Enqueue(() => new(coordinator.Screen(), pending));
        Lifecycle(page, "OnAppearing");
        await page.AppearanceRead.WaitAsync(TimeSpan.FromSeconds(5));
        AssertEditingUnavailable(page);
        Check(VisibleText(page).Contains("Before save") && VisibleText(page).Contains("Prior runner notes"),
            "pending changes preserve read-only contact details");
        Check(VisibleText(page).Contains(Sr5CareerFlowStrings.Text(confirmed
            ? "A contact change is pending. Check its result before making another change."
            : "An earlier review was not confirmed. Discard it before starting another change.")),
            "pending state retains the recovery explanation");
        var recover = Button(page, "sr5-career-contact-recover");
        Check(recover.IsVisible && recover.IsEnabled, "pending recovery remains actionable");
        Equal(Sr5CareerFlowStrings.Text(confirmed ? "Check contact change" : "Discard unconfirmed review"),
            recover.Text!, "recovery retains its confirmed/unconfirmed meaning");
        int calls = coordinator.Calls.Count;
        foreach (var button in retained) await ClickAsync(page, button);
        Equal(calls, coordinator.Calls.Count, "retired editing controls cannot dispatch during recovery");
        Check(!Views(page).Any(x => x.AutomationId == "sr5-career-contact-draft-name"), "retired Add/Edit cannot open a draft");
        if (confirmed) coordinator.ActionsReads.Enqueue(() => new(coordinator.Screen(), pending));
        await ClickAsync(page, recover);
        if (confirmed)
        {
            AssertEditingUnavailable(page);
            Check(Button(page, "sr5-career-contact-recover").IsEnabled, "unresolved recovery stays available");
        }
        else AssertContactAction(page, "sr5-career-contacts-add", true);
        await ClickAsync(page, recover);
        Equal(1, coordinator.Recoveries, "only the current recovery control dispatches once");
        Equal(0, coordinator.Previews + coordinator.Confirms + coordinator.Cancels + coordinator.Writes.Count,
            "pending rendering and retained edits never start or save another change");
    }

    private static async Task RetainedContactActionsAsync(string change)
    {
        var coordinator = new RunnerSessionCoordinator();
        var page = await OpenAsync(coordinator);
        var retained = new[] { Button(page, "sr5-career-contacts-add"), Button(page, "sr5-career-contact-edit-0"),
            Button(page, "sr5-career-contact-remove-0") };
        switch (change)
        {
            case "render": page.NotifyCoordinatorChanged(); break;
            case "owner": coordinator.Current = coordinator.Current with { OwnerKey = "owner-b" }; break;
            case "workspace": coordinator.Current = coordinator.Current with { Workspace = "workspace-b" }; break;
            case "revision": coordinator.Current = coordinator.Current with { Revision = coordinator.Current.Revision + 1 }; break;
            case "covered": await page.Navigation.PushAsync(new Microsoft.Maui.Controls.ContentPage(), animated: false); break;
            case "modal": await page.Navigation.PushModalAsync(new Microsoft.Maui.Controls.ContentPage(), animated: false); break;
            case "departure": Lifecycle(page, "OnDisappearing"); break;
            case "return":
                Lifecycle(page, "OnDisappearing");
                Lifecycle(page, "OnAppearing");
                await page.AppearanceRead.WaitAsync(TimeSpan.FromSeconds(5));
                break;
        }
        var lastAction = page.LastAction;
        int calls = coordinator.Calls.Count;
        foreach (var button in retained)
        {
            await ClickAsync(page, button);
            Check(ReferenceEquals(lastAction, page.LastAction), "retained action must be rejected before entering the action runner");
        }
        Equal(calls, coordinator.Calls.Count, "retained Add/Edit/Remove cannot dispatch reads or commands");
        Check(!Views(page).Any(x => x.AutomationId == "sr5-career-contact-draft-name"), "retained Add/Edit cannot open a draft");
        Equal(0, coordinator.Writes.Count, "retained actions cannot save");
    }

    private static void AssertContactAction(CareerContactsPage page, string id, bool available)
    {
        var controls = Views(page).OfType<Microsoft.Maui.Controls.Button>().Where(x => x.AutomationId == id).ToArray();
        Equal(available ? 1 : 0, controls.Length, "only available actions are built: " + id);
        if (available) Check(controls[0].IsVisible && controls[0].IsEnabled, "available action is visible and enabled: " + id);
    }

    private static Task PreviewFailureRetainsDraftAsync(bool edit, string recovery) => OnContactsUiThreadAsync(async () =>
    {
        var coordinator = new RunnerSessionCoordinator();
        var page = await OpenAsync(coordinator);
        await ClickAsync(page, Button(page, edit ? "sr5-career-contact-edit-0" : "sr5-career-contacts-add"));
        Find<Microsoft.Maui.Controls.Entry>(page, "sr5-career-contact-draft-name").Text = "Entered name";
        Find<Microsoft.Maui.Controls.Entry>(page, "sr5-career-contact-draft-notes").Text = "Entered notes";
        Find<Microsoft.Maui.Controls.Entry>(page, "sr5-career-contact-draft-connection").Text = "4";
        Find<Microsoft.Maui.Controls.Entry>(page, "sr5-career-contact-draft-loyalty").Text = "3";
        Find<Microsoft.Maui.Controls.Entry>(page, "sr5-career-contact-draft-group-name").Text = "Entered group name";
        foreach (string field in new[] { "group", "family", "blackmail" })
        {
            var check = Find<Microsoft.Maui.Controls.CheckBox>(page, "sr5-career-contact-draft-" + field);
            Check(check.IsEnabled, field + " choice is editable");
            Equal(false, check.IsChecked, field + " fixture starts unselected");
            check.IsChecked = true;
        }
        coordinator.FailNextPreview = true;
        if (recovery != "clear")
            coordinator.ActionsReads.Enqueue(() => throw new IOException("private journal error"));
        var detachedPreview = Button(page, "sr5-career-contact-preview");
        await PreviewWithLateInputsAsync(detachedPreview);
        AssertDraft();
        AssertPreviewChoices(coordinator.PreviewChanges.Single());
        Check(!VisibleText(page).Contains("private"), "preview exception details stay private");
        Equal(0, coordinator.Writes.Count, "failed preview cannot write");
        AssertContactAction(page, "sr5-career-contact-preview", recovery == "clear");
        await ClickAsync(page, detachedPreview);
        Equal(1, coordinator.Previews, "detached preview cannot retry");

        if (recovery != "clear")
        {
            await ClickAsync(page, detachedPreview);
            Equal(1, coordinator.Previews, "retired unavailable preview cannot dispatch");
            Check(Button(page, "sr5-career-contact-cancel-draft").IsEnabled, "unavailable preview retains draft cancellation");
            if (recovery == "pending")
            {
                // Presence-only fixture: page behavior, not Core command admission.
                var request = new CharacterCareerContactsRequest(default, Guid.NewGuid(), coordinator.PreviewChanges.Single());
                var binding = new CharacterCareerContactsBinding(coordinator.Current.OwnerKey, default,
                    coordinator.Current.Revision, "source", "auxiliary", "rules", "runtime", "target");
                var pending = new CareerContactsPending(new(request, binding, ExpectedPreviewDigest: "preview"), "command", true);
                coordinator.ActionsReads.Enqueue(() => new(coordinator.Screen(), pending));
            }
            await ClickAsync(page, Button(page, "sr5-career-contacts-reload"));
        }

        if (recovery == "pending")
        {
            Check(!Views(page).Any(x => x.AutomationId == "sr5-career-contact-preview"),
                "durable review must replace retained draft");
            Check(Button(page, "sr5-career-contact-recover").IsEnabled, "pending review remains accessible");
            AssertEditingUnavailable(page);
            Equal(1, coordinator.Previews, "journal reload never retries preview");
        }
        else
        {
            AssertDraft();
            await PreviewWithLateInputsAsync(Button(page, "sr5-career-contact-preview"));
            Equal(2, coordinator.Previews, "only explicit retry previews again");
            AssertPreviewChoices(coordinator.PreviewChanges[1]);
            Equal(coordinator.PreviewChanges[0], coordinator.PreviewChanges[1],
                "retry retains every field and the original contact identity");
            await ClickAsync(page, Button(page, "sr5-career-contact-cancel-review"));
            Equal(1, coordinator.Cancels, "retried preview can be canceled");
        }
        Equal(0, coordinator.Confirms + coordinator.Recoveries + coordinator.Writes.Count,
            "preview failure and readback cannot confirm, recover or write automatically");
        Check(!VisibleText(page).Contains(Sr5CareerFlowStrings.Format(
            "Contact change saved. Karma change: {0}; nuyen change: {1}.", "-2", "-125")),
            "no saved result is reported");

        void AssertDraft()
        {
            foreach (var entry in Views(page).OfType<Microsoft.Maui.Controls.Entry>())
                Check(entry.IsEnabled, "failed preview restores editable fields");
            foreach (var check in Views(page).OfType<Microsoft.Maui.Controls.CheckBox>())
                Check(check.IsEnabled, "failed preview restores editable flags");
            Equal("Entered name", Find<Microsoft.Maui.Controls.Entry>(page, "sr5-career-contact-draft-name").Text!, "name retained");
            Equal("Entered notes", Find<Microsoft.Maui.Controls.Entry>(page, "sr5-career-contact-draft-notes").Text!, "notes retained");
            Equal("4", Find<Microsoft.Maui.Controls.Entry>(page, "sr5-career-contact-draft-connection").Text!, "connection retained");
            Equal("3", Find<Microsoft.Maui.Controls.Entry>(page, "sr5-career-contact-draft-loyalty").Text!, "loyalty retained");
            Equal("Entered group name", Find<Microsoft.Maui.Controls.Entry>(page, "sr5-career-contact-draft-group-name").Text!, "group name retained");
            foreach (string field in new[] { "group", "family", "blackmail" })
                Equal(true, Find<Microsoft.Maui.Controls.CheckBox>(page, "sr5-career-contact-draft-" + field).IsChecked,
                    field + " choice retained");
        }

        void AssertPreviewChoices(CharacterCareerContactChange change)
        {
            Equal<bool?>(true, change.IsGroup, "preview sends selected Group");
            Equal<bool?>(true, change.Family, "preview sends selected Family");
            Equal<bool?>(true, change.Blackmail, "preview sends selected Blackmail");
            Equal("Entered group name", change.Identity?.GroupName, "preview sends exact group name");
        }

        async Task PreviewWithLateInputsAsync(Microsoft.Maui.Controls.Button preview)
        {
            var oldEntries = Views(page).OfType<Microsoft.Maui.Controls.Entry>().ToArray();
            var oldFlags = Views(page).OfType<Microsoft.Maui.Controls.CheckBox>().ToArray();
            var expectedText = oldEntries.Select(entry => (entry.AutomationId, entry.Text)).ToArray();
            var expectedFlags = oldFlags.Select(check => (check.AutomationId, check.IsChecked)).ToArray();
            var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            coordinator.PreviewWaits.Enqueue(() => held.Task);
            ((Microsoft.Maui.Controls.IButtonController)preview).SendClicked();
            var pending = page.LastAction;
            try
            {
                Check(!pending.IsCompleted, "controlled preview remains pending");
                foreach (var entry in Views(page).OfType<Microsoft.Maui.Controls.Entry>())
                {
                    Check(!entry.IsEnabled, "pending preview freezes every visible text and rating field");
                    entry.Text = "Late input"; // Programmatic callbacks must respect the disabled gate too.
                }
                foreach (var check in Views(page).OfType<Microsoft.Maui.Controls.CheckBox>())
                {
                    Check(!check.IsEnabled, "pending preview freezes every visible flag");
                    check.IsChecked = !check.IsChecked;
                }
                foreach (var entry in oldEntries) entry.Text = "Detached input";
                foreach (var check in oldFlags) check.IsChecked = !check.IsChecked;
                Check(!Button(page, "sr5-career-contact-preview").IsEnabled, "pending preview cannot be repeated");
                Check(!Button(page, "sr5-career-contact-cancel-draft").IsEnabled, "pending action cannot discard its draft");
                Check(Button(page, "sr5-career-contacts-close").IsEnabled, "Close remains available during preview");

                page.NotifyCoordinatorChanged();
                foreach (var expected in expectedText)
                {
                    var entry = Find<Microsoft.Maui.Controls.Entry>(page, expected.AutomationId);
                    Equal(expected.Text, entry.Text, "late text events cannot change the previewed draft");
                    Check(!entry.IsEnabled, "rerender cannot reopen pending preview inputs");
                }
                foreach (var expected in expectedFlags)
                {
                    var check = Find<Microsoft.Maui.Controls.CheckBox>(page, expected.AutomationId);
                    Equal(expected.IsChecked, check.IsChecked, "late flag events cannot change the previewed draft");
                    Check(!check.IsEnabled, "rerender cannot reopen pending preview flags");
                }
                Equal(0, coordinator.Confirms + coordinator.Writes.Count, "pending preview never confirms or saves");
            }
            finally
            {
                held.TrySetResult();
                await pending.WaitAsync(TimeSpan.FromSeconds(5));
            }
        }
    });

    private static async Task RetainedDraftChangeAsync(string change)
    {
        var coordinator = new RunnerSessionCoordinator();
        var page = await OpenAsync(coordinator);
        await ClickAsync(page, Button(page, "sr5-career-contacts-add"));
        Find<Microsoft.Maui.Controls.Entry>(page, "sr5-career-contact-draft-name").Text = "Private draft";
        coordinator.FailNextPreview = true;
        coordinator.ActionsReads.Enqueue(() => throw new IOException("private journal error"));
        await ClickAsync(page, Button(page, "sr5-career-contact-preview"));
        var previousScreen = coordinator.Screen();
        var delayed = new TaskCompletionSource<CareerContactsScreen?>(TaskCreationOptions.RunContinuationsAsynchronously);
        coordinator.AsyncListReads.Enqueue(() => delayed.Task);
        ((Microsoft.Maui.Controls.IButtonController)Button(page, "sr5-career-contacts-reload")).SendClicked();
        var pending = page.LastAction;
        Check(!pending.IsCompleted, "controlled draft reload remains pending");
        if (change == "departure") Lifecycle(page, "OnDisappearing");
        else
        {
            coordinator.Current = change switch
            {
                "owner" => coordinator.Current with { OwnerKey = "owner-b" },
                "workspace" => coordinator.Current with { Workspace = "workspace-b" },
                _ => coordinator.Current with { Revision = coordinator.Current.Revision + 1 }
            };
            page.NotifyCoordinatorChanged();
        }
        delayed.SetResult(previousScreen);
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Check(!Views(page).Any(x => x.AutomationId == "sr5-career-contact-draft-name"),
            "stale read cannot restore draft across owner, workspace, revision or departure");
        Equal(1, coordinator.Previews, "stale reload cannot preview");
        Equal(0, coordinator.Writes.Count, "stale reload cannot write");
    }

    private static async Task<Microsoft.Maui.Controls.Button> SaveAsync(CareerContactsPage page,
        RunnerSessionCoordinator coordinator, string failure)
    {
        await ClickAsync(page, Button(page, "sr5-career-contact-edit-0"));
        Find<Microsoft.Maui.Controls.Entry>(page, "sr5-career-contact-draft-name").Text = "Saved contact";
        await ClickAsync(page, Button(page, "sr5-career-contact-preview"));
        Equal(1, coordinator.Previews, "one Core preview");
        SetFailure(coordinator, failure);
        var confirm = Button(page, "sr5-career-contact-confirm");
        await ClickAsync(page, confirm);
        Equal(1, coordinator.Writes.Count, "exactly one confirmed write");
        Check(coordinator.Writes[0].ExplicitlyConfirmed, "write must be explicitly confirmed");
        return confirm;
    }

    private static void SetFailure(RunnerSessionCoordinator coordinator, string failure)
    {
        if (failure == "list") coordinator.ListReads.Enqueue(() => throw new IOException("private read error"));
        else coordinator.ActionsReads.Enqueue(() => failure == "actions-null"
            ? null : throw new IOException("private actions error"));
    }

    private static async Task SavedReadFailureAsync(string failure)
    {
        var coordinator = new RunnerSessionCoordinator();
        var page = await OpenAsync(coordinator);
        var staleEdit = Button(page, "sr5-career-contact-edit-0");
        var confirm = await SaveAsync(page, coordinator, failure);
        AssertSaved(page);
        AssertEditingUnavailable(page);
        if (failure == "list") Check(!VisibleText(page).Contains("Before save"), "failed read cannot show old list");
        else Check(VisibleText(page).Contains("Saved contact"), "successful saved-list read survives actions failure");

        var reload = Button(page, "sr5-career-contacts-reload");
        Check(reload.IsVisible && reload.IsEnabled, "Reload contacts must be visible and enabled");
        Equal(Sr5CareerFlowStrings.Text("Reload contacts"), reload.Text!, "localized reload label");
        if (CultureInfo.CurrentUICulture.TwoLetterISOLanguageName is "de" or "es")
            Check(reload.Text != "Reload contacts", "localized reload resource must not fall back to English");
        int listReads = coordinator.ListReadCount;
        int actionReads = coordinator.ActionsReadCount;
        int callsBefore = coordinator.Calls.Count;
        await ClickAsync(page, reload);
        Equal(listReads + 1, coordinator.ListReadCount, "reload reads saved list once");
        Equal(actionReads + 1, coordinator.ActionsReadCount, "reload reads current actions once");
        Check(coordinator.Calls.Skip(callsBefore).SequenceEqual(new[] { "list", "actions" }),
            "reload must only perform list/actions reads");
        Check(VisibleText(page).Contains("Saved contact"), "recovered saved contact must be visible");
        Check(!VisibleText(page).Contains("Before save"), "recovery cannot show pre-save details");
        Check(Button(page, "sr5-career-contacts-add").IsEnabled, "current actions allow add");
        Check(Button(page, "sr5-career-contact-edit-0").IsEnabled, "current actions allow edit");
        Check(Button(page, "sr5-career-contact-remove-0").IsEnabled, "current actions allow remove");
        AssertSaved(page);

        int readsAfter = coordinator.ListReadCount + coordinator.ActionsReadCount;
        await ClickAsync(page, reload); // detached controls must not replay even reads
        await ClickAsync(page, confirm); // nor the confirmed command
        await ClickAsync(page, staleEdit);
        Equal(readsAfter, coordinator.ListReadCount + coordinator.ActionsReadCount, "detached controls are inert");
        Check(!Views(page).Any(x => x.AutomationId == "sr5-career-contact-draft-name"), "stale edit cannot open a draft");
        AssertSingleWrite(coordinator);
    }

    private static async Task InitialReadFailureAsync(bool actionsFailure)
    {
        var coordinator = new RunnerSessionCoordinator();
        SetFailure(coordinator, actionsFailure ? "actions" : "list");
        var page = await OpenAsync(coordinator);
        AssertEditingUnavailable(page);
        Check(Find<Microsoft.Maui.Controls.Label>(page, "sr5-career-contacts-mutations-unavailable").IsVisible,
            "failed reads retain the unavailable explanation");
        AssertContactAction(page, "sr5-career-contacts-reload", true);
        AssertContactAction(page, "sr5-career-contacts-close", true);
        if (actionsFailure) Check(VisibleText(page).Contains("Before save"), "initial successful list survives actions failure");
        else
        {
            Check(Find<Microsoft.Maui.Controls.Label>(page, "sr5-career-contacts-unavailable").IsVisible,
                "failed list reads retain the saved-list explanation");
            Check(!Views(page).Any(x => x.AutomationId == "sr5-career-contacts-empty"), "read failure is not an empty list");
        }
        SetFailure(coordinator, "list");
        await ClickAsync(page, Button(page, "sr5-career-contacts-reload"));
        AssertEditingUnavailable(page);
        await ClickAsync(page, Button(page, "sr5-career-contacts-reload"));
        Check(VisibleText(page).Contains("Before save"), "retry recovers initial saved contacts");
        Check(Button(page, "sr5-career-contact-edit-0").IsEnabled, "retry recovers current actions");
        Equal(3, coordinator.ListReadCount, "one initial read and two explicit retries");
        Equal(0, coordinator.Writes.Count, "initial recovery performs no writes");
        Equal(0, coordinator.Previews + coordinator.Confirms + coordinator.Cancels + coordinator.Recoveries,
            "initial recovery performs no command operations");
    }

    private static async Task IdentityChangeAsync(string change, bool failRead, bool actionsRead)
    {
        var coordinator = new RunnerSessionCoordinator();
        var page = await OpenAsync(coordinator);
        await SaveAsync(page, coordinator, "actions");
        AssertSaved(page);
        var previousScreen = coordinator.Screen();
        var delayed = new TaskCompletionSource<CareerContactsScreen?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var delayedActions = new TaskCompletionSource<CareerContactsActions?>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (actionsRead) coordinator.AsyncActionsReads.Enqueue(() => delayedActions.Task);
        else coordinator.AsyncListReads.Enqueue(() => delayed.Task);
        var reload = Button(page, "sr5-career-contacts-reload");
        ((Microsoft.Maui.Controls.IButtonController)reload).SendClicked();
        var pending = page.LastAction;
        Check(!pending.IsCompleted, "controlled reload must remain pending");
        Check(!VisibleText(page).Contains("Saved contact"), "pending read hides prior contact details");
        Check(!VisibleText(page).Contains("Prior runner notes"), "pending read hides prior notes");
        int listReads = coordinator.ListReadCount;
        ((Microsoft.Maui.Controls.IButtonController)reload).SendClicked();
        Equal(listReads, coordinator.ListReadCount, "double reload cannot issue a second read");

        coordinator.Current = change == "owner"
            ? coordinator.Current with { OwnerKey = "owner-b" }
            : coordinator.Current with { Workspace = "workspace-b" };
        page.NotifyCoordinatorChanged();
        Check(!VisibleText(page).Contains("Saved contact"), "identity change hides previous contact immediately");
        Check(!Views(page).Any(x => x.AutomationId == "sr5-career-contacts-status"), "identity change clears previous receipt feedback");
        int actionReads = coordinator.ActionsReadCount;
        if (actionsRead)
        {
            if (failRead) delayedActions.SetException(new IOException("private old-owner details"));
            else delayedActions.SetResult(new(previousScreen, null));
        }
        else if (failRead) delayed.SetException(new IOException("private old-owner details"));
        else delayed.SetResult(previousScreen);
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Check(!VisibleText(page).Contains("Saved contact"), "late completion cannot restore old contact");
        Check(!VisibleText(page).Contains("private"), "late completion cannot expose private diagnostics/details");
        Equal(actionReads, coordinator.ActionsReadCount, "stale list cannot request actions");
        Check(!Views(page).OfType<Microsoft.Maui.Controls.Button>().Any(x => x.AutomationId == "sr5-career-contacts-reload" && x.IsEnabled),
            "stale page cannot offer reload for previous identity");
        AssertSingleWrite(coordinator);
    }

    private static async Task DepartureAsync()
    {
        var coordinator = new RunnerSessionCoordinator();
        var page = await OpenAsync(coordinator);
        await SaveAsync(page, coordinator, "list");
        var delayed = new TaskCompletionSource<CareerContactsScreen?>(TaskCreationOptions.RunContinuationsAsynchronously);
        coordinator.AsyncListReads.Enqueue(() => delayed.Task);
        ((Microsoft.Maui.Controls.IButtonController)Button(page, "sr5-career-contacts-reload")).SendClicked();
        var pending = page.LastAction;
        Lifecycle(page, "OnDisappearing");
        delayed.SetResult(coordinator.Screen());
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Check(!Views(page).OfType<Microsoft.Maui.Controls.Label>().Any(), "departed page stays cleared");
        AssertSingleWrite(coordinator);
    }

    private static void AssertSaved(CareerContactsPage page)
    {
        string expected = Sr5CareerFlowStrings.Format("Contact change saved. Karma change: {0}; nuyen change: {1}.",
            (-2).ToString(CultureInfo.CurrentCulture), (-125m).ToString(CultureInfo.CurrentCulture));
        Equal(expected, Find<Microsoft.Maui.Controls.Label>(page, "sr5-career-contacts-status").Text!,
            "saved result including Karma and nuyen must remain visible after read failure/reload");
        Check(!VisibleText(page).Contains("private"), "read exception cannot leak into feedback");
    }

    private static void AssertEditingUnavailable(CareerContactsPage page)
    {
        Check(!Views(page).OfType<Microsoft.Maui.Controls.Button>().Any(x =>
            x.AutomationId == "sr5-career-contacts-add" ||
            x.AutomationId?.StartsWith("sr5-career-contact-edit-") == true ||
            x.AutomationId?.StartsWith("sr5-career-contact-remove-") == true),
            "unavailable Add/Edit/Remove actions must be omitted");
    }

    private static void AssertSingleWrite(RunnerSessionCoordinator coordinator)
    {
        Equal(1, coordinator.Writes.Count, "reload must not write or duplicate command");
        Equal(1, coordinator.Writes.Select(x => x.Request.OperationId).Distinct().Count(), "original operation retained");
        Equal(1, coordinator.Previews, "reload must not create another preview command");
        Equal(1, coordinator.Confirms, "reload must not confirm again");
        Equal(0, coordinator.Recoveries + coordinator.Cancels, "reload must not recover/cancel a mutation");
    }

    private static async Task ClickAsync(NativePageBase page, Microsoft.Maui.Controls.Button button)
    {
        ((Microsoft.Maui.Controls.IButtonController)button).SendClicked();
        await page.LastAction.WaitAsync(TimeSpan.FromSeconds(5));
    }
    private static Microsoft.Maui.Controls.Button Button(NativePageBase page, string id)
        => Find<Microsoft.Maui.Controls.Button>(page, id);
    private static void Lifecycle(NativePageBase page, string method)
        => page.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null, types: Type.EmptyTypes, modifiers: null)!.Invoke(page, null);
    private static T Find<T>(NativePageBase page, string id) where T : Microsoft.Maui.Controls.Element
        => Views(page).OfType<T>().SingleOrDefault(x => x.AutomationId == id)
            ?? throw new InvalidOperationException("Missing " + id);
    private static string VisibleText(NativePageBase page)
        => string.Join("\n", Views(page).OfType<Microsoft.Maui.Controls.Label>().Where(x => x.IsVisible).Select(x => x.Text));
    private static IEnumerable<Microsoft.Maui.Controls.Element> Views(Microsoft.Maui.Controls.Element element)
    {
        yield return element;
        foreach (var child in ((Microsoft.Maui.IVisualTreeElement)element).GetVisualChildren())
            if (child is Microsoft.Maui.Controls.Element nested)
                foreach (var descendant in Views(nested)) yield return descendant;
    }
    private static void Check(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); }
    private static void Equal<T>(T expected, T actual, string message)
    { Check(EqualityComparer<T>.Default.Equals(expected, actual), $"{message}; expected {expected}, got {actual}"); }
}
