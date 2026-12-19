using System.Text.Json;
using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

// The screen and journal boundary are doubles; payment interaction models and Core DTOs are real.
internal sealed record CareerLifestylesScreen(CareerSocialEntry Entry, CharacterLifestylesSection Section);
public sealed record CareerLifestylePaymentPending(CharacterCareerLifestylePaymentCommand Command,
    string CommandDigest, bool WasTrustedLocalSingleUser);

public sealed partial class RunnerSessionCoordinator
{
    internal bool FailNextPaymentPreparation;
    internal int PaymentStateReads, PaymentListReads, PaymentPreviews, PaymentConfirms, PaymentRecoveries, PaymentCancels;
    internal readonly List<CharacterCareerLifestylePaymentCommand> PaymentWrites = [];
    internal readonly Queue<Func<Task<CareerLifestylePaymentScreen?>>> PaymentStateResults = [];
    internal readonly Queue<Func<Task<CareerLifestylesScreen?>>> PaymentListResults = [];
    internal CareerLifestylePaymentStatus PaymentOutcome = CareerLifestylePaymentStatus.Saved;
    internal CareerLifestylePaymentStatus PaymentRecoveryOutcome = CareerLifestylePaymentStatus.Saved;
    private CareerLifestylePaymentPending? _paymentPending;
    private CareerSocialEntry? _paymentPendingEntry;
    private CharacterCareerLifestylePaymentPreview? _paymentPreview;
    private int _paidIntervals;

    internal bool IsCareerLifestylePaymentIdentityCurrent(CareerSocialEntry entry) =>
        entry.OwnerKey == Current.OwnerKey && entry.Workspace == Current.Workspace;
    internal string? CareerLifestylePaymentUnavailableReason { get; set; }

    internal CareerLifestylePaymentScreen PaymentScreen() => new(Current,
        _paymentPendingEntry is { } entry && IsCareerLifestylePaymentIdentityCurrent(entry) ? _paymentPending : null);

    internal CareerLifestylesScreen PaymentLifestyles() => new(Current,
        PaymentFixture<CharacterLifestylesSection>(new
        {
            count = 1,
            lifestyles = new[]
            {
                new
                {
                    name = "Payment home " + Current.OwnerKey + "/" + Current.Workspace,
                    baseLifestyle = "Low", customName = "Payment fixture",
                    incrementState = new
                    {
                        lifestyleId = LifestyleId, careerMode = true, unit = CharacterLifestyleIncrementUnit.Month,
                        increments = _paidIntervals, totalIncrementCost = 2000m, totalIncrementCostExact = true,
                        nuyen = 10000m - 2000m * _paidIntervals, nuyenExact = true
                    }
                }
            }
        }));

    internal Task<CareerLifestylePaymentScreen?> LoadCareerLifestylePaymentAsync(CareerSocialEntry entry,
        Func<bool> currentPage, CancellationToken token)
    {
        ++PaymentStateReads;
        // Deliberately return late answers too: the production page must fence stale callbacks.
        return PaymentStateResults.TryDequeue(out var read) ? read() : Task.FromResult<CareerLifestylePaymentScreen?>(PaymentScreen());
    }

    internal Task<CareerLifestylesScreen?> LoadCareerLifestylesAsync(CareerSocialEntry entry, CancellationToken token)
    {
        ++PaymentListReads;
        return PaymentListResults.TryDequeue(out var read) ? read() : Task.FromResult<CareerLifestylesScreen?>(PaymentLifestyles());
    }

    internal Task<CareerLifestylePaymentReview?> PreviewCareerLifestylePaymentAsync(CareerLifestylePaymentScreen screen,
        Guid lifestyleId, Func<bool> currentPage, CancellationToken token)
    {
        ++PaymentPreviews;
        _paymentPreview = PaymentPreviewFixture();
        return Task.FromResult<CareerLifestylePaymentReview?>(new(screen, _paymentPreview));
    }

    internal Task<CareerLifestylePaymentResolution?> ConfirmCareerLifestylePaymentAsync(CareerLifestylePaymentReview review,
        Func<bool> currentPage, CancellationToken token)
    {
        ++PaymentConfirms;
        if (FailNextPaymentPreparation)
        {
            FailNextPaymentPreparation = false;
            throw new IOException("private payment preparation failed");
        }
        var command = review.Preview.Command with { ExplicitlyConfirmed = true };
        PaymentWrites.Add(command);
        _paymentPendingEntry = Current;
        _paymentPending = new(command, "payment-command", true);
        return Task.FromResult<CareerLifestylePaymentResolution?>(ResolvePayment(PaymentOutcome, review.Preview));
    }

    internal Task<CareerLifestylePaymentResolution?> RecoverCareerLifestylePaymentAsync(CareerLifestylePaymentScreen screen,
        Func<bool> currentPage, CancellationToken token)
    {
        ++PaymentRecoveries;
        if (screen.Pending != _paymentPending || _paymentPreview is null)
            throw new InvalidOperationException("Recovery requires the retained payment command.");
        return Task.FromResult<CareerLifestylePaymentResolution?>(ResolvePayment(PaymentRecoveryOutcome, _paymentPreview));
    }

    internal void CancelCareerLifestylePayment(CareerLifestylePaymentReview review) { ++PaymentCancels; }

    internal void SeedPaymentPending()
    {
        _paymentPreview = PaymentPreviewFixture();
        _paymentPendingEntry = Current;
        _paymentPending = new(_paymentPreview.Command with { ExplicitlyConfirmed = true }, "payment-command", true);
    }

    private CareerLifestylePaymentResolution ResolvePayment(CareerLifestylePaymentStatus status,
        CharacterCareerLifestylePaymentPreview preview)
    {
        if (status == CareerLifestylePaymentStatus.Pending) return new(status, Current, _paymentPending);
        var command = _paymentPending!.Command;
        _paymentPending = null;
        if (status == CareerLifestylePaymentStatus.NotApplied) return new(status, Current, null);
        ++_paidIntervals;
        Current = Current with { Revision = Current.Revision + 1 };
        var receipt = PaymentFixture<CharacterCareerLifestylePaymentReceipt>(new
        {
            command, quote = preview.Quote, commandDigest = "payment-command",
            committedWorkspaceRevision = Current.Revision, payloadSha256 = "payload-after",
            previousReceiptDigest = "previous", receiptDigest = "receipt"
        });
        return new(status, Current, null, receipt);
    }

    private CharacterCareerLifestylePaymentPreview PaymentPreviewFixture()
    {
        var request = new CharacterCareerLifestylePaymentRequest(default, Guid.NewGuid(), LifestyleId,
            new DateTime(2026, 12, 13, 0, 0, 0, DateTimeKind.Unspecified));
        var command = new CharacterCareerLifestylePaymentCommand(request,
            new(Current.OwnerKey, default, Current.Revision, "source", "aux", "rules", "runtime") { IncarnationId = "instance" },
            ExpectedPreviewDigest: "preview");
        return PaymentFixture<CharacterCareerLifestylePaymentPreview>(new
        {
            command,
            quote = new
            {
                inputs = new { lifestyleId = LifestyleId, displayName = "Payment fixture", unit = CharacterLifestyleIncrementUnit.Month, totalIncrementCost = 2000m },
                increment = new { updatedIncrements = _paidIntervals + 1, exact = true },
                nuyenAfter = 8000m
            },
            previewDigest = "preview"
        });
    }

    // Deserialize the narrow Core projections used by this page; no copied DTO or rules implementation.
    private static T PaymentFixture<T>(object value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value),
        new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? throw new InvalidOperationException("Invalid payment fixture.");
}
