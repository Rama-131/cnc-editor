using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RamaEdit.Core;
using Point = System.Windows.Point;
namespace RamaEdit.Windows;

public class ToolpathView : FrameworkElement
{
    SimulationResult result = new(); StockSnapshot? stock; MillingSetup? millingSetup;
    string view = "XZ"; int stepIndex = -1; bool showRapids = true, showToolpath = true, showTool = true;
    DrawingGroup? stockDrawing;
    readonly List<PathChunk> pathChunks = [];
    const int ChunkSize = 512;
    sealed record PathChunk(int Start, int Count, StreamGeometry[] Geometry);
    public SimulationResult Result { get => result; set { result = value; pathChunks.Clear(); Reset(); } }
    public StockSnapshot? Stock
    {
        get => stock;
        set
        {
            var old = stock?.Stock; stock = value; stockDrawing = null;
            if (old is null || value is null || old.MinX != value.Stock.MinX || old.MinY != value.Stock.MinY || old.MinZ != value.Stock.MinZ || old.SizeX != value.Stock.SizeX || old.SizeY != value.Stock.SizeY || old.SizeZ != value.Stock.SizeZ) Fit();
            InvalidateVisual();
        }
    }
    public MillingSetup? MillingSetup { get => millingSetup; set { millingSetup = value; stockDrawing = null; Fit(); InvalidateVisual(); } }
    public bool ShowToolpath { get => showToolpath; set { showToolpath = value; Fit(); InvalidateVisual(); } }
    public bool ShowTool { get => showTool; set { showTool = value; InvalidateVisual(); } }
    public int StepIndex { get => stepIndex; set { stepIndex = value; InvalidateVisual(); } }
    public string View { get => view; set { if (view == value) return; view = value; pathChunks.Clear(); stockDrawing = null; Fit(); InvalidateVisual(); } }
    public bool ShowRapids { get => showRapids; set { if (showRapids == value) return; showRapids = value; Reset(); } }
    public bool ShowLegend { get; set; } = true;
    public Brush RapidBrush { get; set; } = new SolidColorBrush((Color)ColorConverter.ConvertFromString(AppearancePalette.Defaults()["rapid"]));
    public Brush WorkingBrush { get; set; } = new SolidColorBrush((Color)ColorConverter.ConvertFromString(AppearancePalette.Defaults()["cut"]));
    public Brush ClockwiseBrush { get; set; } = new SolidColorBrush((Color)ColorConverter.ConvertFromString(AppearancePalette.Defaults()["cw"]));
    public Brush CounterclockwiseBrush { get; set; } = new SolidColorBrush((Color)ColorConverter.ConvertFromString(AppearancePalette.Defaults()["ccw"]));
    double zoom = 1; Vector pan; Point? drag; Point center; double scale = 1;
    public ToolpathView() { ClipToBounds = true; Focusable = true; MinHeight = 140; Cursor = Cursors.Hand; ToolTip = "Trascina per spostare · Rotella per zoomare · Doppio clic per centrare"; RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor); }
    Point Project(Point3 p) => View switch { "XY" => new(p.X, -p.Y), "XZ" => new(p.Z, -p.X), "YZ" => new(p.Y, -p.Z), _ => new((p.X - p.Y) * .866, (p.X + p.Y) * .5 - p.Z) };
    Point ViewCenter => new(ActualWidth / 2, ActualHeight / 2 + (HasStock ? 15 : 0));
    Point Screen(Point3 p) { var q = Project(p); var c = ViewCenter; return new((q.X - center.X) * scale * zoom + c.X + pan.X, (q.Y - center.Y) * scale * zoom + c.Y + pan.Y); }
    MatrixTransform ModelTransform => new(new Matrix(scale * zoom, 0, 0, scale * zoom, ViewCenter.X + pan.X - center.X * scale * zoom, ViewCenter.Y + pan.Y - center.Y * scale * zoom));
    bool HasStock => stock is not null && millingSetup?.ShowStock != false;
    public void Reset() { zoom = 1; pan = new(); Fit(); InvalidateVisual(); }
    public void Zoom(double factor, Point? pointer = null)
    {
        double next = Math.Clamp(zoom * factor, .05, 500), ratio = next / zoom; Point c = ViewCenter, p = pointer ?? c;
        pan = new((p.X - c.X) * (1 - ratio) + pan.X * ratio, (p.Y - c.Y) * (1 - ratio) + pan.Y * ratio); zoom = next; InvalidateVisual();
    }
    void Fit()
    {
        double minX = double.PositiveInfinity, minY = minX, maxX = double.NegativeInfinity, maxY = maxX;
        void Include(Point3 p)
        {
            var q = Project(p); minX = Math.Min(minX, q.X); maxX = Math.Max(maxX, q.X); minY = Math.Min(minY, q.Y); maxY = Math.Max(maxY, q.Y);
        }
        if (ShowToolpath || !HasStock)
        {
            foreach (var s in result.Segments) { if (s.Rapid && !ShowRapids) continue; Include(s.From.Offset(s.WorkShift)); Include(s.To.Offset(s.WorkShift)); }
            if (ShowRapids) foreach (var s in result.Steps) Include(new Point3().Offset(s.WorkShift));
        }
        if (HasStock)
        {
            var d = stock!.Stock;
            foreach (double x in new[] { d.MinX, d.MinX + d.SizeX }) foreach (double y in new[] { d.MinY, d.MinY + d.SizeY }) foreach (double z in new[] { d.MinZ, d.MinZ + d.SizeZ }) Include(new(x, y, z));
        }
        if (!double.IsFinite(minX)) { minX = minY = maxX = maxY = 0; }
        center = new((minX + maxX) / 2, (minY + maxY) / 2); scale = Math.Min(Math.Max(50, ActualWidth - 100) / Math.Max(maxX - minX, 1), Math.Max(50, ActualHeight - (HasStock ? 90 : 100)) / Math.Max(maxY - minY, 1));
    }
    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo) { base.OnRenderSizeChanged(sizeInfo); Fit(); }
    void Text(DrawingContext dc, string text, Point at, Brush brush, double size = 12) => dc.DrawText(new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip), at);
    StreamGeometry[] PathGeometry(int start, int count)
    {
        var geometry = Enumerable.Range(0, 4).Select(_ => new StreamGeometry()).ToArray(); var contexts = geometry.Select(g => g.Open()).ToArray();
        try
        {
            for (int i = start; i < start + count; i++)
            {
                var s = result.Segments[i]; int kind = s.Rapid ? 3 : s.Motion == 2 ? 1 : s.Motion == 3 ? 2 : 0;
                var c = contexts[kind]; c.BeginFigure(Project(s.From.Offset(s.WorkShift)), false, false); c.LineTo(Project(s.To.Offset(s.WorkShift)), true, false);
            }
        }
        finally { foreach (var c in contexts) c.Close(); }
        foreach (var g in geometry) g.Freeze(); return geometry;
    }
    void DrawPath(DrawingContext dc, int done)
    {
        if (pathChunks.Count == 0) for (int i = 0; i < result.Segments.Count; i += ChunkSize) { int count = Math.Min(ChunkSize, result.Segments.Count - i); pathChunks.Add(new(i, count, PathGeometry(i, count))); }
        double pixel = 1 / Math.Max(.000001, scale * zoom); var brushes = new[] { WorkingBrush, ClockwiseBrush, CounterclockwiseBrush, RapidBrush };
        var completePens = brushes.Select((b, i) => new Pen(b, (i == 3 ? 1.2 : 1.8) * pixel) { DashStyle = i == 3 ? DashStyles.Dash : DashStyles.Solid }).ToArray();
        var futurePens = brushes.Select((b, i) => { var faded = b.Clone(); faded.Opacity = .3; return new Pen(faded, pixel) { DashStyle = i == 3 ? DashStyles.Dash : DashStyles.Solid }; }).ToArray();
        void Draw(StreamGeometry[] paths, bool completed) { var pens = completed ? completePens : futurePens; for (int i = 0; i < 4; i++) if (i != 3 || ShowRapids) dc.DrawGeometry(null, pens[i], paths[i]); }
        dc.PushTransform(ModelTransform);
        foreach (var chunk in pathChunks)
        {
            if (chunk.Start >= done) Draw(chunk.Geometry, false); else if (chunk.Start + chunk.Count <= done) Draw(chunk.Geometry, true);
            else { int complete = done - chunk.Start; Draw(PathGeometry(chunk.Start, complete), true); Draw(PathGeometry(done, chunk.Count - complete), false); }
        }
        dc.Pop();
    }
    StreamGeometry Polygon(params Point3[] points)
    {
        var shape = new StreamGeometry(); using (var c = shape.Open()) { c.BeginFigure(Project(points[0]), true, true); for (int i = 1; i < points.Length; i++) c.LineTo(Project(points[i]), true, false); } shape.Freeze(); return shape;
    }
    static Brush Solid(byte r, byte g, byte b) { var brush = new SolidColorBrush(Color.FromRgb(r, g, b)); brush.Freeze(); return brush; }
    DrawingGroup BuildStockDrawing()
    {
        var group = new DrawingGroup(); if (stock is null) return group;
        var d = stock.Stock; double bottom = d.MinZ;
        if (View == "XY")
        {
            // One opaque pixel per cell avoids anti-aliased seams between adjacent top faces.
            int stride = stock.Columns * 4;
            var pixels = new byte[stride * stock.Rows];
            for (int row = 0; row < stock.Rows; row++) for (int x = 0; x < stock.Columns; x++)
            {
                double height = stock.Heights[(stock.Rows - 1 - row) * stock.Columns + x];
                int shade = Math.Clamp((int)Math.Round((height - bottom) / d.SizeZ * 31), 0, 31), at = row * stride + x * 4;
                bool through = height <= bottom + 1e-8;
                pixels[at] = through ? (byte)59 : (byte)(139 + shade * 2.4);
                pixels[at + 1] = through ? (byte)47 : (byte)(113 + shade * 2.5);
                pixels[at + 2] = through ? (byte)29 : (byte)(70 + shade * 2.5);
                pixels[at + 3] = 255;
            }
            var bitmap = BitmapSource.Create(stock.Columns, stock.Rows, 96, 96, PixelFormats.Bgra32, null, pixels, stride); bitmap.Freeze();
            RenderOptions.SetBitmapScalingMode(group, BitmapScalingMode.NearestNeighbor);
            using (var dc = group.Open()) dc.DrawImage(bitmap, new Rect(d.MinX, -d.MaxY, d.SizeX, d.SizeY));
            group.Freeze(); return group;
        }
        var palette = Enumerable.Range(0, 32).Select(i => Solid((byte)(70 + i * 2.5), (byte)(113 + i * 2.5), (byte)(139 + i * 2.4))).ToArray();
        var wallX = Solid(68, 96, 116); var wallY = Solid(50, 76, 96); var floor = Solid(29, 47, 59);
        double Height(int x, int y) => stock.Heights[y * stock.Columns + x];
        using (var dc = group.Open())
        {
            dc.DrawGeometry(floor, null, Polygon(new(d.MinX, d.MinY, bottom), new(d.MinX + d.SizeX, d.MinY, bottom), new(d.MinX + d.SizeX, d.MinY + d.SizeY, bottom), new(d.MinX, d.MinY + d.SizeY, bottom)));
            if (View is "XZ" or "YZ")
            {
                // External side silhouette; internal pockets are inspected in XY or 3D.
                bool xz = View == "XZ"; int count = xz ? stock.Columns : stock.Rows, across = xz ? stock.Rows : stock.Columns;
                for (int i = 0; i < count; i++)
                {
                    double h = bottom; for (int j = 0; j < across; j++) h = Math.Max(h, xz ? Height(i, j) : Height(j, i)); if (h <= bottom + 1e-8) continue;
                    double a = xz ? d.MinX + i * stock.CellWidth : d.MinY + i * stock.CellDepth, b = a + (xz ? stock.CellWidth : stock.CellDepth);
                    dc.DrawGeometry(wallX, null, xz ? Polygon(new(a, d.MinY, bottom), new(b, d.MinY, bottom), new(b, d.MinY, h), new(a, d.MinY, h)) : Polygon(new(d.MinX, a, bottom), new(d.MinX, b, bottom), new(d.MinX, b, h), new(d.MinX, a, h)));
                }
            }
            else
            {
                // Painter order draws exposed pocket walls before the nearer remaining material.
                for (int diagonal = 0; diagonal < stock.Columns + stock.Rows - 1; diagonal++) for (int x = Math.Max(0, diagonal - stock.Rows + 1); x <= Math.Min(stock.Columns - 1, diagonal); x++)
                {
                    int y = diagonal - x; double h = Height(x, y); if (h <= bottom + 1e-8) continue;
                    double x0 = d.MinX + x * stock.CellWidth, x1 = x0 + stock.CellWidth, y0 = d.MinY + y * stock.CellDepth, y1 = y0 + stock.CellDepth;
                    int shade = Math.Clamp((int)Math.Round((h - bottom) / d.SizeZ * 31), 0, 31);
                    dc.DrawGeometry(palette[shade], null, Polygon(new(x0, y0, h), new(x1, y0, h), new(x1, y1, h), new(x0, y1, h)));
                    if (View != "XY")
                    {
                        double hx = x == stock.Columns - 1 ? bottom : Height(x + 1, y), hy = y == stock.Rows - 1 ? bottom : Height(x, y + 1);
                        if (hx < h - 1e-8) dc.DrawGeometry(wallX, null, Polygon(new(x1, y0, h), new(x1, y0, hx), new(x1, y1, hx), new(x1, y1, h)));
                        if (hy < h - 1e-8) dc.DrawGeometry(wallY, null, Polygon(new(x0, y1, h), new(x1, y1, h), new(x1, y1, hy), new(x0, y1, hy)));
                    }
                }
            }
        }
        group.Freeze(); return group;
    }
    void DrawTool(DrawingContext dc, SimulationStep step)
    {
        var tool = millingSetup?.Tools.FirstOrDefault(t => t.Number == step.ToolNumber); if (tool is null || tool.Diameter <= 0 || !step.PositionKnown) return;
        var p = step.Position.Offset(step.WorkShift); double radius = tool.Diameter / 2, length = tool.Length;
        var rings = new List<(double Z, double R)> { (0, tool.Kind == "flat" ? radius : 0) };
        if (tool.Kind == "ball") for (int i = 1; i <= 5; i++) { double z = radius * i / 5; rings.Add((z, Math.Sqrt(Math.Max(0, radius * radius - (radius - z) * (radius - z))))); }
        else if (tool.Kind == "drill") rings.Add((Math.Min(length, radius / Math.Tan(tool.TipAngle * Math.PI / 360)), radius));
        rings.Add((Math.Max(length, rings[^1].Z), radius)); dc.PushTransform(ModelTransform); dc.PushOpacity(.78);
        if (View is "XZ" or "YZ")
        {
            var outline = rings.Select(r => View == "XZ" ? new Point3(p.X - r.R, p.Y, p.Z + r.Z) : new Point3(p.X, p.Y - r.R, p.Z + r.Z))
                .Concat(rings.AsEnumerable().Reverse().Select(r => View == "XZ" ? new Point3(p.X + r.R, p.Y, p.Z + r.Z) : new Point3(p.X, p.Y + r.R, p.Z + r.Z))).ToArray();
            dc.DrawGeometry(Solid(217, 179, 87), null, Polygon(outline));
        }
        if (View == "3D") for (int k = 0; k < rings.Count - 1; k++)
        {
            var a = rings[k]; var b = rings[k + 1];
            for (int j = 0; j < 20; j++)
            {
                double angle = j * Math.PI / 10, next = (j + 1) * Math.PI / 10; if (View != "XY" && Math.Cos((angle + next) / 2) + Math.Sin((angle + next) / 2) < 0) continue;
                byte shade = (byte)(135 + 55 * (Math.Cos((angle + next) / 2 - .7) + 1) / 2);
                dc.DrawGeometry(Solid((byte)Math.Min(255, shade + 50), shade, 57), null, Polygon(new(p.X + a.R * Math.Cos(angle), p.Y + a.R * Math.Sin(angle), p.Z + a.Z), new(p.X + a.R * Math.Cos(next), p.Y + a.R * Math.Sin(next), p.Z + a.Z), new(p.X + b.R * Math.Cos(next), p.Y + b.R * Math.Sin(next), p.Z + b.Z), new(p.X + b.R * Math.Cos(angle), p.Y + b.R * Math.Sin(angle), p.Z + b.Z)));
            }
        }
        var cap = Enumerable.Range(0, 24).Select(i => new Point3(p.X + radius * Math.Cos(i * Math.PI / 12), p.Y + radius * Math.Sin(i * Math.PI / 12), p.Z + rings[^1].Z)).ToArray();
        if (View is "3D" or "XY") dc.DrawGeometry(Solid(217, 179, 87), null, Polygon(cap));
        dc.Pop(); dc.Pop(); Text(dc, $"T{tool.Number} · Ø{tool.Diameter:0.###}", Screen(p) + new Vector(8, 6), Brushes.Khaki, 11);
    }
    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(19, 29, 36)), null, new Rect(RenderSize)); var grid = new Pen(new SolidColorBrush(Color.FromRgb(28, 41, 49)), .7);
        for (double x = 0; x < ActualWidth; x += 24) dc.DrawLine(grid, new(x, 0), new(x, ActualHeight)); for (double y = 0; y < ActualHeight; y += 24) dc.DrawLine(grid, new(0, y), new(ActualWidth, y));
        var step = StepIndex >= 0 && StepIndex < result.Steps.Count ? result.Steps[StepIndex] : null; int done = step?.SegmentCount ?? result.Segments.Count;
        if (HasStock) { stockDrawing ??= BuildStockDrawing(); dc.PushTransform(ModelTransform); dc.DrawDrawing(stockDrawing); dc.Pop(); }
        if (ShowToolpath) DrawPath(dc, done);
        var shift = step?.WorkShift; Point zero = Screen(new Point3().Offset(shift)); var yellow = Brushes.Gold;
        dc.DrawLine(new(yellow, 1), zero - new Vector(7, 0), zero + new Vector(7, 0)); dc.DrawLine(new(yellow, 1), zero - new Vector(0, 7), zero + new Vector(0, 7)); Text(dc, "0 " + (step?.Origin ?? (step?.WorkShift is not null ? "G10 P0" : "")), zero + new Vector(-14, -25), yellow, 15);
        if (step is not null && step.PositionKnown) { if (ShowTool && millingSetup is not null) DrawTool(dc, step); dc.DrawEllipse(Brushes.PaleGreen, new(Brushes.SeaGreen, 3), Screen(step.Position.Offset(shift)), 3, 3); }
        Text(dc, View == "3D" ? "VISTA ISOMETRICA" : "PIANO " + View, new(12, 10), Brushes.LightSteelBlue, 10); Text(dc, "Coordinate locali · mm · " + (step?.Origin ?? (step?.WorkShift is not null ? "G10 P0" : "origine non indicata")), new(12, 27), Brushes.SlateGray, 11);
        if (HasStock)
        {
            Text(dc, $"Grezzo lavorato · {stock!.RemovedVolume / 1000:0.###} cm³ asportati" + (stock.Complete ? "" : " · parziale"), new(12, 45), Brushes.LightSteelBlue, 11);
            if (stock.SegmentCount != done) Text(dc, stock.Complete ? "Aggiornamento del pezzo…" : "Pezzo parziale · controlla le segnalazioni", new(12, 62), Brushes.Khaki, 11);
        }
        if (ShowLegend && ShowToolpath)
        {
            double y = Math.Max(65, ActualHeight - 18); dc.DrawLine(new Pen(RapidBrush, 1.3) { DashStyle = DashStyles.Dash }, new(12, y + 7), new(33, y + 7)); Text(dc, "Rapido", new(39, y), RapidBrush, 11);
            dc.DrawLine(new Pen(WorkingBrush, 1.8), new(100, y + 7), new(121, y + 7)); Text(dc, "Lineare", new(127, y), WorkingBrush, 11);
            dc.DrawLine(new Pen(ClockwiseBrush, 1.8), new(185, y + 7), new(206, y + 7)); Text(dc, "G2", new(212, y), ClockwiseBrush, 11);
            dc.DrawLine(new Pen(CounterclockwiseBrush, 1.8), new(245, y + 7), new(266, y + 7)); Text(dc, "G3", new(272, y), CounterclockwiseBrush, 11);
        }
        Point axis = new(Math.Max(40, ActualWidth - 80), Math.Max(80, ActualHeight - 30));
        void Arrow(Vector direction, string label)
        {
            var color = AxisColors.For(label[^1]); var end = axis + direction; dc.DrawLine(new(color, 2.6), axis, end); var u = direction; u.Normalize(); var v = new Vector(-u.Y, u.X);
            var head = new StreamGeometry(); using (var c = head.Open()) { c.BeginFigure(end, true, true); c.LineTo(end - u * 9 + v * 4, true, false); c.LineTo(end - u * 9 - v * 4, true, false); } dc.DrawGeometry(color, null, head);
            Text(dc, label, end + new Vector(direction.X >= 0 ? 3 : -24, direction.Y < 0 ? -22 : -8), color, 15);
        }
        if (View == "3D") { Arrow(new(28, 15), "+X"); Arrow(new(-28, 15), "+Y"); Arrow(new(0, -35), "+Z"); } else { Arrow(new(0, -35), View == "XZ" ? "+X" : View == "YZ" ? "+Z" : "+Y"); Arrow(new(38, 0), View == "XZ" ? "+Z" : View == "YZ" ? "+Y" : "+X"); }
        dc.DrawEllipse(Brushes.WhiteSmoke, null, axis, 3, 3);
    }
    protected override void OnMouseWheel(MouseWheelEventArgs e) { Zoom(Math.Pow(1.15, e.Delta / 120d), e.GetPosition(this)); e.Handled = true; }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { if (e.ClickCount == 2) Reset(); else { drag = e.GetPosition(this); CaptureMouse(); Cursor = Cursors.SizeAll; } e.Handled = true; }
    protected override void OnMouseMove(MouseEventArgs e) { if (drag is Point previous && IsMouseCaptured) { Point now = e.GetPosition(this); pan += now - previous; drag = now; InvalidateVisual(); } }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { drag = null; ReleaseMouseCapture(); Cursor = Cursors.Hand; }
}
