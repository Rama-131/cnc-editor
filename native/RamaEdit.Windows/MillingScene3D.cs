using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using RamaEdit.Core;

namespace RamaEdit.Windows;

/// <summary>Opaque, depth-tested retained meshes. Orbiting changes only the camera, never the stock geometry.</summary>
public sealed class MillingScene3D
{
    readonly OrthographicCamera camera = new();
    readonly ModelVisual3D stockVisual = new(), pathVisual = new(), toolVisual = new(), markerVisual = new();
    readonly Model3DGroup markerModel;
    SimulationResult? result;
    StockSnapshot? stock;
    MillingSetup? setup;
    Point3 center = new();
    double radius = 1, yaw = 45, pitch = 35, zoom = 1, unitsPerPixel = 1;
    Vector pan; Size viewportSize = new(1, 1);
    Vector3D right = new(1, 0, 0), up = new(0, 0, 1), eye = new(1, 1, 1);
    int completed, stockRevision, pathRevision, pathBuildRevision = -1;
    bool showPath, showTool, showRapids;
    SimulationStep? currentStep;
    Task stockTask = Task.CompletedTask, pathTask = Task.CompletedTask;
    CancellationTokenSource? stockCancellation, pathCancellation;
    PathCache? pathCache;
    string? toolKey;
    Color[]? pathColors;
    public Viewport3D Viewport { get; } = new() { IsHitTestVisible = false, ClipToBounds = false };
    public int StockMeshBuildCount { get; private set; }
    public int StockBuildCount => StockMeshBuildCount;
    public event Action? SceneChanged;
    public int RenderedStockSegmentCount { get; private set; } = -1;
    public bool PathSimplified { get; private set; }
    public Point3 SceneCenter => center;
    public double SceneRadius => radius;
    public Color RapidColor { get; set; } = Colors.Yellow;
    public Color WorkingColor { get; set; } = Colors.Turquoise;
    public Color ClockwiseColor { get; set; } = Colors.DodgerBlue;
    public Color CounterclockwiseColor { get; set; } = Colors.Blue;

    public MillingScene3D()
    {
        Viewport.Camera = camera;
        var lights = new Model3DGroup();
        lights.Children.Add(new AmbientLight(Color.FromRgb(94, 103, 112)));
        lights.Children.Add(new DirectionalLight(Color.FromRgb(213, 227, 242), new(-1, -2, -3)));
        lights.Children.Add(new DirectionalLight(Color.FromRgb(91, 112, 128), new(1, 1, -.4)));
        lights.Children.Add(new DirectionalLight(Color.FromRgb(83, 91, 98), new(0, -.2, 1)));
        lights.Freeze();
        Viewport.Children.Add(new ModelVisual3D { Content = lights });
        Viewport.Children.Add(stockVisual); Viewport.Children.Add(pathVisual); Viewport.Children.Add(toolVisual);
        Viewport.Children.Add(markerVisual);
        markerModel = MakeMarker(); markerVisual.Content = markerModel;
        SetCamera(yaw, pitch, zoom, pan, viewportSize);
    }

