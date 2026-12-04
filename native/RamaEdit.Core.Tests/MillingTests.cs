using RamaEdit.Core;

static class MillingTests
{
    public static void Run(Action<bool, string> check, Action<double, double, string> near)
    {
        SimulationResult Good(string source, MillingSetup? setup = null)
        {
            var result = Simulator.Simulate(source, millingSetup: setup);
            check(result.Complete, "Fresatrice: " + string.Join("; ", result.Issues.Select(i => $"{i.Line}: {i.Message}")) + "\n" + source);
            return result;
        }
        void Bad(string source, int line, string why)
        {
            var result = Simulator.Simulate(source);
            check(!result.Complete && result.Issues[0].Line == line, "Rifiuto fresatrice: " + why);
        }
        var home = Good("G0 X1 Y2 Z5\nG91 G28 Z0\nG90 G0 X10 Y20\nG43 H1 Z10\nG1 Z-2 F100");
        check(home.Segments.Count == 2 && home.Segments[^1].From == new Point3(10, 20, 10) && home.Segments[^1].To == new Point3(10, 20, -2), "G28 non inventa il tratto da zero macchina e riprende dopo quote assolute");
        check(home.OmittedMoves == 3 && home.Steps.Any(s => !s.PositionKnown), "G28 segnala ritorno omesso e posizione sconosciuta");
        var intermediate = Good("G0 Z5\nG28 Z10\nG90 G0 Z2\nG1 Z-3");
        check(intermediate.Segments.Count == 3 && intermediate.Segments[1].To.Z == 10 && intermediate.Segments[^1].From.Z == 2, "G28 assoluto passa dal punto intermedio programmato");
        var allHome = Good("G28\nG91 G0 X2\nG90 G0 X10 Y20 Z30\nG1 Z-1");
        check(allHome.Segments.Count == 1 && allHome.Segments[0].From == new Point3(10, 20, 30), "G28 senza assi riferisce tutti gli assi; incrementale non riacquisisce la posizione");
        var machine = Good("G0 X5 Y6 Z10\nG53 G0 Z0\nG0 Z15\nG1 Z-1");
        check(machine.Segments.Count == 2 && machine.Segments[^1].From == new Point3(5, 6, 15), "G53 non confonde coordinate macchina e coordinate pezzo");
        var g30 = Good("G0 Z10\nG91 G30 P2 Z0\nG90 G0 Z20\nG1 Z-5");
        check(g30.OmittedMoves == 2 && g30.Segments[^1].To.Z == -5, "G30 secondo riferimento e recupero posizione");
        Bad("G53 G91 Z0", 1, "G53 richiede quote macchina assolute");
        Bad("G30 P9 Z0", 1, "G30 P fuori intervallo");
        Bad("G43 Z10", 1, "G43 senza correttore H");
        var tool = Good("T1 M6\nG0 X0 Y0 Z10\nT2\nG1 Z-1\nM6\nG1 X5\nT3 M6\nG1 Y5");
        check(tool.Segments.Select(s => s.ToolNumber).SequenceEqual(new[] { 1, 1, 2, 3 }), "T preselezionato diventa attivo soltanto a M6");
        check(tool.Steps.Select(s => s.ToolNumber).SequenceEqual(new[] { 1, 1, 2, 3 }), "Utensile sui passi sincronizzato al percorso");
        var comp = Good("G1 X1\nG41 D1 X2\nG1 X3\nG40 X4\nG1 X5");
        check(comp.Segments.Select(s => s.MaterialRemovalKnown).SequenceEqual(new[] { true, false, false, false, true }), "Compensazione nominale non finge asportazione, incluso il tratto di annullamento");
        Bad("G41 X2", 1, "Compensazione senza D");
        var offsets = new MillingSetup { WorkOffsets = new() { ["G54"] = new(0, 0, 0), ["G55"] = new(100, 20, 0) } };
        var movedOrigin = Good("G54\nG0 X10 Y2 Z5\nG55\nG1 X0 Y0", offsets);
        check(movedOrigin.Segments[^1].From.Offset(movedOrigin.Segments[^1].WorkShift) == new Point3(10, 2, 5), "Cambio origine configurata conserva la posizione fisica");
        check(movedOrigin.Segments[^1].To.Offset(movedOrigin.Segments[^1].WorkShift) == new Point3(100, 20, 5), "Cambio origine configurata usa offset reali");
        var unconfigured = Good("G54\nG1 X10\nG55\nG1 X20");
        check(unconfigured.Segments[0].MaterialRemovalKnown && !unconfigured.Segments[1].MaterialRemovalKnown, "Origini multiple prive di dati sospendono il grezzo");
        var shifted = Good("G54\nG0 X10 Y5 Z10\nG52 X2 Y3\nG1 X10\nG92 X0\nG1 X1");
        check(shifted.Segments[^1].To.Offset(shifted.Segments[^1].WorkShift) == new Point3(13, 5, 10), "G52/G92 trasformano coordinate senza salto fisico");
        var programmedOffset = Good("G10 L2 P1 X100 Y20 Z0\nG54\nG1 X5");
        check(programmedOffset.Segments[0].To.Offset(programmedOffset.Segments[0].WorkShift).X == 105, "G10 L2 imposta l'origine G54");
        var extended = Good("G54.1 P2\nG0 X3", new() { WorkOffsets = new() { ["G54.1 P2"] = new(10, 0, 0) } });
        check(extended.Segments[0].To.Offset(extended.Segments[0].WorkShift).X == 13, "Origini estese G54.1 P");
        Bad("G54.1", 1, "Origine estesa senza P");
        Bad("G54 G55 X0", 1, "Origini incompatibili");
        var drill = Good("T2 M6\nG0 X0 Y0 Z10\nG99 G81 X5 Y6 Z-5 R2 F100\nX10\nG80\nG0 Z20");
        var drillCuts = drill.Segments.Where(s => !s.Rapid).ToArray();
        check(drillCuts.Length == 2 && drillCuts[0].To == new Point3(5, 6, -5) && drillCuts[1].To == new Point3(10, 6, -5), "G81 modale lavora tutti i fori");
        check(drillCuts.All(s => s.From.Z == 2 && s.ToolNumber == 2), "G81 parte da R e conserva utensile");
        var initial = Good("G0 Z12\nG98 G82 X1 Z-5 R2 P100 F100\nX2");
        near(initial.Segments[^1].To.Z, 12, "G98 torna al piano iniziale");
        var incDrill = Good("G0 X0 Y0 Z10\nG91 G99 G81 X5 Z-10 R-8 L3 F100");
        check(incDrill.Segments.Where(s => !s.Rapid).Select(s => s.To).SequenceEqual(new[] { new Point3(5, 0, -8), new Point3(10, 0, -8), new Point3(15, 0, -8) }), "G91: R relativo al piano iniziale e profondità relativa a R, L incrementa i fori");
        var noFirst = Good("G0 Z10\nG81 Z-5 R2 L0 F100\nX20");
        check(noFirst.Segments.Count(s => !s.Rapid) == 1 && noFirst.Segments.Single(s => !s.Rapid).To.X == 20, "L0 imposta il ciclo senza eseguire il primo foro");
        var peck = Good("G0 Z10\nG99 G83 X5 Z-11 R1 Q4 F100");
        check(peck.Segments.Where(s => !s.Rapid).Select(s => s.To.Z).SequenceEqual(new[] { -3d, -7, -11 }), "G83 affondi Q fino al fondo preciso");
        check(peck.Segments.Count(s => s.Action?.Contains("scarico truciolo") == true && s.To.Z == 1) == 2, "G83 risale al piano R tra gli affondi");
        var chipBreak = Good("G0 Z10\nG99 G73 Z-11 R1 Q4 F100");
        check(chipBreak.Segments.Count(s => s.Action?.Contains("scarico truciolo") == true) == 2 && chipBreak.Notes.Any(n => n.StartsWith("G73:")), "G73 esplicita la ritrazione rompitruciolo convenzionale");
        foreach (int code in new[] { 74, 84, 85, 89 })
        {
            var boring = Good($"G0 Z10\nG99 G{code} Z-5 R2 F100");
            check(boring.Segments.Count(s => !s.Rapid) == 2 && !boring.Segments[^1].Rapid, $"G{code} uscita a lavoro");
        }
        var boreStop = Good("G0 Z10\nG99 G86 Z-5 R2 F100");
        check(boreStop.Segments[^1].Rapid, "G86 risale in rapido");
        Bad("G81 Z-5 R2", 1, "Ciclo senza avanzamento");
        Bad("G83 Z-5 R2 Q0 F100", 1, "Peck nullo");
        Bad("G83 Z-5 R2 Q.00000000001 F100", 1, "Espansione affondi eccessiva");
        Bad("G81 Z5 R2 F100", 1, "Fondo sopra R");
        Bad("G81 Z-5 R2 L10001 F100", 1, "Ripetizioni eccessive");
        Bad("G87 Z-5 R2 F100", 1, "Alesatura con movimenti macchina non definiti");
        Bad("G88 Z-5 R2 F100", 1, "Ritorno manuale");
        var sub = Good("O1\nT1 M6\nG0 X0 Y0 Z1\nM98 P2 L3\nM30\nO2\nG91 G1 X2\nM99");
        check(sub.Segments[^1].To.X == 6 && sub.Segments.Count == 4 && sub.Segments.Skip(1).All(s => s.Line == 7), "M98 ripete il sottoprogramma locale con righe sorgenti corrette");
        var nested = Good("O1\nM98 P2 L2\nM30\nO2\nM98 P3\nM99\nO3\nG91 G1 Y3\nM99");
        check(nested.Segments[^1].To.Y == 6, "Sottoprogrammi annidati");
        Bad("O1\nM98 P2\nM30\nO2\nM98 P2\nM99", 5, "Ricorsione limitata");
        Bad("M98 P200", 1, "Sottoprogramma esterno non caricato");
        Bad("O1\nM98 P2\nM30\nO2\nG1 X2", 5, "Sottoprogramma senza ritorno");
        Bad("O1\nM98 P2\nM30\nO2\nM99\nO2\nM99", 2, "Numeri O duplicati");
        var center = Good("G0 X10 Y0\nG90.1 G3 X0 Y10 I0 J0\nG91.1 G2 X10 Y0 I0 J-10");
        near(center.Segments[^1].To.X, 10, "Archi con centro assoluto/incrementale");
        near(center.Segments[^1].To.Y, 0, "Archi con centro assoluto/incrementale Y");
        var knownAfterUnknown = Good("G54\nG1 X1 Y2 Z3\nG55\nG0 X5 Y6 Z10\nG1 Z-2", new() { WorkOffsets = new() { ["G55"] = new(100, 0, 0) } });
        check(knownAfterUnknown.Segments[^1].MaterialRemovalKnown && knownAfterUnknown.Segments[^1].From.Offset(knownAfterUnknown.Segments[^1].WorkShift) == new Point3(105, 6, 10), "Origine nota dopo origine sconosciuta riprende dopo riacquisizione XYZ: " + knownAfterUnknown.Segments[^1]);
        var localFirst = Good("G52 X10\nG54\nG1 X5");
        check(localFirst.Segments[^1].To.Offset(localFirst.Segments[^1].WorkShift).X == 15, "Selezione prima origine conserva G52");
        var horizontal = Good("G18 G0 Y10\nG99 G81 Y-5 R2 F100");
        check(horizontal.Segments.Skip(1).All(s => !s.MaterialRemovalKnown), "Foratura orizzontale non usa fresa verticale per il grezzo");
        var terminalHome = Good("G28 G91 Z0 M30\nG90 G0 X1 Y2 Z3\nG1 Z-1");
        check(terminalHome.Segments.Count == 0, "M30 termina anche insieme al ritorno G28");
        var inch = Good("G20 G0 X1 Y0\nG3 X0 Y1 I-1 J0 Z.1");
        near(inch.Segments[^1].To.Y, 25.4, "Arco in pollici"); near(inch.Segments[^1].To.Z, 2.54, "Elica in pollici");
        Bad("G90 G91 X1", 1, "Modi assoluto/incrementale incompatibili");
        Bad("G1 X1 X2", 1, "Assi duplicati");
        Bad("G1 X1\nG68 R45\nX2", 2, "Rotazione non simulata preserva anteprima parziale");
        Bad("G1 X1\nG65 P8003\nX2", 2, "Macro specifica non inventata");
        Bad("G1 X1\nB90\nX2", 2, "Asse rotativo non finto come asse lineare");
        Bad("G1 X10 Y10 R2", 1, "Raccordo automatico non finto come retta");
        Bad("G2 X10 I5 P2", 1, "Arco multigiro non finto come giro singolo");
        Bad("G0 X10\nG90.1 G3 X0 Y10 I0", 2, "Centro assoluto senza entrambe le coordinate");
        Bad("G28 G91 Z0\nG90 G1 Z-2 F100", 2, "Primo movimento a lavoro da home sconosciuta");
        using var cancel = new CancellationTokenSource(); cancel.Cancel();
        bool cancelled = false; try { Simulator.Simulate("G1 X10", cancellationToken: cancel.Token); } catch (OperationCanceledException) { cancelled = true; }
        check(cancelled, "Simulazione fresatrice cancellabile");
        cancelled = false; try { Simulator.Simulate("G1 X10", "lathe", cancellationToken: cancel.Token); } catch (OperationCanceledException) { cancelled = true; }
        check(cancelled, "Simulazione tornio cancellabile senza regressione");
    }
}
