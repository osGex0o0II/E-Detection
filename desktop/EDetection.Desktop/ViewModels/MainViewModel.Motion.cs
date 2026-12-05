using EDetection.Desktop.Infrastructure;
using Microsoft.UI.Dispatching;

namespace EDetection.Desktop.ViewModels;

public sealed partial class MainViewModel
{
    private static readonly TimeSpan DetailSearchDebounce = TimeSpan.FromMilliseconds(175);

    private DispatcherDebouncer? _detailSearchDebouncer;
    private bool _suppressDetailPreviewRefresh;

    private void QueueDetailSearchRefresh()
    {
        if (_suppressDetailPreviewRefresh)
        {
            return;
        }

        var dispatcherQueue = DispatcherQueue.GetForCurrentThread();
        if (dispatcherQueue is null)
        {
            RefreshDetailPreview();
            return;
        }

        _detailSearchDebouncer ??= new DispatcherDebouncer(dispatcherQueue, DetailSearchDebounce);
        _detailSearchDebouncer.Debounce(RefreshDetailPreview);
    }

    private void RefreshDetailPreviewForFilterChange()
    {
        if (_suppressDetailPreviewRefresh)
        {
            return;
        }

        _detailSearchDebouncer?.Cancel();
        RefreshDetailPreview();
    }

    private void BeginDetailPreviewRefreshBatch()
    {
        _suppressDetailPreviewRefresh = true;
        _detailSearchDebouncer?.Cancel();
    }

    private void EndDetailPreviewRefreshBatch(bool refresh)
    {
        _suppressDetailPreviewRefresh = false;
        if (refresh)
        {
            RefreshDetailPreview();
        }
    }
}