    public void UpdateScene(SimulationResult simulation, MillingSetup? milling, StockSnapshot? snapshot, int segmentCount,
        bool paths, bool cutter, bool rapids, SimulationStep? step = null)
    {
        bool sourceChanged = !ReferenceEquals(result, simulation), stockChanged = !ReferenceEquals(stock, snapshot);
        var oldCenter = center; double oldRadius = radius;
        if (sourceChanged || snapshot is null && showRapids != rapids || stockChanged && (stock is null || snapshot is null || !SameStock(stock.Stock, snapshot.Stock)))
        {
            (center, radius) = Bounds(simulation, snapshot, rapids);
        }
        bool coordinatesChanged = center != oldCenter || radius != oldRadius;
        result = simulation; stock = snapshot; setup = milling; completed = Math.Clamp(segmentCount, 0, simulation.Segments.Count);
        showPath = paths; showTool = cutter; showRapids = rapids;
        currentStep = step ?? simulation.Steps.LastOrDefault(s => s.SegmentCount <= completed);
        if (stockChanged || sourceChanged || coordinatesChanged)
        {
            stockCancellation?.Cancel(); stockRevision++;
            if (snapshot is null) { stockVisual.Content = null; RenderedStockSegmentCount = -1; }
            else { StockMeshBuildCount++; stockTask = BuildStockAsync(snapshot, center, stockRevision); }
        }
        Color[] colors = [Opaque(WorkingColor), Opaque(ClockwiseColor), Opaque(CounterclockwiseColor), Opaque(RapidColor)];
        bool paletteChanged = pathColors is null || !pathColors.SequenceEqual(colors);
        if (sourceChanged || coordinatesChanged || paletteChanged)
        {
            pathCancellation?.Cancel(); pathRevision++; pathCache = null; pathColors = colors; pathVisual.Content = null; PathSimplified = false;
        }
        if (paths && pathCache is null && (pathTask.IsCompleted || pathBuildRevision != pathRevision))
            pathTask = BuildPathsAsync(simulation, center, radius, colors, pathRevision);
        if (paths && pathCache is not null) ApplyPaths();
        else if (!paths) pathVisual.Content = null;
        UpdateTool(); SetCamera(yaw, pitch, zoom, pan, viewportSize);
    }

    public async Task WaitForSceneAsync()
    {
        Task a, b;
        do { a = stockTask; b = pathTask; await Task.WhenAll(a, b); } while (a != stockTask || b != pathTask);
    }
    public void CancelPending()
    {
        stockCancellation?.Cancel(); pathCancellation?.Cancel(); stockRevision++; pathRevision++;
        result = null; stock = null; pathCache = null; pathColors = null;
    }

    public void SetCamera(double yawDegrees, double pitchDegrees, double magnification, Vector screenPan, Size size)
    {
        yaw = double.IsFinite(yawDegrees) ? yawDegrees : 45;
        pitch = Math.Clamp(double.IsFinite(pitchDegrees) ? pitchDegrees : 35, -85, 85);
        zoom = Math.Clamp(double.IsFinite(magnification) ? magnification : 1, .05, 500);
        pan = screenPan; viewportSize = size;
        double width = Math.Max(1, size.Width), height = Math.Max(1, size.Height), az = yaw * Math.PI / 180, el = pitch * Math.PI / 180;
        eye = new(Math.Cos(az) * Math.Cos(el), Math.Sin(az) * Math.Cos(el), Math.Sin(el));
        right = new(-Math.Sin(az), Math.Cos(az), 0);
        up = Vector3D.CrossProduct(right, -eye);
        double usableWidth = Math.Max(40, width - 58), usableHeight = Math.Max(40, height - 90);
        unitsPerPixel = Math.Max(radius * 2 / usableWidth, radius * 2 / usableHeight) / zoom;
        double offsetY = stock is null ? 0 : 15;
        var target = -right * (pan.X * unitsPerPixel) + up * ((pan.Y + offsetY) * unitsPerPixel);
        double distance = radius * 6 + 10;
        camera.Position = (Point3D)(target + eye * distance);
        camera.LookDirection = -eye * distance; camera.UpDirection = up;
        camera.Width = Math.Max(.000001, width * unitsPerPixel);
        camera.NearPlaneDistance = Math.Max(.00001, radius * .001);
        camera.FarPlaneDistance = radius * 30 + 100;
    }

    public Point Project(Point3 p)
    {
        var d = new Vector3D(p.X - center.X, p.Y - center.Y, p.Z - center.Z);
        return new(viewportSize.Width / 2 + pan.X + Vector3D.DotProduct(d, right) / unitsPerPixel,
            viewportSize.Height / 2 + pan.Y + (stock is null ? 0 : 15) - Vector3D.DotProduct(d, up) / unitsPerPixel);
    }

