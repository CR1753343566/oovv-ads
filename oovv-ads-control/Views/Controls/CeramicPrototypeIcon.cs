using System.Windows;
using System.Windows.Media;
using oovv_ads_control.Models.Ceramic;

namespace oovv_ads_control.Views.Controls
{
    /// <summary>逐路径移植 HTML 的 patIcon / ico；不使用字体符号代替原型图形。</summary>
    public sealed class CeramicPrototypeIcon : FrameworkElement
    {
        /// <summary>图标类型；Pattern 使用 Pattern 属性选择。</summary>
        public static readonly DependencyProperty KindProperty = DependencyProperty.Register(nameof(Kind), typeof(string), typeof(CeramicPrototypeIcon), new FrameworkPropertyMetadata("Pattern", FrameworkPropertyMetadataOptions.AffectsRender));
        /// <summary>网穴图案。</summary>
        public static readonly DependencyProperty PatternProperty = DependencyProperty.Register(nameof(Pattern), typeof(CeramicPattern), typeof(CeramicPrototypeIcon), new FrameworkPropertyMetadata(CeramicPattern.Hex60, FrameworkPropertyMetadataOptions.AffectsRender));
        /// <summary>原型 currentColor。</summary>
        public static readonly DependencyProperty InkProperty = DependencyProperty.Register(nameof(Ink), typeof(Brush), typeof(CeramicPrototypeIcon), new FrameworkPropertyMetadata(Brushes.Tan, FrameworkPropertyMetadataOptions.AffectsRender));
        /// <summary>链条联动状态。</summary>
        public static readonly DependencyProperty LinkedProperty = DependencyProperty.Register(nameof(Linked), typeof(bool), typeof(CeramicPrototypeIcon), new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));
        /// <summary>图标类型。</summary>
        public string Kind { get => (string)GetValue(KindProperty); set => SetValue(KindProperty, value); }
        /// <summary>图案类型。</summary>
        public CeramicPattern Pattern { get => (CeramicPattern)GetValue(PatternProperty); set => SetValue(PatternProperty, value); }
        /// <summary>线条画刷。</summary>
        public Brush Ink { get => (Brush)GetValue(InkProperty); set => SetValue(InkProperty, value); }
        /// <summary>是否连接 X/Y。</summary>
        public bool Linked { get => (bool)GetValue(LinkedProperty); set => SetValue(LinkedProperty, value); }

        private static readonly IReadOnlyDictionary<string, Geometry> Shapes = new Dictionary<string, string>
        {
            ["Hex"] = "M5,2 H11 L14,7 11,12 H5 L2,7 Z M14,7 H20 L23,12 20,17 H14 L11,12 Z",
            ["Grid"] = "M13,1 L25,11 13,21 1,11 Z M7,6 L19,16 M19,6 L7,16",
            ["Line"] = "M8,1 H25 L18,21 H1 Z M11,1 L4,21 M14,1 L7,21 M17,1 L10,21 M20,1 L13,21 M23,1 L16,21",
            ["Wave"] = "M3,1 H23 Q25,1 25,3 V19 Q25,21 23,21 H3 Q1,21 1,19 V3 Q1,1 3,1 Z M6,4 Q9,7 6,11 Q3,15 6,18 M11,4 Q14,7 11,11 Q8,15 11,18 M16,4 Q19,7 16,11 Q13,15 16,18 M21,4 Q24,7 21,11 Q18,15 21,18",
            ["rx"] = "M5,2 H11 L14,7 11,12 H5 L2,7 Z M6,17 L19,4 M19,4 H14 M19,4 V9",
            ["ry"] = "M5,2 H11 L14,7 11,12 H5 L2,7 Z M20,3 V17 M17,6 L20,3 23,6 M17,14 L20,17 23,14",
            ["ang"] = "M2,18 H22 M2,18 L18,3 M2,18 L21,8 M2,18 L11,3 M9,18 A7,7 0 0 0 7.5,14",
            ["wob"] = "M2,15 L5,4 8,15 11,4 14,15 17,4 20,15",
            ["crs"] = "M3,2 L21,18 M6,2 L21,15 M3,5 L18,18 M21,2 L3,18 M18,2 L3,15 M21,5 L6,18",
            ["amp"] = "M1,11 Q4,3 7,11 Q10,19 13,11 M19,3 V17 M16,6 L19,3 22,6 M16,14 L19,17 22,14",
            ["len"] = "M1,8 Q4,2 7,8 Q10,14 13,8 M2,16 H21 M5,13 L2,16 5,19 M18,13 L21,16 18,19",
            ["stp"] = "M1,14 Q4,6 7,14 Q10,22 13,14 M19,3 V11 M19,11 L16,7 M19,11 L22,7 M16,16 H22",
            ["wvr"] = "M3,5 Q7,0 11,5 Q15,10 19,5 M3,14 Q7,9 11,14 Q15,19 19,14 M21,9.5 H5 M8,6.5 L5,9.5 8,12.5",
            ["pitch"] = "M3,3 H19 M3,17 H19 M11,4 V16 M8,7 L11,4 14,7 M8,13 L11,16 14,13",
            ["oy"] = "M3,4 H19 M3,8 H19 M11,18 V10 M8,13 L11,10 14,13",
            ["ox"] = "M3,3 V17 M3,10 H17 M13,6 L17,10 13,14 M21,3 V17",
            ["pulse"] = "M2,15 H6 V5 H11 V15 H16 V5 H20",
            ["mhz"] = "M2,15 H5 V7 H9 V15 H13 V7 H17 V15 H20",
            ["ResolutionX"] = "M19,12 L15,18.9 7,18.9 3,12 7,5.1 15,5.1 Z M33,20 L29,26.9 21,26.9 17,20 21,13.1 29,13.1 Z M14,23 L22,9 M22,9 H17 M22,9 V14 M14,23 H19 M14,23 V18",
            ["ResolutionY"] = "M15.5,9 L11.75,15.5 4.25,15.5 .5,9 4.25,2.5 11.75,2.5 Z M29.5,9 L25.75,15.5 18.25,15.5 14.5,9 18.25,2.5 25.75,2.5 Z M22.5,21 L18.75,27.5 11.25,27.5 7.5,21 11.25,14.5 18.75,14.5 Z M31,5 V29 M28,9 L31,5 34,9 M28,25 L31,29 34,25",
            ["ChainOn"] = "M0,15 H14 V62 M14,84 V131 H0",
            ["ChainOff"] = "M0,15 H14 V48 M14,98 V131 H0",
            ["PowerBeam"] = "M1,8 L8,5 V15 L1,12 Z"
        }.ToDictionary(item => item.Key, item => FreezeGeometry(item.Value));

