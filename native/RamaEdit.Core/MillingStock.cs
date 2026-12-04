namespace RamaEdit.Core;

/// <summary>Per-document settings. Coordinates, cutter dimensions and stock dimensions are in mm.</summary>
public sealed class MillingSetup
{
    public StockDefinition Stock { get; set; } = new();
    public List<MillingTool> Tools { get; set; } = [];
    public bool ShowStock { get; set; }
    public Dictionary<string, Point3> WorkOffsets { get; set; } = new();

    public void Validate()
    {
        if (Stock is null || Tools is null || WorkOffsets is null) throw new ArgumentException("Configurazione di grezzo e utensili incompleta.");
        Stock.Validate();
        if (Tools.Count > 1000) throw new ArgumentException("La libreria può contenere al massimo 1.000 utensili.");
        var numbers = new HashSet<int>();
        foreach (var tool in Tools)
        {
            if (tool is null) throw new ArgumentException("La libreria contiene un utensile non valido.");
            tool.Validate();
            if (!numbers.Add(tool.Number)) throw new ArgumentException($"T{tool.Number}: numero utensile duplicato.");
        }
        foreach (var (name, offset) in WorkOffsets)
        {
            bool standard = name is "G54" or "G55" or "G56" or "G57" or "G58" or "G59";
            bool extended = name.StartsWith("G54.1 P", StringComparison.Ordinal)
                && int.TryParse(name.AsSpan(7), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int number)
                && number is >= 1 and <= 300 && name == "G54.1 P" + number.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!standard && !extended) throw new ArgumentException($"Origine {name}: usare G54–G59 oppure G54.1 P1–P300.");
            if (offset is null || !offset.Valid) throw new ArgumentException("Coordinate di un'origine pezzo non valide.");
        }
    }

    /// <summary>Detects tool numbers and descriptions, never invents their cutting diameter.</summary>
    public static List<MillingTool> DetectTools(string source) => ProgramTools.Tools(source, "mill").Tools
        .Select(t => new MillingTool { Number = t.Number, Name = t.Description, Diameter = 0 }).OrderBy(t => t.Number).ToList();

    public static StockDefinition SuggestStock(SimulationResult result)
    {
        var points = result.Segments.Where(s => !s.Rapid && s.MaterialRemovalKnown)
            .SelectMany(s => new[] { s.From.Offset(s.WorkShift), s.To.Offset(s.WorkShift) }).Where(p => p.Valid).ToArray();
        if (points.Length == 0) return new();
        double x0 = points.Min(p => p.X), x1 = points.Max(p => p.X), y0 = points.Min(p => p.Y), y1 = points.Max(p => p.Y);
        double z0 = points.Min(p => p.Z), z1 = points.Max(p => p.Z);
        double margin = Math.Clamp(Math.Max(x1 - x0, y1 - y0) * .05, 2, 20);
        double top = Math.Max(0, z1), bottom = Math.Min(z0 - 2, top - 10);
        var stock = new StockDefinition { MinX = x0 - margin, MinY = y0 - margin, MinZ = bottom,
            SizeX = Math.Max(10, x1 - x0 + margin * 2), SizeY = Math.Max(10, y1 - y0 + margin * 2), SizeZ = top - bottom };
        try { stock.Validate(); return stock; } catch (ArgumentException) { return new(); }
    }
}

public sealed class StockDefinition
{
    public double MinX { get; set; } = -50;
    public double MinY { get; set; } = -40;
    public double MinZ { get; set; } = -20;
    public double SizeX { get; set; } = 100;
    public double SizeY { get; set; } = 80;
    public double SizeZ { get; set; } = 20;
    public int Resolution { get; set; } = 100;
    public double MaxX => MinX + SizeX;
    public double MaxY => MinY + SizeY;
    public double MaxZ => MinZ + SizeZ;

    public void Validate()
    {
        if (!new Point3(MinX, MinY, MinZ).Valid || !new Point3(MaxX, MaxY, MaxZ).Valid
            || !double.IsFinite(SizeX) || !double.IsFinite(SizeY) || !double.IsFinite(SizeZ)
            || SizeX is <= 0 or > 100000 || SizeY is <= 0 or > 100000 || SizeZ is <= 0 or > 100000)
            throw new ArgumentException("Grezzo: inserire coordinate finite e dimensioni maggiori di zero, fino a 100.000 mm.");
        if (Resolution is < 32 or > 180) throw new ArgumentException("Risoluzione del grezzo: scegliere un valore tra 32 e 180.");
    }

    internal StockDefinition Copy() => new() { MinX = MinX, MinY = MinY, MinZ = MinZ, SizeX = SizeX, SizeY = SizeY, SizeZ = SizeZ, Resolution = Resolution };
}

