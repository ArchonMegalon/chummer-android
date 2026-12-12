using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

internal sealed class Sr6LifePathChapterEditorPage : NativePageBase
{
    private readonly Sr6LifePathStoryProjection _story;
    private readonly string _chapterId;
    private readonly VerticalStackLayout _body = new() { Padding = 20, Spacing = 14 };
    private readonly Editor _title;
    private readonly Editor _text;
    private Sr6LifePathPlayerStoryPreview? _preview;
    private bool _busy;
    private bool _retired;
    private string? _message;

    internal Sr6LifePathChapterEditorPage(RunnerSessionCoordinator coordinator, Sr6LifePathStoryProjection story,
        Sr6LifePathPlayerChapter? chapter) : base(coordinator)
    {
        _story = story;
        _chapterId = chapter?.ChapterId ?? Guid.NewGuid().ToString("N");
        _title = NativeTheme.TextArea("sr6-life-path-chapter-title-input", chapter?.Title ?? "");
        _text = NativeTheme.TextArea("sr6-life-path-chapter-text-input", chapter?.Text ?? "");
        Title = PhoneStrings.Get("LifePathChapters", "Your chapters");
        AutomationId = "sr6-life-path-chapter-editor";
        Content = new ScrollView { Content = _body };
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        Retire();
        _body.Clear();
    }

    private void Retire()
    {
        _retired = true;
        Coordinator.RetireSr6LifePathChapterReview(_preview);
        _preview = null;
        _title.Text = _text.Text = string.Empty;
    }

    protected override void Refresh()
    {
        if (!Coordinator.IsSr6LifePathStoryOwnerVisible(_story))
        {
            Retire();
            _message = "LifePathStoryReopen";
        }
        else if (_busy) return;
        else if (!_retired && !Coordinator.IsSr6LifePathStoryCurrent(_story))
        {
            Retire();
            _message = "LifePathStoryReopen";
        }
        _body.Clear();
        if (_message is { } message)
        {
            var status = NativeTheme.Body(PhoneStrings.Get(message, "Reopen Life Path to read the saved chapter."), NativeTheme.Muted);
            status.AutomationId = "sr6-life-path-chapter-status";
            _body.Add(status);
        }
        if (_retired) return;
        _body.Add(NativeTheme.Body(PhoneStrings.Get("LifePathChapterScope",
            "These are your own words. Licensed Life Path rules and module choices are not available."), NativeTheme.Muted));
        long appearance = CaptureAppearanceGeneration();
        bool Current() => !_retired && IsCurrentAppearanceGeneration(appearance)
            && Coordinator.IsSr6LifePathStoryOwnerVisible(_story);
        if (_preview is { } preview)
        {
            _body.Add(NativeTheme.Title(PhoneStrings.Get("LifePathChapterReview", "Review chapter"), 22));
            _body.Add(NativeTheme.Title(preview.Chapter.Title, 21));
            var prose = NativeTheme.BookProse(preview.Chapter.Text);
            prose.AutomationId = "sr6-life-path-chapter-review-text";
            _body.Add(prose);
            AddButton("LifePathChapterSave", "Save chapter", "save", async () =>
            {
                if (!ReferenceEquals(_preview, preview)) return;
                var result = await Coordinator.ConfirmSr6LifePathChapterAsync(preview, true, Current);
                if (!Current()) return;
                _message = result.MessageKey;
                Retire();
            });
            AddButton("LifePathChapterChange", "Keep editing", "change", () =>
            {
                Coordinator.RetireSr6LifePathChapterReview(_preview);
                _preview = null;
                return Task.CompletedTask;
            });
        }
        else
        {
            _body.Add(NativeTheme.FieldLabel(PhoneStrings.Get("LifePathChapterTitle", "Chapter title")));
            _body.Add(_title);
            _body.Add(NativeTheme.FieldLabel(PhoneStrings.Get("LifePathChapterText", "Chapter text")));
            _body.Add(_text);
            AddButton("LifePathChapterReview", "Review chapter", "review", async () =>
            {
                var chapter = new Sr6LifePathPlayerChapter(_chapterId, _title.Text ?? "", _text.Text ?? "");
                var result = await Coordinator.PreviewSr6LifePathChapterAsync(_story, chapter, Current);
                if (!Current()) return;
                _preview = result.Value;
                _message = _preview is null ? "LifePathChapterInvalid" : null;
            });
        }
        AddButton("LifePathStoryCancel", "Cancel", "cancel", async () =>
        {
            Retire();
            await Navigation.PopAsync();
        });

        void AddButton(string key, string fallback, string id, Func<Task> action)
        {
            var button = NativeTheme.SecondaryButton(PhoneStrings.Get(key, fallback));
            button.AutomationId = "sr6-life-path-chapter-" + id;
            button.Clicked += async (_, _) => await RunAsync(async () =>
            {
                if (_busy || !Current() || !Coordinator.IsSr6LifePathStoryCurrent(_story)
                    || !_body.Children.Contains(button)) return;
                _busy = true;
                _body.IsEnabled = false;
                try { await action(); }
                finally
                {
                    _busy = false;
                    _body.IsEnabled = true;
                    if (IsCurrentAppearanceGeneration(appearance)) Refresh();
                }
            });
            _body.Add(button);
        }
    }
}
