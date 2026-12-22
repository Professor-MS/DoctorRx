using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DoctorRx.Presentation.Behaviors;
using DoctorRx.Presentation.Views;
using Xunit;

namespace DoctorRx.Tests;

public class SmoothScrollBehaviorTests
{
    private static ScrollViewer CreateScrollableHost(double viewportHeight, double contentHeight, UIElement? child = null)
    {
        var content = child ?? new Border { Height = contentHeight, Width = 200 };
        var sv = new ScrollViewer
        {
            Height = viewportHeight,
            Width = 220,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = content
        };
        sv.Measure(new Size(220, viewportHeight));
        sv.Arrange(new Rect(0, 0, 220, viewportHeight));
        sv.UpdateLayout();
        return sv;
    }

    private static MouseWheelEventArgs CreateWheelArgs(int delta, object? source = null)
    {
        var args = new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, delta)
        {
            RoutedEvent = UIElement.PreviewMouseWheelEvent,
            Source = source
        };
        return args;
    }

    [Fact]
    public void ForwardsToParent_WhenInnerScrollViewerIsAtEnd_OrNonScrollable()
    {
        StaTestRunner.Run(() =>
        {
            var inner = CreateScrollableHost(viewportHeight: 100, contentHeight: 300);
            var outerStack = new StackPanel();
            outerStack.Children.Add(inner);
            outerStack.Children.Add(new Border { Height = 500, Width = 200 });

            var outer = CreateScrollableHost(viewportHeight: 200, contentHeight: 800, child: outerStack);

            // Inner is at top (offset 0), scroll UP (delta +120) -> must forward to outer (which is at 0, or test scrolling down first)
            outer.ScrollToVerticalOffset(100);
            outer.UpdateLayout();
            inner.ScrollToVerticalOffset(0);
            inner.UpdateLayout();

            inner.RaiseEvent(CreateWheelArgs(+120, inner));
            inner.UpdateLayout();
            outer.UpdateLayout();
            Assert.Equal(0, inner.VerticalOffset);
            Assert.True(outer.VerticalOffset < 100, $"Expected outer to scroll up from 100, got {outer.VerticalOffset}");

            // Inner is at bottom (ScrollableHeight = 200), scroll DOWN (delta -120) -> must forward to outer
            double outerBefore = outer.VerticalOffset;
            inner.ScrollToVerticalOffset(inner.ScrollableHeight);
            inner.UpdateLayout();

            inner.RaiseEvent(CreateWheelArgs(-120, inner));
            inner.UpdateLayout();
            outer.UpdateLayout();
            Assert.Equal(inner.ScrollableHeight, inner.VerticalOffset);
            Assert.True(outer.VerticalOffset > outerBefore, $"Expected outer to scroll down from {outerBefore}, got {outer.VerticalOffset}");
        });
    }

    [Fact]
    public void DoesNotForward_WhenInnerScrollViewerCanStillScroll()
    {
        StaTestRunner.Run(() =>
        {
            var inner = CreateScrollableHost(viewportHeight: 100, contentHeight: 400);
            var outerStack = new StackPanel();
            outerStack.Children.Add(inner);
            outerStack.Children.Add(new Border { Height = 500, Width = 200 });

            var outer = CreateScrollableHost(viewportHeight: 200, contentHeight: 900, child: outerStack);
            outer.ScrollToVerticalOffset(50);
            inner.ScrollToVerticalOffset(50);
            outer.UpdateLayout();
            inner.UpdateLayout();

            // Inner can scroll down -> only inner moves, outer stays at 50
            inner.RaiseEvent(CreateWheelArgs(-120, inner));
            inner.UpdateLayout();
            outer.UpdateLayout();
            Assert.True(inner.VerticalOffset > 50);
            Assert.Equal(50, outer.VerticalOffset);
        });
    }

    [Fact]
    public void DoesNotForward_FromOpenComboBox()
    {
        StaTestRunner.Run(() =>
        {
            var combo = new ComboBox
            {
                Width = 150,
                IsDropDownOpen = true
            };
            combo.Items.Add("Item 1");
            combo.Items.Add("Item 2");

            var inner = CreateScrollableHost(viewportHeight: 100, contentHeight: 100, child: combo);
            var outerStack = new StackPanel();
            outerStack.Children.Add(inner);
            outerStack.Children.Add(new Border { Height = 500, Width = 200 });

            var outer = CreateScrollableHost(viewportHeight: 200, contentHeight: 700, child: outerStack);
            var hostWindow = new Window { Content = outer, Width = 300, Height = 300, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
            hostWindow.Show();
            combo.IsDropDownOpen = true;
            outer.ScrollToVerticalOffset(100);
            outer.UpdateLayout();

            Assert.True(combo.IsDropDownOpen);

            // Wheel originating from open ComboBox must NOT forward to outer ScrollViewer
            combo.RaiseEvent(CreateWheelArgs(-120, combo));
            outer.UpdateLayout();
            Assert.Equal(100, outer.VerticalOffset);
            combo.IsDropDownOpen = false;
            hostWindow.Close();
        });
    }

    [Fact]
    public void SmallDeltaPrecisionTouchpad_AndNormal120DeltaWheel_ScrollProportionally()
    {
        StaTestRunner.Run(() =>
        {
            var sv = CreateScrollableHost(viewportHeight: 200, contentHeight: 1000);

            // Precision touchpad small delta (-15 -> 15/120 * 48 = 6 px)
            sv.RaiseEvent(CreateWheelArgs(-15, sv));
            sv.UpdateLayout();
            Assert.Equal(6.0, sv.VerticalOffset, 2);

            // Normal mouse wheel delta (-120 -> 48 px)
            sv.RaiseEvent(CreateWheelArgs(-120, sv));
            sv.UpdateLayout();
            Assert.Equal(54.0, sv.VerticalOffset, 2);
        });
    }

    [Fact]
    public void NestedTwice_ForwardsThroughMiddleToOutermost_WhenBothInnerAndMiddleAreAtEnd()
    {
        StaTestRunner.Run(() =>
        {
            var innermost = CreateScrollableHost(viewportHeight: 80, contentHeight: 200);
            var middleStack = new StackPanel();
            middleStack.Children.Add(innermost);
            middleStack.Children.Add(new Border { Height = 300, Width = 200 });

            var middle = CreateScrollableHost(viewportHeight: 150, contentHeight: 400, child: middleStack);
            var outerStack = new StackPanel();
            outerStack.Children.Add(middle);
            outerStack.Children.Add(new Border { Height = 500, Width = 200 });

            var outermost = CreateScrollableHost(viewportHeight: 200, contentHeight: 800, child: outerStack);

            // Case 1: innermost at bottom, middle can still scroll -> middle scrolls, outermost stays 0
            innermost.ScrollToVerticalOffset(innermost.ScrollableHeight);
            innermost.UpdateLayout();

            innermost.RaiseEvent(CreateWheelArgs(-120, innermost));
            middle.UpdateLayout();
            outermost.UpdateLayout();
            Assert.True(middle.VerticalOffset > 0);
            Assert.Equal(0, outermost.VerticalOffset);

            // Case 2: both innermost and middle at bottom -> outermost scrolls
            middle.ScrollToVerticalOffset(middle.ScrollableHeight);
            middle.UpdateLayout();

            innermost.RaiseEvent(CreateWheelArgs(-120, innermost));
            outermost.UpdateLayout();
            Assert.True(outermost.VerticalOffset > 0);
        });
    }

    [Fact]
    public void DashboardView_SummaryDataGrids_HaveNoInnerVerticalScrollbars()
    {
        StaTestRunner.Run(() =>
        {
            var dashboard = new DashboardView();
            dashboard.Measure(new Size(1100, 750));
            dashboard.Arrange(new Rect(0, 0, 1100, 750));
            dashboard.UpdateLayout();

            var grids = FindVisualChildren<DataGrid>(dashboard);
            Assert.Equal(4, grids.Count);
            foreach (var grid in grids)
            {
                Assert.Equal(ScrollBarVisibility.Disabled, ScrollViewer.GetVerticalScrollBarVisibility(grid));
                Assert.True(double.IsPositiveInfinity(grid.MaxHeight), "Dashboard summary DataGrids must not clamp MaxHeight with an inner scrollbar.");
            }
        });
    }

    private static System.Collections.Generic.List<T> FindVisualChildren<T>(DependencyObject root) where T : DependencyObject
    {
        var list = new System.Collections.Generic.List<T>();
        int count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T typed) list.Add(typed);
            list.AddRange(FindVisualChildren<T>(child));
        }
        return list;
    }
}
