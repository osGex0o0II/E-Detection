using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace EDetection.Desktop.Models;

public enum InlineOperationState
{
    Idle,
    Running,
    Success,
    Failure,
}

/// <summary>
/// Small observable state used by the inline network-operation rows.  The row
/// always reserves its height, so switching between running/success/failure
/// must not change layout.
/// </summary>
public sealed class InlineOperationStatus : INotifyPropertyChanged
{
    private InlineOperationState _state;
    private string _text = "";

    public event PropertyChangedEventHandler? PropertyChanged;

    public InlineOperationState State => _state;

    public bool IsBusy => _state == InlineOperationState.Running;

    public string Text => _text;

    public void Run(string text) => Set(InlineOperationState.Running, text);

    public void Succeed(string text) => Set(InlineOperationState.Success, text);

    public void Fail(string text) => Set(InlineOperationState.Failure, text);

    public void Reset(string text = "") => Set(InlineOperationState.Idle, text);

    private void Set(InlineOperationState state, string text)
    {
        if (_state == state && string.Equals(_text, text, StringComparison.Ordinal))
        {
            return;
        }

        _state = state;
        _text = text;
        OnPropertyChanged(nameof(State));
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(Text));
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
