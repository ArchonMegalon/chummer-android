using Chummer.Presentation.Creation;

namespace Chummer.Android.Native;

public sealed partial class CreationCompletionPage
{
    private CompletionAssistantProposal? _groupProposal;
    private StarterGroup _excludedGroups;
    private bool Includes(StarterGroup group) => (_excludedGroups & group) == 0;

    private void PrepareDraftGroups(CompletionAssistantProposal proposal)
    {
        if (!ReferenceEquals(proposal, _groupProposal))
        {
            _groupProposal = proposal;
            _excludedGroups = StarterGroup.None;
        }
    }

    private void RenderDraftGroups(CompletionAssistantProposal proposal, long appearance, long render)
    {
        var changes = Coordinator.ChangedStarterGroups(proposal);
        if (changes == StarterGroup.None) return;
        _body.Add(NativeTheme.Eyebrow(Copy("Draft.Groups", "Choose what to apply")));
        Add(StarterGroup.Attributes, "attributes", Copy("Review.Attributes", "Attributes"));
        Add(StarterGroup.Skills, "skills", Copy("Review.Skills", "Skills and languages"));
        Add(StarterGroup.Qualities, "qualities", Copy("Review.Qualities", "Qualities"));
        Add(StarterGroup.Spells, "spells", Copy("Draft.Spells", "Spells"));
        if (_excludedGroups != StarterGroup.None)
            _body.Add(NativeTheme.Body(Copy("Draft.KeepOriginal",
                "Unchecked choices stay as they are. Other changes shown below still apply."), NativeTheme.Muted));

        void Add(StarterGroup group, string key, string name)
        {
            if ((changes & group) == 0) return;
            var box = new CheckBox
            {
                IsChecked = Includes(group), IsEnabled = !_busy && !_confirming && !_applyStarted,
                MinimumHeightRequest = 48, MinimumWidthRequest = 48,
                AutomationId = "creation-completion-apply-" + key
            };
            SemanticProperties.SetDescription(box, name);
            var row = new Grid { ColumnSpacing = 8, ColumnDefinitions =
                { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) } };
            var label = NativeTheme.Body(name);
            label.VerticalOptions = LayoutOptions.Center;
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => { if (box.IsEnabled) box.IsChecked = !box.IsChecked; };
            label.GestureRecognizers.Add(tap);
            row.Add(box, 0, 0);
            row.Add(label, 1, 0);
            _body.Add(row);
            box.CheckedChanged += (_, args) =>
            {
                if (!Current(appearance, render) || !box.IsEnabled || _busy || _confirming || _applyStarted
                    || !_body.Contains(row) || !ReferenceEquals(_proposal, proposal) || args.Value == Includes(group)) return;
                ForgetStarterPlans();
                _excludedGroups = args.Value ? _excludedGroups & ~group : _excludedGroups | group;
                Coordinator.RetireUnappliedDraftReview(_draftReview);
                _draftReview = null;
                _review = null;
                _roll = string.Empty;
                _idempotencyKey = null;
                _blockers = [];
                Refresh();
            };
        }
    }
}
