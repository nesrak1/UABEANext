using Avalonia.Threading;
using System;
using System.Reactive.Concurrency;
using System.Reactive.Disposables;

namespace UABEANext4.Logic.Schedulers;

// use this class with DynamicData (with ObserveOn)
public sealed class AvaloniaDispatcherScheduler : IScheduler
{
    private readonly DispatcherPriority _priority;
    public AvaloniaDispatcherScheduler(DispatcherPriority? priority = null)
        => _priority = priority ?? DispatcherPriority.Background;

    public DateTimeOffset Now => DateTimeOffset.UtcNow;

    public IDisposable Schedule<TState>(TState state, Func<IScheduler, TState, IDisposable> action)
    {
        var disposable = new SingleAssignmentDisposable();
        Dispatcher.UIThread.Post(() =>
        {
            if (!disposable.IsDisposed)
            {
                disposable.Disposable = action(this, state);
            }
        }, _priority);
        return disposable;
    }

    public IDisposable Schedule<TState>(TState state, TimeSpan dueTime, Func<IScheduler, TState, IDisposable> action)
    {
        var disposable = new SingleAssignmentDisposable();
        DispatcherTimer.RunOnce(() =>
        {
            if (!disposable.IsDisposed)
            {
                disposable.Disposable = action(this, state);
            }
        }, dueTime, _priority);
        return disposable;
    }

    public IDisposable Schedule<TState>(TState state, DateTimeOffset dueTime, Func<IScheduler, TState, IDisposable> action)
    {
        var timeSpan = dueTime - Now;
        var schedDueTime = timeSpan > TimeSpan.Zero ? timeSpan : TimeSpan.Zero;
        return Schedule(state, schedDueTime, action);
    }
}