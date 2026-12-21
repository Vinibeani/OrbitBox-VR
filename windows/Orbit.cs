// The connection drawn as an orbit: this computer and the phone are two bodies on one ring, and the
// arc between them fills while the link is made. Once the image flows, a satellite goes around.
using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace OrbitBox
{
    sealed class Orbit : FrameworkElement
    {
        const double Body = 31;

        /// <summary>0 nothing, 1 the ring is complete.</summary>
        static readonly DependencyProperty Filled = DependencyProperty.Register("Filled", typeof(double),
            typeof(Orbit), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

        // Only this layer is drawn again while the satellite moves.
        readonly DrawingVisual satellite = new DrawingVisual();
        readonly DispatcherTimer timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(40) };
        double target, angle = -Math.PI / 4;
        bool pc, phone, streaming;

        public Orbit()
        {
            AddVisualChild(satellite);
            timer.Tick += (s, e) => { angle -= .022; DrawSatellite(); };
            Unloaded += (s, e) => timer.Stop();
        }

        protected override int VisualChildrenCount { get { return 1; } }
        protected override Visual GetVisualChild(int index) { return satellite; }

        Point Center { get { return new Point(ActualWidth / 2, ActualHeight / 2); } }
        double Rx { get { return ActualWidth * .36; } }
        double Ry { get { return ActualHeight / 2 - 12; } }
        Point At(double a) { return new Point(Center.X + Rx * Math.Cos(a), Center.Y + Ry * Math.Sin(a)); }
        Brush Colour(string key) { return (Brush)FindResource(key); }

        public void Show(bool pcReady, bool phoneReady, double filled, bool isStreaming, bool mayMove)
        {
            bool moves = SystemParameters.ClientAreaAnimation;
            if (filled != target)
            {
                target = filled;
                var grow = new DoubleAnimation(filled, TimeSpan.FromMilliseconds(moves ? 600 : 0))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                };
                Timeline.SetDesiredFrameRate(grow, 30);
                BeginAnimation(Filled, grow);
            }
            if (pc != pcReady || phone != phoneReady || streaming != isStreaming)
            {
                pc = pcReady;
                phone = phoneReady;
                streaming = isStreaming;
                InvalidateVisual();
            }
            // Nothing moves while the window is not the one in use: the computer belongs to the game.
            bool run = streaming && mayMove && moves;
            if (run != timer.IsEnabled) if (run) timer.Start(); else timer.Stop();
        }

        protected override void OnRender(DrawingContext d)
        {
            if (Ry <= 0) return;
            d.DrawEllipse(null, new Pen(Colour("Line"), 2), Center, Rx, Ry);

            double filled = (double)GetValue(Filled);
            if (filled > 0)
            {
                // Both halves grow from the computer to the phone.
                var arc = new StreamGeometry();
                using (var g = arc.Open())
                    foreach (int side in new[] { -1, 1 })
                    {
                        g.BeginFigure(At(Math.PI), false, false);
                        g.ArcTo(At(Math.PI + side * filled * Math.PI), new Size(Rx, Ry), 0, false,
                            side > 0 ? SweepDirection.Clockwise : SweepDirection.Counterclockwise, true, false);
                    }
                d.DrawGeometry(null, new Pen(Colour(streaming ? "Good" : "Accent"), 3), arc);
            }

            double scale = Math.Min(2.2, Ry / 36);
            d.PushTransform(new MatrixTransform(scale, 0, 0, scale, Center.X - 54 * scale, Center.Y - 55.5 * scale));
            d.DrawGeometry(Colour(streaming ? "Text" : "Track"), null, (Geometry)FindResource("MarkVisor"));
            d.Pop();

            DrawBody(d, At(Math.PI), "\uE977", pc);
            DrawBody(d, At(0), "\uE8EA", phone);
            DrawSatellite();
        }

        void DrawBody(DrawingContext d, Point p, string icon, bool ready)
        {
            d.DrawEllipse(Colour("Raised"), new Pen(Colour(!ready ? "Line" : streaming ? "Good" : "Accent"), 2), p, Body, Body);
            var face = new Typeface((FontFamily)FindResource("Icons"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
#pragma warning disable 618 // the overload with the screen's scale needs a newer .NET
            var text = new FormattedText(icon, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                face, 25, Colour(ready ? "Text" : "Muted"));
#pragma warning restore 618
            d.DrawText(text, new Point(p.X - text.Width / 2, p.Y - text.Height / 2));
        }

        void DrawSatellite()
        {
            using (var d = satellite.RenderOpen())
            {
                if (!streaming || Ry <= 0) return;
                Point p = At(angle);
                // Behind a body while passing it.
                if ((p - At(0)).Length < Body + 6 || (p - At(Math.PI)).Length < Body + 6) return;
                d.DrawEllipse(Colour("Violet"), new Pen(Colour("Back"), 3), p, 8, 8);
            }
        }
    }
}
