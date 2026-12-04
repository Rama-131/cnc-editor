using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RamaEdit.Core;
using Point = System.Windows.Point;
namespace RamaEdit.Windows;

public class ToolpathView : Grid
{
    SimulationResult result = new(); StockSnapshot? stock; MillingSetup? millingSetup;
    string view = "XZ"; int stepIndex = -1; bool showRapids = true, showToolpath = true, showTool = true;
    DrawingGroup? stockDrawing;
    readonly List<PathChunk> pathChunks = [];
    readonly MillingScene3D scene = new();
    readonly HudLayer hud;
    enum DragMode { None, Pan, Orbit }
    DragMode dragMode;
    double yaw = 45, pitch = 35;
    sealed class HudLayer(ToolpathView owner) : FrameworkElement
    {
        protected override void OnRender(DrawingContext dc) => owner.DrawHud(dc, true);
    }
    const int ChunkSize = 512;
    sealed record PathChunk(int Start, int Count, StreamGeometry[] Geometry);
    public SimulationResult Result { get => result; set { result = value; pathChunks.Clear(); Reset(); RefreshScene(); } }
    public StockSnapshot? Stock
    {
        get => stock;
        set
        {
            var old = stock?.Stock; stock = value; stockDrawing = null;
            if (old is null || value is null || old.MinX != value.Stock.MinX || old.MinY != value.Stock.MinY || old.MinZ != value.Stock.MinZ || old.SizeX != value.Stock.SizeX || old.SizeY != value.Stock.SizeY || old.SizeZ != value.Stock.SizeZ) Fit();
            RefreshScene();
        }
    }
    public MillingSetup? MillingSetup { get => millingSetup; set { millingSetup = value; stockDrawing = null; Fit(); RefreshScene(); } }
    public bool ShowToolpath { get => showToolpath; set { if (showToolpath == value) return; showToolpath = value; Fit(); RefreshScene(); } }
    public bool ShowTool { get => showTool; set { if (showTool == value) return; showTool = value; RefreshScene(); } }
    public int StepIndex { get => stepIndex; set { if (stepIndex == value) return; stepIndex = value; RefreshScene(); } }
    public string View { get => view; set { if (view == value) return; view = value; pathChunks.Clear(); stockDrawing = null; Fit(); RefreshScene(); } }
    public bool ShowRapids { get => showRapids; set { if (showRapids == value) return; showRapids = value; Reset(); RefreshScene(); } }
    public bool ShowLegend { get; set; } = true;
    Brush rapidBrush = PaletteBrush("rapid"), workingBrush = PaletteBrush("cut"), clockwiseBrush = PaletteBrush("cw"), counterclockwiseBrush = PaletteBrush("ccw");
    static Brush PaletteBrush(string key) => new SolidColorBrush((Color)ColorConverter.ConvertFromString(AppearancePalette.Defaults()[key]));
    public Brush RapidBrush { get => rapidBrush; set { rapidBrush = value; RefreshScene(); } }
    public Brush WorkingBrush { get => workingBrush; set { workingBrush = value; RefreshScene(); } }
    public Brush ClockwiseBrush { get => clockwiseBrush; set { clockwiseBrush = value; RefreshScene(); } }
    public Brush CounterclockwiseBrush { get => counterclockwiseBrush; set { counterclockwiseBrush = value; RefreshScene(); } }
    double zoom = 1; Vector pan; Point? drag; Point center; double scale = 1;
    public ToolpathView()
    {
        ClipToBounds = true; Focusable = true; MinHeight = 140; Cursor = Cursors.Hand; Background = Brushes.Transparent;
        ToolTip = "3D: tasto sinistro e trascina per ruotare · Destro, centrale o Maiusc + sinistro per spostare\nRotella per zoomare · Doppio clic per centrare";
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
        scene.Viewport.IsHitTestVisible = false; Children.Add(scene.Viewport);
        hud = new(this) { IsHitTestVisible = false }; Children.Add(hud);
        scene.SceneChanged += RefreshCamera;
        Loaded += (_, _) => RefreshScene();
        Unloaded += (_, _) => { EndDrag(); scene.CancelPending(); };
        RefreshScene();
    }
    SimulationStep? CurrentStep => StepIndex >= 0 && StepIndex < result.Steps.Count ? result.Steps[StepIndex] : null;
    int CompletedSegments => CurrentStep?.SegmentCount ?? result.Segments.Count;
    public double Yaw => yaw;
    public double Pitch => pitch;
    public double ZoomFactor => zoom;
    public Vector PanOffset => pan;
    public int StockMeshBuildCount => scene.StockMeshBuildCount;
    public int RenderedStockSegmentCount => scene.RenderedStockSegmentCount;
    public bool PathSimplified => scene.PathSimplified;
    public async Task WaitForSceneAsync() { RefreshScene(); await scene.WaitForSceneAsync(); hud.InvalidateVisual(); }
    public void Orbit(double yawDelta, double pitchDelta)
    {
        if (!double.IsFinite(yawDelta) || !double.IsFinite(pitchDelta)) return;
        yaw = ((yaw + yawDelta) % 360 + 360) % 360; pitch = Math.Clamp(pitch + pitchDelta, -85, 85);
        RefreshCamera();
    }
    public void ResetOrientation() { yaw = 45; pitch = 35; Reset(); }
    public void PanBy(Vector delta) { if (double.IsFinite(delta.X) && double.IsFinite(delta.Y)) { pan += delta; RefreshCamera(); } }
    void RefreshCamera()
    {
        if (View == "3D") scene.SetCamera(yaw, pitch, zoom, pan, RenderSize);
        else InvalidateVisual();
        hud?.InvalidateVisual();
    }
    void RefreshScene()
    {
        if (hud is null) return;
        bool threeD = View == "3D";
        scene.Viewport.Visibility = hud.Visibility = threeD ? Visibility.Visible : Visibility.Collapsed;
        scene.RapidColor = (RapidBrush as SolidColorBrush)?.Color ?? Colors.Yellow;
        scene.WorkingColor = (WorkingBrush as SolidColorBrush)?.Color ?? Colors.Turquoise;
        scene.ClockwiseColor = (ClockwiseBrush as SolidColorBrush)?.Color ?? Colors.DodgerBlue;
        scene.CounterclockwiseColor = (CounterclockwiseBrush as SolidColorBrush)?.Color ?? Colors.Blue;
        if (threeD) scene.UpdateScene(result, millingSetup, HasStock ? stock : null, CompletedSegments, ShowToolpath, ShowTool, ShowRapids, CurrentStep);
        RefreshCamera(); InvalidateVisual();
    }
    Point Project(Point3 p) => View switch { "XY" => new(p.X, -p.Y), "XZ" => new(p.Z, -p.X), "YZ" => new(p.Y, -p.Z), _ => new((p.X - p.Y) * .866, (p.X + p.Y) * .5 - p.Z) };
    Point ViewCenter => new(ActualWidth / 2, ActualHeight / 2 + (HasStock ? 15 : 0));
    Point Screen(Point3 p) { var q = Project(p); var c = ViewCenter; return new((q.X - center.X) * scale * zoom + c.X + pan.X, (q.Y - center.Y) * scale * zoom + c.Y + pan.Y); }
    MatrixTransform ModelTransform => new(new Matrix(scale * zoom, 0, 0, scale * zoom, ViewCenter.X + pan.X - center.X * scale * zoom, ViewCenter.Y + pan.Y - center.Y * scale * zoom));
    bool HasStock => stock is not null && millingSetup?.ShowStock != false;
    public void Reset() { zoom = 1; pan = new(); Fit(); RefreshCamera(); }
    public void Zoom(double factor, Point? pointer = null)
    {
        double next = Math.Clamp(zoom * factor, .05, 500), ratio = next / zoom; Point c = ViewCenter, p = pointer ?? c;
        pan = new((p.X - c.X) * (1 - ratio) + pan.X * ratio, (p.Y - c.Y) * (1 - ratio) + pan.Y * ratio); zoom = next; RefreshCamera();
    }
    void Fit()
    {
        if (View == "3D") { RefreshCamera(); return; }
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
    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo) { base.OnRenderSizeChanged(sizeInfo); Fit(); RefreshCamera(); }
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
        rings.Add((Math.Max(length, rings[^1].Z), radius)); dc.PushTransform(ModelTransform); dc.PushOpacity(1);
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
        if (View == "3D") return;
        var step = StepIndex >= 0 && StepIndex < result.Steps.Count ? result.Steps[StepIndex] : null; int done = step?.SegmentCount ?? result.Segments.Count;
        if (HasStock) { stockDrawing ??= BuildStockDrawing(); dc.PushTransform(ModelTransform); dc.DrawDrawing(stockDrawing); dc.Pop(); }
        if (ShowToolpath) DrawPath(dc, done);
        var shift = step?.WorkShift; Point zero = Screen(new Point3().Offset(shift)); var yellow = Brushes.Gold;
        dc.DrawLine(new(yellow, 1), zero - new Vector(7, 0), zero + new Vector(7, 0)); dc.DrawLine(new(yellow, 1), zero - new Vector(0, 7), zero + new Vector(0, 7)); Text(dc, "0 " + (step?.Origin ?? (step?.WorkShift is not null ? "G10 P0" : "")), zero + new Vector(-14, -25), yellow, 15);
        if (step is not null && step.PositionKnown) { if (ShowTool && millingSetup is not null) DrawTool(dc, step); dc.DrawEllipse(Brushes.PaleGreen, new(Brushes.SeaGreen, 3), Screen(step.Position.Offset(shift)), 3, 3); }
        DrawHud(dc, false);
    }
    void DrawHud(DrawingContext dc, bool threeD)
    {
        var step = CurrentStep; int done = CompletedSegments;
        Text(dc, threeD ? "VISTA 3D · SOLIDO" : "PIANO " + View, new(12, 10), Brushes.LightSteelBlue, 10); Text(dc, "Coordinate locali · mm · " + (step?.Origin ?? (step?.WorkShift is not null ? "G10 P0" : "origine non indicata")), new(12, 27), Brushes.SlateGray, 11);
        if (HasStock)
        {
            Text(dc, $"Grezzo lavorato · {stock!.RemovedVolume / 1000:0.###} cm³ asportati" + (stock.Complete ? "" : " · parziale"), new(12, 45), Brushes.LightSteelBlue, 11);
            if (stock.SegmentCount != done) Text(dc, stock.Complete ? "Aggiornamento del pezzo…" : "Pezzo parziale · controlla le segnalazioni", new(12, 62), Brushes.Khaki, 11);
            else if (threeD && scene.RenderedStockSegmentCount != done) Text(dc, "Aggiornamento del disegno…", new(12, 62), Brushes.Khaki, 11);
        }
        if (threeD && scene.PathSimplified) Text(dc, "Percorso grafico semplificato · lavorazione completa nei dati", new(12, 78), Brushes.Khaki, 10);
        if (ShowLegend && ShowToolpath)
        {
            double y = Math.Max(65, ActualHeight - (threeD ? 34 : 18)); dc.DrawLine(new Pen(RapidBrush, 1.3) { DashStyle = DashStyles.Dash }, new(12, y + 7), new(33, y + 7)); Text(dc, "Rapido", new(39, y), RapidBrush, 11);
            dc.DrawLine(new Pen(WorkingBrush, 1.8), new(100, y + 7), new(121, y + 7)); Text(dc, "Lineare", new(127, y), WorkingBrush, 11);
            dc.DrawLine(new Pen(ClockwiseBrush, 1.8), new(185, y + 7), new(206, y + 7)); Text(dc, "G2", new(212, y), ClockwiseBrush, 11);
            dc.DrawLine(new Pen(CounterclockwiseBrush, 1.8), new(245, y + 7), new(266, y + 7)); Text(dc, "G3", new(272, y), CounterclockwiseBrush, 11);
        }
        if (threeD) Text(dc, "Sinistro: ruota · Destro: sposta · Rotella: zoom", new(12, Math.Max(95, ActualHeight - 17)), Brushes.LightSteelBlue, 10);
        Point axis = new(Math.Max(40, ActualWidth - 68), Math.Max(80, ActualHeight - (threeD ? 54 : 30)));
        void Arrow(Vector direction, string label)
        {
            var color = AxisColors.For(label[^1]); var end = axis + direction; dc.DrawLine(new(color, 2.6), axis, end); var u = direction; u.Normalize(); var v = new Vector(-u.Y, u.X);
            var head = new StreamGeometry(); using (var c = head.Open()) { c.BeginFigure(end, true, true); c.LineTo(end - u * 9 + v * 4, true, false); c.LineTo(end - u * 9 - v * 4, true, false); } dc.DrawGeometry(color, null, head);
            Text(dc, label, end + new Vector(direction.X >= 0 ? 3 : -24, direction.Y < 0 ? -22 : -8), color, 15);
        }
        if (threeD)
        {
            Point zero = scene.Project(new Point3());
            foreach (var (point, label) in new[] { (new Point3(1, 0, 0), "+X"), (new Point3(0, 1, 0), "+Y"), (new Point3(0, 0, 1), "+Z") })
            {
                Vector direction = scene.Project(point) - zero;
                if (double.IsFinite(direction.X) && double.IsFinite(direction.Y) && direction.Length > 1e-8) { direction.Normalize(); Arrow(direction * 30, label); }
            }
        }
        else { Arrow(new(0, -35), View == "XZ" ? "+X" : View == "YZ" ? "+Z" : "+Y"); Arrow(new(38, 0), View == "XZ" ? "+Z" : View == "YZ" ? "+Y" : "+X"); }
        dc.DrawEllipse(Brushes.WhiteSmoke, null, axis, 3, 3);
    }
    protected override void OnMouseWheel(MouseWheelEventArgs e) { Zoom(Math.Pow(1.15, e.Delta / 120d), e.GetPosition(this)); e.Handled = true; }
    void BeginDrag(MouseButtonEventArgs e, DragMode mode)
    {
        Focus(); if (e.ClickCount == 2 && e.ChangedButton == MouseButton.Left) { Reset(); e.Handled = true; return; }
        drag = e.GetPosition(this); dragMode = mode; CaptureMouse(); Cursor = mode == DragMode.Orbit ? Cursors.ScrollAll : Cursors.SizeAll; e.Handled = true;
    }
    void EndDrag()
    {
        drag = null; dragMode = DragMode.None; if (IsMouseCaptured) ReleaseMouseCapture(); Cursor = Cursors.Hand;
    }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) => BeginDrag(e, View == "3D" && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? DragMode.Orbit : DragMode.Pan);
    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e) => BeginDrag(e, DragMode.Pan);
    protected override void OnMouseDown(MouseButtonEventArgs e) { if (e.ChangedButton == MouseButton.Middle) BeginDrag(e, DragMode.Pan); else base.OnMouseDown(e); }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (drag is not Point previous || !IsMouseCaptured) return;
        Point now = e.GetPosition(this); Vector delta = now - previous; drag = now;
        if (dragMode == DragMode.Orbit) Orbit(-delta.X * .45, delta.Y * .4); else PanBy(delta);
        e.Handled = true;
    }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { EndDrag(); e.Handled = true; }
    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e) { EndDrag(); e.Handled = true; }
    protected override void OnMouseUp(MouseButtonEventArgs e) { if (e.ChangedButton == MouseButton.Middle) { EndDrag(); e.Handled = true; } else base.OnMouseUp(e); }
    protected override void OnLostMouseCapture(MouseEventArgs e) { drag = null; dragMode = DragMode.None; Cursor = Cursors.Hand; base.OnLostMouseCapture(e); }
}
