using System;
using System.Windows.Input;

namespace oovv_ads_control.ViewModels.Dialogs
{
    /// <summary>
    /// 密码输入弹窗的编辑逻辑，对应 Assets/服务模式_机器参数配置_原型.html 里的 lockmask。
    /// 只负责收集一串数字 + 跟 correctPassword 比对，不关心密码存在哪、是不是真的安全——
    /// 这里的"密码"只是防止在产线上误触进配置页的软性门槛，不是真正的安全机制。
    /// </summary>
    public sealed class PasswordDialogViewModel : ViewModelBase
    {
        private const int MaxLength = 6;

        private readonly string _correctPassword;

        private string _buffer = string.Empty;
        private string _errorMessage = string.Empty;

        public PasswordDialogViewModel(string title, string description, string correctPassword, string hint)
        {
            Title = title;
            Description = description;
            Hint = hint;
            _correctPassword = correctPassword;

            AppendDigitCommand = new RelayCommand(d => AppendDigit((string)d!));
            ClearCommand = new RelayCommand(_ => Clear());
            ConfirmCommand = new RelayCommand(_ => Confirm());
            CancelCommand = new RelayCommand(_ => Cancel());
        }

        public string Title { get; }

        public string Description { get; }

        public string Hint { get; }

        /// <summary>原型用 '•'.repeat(len) 回显，这里同样只显示输入了几位，不显示具体数字。</summary>
        public string MaskedText => new('•', _buffer.Length);

        public string ErrorMessage
        {
            get => _errorMessage;
            private set => SetField(ref _errorMessage, value);
        }

        /// <summary>验证通过才是 true；取消或直接关闭窗口都是 false。</summary>
        public bool Result { get; private set; }

        public event EventHandler? RequestClose;

        public ICommand AppendDigitCommand { get; }
        public ICommand ClearCommand { get; }
        public ICommand ConfirmCommand { get; }
        public ICommand CancelCommand { get; }

        private void AppendDigit(string digit)
        {
            if (_buffer.Length >= MaxLength)
                return;

            _buffer += digit;
            ErrorMessage = string.Empty;
            OnPropertyChanged(nameof(MaskedText));
        }

        private void Clear()
        {
            _buffer = string.Empty;
            ErrorMessage = string.Empty;
            OnPropertyChanged(nameof(MaskedText));
        }

        private void Confirm()
        {
            if (_buffer == _correctPassword)
            {
                Result = true;
                RequestClose?.Invoke(this, EventArgs.Empty);
                return;
            }

            _buffer = string.Empty;
            ErrorMessage = "密码错误";
            OnPropertyChanged(nameof(MaskedText));
        }

        private void Cancel()
        {
            Result = false;
            RequestClose?.Invoke(this, EventArgs.Empty);
        }
    }
}
