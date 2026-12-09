using System.Text.Json;

namespace Chummer.Android.Native;

internal enum CreationQualitiesContinuationBoundary
{
    ReceiptIntegrity, AuthoritativeNextPage, Acknowledge, Navigation, StageSelection
}

/// <summary>
/// One bounded, app-private last-failure observation. No transport or arbitrary
/// caller text; in particular checkpoint blockers and exception messages stay out.
/// Recovery navigation does not overwrite the original forward failure.
/// </summary>
internal static class CreationQualitiesContinuationDiagnostic
{
    internal static void Record(CreationQualitiesContinuationBoundary boundary, Exception? error = null)
    {
        if (!Enum.IsDefined(boundary)) return;
        string exceptionType = error switch
        {
            null => "None",
            OperationCanceledException => "OperationCanceledException",
            InvalidOperationException => "InvalidOperationException",
            JsonException => "JsonException",
            IOException => "IOException",
            UnauthorizedAccessException => "UnauthorizedAccessException",
            ArgumentException => "ArgumentException",
            NullReferenceException => "NullReferenceException",
            _ => "OtherException"
        };
        try
        {
            // Replace, never append: size is bounded by the enum/type allowlists.
            File.WriteAllText(Path.Combine(FileSystem.AppDataDirectory, "qualities-continuation.json"),
                JsonSerializer.Serialize(new
                {
                    boundary = boundary.ToString(),
                    result = error is null ? "Refused" : "Exception",
                    exceptionType,
                    mainThread = MainThread.IsMainThread
                }));
        }
        catch (Exception storageError) when (storageError is not OutOfMemoryException)
        {
            // Diagnostic storage is best effort. The failed product action is
            // still reported to the user; no raw exception goes to another sink.
        }
    }
}
