using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

// Session-only plot. The owner supplies samples; this element owns no timer or I/O.
public sealed class ResourceTrendPlot : FrameworkElement
{
    private const int WindowSeconds = 600;
    private const int MaximumSamples = 302;
    private DateTime[] sampleTimes = new DateTime[0];
    private double[] sampleValues = new double[0];
    private DateTime windowEnd = DateTime.UtcNow;
    private double gapSeconds = 15;
    private int segmentCount;
    private Pen linePen;
    private Pen gridPen;
    private Brush fillBrush;
    private Pen guidePen;
    internal bool ShowSamplePulse { get; set; }
    internal bool CompactAxisLabels { get; set; }
    private DrawingVisual pulseVisual;
    private EllipseGeometry pulseRing;
    internal DateTime LastSampleTime { get { return sampleTimes.Length == 0 ? DateTime.MinValue : sampleTimes[sampleTimes.Length-1]; } }
    private readonly DrawingVisual hoverVisual = new DrawingVisual();
    private bool hoverActive;
    private Point hoverPosition;
    private int hoverIndex = -1;
    private Rect hoverBox = Rect.Empty;
    public string HoverText { get; private set; }

    public static readonly DependencyProperty LineBrushProperty = DependencyProperty.Register(
        "LineBrush", typeof(Brush), typeof(ResourceTrendPlot),
        new FrameworkPropertyMetadata(Brushes.MediumAquamarine, FrameworkPropertyMetadataOptions.AffectsRender, OnBrushChanged));
    public static readonly DependencyProperty GridBrushProperty = DependencyProperty.Register(
        "GridBrush", typeof(Brush), typeof(ResourceTrendPlot),
        new FrameworkPropertyMetadata(Brushes.DarkSlateGray, FrameworkPropertyMetadataOptions.AffectsRender, OnBrushChanged));
    public static readonly DependencyProperty LabelBrushProperty = DependencyProperty.Register(
        "LabelBrush", typeof(Brush), typeof(ResourceTrendPlot),
        new FrameworkPropertyMetadata(Brushes.LightSlateGray, FrameworkPropertyMetadataOptions.AffectsRender, OnHoverStyleChanged));
    public static readonly DependencyProperty EmptyMessageProperty = DependencyProperty.Register(
        "EmptyMessage", typeof(string), typeof(ResourceTrendPlot),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnHoverStyleChanged));
    public static readonly DependencyProperty HoverBackgroundProperty = DependencyProperty.Register(
        "HoverBackground", typeof(Brush), typeof(ResourceTrendPlot), new FrameworkPropertyMetadata(Brushes.White, OnHoverStyleChanged));
    public static readonly DependencyProperty HoverForegroundProperty = DependencyProperty.Register(
        "HoverForeground", typeof(Brush), typeof(ResourceTrendPlot), new FrameworkPropertyMetadata(Brushes.Black, OnHoverStyleChanged));
    public static readonly DependencyProperty HoverBorderBrushProperty = DependencyProperty.Register(
        "HoverBorderBrush", typeof(Brush), typeof(ResourceTrendPlot), new FrameworkPropertyMetadata(Brushes.Gray, OnHoverStyleChanged));
    public static readonly DependencyProperty MetricLabelProperty = DependencyProperty.Register(
        "MetricLabel", typeof(string), typeof(ResourceTrendPlot), new FrameworkPropertyMetadata("使用率", OnHoverStyleChanged));

    public Brush LineBrush { get { return (Brush)GetValue(LineBrushProperty); } set { SetValue(LineBrushProperty, value); } }
    public Brush GridBrush { get { return (Brush)GetValue(GridBrushProperty); } set { SetValue(GridBrushProperty, value); } }
    public Brush LabelBrush { get { return (Brush)GetValue(LabelBrushProperty); } set { SetValue(LabelBrushProperty, value); } }
    public string EmptyMessage { get { return (string)GetValue(EmptyMessageProperty); } set { SetValue(EmptyMessageProperty, value); } }
    public Brush HoverBackground { get { return (Brush)GetValue(HoverBackgroundProperty); } set { SetValue(HoverBackgroundProperty, value); } }
    public Brush HoverForeground { get { return (Brush)GetValue(HoverForegroundProperty); } set { SetValue(HoverForegroundProperty, value); } }
    public Brush HoverBorderBrush { get { return (Brush)GetValue(HoverBorderBrushProperty); } set { SetValue(HoverBorderBrushProperty, value); } }
    public string MetricLabel { get { return (string)GetValue(MetricLabelProperty); } set { SetValue(MetricLabelProperty, value); } }
    private string NoSampleText { get { return String.IsNullOrEmpty(EmptyMessage) ? (sampleTimes.Length == 0 ? "等待采样" : "未采集") : EmptyMessage; } }
    public int SampleCount { get { return sampleTimes.Length; } }
    public int SegmentCount { get { return segmentCount; } }

    public ResourceTrendPlot()
    {
        ClipToBounds = true;
        MinHeight = 60;
        HoverText = "";
        AddVisualChild(hoverVisual);
        MouseMove += OnMouseMove;
        MouseLeave += delegate { ClearHover(); };
        Unloaded += delegate { ClearHover(); StopPulse(); };
        IsVisibleChanged += delegate { if (!IsVisible) { ClearHover(); StopPulse(); } };
    }

    protected override int VisualChildrenCount { get { return pulseVisual == null ? 1 : 2; } }
    protected override Visual GetVisualChild(int index) {
        if (index == 0 && pulseVisual != null) return pulseVisual;
        if (index == VisualChildrenCount - 1) return hoverVisual;
        throw new ArgumentOutOfRangeException("index");
    }
    protected override void OnRenderSizeChanged(SizeChangedInfo info) {
        base.OnRenderSizeChanged(info); RefreshHover();
        if(pulseRing!=null)pulseRing.Center=SamplePoint(sampleTimes.Length-1,PlotBounds());
    }

    internal void PulseLatest() {
        StopPulse();
        int i=sampleValues.Length-1;
        if(!ShowSamplePulse || i<0 || Double.IsNaN(sampleValues[i]) || !IsVisible || !SystemParameters.ClientAreaAnimation || ActualWidth<1 || ActualHeight<1)return;
        var layer=new DrawingVisual();
        var ring=new EllipseGeometry(SamplePoint(i,PlotBounds()),3,3);
        var ink=(LineBrush??Brushes.Transparent).CloneCurrentValue();
        var duration=TimeSpan.FromMilliseconds(450);
        var radius=new DoubleAnimation(3,8,duration){EasingFunction=new QuadraticEase{EasingMode=EasingMode.EaseOut}}.CreateClock();
        ring.ApplyAnimationClock(EllipseGeometry.RadiusXProperty,radius);
        ring.ApplyAnimationClock(EllipseGeometry.RadiusYProperty,radius);
        ink.BeginAnimation(Brush.OpacityProperty,new DoubleAnimation(0.5,0,duration));
        using(var dc=layer.RenderOpen())dc.DrawGeometry(null,new Pen(ink,1.25),ring);
        pulseRing=ring; pulseVisual=layer; AddVisualChild(layer);
        radius.Completed+=(s,e)=>{if(pulseVisual==layer)StopPulse();};
    }

    internal void StopPulse() {
        if(pulseVisual==null)return;
        RemoveVisualChild(pulseVisual);
        pulseVisual=null; pulseRing=null;
    }

    public void SetSamples(DateTime[] times, double[] values, DateTime now, double gapSeconds)
    {
        VerifyAccess();
        if (times == null) throw new ArgumentNullException("times");
        if (values == null) throw new ArgumentNullException("values");
        if (times.Length != values.Length) throw new ArgumentException("Sample times and values must have equal lengths.");
        if (Double.IsNaN(gapSeconds) || Double.IsInfinity(gapSeconds) || gapSeconds <= 0)
            throw new ArgumentOutOfRangeException("gapSeconds");

        now = ToUtc(now);
        DateTime start = now.AddSeconds(-WindowSeconds);
        SortedDictionary<DateTime, double> sorted = new SortedDictionary<DateTime, double>();
        for (int i = 0; i < times.Length; i++)
        {
            DateTime time = ToUtc(times[i]);
            if (time < start || time > now) continue;
            double value = values[i];
            if (Double.IsInfinity(value)) value = Double.NaN;
            if (!Double.IsNaN(value)) value = Math.Max(0, Math.Min(100, value));
            sorted[time] = value;
        }

        int count = Math.Min(MaximumSamples, sorted.Count);
        DateTime[] nextTimes = new DateTime[count];
        double[] nextValues = new double[count];
        int skip = sorted.Count - count;
        int index = 0;
        foreach (KeyValuePair<DateTime, double> pair in sorted)
        {
            if (skip > 0) { skip--; continue; }
            nextTimes[index] = pair.Key;
            nextValues[index] = pair.Value;
            index++;
        }

        ApplySamples(nextTimes,nextValues,now,gapSeconds);
    }

    // The dashboard transfers ownership of its freshly projected series. Cache points
    // normally arrive in time order. Keep SetSamples as the general normalization path.
    internal void SetHistorySeries(DateTime[] times,double[] values,DateTime now,double gapSeconds)
    {
        now=ToUtc(now);
        DateTime start=now.AddSeconds(-WindowSeconds);
        for(int i=0;i<times.Length;i++)
        {
            DateTime time=ToUtc(times[i]);
            if(times.Length>MaximumSamples||time<start||time>now||(i>0&&time<=times[i-1]))
            {
                SetSamples(times,values,now,gapSeconds);
                return;
            }
            times[i]=time;
            values[i]=Double.IsInfinity(values[i])?Double.NaN:Math.Max(0,Math.Min(100,values[i]));
        }
        ApplySamples(times,values,now,gapSeconds);
    }

    private void ApplySamples(DateTime[] nextTimes,double[] nextValues,DateTime now,double gapSeconds)
    {
        int count=nextTimes.Length;
        bool same = now == windowEnd && this.gapSeconds == gapSeconds && count == sampleTimes.Length;
        if (same)
        {
            for (int i = 0; i < count; i++)
                if (nextTimes[i] != sampleTimes[i] || !nextValues[i].Equals(sampleValues[i])) { same = false; break; }
        }
        if (same) return;
        if(pulseRing!=null && (count==0 || nextTimes[count-1]!=LastSampleTime || Double.IsNaN(nextValues[count-1])))StopPulse();
        sampleTimes = nextTimes;
        sampleValues = nextValues;
        windowEnd = now;
        this.gapSeconds = gapSeconds;
        segmentCount = 0;
        for (int i = 0; i < count; i++)
            if (!Double.IsNaN(sampleValues[i]) && StartsSegment(i)) segmentCount++;
        if(pulseRing!=null)pulseRing.Center=SamplePoint(count-1,PlotBounds());
        InvalidateVisual();
        RefreshHover();
    }

    private static DateTime ToUtc(DateTime time)
    {
        return time.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(time, DateTimeKind.Utc) : time.ToUniversalTime();
    }

    private bool StartsSegment(int index)
    {
        return index == 0 || Double.IsNaN(sampleValues[index - 1]) ||
            (sampleTimes[index] - sampleTimes[index - 1]).TotalSeconds > gapSeconds;
    }

    private static void OnBrushChanged(DependencyObject obj, DependencyPropertyChangedEventArgs args)
    {
        ResourceTrendPlot plot = (ResourceTrendPlot)obj;
        plot.linePen = null;
        plot.gridPen = null;
        plot.fillBrush = null;
        plot.guidePen = null;
        plot.RefreshHover();
    }

    private static void OnHoverStyleChanged(DependencyObject obj, DependencyPropertyChangedEventArgs args) { ((ResourceTrendPlot)obj).RefreshHover(); }
    private void RefreshHover() { if (hoverActive) UpdateHover(IsMouseOver ? Mouse.GetPosition(this) : hoverPosition); }

    private Rect PlotBounds()
    {
        double right=ShowSamplePulse?9:6, vertical=ShowSamplePulse?9:8;
        return new Rect(34,vertical,Math.Max(0,ActualWidth-34-right),Math.Max(0,ActualHeight-2*vertical));
    }

    private Point SamplePoint(int index, Rect bounds)
    {
        double elapsed = (sampleTimes[index] - windowEnd).TotalSeconds + WindowSeconds;
        return new Point(bounds.Left + elapsed / WindowSeconds * bounds.Width,
            bounds.Bottom - sampleValues[index] / 100 * bounds.Height);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (ActualWidth <= 40 || ActualHeight <= 16) return;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
        Rect bounds = PlotBounds();
        if (linePen == null) linePen = new Pen(LineBrush ?? Brushes.Transparent, 1.5) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (gridPen == null) gridPen = new Pen(GridBrush ?? Brushes.Transparent, 0.65);
        if (fillBrush == null)
        {
            fillBrush = (LineBrush ?? Brushes.Transparent).CloneCurrentValue();
            fillBrush.Opacity *= 0.10;
            if (fillBrush.CanFreeze) fillBrush.Freeze();
        }
        for (int value = 0; value <= 100; value += 50)
        {
            double y = bounds.Bottom - value / 100.0 * bounds.Height;
            dc.DrawLine(gridPen, new Point(bounds.Left, y), new Point(bounds.Right, y));
            FormattedText label = MakeText(value.ToString(CultureInfo.InvariantCulture) + "%", CompactAxisLabels ? 10 : 11);
            double top = Math.Max(0, Math.Min(ActualHeight-label.Height-1, y-label.Height/2));
            double left = CompactAxisLabels ? bounds.Left - 6 - label.Width : 0;
            dc.DrawText(label, new Point(left, top));
        }

        // Clip the stroke, including its joins, to the axes rather than only the whole control.
        dc.PushClip(new RectangleGeometry(bounds));
        for (int first = 0; first < sampleTimes.Length; first++)
        {
            if (Double.IsNaN(sampleValues[first])) continue;
            int last = first;
            while (last + 1 < sampleTimes.Length && !Double.IsNaN(sampleValues[last + 1]) && !StartsSegment(last + 1)) last++;
            DrawSegment(dc, bounds, first, last);
            first = last;
        }
        dc.Pop();
        if (segmentCount == 0)
        {
            FormattedText empty = MakeText(NoSampleText, 12);
            dc.DrawText(empty, new Point(bounds.Left + (bounds.Width - empty.Width) / 2, bounds.Top + (bounds.Height - empty.Height) / 2));
        }
    }

    private void DrawSegment(DrawingContext dc, Rect bounds, int first, int last)
    {
        Point start = SamplePoint(first, bounds);
        if (first == last)
        {
            dc.DrawEllipse(LineBrush, null, start, 2, 2);
            return;
        }
        StreamGeometry area = new StreamGeometry();
        using (StreamGeometryContext context = area.Open())
        {
            context.BeginFigure(new Point(start.X, bounds.Bottom), true, true);
            context.LineTo(start, true, false);
            for (int i = first + 1; i <= last; i++) context.LineTo(SamplePoint(i, bounds), true, false);
            context.LineTo(new Point(SamplePoint(last, bounds).X, bounds.Bottom), true, false);
        }
        area.Freeze();
        dc.DrawGeometry(fillBrush, null, area);
        StreamGeometry line = new StreamGeometry();
        using (StreamGeometryContext context = line.Open())
        {
            context.BeginFigure(start, false, false);
            for (int i = first + 1; i <= last; i++) context.LineTo(SamplePoint(i, bounds), true, false);
        }
        line.Freeze();
        dc.DrawGeometry(null, linePen, line);
    }

    private FormattedText MakeText(string text, double size) { return MakeText(text, size, LabelBrush); }
    private FormattedText MakeText(string text, double size, Brush brush)
    {
        // This overload also supports the original .NET Framework 4 WPF runtime.
#pragma warning disable 618
        return new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(TextElementFontFamily(), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
            size, brush ?? Brushes.Transparent);
#pragma warning restore 618
    }

    private FontFamily TextElementFontFamily()
    {
        return (FontFamily)GetValue(System.Windows.Documents.TextElement.FontFamilyProperty);
    }

    private void OnMouseMove(object sender, MouseEventArgs args)
    {
        UpdateHover(args.GetPosition(this));
    }

    private void ClearHover()
    {
        hoverActive = false; hoverIndex = -1; hoverBox = Rect.Empty; HoverText = "";
        using (hoverVisual.RenderOpen()) { }
    }

    private void UpdateHover(Point point)
    {
        Rect bounds = PlotBounds();
        if (bounds.Width <= 0 || bounds.Height <= 0 || !bounds.Contains(point)) { ClearHover(); return; }
        hoverActive = true; hoverPosition = point; hoverIndex = -1;
        string text = segmentCount > 0 ? "该时段未采集" : NoSampleText;
        if (sampleTimes.Length > 0)
        {
            DateTime target = windowEnd.AddSeconds(-WindowSeconds + (point.X - bounds.Left) / bounds.Width * WindowSeconds);
            int nearest = 0;
            double distance = Double.MaxValue;
            int before = -1;
            int after = -1;
            for (int i = 0; i < sampleTimes.Length; i++)
            {
                double delta = (sampleTimes[i] - target).TotalSeconds;
                if (Math.Abs(delta) < distance) { nearest = i; distance = Math.Abs(delta); }
                if (delta <= 0) before = i;
                if (delta >= 0 && after < 0) after = i;
            }
            bool connected = before >= 0 && after >= 0 && !Double.IsNaN(sampleValues[before]) &&
                !Double.IsNaN(sampleValues[after]) && (sampleTimes[after] - sampleTimes[before]).TotalSeconds <= gapSeconds;
            bool insideGap = before >= 0 && after >= 0 && before != after && !connected;
            if (!insideGap && !Double.IsNaN(sampleValues[nearest]) && (distance <= Math.Min(3, gapSeconds / 2) || connected))
            {
                hoverIndex = nearest;
                text = sampleTimes[nearest].ToLocalTime().ToString("HH:mm:ss", CultureInfo.CurrentCulture) + "  " +
                    sampleValues[nearest].ToString("0.0", CultureInfo.CurrentCulture) + "%";
            }
        }
        HoverText = text;
        DrawHover(bounds);
    }

    private void DrawHover(Rect bounds)
    {
        // This visual updates independently; moving the mouse does not rebuild the history geometry.
        using (DrawingContext dc = hoverVisual.RenderOpen())
        {
            Point selected = hoverIndex >= 0 ? SamplePoint(hoverIndex, bounds) : hoverPosition;
            if (hoverIndex >= 0)
            {
                if (guidePen == null)
                {
                    Brush guide = (LineBrush ?? Brushes.Transparent).CloneCurrentValue(); guide.Opacity *= .7;
                    guidePen = new Pen(guide, 1) { DashStyle = new DashStyle(new double[] { 3, 3 }, 0) };
                    if (guidePen.CanFreeze) guidePen.Freeze();
                }
                dc.PushClip(new RectangleGeometry(bounds));
                dc.DrawLine(guidePen, selected, new Point(selected.X, bounds.Bottom));
                dc.DrawEllipse(HoverBackground, new Pen(LineBrush ?? Brushes.Transparent, 1.5), selected, 3, 3);
                dc.Pop();
            }
            bool valid = hoverIndex >= 0;
            FormattedText time = MakeText(valid ? sampleTimes[hoverIndex].ToLocalTime().ToString("HH:mm:ss", CultureInfo.CurrentCulture) : HoverText, 11, valid ? LabelBrush : HoverForeground);
            FormattedText value = valid ? MakeText(MetricLabel + "  " + sampleValues[hoverIndex].ToString("0.0", CultureInfo.CurrentCulture) + "%", 13, HoverForeground) : null;
            double width = Math.Min(ActualWidth - 4, Math.Max(92, Math.Max(time.Width, value == null ? 0 : value.Width) + 20));
            double height = time.Height + (value == null ? 0 : value.Height + 3) + 16;
            if (width < 40 || height > ActualHeight - 4) { hoverBox = Rect.Empty; return; }
            time.MaxTextWidth = width - 20; time.MaxLineCount = 1; time.Trimming = TextTrimming.CharacterEllipsis;
            if (value != null) { value.MaxTextWidth = width - 20; value.MaxLineCount = 1; value.Trimming = TextTrimming.CharacterEllipsis; }
            hoverBox = PlaceHover(width, height, selected, valid);
            dc.DrawRoundedRectangle(HoverBackground, new Pen(HoverBorderBrush ?? Brushes.Transparent, 1), hoverBox, 7, 7);
            dc.DrawText(time, new Point(hoverBox.Left + 10, hoverBox.Top + 8));
            if (value != null) dc.DrawText(value, new Point(hoverBox.Left + 10, hoverBox.Top + 11 + time.Height));
        }
    }

    private Rect PlaceHover(double width, double height, Point selected, bool hasSample)
    {
        Rect available = new Rect(2, 2, Math.Max(0, ActualWidth - 4), Math.Max(0, ActualHeight - 4));
        Rect avoidPoint = new Rect(selected.X - 6, selected.Y - 6, 12, 12);
        Rect avoidMouse = new Rect(hoverPosition.X - 5, hoverPosition.Y - 5, 10, 10);
        Rect best = Rect.Empty; double bestScore = Double.MaxValue;
        foreach (double x in new double[] { hoverPosition.X + 12, hoverPosition.X - width - 12 })
            foreach (double y in new double[] { hoverPosition.Y - height - 12, hoverPosition.Y + 12 })
            {
                Rect candidate = new Rect(Math.Max(available.Left, Math.Min(available.Right - width, x)), Math.Max(available.Top, Math.Min(available.Bottom - height, y)), width, height);
                double score = (hasSample && candidate.IntersectsWith(avoidPoint) ? 10000 : 0) + (candidate.IntersectsWith(avoidMouse) ? 1000 : 0) + Math.Abs(candidate.X - x) + Math.Abs(candidate.Y - y);
                if (score < bestScore) { best = candidate; bestScore = score; }
            }
        return best;
    }
}
