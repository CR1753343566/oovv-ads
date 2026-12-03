using System.Windows;
using System.Windows.Media;
using oovv_ads_control.Models.Ceramic;

namespace oovv_ads_control.Views.Controls
{
    /// <summary>网纹示意图的纯 UI 绘制；不是解析结果或设备输出，渲染数量有界。</summary>
    public sealed class CeramicPatternPreview : FrameworkElement
    {
        public static readonly DependencyProperty PatternProperty = DependencyProperty.Register(nameof(Pattern),
            typeof(CeramicPattern), typeof(CeramicPatternPreview), new FrameworkPropertyMetadata(CeramicPattern.Hex60, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty AngleProperty = DependencyProperty.Register(nameof(Angle),
            typeof(double), typeof(CeramicPatternPreview), new FrameworkPropertyMetadata(60d, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty CrossLinesProperty = DependencyProperty.Register(nameof(CrossLines),
            typeof(bool), typeof(CeramicPatternPreview), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty InkProperty = DependencyProperty.Register(nameof(Ink),
            typeof(Brush), typeof(CeramicPatternPreview), new FrameworkPropertyMetadata(Brushes.Tan, FrameworkPropertyMetadataOptions.AffectsRender));

        public CeramicPattern Pattern { get => (CeramicPattern)GetValue(PatternProperty); set => SetValue(PatternProperty, value); }
        public double Angle { get => (double)GetValue(AngleProperty); set => SetValue(AngleProperty, value); }
        public bool CrossLines { get => (bool)GetValue(CrossLinesProperty); set => SetValue(CrossLinesProperty, value); }
        public Brush Ink { get => (Brush)GetValue(InkProperty); set => SetValue(InkProperty, value); }

        protected override void OnRender(DrawingContext drawing)
        {
            base.OnRender(drawing);
            var width = ActualWidth;
            var height = ActualHeight;
            if (width <= 0 || height <= 0)
                return;
            var pen = new Pen(Ink, 1);
            drawing.PushClip(new RectangleGeometry(new Rect(0, 0, width, height)));
            // 控制网纹单元数，防止大屏缩放造成无界绘制；这里只显示结构，不代表真实 dpi。
            var step = Math.Max(16, Math.Max(width, height) / 25);
            if (Pattern is CeramicPattern.Hex60 or CeramicPattern.Hex30)
            {
                drawing.PushTransform(new RotateTransform(Pattern == CeramicPattern.Hex30 ? 30 : 0, width / 2, height / 2));
                var radius = step / 1.5;
                var rowHeight = Math.Sqrt(3) * radius;
                for (var column = -30; column <= 55; column++)
                {
                    var x = column * radius * 1.5;
                    if (x > width + height || x < -height)
                        continue;
                    for (var row = -30; row <= 55; row++)
                    {
                        var y = row * rowHeight + (column % 2 == 0 ? 0 : rowHeight / 2);
                        if (y > height + width || y < -width)
                            continue;
                        var shape = new StreamGeometry();
                        using (var context = shape.Open())
                        {
                            for (var vertex = 0; vertex < 6; vertex++)
                            {
                                var angle = Math.PI / 3 * vertex;
                                var point = new Point(x + radius * Math.Cos(angle), y + radius * Math.Sin(angle));
                                if (vertex == 0)
                                    context.BeginFigure(point, false, true);
                                else
                                    context.LineTo(point, true, false);
                            }
                        }
                        shape.Freeze();
                        drawing.DrawGeometry(null, pen, shape);
                    }
                }
                drawing.Pop();
            }
            else if (Pattern == CeramicPattern.Wave)
            {
                for (var row = -1; row <= 28; row++)
                {
                    var path = new StreamGeometry();
                    using (var context = path.Open())
                    {
                        context.BeginFigure(new Point(0, row * step), false, false);
                        for (var sample = 1; sample <= 180; sample++)
                        {
                            var x = width * sample / 180;
                            context.LineTo(new Point(x, row * step + Math.Sin(x / step * Math.PI) * step * 0.3), true, false);
                        }
                    }
                    path.Freeze();
                    drawing.DrawGeometry(null, pen, path);
                }
            }
            else
            {
                DrawLines(Pattern == CeramicPattern.Grid ? 45 : double.IsFinite(Angle) ? Angle : 60);
                if (Pattern == CeramicPattern.Grid || CrossLines)
                    DrawLines(Pattern == CeramicPattern.Grid ? -45 : -Angle);
            }
            drawing.Pop();

            void DrawLines(double angle)
            {
                drawing.PushTransform(new RotateTransform(angle, width / 2, height / 2));
                var span = width + height;
                for (var index = -60; index <= 60; index++)
                {
                    var y = height / 2 + index * step;
                    drawing.DrawLine(pen, new Point(-span, y), new Point(span * 2, y));
                }
                drawing.Pop();
            }
        }
    }
}