        private static Geometry FreezeGeometry(string path)
        {
            var geometry = Geometry.Parse(path);
            geometry.Freeze();
            return geometry;
        }

        /// <inheritdoc />
        protected override void OnRender(DrawingContext drawing)
        {
            base.OnRender(drawing);
            if (ActualWidth <= 0 || ActualHeight <= 0)
                return;
            var size = Kind switch
            {
                "Pattern" => new Size(26, 22),
                "ResolutionX" or "ResolutionY" => new Size(36, 36),
                "Chain" => new Size(26, 146),
                "Optics" => new Size(30, 22),
                _ => new Size(24, 20)
            };
            var scale = Math.Min(ActualWidth / size.Width, ActualHeight / size.Height);
            drawing.PushTransform(new TranslateTransform((ActualWidth - size.Width * scale) / 2, (ActualHeight - size.Height * scale) / 2));
            drawing.PushTransform(new ScaleTransform(scale, scale));
            var pen = new Pen(Ink, Kind == "Pattern" ? 1.5 : 1.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            if (Kind == "Pattern")
            {
                var key = Pattern is CeramicPattern.Hex60 or CeramicPattern.Hex30 ? "Hex" : Pattern.ToString();
                drawing.PushTransform(new RotateTransform(Pattern == CeramicPattern.Hex30 ? 30 : 0, 13, 11));
                drawing.DrawGeometry(null, pen, Shapes[key]);
                drawing.Pop();
            }
            else if (Kind == "Chain")
            {
                drawing.DrawGeometry(null, pen, Shapes[Linked ? "ChainOn" : "ChainOff"]);
                drawing.DrawRoundedRectangle(null, pen, new Rect(8, Linked ? 58 : 48, 12, Linked ? 18 : 16), 6, 6);
                drawing.DrawRoundedRectangle(null, pen, new Rect(8, Linked ? 70 : 82, 12, Linked ? 18 : 16), 6, 6);
            }
            else if (Kind == "Optics")
            {
                drawing.DrawLine(new Pen(new SolidColorBrush(Color.FromRgb(229, 72, 77)), 2.4), new Point(5, 5), new Point(25, 17));
                foreach (var point in new[] { new Point(8, 15), new Point(23, 7) })
                {
                    drawing.PushTransform(new RotateTransform(-35, point.X, point.Y));
                    drawing.DrawEllipse(null, pen, point, 6, 2.6);
                    drawing.Pop();
                }
            }
            else if (Kind == "pw")
            {
                drawing.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(139, 151, 163)), null, new Rect(9, 3, 6, 14), 1, 1);
                drawing.DrawGeometry(new SolidColorBrush(Color.FromRgb(229, 72, 77)), null, Shapes["PowerBeam"]);
            }
            else if (Shapes.TryGetValue(Kind, out var shape))
            {
                drawing.DrawGeometry(null, pen, shape);
            }
            drawing.Pop();
            drawing.Pop();
        }
    }
}
