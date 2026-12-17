using Chummer.Infrastructure.Workspaces;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation.Overview;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    internal static async Task RunSpecializationReadRetryAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var owners = new ControlledLinkedOwner();
            owners.Set(OwnerScope.LocalSingleUser);
            await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners);
            var coordinator = runtime.Coordinator;
            await coordinator.InitializeAsync();
            await AccountStartupTask(coordinator).WaitAsync(TimeSpan.FromSeconds(10));
            await runtime.LoadRunnerAsync($"""
                <character><name>Test specialist</name><gameedition>SR5</gameedition>
                <settings>{CharacterCreationBootstrapProfiles.PrioritySettingsProfileId}</settings>
                <metatype>Human</metatype><metatypeguid>a53d885d-a4a4-443d-b6a6-b0a55b0a96c7</metatypeguid>
                <buildmethod>Priority</buildmethod><createdversion>5.225.0</createdversion><appversion>5.225.0</appversion>
                <created>True</created><karma>20</karma><nuyen>1000</nuyen>
                <qualities/><improvements/><contacts/><expenses/></character>
                """);
            var host = new SpecializationReadHost(coordinator);
            var owner = host.DisplayOwner ?? throw new InvalidOperationException("Missing displayed owner.");
            var revision = coordinator.State.ContentRevision;
            var files = new FileWorkspaceStore(runtime.StateDirectory);
            var saved = files.Get(runtime.Id).Value ?? throw new InvalidOperationException("Missing saved runner.");
            foreach (var scenario in new[] { "retry", "depart", "journal-before", "journal-during", "owner" })
            {
                var store = new MemoryBackend();
                var journal = new Sr5CareerSpecializationJournal(store, new MemoryBackend(), new MemoryBackend(),
                    new Sr5CareerMutationOwnerStore(new MemoryBackend()));
                var service = new DelayedSpecializationRead(revision);
                var authority = new Sr5CareerSpecializationDurableCoordinator(service, host, journal, owner, runtime.Id);
                Require(authority.IsCurrent, "The specialization page requires an admitted saved runner.");
                var page = new Sr5CareerSpecializationWizardPage(coordinator, authority);
                var navigation = new NavigationPage(new ContentPage());
                await navigation.PushAsync(page, false);
                var window = new Window(navigation);
                using var alerts = new IssuedPageAlerts(page, window);
                T Control<T>(string suffix) where T : Element => IssuedElements(page).OfType<T>()
                    .Single(element => element.AutomationId == "sr5-career-specialization-" + suffix);
                Task? pending = null;
                try
                {
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                    var retry = Control<Button>("retry-choices");
                    var picker = Control<Picker>("skill-picker");
                    var progress = Control<ActivityIndicator>("loading");
                    Require(service.Reads == 1 && retry.IsVisible && retry.IsEnabled && !picker.IsEnabled,
                        "A failed read must offer a retry without leaving the wizard.");
                    if (scenario == "journal-before") store.Write("unreadable pending record");
                    pending = ui.BeginAsyncVoid(() => ((IButtonController)retry).SendClicked());
                    if (scenario != "journal-before")
                    {
                        await service.Entered.Task.WaitAsync(TimeSpan.FromSeconds(20));
                        Require(!retry.IsEnabled && !picker.IsEnabled && progress.IsVisible && progress.IsRunning,
                            "The second read must show progress with no actions enabled.");
                        ((IButtonController)retry).SendClicked();
                        if (scenario == "journal-during") store.Write("unreadable pending record");
                        if (scenario == "depart") IssuedPageLifecycle(page, "OnDisappearing");
                        if (scenario == "owner")
                        {
                            owners.Set(new OwnerScope("different-specialist"));
                            owners.Set(OwnerScope.LocalSingleUser);
                        }
                    }
                    service.Release.TrySetResult();
                    await JoinIssuedPageAsync(pending);
                    pending = null;
                    Require(service.Reads == (scenario == "journal-before" ? 1 : 2) && service.OtherCalls == 0,
                        "A retry must never dispatch a purchase or recover a previous one.");
                    Require(!retry.IsVisible && !retry.IsEnabled && !Control<Button>("apply").IsEnabled,
                        "The retry or confirmation stayed active after completion.");
                    if (scenario == "retry")
                        Require(picker.IsEnabled && picker.Items.Count == 1 && picker.SelectedIndex == 0
                            && Control<Button>("quote").IsEnabled, "Choices did not return on the current page.");
                    else
                        Require(!picker.IsEnabled && picker.Items.Count == 0, "A stale catalog was displayed.");
                    if (scenario.StartsWith("journal-", StringComparison.Ordinal))
                        Require(store.Read() == "unreadable pending record", "A retry changed a protected record.");
                    RequireSameRewardDocument(saved, files.Get(runtime.Id).Value!);
                    if (scenario != "owner")
                        Require(coordinator.State.ContentRevision == revision, $"Unexpected revision after {scenario}.");
                }
                finally
                {
                    service.Release.TrySetResult();
                    if (pending is not null) await JoinIssuedPageAsync(pending);
                    if (IssuedPageField<int>(page, "_subscribed") != 0) IssuedPageLifecycle(page, "OnDisappearing");
                    await ui.DrainDispatchedAsyncVoidAsync();
                }
            }
        });
        ui.AssertHealthy();
        Console.WriteLine("PASS specialization choices recovered in place, duplicate taps ignored, departure, journal and owner changes rejected.");
    }

    private sealed class SpecializationReadHost(RunnerSessionCoordinator coordinator) : ISpecializationNativeHost
    {
        public Sr5CareerRunnerBinding Binding => new RunnerSessionSr5CareerSpecializationPresenter(coordinator).Binding;
        public Guid LocalOwnerId { get; } = Guid.NewGuid();
        public OwnerContextStamp? DisplayOwner => coordinator.State.DisplayOwnerContext;
        public bool TryAcquire(OwnerContextStamp expected, CharacterWorkspaceId workspace, out IDisposable? lease)
        {
            bool current = coordinator.TryAcquireDamageJournalOwner(expected, workspace, out var acquired);
            lease = acquired;
            return current;
        }
        public Task RefreshAsync(CharacterWorkspaceId workspace, OwnerContextStamp owner, CancellationToken token)
            => throw new InvalidOperationException("Reading choices cannot refresh a committed purchase.");
    }

    private sealed class DelayedSpecializationRead(long revision) : ICharacterCareerSpecializationService
    {
        internal readonly TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Reads;
        internal int OtherCalls;

        public CharacterCareerSpecializationReadResult Read(OwnerContextStamp owner, CharacterWorkspaceId workspace)
        {
            if (Interlocked.Increment(ref Reads) == 1)
                return new(CharacterCareerSpecializationOutcome.Unavailable);
            Entered.TrySetResult();
            if (!Release.Task.Wait(TimeSpan.FromSeconds(30))) throw new TimeoutException();
            var binding = new CharacterCareerSpecializationBinding(owner.Owner.NormalizedValue, owner.Owner.IsLocalSingleUser,
                workspace, revision, revision, "source", "auxiliary", "environment", "runtime", "slot", "generation")
                { OwnerAuthorityInstanceId = owner.AuthorityInstanceId, OwnerTransitionRevision = owner.TransitionRevision };
            var option = new CharacterCareerSkillSpecializationOption(OptionIdentity: "sneaking-urban", Name: "Urban",
                Kind: CharacterCareerSkillSpecializationOptionKind.SourceCatalog, SourceAnchor: "skills.xml:sneaking:urban");
            var skill = new CharacterCareerSkillSpecializationInput(
                new(Guid.NewGuid(), Guid.NewGuid(), CharacterCareerSkillKind.Active),
                Created: true, Enabled: true, IsExoticSkill: false, KarmaUnlocked: true, AllowUpgrade: true,
                IsNativeLanguage: false, SkillName: "Sneaking", SkillCategory: "Physical Active", DictionaryKey: "Sneaking",
                SkillGroup: "Stealth", TotalBaseRating: 4, ExistingSpecializationCount: 0, AvailableKarma: 20,
                EnabledSkillGroupMemberCount: 2, SkillSpecializationsBlocked: false, SkillCategorySpecializationsBlocked: false,
                new CharacterCareerSkillSpecializationSettings(7, 3, true), Modifiers: [], AvailableOptions: [option],
                new(option.Name, option.Kind, option.OptionIdentity), "character", "source", "rule");
            return new(CharacterCareerSpecializationOutcome.Available, new(binding, [skill], 0));
        }

        private Exception Unexpected()
        {
            Interlocked.Increment(ref OtherCalls);
            return new InvalidOperationException("Unexpected specialization operation.");
        }
        public CharacterCareerSpecializationPreviewResult Preview(OwnerContextStamp owner, CharacterCareerSpecializationBinding displayed,
            CharacterCareerSpecializationRequest request) => throw Unexpected();
        public CharacterCareerSpecializationCommand Confirm(CharacterCareerSpecializationCommand preview) => throw Unexpected();
        public CharacterCareerSpecializationResult Commit(OwnerContextStamp owner, CharacterCareerSpecializationCommand command,
            CancellationToken cancellationToken = default) => throw Unexpected();
        public CharacterCareerSpecializationResult CancelUnadmittedOriginal(OwnerContextStamp currentOwner,
            CharacterCareerSpecializationCommand originalCommand, CancellationToken cancellationToken = default) => throw Unexpected();
        public CharacterCareerSpecializationResult Lookup(OwnerContextStamp owner, string originalOwnerId, bool trustedLocalOwner,
            CharacterWorkspaceId workspace, Guid operationId, string commandDigest, string incarnationId, string slotGeneration) => throw Unexpected();
    }
}
