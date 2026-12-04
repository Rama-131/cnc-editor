using System.Globalization;
using System.Text.RegularExpressions;

namespace RamaEdit.Core;

/// <summary>Bounded ISO three-axis interpreter. Machine-reference travel is deliberately not invented.</summary>
public static class MillingSimulator
{
    const int MaxSegments = 500_000, MaxBlocks = 2_000_000;
    static readonly HashSet<double> SupportedG = [0, 1, 2, 3, 4, 9, 10, 17, 18, 19, 20, 21, 27, 28, 30, 40, 41, 42, 43, 44, 49, 52, 53, 54, 54.1, 55, 56, 57, 58, 59, 61, 64, 73, 74, 80, 81, 82, 83, 84, 85, 86, 89, 90, 90.1, 91, 91.1, 92, 94, 95, 98, 99];
    static readonly HashSet<double> SupportedM = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 13, 14, 19, 30, 98, 99];
    sealed class CallFrame(int start, int returnTo, int remaining) { public int Start = start, ReturnTo = returnTo, Remaining = remaining; }
    sealed class DrillCycle { public int Code; public double? R, Depth; public double Q, P, Initial; }

    public static SimulationResult Simulate(string source, MillingSetup? setup = null, CancellationToken cancellationToken = default)
    {
        var result = new SimulationResult();
        var position = new Point3(); Point3 local = new(), coordinateShift = new(); Point3? workShift = null;
        string? origin = null; bool absolute = true, absoluteCenter = false, hasPosition = false, originKnown = true, returnInitial = true, recoveringCompensation = false, horizontalDrilling = false, ended = false;
        double unit = 1, feed = 0; int plane = 17, motion = 0, pendingTool = 0, activeTool = 0, compensation = 40, diameterOffset = 0;
        var unknown = new HashSet<int>(); var calls = new Stack<CallFrame>(); DrillCycle? cycle = null;
        var offsets = new Dictionary<string, Point3>(setup?.WorkOffsets ?? [], StringComparer.OrdinalIgnoreCase);
        var lines = ProgramTools.VisibleCode(source.Replace("\r\n", "\n").Replace('\r', '\n')).Split('\n');
        var programs = new Dictionary<int, int>(); var duplicatePrograms = new HashSet<int>();
        for (int i = 0; i < lines.Length; i++)
        {
            if ((i & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
            var label = Regex.Match(lines[i].Trim(), @"^(?:O|:)\s*(\d+)\s*$", RegexOptions.IgnoreCase);
            if (label.Success && int.TryParse(label.Groups[1].Value, out int number) && !programs.TryAdd(number, i)) duplicatePrograms.Add(number);
        }
        void Fail(int line, string message) => result.Issues.Add(new(line, message));
        void State(string kind, int line, string? action = null) => result.Steps.Add(new(kind, line, origin, workShift, null, position, result.Segments.Count, action) { PositionKnown = unknown.Count == 0, ToolNumber = activeTool });
        void Add(Point3 target, bool rapid, int line, string? action = null, int moveMotion = 1)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!target.Valid || result.Segments.Count >= MaxSegments) throw new CycleException(line, "coordinate fuori limite o limite di 500.000 segmenti raggiunto.", "Fresatrice");
            result.Distance += position.Distance(target);
            result.Segments.Add(new(position, target, rapid, line, origin, workShift) { Motion = rapid ? 0 : moveMotion, Action = action, ToolNumber = activeTool, MaterialRemovalKnown = originKnown && compensation == 40 && !recoveringCompensation && !horizontalDrilling });
            position = target; hasPosition = true; State("motion", line, action);
        }
        Point3 EffectiveShift(string? name) => (name is not null && offsets.TryGetValue(name, out var off) ? off : new Point3()).Offset(local).Offset(coordinateShift);
        int blocks = 0, firstHeader = -1;
        for (int index = 0; index < lines.Length && !ended; index++)
        {
            cancellationToken.ThrowIfCancellationRequested(); int line = index + 1;
            try
            {
                if (++blocks > MaxBlocks) throw new CycleException(line, "limite di esecuzione dei blocchi raggiunto: controllare richiami e ripetizioni.", "Fresatrice");
                string text = lines[index].Trim().ToUpperInvariant();
                if (text.Length == 0 || text == "%") continue;
                if (Regex.IsMatch(text, @"^(?:O|:)\s*\d+\s*$"))
                {
                    if (calls.Count == 0) { if (firstHeader >= 0 && firstHeader != index) break; firstHeader = index; }
                    continue;
                }
                if (Regex.IsMatch(text, @"[#\[\]]|\b(IF|WHILE|GOTO)\b")) { Fail(line, "Macro o espressioni non simulate. Anteprima interrotta."); break; }
                if (text.StartsWith('/')) { Fail(line, "Blocco opzionale: esito dipendente dalla macchina. Anteprima interrotta."); break; }
                if (!GCode.Syntax(text)) { Fail(line, "Sintassi non supportata. Anteprima interrotta."); break; }
                var (gs, ms, words, _) = GCode.Parse(text);
                ended = ms.Any(m => m is 2 or 30); horizontalDrilling = false;
                bool Has(string keys) => keys.Split(',').Any(words.ContainsKey);
                bool Only(string keys) => words.Keys.All(keys.Split(',').Contains);
                double Value(string key, double fallback = 0) => words.GetValueOrDefault(key, fallback);
                var addresses = GCode.WordRegex().Matches(text).Where(w => w.Groups[1].Value.ToUpperInvariant() is not ("G" or "M")).Select(w => w.Groups[1].Value.ToUpperInvariant()).ToArray();
                if (addresses.Distinct().Count() != addresses.Length) { Fail(line, "Indirizzo duplicato nello stesso blocco."); break; }
                if (words.Values.Any(v => !double.IsFinite(v)) || gs.Any(v => !double.IsFinite(v)) || ms.Any(v => !double.IsFinite(v))) { Fail(line, "Valore numerico non finito."); break; }
                double? badG = gs.Where(g => !SupportedG.Contains(g)).Cast<double?>().FirstOrDefault();
                if (badG is not null) { Fail(line, $"G{badG}: funzione non ancora simulata. Anteprima interrotta; nessun movimento successivo inventato."); break; }
                double? badM = ms.Where(m => !SupportedM.Contains(m)).Cast<double?>().FirstOrDefault();
                if (badM is not null) { Fail(line, $"M{badM}: funzione macchina non configurata. Anteprima interrotta."); break; }
                if (!Only("N,O,X,Y,Z,I,J,K,R,F,S,T,P,Q,L,H,D")) { Fail(line, "Indirizzo/asse non simulato nella fresatrice a 3 assi. Anteprima interrotta."); break; }
                double[][] groups = [[0, 1, 2, 3, 73, 74, 81, 82, 83, 84, 85, 86, 89], [17, 18, 19], [20, 21], [40, 41, 42], [43, 44, 49], [90, 91], [90.1, 91.1], [94, 95], [98, 99], [27, 28, 30, 53], [54, 54.1, 55, 56, 57, 58, 59]];
                if (groups.Any(group => gs.Count(group.Contains) > 1)) { Fail(line, "Codici G incompatibili nello stesso gruppo modale."); break; }
                if (cycle is not null && gs.Any(g => g is 17 or 18 or 19 && g != plane)) { Fail(line, "Annullare il ciclo con G80 prima di cambiare piano di foratura."); break; }
                foreach (double g in gs)
                {
                    if (g == 20) unit = 25.4; if (g == 21) unit = 1;
                    if (g == 90) absolute = true; if (g == 91) absolute = false;
                    if (g == 90.1) absoluteCenter = true; if (g == 91.1) absoluteCenter = false;
                    if (g is 17 or 18 or 19) plane = (int)g;
                    if (g == 98) returnInitial = true; if (g == 99) returnInitial = false;
                    if (g is 0 or 1 or 2 or 3) { motion = (int)g; cycle = null; }
                    if (g == 80) { cycle = null; if (!gs.Any(h => h is 0 or 1 or 2 or 3)) motion = -1; }
                }
                if (Has("F")) { feed = Value("F"); if (feed < 0) { Fail(line, "Avanzamento F negativo."); break; } }
                if (Has("T"))
                {
                    if (Value("T") < 0 || Value("T") > 99999 || Value("T") != Math.Truncate(Value("T"))) { Fail(line, "Numero utensile T non valido."); break; }
                    pendingTool = (int)Value("T");
                }
                if (ms.Contains(6)) activeTool = pendingTool;
                if (ms.Any(m => m is 0 or 1)) result.Notes.Add("M0/M1: arresto programma riconosciuto; la riproduzione geometrica prosegue dopo la sosta.");
                if (ms.Any(m => m is 10 or 11 or 13 or 14 or 19)) result.Notes.Add("Funzioni M ausiliarie registrate; organi macchina, staffaggi e mandrino non sono modellati.");
                if (gs.Any(g => g is 43 or 44))
                {
                    if (!Has("H") || Value("H") < 0 || Value("H") != Math.Truncate(Value("H"))) { Fail(line, "G43/G44: specificare il correttore H numerico non negativo."); break; }
                    result.Notes.Add("G43/G44 H: percorso della punta utensile nelle quote programmate; tabella correttori e corse reali del mandrino non verificate.");
                }
                if (Has("D"))
                {
                    if (Value("D") < 0 || Value("D") > 99999 || Value("D") != Math.Truncate(Value("D"))) { Fail(line, "Correttore raggio D non valido."); break; }
                    diameterOffset = (int)Value("D");
                }
                if (gs.Any(g => g is 41 or 42))
                {
                    if (diameterOffset == 0) { Fail(line, "G41/G42: specificare D. La compensazione raggio reale richiede la tabella correttori del controllo."); break; }
                    compensation = (int)gs.First(g => g is 41 or 42);
                    result.Notes.Add("G41/G42: mostrato solo il profilo nominale. Asportazione sospesa durante la compensazione raggio non calcolata.");
                }
                if (gs.Contains(40)) { if (compensation != 40) recoveringCompensation = true; compensation = 40; }
                if (gs.Contains(10))
                {
                    if (!Only("N,L,P,X,Y,Z") || gs.Any(g => g is not (10 or 90 or 91)) || Value("L") != 2 || Value("P") < 1 || Value("P") > 6 || Value("P") != Math.Truncate(Value("P")) || !Has("X,Y,Z")) { Fail(line, "G10 fresatrice: supportato L2 P1–P6 X/Y/Z per origini G54–G59; altri formati richiedono il controllo specifico."); break; }
                    string key = "G" + ((int)Value("P") + 53); Point3 next = offsets.GetValueOrDefault(key, new Point3());
                    foreach (var (axis, number) in new[] { ("X", 0), ("Y", 1), ("Z", 2) }) if (Has(axis)) next = next.With(number, (absolute ? 0 : next[number]) + Value(axis) * unit);
                    if (!next.Valid) { Fail(line, "Origine G10 fuori limite."); break; }
                    if (origin == key) { var old = EffectiveShift(origin); offsets[key] = next; workShift = EffectiveShift(origin); if (hasPosition) position = new(position.X + old.X - workShift.X, position.Y + old.Y - workShift.Y, position.Z + old.Z - workShift.Z); originKnown = true; }
                    else offsets[key] = next;
                    State("origin", line, "G10 L2 · impostazione origine"); continue;
                }
                if (gs.Any(g => g is >= 54 and <= 59))
                {
                    string next = gs.Contains(54.1) ? "G54.1 P" + Value("P").ToString(CultureInfo.InvariantCulture) : "G" + gs.First(g => g is >= 54 and <= 59).ToString(CultureInfo.InvariantCulture);
                    if (gs.Contains(54.1) && (!Has("P") || Value("P") < 1 || Value("P") > 300 || Value("P") != Math.Truncate(Value("P")))) { Fail(line, "G54.1: P deve selezionare un'origine tra 1 e 300."); break; }
                    if (next != origin)
                    {
                        if (offsets.ContainsKey(next) && (origin is null || offsets.ContainsKey(origin)))
                        {
                            var old = EffectiveShift(origin); var ns = EffectiveShift(next);
                            if (hasPosition) position = new(position.X + old.X - ns.X, position.Y + old.Y - ns.Y, position.Z + old.Z - ns.Z);
                            workShift = ns; originKnown = true;
                        }
                        else if (offsets.ContainsKey(next))
                        {
                            workShift = EffectiveShift(next); originKnown = true; position = new(); hasPosition = false;
                            unknown.UnionWith([0, 1, 2]);
                            result.Notes.Add("Passaggio da origine sconosciuta a origine configurata: attese quote assolute X/Y/Z prima di riprendere la geometria.");
                        }
                        else
                        {
                            if (origin is not null) { originKnown = false; result.Notes.Add("Cambio tra origini non configurate: percorsi mostrati nelle coordinate locali; asportazione sospesa finché l'origine non è definita nelle impostazioni."); }
                            position = new(); hasPosition = false; workShift = EffectiveShift(next);
                        }
                        origin = next; cycle = null;
                    }
                    State("origin", line);
                }
                if (gs.Contains(52) || gs.Contains(92))
                {
                    if (!Has("X,Y,Z") || !Only("N,X,Y,Z") || unknown.Count > 0 || gs.Count != 1) { Fail(line, "G52/G92: richieste quote X/Y/Z e posizione nota in un blocco separato."); break; }
                    var old = EffectiveShift(origin);
                    if (gs.Contains(52))
                    {
                        foreach (var (axis, number) in new[] { ("X", 0), ("Y", 1), ("Z", 2) }) if (Has(axis)) local = local.With(number, Value(axis) * unit);
                    }
                    else
                    {
                        foreach (var (axis, number) in new[] { ("X", 0), ("Y", 1), ("Z", 2) }) if (Has(axis)) coordinateShift = coordinateShift.With(number, coordinateShift[number] + position[number] - Value(axis) * unit);
                    }
                    workShift = EffectiveShift(origin); position = new(position.X + old.X - workShift.X, position.Y + old.Y - workShift.Y, position.Z + old.Z - workShift.Z);
                    if (!position.Valid || !workShift.Valid) { Fail(line, "Traslazione origine fuori limite."); break; }
                    State("origin", line, gs.Contains(52) ? "G52 · origine locale" : "G92 · impostazione coordinate"); continue;
                }
                if (gs.Any(g => g is 27 or 28 or 30 or 53))
                {
                    int reference = (int)gs.First(g => g is 27 or 28 or 30 or 53);
                    if (cycle is not null || !Only("N,X,Y,Z,P") || reference == 53 && !absolute || Has("P") && (reference != 30 || Value("P") is < 2 or > 4 || Value("P") != Math.Truncate(Value("P")))) { Fail(line, "Formato del ritorno a riferimento/coordinate macchina non supportato."); break; }
                    var referenceAxes = Enumerable.Range(0, 3).Where(a => Has(new[] { "X", "Y", "Z" }[a])).ToArray();
                    if (referenceAxes.Length == 0 && reference == 53) { Fail(line, "G53: specificare gli assi macchina."); break; }
                    if (referenceAxes.Length == 0) referenceAxes = [0, 1, 2];
                    if (reference != 53 && unknown.Count == 0)
                    {
                        var intermediate = position;
                        foreach (int axis in referenceAxes) if (Has(new[] { "X", "Y", "Z" }[axis])) intermediate = intermediate.With(axis, (absolute ? 0 : position[axis]) + Value(new[] { "X", "Y", "Z" }[axis]) * unit);
                        if (intermediate.Distance(position) > 1e-8) Add(intermediate, true, line, $"G{reference} · punto intermedio");
                    }
                    if (reference == 27) { result.Notes.Add("G27: punto intermedio rappresentato; verifica fisica del riferimento macchina non eseguita."); State("auxiliary", line, "G27 · verifica riferimento"); continue; }
                    foreach (int axis in referenceAxes) unknown.Add(axis);
                    cycle = null; result.OmittedMoves++; result.Notes.Add($"G{reference}: tratto nelle coordinate macchina omesso. La geometria riprende dopo quote assolute degli assi interessati; lo zero macchina non è lo zero del pezzo.");
                    State("reference", line, $"G{reference} · ritorno macchina non rappresentato"); continue;
                }
                if (ms.Contains(98))
                {
                    if (gs.Count > 0 || ms.Count != 1 || !Only("N,P,L") || !Has("P") || Value("P") != Math.Truncate(Value("P")) || Value("P") < 1 || Value("P") > 99999999 || Value("L", 1) != Math.Truncate(Value("L", 1)) || Value("L", 1) is < 1 or > 10000) { Fail(line, "M98: usare P numero del sottoprogramma locale e L ripetizioni positive in un blocco separato."); break; }
                    int number = (int)Value("P");
                    if (!programs.TryGetValue(number, out int start) || duplicatePrograms.Contains(number)) { Fail(line, $"M98 P{number}: sottoprogramma locale assente o numero O duplicato. Caricare il file completo."); break; }
                    if (calls.Count >= 16) { Fail(line, "M98: annidamento massimo di 16 richiami raggiunto (possibile ricorsione)."); break; }
                    calls.Push(new(start, index, (int)Value("L", 1))); index = start; continue;
                }
                if (ms.Contains(99))
                {
                    if (gs.Count > 0 || ms.Count != 1 || !Only("N")) { Fail(line, "M99: ritorni con salto P o movimento nello stesso blocco non supportati."); break; }
                    if (calls.Count == 0) { result.Notes.Add("M99 nel programma principale: anteprima di una sola esecuzione, ripetizione continua non applicata."); break; }
                    var frame = calls.Peek(); if (--frame.Remaining > 0) index = frame.Start; else { calls.Pop(); index = frame.ReturnTo; } continue;
                }
                if (gs.Contains(4)) { if (Has("X,Y,Z") && !Only("N,X,P")) { Fail(line, "G4: parametri di sosta non supportati."); break; } continue; }
                var cycleCode = gs.FirstOrDefault(g => g is 73 or 74 or 81 or 82 or 83 or 84 or 85 or 86 or 89);
                if (cycleCode > 0)
                {
                    cycle ??= new DrillCycle { Initial = position[plane == 17 ? 2 : plane == 18 ? 1 : 0] };
                    cycle.Code = (int)cycleCode;
                }
                if (cycle is not null)
                {
                    horizontalDrilling = plane != 17;
                    if (horizontalDrilling) result.Notes.Add("Ciclo nel piano G18/G19: percorso rappresentato, asportazione sospesa perché il modello del grezzo usa un utensile verticale lungo Z.");
                    int drillAxis = plane == 17 ? 2 : plane == 18 ? 1 : 0; string depthAxis = new[] { "X", "Y", "Z" }[drillAxis];
                    if (unknown.Count > 0) { Fail(line, "Ciclo di foratura: posizione sconosciuta dopo ritorno macchina. Programmare prima G90 G0 con quote assolute degli assi interessati."); break; }
                    if (Has("R")) cycle.R = absolute ? Value("R") * unit : cycle.Initial + Value("R") * unit;
                    if (Has(depthAxis)) cycle.Depth = absolute ? Value(depthAxis) * unit : (cycle.R ?? cycle.Initial) + Value(depthAxis) * unit;
                    if (Has("Q")) cycle.Q = Value("Q") * unit; if (Has("P")) cycle.P = Value("P");
                    if (cycle.R is null || cycle.Depth is null || !(cycle.Depth < cycle.R) || Math.Abs(cycle.R.Value) > 1e6 || Math.Abs(cycle.Depth.Value) > 1e6 || !double.IsFinite(cycle.Q) || cycle.Q < 0 || cycle.P < 0 || feed <= 0 || !Only("N,X,Y,Z,R,Q,P,L,F,S,T,H,D")) { Fail(line, "Ciclo di foratura: servono piano R, fondo inferiore a R e avanzamento F positivo; parametri non validi o mancanti."); break; }
                    if (cycle.Code is 73 or 83 && cycle.Q <= 0) { Fail(line, $"G{cycle.Code}: specificare una profondità Q positiva."); break; }
                    if (Has("I,J,K")) { Fail(line, "Ciclo di foratura: formato I/J/K non configurato, usare Q costante."); break; }
                    int repeats = (int)Value("L", 1);
                    if (Value("L", 1) != repeats || repeats is < 0 or > 10000) { Fail(line, "Ciclo di foratura: L deve essere un intero da 0 a 10.000."); break; }
                    bool trigger = cycleCode > 0 || Has("X,Y,Z");
                    if (trigger)
                    {
                        if (cycle.Code == 73) result.Notes.Add("G73: ritrazione rompitruciolo convenzionale di 1 mm; l'impostazione specifica del controllo non è disponibile.");
                        if (cycle.Code is 74 or 84) result.Notes.Add("Maschiatura: traiettoria geometrica in entrata/uscita; sincronizzazione mandrino, passo e orientamento non verificati.");
                        for (int repeat = 0; repeat < repeats; repeat++)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            double retract = returnInitial ? Math.Max(cycle.Initial, cycle.R.Value) : cycle.R.Value;
                            if (position[drillAxis] < cycle.R.Value) Add(position.With(drillAxis, cycle.R.Value), true, line, $"G{cycle.Code} · risalita a R");
                            var hole = position;
                            for (int axis = 0; axis < 3; axis++) if (axis != drillAxis && Has(new[] { "X", "Y", "Z" }[axis])) hole = hole.With(axis, (absolute ? 0 : position[axis]) + Value(new[] { "X", "Y", "Z" }[axis]) * unit);
                            if (hole.Distance(position) > 1e-10) Add(hole, true, line, $"G{cycle.Code} · posizione foro");
                            if (Math.Abs(position[drillAxis] - cycle.R.Value) > 1e-10) Add(position.With(drillAxis, cycle.R.Value), true, line, $"G{cycle.Code} · piano R");
                            if (cycle.Code is 73 or 83)
                            {
                                double peckCount = Math.Ceiling((cycle.R.Value - cycle.Depth.Value) / cycle.Q);
                                if (!double.IsFinite(peckCount) || peckCount > 10000) throw new CycleException(line, "oltre 10.000 affondi nel singolo foro.", $"G{cycle.Code}");
                                int pecks = (int)peckCount;
                                for (int peck = 1; peck <= pecks; peck++)
                                {
                                    double bottom = Math.Max(cycle.Depth.Value, cycle.R.Value - peck * cycle.Q);
                                    Add(position.With(drillAxis, bottom), false, line, $"G{cycle.Code} · affondo {peck}");
                                    if (peck < pecks)
                                    {
                                        double lift = cycle.Code == 83 ? cycle.R.Value : Math.Min(cycle.R.Value, bottom + Math.Min(1, cycle.Q));
                                        Add(position.With(drillAxis, lift), true, line, $"G{cycle.Code} · scarico truciolo");
                                        if (cycle.Code == 83 && lift > bottom + Math.Min(1, cycle.Q)) Add(position.With(drillAxis, bottom + Math.Min(1, cycle.Q)), true, line, "G83 · riavvicinamento");
                                    }
                                }
                            }
                            else Add(position.With(drillAxis, cycle.Depth.Value), false, line, $"G{cycle.Code} · lavorazione foro");
                            bool feedOut = cycle.Code is 74 or 84 or 85 or 89;
                            Add(position.With(drillAxis, cycle.R.Value), !feedOut, line, $"G{cycle.Code} · uscita foro");
                            if (retract > cycle.R.Value) Add(position.With(drillAxis, retract), true, line, "G98 · piano iniziale");
                        }
                    }
                    if (ms.Any(m => m is 2 or 30)) break;
                    continue;
                }
                if (Has("Q,L") || Has("P") && !gs.Contains(54.1)) { Fail(line, "P/Q/L fuori da un ciclo: formato di movimento non configurato."); break; }
                if (motion < 2 && Has("I,J,K,R")) { Fail(line, "I/J/K/R su un tratto lineare: raccordi o estensioni del controllo non configurati."); break; }
                bool hasAxis = Has("X,Y,Z"), hasArc = motion is 2 or 3 && Has("I,J,K,R");
                if (hasAxis && motion < 0) { Fail(line, "Manca un comando di movimento dopo G80."); break; }
                if (!hasAxis && !hasArc) { if (ms.Any(m => m is 2 or 30)) break; continue; }
                var target = position;
                for (int axis = 0; axis < 3; axis++) if (Has(new[] { "X", "Y", "Z" }[axis])) target = target.With(axis, (absolute ? 0 : position[axis]) + Value(new[] { "X", "Y", "Z" }[axis]) * unit);
                if (!target.Valid) { Fail(line, "Coordinata non valida."); break; }
                if (unknown.Count > 0)
                {
                    if (motion != 0) { Fail(line, "Movimento a lavoro da posizione macchina sconosciuta: programmare prima G90 G0 con quote assolute degli assi interessati."); break; }
                    foreach (int axis in unknown.ToArray()) if (absolute && Has(new[] { "X", "Y", "Z" }[axis])) unknown.Remove(axis);
                    position = target; hasPosition = true; result.OmittedMoves++; State("reference", line, unknown.Count == 0 ? "Posizione pezzo riacquisita" : "In attesa di quote assolute");
                    if (ms.Any(m => m is 2 or 30)) break;
                    continue;
                }
                if (motion < 2) Add(target, motion == 0, line);
                else
                {
                    var (a, b, c, ia, ib) = plane == 17 ? (0, 1, 2, "I", "J") : plane == 18 ? (2, 0, 1, "K", "I") : (1, 2, 0, "J", "K");
                    double sx = position[a], sy = position[b], ex = target[a], ey = target[b], cx, cy;
                    if (Has("R"))
                    {
                        if (Has("I,J,K")) { Fail(line, "Arco: usare il centro I/J/K oppure il raggio R, non entrambi."); break; }
                        double radius = Math.Abs(Value("R") * unit), dx = ex - sx, dy = ey - sy, chord = Math.Sqrt(dx * dx + dy * dy);
                        if (chord == 0 || chord > 2 * radius + 1e-6) { Fail(line, "Arco R impossibile: raggio insufficiente o cerchio completo senza centro."); break; }
                        double height = Math.Sqrt(Math.Max(0, radius * radius - chord * chord / 4)), side = (motion == 3 ? 1 : -1) * (Value("R") < 0 ? -1 : 1);
                        cx = (sx + ex) / 2 - side * dy / chord * height; cy = (sy + ey) / 2 + side * dx / chord * height;
                    }
                    else
                    {
                        if (!Has(ia + "," + ib)) { Fail(line, $"Arco privo di centro {ia}/{ib} o raggio R."); break; }
                        if (absoluteCenter && (!Has(ia) || !Has(ib))) { Fail(line, $"G90.1: specificare entrambe le coordinate del centro {ia}/{ib}."); break; }
                        cx = (absoluteCenter ? 0 : sx) + Value(ia, absoluteCenter ? sx / unit : 0) * unit;
                        cy = (absoluteCenter ? 0 : sy) + Value(ib, absoluteCenter ? sy / unit : 0) * unit;
                    }
                    double radiusStart = Math.Sqrt(Math.Pow(sx - cx, 2) + Math.Pow(sy - cy, 2)), radiusEnd = Math.Sqrt(Math.Pow(ex - cx, 2) + Math.Pow(ey - cy, 2));
                    if (!double.IsFinite(radiusStart) || !double.IsFinite(radiusEnd) || radiusStart > 1e6 || radiusStart < 1e-8 || Math.Abs(radiusStart - radiusEnd) > Math.Max(.01, radiusStart * .001)) { Fail(line, "Centro e punto finale dell'arco non coerenti."); break; }
                    double angle = Math.Atan2(sy - cy, sx - cx), sweep = Math.Atan2(ey - cy, ex - cx) - angle;
                    if (motion == 3 && sweep <= 1e-10) sweep += Math.PI * 2; if (motion == 2 && sweep >= -1e-10) sweep -= Math.PI * 2;
                    int count = Math.Min(2048, Math.Max(8, (int)Math.Ceiling(Math.Abs(sweep) * Math.Max(radiusStart, 1) / .5))); var basis = position;
                    for (int j = 1; j <= count; j++) { double t = (double)j / count; var point = basis.With(a, cx + radiusStart * Math.Cos(angle + sweep * t)).With(b, cy + radiusStart * Math.Sin(angle + sweep * t)).With(c, basis[c] + (target[c] - basis[c]) * t); Add(j == count ? target : point, false, line, moveMotion: motion); }
                }
                recoveringCompensation = false;
                if (ms.Any(m => m is 2 or 30)) break;
            }
            catch (CycleException error) { Fail(error.Line, error.Message); break; }
        }
        if (calls.Count > 0 && result.Issues.Count == 0) Fail(lines.Length, "Sottoprogramma senza M99 di ritorno.");
        return result;
    }
}
