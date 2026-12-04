using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using RamaEdit.Core;

namespace RamaEdit.Windows;

internal static class MillingSmoke
{
    internal static async Task Run(Action<bool, string> check, Action<FrameworkElement, string> shot)
    {
        var w = new MainWindow(true); w.Show();
        try
        {
            w.NewDocument(); w.Documents[^1].Model.Name = "FRESA · CAVA E FORI.txt";
            w.SetMachineType("mill");
            w.Editor.Text = "O420\nG21 G17 G40 G49 G80\nG90 G54\nG91 G28 Z0\nG90\nT1 M6 (FRESA PIANA D12)\nG0 X-30 Y0\nG43 H1 Z5\nS1800 M3\nG1 Z-5 F150\nG1 X30 F500\nG0 Z10\nT2 M6 (PUNTA D8)\nG0 X0 Y-18 Z10\nG99 G81 X0 Y-18 Z-12 R2 F80\nX0 Y18\nG80\nG0 Z20\nG91 G28 Z0\nG90\nT99 (SOLA PRESELEZIONE)\nM30";
            w.RebuildSimulation(); await w.WaitForSimulationAsync();
            check(w.CurrentSimulation.Complete && w.CurrentSimulation.OmittedMoves > 0 && w.CurrentSimulation.Segments.Any(s => s.ToolNumber == 2 && !s.Rapid), "Fresatrice Windows: G28 iniziale/finale, G43 H, cambio utensile e G81 modale non bloccano il programma");
            var setup = new MillingSetup
            {
                ShowStock = true,
                Stock = new() { MinX = -40, MinY = -30, MinZ = -15, SizeX = 80, SizeY = 60, SizeZ = 15, Resolution = 100 },
                Tools = [new() { Number = 1, Name = "Fresa piana", Diameter = 12, Length = 30, Kind = "flat" }, new() { Number = 2, Name = "Punta", Diameter = 8, Length = 25, Kind = "drill" }]
            };
            var before = w.Editor.Text;
            var dialog = new MillingSetupWindow(setup, before, w.CurrentSimulation, w.ApplyMillingSetup) { Owner = w }; dialog.Show();
            await w.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            shot(dialog, "fresatrice-impostazione-grezzo");
            Find<TabControl>(dialog)!.SelectedIndex = 1;
            await w.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            var grid = dialog.ToolGrid; grid.SelectedIndex = 0;
            grid.CurrentCell = new DataGridCellInfo(grid.Items[0], grid.Columns[3]);
            check(grid.BeginEdit(), "Tabella utensili: cella diametro modificabile");
            var diameterEditor = (TextBox)grid.Columns[3].GetCellContent(grid.Items[0]);
            diameterEditor.Text = "valore errato";
            check(!dialog.ApplyChanges() && dialog.IsVisible, "Tabella utensili: valore non numerico rifiutato senza applicare né chiudere");
            diameterEditor.Text = "12";
            check(grid.CommitEdit(DataGridEditingUnit.Cell, true) && grid.CommitEdit(DataGridEditingUnit.Row, true), "Tabella utensili: valore corretto accettato dopo l'errore");
            var firstTool = (MillingTool)grid.Items[0]; firstTool.Number = 2;
            check(!dialog.ApplyChanges() && dialog.IsVisible, "Tabella utensili: numeri T duplicati rifiutati");
            firstTool.Number = 1; grid.Items.Refresh();
            check(dialog.ApplyChanges(), "Dialogo grezzo: applicazione valori e utensili configurati");
            await w.WaitForSimulationAsync();
            var cleanDialog = new MillingSetupWindow(w.Documents[^1].Model.Milling, before, w.CurrentSimulation, w.ApplyMillingSetup) { Owner = w }; cleanDialog.Show();
            Find<TabControl>(cleanDialog)!.SelectedIndex = 1;
            await w.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); shot(cleanDialog, "fresatrice-impostazione-utensili"); cleanDialog.Close();
            check(w.Preview.Stock is { Complete: true, RemovedVolume: > 2500 } && w.Editor.Text == before, "Asportazione con due utensili, senza modificare il programma CNC");
            double finalVolume = w.Preview.Stock!.RemovedVolume;
            var pathToggle = FindCheck(w, "Percorso")!; pathToggle.IsChecked = false; pathToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            w.Preview.View = "3D"; w.Preview.Reset();
            await w.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); shot(w, "fresatrice-pezzo-lavorato-3d");
            var timeline = Find<Slider>(w)!;
            check(w.Preview.ActualHeight >= 140 && w.Preview.TranslatePoint(new Point(0, w.Preview.ActualHeight), w).Y <= timeline.TranslatePoint(new Point(), w).Y + 1, "Disegno del pezzo visibile e senza sovrapposizione ai comandi anche nella finestra compatta");
            int cutStep = w.CurrentSimulation.Steps.FindLastIndex(s => s.ToolNumber == 2 && s.PositionKnown && s.Action?.Contains("lavorazione foro") == true);
            timeline.Value = cutStep; await w.WaitForSimulationAsync(); shot(w, "fresatrice-utensile-in-lavorazione");
            timeline.Value = 0; await w.WaitForSimulationAsync();
            check(w.Preview.Stock is { RemovedVolume: 0 }, "Riavvolgimento all'inizio ricostruisce il blocco grezzo intero");
            shot(w, "fresatrice-grezzo-iniziale");
            timeline.Value = timeline.Maximum; await w.WaitForSimulationAsync();
            check(Math.Abs(w.Preview.Stock!.RemovedVolume - finalVolume) < 1e-8, "Avanzamento alla fine ricostruisce lo stesso pezzo lavorato");
            w.Preview.View = "XY"; w.Preview.Reset(); await w.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); shot(w, "fresatrice-pezzo-lavorato-xy");
            var state = Storage.Clone(new WorkspaceState { Documents = [w.Documents[^1].Model] });
            check(state.Documents[0].Milling.Tools.Count == 3 && state.Documents[0].Milling.Tools.Single(t => t.Number == 99).Diameter == 0 && state.Documents[0].Milling.ShowStock && state.Documents[0].Milling.Stock.MinZ == -15, "Grezzo e utensili conservati nella sessione; la sola preselezione senza diametro non blocca l'asportazione");
            w.NewDocument(); await w.WaitForSimulationAsync();
            check(w.Preview.Stock is null && !w.Documents[^1].Model.Milling.ShowStock, "Ogni scheda conserva le proprie impostazioni senza ereditare il grezzo di un altro pezzo");
            // Race cancellation: an obsolete calculation must not overwrite a newer document.
            w.Editor.Text = string.Concat(Enumerable.Repeat("G91 G1 X0.001\n", 20000)); w.RebuildSimulation();
            w.Editor.Text = "G90 G0 X7 Y8 Z9\nM30"; w.RebuildSimulation(); await w.WaitForSimulationAsync();
            check(w.CurrentSimulation.Complete && w.CurrentSimulation.Segments.Count == 1 && w.CurrentSimulation.Segments[0].To == new Point3(7, 8, 9), "Calcolo in background: una simulazione annullata non sostituisce il programma più recente");
        }
        finally { w.Close(); }
    }
    static T? Find<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T match) return match;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) if (Find<T>(VisualTreeHelper.GetChild(root, i)) is { } child) return child;
        return null;
    }
    static CheckBox? FindCheck(DependencyObject root, string content)
    {
        if (root is CheckBox box && box.Content?.ToString() == content) return box;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) if (FindCheck(VisualTreeHelper.GetChild(root, i), content) is { } child) return child;
        return null;
    }
}
