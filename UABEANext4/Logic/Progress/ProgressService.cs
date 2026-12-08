using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace UABEANext4.Logic.Progress;

public partial class ProgressService : ObservableObject
{
    [ObservableProperty]
    public partial float Progress { get; private set; } = 0f;
    [ObservableProperty]
    public partial string Text { get; private set; } = string.Empty;

    public bool IsBusy => _sema.CurrentCount == 0;

    private readonly SemaphoreSlim _sema = new(1, 1);

    public async Task<ProgressScope> BeginAsync(
        int total, string initialText = "", CancellationToken waitCt = default)
    {
        await _sema.WaitAsync(waitCt);

        if (!string.IsNullOrEmpty(initialText))
            Update(0f, initialText);
        else
            Update(0f, Text);

        return new ProgressScope(this, total);
    }

    public void Clear()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (IsBusy)
                return;

            Progress = 0f;
            Text = string.Empty;
        }, DispatcherPriority.Background);
    }

    public void SetText(string text)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (IsBusy)
                return;

            Text = text;
        }, DispatcherPriority.Background);
    }

    internal void End()
    {
        _sema.Release();
    }

    internal void Update(float progress, string text, Func<bool>? finalCheck = null)
    {
        Dispatcher.UIThread.Post(() =>
        {
            // double check we're not still updating the progress after final
            if (finalCheck is not null && !finalCheck.Invoke())
                return;

            Progress = progress;
            Text = text;
        }, DispatcherPriority.Background);
    }
}