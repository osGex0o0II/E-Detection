using System.Globalization;

namespace EDetection.Desktop.ViewModels;

public partial class MainViewModel
{
    private DateTime? _runCompletedAtLocal;

    private void CaptureRunCompletedAt()
    {
        if (_runCompletedAtLocal is not null)
        {
            return;
        }

        _runCompletedAtLocal = DateTime.Now;
        NotifyRunStatusPresentationChanged();
    }

    private void ClearRunCompletedAt()
    {
        if (_runCompletedAtLocal is null)
        {
            return;
        }

        _runCompletedAtLocal = null;
        NotifyRunStatusPresentationChanged();
    }

    private string FormatRunCompletedAt() =>
        _runCompletedAtLocal?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "";

    private void NotifyRunStatusPresentationChanged()
    {
        OnPropertyChanged(nameof(WorkbenchStatusText));
        OnPropertyChanged(nameof(WorkbenchStatusIconVisibility));
        OnPropertyChanged(nameof(WorkbenchStatusAccessibilityText));
        OnPropertyChanged(nameof(WorkbenchStatusToolTipText));
        OnPropertyChanged(nameof(WorkbenchStatusBadgeText));
        OnPropertyChanged(nameof(WorkbenchStatusBadgeVisibility));
    }
}
