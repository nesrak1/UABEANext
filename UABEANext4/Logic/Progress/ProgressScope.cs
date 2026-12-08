using System;
using System.Threading;

namespace UABEANext4.Logic.Progress;

public sealed class ProgressScope : IDisposable
{
    private readonly ProgressService _progService;
    private readonly int _total;
    private int _value;
    private int _lastPartIdx;

    // progress steps every 100/20 = 5% of the progressbar
    private const int PartCount = 20; // aka buckets (what's a good name for this?)

    private int _finished;
    internal bool IsFinished => Volatile.Read(ref _finished) != 0;

    public ProgressScope(ProgressService progService, int total)
    {
        if (total <= 0)
            throw new ArgumentOutOfRangeException(nameof(total), "Total must be greater than 0.");

        _progService = progService;
        _total = total;
        _value = 0;
        _lastPartIdx = 0;
    }

    // todo: text could also be a lambda function if we
    // want to lazy load text instead of allocating a
    // bunch of strings we might not use.
    public void Increment(string text)
    {
        var newValue = Interlocked.Increment(ref _value);
        var newPartIdx = newValue * PartCount / _total;

        // atomically check if we've passed into a new progressbar step
        // this is essentially: if (newPartIdx > _lastPartIdx) _lastPartIdx = newPartIdx;
        while (true)
        {
            var oldLastPartIdx = Volatile.Read(ref _lastPartIdx);
            if (newPartIdx <= oldLastPartIdx)
                return;

            if (Interlocked.CompareExchange(ref _lastPartIdx, newPartIdx, oldLastPartIdx) == oldLastPartIdx)
                break;

            // if we're here, somebody got to _lastPartIdx before we did. try again.
        }

        _progService.Update((float)newPartIdx / PartCount, text, () => !IsFinished);
    }

    public void Complete(string text)
    {
        if (Interlocked.Exchange(ref _finished, 1) == 1)
            return;

        _progService.Update(1f, text, () => IsFinished);
    }

    public void Dispose()
    {
        _progService.End();
    }
}