    static bool SameStock(StockDefinition a, StockDefinition b) => a.MinX == b.MinX && a.MinY == b.MinY && a.MinZ == b.MinZ && a.SizeX == b.SizeX && a.SizeY == b.SizeY && a.SizeZ == b.SizeZ;
    static (Point3 Center, double Radius) Bounds(SimulationResult result, StockSnapshot? stock, bool rapids)
    {
        if (stock is not null)
        {
            var d = stock.Stock;
            return (new(d.MinX + d.SizeX / 2, d.MinY + d.SizeY / 2, d.MinZ + d.SizeZ / 2), Math.Max(.1, Math.Sqrt(d.SizeX * d.SizeX + d.SizeY * d.SizeY + d.SizeZ * d.SizeZ) / 2));
        }
        double x0 = double.PositiveInfinity, y0 = x0, z0 = x0, x1 = double.NegativeInfinity, y1 = x1, z1 = x1;
        void Include(Point3 p) { if (!p.Valid) return; x0 = Math.Min(x0, p.X); y0 = Math.Min(y0, p.Y); z0 = Math.Min(z0, p.Z); x1 = Math.Max(x1, p.X); y1 = Math.Max(y1, p.Y); z1 = Math.Max(z1, p.Z); }
        foreach (var s in result.Segments) { if (!rapids && s.Rapid) continue; Include(s.From.Offset(s.WorkShift)); Include(s.To.Offset(s.WorkShift)); }
        if (!double.IsFinite(x0)) return (new(), 10);
        return (new((x0 + x1) / 2, (y0 + y1) / 2, (z0 + z1) / 2), Math.Max(1, Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0) + (z1 - z0) * (z1 - z0)) / 2));
    }

    async Task BuildStockAsync(StockSnapshot snapshot, Point3 modelCenter, int revision)
    {
        var cancellation = new CancellationTokenSource(); stockCancellation = cancellation;
        try
        {
            var model = await Task.Run(() => MakeStock(snapshot, modelCenter, cancellation.Token), cancellation.Token);
            if (cancellation.IsCancellationRequested || revision != stockRevision) return;
            stockVisual.Content = model; RenderedStockSegmentCount = snapshot.SegmentCount; SceneChanged?.Invoke();
        }
        catch (OperationCanceledException) { }
        finally { if (stockCancellation == cancellation) stockCancellation = null; cancellation.Dispose(); }
    }

    static Model3DGroup MakeStock(StockSnapshot snapshot, Point3 center, CancellationToken token)
    {
        var d = snapshot.Stock; double bottom = d.MinZ;
        // All materials have alpha255; walls and paths participate in the hardware depth buffer.
        Color[] colors = [Color.FromRgb(195, 207, 216), Color.FromRgb(58, 161, 181), Color.FromRgb(65, 103, 119), Color.FromRgb(124, 145, 159), Color.FromRgb(91, 113, 127), Color.FromRgb(30, 48, 57)];
        var mesh = colors.Select(_ => new MeshBuilder(center)).ToArray();
        double H(int x, int y) => x < 0 || y < 0 || x >= snapshot.Columns || y >= snapshot.Rows ? bottom : snapshot.Heights[y * snapshot.Columns + x];
        double edgeRadius = Math.Clamp(Math.Max(d.SizeX, d.SizeY) * .00065, .006, .4);
        for (int y = 0; y < snapshot.Rows; y++)
        {
            token.ThrowIfCancellationRequested();
            for (int x = 0; x < snapshot.Columns; x++)
            {
                double h = H(x, y); if (h <= bottom + 1e-8) continue;
                double x0 = d.MinX + x * snapshot.CellWidth, x1 = x0 + snapshot.CellWidth;
                double y0 = d.MinY + y * snapshot.CellDepth, y1 = y0 + snapshot.CellDepth;
                int topKind = h >= d.MaxZ - 1e-7 ? 0 : 1;
                // Merge equal-height adjacent tops; the flat normal keeps pocket corners crisp.
                int end = x; while (end + 1 < snapshot.Columns && H(end + 1, y) == h) end++;
                double runEnd = d.MinX + (end + 1) * snapshot.CellWidth;
                mesh[topKind].Quad(new(x0, y0, h), new(runEnd, y0, h), new(runEnd, y1, h), new(x0, y1, h), new(0, 0, 1));
                mesh[4].Quad(new(x0, y0, bottom), new(x0, y1, bottom), new(runEnd, y1, bottom), new(runEnd, y0, bottom), new(0, 0, -1));
                for (int cell = x; cell <= end; cell++)
                {
                    double a = d.MinX + cell * snapshot.CellWidth, b = a + snapshot.CellWidth;
                    void Wall(double neighbor, bool exterior, Point3D p0, Point3D p1, Point3D p2, Point3D p3, Vector3D normal)
                    {
                        if (neighbor >= h - 1e-8) return;
                        mesh[exterior ? 3 : 2].Quad(p0, p1, p2, p3, normal);
                        // Only real rims, never the rectangular sampling grid.
                        if (exterior || h - neighbor > Math.Max(.05, Math.Min(snapshot.CellWidth, snapshot.CellDepth) * .75))
                            mesh[5].Rod(p0, p1, edgeRadius, 4);
                    }
                    double n = H(cell - 1, y);
                    Wall(n, cell == 0, new(a, y1, h), new(a, y0, h), new(a, y0, n), new(a, y1, n), new(-1, 0, 0));
                    n = H(cell + 1, y);
                    Wall(n, cell == snapshot.Columns - 1, new(b, y0, h), new(b, y1, h), new(b, y1, n), new(b, y0, n), new(1, 0, 0));
                    n = H(cell, y - 1);
                    Wall(n, y == 0, new(a, y0, h), new(b, y0, h), new(b, y0, n), new(a, y0, n), new(0, -1, 0));
                    n = H(cell, y + 1);
                    Wall(n, y == snapshot.Rows - 1, new(b, y1, h), new(a, y1, h), new(a, y1, n), new(b, y1, n), new(0, 1, 0));
                }
                x = end;
            }
        }
        var group = new Model3DGroup();
        for (int i = 0; i < mesh.Length; i++) mesh[i].AddTo(group, Material(colors[i]));
        group.Freeze(); return group;
    }

    sealed record LineSpan(int First, int Last, Point3 From, Point3 To, int Style);
    sealed record PathChunk(int First, int Last, List<LineSpan> Lines, Model3DGroup Completed, Model3DGroup Future, Model3DGroup CompletedCuts, Model3DGroup FutureCuts);
    sealed record PathCache(List<PathChunk> Chunks, Point3 Center, double Radius, Color[] Colors, bool Simplified);
    async Task BuildPathsAsync(SimulationResult simulation, Point3 modelCenter, double modelRadius, Color[] colors, int revision)
    {
        pathBuildRevision = revision;
        var cancellation = new CancellationTokenSource(); pathCancellation = cancellation;
        try
        {
            var built = await Task.Run(() => MakePathCache(simulation, modelCenter, modelRadius, colors, cancellation.Token), cancellation.Token);
            if (cancellation.IsCancellationRequested || revision != pathRevision) return;
            pathCache = built; PathSimplified = built.Simplified; ApplyPaths(); SceneChanged?.Invoke();
        }
        catch (OperationCanceledException) { }
        finally { if (pathCancellation == cancellation) pathCancellation = null; cancellation.Dispose(); }
    }
    static PathCache MakePathCache(SimulationResult simulation, Point3 center, double radius, Color[] colors, CancellationToken token)
    {
        var spans = new List<LineSpan>();
        for (int i = 0; i < simulation.Segments.Count; i++)
        {
            if ((i & 511) == 0) token.ThrowIfCancellationRequested(); var s = simulation.Segments[i];
            var from = s.From.Offset(s.WorkShift); var to = s.To.Offset(s.WorkShift); if (!from.Valid || !to.Valid || from.Distance(to) < 1e-10) continue;
            int kind = s.Rapid ? 3 : s.Motion == 2 ? 1 : s.Motion == 3 ? 2 : 0;
            if (spans.Count > 0 && spans[^1] is { } p && p.Style == kind && p.Last + 1 == i && p.To == from && Collinear(p.From, p.To, to))
                spans[^1] = p with { Last = i, To = to };
            else spans.Add(new(i, i, from, to, kind));
        }
        const int budget = 80000;
        bool simplified = spans.Count > budget;
        if (simplified)
        {
            int stride = (int)Math.Ceiling(spans.Count / (double)budget);
            // Draw only genuine source spans; never invent connecting motion across omitted details.
            spans = spans.Where((_, i) => i % stride == 0).ToList();
        }
        var chunks = new List<PathChunk>();
        for (int i = 0; i < spans.Count; i += 512)
        {
            token.ThrowIfCancellationRequested(); var part = spans.GetRange(i, Math.Min(512, spans.Count - i));
            var complete = PathModel(part, simulation, center, radius, colors, int.MaxValue, false, true);
            var future = PathModel(part, simulation, center, radius, colors, 0, true, true);
            chunks.Add(new(part[0].First, part[^1].Last, part, complete, future, CutsOnly(complete), CutsOnly(future)));
        }
        return new(chunks, center, radius, colors, simplified);
    }
    static bool Collinear(Point3 a, Point3 b, Point3 c)
    {
        var u = new Vector3D(b.X - a.X, b.Y - a.Y, b.Z - a.Z); var v = new Vector3D(c.X - b.X, c.Y - b.Y, c.Z - b.Z);
        return Vector3D.DotProduct(u, v) > 0 && Vector3D.CrossProduct(u, new(c.X - a.X, c.Y - a.Y, c.Z - a.Z)).LengthSquared <= u.LengthSquared * 1e-18;
    }
    static Model3DGroup PathModel(List<LineSpan> lines, SimulationResult source, Point3 center, double radius, Color[] colors, int count, bool future, bool rapids)
    {
        var builders = colors.Select(_ => new MeshBuilder(center)).ToArray(); double thickness = Math.Clamp(radius / 600, .002, 2);
        foreach (var line in lines)
        {
            if (!rapids && line.Style == 3 || !future && line.First >= count || future && line.Last < count) continue;
            Point3 from = line.From, to = line.To;
            if (line.First < count && line.Last >= count && count > 0 && count <= source.Segments.Count)
            {
                if (future) from = source.Segments[count - 1].To.Offset(source.Segments[count - 1].WorkShift);
                else to = source.Segments[count - 1].To.Offset(source.Segments[count - 1].WorkShift);
            }
            builders[line.Style].Rod(P(from), P(to), thickness, 4);
        }
        var group = new Model3DGroup();
        for (int i = 0; i < builders.Length; i++)
        {
            var color = colors[i]; if (future) color = Color.FromRgb((byte)(color.R * .42 + 19 * .58), (byte)(color.G * .42 + 29 * .58), (byte)(color.B * .42 + 36 * .58));
            var category = new Model3DGroup(); builders[i].AddTo(category, Material(color)); category.Freeze(); group.Children.Add(category);
        }
        group.Freeze(); return group;
    }
    static Model3DGroup CutsOnly(Model3DGroup model)
    {
        var cuts = new Model3DGroup(); foreach (var child in model.Children.Take(3)) cuts.Children.Add(child); cuts.Freeze(); return cuts;
    }
    void ApplyPaths()
    {
        if (!showPath || result is null || pathCache is null) { pathVisual.Content = null; return; }
        var group = new Model3DGroup();
        foreach (var chunk in pathCache.Chunks)
        {
            if (chunk.Last < completed) group.Children.Add(showRapids ? chunk.Completed : chunk.CompletedCuts);
            else if (chunk.First >= completed && stock is null) group.Children.Add(showRapids ? chunk.Future : chunk.FutureCuts);
            else if (chunk.First < completed || stock is null)
            {
                group.Children.Add(PathModel(chunk.Lines, result, pathCache.Center, pathCache.Radius, pathCache.Colors, completed, false, showRapids));
                if (stock is null) group.Children.Add(PathModel(chunk.Lines, result, pathCache.Center, pathCache.Radius, pathCache.Colors, completed, true, showRapids));
            }
        }
        group.Freeze(); pathVisual.Content = group;
    }

    void UpdateTool()
    {
        var step = currentStep;
        markerVisual.Transform = null;
        if (step is not null && step.PositionKnown)
        {
            markerVisual.Content = markerModel;
            var point = step.Position.Offset(step.WorkShift); double size = Math.Max(.005, radius * .009);
            var transform = new Transform3DGroup(); transform.Children.Add(new ScaleTransform3D(size, size, size));
            transform.Children.Add(new TranslateTransform3D(point.X - center.X, point.Y - center.Y, point.Z - center.Z)); markerVisual.Transform = transform;
        }
        else markerVisual.Content = null;
        var tool = setup?.Tools.FirstOrDefault(t => t.Number == step?.ToolNumber);
        if (!showTool || step is null || !step.PositionKnown || tool is null || tool.Diameter <= 0) { toolVisual.Content = null; toolKey = null; return; }
        string key = FormattableString.Invariant($"{tool.Number}/{tool.Kind}/{tool.Diameter}/{tool.Length}/{tool.TipAngle}");
        if (key != toolKey)
        {
            var builder = new MeshBuilder(new()); double r = tool.Diameter / 2, length = tool.Length;
            var rings = new List<(double Z, double R)> { (0, tool.Kind == "flat" ? r : 0) };
            if (tool.Kind == "ball") for (int i = 1; i <= 8; i++) { double z = r * i / 8; rings.Add((z, Math.Sqrt(Math.Max(0, r * r - (r - z) * (r - z))))); }
            if (tool.Kind == "drill") rings.Add((Math.Min(length, r / Math.Tan(tool.TipAngle * Math.PI / 360)), r));
            rings.Add((Math.Max(length, rings[^1].Z), r));
            const int sides = 24;
            for (int k = 0; k < rings.Count - 1; k++) for (int j = 0; j < sides; j++)
            {
                double a = j * Math.PI * 2 / sides, b = (j + 1) * Math.PI * 2 / sides;
                var lo = rings[k]; var hi = rings[k + 1];
                var p0 = new Point3D(lo.R * Math.Cos(a), lo.R * Math.Sin(a), lo.Z);
                var p1 = new Point3D(lo.R * Math.Cos(b), lo.R * Math.Sin(b), lo.Z);
                var p2 = new Point3D(hi.R * Math.Cos(b), hi.R * Math.Sin(b), hi.Z);
                var p3 = new Point3D(hi.R * Math.Cos(a), hi.R * Math.Sin(a), hi.Z);
                builder.Quad(p0, p1, p2, p3, new(Math.Cos((a + b) / 2), Math.Sin((a + b) / 2), 0));
                if (k == 0 && lo.R > 0) builder.Triangle(new(), p1, p0, new(0, 0, -1));
                if (k == rings.Count - 2) builder.Triangle(new(0, 0, hi.Z), p3, p2, new(0, 0, 1));
            }
            var group = new Model3DGroup(); builder.AddTo(group, Material(Color.FromRgb(231, 183, 62))); group.Freeze(); toolVisual.Content = group; toolKey = key;
        }
        var p = step.Position.Offset(step.WorkShift); toolVisual.Transform = new TranslateTransform3D(p.X - center.X, p.Y - center.Y, p.Z - center.Z);
    }

    static Model3DGroup MakeMarker()
    {
        var builder = new MeshBuilder(new());
        Point3D[] ring = [new(1, 0, 0), new(0, 1, 0), new(-1, 0, 0), new(0, -1, 0)];
        for (int i = 0; i < ring.Length; i++)
        {
            var a = ring[i]; var b = ring[(i + 1) % ring.Length];
            builder.Triangle(new(0, 0, 1), a, b, new(a.X + b.X, a.Y + b.Y, 1));
            builder.Triangle(new(0, 0, -1), b, a, new(a.X + b.X, a.Y + b.Y, -1));
        }
        var group = new Model3DGroup(); builder.AddTo(group, Material(Color.FromRgb(122, 240, 171))); group.Freeze(); return group;
    }

    static Color Opaque(Color c) => Color.FromRgb(c.R, c.G, c.B);
    static Material Material(Color color)
    {
        var brush = new SolidColorBrush(Opaque(color)); brush.Freeze(); var material = new DiffuseMaterial(brush); material.Freeze(); return material;
    }
    static Point3D P(Point3 p) => new(p.X, p.Y, p.Z);
    sealed class MeshBuilder(Point3 center)
    {
        readonly List<MeshGeometry3D> meshes = []; MeshGeometry3D mesh = new();
        Point3D Relative(Point3D p) => new(p.X - center.X, p.Y - center.Y, p.Z - center.Z);
        void Reserve() { if (mesh.Positions.Count < 16000) return; mesh.Freeze(); meshes.Add(mesh); mesh = new(); }
        public void Quad(Point3D a, Point3D b, Point3D c, Point3D d, Vector3D normal)
        {
            if (normal.LengthSquared < 1e-20) return; normal.Normalize();
            if (Vector3D.DotProduct(Vector3D.CrossProduct(b - a, c - a), normal) < 0) (b, d) = (d, b);
            Reserve(); int i = mesh.Positions.Count;
            foreach (var p in new[] { a, b, c, d }) { mesh.Positions.Add(Relative(p)); mesh.Normals.Add(normal); }
            foreach (int index in new[] { i, i + 1, i + 2, i, i + 2, i + 3 }) mesh.TriangleIndices.Add(index);
        }
        public void Triangle(Point3D a, Point3D b, Point3D c, Vector3D normal)
        {
            if (normal.LengthSquared < 1e-20) return; normal.Normalize(); if (Vector3D.DotProduct(Vector3D.CrossProduct(b - a, c - a), normal) < 0) (b, c) = (c, b);
            Reserve(); int i = mesh.Positions.Count; foreach (var p in new[] { a, b, c }) { mesh.Positions.Add(Relative(p)); mesh.Normals.Add(normal); }
            mesh.TriangleIndices.Add(i); mesh.TriangleIndices.Add(i + 1); mesh.TriangleIndices.Add(i + 2);
        }
        public void Rod(Point3D a, Point3D b, double radius, int sides)
        {
            var direction = b - a; if (direction.LengthSquared < 1e-20) return; direction.Normalize();
            var u = Vector3D.CrossProduct(direction, Math.Abs(direction.Z) < .8 ? new Vector3D(0, 0, 1) : new Vector3D(0, 1, 0)); u.Normalize();
            var v = Vector3D.CrossProduct(direction, u);
            for (int j = 0; j < sides; j++)
            {
                double aa = j * Math.PI * 2 / sides, bb = (j + 1) * Math.PI * 2 / sides;
                var p = (u * Math.Cos(aa) + v * Math.Sin(aa)) * radius; var q = (u * Math.Cos(bb) + v * Math.Sin(bb)) * radius;
                Quad(a + p, a + q, b + q, b + p, p + q);
            }
        }
        public void AddTo(Model3DGroup group, Material material)
        {
            if (mesh.Positions.Count > 0) { mesh.Freeze(); meshes.Add(mesh); mesh = new(); }
            foreach (var geometry in meshes) { var model = new GeometryModel3D(geometry, material); model.Freeze(); group.Children.Add(model); }
        }
    }
}
