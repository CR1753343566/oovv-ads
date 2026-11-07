using System.Windows;
using System.Windows.Input;

namespace oovv_ads_control.Views.Behaviors
{
    /// <summary>
    /// 点动按钮的"按下写 1 / 松开写 0"行为。标准 <see cref="ICommand"/> 只有一次 Execute，
    /// 表达不出"按下"和"松开"两个时机，所以用附加属性把鼠标/触屏的按下、松开事件都接到
    /// 同一个 ICommand 上：按下 Execute(true)，松开或半路丢失捕获 Execute(false)。
    ///
    /// 监听 LostMouseCapture 是因为 ButtonBase 在按下时会自动 CaptureMouse，如果手指/鼠标在
    /// 按住状态下滑出按钮范围再松开，捕获仍在这个按钮上，PreviewMouseUp 依然能收到；但如果捕获
    /// 因为其它原因（比如系统弹窗抢焦点）被打断，只有 LostMouseCapture 会告诉我们"松手"了——
    /// 不接这个事件的话命令位可能卡在 1，机构会一直动，是这类点动交互最危险的坑。
    ///
    /// 用附加属性而不是直接在 XAML 里绑 Button.Command，是因为 Button 的默认点击语义只会在
    /// 点击时 Execute 一次 CommandParameter（通常是 null），跟这里"按下/松开各触发一次、
    /// 参数是 bool"的语义对不上，两者混用会导致按钮既走默认 Click 又走这里，重复触发。
    /// </summary>
    public static class JogButtonBehavior
    {
        public static readonly DependencyProperty CommandProperty =
            DependencyProperty.RegisterAttached(
                "Command",
                typeof(ICommand),
                typeof(JogButtonBehavior),
                new PropertyMetadata(null, OnCommandChanged));

        public static void SetCommand(UIElement element, ICommand? value) => element.SetValue(CommandProperty, value);

        public static ICommand? GetCommand(UIElement element) => (ICommand?)element.GetValue(CommandProperty);

        private static void OnCommandChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not UIElement element)
                return;

            element.PreviewMouseDown -= OnMousePressed;
            element.PreviewMouseUp -= OnMouseReleased;
            element.LostMouseCapture -= OnMouseLostCapture;
            element.PreviewTouchDown -= OnTouchPressed;
            element.PreviewTouchUp -= OnTouchReleased;

            if (e.NewValue == null)
                return;

            element.PreviewMouseDown += OnMousePressed;
            element.PreviewMouseUp += OnMouseReleased;
            element.LostMouseCapture += OnMouseLostCapture;
            element.PreviewTouchDown += OnTouchPressed;
            element.PreviewTouchUp += OnTouchReleased;
        }

        private static void OnMousePressed(object sender, MouseButtonEventArgs e) => Invoke(sender, true);

        private static void OnMouseReleased(object sender, MouseButtonEventArgs e) => Invoke(sender, false);

        private static void OnMouseLostCapture(object sender, MouseEventArgs e) => Invoke(sender, false);

        private static void OnTouchPressed(object? sender, TouchEventArgs e) => Invoke(sender, true);

        private static void OnTouchReleased(object? sender, TouchEventArgs e) => Invoke(sender, false);

        private static void Invoke(object? sender, bool pressed)
        {
            if (sender is not UIElement element)
                return;

            var command = GetCommand(element);
            if (command != null && command.CanExecute(pressed))
                command.Execute(pressed);
        }
    }
}