public sealed class MillingTool
{
    public int Number { get; set; }
    public string Name { get; set; } = "";
    public double Diameter { get; set; } = 10;
    public double Length { get; set; } = 50;
    public string Kind { get; set; } = "flat";
    public double TipAngle { get; set; } = 118;

    public void Validate()
    {
        if (Number is < 0 or > 999999) throw new ArgumentException("Il numero utensile deve essere un intero tra 0 e 999999.");
        // Zero marks a detected T whose real diameter has not been supplied by the user.
        if (!double.IsFinite(Diameter) || Diameter is < 0 or > 10000) throw new ArgumentException($"T{Number}: diametro non valido (0 = da impostare).");
        if (!double.IsFinite(Length) || Length is <= 0 or > 100000) throw new ArgumentException($"T{Number}: lunghezza utensile non valida.");
        if (Kind is not ("flat" or "ball" or "drill")) throw new ArgumentException($"T{Number}: scegliere fresa piana, sferica oppure punta.");
        if (!double.IsFinite(TipAngle) || TipAngle is < 10 or > 170) throw new ArgumentException($"T{Number}: angolo punta tra 10° e 170°.");
        double endHeight = Kind == "ball" ? Diameter / 2 : Kind == "drill" ? Diameter / 2 / Math.Tan(TipAngle * Math.PI / 360) : 0;
        if (Length < endHeight) throw new ArgumentException($"T{Number}: lunghezza inferiore all'altezza della parte sferica o conica.");
    }

    internal MillingTool Copy() => new() { Number = Number, Name = Name, Diameter = Diameter, Length = Length, Kind = Kind, TipAngle = TipAngle };
}

/// <summary>An immutable, row-major height field sampled at cell centers; bottom means a through cut.</summary>
public sealed class StockSnapshot
{
    public StockDefinition Stock { get; }
    public int Columns { get; }
    public int Rows { get; }
    public double CellWidth => Stock.SizeX / Columns;
    public double CellDepth => Stock.SizeY / Rows;
    public IReadOnlyList<double> Heights { get; }
    public double RemovedVolume { get; }
    public int SegmentCount { get; }
    public bool Complete { get; }
    public IReadOnlyList<string> Warnings { get; }

    internal StockSnapshot(StockDefinition stock, int columns, int rows, double[] heights, int segmentCount, bool complete, List<string> warnings)
    {
        Stock = stock; Columns = columns; Rows = rows; Heights = Array.AsReadOnly(heights); SegmentCount = segmentCount; Complete = complete;
        Warnings = warnings.AsReadOnly(); RemovedVolume = heights.Sum(z => stock.MaxZ - z) * CellWidth * CellDepth;
    }
}

/// <summary>
/// Three-axis vertical stock removal, represented by one height per XY cell. It cannot represent undercuts,
/// a rotary setup, a holder or machine kinematics. Each call restarts from the stock so timeline rewinds are deterministic.
/// </summary>
public sealed class MillingStockSimulator
{
    const long CellBudget = 20_000_000;
    readonly StockDefinition stock;
    readonly Dictionary<int, MillingTool> tools;

    public MillingStockSimulator(MillingSetup setup)
    {
        setup.Validate(); stock = setup.Stock.Copy(); tools = setup.Tools.ToDictionary(t => t.Number, t => t.Copy());
    }

