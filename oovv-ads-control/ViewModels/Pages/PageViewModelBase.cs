using System;
using System.Windows.Threading;

namespace oovv_ads_control.ViewModels.Pages
{
    /// <summary>
    /// 页面 ViewModel 的公共基类：统一提供 Toast 提示条（ToastMessage/IsToastVisible，1.6 秒后自动隐藏），
    /// 对应原型 Assets/本机HMI原型_1024x768.html 里各页面共用的 toast(msg) 函数。
    /// 需要弹提示的页面（Init/Roll/...）继承这个类，调用受保护的 ShowToast(message) 即可，
    /// 不用每个页面各自重复写一遍 DispatcherTimer。
    /// </summary>
    public abstract class PageViewModelBase : ViewModelBase, IPageViewModel, IDisposable
    {
        private readonly DispatcherTimer _toastTimer;
        private string _toastMessage = string.Empty;
        private bool _isToastVisible;

        protected PageViewModelBase()
        {
            _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1600) };
            _toastTimer.Tick += (_, _) =>
            {
                _toastTimer.Stop();
                IsToastVisible = false;
            };
        }

        public abstract string Title { get; }

        /// <summary>默认没有页头徽标；需要的页面（如 Roll 的锁定标识）重写这三个属性。</summary>
        public virtual bool HasHeaderBadge => false;

        public virtual string HeaderBadgeText => string.Empty;

        public virtual bool HeaderBadgeIsPositive => false;

        public string ToastMessage
        {
            get => _toastMessage;
            private set => SetField(ref _toastMessage, value);
        }

        public bool IsToastVisible
        {
            get => _isToastVisible;
            private set => SetField(ref _isToastVisible, value);
        }

        /// <summary>显示一条提示文字，1.6 秒后自动隐藏；对应原型的 toast(msg)。</summary>
        protected void ShowToast(string message)
        {
            ToastMessage = message;
            IsToastVisible = true;
            _toastTimer.Stop();
            _toastTimer.Start();
        }

        /// <summary>子类如果还有自己的资源要释放（订阅等），重写时记得调 base.Dispose()。</summary>
        public virtual void Dispose()
        {
            _toastTimer.Stop();
        }
    }
}
