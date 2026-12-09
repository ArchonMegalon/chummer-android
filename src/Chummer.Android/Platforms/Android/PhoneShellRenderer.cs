using Android.Util;
using Android.Views;
using Android.Widget;
using AndroidX.AppCompat.Widget;
using Chummer.Android.Native;
using Google.Android.Material.AppBar;
using Google.Android.Material.BottomNavigation;
using Microsoft.Maui.Controls.Handlers.Compatibility;
using Microsoft.Maui.Controls.Platform.Compatibility;
using Microsoft.Maui.Platform;
using AView = Android.Views.View;
using AToolbar = AndroidX.AppCompat.Widget.Toolbar;

namespace Chummer.Android;

// Retain MAUI's native navigation and lifecycle. Its app-bar padding paints the
// Android status-bar area; Material 1.12 tab labels otherwise ignore font scale.
public sealed class PhoneShellRenderer : ShellRenderer
{
    protected override IShellToolbarAppearanceTracker CreateToolbarAppearanceTracker() =>
        new ToolbarAppearance(this);

    protected override IShellBottomNavViewAppearanceTracker CreateBottomNavViewAppearanceTracker(ShellItem item) =>
        new TabAppearance(this, item);

    internal static void RefreshChrome(AView? root)
    {
        if (root is AToolbar toolbar)
        {
            ApplyToolbar(toolbar);
        }
        else if (root is BottomNavigationView tabs)
        {
            ApplyTabs(tabs);
            return;
        }

        if (root is ViewGroup group)
        {
            for (int i = 0; i < group.ChildCount; i++)
                RefreshChrome(group.GetChildAt(i));
        }
    }

    private static int Dp(AView view, float value) =>
        (int)Math.Ceiling(TypedValue.ApplyDimension(ComplexUnitType.Dip, value, view.Resources!.DisplayMetrics));

    private static void SetHeight(AView view, int height)
    {
        if (view.LayoutParameters is { } layout && layout.Height != height)
        {
            layout.Height = height;
            view.LayoutParameters = layout;
        }
    }

    private static void ApplyToolbar(AToolbar toolbar)
    {
        if (toolbar.Handle == IntPtr.Zero || !toolbar.IsAttachedToWindow) return;
        bool dark = (toolbar.Resources?.Configuration?.UiMode & global::Android.Content.Res.UiMode.NightMask)
            == global::Android.Content.Res.UiMode.NightYes;
        var background = (dark ? NativeTheme.DarkSurface : NativeTheme.Surface).ToPlatform();
        for (var parent = toolbar.Parent; parent is AView view; parent = view.Parent)
        {
            if (view is AppBarLayout appBar)
            {
                appBar.SetBackgroundColor(background);
                break;
            }
        }

        int lineHeight = 0;
        for (int i = 0; i < toolbar.ChildCount; i++)
        {
            if (toolbar.GetChildAt(i) is TextView title)
            {
                title.SetTextSize(ComplexUnitType.Sp, title.Text == toolbar.Title ? 20 : 14);
                lineHeight = Math.Max(lineHeight, title.LineHeight);
            }
            else if (toolbar.GetChildAt(i) is AndroidX.AppCompat.Widget.ActionMenuView menu)
            {
                for (int j = 0; j < menu.ChildCount; j++)
                {
                    if (menu.GetChildAt(j) is TextView action)
                    {
                        action.SetTextSize(ComplexUnitType.Sp, 14);
                        lineHeight = Math.Max(lineHeight, action.LineHeight);
                    }
                }
            }
        }
        SetHeight(toolbar, Math.Max(Dp(toolbar, 56), lineHeight + Dp(toolbar, 16)));
    }

    private static void ApplyTabs(BottomNavigationView tabs)
    {
        if (tabs.Handle == IntPtr.Zero || !tabs.IsAttachedToWindow) return;
        int lineHeight = 0;
        var pending = new Stack<AView>();
        pending.Push(tabs);
        while (pending.TryPop(out var view))
        {
            if (view is TextView label)
            {
                if (label.Id == Resource.Id.navigation_bar_item_small_label_view)
                    label.SetTextSize(ComplexUnitType.Sp, 12);
                else if (label.Id == Resource.Id.navigation_bar_item_large_label_view)
                    label.SetTextSize(ComplexUnitType.Sp, 14);
                else
                    continue;
                lineHeight = Math.Max(lineHeight, label.LineHeight);
            }
            if (view is ViewGroup group)
            {
                for (int i = 0; i < group.ChildCount; i++)
                    if (group.GetChildAt(i) is { } child) pending.Push(child);
            }
        }
        // Material adds window-inset padding only for non-exact measurements.
        // Our explicit height must include it to preserve space for icons and labels.
        int contentHeight = Math.Max(Dp(tabs, 56), tabs.ItemIconSize + lineHeight + Dp(tabs, 16));
        SetHeight(tabs, contentHeight + tabs.PaddingTop + tabs.PaddingBottom);
    }

    private sealed class ToolbarAppearance(IShellContext context) : ShellToolbarAppearanceTracker(context)
    {
        public override void SetAppearance(AToolbar toolbar, IShellToolbarTracker tracker, ShellAppearance appearance)
        {
            base.SetAppearance(toolbar, tracker, appearance);
            toolbar.Post(() => ApplyToolbar(toolbar));
        }

        public override void ResetAppearance(AToolbar toolbar, IShellToolbarTracker tracker)
        {
            base.ResetAppearance(toolbar, tracker);
            toolbar.Post(() => ApplyToolbar(toolbar));
        }
    }

    private sealed class TabAppearance(IShellContext context, ShellItem item) : ShellBottomNavViewAppearanceTracker(context, item)
    {
        public override void SetAppearance(BottomNavigationView tabs, IShellAppearanceElement appearance)
        {
            base.SetAppearance(tabs, appearance);
            tabs.Post(() => ApplyTabs(tabs));
        }

        public override void ResetAppearance(BottomNavigationView tabs)
        {
            base.ResetAppearance(tabs);
            tabs.Post(() => ApplyTabs(tabs));
        }
    }
}
