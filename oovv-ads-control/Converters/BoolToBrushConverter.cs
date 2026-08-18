using System;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace oovv_ads_control.Converters
{
    /// <summary>
    /// 按 bool 状态在两个颜色之间二选一，返回可直接绑定到 Background/Foreground/BorderBrush 等
    /// Brush 类型属性的 SolidColorBrush。ConverterParameter 写成 "真值颜色|假值颜色"，颜色用
    /// WPF 认得的写法（如 "#3FB984"）。和 BoolToStringConverter 是同一套约定，一个管文字/图标路径，
    /// 一个管颜色——初始化页的红/绿初始化按钮、后续版辊页红/绿状态气泡都能复用。
    /// </summary>
    public sealed class BoolToBrushConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            if (value is not bool flag || parameter is not string options)
                return Binding.DoNothing;

            var parts = options.Split('|');
            if (parts.Length != 2)
                return Binding.DoNothing;

            var color = (Color)ColorConverter.ConvertFromString(flag ? parts[0] : parts[1])!;
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }
}
