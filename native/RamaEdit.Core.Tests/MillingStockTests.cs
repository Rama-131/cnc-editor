using RamaEdit.Core;

internal static class MillingStockTests
{
    public static void Run(Action<bool, string> check)
    {
        void Near(double actual, double expected, string message) => check(Math.Abs(actual - expected) < 1e-7, message + $" ({actual} / {expected})");
        MillingSetup Setup(string kind = "flat", double diameter = 4) => new()
        {
            ShowStock = true,
            Stock = new() { MinX = 0, MinY = 0, MinZ = -10, SizeX = 20, SizeY = 20, SizeZ = 10, Resolution = 40 },
            Tools = [new() { Number = 1, Diameter = diameter, Length = 50, Kind = kind, TipAngle = 90 }]
        };
        SimulationResult Moves(params Segment[] segments)
        {
            var result = new SimulationResult(); result.Segments.AddRange(segments); return result;
        }
        Segment Move(Point3 from, Point3 to, bool rapid = false, int tool = 1, int line = 1, Point3? shift = null) => new(from, to, rapid, line, "G54", shift) { ToolNumber = tool };
        StockSnapshot Sim(MillingSetup setup, SimulationResult result, int? count = null) => new MillingStockSimulator(setup).Simulate(result, count ?? result.Segments.Count);
        double Height(StockSnapshot snapshot, int x, int y) => snapshot.Heights[y * snapshot.Columns + x];

        var plane = Sim(Setup(diameter: 40), Moves(Move(new(0, 10, -3), new(20, 10, -3))));
        check(plane.Complete && plane.Columns == 40 && plane.Rows == 40, "Grezzo: griglia e completamento configurati");
        check(plane.Heights.All(h => h == -3), "Fresa piana: sfacciatura continua uniforme di tre mm");
        Near(plane.RemovedVolume, 1200, "Volume sfacciatura uguale a area per profondità");

        var slot = Sim(Setup(), Moves(Move(new(-100000, 10, -3), new(100000, 10, -3))));
        check(Enumerable.Range(0, slot.Columns).All(x => Height(slot, x, 19) == -3), "Tratto molto lungo: asportazione continua senza buchi");
        Near(Height(slot, 20, 0), 0, "Materiale fuori dal diametro conservato");
        var diagonal = Sim(Setup(diameter: 1), Moves(Move(new(0, 0, -2), new(20, 20, -2))));
        check(Enumerable.Range(0, diagonal.Columns).All(x => Height(diagonal, x, x) == -2), "Scanalatura diagonale continua tra gli estremi");

        var ball = Sim(Setup("ball"), Moves(Move(new(10.25, 10.25, -3), new(10.25, 10.25, -3))));
        Near(Height(ball, 20, 20), -3, "Sferica: profondità esatta al centro");
        Near(Height(ball, 22, 20), -1 - Math.Sqrt(3), "Sferica: profilo sferico a un mm dal centro");
        Near(Height(ball, 25, 20), 0, "Sferica: superficie esterna conservata");
        var drill = Sim(Setup("drill"), Moves(Move(new(10.25, 10.25, 5), new(10.25, 10.25, -3))));
        Near(Height(drill, 20, 20), -3, "Punta: apice alla profondità programmata");
        Near(Height(drill, 22, 20), -2, "Punta 90 gradi: fondo conico, non piano");
        var through = Sim(Setup(), Moves(Move(new(10.25, 10.25, 5), new(10.25, 10.25, -15))));
        Near(Height(through, 20, 20), -10, "Foro passante limitato alla base del grezzo");
        check(through.Heights.All(z => z >= -10 && z <= 0), "Quote residue sempre comprese nel grezzo");

        // The sloped spherical sweep minimum is interior to the segment, not at an endpoint or the XY projection.
        var sloped = Sim(Setup("ball"), Moves(Move(new(8.25, 10.25, -1), new(12.25, 10.25, -5))));
        Near(Height(sloped, 20, 20), -1 - Math.Sqrt(8), "Inviluppo continuo sferico su movimento inclinato");
        var slopedCone = Sim(Setup("drill"), Moves(Move(new(8.25, 9.25, -1), new(12.25, 9.25, -3))));
        Near(Height(slopedCone, 20, 20), -2 + Math.Sqrt(.75), "Inviluppo conico continuo su traiettoria inclinata");

        var rapid = Sim(Setup(), Moves(Move(new(0, 10, -3), new(20, 10, -3), rapid: true)));
        Near(rapid.RemovedVolume, 0, "Il rapido non asporta materiale");
        check(rapid.Warnings.Any(w => w.Contains("rapido T1")), "Rapido nel grezzo genera segnalazione");
        var safeRapid = Sim(Setup(), Moves(Move(new(0, 10, 5), new(20, 10, 5), rapid: true)));
        check(!safeRapid.Warnings.Any(w => w.Contains("rapido")), "Rapido sopra il grezzo non segnalato come interferenza");
        var cleared = Sim(Setup(diameter: 40), Moves(Move(new(0, 10, -3), new(20, 10, -3)), Move(new(20, 10, -2), new(0, 10, -2), rapid: true, line: 2)));
        check(!cleared.Warnings.Any(w => w.Contains("rapido")), "Controllo dei rapidi usa il materiale residuo già lavorato");

        var setup = Setup(); setup.Tools.Add(new() { Number = 2, Diameter = 10, Length = 50 });
        var small = Sim(setup, Moves(Move(new(10, 10, -3), new(10, 10, -3))));
        var large = Sim(setup, Moves(Move(new(10, 10, -3), new(10, 10, -3), tool: 2)));
        check(large.RemovedVolume > small.RemovedVolume * 4, "Cambio T applica il diametro specifico, non un diametro globale");
        var missing = Sim(setup, Moves(Move(new(0, 10, -3), new(20, 10, -3), tool: 99)));
        check(!missing.Complete && missing.RemovedVolume == 0 && missing.Warnings.Any(w => w.Contains("T99")), "T non configurato: nessuna asportazione inventata");
        setup.Tools[0].Diameter = 0;
        var undefined = Sim(setup, Moves(Move(new(0, 10, -3), new(20, 10, -3))));
        check(!undefined.Complete && undefined.RemovedVolume == 0, "Diametro rilevato ma non impostato resta sconosciuto");
        var t0 = Setup(); t0.Tools[0].Number = 0;
        check(Sim(t0, Moves(Move(new(0, 10, -3), new(20, 10, -3), tool: 0))).RemovedVolume > 0, "T0 esplicito per programmi senza cambio utensile");

        var uncertain = Sim(Setup(), Moves(Move(new(0, 10, -3), new(20, 10, -3)) with { MaterialRemovalKnown = false }));
        check(!uncertain.Complete && uncertain.RemovedVolume == 0, "Compensazione o origine incerta non modifica il grezzo");
        var uncertainRapid = Sim(Setup(), Moves(Move(new(0, 10, -3), new(20, 10, -3), rapid: true) with { MaterialRemovalKnown = false }));
        check(!uncertainRapid.Warnings.Any(w => w.StartsWith("Riga")), "Rapido incerto escluso dal controllo di interferenza");
        var shifted = Sim(Setup(), Moves(Move(new(.25, 10.25, -3), new(.25, 10.25, -3), shift: new(10, 0, 0))));
        Near(Height(shifted, 20, 20), -3, "Origine impostata trasla fisicamente l'asportazione");
        Near(Height(shifted, 0, 20), 0, "La traslazione non lascia un foro all'origine locale");

        var replay = new MillingStockSimulator(Setup());
        var sequence = Moves(Move(new(0, 5, -2), new(20, 5, -2)), Move(new(0, 15, -4), new(20, 15, -4), line: 2));
        var first = replay.Simulate(sequence, 1); var final = replay.Simulate(sequence, 2); var rewound = replay.Simulate(sequence, 1);
        check(final.RemovedVolume > first.RemovedVolume && first.Heights.SequenceEqual(rewound.Heights), "Cursore indietro ripristina il grezzo corretto in modo deterministico");
        check(replay.Simulate(sequence, 0).RemovedVolume == 0, "Inizio riproduzione mostra grezzo non lavorato");
        var cancel = new CancellationTokenSource(); cancel.Cancel(); bool cancelled = false;
        try { replay.Simulate(sequence, 2, cancel.Token); } catch (OperationCanceledException) { cancelled = true; }
        check(cancelled, "Calcolo grezzo annullabile durante cambio documento o cursore");

        var detected = MillingSetup.DetectTools("(T999 COMMENTO)\nT12 M6 (FRESA D12)\nT3\nM6\nT12 M6");
        check(detected.Select(t => t.Number).SequenceEqual(new[] { 3, 12 }) && detected.All(t => t.Diameter == 0), "Rilevamento T ignora commenti, unisce ripetizioni e richiede diametri reali");
        var suggested = MillingSetup.SuggestStock(sequence); suggested.Validate();
        check(suggested.MinX < 0 && suggested.MaxX > 20 && suggested.MinZ < -4 && suggested.MaxZ >= -2, "Grezzo suggerito contiene il percorso con margine");
        check(MillingSetup.SuggestStock(new()).SizeX == 100, "Nessun movimento: proposta del grezzo valida");

        void Invalid(MillingSetup invalid, string name)
        {
            bool rejected = false; try { invalid.Validate(); } catch (ArgumentException) { rejected = true; }
            check(rejected, "Configurazione rifiutata: " + name);
        }
        var bad = Setup(); bad.Stock.SizeX = double.NaN; Invalid(bad, "dimensione NaN");
        bad = Setup(); bad.Stock.SizeZ = 0; Invalid(bad, "altezza nulla");
        bad = Setup(); bad.Tools.Add(new() { Number = 1 }); Invalid(bad, "T duplicato");
        bad = Setup(); bad.Tools[0].Diameter = -1; Invalid(bad, "diametro negativo");
        bad = Setup(); bad.Tools[0].Kind = "unknown"; Invalid(bad, "forma sconosciuta");
        bad = Setup("ball"); bad.Tools[0].Length = .5; Invalid(bad, "sfera più alta dell'utensile");
        bad = Setup(); bad.WorkOffsets["G54"] = new(double.PositiveInfinity); Invalid(bad, "origine non finita");
        foreach (string name in new[] { "G45", "G54.1 P0", "G54.1 P301", "G54.1 P02", "g54", "G54.1P1" })
        { bad = Setup(); bad.WorkOffsets[name] = new(); Invalid(bad, "nome origine " + name); }
        var goodOrigins = Setup(); goodOrigins.WorkOffsets["G54"] = new(); goodOrigins.WorkOffsets["G59"] = new(10); goodOrigins.WorkOffsets["G54.1 P1"] = new(20); goodOrigins.WorkOffsets["G54.1 P300"] = new(30);
        goodOrigins.Validate(); check(true, "Nomi delle origini standard ed estese validati senza scartare silenziosamente errori di battitura");

        var shortTool = Setup(); shortTool.Tools[0].Length = 1;
        var deep = Sim(shortTool, Moves(Move(new(10, 10, 1), new(10, 10, -5))));
        check(deep.Warnings.Any(w => w.Contains("lunghezza utensile")), "Profondità eccessiva rispetto alla lunghezza utensile segnalata");
        var buried = Sim(shortTool, Moves(Move(new(0, 10, -5), new(20, 10, -5))));
        check(!buried.Complete && buried.RemovedVolume == 0 && buried.Warnings.Any(w => w.Contains("sottosquadri")), "Utensile sotto un tetto non elimina falsamente il materiale soprastante");

        var budgetSetup = Setup(diameter: 1000); budgetSetup.Stock.Resolution = 180;
        var expensive = Moves(Enumerable.Range(0, 700).Select(i => i % 2 == 0 ? Move(new(0, 10, -1), new(20, 10, -1), line: i + 1)
            : Move(new(20, 10, -1), new(0, 10, -1), line: i + 1)).ToArray());
        var bounded = Sim(budgetSetup, expensive);
        check(!bounded.Complete && bounded.SegmentCount < 700 && bounded.Warnings.Any(w => w.Contains("limite di calcolo")), "Programmi pesanti terminano con stato parziale esplicito al limite di lavoro");
        Near(bounded.RemovedVolume, 400, "Limite di lavoro conserva il materiale già calcolato correttamente");

        const int subdivisions = 50100;
        var denseSetup = Setup(diameter: 50);
        var dense = Moves(Enumerable.Range(0, subdivisions).Select(i => Move(new(20d * i / subdivisions, 10, -2),
            new(20d * (i + 1) / subdivisions, 10, -2), line: i + 1)).ToArray());
        var oneLine = Sim(denseSetup, Moves(Move(new(0, 10, -2), new(20, 10, -2))));
        var manyLines = Sim(denseSetup, dense);
        check(manyLines.Complete && manyLines.SegmentCount == subdivisions, "50.100 piccoli blocchi CAM collineari non esauriscono il limite artificiale");
        check(manyLines.Heights.SequenceEqual(oneLine.Heights), "Suddivisioni CAM e singola passata conservano esattamente il pezzo lavorato");
        Near(manyLines.RemovedVolume, 800, "Sfacciatura con fresa grande: area per due mm esatta");

        var ramp = Moves(Enumerable.Range(0, subdivisions).Select(i => Move(new(20d * i / subdivisions, 10, 1 - 4d * i / subdivisions),
            new(20d * (i + 1) / subdivisions, 10, 1 - 4d * (i + 1) / subdivisions), line: i + 1)).ToArray());
        var rampEngine = new MillingStockSimulator(denseSetup);
        var rampFinal = rampEngine.Simulate(ramp, subdivisions);
        var rampDirect = Sim(denseSetup, Moves(Move(new(0, 10, 1), new(20, 10, -3))));
        check(rampFinal.Complete && rampFinal.Heights.SequenceEqual(rampDirect.Heights), "Coalescenza mantiene anche l'inviluppo tridimensionale di una rampa");
        var rampHalf = rampEngine.Simulate(ramp, subdivisions / 2);
        var rampHalfDirect = Sim(denseSetup, Moves(Move(new(0, 10, 1), ramp.Segments[subdivisions / 2 - 1].To)));
        check(rampHalf.SegmentCount == subdivisions / 2 && rampHalf.Heights.SequenceEqual(rampHalfDirect.Heights), "Riproduzione a metà di un tratto unito rispetta esattamente il segmento richiesto");
        check(rampEngine.Simulate(ramp, subdivisions).Heights.SequenceEqual(rampFinal.Heights), "Ritorno alla fine dopo riavvolgimento conserva il risultato originale");

        var reverse = Sim(denseSetup, Moves(Move(new(0, 10, -1), new(20, 10, -3), line: 1), Move(new(20, 10, -3), new(0, 10, -1), line: 2)));
        Near(reverse.RemovedVolume, 1200, "Inversioni di direzione non vengono unite perdendo il punto più profondo");
        var changingToolSetup = Setup(diameter: 2); changingToolSetup.Tools.Add(new() { Number = 2, Diameter = 10, Length = 50 });
        var toolChange = Sim(changingToolSetup, Moves(Move(new(0, 10, -2), new(10, 10, -2), line: 1),
            Move(new(10, 10, -2), new(20, 10, -2), tool: 2, line: 2)));
        Near(Height(toolChange, 35, 25), -2, "Cambio T interrompe l'unione: il secondo tratto usa il diametro maggiore");
        Near(Height(toolChange, 3, 25), 0, "Cambio T non applica il diametro maggiore al tratto precedente");

        var thin = Setup(); thin.Tools[0].Length = 1;
        var attributed = Sim(thin, Moves(Move(new(0, 10, 1), new(10, 10, -2), line: 10), Move(new(10, 10, -2), new(20, 10, -5), line: 11)));
        check(attributed.Warnings.Any(w => w.Contains("righe 10–11")), "Segnalazioni dei tratti uniti mantengono le righe originali iniziale e finale");

        var integratedSetup = Setup(diameter: 40);
        integratedSetup.Tools.Add(new() { Number = 99, Diameter = 0 });
        string millingProgram = "G90 G54\nG91 G28 Z0\nG90\nT1 M6\nG0 X-5 Y10 Z5\nT99\nG1 Z-3 F100\nG1 X25\nM30";
        var interpreted = Simulator.Simulate(millingProgram, millingSetup: integratedSetup);
        var integrated = Sim(integratedSetup, interpreted);
        check(interpreted.Complete && integrated.Complete && interpreted.Segments.All(s => s.ToolNumber == 1), "Integrazione G28, recupero posizione e preselezione: asportazione usa solo il T attivo a M6");
        Near(integrated.RemovedVolume, 1200, "Programma ISO completo produce il volume indipendentemente noto di una sfacciatura");
        var saved = Storage.Clone(new SavedDocument { Text = millingProgram, Milling = integratedSetup });
        var restored = Sim(saved.Milling, Simulator.Simulate(saved.Text, millingSetup: saved.Milling));
        check(restored.Heights.SequenceEqual(integrated.Heights), "Salvataggio e ripristino sessione conservano esattamente il pezzo simulato");
        var compensated = Simulator.Simulate("T1 M6\nG0 X0 Y10 Z5\nG41 D1 G1 Z-3\nX20\nG40\nM30", millingSetup: integratedSetup);
        var uncompensatedStock = Sim(integratedSetup, compensated);
        check(compensated.Complete && !uncompensatedStock.Complete && uncompensatedStock.RemovedVolume == 0, "Compensazione non risolta produce percorso nominale ma nessuna sfacciatura inventata");
    }
}
