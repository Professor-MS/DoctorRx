using System;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using DoctorRx.Presentation.Converters;

namespace DoctorRx.Tests;

/// <summary>
/// Lightweight in-repo STA thread helper for executing WPF UI test assertions without external packages.
/// </summary>
public static class StaTestRunner
{
    private static readonly object SyncLock = new();

    public static void Run(Action action)
    {
        Exception? exception = null;
        var thread = new Thread(() =>
        {
            try
            {
                EnsureApplicationContext();
                action();
            }
            catch (Exception ex)
            {
                exception = ex;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (exception != null)
        {
            ExceptionDispatchInfo.Capture(exception).Throw();
        }
    }

    public static Task RunAsync(Func<Task> action)
    {
        var tcs = new TaskCompletionSource();
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            EnsureApplicationContext();

            _ = ExecuteAsync();
            Dispatcher.Run();

            async Task ExecuteAsync()
            {
                try
                {
                    await action();
                    tcs.SetResult();
                }
                catch (Exception ex)
                {
                    tcs.SetException(ex);
                }
                finally
                {
                    dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
                }
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return tcs.Task;
    }

    public static void EnsureApplicationContext()
    {
        lock (SyncLock)
        {
            if (System.Windows.Application.Current == null)
            {
                DoctorRx.Presentation.Behaviors.SmoothScrollBehavior.RegisterGlobalHandlers();
                var app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };

                app.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("/DoctorRx;component/Theme/Colors.xaml", UriKind.RelativeOrAbsolute)
                });
                app.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("/DoctorRx;component/Theme/Icons.xaml", UriKind.RelativeOrAbsolute)
                });
                app.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("/DoctorRx;component/Theme/Styles.xaml", UriKind.RelativeOrAbsolute)
                });

                app.Resources.Add("BoolToVisConverter", new BooleanToVisibilityConverter());
                app.Resources.Add("InverseBoolToVisConverter", new InverseBoolToVisibilityConverter());
                app.Resources.Add("CountToVisConverter", new CountToVisibilityConverter());
                app.Resources.Add("FollowUpModeDisplayConverter", new FollowUpModeDisplayConverter());
                app.Resources.Add("InverseBoolConverter", new InverseBoolConverter());
                app.Resources.Add("FileSizeConverter", new FileSizeConverter());
                app.Resources.Add("CountToZeroVisConverter", new InverseBoolToVisibilityConverter());
                app.Resources.Add("EnumDisplayConverter", new EnumDisplayConverter());
            }
        }
    }
}
