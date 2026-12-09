using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace Chummer.Android.Native;

// Invocation-local, display-only diagnostics. No character, owner, rule source,
// Activity tags or trace identifiers are retained or published. This does not
// authorize an early display or change any admission/cancellation boundary.
internal sealed class NativeSavedRunnerOpenProgress : IDisposable
{
    private static readonly ActivitySource Stages = new("Chummer.Android.SavedRunnerOpen");
    private readonly Activity root = new("saved-runner-open");
    private readonly ActivityListener listener;
    private readonly Stopwatch elapsed = Stopwatch.StartNew();
    private readonly object gate = new();
    private readonly Dictionary<Activity, (string Phase, long Order)> active = new();
    private readonly Dictionary<string, (int Count, double Milliseconds)> timings = new();
    private long order;
    private bool disposed;
    private string lastPhase = "waiting";

    internal NativeSavedRunnerOpenProgress()
    {
        root.Start();
        listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name is "Chummer.Android.SavedRunnerOpen"
                or "Chummer.Startup.Shell8910" or "Chummer.Application.CharacterCreation.Completion",
            Sample = (ref ActivityCreationOptions<ActivityContext> options) => Sample(options.Name),
            SampleUsingParentId = (ref ActivityCreationOptions<string> options) => Sample(options.Name),
            ActivityStarted = Started,
            ActivityStopped = Stopped
        };
        ActivitySource.AddActivityListener(listener);
    }

    internal static Activity? BeginStage(string name) => Stages.StartActivity(name);

    internal (string Phase, long Seconds, bool Slow) Snapshot()
    {
        lock (gate)
        {
            string phase = active.Count == 0 ? lastPhase : active.Values.MaxBy(x => x.Order).Phase;
            return (phase, (long)elapsed.Elapsed.TotalSeconds, elapsed.Elapsed >= TimeSpan.FromSeconds(30));
        }
    }

    // Managed diagnostics use the same real spans. Totals may be nested and
    // must not be added together or presented as native-device measurements.
    internal IReadOnlyDictionary<string, (int Count, double Milliseconds)> Timings()
    {
        lock (gate) return new Dictionary<string, (int, double)>(timings);
    }

    private static ActivitySamplingResult Sample(string name) => Phase(name) is null
        ? ActivitySamplingResult.None : ActivitySamplingResult.AllData;

    private static string? Phase(string name) => name switch
    {
        "saved-open-waiting" => "waiting",
        "saved-open-overview" or "restore-overview-load" => "reading",
        "record-rule-sources" or "record-current-environment" or "admission-evaluate" => "rules",
        "draft-history-replay" => "history",
        "display-read-verification" or "display-fences" => "verification",
        "saved-open-shell" => "controls",
        "saved-open-authority" => "verification",
        "saved-open-play" => "play",
        "saved-open-navigation" => "navigation",
        _ => null
    };

    private void Started(Activity activity)
    {
        if (Phase(activity.OperationName) is not { } phase) return;
        Activity? ancestor = activity.Parent;
        while (ancestor is not null && !ReferenceEquals(ancestor, root))
        {
            // A nested invocation owns its own progress, even when it inherited
            // this Activity as an ancestor. Never show another open's stages.
            if (ancestor.OperationName == "saved-runner-open") return;
            ancestor = ancestor.Parent;
        }
        if (ancestor is null) return;
        lock (gate)
        {
            if (disposed || active.Count >= 32) return;
            active[activity] = (phase, ++order);
            lastPhase = phase;
        }
    }

    private void Stopped(Activity activity)
    {
        lock (gate)
        {
            if (disposed || !active.Remove(activity)) return;
            timings.TryGetValue(activity.OperationName, out var previous);
            timings[activity.OperationName] = (previous.Count + 1,
                previous.Milliseconds + activity.Duration.TotalMilliseconds);
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            active.Clear();
            elapsed.Stop();
        }
        listener.Dispose();
        root.Dispose();
    }
}
