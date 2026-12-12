using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace ClaudeNotch
{
    /// <summary>A sheet that takes the coordinates used in the design files. x = 0 is the middle of the notch.</summary>
    public class Page : Canvas
    {
        public const string Coral = "#e07a55", Grey = "#b9b9c0";
        static readonly FontFamily Ui = new FontFamily("Segoe UI Variable Text, Segoe UI"), Mono = new FontFamily("Cascadia Mono, Consolas");

        public static Color Rgb(string hex) => (Color)ColorConverter.ConvertFromString(hex);
        public static Brush Paint(string hex, double alpha = 1)
        {
            var b = new SolidColorBrush(Rgb(hex)) { Opacity = alpha };
            b.Freeze();
            return b;
        }
        public static string LevelColor(string level) => level == "stop" ? "#ff5147" : level == "warn" ? "#ffb02e" : "#3dff8a";

        public T Put<T>(T e, double x, double y, double w = double.NaN, double h = double.NaN) where T : FrameworkElement
        {
            SetLeft(e, x);
            SetTop(e, y);
            e.Width = w;
            e.Height = h;
            Children.Add(e);
            return e;
        }

        static TextBlock Label(string s, double size, int weight, string color, bool mono = false) => new TextBlock
        {
            Text = s, FontSize = size, FontFamily = mono ? Mono : Ui, Foreground = Paint(color),
            FontWeight = FontWeight.FromOpenTypeWeight(weight), IsHitTestVisible = false,
        };

        /// <summary>y is the text baseline.</summary>
        public TextBlock Text(double x, double y, string s, double size, int weight = 400, string color = "#ffffff",
            TextAlignment align = TextAlignment.Left, double max = double.PositiveInfinity)
        {
            var t = Label(s, size, weight, color);
            t.TextTrimming = TextTrimming.CharacterEllipsis;
            t.MaxWidth = max;
            t.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var shift = align == TextAlignment.Right ? t.DesiredSize.Width : align == TextAlignment.Center ? t.DesiredSize.Width / 2 : 0;
            return Put(t, x - shift, y - t.BaselineOffset);
        }

        public Rectangle Rect(double x, double y, double w, double h, double r, string color, double alpha = 1, bool dashed = false)
        {
            var q = new Rectangle { RadiusX = r, RadiusY = r, IsHitTestVisible = false };
            if (dashed)
            {
                q.Stroke = Paint(color, alpha);
                q.StrokeDashArray = new DoubleCollection { 3, 3 };
            }
            else q.Fill = Paint(color, alpha);
            return Put(q, x, y, w, h);
        }

        public void Meter(double x, double y, double w, int pct, string color)
        {
            Rect(x, y, w, 6, 3, "#ffffff", 0.16);
            if (pct > 0) Rect(x, y, Math.Max(6, w * pct / 100), 6, 3, color);
        }

        public void Ring(double x, double y, double r, int pct, string color, double width)
        {
            Put(new Ellipse { Stroke = Paint("#ffffff", 0.16), StrokeThickness = width, IsHitTestVisible = false },
                x - r - width / 2, y - r - width / 2, 2 * r + width, 2 * r + width);
            if (pct <= 0) return;
            // a full circle has no start and end, so stop just short of it
            var a = -Math.PI / 2 + 2 * Math.PI * Math.Min(pct / 100.0, 0.9999);
            var arc = new ArcSegment(new Point(x + r * Math.Cos(a), y + r * Math.Sin(a)), new Size(r, r), 0, pct > 50, SweepDirection.Clockwise, true);
            Children.Add(new Path
            {
                Data = new PathGeometry(new[] { new PathFigure(new Point(x, y - r), new[] { arc }, false) }),
                Stroke = Paint(color), StrokeThickness = width, IsHitTestVisible = false,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            });
        }

        public void Spark(double x, double y, double r)
        {
            var g = new GeometryGroup();
            for (var i = 0; i < 8; i++)
            {
                var a = i * Math.PI / 4 + Math.PI / 8;
                var d = new Vector(Math.Cos(a) * r, Math.Sin(a) * r);
                g.Children.Add(new LineGeometry(new Point(x, y) + d * 0.28, new Point(x, y) + d));
            }
            Children.Add(new Path
            {
                Data = g, Stroke = Paint(Coral), StrokeThickness = r * 0.24, IsHitTestVisible = false,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            });
        }

        public void Dots(double x, double y)
        {
            for (var i = 0; i < 3; i++)
                Rect(x - 10 + i * 8, y - 2, 4, 4, 2, Coral).BeginAnimation(OpacityProperty,
                    new DoubleAnimation(0.28, 1, TimeSpan.FromMilliseconds(450))
                    {
                        BeginTime = TimeSpan.FromMilliseconds(i * 150), AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever,
                    });
        }

        public Button Button(double x, double y, double w, double h, string s, string fill, string hover, Action<Button> click, string color = "#ffffff")
        {
            var border = new FrameworkElementFactory(typeof(Border), "pill");
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(h / 2));
            border.SetValue(Border.BackgroundProperty, Paint(fill, fill == hover ? 1 : fill == "#000000" ? 0 : 1));
            var inner = new FrameworkElementFactory(typeof(ContentPresenter));
            inner.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
            inner.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(inner);
            var template = new ControlTemplate(typeof(Button)) { VisualTree = border };
            var over = new Trigger { Property = IsMouseOverProperty, Value = true };
            over.Setters.Add(new Setter(Border.BackgroundProperty, Paint(hover), "pill"));
            template.Triggers.Add(over);
            var b = new Button
            {
                Template = template, Content = Label(s, 13, 600, color, s.StartsWith("/")), Cursor = System.Windows.Input.Cursors.Hand,
            };
            AutomationProperties.SetName(b, s);
            b.Click += (_, e) => click(b);
            return Put(b, x, y, w, h);
        }
        public Button Primary(double x, double y, double w, double h, string s, Action<Button> click) => Button(x, y, w, h, s, "#2f7bff", "#4b8dff", click);
        public Button Plain(double x, double y, double w, double h, string s, Action<Button> click) => Button(x, y, w, h, s, "#303037", "#44444d", click);
    }

    /// <summary>The black body. Same curve as the Ubuntu version: the screen edge flows down into it.</summary>
    public class Glass : FrameworkElement
    {
        public const double Shoulder = 40;
        static DependencyProperty Size_(string name) => DependencyProperty.Register(name, typeof(double), typeof(Glass),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((Glass)d).Changed?.Invoke()));
        public static readonly DependencyProperty BodyProperty = Size_("Body"), DepthProperty = Size_("Depth");
        public double Body { get => (double)GetValue(BodyProperty); set => SetValue(BodyProperty, value); }
        public double Depth { get => (double)GetValue(DepthProperty); set => SetValue(DepthProperty, value); }
        public event Action Changed;
        string glow;
        double strength;

        public void SetGlow(string color, double alpha)
        {
            glow = color;
            strength = alpha;
            InvalidateVisual();
        }

        public Geometry Outline()
        {
            double d = Math.Max(1, Depth), w = Math.Max(1, Body), s = Shoulder, xl = -w / 2, xr = w / 2;
            double h = Math.Min(d / 2, 34), k = Math.Max(0, Math.Min(1, (d - 50) / 50)), b = Math.Min(40, w * 0.3), tx = (1 - k) * 22, ty = h * 0.55;
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                void Curve(double a, double e, double i, double j, double x, double y) =>
                    c.BezierTo(new Point(a, e), new Point(i, j), new Point(x, y), true, true);
                c.BeginFigure(new Point(xl - s, 0), true, true);
                c.LineTo(new Point(xr + s, 0), true, false);
                Curve(xr + s / 2, 0, xr + tx, h - ty, xr, h);
                c.LineTo(new Point(xr, d - h), true, true);
                Curve(xr - tx, d - h + ty, xr - b / 2, d, xr - b, d);
                c.LineTo(new Point(xl + b, d), true, true);
                Curve(xl + b / 2, d, xl + tx, d - h + ty, xl, d - h);
                c.LineTo(new Point(xl, h), true, true);
                Curve(xl - tx, h - ty, xl - s / 2, 0, xl - s, 0);
            }
            g.Freeze();
            return g;
        }

        protected override void OnRender(DrawingContext dc)
        {
            var shape = Outline();
            dc.DrawGeometry(Page.Paint("#050506"), null, shape);
            if (glow == null) return;
            var c = Page.Rgb(glow);
            c.A = (byte)(strength * 255);
            var r = Body * 0.62;
            var light = new RadialGradientBrush(c, Color.FromArgb(0, c.R, c.G, c.B))
            {
                MappingMode = BrushMappingMode.Absolute, Center = new Point(0, Depth), GradientOrigin = new Point(0, Depth),
                RadiusX = r, RadiusY = r * 0.6,
            };
            dc.DrawGeometry(light, null, shape);
        }
    }
}
