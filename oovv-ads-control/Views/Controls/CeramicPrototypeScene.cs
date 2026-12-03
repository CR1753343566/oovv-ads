using System.Windows;
using System.Windows.Media;
using oovv_ads_control.Models.Ceramic;

namespace oovv_ads_control.Views.Controls
{
    /// <summary>按 HTML 的 900×400 / 580×410 SVG 坐标绘制静态示意，不代表设备运行状态。</summary>
    public sealed class CeramicPrototypeScene : FrameworkElement
    {
        /// <summary>是否绘制工艺光路场景。</summary>
        public static readonly DependencyProperty IsProcessProperty = DependencyProperty.Register(nameof(IsProcess), typeof(bool), typeof(CeramicPrototypeScene), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
        /// <summary>整圈布局。</summary>
        public static readonly DependencyProperty FullCircleProperty = DependencyProperty.Register(nameof(FullCircle), typeof(bool), typeof(CeramicPrototypeScene), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
        /// <summary>双光束光路。</summary>
        public static readonly DependencyProperty DualBeamProperty = DependencyProperty.Register(nameof(DualBeam), typeof(bool), typeof(CeramicPrototypeScene), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
        /// <summary>区域校验错误。</summary>
        public static readonly DependencyProperty HasErrorProperty = DependencyProperty.Register(nameof(HasError), typeof(bool), typeof(CeramicPrototypeScene), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
        /// <summary>布局网纹图案。</summary>
        public static readonly DependencyProperty PatternProperty = DependencyProperty.Register(nameof(Pattern), typeof(CeramicPattern), typeof(CeramicPrototypeScene), new FrameworkPropertyMetadata(CeramicPattern.Hex60, FrameworkPropertyMetadataOptions.AffectsRender));
        /// <summary>工艺场景。</summary>
        public bool IsProcess { get => (bool)GetValue(IsProcessProperty); set => SetValue(IsProcessProperty, value); }
        /// <summary>整圈区域。</summary>
        public bool FullCircle { get => (bool)GetValue(FullCircleProperty); set => SetValue(FullCircleProperty, value); }
        /// <summary>两束光路。</summary>
        public bool DualBeam { get => (bool)GetValue(DualBeamProperty); set => SetValue(DualBeamProperty, value); }
        /// <summary>区域错误边框。</summary>
        public bool HasError { get => (bool)GetValue(HasErrorProperty); set => SetValue(HasErrorProperty, value); }
        /// <summary>区域图案。</summary>
        public CeramicPattern Pattern { get => (CeramicPattern)GetValue(PatternProperty); set => SetValue(PatternProperty, value); }

        private static readonly Brush Copper = Gradient("#E3A672", "#8A4F2C", "#C67B48");
        private static readonly Brush Steel = Gradient("#8B97A3", "#4A545E");
        private static readonly Brush Dark = ColorBrush("#1A1008");
        private static readonly Brush Red = ColorBrush("#E5484D");
        private static readonly Brush Blue = ColorBrush("#56A8E0");
        private static readonly Brush Pink = ColorBrush("#E86AA6");
        private static readonly IReadOnlyDictionary<CeramicPattern, Brush> Patterns = Enum.GetValues<CeramicPattern>().ToDictionary(pattern => pattern, CreatePattern);

        private static Brush ColorBrush(string color)
        {
            var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(color)!;
            brush.Freeze();
            return brush;
        }

        private static Brush Gradient(string top, string bottom, string? middle = null)
        {
            var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            brush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(top), 0));
            if (middle != null)
                brush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(middle), 0.5));
            brush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(bottom), 1));
            brush.Freeze();
            return brush;
        }

        private static Brush CreatePattern(CeramicPattern pattern)
        {
            var size = pattern switch
            {
                CeramicPattern.Grid => new Size(12, 12),
                CeramicPattern.Line => new Size(7, 7),
                CeramicPattern.Wave => new Size(14, 8),
                _ => new Size(12, 10.4)
            };
            var path = pattern switch
            {
                CeramicPattern.Grid => "M0,6 L6,0 12,6 6,12 Z M0,6 H12 M6,0 V12",
                CeramicPattern.Line => "M0,3.5 H7",
                CeramicPattern.Wave => "M0,4 Q3.5,0 7,4 Q10.5,8 14,4",
                _ => "M3,0 H9 L12,5.2 9,10.4 H3 L0,5.2 Z"
            };
            var drawing = new DrawingGroup();
            using (var context = drawing.Open())
            {
                context.DrawRectangle(ColorBrush("#D9F4EDE0"), null, new Rect(size));
                var thickness = pattern == CeramicPattern.Line ? 1.6 : pattern == CeramicPattern.Wave ? 1.2 : 0.8;
                context.DrawGeometry(null, new Pen(Dark, thickness), Geometry.Parse(path));
            }
            var brush = new DrawingBrush(drawing)
            {
                TileMode = TileMode.Tile,
                ViewportUnits = BrushMappingMode.Absolute,
                Viewport = new Rect(size),
                ViewboxUnits = BrushMappingMode.Absolute,
                Viewbox = new Rect(size),
                Stretch = Stretch.None
            };
            if (pattern == CeramicPattern.Line)
                brush.Transform = new RotateTransform(60);
            brush.Freeze();
            return brush;
        }

        /// <inheritdoc />
        protected override void OnRender(DrawingContext drawing)
        {
            base.OnRender(drawing);
            if (IsProcess)
                DrawProcess(drawing);
            else
                DrawLayout(drawing);
        }

        private static void Path(DrawingContext drawing, string data, Brush brush, double thickness = 1.6, bool dashed = false)
        {
            var pen = new Pen(brush, thickness);
            if (dashed)
                pen.DashStyle = new DashStyle(new[] { 2 / thickness, (ReferenceEquals(brush, Red) ? 3 : 2) / thickness }, 0);
            drawing.DrawGeometry(null, pen, Geometry.Parse(data));
        }

        private static void Laser(DrawingContext drawing, double x, double y)
        {
            var color = ColorBrush("#E8A13A");
            for (var index = 0; index < 8; index++)
            {
                var angle = index * Math.PI / 4;
                drawing.DrawLine(new Pen(color, 2), new Point(x + 14 * Math.Cos(angle), y + 14 * Math.Sin(angle)), new Point(x + 22 * Math.Cos(angle), y + 22 * Math.Sin(angle)));
            }
            drawing.DrawEllipse(ColorBrush("#FFE08A"), new Pen(color, 2), new Point(x, y), 14, 14);
            drawing.DrawEllipse(color, null, new Point(x, y), 5, 5);
        }

        private static void Lens(DrawingContext drawing, double x, double y, double radiusY)
            => drawing.DrawEllipse(ColorBrush("#3A2A20"), new Pen(ColorBrush("#8A4F2C"), 1.5), new Point(x, y), 26, radiusY);


        private void DrawLayout(DrawingContext drawing)
        {
            Laser(drawing, 60, 34);
            Path(drawing, "M82,34 H425 V111", Red, 3);
            Lens(drawing, 425, 118, 9);
            Path(drawing, "M425,127 V150", Red, 3, true);
            drawing.DrawRectangle(Steel, null, new Rect(180, 228, 40, 14));
            drawing.DrawRectangle(Steel, null, new Rect(710, 228, 40, 14));
            drawing.DrawRoundedRectangle(Steel, null, new Rect(148, 192, 32, 86), 4, 4);
            drawing.DrawRoundedRectangle(Steel, null, new Rect(746, 192, 32, 86), 4, 4);
            drawing.DrawRoundedRectangle(Copper, null, new Rect(220, 150, 490, 170), 10, 10);
            drawing.DrawEllipse(ColorBrush("#8A4F2C"), null, new Point(220, 235), 14, 85);
            var y = FullCircle ? 150 : 200;
            var height = FullCircle ? 170 : 64;
            drawing.DrawRectangle(Patterns[Pattern], new Pen(HasError ? Red : Blue, 1.6), new Rect(350, y, 150, height));
            Path(drawing, "M220,138 H350 M225,135 L220,138 225,141 M345,135 L350,138 345,141", Blue);
            Path(drawing, FullCircle ? "M220,132 V154 M350,132 V150" : "M220,132 V154 M350,132 V200", Blue, 1, true);
            if (!FullCircle)
                Path(drawing, "M478,150 V200 M475,155 L478,150 481,155 M475,195 L478,200 481,195 M470,200 H492", Dark);
            Path(drawing, FullCircle
                ? "M338,150 V320 M335,155 L338,150 341,155 M335,315 L338,320 341,315 M330,150 H350 M330,320 H350"
                : "M338,200 V264 M335,205 L338,200 341,205 M335,259 L338,264 341,259 M330,200 H350 M330,264 H350", Dark);
            Path(drawing, FullCircle
                ? "M350,270 H500 M355,267 L350,270 355,273 M495,267 L500,270 495,273"
                : "M350,274 H500 M355,271 L350,274 355,277 M495,271 L500,274 495,277", Dark);
            Path(drawing, "M220,366 H710 M225,362 L219,366 225,370 M705,362 L711,366 705,370", Pink);
            Path(drawing, "M684,158 V312 M680,163 L684,158 688,163 M680,307 L684,312 688,307", Dark);
        }

        private void DrawProcess(DrawingContext drawing)
        {
            Laser(drawing, 46, 48);
            Path(drawing, DualBeam ? "M70,48 H470 V250 M300,48 V250" : "M70,48 H385 V250", Red, 3);
            if (DualBeam)
                drawing.DrawRoundedRectangle(Steel, null, new Rect(293, 38, 14, 20), 2, 2);
            drawing.DrawRoundedRectangle(Steel, null, new Rect(140, 36, 12, 24), 2, 2);
            drawing.DrawRoundedRectangle(Steel, null, new Rect(190, 36, 12, 24), 2, 2);
            foreach (var x in DualBeam ? new[] { 300d, 470d } : new[] { 385d })
            {
                Lens(drawing, x, 258, 8);
                drawing.DrawLine(new Pen(Red, 3) { DashStyle = new DashStyle(new[] { 2d / 3, 1d }, 0) }, new Point(x, 266), new Point(x, 330));
            }
            Path(drawing, DualBeam ? "M150,258 H274 M150,330 H190 M170,258 V330" : "M150,258 H359 M150,330 H190 M170,258 V330", ColorBrush("#7D8B99"), 1.3);
            drawing.DrawRectangle(Steel, null, new Rect(80, 355, 30, 20));
            drawing.DrawRectangle(Steel, null, new Rect(470, 355, 30, 20));
            drawing.DrawRoundedRectangle(Steel, null, new Rect(58, 340, 24, 50), 4, 4);
            drawing.DrawRoundedRectangle(Steel, null, new Rect(498, 340, 24, 50), 4, 4);
            drawing.DrawRoundedRectangle(Copper, null, new Rect(110, 330, 360, 70), 10, 10);
        }
    }
}
