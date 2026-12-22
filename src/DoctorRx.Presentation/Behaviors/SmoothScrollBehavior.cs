using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace DoctorRx.Presentation.Behaviors;

/// <summary>
/// Global mouse-wheel and precision-touchpad scrolling behavior.
/// - Scrolls by a pixel offset proportional to e.Delta for smooth precision-touchpad scrolling.
/// - Forwards wheel events to ancestor ScrollViewers when the inner ScrollViewer cannot scroll further.
/// - Preserves open ComboBox dropdown / Popup scrolling, Shift+wheel horizontal scrolling, and Ctrl+wheel zoom.
/// </summary>
public static class SmoothScrollBehavior
{
    public const double PixelsPerWheelDetent = 48.0;
    private static bool _globalHandlersRegistered;

    public static readonly DependencyProperty IsEnabledProperty =
        DependencyProperty.RegisterAttached(
            "IsEnabled",
            typeof(bool),
            typeof(SmoothScrollBehavior),
            new PropertyMetadata(false, OnIsEnabledChanged));

    public static bool GetIsEnabled(DependencyObject obj) => (bool)obj.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(DependencyObject obj, bool value) => obj.SetValue(IsEnabledProperty, value);

    public static void RegisterGlobalHandlers()
    {
        if (_globalHandlersRegistered)
        {
            return;
        }
        _globalHandlersRegistered = true;

        EventManager.RegisterClassHandler(
            typeof(ScrollViewer),
            UIElement.PreviewMouseWheelEvent,
            new MouseWheelEventHandler(OnScrollViewerPreviewMouseWheel),
            handledEventsToo: false);

        EventManager.RegisterClassHandler(
            typeof(DataGrid),
            FrameworkElement.LoadedEvent,
            new RoutedEventHandler(OnItemsControlLoaded));

        EventManager.RegisterClassHandler(
            typeof(ListBox),
            FrameworkElement.LoadedEvent,
            new RoutedEventHandler(OnItemsControlLoaded));
    }

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ScrollViewer sv)
        {
            sv.PreviewMouseWheel -= OnScrollViewerPreviewMouseWheel;
            if ((bool)e.NewValue)
            {
                sv.PreviewMouseWheel += OnScrollViewerPreviewMouseWheel;
            }
        }
        else if (d is ItemsControl ic && (bool)e.NewValue)
        {
            VirtualizingPanel.SetScrollUnit(ic, ScrollUnit.Pixel);
        }
    }

    private static void OnItemsControlLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is ItemsControl ic)
        {
            VirtualizingPanel.SetScrollUnit(ic, ScrollUnit.Pixel);
        }
    }

    private static void OnScrollViewerPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Handled || e.Delta == 0)
        {
            return;
        }

        // Preserve Ctrl+wheel (e.g., zoom)
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            return;
        }

        if (sender is not ScrollViewer sv)
        {
            return;
        }

        // Let the innermost ScrollViewer containing OriginalSource handle the tunneling event first
        var origin = e.OriginalSource as DependencyObject;
        var nearestSv = FindNearestScrollViewer(origin);
        if (nearestSv != null && !ReferenceEquals(nearestSv, sv))
        {
            return;
        }

        // Do not intercept if this ScrollViewer is inside a Popup (let the Popup's ScrollViewer scroll normally)
        var root = PresentationSource.FromVisual(sv)?.RootVisual;
        if (root != null && root.GetType().Name.Contains("PopupRoot", StringComparison.Ordinal))
        {
            return;
        }

        // Do not scroll or forward page ScrollViewers when an open ComboBox owns the event
        if (IsInsideOpenComboBox(origin ?? e.Source as DependencyObject))
        {
            e.Handled = true;
            return;
        }

        // Ensure pixel-unit scrolling on virtualized parents (e.g., DataGrid / ListBox)
        if (sv.TemplatedParent is ItemsControl ic)
        {
            VirtualizingPanel.SetScrollUnit(ic, ScrollUnit.Pixel);
        }

        bool isHorizontal = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        if (TryScrollOrForward(sv, e.Delta, isHorizontal))
        {
            e.Handled = true;
        }
    }

    internal static bool TryScrollOrForward(ScrollViewer sv, int delta, bool isHorizontal)
    {
        var current = sv;
        while (current != null)
        {
            if (CanScrollInDirection(current, delta, isHorizontal))
            {
                double offsetDelta = CalculateScrollOffsetDelta(current, delta, isHorizontal);
                if (isHorizontal)
                {
                    double next = Math.Clamp(current.HorizontalOffset - offsetDelta, 0, current.ScrollableWidth);
                    current.ScrollToHorizontalOffset(next);
                }
                else
                {
                    double next = Math.Clamp(current.VerticalOffset - offsetDelta, 0, current.ScrollableHeight);
                    current.ScrollToVerticalOffset(next);
                }
                return true;
            }

            current = FindParentScrollViewer(current);
        }

        return false;
    }

    internal static bool CanScrollInDirection(ScrollViewer sv, int delta, bool isHorizontal)
    {
        bool scrollingBackward = delta > 0; // Up or Left

        if (isHorizontal)
        {
            if (sv.ScrollableWidth <= 0.01) return false;
            return scrollingBackward
                ? sv.HorizontalOffset > 0.01
                : sv.HorizontalOffset < sv.ScrollableWidth - 0.01;
        }

        if (sv.ScrollableHeight <= 0.01) return false;
        return scrollingBackward
            ? sv.VerticalOffset > 0.01
            : sv.VerticalOffset < sv.ScrollableHeight - 0.01;
    }

    internal static double CalculateScrollOffsetDelta(ScrollViewer sv, int delta, bool isHorizontal)
    {
        // If CanContentScroll is true with Item-based scrolling (not Pixel), scale in item units
        if (!isHorizontal && sv.CanContentScroll && sv.TemplatedParent is ItemsControl ic &&
            VirtualizingPanel.GetScrollUnit(ic) == ScrollUnit.Item)
        {
            return (delta / 120.0) * 3.0;
        }

        return (delta / 120.0) * PixelsPerWheelDetent;
    }

    private static bool IsInsideOpenComboBox(DependencyObject? origin)
    {
        var current = origin;
        while (current != null)
        {
            if (current is ComboBox combo && combo.IsDropDownOpen)
            {
                return true;
            }
            if (current is Popup)
            {
                return true;
            }
            current = GetParent(current);
        }

        return false;
    }

    internal static ScrollViewer? FindNearestScrollViewer(DependencyObject? element)
    {
        var current = element;
        while (current != null)
        {
            if (current is ScrollViewer sv)
            {
                return sv;
            }
            current = GetParent(current);
        }
        return null;
    }

    internal static ScrollViewer? FindParentScrollViewer(DependencyObject child)
    {
        var current = GetParent(child);
        while (current != null)
        {
            if (current is ScrollViewer parentSv)
            {
                return parentSv;
            }
            current = GetParent(current);
        }
        return null;
    }

    private static DependencyObject? GetParent(DependencyObject element)
    {
        if (element is Visual || element is System.Windows.Media.Media3D.Visual3D)
        {
            var visualParent = VisualTreeHelper.GetParent(element);
            if (visualParent != null)
            {
                return visualParent;
            }
        }
        return LogicalTreeHelper.GetParent(element);
    }
}
