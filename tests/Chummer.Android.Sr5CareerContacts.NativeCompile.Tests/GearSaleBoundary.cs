using Chummer.Contracts.Characters;

namespace Chummer.Android.Native
{
    public sealed partial class RunnerSessionCoordinator
    {
        internal CareerGearSaleStatus GearOutcome = CareerGearSaleStatus.Saved;
        internal readonly List<string> GearCalls = [];
        internal readonly Queue<Func<Task<CareerGearSaleScreen?>>> GearReads = [];
        internal int GearMutationAttempts;
        // Optional page-interaction fixture only; it does not simulate Core validation or storage.
        internal Func<CareerGearSaleScreen, CharacterCareerGearSaleNode, decimal, CharacterCareerGearSaleCommand>? GearPreview;
        internal Func<CareerGearSaleReview, CareerGearSaleResolution?>? GearConfirmation;
        internal readonly List<Guid?> GearSelections = [];
        internal readonly List<CharacterCareerGearSaleCommand> GearPrepared = [];
        internal readonly List<CareerGearSaleReview> GearCanceled = [];
        internal readonly List<CareerGearSaleReview> GearConfirmed = [];
        private bool _gearResolved;

        // Only presence is consumed by the page. No command is dispatched or journal validated.
        // Reuse the production pending type rather than copying transaction DTOs into this harness.
        private readonly CareerGearSalePending _gearPending = new(null!, "page-boundary-fixture");

        internal bool IsCareerGearSaleIdentityCurrent(CareerSocialEntry entry) =>
            entry.OwnerKey == Current.OwnerKey && entry.Workspace == Current.Workspace;

        internal CareerGearSaleScreen GearScreen(CharacterCareerGearOperationKind kind, bool catalog = true) =>
            new(Current, Current.Owner, _gearResolved ? null : _gearPending,
                Catalog: _gearResolved && catalog ? new(null!, []) : null, OperationKind: kind);

        internal Task<CareerGearSaleScreen?> LoadCareerGearSaleAsync(CareerSocialEntry entry,
            Func<bool> currentPage, CancellationToken token,
            CharacterCareerGearOperationKind kind = CharacterCareerGearOperationKind.Sale)
        {
            GearCalls.Add("catalog");
            return GearReads.TryDequeue(out var read) ? read() : Task.FromResult<CareerGearSaleScreen?>(GearScreen(kind));
        }

        internal Task<CareerGearSaleResolution?> RecoverCareerGearSaleAsync(CareerGearSaleScreen screen,
            Func<bool> currentPage, CancellationToken token)
        {
            GearCalls.Add("recover");
            _gearResolved = GearOutcome != CareerGearSaleStatus.Pending;
            if (GearOutcome == CareerGearSaleStatus.Saved)
                Current = Current with { Revision = Current.Revision + 1 };
            // A resolved original may have no receipt. Rendering the resulting status and catalog
            // availability is the regression boundary; Core evidence validation is not simulated.
            return Task.FromResult<CareerGearSaleResolution?>(new(GearOutcome, Current,
                _gearResolved ? null : _gearPending, OperationKind: screen.OperationKind));
        }

        private InvalidOperationException UnexpectedGearMutation()
        {
            ++GearMutationAttempts;
            return new("Catalog retry must not prepare, confirm, cancel, or write a gear operation.");
        }

        internal bool GearDraftAccepted = true;
        internal bool SaveCareerGearSaleDraft(CareerGearSaleScreen screen, Guid? instance, string percent,
            Func<bool> currentPage)
        {
            if (GearPreview is null) throw UnexpectedGearMutation();
            GearSelections.Add(instance);
            return GearDraftAccepted;
        }
        internal Task<CareerGearSalePreviewState?> PreviewCareerGearSaleAsync(CareerGearSaleScreen screen,
            CharacterCareerGearSaleNode row, decimal percent, Func<bool> currentPage, CancellationToken token)
        {
            if (GearPreview is null) throw UnexpectedGearMutation();
            var command = GearPreview(screen, row, percent);
            GearPrepared.Add(command);
            return Task.FromResult<CareerGearSalePreviewState?>(new(CharacterCareerGearSaleOutcome.Available, new(screen, command)));
        }
        internal Task<CareerGearSalePreviewState?> PreviewCareerGearRemovalAsync(CareerGearSaleScreen screen,
            CharacterCareerGearSaleNode row, Func<bool> currentPage, CancellationToken token) =>
            PreviewCareerGearSaleAsync(screen, row, 0m, currentPage, token);
        internal Task<CareerGearSaleResolution?> ConfirmCareerGearSaleAsync(CareerGearSaleReview review,
            Func<bool> currentPage, CancellationToken token)
        {
            if (GearPreview is null) throw UnexpectedGearMutation();
            GearConfirmed.Add(review);
            if (GearConfirmation is { } confirm) return Task.FromResult(confirm(review));
            return Task.FromResult<CareerGearSaleResolution?>(new(CareerGearSaleStatus.NotApplied, Current, null,
                OperationKind: review.Screen.OperationKind));
        }
        internal void CancelCareerGearSale(CareerGearSaleReview review)
        {
            if (GearPreview is null) throw UnexpectedGearMutation();
            GearCanceled.Add(review);
        }
    }
}

namespace Chummer.Android.Platform
{
    // The production journal supplies the pending DTO. Filesystem durability is outside page tests.
    internal static class AndroidPrivateFileDurability
    {
        internal static void SyncDirectory(string path) =>
            throw new InvalidOperationException("Page regression tests must not use a filesystem journal.");
    }
}
