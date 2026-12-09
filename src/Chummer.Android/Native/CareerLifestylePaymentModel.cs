using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

// Native interaction state only. Prices, effects, command identity and receipts belong to Core.
internal sealed record CareerLifestylePaymentScreen(CareerSocialEntry Entry, CareerLifestylePaymentPending? Pending);
internal sealed record CareerLifestylePaymentReview(CareerLifestylePaymentScreen Screen,
    CharacterCareerLifestylePaymentPreview Preview);
internal enum CareerLifestylePaymentStatus { Pending, Saved, NotApplied }
internal sealed record CareerLifestylePaymentResolution(CareerLifestylePaymentStatus Status,
    CareerSocialEntry Entry, CareerLifestylePaymentPending? Pending,
    CharacterCareerLifestylePaymentReceipt? Receipt = null);
