using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace ZapretDesktop
{
    internal sealed class WaveIndicator : ProgressBar
    {
        static readonly Stopwatch Clock=Stopwatch.StartNew();
        bool ticking;
        double lastFrame;
        internal bool Circular { get; set; }
        internal void MoveTo(double value)
        {
            double previous=Value;
            BeginAnimation(ValueProperty,null);
            Value=value;
            if (SystemParameters.ClientAreaAnimation && Math.Abs(previous-value)>0.25)
                BeginAnimation(ValueProperty,new DoubleAnimation(previous,value,TimeSpan.FromMilliseconds(165)) {
                    EasingFunction=new QuadraticEase { EasingMode=EasingMode.EaseOut }, FillBehavior=FillBehavior.Stop
                });
        }

        internal WaveIndicator()
        {
            OverridesDefaultStyle=true;
            Template=new ControlTemplate(typeof(ProgressBar));
            Height=12;
            IsHitTestVisible=false;
            SetResourceReference(ForegroundProperty,"AccentBrush");
            SetResourceReference(BackgroundProperty,"TonalBrush");
            Loaded+=(s,e)=>UpdateAnimation();
            Unloaded+=(s,e)=>StopAnimation();
            IsVisibleChanged+=(s,e)=>UpdateAnimation();
        }

        protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
        {
            base.OnPropertyChanged(e);
            if (e.Property==IsIndeterminateProperty) UpdateAnimation();
            if (e.Property==ValueProperty || e.Property==IsIndeterminateProperty || e.Property==MaximumProperty || e.Property==MinimumProperty)
                InvalidateVisual();
        }

        void UpdateAnimation()
        {
            if (!IsLoaded || !IsVisible || !IsIndeterminate || !SystemParameters.ClientAreaAnimation) { StopAnimation(); return; }
            if (ticking) return;
            ticking=true;
            CompositionTarget.Rendering+=DrawFrame;
        }

        void StopAnimation()
        {
            if (!ticking) return;
            CompositionTarget.Rendering-=DrawFrame;
            ticking=false;
        }

        void DrawFrame(object sender,EventArgs e)
        {
            double now=Clock.Elapsed.TotalSeconds;
            if (now-lastFrame<1.0/60) return;
            lastFrame=now;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (Foreground==null || Background==null || ActualWidth<8 || ActualHeight<8) return;
            double time=SystemParameters.ClientAreaAnimation ? Clock.Elapsed.TotalSeconds : 0;
            if (Circular) DrawRing(dc,time);
            else DrawLine(dc,time);
        }

        static Pen Stroke(Brush brush,double thickness)
        {
            return new Pen(brush,thickness) { StartLineCap=PenLineCap.Round, EndLineCap=PenLineCap.Round, LineJoin=PenLineJoin.Round };
        }

        static void DrawWave(DrawingContext dc,Pen pen,double start,double end,Func<double,double,Point> point)
        {
            if (end-start<1) return;
            int steps=Math.Max(2,(int)Math.Ceiling((end-start)/2));
            var geometry=new StreamGeometry();
            using (var path=geometry.Open()) {
                path.BeginFigure(point(start,0),false,false);
                for (int i=1;i<=steps;i++) {
                    double ratio=(double)i/steps;
                    path.LineTo(point(start+(end-start)*ratio,ratio),true,true);
                }
            }
            dc.DrawGeometry(null,pen,geometry);
        }

        void DrawLine(DrawingContext dc,double time)
        {
            const double inset=2;
            double length=ActualWidth-inset*2, middle=ActualHeight/2;
            double start=0, end=length*Math.Max(0,Math.Min(1,(Value-Minimum)/Math.Max(1,Maximum-Minimum)));
            if (IsIndeterminate) {
                double span=length*0.36;
                double head=SystemParameters.ClientAreaAnimation ? (time%1.6)/1.6*(length+span) : length*0.66;
                start=Math.Max(0,head-span);
                end=Math.Min(length,head);
            }
            var track=Foreground.CloneCurrentValue();
            track.Opacity*=0.35;
            double remaining=IsIndeterminate || end<1 ? 0 : end+3;
            if (remaining<length)
                dc.DrawLine(Stroke(track,1.3),new Point(inset+remaining,middle),new Point(inset+length,middle));
            if (end-start<1) return;
            double clipLeft=start<=0 ? 0 : inset+start;
            double clipRight=end>=length ? ActualWidth : inset+end;
            double phase=IsIndeterminate ? time*7 : 0;
            // Reveal a fixed wave through a moving clip.
            dc.PushClip(new RectangleGeometry(new Rect(clipLeft,0,clipRight-clipLeft,ActualHeight)));
            DrawWave(dc,Stroke(Foreground,2.7),0,length,(distance,ratio)=>{
                double taper=Math.Min(1,Math.Min(ratio,1-ratio)*10);
                return new Point(inset+distance,middle+taper*2.7*Math.Sin(distance*0.26-phase));
            });
            dc.Pop();
        }

        void DrawRing(DrawingContext dc,double time)
        {
            var center=new Point(ActualWidth/2,ActualHeight/2);
            double radius=Math.Min(center.X,center.Y)-6;
            double length=radius*2*Math.PI;
            if (!IsIndeterminate) {
                dc.DrawEllipse(null,Stroke(Foreground,3),center,radius,radius);
                return;
            }
            double span=0.36+0.07*Math.Sin(time*2.7);
            double tail=(time%3.1)/3.1*length;
            DrawWave(dc,Stroke(Foreground,3),tail,tail+length*span,(distance,ratio)=>{
                double angle=distance/radius-Math.PI/2;
                double taper=Math.Min(1,Math.Min(ratio,1-ratio)*10);
                double r=radius+taper*2.4*Math.Sin(distance/length*Math.PI*48-time*5);
                return new Point(center.X+r*Math.Cos(angle),center.Y+r*Math.Sin(angle));
            });
        }
    }
}