    public StockSnapshot Simulate(SimulationResult result, int segmentCount, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        double longest = Math.Max(stock.SizeX, stock.SizeY);
        int columns = Math.Clamp((int)Math.Ceiling(stock.Resolution * stock.SizeX / longest), 1, 180);
        int rows = Math.Clamp((int)Math.Ceiling(stock.Resolution * stock.SizeY / longest), 1, 180);
        double cellX = stock.SizeX / columns, cellY = stock.SizeY / rows;
        var heights = Enumerable.Repeat(stock.MaxZ, columns * rows).ToArray();
        var warnings = new List<string>(); var seen = new HashSet<string>();
        bool complete = result.Complete; int done = 0; long cells = 0;
        int requested = Math.Clamp(segmentCount, 0, result.Segments.Count);
        // A non-motion step between cuts (home, origin or auxiliary state) is a hard boundary.
        // Source-line adjacency below also preserves unrepresented intervening blocks such as M6.
        var boundaries = new HashSet<int>();
        for (int stepIndex = 0; stepIndex < result.Steps.Count; stepIndex++)
        {
            if ((stepIndex & 1023) == 0) token.ThrowIfCancellationRequested();
            var step = result.Steps[stepIndex];
            if (step.Kind != "motion") boundaries.Add(step.SegmentCount);
        }
        void Warn(string key, string text)
        {
            if (!seen.Add(key)) return;
            if (warnings.Count < 64) warnings.Add(text);
            else if (warnings.Count == 64) warnings.Add("Ulteriori segnalazioni omesse: verificare i dettagli del programma e la configurazione.");
        }
        if (!result.Complete) Warn("partial", "Il programma è interpretato solo in parte: il pezzo visualizzato non è il risultato finale completo.");
        if (result.OmittedMoves > 0) Warn("machine", "I tratti in coordinate macchina non definiti sono esclusi dal modello e dal controllo dei rapidi.");
        for (int i = 0; i < requested; i++)
        {
            token.ThrowIfCancellationRequested(); var s = result.Segments[i];
            int firstLine = s.Line, lastLine = s.Line;
            if (CanCoalesce(s))
            {
                int last = i;
                while (last + 1 < requested && !boundaries.Contains(last + 1)
                    && Continues(s, result.Segments[last], result.Segments[last + 1]))
                {
                    last++;
                    if ((last & 1023) == 0) token.ThrowIfCancellationRequested();
                }
                if (last > i) { s = s with { To = result.Segments[last].To }; lastLine = result.Segments[last].Line; i = last; }
            }
            string sourceLines = firstLine == lastLine ? $"riga {firstLine}" : $"righe {firstLine}–{lastLine}";
            if (!s.MaterialRemovalKnown)
            {
                complete = false;
                Warn("uncertain", "Asportazione incompleta: compensazione raggio o origine non risolta. I tratti incerti non modificano il grezzo e non vengono controllati per i rapidi.");
                done = i + 1; continue;
            }
            if (!tools.TryGetValue(s.ToolNumber, out var tool) || tool.Diameter <= 0)
            {
                complete = false;
                Warn("tool" + s.ToolNumber, $"T{s.ToolNumber}: impostare il diametro reale. I tratti di questo utensile non modificano il grezzo e non vengono controllati per i rapidi.");
                done = i + 1; continue;
            }
            Point3 a = s.From.Offset(s.WorkShift), b = s.To.Offset(s.WorkShift);
            if (!a.Valid || !b.Valid)
            {
                complete = false; Warn("coordinate", $"Coordinate fuori limite alla {sourceLines}: asportazione interrotta."); break;
            }
            double radius = tool.Diameter / 2;
            double minX = Math.Min(a.X, b.X) - radius, maxX = Math.Max(a.X, b.X) + radius;
            double minY = Math.Min(a.Y, b.Y) - radius, maxY = Math.Max(a.Y, b.Y) + radius;
            if (maxX < stock.MinX || minX > stock.MaxX || maxY < stock.MinY || minY > stock.MaxY || Math.Min(a.Z, b.Z) >= stock.MaxZ)
            { done = i + 1; continue; }
            // Clamp world bounds before converting to an index: far-away machine moves cannot expand the work loop.
            int x0 = Math.Clamp((int)Math.Floor((Math.Max(stock.MinX, minX) - stock.MinX) / cellX), 0, columns - 1);
            int x1 = Math.Clamp((int)Math.Floor((Math.Min(stock.MaxX, maxX) - stock.MinX) / cellX), 0, columns - 1);
            int y0 = Math.Clamp((int)Math.Floor((Math.Max(stock.MinY, minY) - stock.MinY) / cellY), 0, rows - 1);
            int y1 = Math.Clamp((int)Math.Floor((Math.Min(stock.MaxY, maxY) - stock.MinY) / cellY), 0, rows - 1);
            long work = (long)(x1 - x0 + 1) * (y1 - y0 + 1);
            if (work > CellBudget - cells)
            {
                complete = false; Warn("budget", $"Asportazione parziale: limite di calcolo raggiunto prima della {sourceLines}. Ridurre la risoluzione del grezzo o la lunghezza del programma."); break;
            }
            cells += work;
            bool intersects = false, buried = false;
            for (int y = y0; y <= y1; y++)
            {
                token.ThrowIfCancellationRequested(); double py = stock.MinY + (y + .5) * cellY;
                for (int x = x0; x <= x1; x++)
                {
                    int index = y * columns + x; double current = heights[index];
                    if (current <= stock.MinZ) continue;
                    double px = stock.MinX + (x + .5) * cellX;
                    if (!Surface(a, b, px, py, radius, tool, out double low, out double high) || low >= current - 1e-9 || high <= stock.MinZ) continue;
                    intersects = true;
                    if (s.Rapid) continue;
                    if (high < current - 1e-8) { buried = true; continue; }
                    heights[index] = Math.Max(stock.MinZ, Math.Min(current, low));
                }
            }
            if (s.Rapid && intersects) Warn("rapid" + s.Line, $"Riga {s.Line}: il rapido T{s.ToolNumber} attraversa il materiale residuo campionato. Verificare quota e percorso.");
            if (!s.Rapid && intersects && stock.MaxZ - Math.Min(a.Z, b.Z) > tool.Length + 1e-8)
                Warn("length" + s.ToolNumber, $"T{s.ToolNumber}, {sourceLines}: profondità sotto la faccia superiore maggiore della lunghezza utensile impostata. Portautensile e collisioni macchina non verificati.");
            if (buried)
            {
                complete = false;
                Warn("buried", $"Asportazione incompleta alla {sourceLines}: passaggio sotto materiale non raggiunto dalla lunghezza utensile. La griglia di altezze non rappresenta cavità chiuse o sottosquadri.");
            }
            done = i + 1;
        }
        if (tools.Values.Any(t => t.Diameter > 0 && t.Diameter < Math.Max(cellX, cellY) * 2))
            Warn("resolution", "La griglia è grossolana rispetto a un utensile: fori e dettagli piccoli possono non essere visibili. Aumentare la risoluzione o ridurre l'area del grezzo.");
        return new(stock.Copy(), columns, rows, heights, done, complete, warnings);
    }

