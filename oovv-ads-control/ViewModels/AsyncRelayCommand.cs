using System.Windows.Input;

namespace oovv_ads_control.ViewModels
{
    /// <summary>Task 命令：防止重复执行，并统一观察异常；业务方法不使用 async void。</summary>
    public sealed class AsyncRelayCommand : ICommand
    {
        private readonly Func<object?, Task> _execute;
        private readonly Predicate<object?>? _canExecute;
        private readonly Action<Exception> _onError;
        private bool _isExecuting;

        public AsyncRelayCommand(Func<Task> execute, Action<Exception> onError, Func<bool>? canExecute = null)
            : this(_ => execute(), onError, _ => canExecute?.Invoke() ?? true)
        {
        }

        /// <summary>支持 CommandParameter，不需要用 async void 包装带参异步操作。</summary>
        public AsyncRelayCommand(Func<object?, Task> execute, Action<Exception> onError, Predicate<object?>? canExecute = null)
        {
            _execute = execute;
            _onError = onError;
            _canExecute = canExecute;
        }

        public event EventHandler? CanExecuteChanged
        {
            add => CommandManager.RequerySuggested += value;
            remove => CommandManager.RequerySuggested -= value;
        }

        public bool CanExecute(object? parameter) => !_isExecuting && (_canExecute?.Invoke(parameter) ?? true);
        public void Execute(object? parameter) => _ = ExecuteAsync(parameter);

        /// <summary>调用者可等待完成；异常由构造时提供的出口处理。</summary>
        public async Task ExecuteAsync(object? parameter = null)
        {
            if (!CanExecute(parameter))
                return;
            _isExecuting = true;
            CommandManager.InvalidateRequerySuggested();
            try
            {
                await _execute(parameter);
            }
            catch (Exception ex)
            {
                _onError(ex);
            }
            finally
            {
                _isExecuting = false;
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }
}
