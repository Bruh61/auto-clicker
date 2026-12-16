using System.Windows.Input;
using System.Windows.Media;
using AutoClicker.App.Localization;
using AutoClicker.App.Mvvm;
using AutoClicker.Core.Configuration;

namespace AutoClicker.App.ViewModels;

/// <summary>One row of the click sequence. Writes straight into its <see cref="ClickSequenceStep"/>.</summary>
public sealed class SequenceStepViewModel : ObservableObject
{
    private readonly WindowModeViewModel _owner;
    private int _number;
    private int _captureCountdown;
    private string _liveText = "";
    private string _liveKind = "";

    public SequenceStepViewModel(WindowModeViewModel owner, ClickSequenceStep step, int number)
    {
        _owner = owner;
        Step = step;
        _number = number;
        MoveUpCommand = new RelayCommand(() => _owner.MoveStep(this, -1), () => Number > 1);
        MoveDownCommand = new RelayCommand(() => _owner.MoveStep(this, +1), () => Number < _owner.Steps.Count);
        RemoveCommand = new RelayCommand(() => _owner.RemoveStep(this));
        PickCommand = new AsyncRelayCommand(() => _owner.PickStepAsync(this), () => _owner.CanPickStep);
        CaptureColorCommand = new AsyncRelayCommand(() => _owner.CaptureStepColorAsync(this), () => _captureCountdown == 0 && _owner.HasTarget);
        ClearColorCommand = new RelayCommand(() => ColorRgb = null, () => HasColor);
    }

    public ClickSequenceStep Step { get; }

    public int Number
    {
        get => _number;
        set => SetField(ref _number, value);
    }

    public string Name
    {
        get => Step.Name;
        set
        {
            var text = value ?? "";
            if (text.Length > ClickSequenceStep.MaxNameLength) text = text[..ClickSequenceStep.MaxNameLength];
            if (text == Step.Name) return;
            Step.Name = text;
            _owner.StepChanged();
            OnPropertyChanged();
        }
    }

    public int ClientX
    {
        get => Step.ClientX;
        set => SetStep(Step.ClientX, Math.Clamp(value, -32768, 32767), v => Step.ClientX = v);
    }

    public int ClientY
    {
        get => Step.ClientY;
        set => SetStep(Step.ClientY, Math.Clamp(value, -32768, 32767), v => Step.ClientY = v);
    }

    public int DelayAfterMs
    {
        get => Step.DelayAfterMs;
        set => SetStep(Step.DelayAfterMs, Math.Clamp(value, 0, ClickSequenceStep.MaxDelayMs), v => Step.DelayAfterMs = v);
    }

    public int? ColorRgb
    {
        get => Step.ColorRgb;
        set
        {
            SetStep(Step.ColorRgb, value, v => Step.ColorRgb = v);
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public bool HasColor => Step.ColorRgb is not null;

    public string ColorHex => Step.ColorRgb is { } c ? ColorCheck.ToHex(c) : Loc.Instance["Sequence.NoColor"];

    public Brush? ColorBrush => Step.ColorRgb is { } c ? WindowModeViewModel.ToBrush(c) : null;

    public string CaptureText => _captureCountdown > 0
        ? Loc.Instance.Format("Color.CaptureIn", _captureCountdown)
        : Loc.Instance["Sequence.CaptureColor"];

    public int CaptureCountdown
    {
        get => _captureCountdown;
        set
        {
            if (SetField(ref _captureCountdown, value))
            {
                OnPropertyChanged(nameof(CaptureText));
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    /// <summary>Live color state of this step (only with a step color and the real-cursor method).</summary>
    public string LiveText
    {
        get => _liveText;
        set => SetField(ref _liveText, value);
    }

    /// <summary>ok | warn | error | "" (hidden)</summary>
    public string LiveKind
    {
        get => _liveKind;
        set => SetField(ref _liveKind, value);
    }

    public ICommand MoveUpCommand { get; }
    public ICommand MoveDownCommand { get; }
    public ICommand RemoveCommand { get; }
    public ICommand PickCommand { get; }
    public ICommand CaptureColorCommand { get; }
    public ICommand ClearColorCommand { get; }

    private void SetStep<TValue>(TValue current, TValue value, Action<TValue> apply)
    {
        if (!EqualityComparer<TValue>.Default.Equals(current, value))
        {
            apply(value);
            _owner.StepChanged();
        }

        RefreshAll();
    }
}