    static bool CanCoalesce(Segment s) => !s.Rapid && s.Motion == 1 && s.MaterialRemovalKnown && s.Action is null && s.From.Valid && s.To.Valid;

    static bool Continues(Segment first, Segment previous, Segment next)
    {
        if (!CanCoalesce(next) || next.ToolNumber != first.ToolNumber || next.Origin != first.Origin || next.WorkShift != first.WorkShift
            || next.From != previous.To || next.Line != previous.Line + 1) return false;
        double dx = first.To.X - first.From.X, dy = first.To.Y - first.From.Y, dz = first.To.Z - first.From.Z;
        double length2 = dx * dx + dy * dy + dz * dz;
        if (length2 < 1e-20) return false;
        double nx = next.To.X - next.From.X, ny = next.To.Y - next.From.Y, nz = next.To.Z - next.From.Z;
        if (dx * nx + dy * ny + dz * nz <= 0) return false;
        double ux = next.To.X - first.From.X, uy = next.To.Y - first.From.Y, uz = next.To.Z - first.From.Z;
        double cx = dy * uz - dz * uy, cy = dz * ux - dx * uz, cz = dx * uy - dy * ux;
        // Absolute distance from the original 3D line, not merely a small angle between short blocks.
        // This rejects accumulated curvature and CAM rounding while tolerating sub-nanometre FP noise.
        return cx * cx + cy * cy + cz * cz <= length2 * 1e-18;
    }

    // Minimum of the continuous cutter envelope at one XY sample. The interval is the swept disk,
    // not discrete path samples, so long/diagonal segments cannot leave gaps between samples.
    static bool Surface(Point3 a, Point3 b, double x, double y, double radius, MillingTool tool, out double low, out double high)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, dz = b.Z - a.Z;
        double qx = x - a.X, qy = y - a.Y, length2 = dx * dx + dy * dy, radius2 = radius * radius;
        double lo = 0, hi = 1, center = 0, perpendicular2 = qx * qx + qy * qy;
        low = high = 0;
        if (length2 < 1e-20)
        {
            if (perpendicular2 > radius2) return false;
        }
        else
        {
            double dot = qx * dx + qy * dy; center = dot / length2;
            perpendicular2 = Math.Max(0, perpendicular2 - dot * dot / length2);
            if (perpendicular2 > radius2) return false;
            double half = Math.Sqrt(Math.Max(0, radius2 - perpendicular2) / length2);
            lo = Math.Max(0, center - half); hi = Math.Min(1, center + half);
            if (lo > hi) return false;
        }
        high = Math.Max(a.Z + dz * lo, a.Z + dz * hi) + tool.Length;
        if (tool.Kind == "flat") { low = Math.Min(a.Z + dz * lo, a.Z + dz * hi); return true; }
        double tangent = Math.Tan(tool.TipAngle * Math.PI / 360);
        double At(double t)
        {
            double offset = length2 * (t - center) * (t - center);
            double distance2 = length2 < 1e-20 ? perpendicular2 : perpendicular2 + offset;
            double end = tool.Kind == "ball" ? radius - Math.Sqrt(Math.Max(0, radius2 - distance2)) : Math.Sqrt(Math.Max(0, distance2)) / tangent;
            return a.Z + dz * t + end;
        }
        low = Math.Min(At(lo), At(hi));
        if (length2 >= 1e-20)
        {
            double critical;
            if (tool.Kind == "ball")
                critical = center - dz * Math.Sqrt(Math.Max(0, radius2 - perpendicular2)) / Math.Sqrt(length2 * (length2 + dz * dz));
            else
            {
                double slope2 = dz * dz * tangent * tangent;
                critical = slope2 < length2 ? center - dz * tangent * Math.Sqrt(perpendicular2) / Math.Sqrt(length2 * (length2 - slope2)) : lo;
            }
            low = Math.Min(low, At(Math.Clamp(critical, lo, hi)));
        }
        return true;
    }
}
