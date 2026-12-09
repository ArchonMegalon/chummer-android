using System.Diagnostics;

namespace Chummer.Android.Native;

// Fixed local Internal diagnostics, never the problem outbox or a readiness signal.
// UI and coordinator each have their own monotonic origin. Observed load start
// follows the bootstrap call (including persistence); it is not a durability receipt.
internal enum NativeCreationStage
{
    UiClick, BusyFrameReturned, FieldsCommitted, CoordinatorReturned, DialogClosed,
    NavigationReturned, UiFailed, ActivationQueued, ActivationAdmitted,
    BootstrapLoadObserved, WorkspacePublishedObserved, PresenterReturned,
    ShellReturned, OutputsReturned, CoordinatorFailed, UiCleanup, CoordinatorCleanup
}

internal sealed class NativeCreationStageTiming : IDisposable
{
    private static readonly object Gate = new();
    private static bool enabled;
    private static long generation;
    private readonly long epoch;
    private readonly long started = Stopwatch.GetTimestamp();
    private readonly NativeCreationStage cleanup;
    private uint emitted;
    private bool disposed;

    private NativeCreationStageTiming(long epoch, NativeCreationStage first)
    {
        this.epoch = epoch;
        cleanup = first == NativeCreationStage.UiClick
            ? NativeCreationStage.UiCleanup : NativeCreationStage.CoordinatorCleanup;
    }

    // Called by the existing opt-out, clear and disposal fences. A disabled or
    // cleared attempt cannot resume collection after a later opt-in.
    internal static void SetEnabled(bool value)
    {
        lock (Gate)
        {
            enabled = value && NativeProblemPolicy.InternalTestBuild;
            if (!enabled) ++generation;
        }
    }

    internal static NativeCreationStageTiming? Begin(bool creating, NativeCreationStage first)
    {
        try
        {
            lock (Gate)
            {
                if (!creating || !enabled || first is not
                    (NativeCreationStage.UiClick or NativeCreationStage.ActivationQueued)) return null;
                var timing = new NativeCreationStageTiming(generation, first);
                timing.Mark(first);
                return timing;
            }
        }
        catch { return null; }
    }

    internal void Mark(NativeCreationStage stage)
    {
        try
        {
            lock (Gate)
            {
                if (disposed || !enabled || epoch != generation || !Enum.IsDefined(stage)) return;
                uint bit = 1u << (int)stage;
                if ((emitted & bit) != 0) return;
                emitted |= bit;
                string label = stage switch
                {
                    NativeCreationStage.UiClick => "ui-click",
                    NativeCreationStage.BusyFrameReturned => "ui-busy-frame-returned",
                    NativeCreationStage.FieldsCommitted => "ui-fields-committed",
                    NativeCreationStage.CoordinatorReturned => "ui-coordinator-returned",
                    NativeCreationStage.DialogClosed => "ui-dialog-closed",
                    NativeCreationStage.NavigationReturned => "ui-navigation-returned",
                    NativeCreationStage.UiFailed => "ui-failed",
                    NativeCreationStage.ActivationQueued => "activation-queued",
                    NativeCreationStage.ActivationAdmitted => "activation-admitted",
                    NativeCreationStage.BootstrapLoadObserved => "bootstrap-load-start-observed",
                    NativeCreationStage.WorkspacePublishedObserved => "workspace-published-observed",
                    NativeCreationStage.PresenterReturned => "presenter-returned",
                    NativeCreationStage.ShellReturned => "shell-returned",
                    NativeCreationStage.OutputsReturned => "outputs-returned",
                    NativeCreationStage.CoordinatorFailed => "coordinator-failed",
                    NativeCreationStage.UiCleanup => "ui-cleanup",
                    NativeCreationStage.CoordinatorCleanup => "coordinator-cleanup",
                    _ => throw new ArgumentOutOfRangeException(nameof(stage))
                };
                long elapsed = (long)Math.Clamp(Stopwatch.GetElapsedTime(started).TotalMilliseconds, 0, 86400000);
                string payload = FormattableString.Invariant(
                    $"CHUMMER_CREATE_STAGE {{\"schema\":\"chummer.android.create-stage-timing/v1\",\"stage\":\"{label}\",\"elapsedMs\":{elapsed}}}");
#if ANDROID
                global::Android.Util.Log.Info("ChummerBootstrap", payload);
#else
                Console.Out.WriteLine(payload);
#endif
            }
        }
        catch { } // Logging never replaces the operation's result or exception.
    }

    public void Dispose()
    {
        lock (Gate)
        {
            if (disposed) return;
            Mark(cleanup);
            disposed = true;
        }
    }
}
