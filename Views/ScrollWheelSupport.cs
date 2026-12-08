using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace YBackup.Views;

internal static class ScrollWheelSupport
{
    private sealed class Registration;
    private static readonly ConditionalWeakTable<ScrollViewer, Registration> Registrations = new();

    public static void Attach(ScrollViewer viewer)
    {
        if (Registrations.TryGetValue(viewer, out _)) return;
        Registrations.Add(viewer, new Registration());
        // Give empty space in the viewport the same wheel target as its items.
        viewer.Background ??= new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        viewer.AddHandler(UIElement.PointerWheelChangedEvent,
            new PointerEventHandler((_, args) => Handle(viewer, args)), true);
    }

    public static void AttachDialog(ContentDialog dialog, ScrollViewer viewer, FrameworkElement? wheelSurface = null)
    {
        var surface = wheelSurface ?? viewer;
        viewer.Background ??= new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        viewer.IsTabStop = true;
        viewer.TabIndex = 0;
        bool opening = true;
        bool retryQueued = false;
        double pendingX = 0;
        double pendingY = 0;

        void ApplyPendingWheel()
        {
            if (viewer.ViewportWidth <= 0 || viewer.ViewportHeight <= 0) return;
            if (pendingX == 0 && pendingY == 0) return;

            var x = Math.Clamp(viewer.HorizontalOffset + pendingX, 0, viewer.ScrollableWidth);
            var y = Math.Clamp(viewer.VerticalOffset + pendingY, 0, viewer.ScrollableHeight);
            var horizontal = pendingX != 0 && Math.Abs(x - viewer.HorizontalOffset) > 0.1;
            var vertical = pendingY != 0 && Math.Abs(y - viewer.VerticalOffset) > 0.1;
            if (!horizontal && !vertical)
            {
                if (!opening) pendingX = pendingY = 0;
                return;
            }
            if (viewer.ChangeView(horizontal ? x : null, vertical ? y : null, null, disableAnimation: true))
                pendingX = pendingY = 0;
        }

        // Route from the dialog itself so the first wheel event can reach the
        // viewport even when its native input handler is still initializing.
        dialog.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler((_, args) =>
        {
            var wheel = args.GetCurrentPoint(surface).Properties;
            if (wheel.MouseWheelDelta == 0 || IsKeyDown(0x11) || !ContainsPointer(surface, args)) return;
            var horizontal = wheel.IsHorizontalMouseWheel || IsKeyDown(0x10);
            if (horizontal ? viewer.HorizontalScrollMode == ScrollMode.Disabled : viewer.VerticalScrollMode == ScrollMode.Disabled) return;

            var change = wheel.MouseWheelDelta * (wheel.IsHorizontalMouseWheel ? 0.75 : -0.75);
            if (horizontal) pendingX += change;
            else pendingY += change;
            args.Handled = true;
            ApplyPendingWheel();
            if (retryQueued || (pendingX == 0 && pendingY == 0)) return;
            retryQueued = viewer.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Normal, () =>
            {
                retryQueued = false;
                if (viewer.XamlRoot is not null) ApplyPendingWheel();
                if (!opening) pendingX = pendingY = 0;
            });
        }), true);
        viewer.Loaded += (_, _) => ApplyPendingWheel();
        dialog.Opened += (_, _) =>
        {
            opening = false;
            viewer.UpdateLayout();
            ApplyPendingWheel();
            pendingX = pendingY = 0;
        };
        dialog.Closed += (_, _) =>
        {
            opening = false;
            pendingX = pendingY = 0;
        };
    }

    private static void Handle(ScrollViewer viewer, PointerRoutedEventArgs args)
    {
        var wheel = args.GetCurrentPoint(viewer).Properties;
        if (wheel.MouseWheelDelta == 0 || IsKeyDown(0x11)) return; // Ctrl belongs to interface zoom.
        if (!ContainsPointer(viewer, args)) return;

        var horizontal = wheel.IsHorizontalMouseWheel || IsKeyDown(0x10);
        var change = wheel.MouseWheelDelta * (wheel.IsHorizontalMouseWheel ? 0.75 : -0.75);
        // Only the first registered viewer handles the event. An editor or
        // native list inside it keeps its own wheel input while it can move.
        for (var node = args.OriginalSource as DependencyObject; node is not null; node = VisualTreeHelper.GetParent(node))
        {
            if (node is not ScrollViewer source) continue;
            if (source == viewer) break;
            // A scroller can receive a wheel event from a focused or clipped
            // child even when its visible viewport is outside the pointer.
            if (!ContainsPointer(source, args)) continue;
            if (Registrations.TryGetValue(source, out _) || CanScroll(source, horizontal, change)) return;
        }

        // Try the closest viewer first. At either edge, continue with its
        // containing viewer in the same event, even if WinUI marked it handled.
        for (DependencyObject? node = viewer; node is not null; node = VisualTreeHelper.GetParent(node))
        {
            if (node is not ScrollViewer target || !Registrations.TryGetValue(target, out _) ||
                !CanScroll(target, horizontal, change)) continue;

            var offset = Offset(target, horizontal);
            var next = Math.Clamp(offset + change, 0, Limit(target, horizontal));
            if (target.ChangeView(horizontal ? next : null, horizontal ? null : next, null, disableAnimation: true))
            {
                args.Handled = true;
                return;
            }
        }
    }

    private static bool ContainsPointer(FrameworkElement element, PointerRoutedEventArgs args)
    {
        var point = args.GetCurrentPoint(element).Position;
        return point.X >= 0 && point.X < element.ActualWidth && point.Y >= 0 && point.Y < element.ActualHeight;
    }

    private static bool CanScroll(ScrollViewer viewer, bool horizontal, double change)
    {
        if (horizontal ? viewer.HorizontalScrollMode == ScrollMode.Disabled : viewer.VerticalScrollMode == ScrollMode.Disabled)
            return false;
        var offset = Offset(viewer, horizontal);
        return change < 0 ? offset > 0.1 : Limit(viewer, horizontal) - offset > 0.1;
    }

    private static double Offset(ScrollViewer viewer, bool horizontal) => horizontal ? viewer.HorizontalOffset : viewer.VerticalOffset;
    private static double Limit(ScrollViewer viewer, bool horizontal) => horizontal ? viewer.ScrollableWidth : viewer.ScrollableHeight;
    private static bool IsKeyDown(int virtualKey) => (GetKeyState(virtualKey) & 0x8000) != 0;

    [DllImport("user32.dll")]
    private static extern short GetKeyState(int virtualKey);
}
