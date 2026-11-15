using System.Windows.Input;

namespace PointlessFossil.Common;

public class RelayCommand : ICommand
{
    private readonly Action<object?>? _executeWithParam;
    private readonly Action? _executeWithoutParam;
    private readonly Func<object?, bool>? _canExecuteWithParam;
    private readonly Func<bool>? _canExecuteWithoutParam;

    public RelayCommand(Action execute, Func<bool>? canExecute = null)
    {
        _executeWithoutParam = execute ?? throw new ArgumentNullException(nameof(execute));
        _canExecuteWithoutParam = canExecute;
    }

    public RelayCommand(Action<object?> execute, Func<object?, bool>? canExecute = null)
    {
        _executeWithParam = execute ?? throw new ArgumentNullException(nameof(execute));
        _canExecuteWithParam = canExecute;
    }

    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter)
    {
        if (_canExecuteWithoutParam != null)
            return _canExecuteWithoutParam();

        if (_canExecuteWithParam != null)
            return _canExecuteWithParam(parameter);

        return true;
    }

    public void Execute(object? parameter)
    {
        if (_executeWithoutParam != null)
            _executeWithoutParam();
        else
            _executeWithParam?.Invoke(parameter);
    }

    public void RaiseCanExecuteChanged()
    {
        CanExecuteChanged?.Invoke(this, EventArgs.Empty);
    }
}

public class RelayCommand<T> : ICommand
{
    private readonly Action<T?> _execute;
    private readonly Func<T?, bool>? _canExecute;

    public RelayCommand(Action<T?> execute, Func<T?, bool>? canExecute = null)
    {
        _execute = execute ?? throw new ArgumentNullException(nameof(execute));
        _canExecute = canExecute;
    }

    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter)
    {
        if (parameter is null && typeof(T).IsValueType)
            return _canExecute == null || _canExecute(default);

        if (parameter is null || parameter is T)
            return _canExecute == null || _canExecute((T?)parameter);

        return false;
    }

    public void Execute(object? parameter)
    {
        if (parameter is null && typeof(T).IsValueType)
            _execute(default);
        else
            _execute((T?)parameter);
    }

    public void RaiseCanExecuteChanged()
    {
        CanExecuteChanged?.Invoke(this, EventArgs.Empty);
    }
}
