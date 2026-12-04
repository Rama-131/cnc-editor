using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using RamaEdit.Core;

namespace RamaEdit.Windows;

internal sealed class MillingSetupWindow : Window
{
    readonly MillingSetup draft;
    readonly SimulationResult simulation;
    readonly string source;
    readonly Action<MillingSetup> apply;
    readonly Dictionary<string, TextBox> stockFields = [];
    readonly ObservableCollection<MillingTool> tools;
    readonly ObservableCollection<OriginRow> origins;
    readonly DataGrid toolGrid, originGrid;
    internal DataGrid ToolGrid => toolGrid;
    readonly ComboBox resolution = new() { ItemsSource = new[] { "Rapida", "Normale", "Fine" }, SelectedIndex = 1, Width = 150 };
    readonly CheckBox enable = new() { Content = "Mostra il pezzo lavorato", IsChecked = true };
    readonly TextBlock error = new() { Foreground = Brushes.LightSalmon, TextWrapping = TextWrapping.Wrap, Margin = new(3, 5, 3, 5) };
    internal sealed class OriginRow
    {
        public string Name { get; set; } = "G54";
        public double X { get; set; }
        public double Y { get; set; }
        public double Z { get; set; }
    }
    sealed record ToolKind(string Key, string Label);
    public MillingSetupWindow(MillingSetup current, string program, SimulationResult result, Action<MillingSetup> onApply)
    {
        draft = Storage.Clone(current); source = program; simulation = result; apply = onApply;
        enable.IsChecked = draft.ShowStock || draft.Tools.Count == 0;
        tools = new(draft.Tools); origins = new(draft.WorkOffsets.Select(x => new OriginRow { Name = x.Key, X = x.Value.X, Y = x.Value.Y, Z = x.Value.Z }));
        Style = (Style)Application.Current.FindResource(typeof(Window));
        Language = System.Windows.Markup.XmlLanguage.GetLanguage(CultureInfo.CurrentCulture.IetfLanguageTag);
        Title = "Rama Edit · Grezzo e utensili fresatrice"; Width = 1000; Height = 750; MinWidth = 640; MinHeight = 440;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var root = new DockPanel { Margin = new(14) }; Content = root;
        var footer = new DockPanel { Margin = new(0, 10, 0, 0) }; DockPanel.SetDock(footer, Dock.Bottom); root.Children.Add(footer);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal }; DockPanel.SetDock(buttons, Dock.Right); footer.Children.Add(buttons);
        buttons.Children.Add(Button("Annulla", Close)); buttons.Children.Add(Button("Applica", () => ApplyChanges())); footer.Children.Add(error);
        var tabs = new TabControl(); root.Children.Add(tabs);
        var stock = new StackPanel { Margin = new(12) };
        stock.Children.Add(TitleText("Blocco grezzo"));
        stock.Children.Add(Info("Quote in millimetri, riferite allo zero pezzo. Esempio: con Z0 sulla faccia superiore e spessore 20, impostare Z minimo −20 e altezza 20."));
        foreach (var (key, label) in new[] { ("MinX", "X minimo"), ("MinY", "Y minimo"), ("MinZ", "Z minimo"), ("SizeX", "Lunghezza X"), ("SizeY", "Larghezza Y"), ("SizeZ", "Altezza Z") })
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new TextBlock { Text = label, Width = 150, VerticalAlignment = VerticalAlignment.Center, Margin = new(3) });
            var field = new TextBox { Width = 160 }; AutomationProperties.SetName(field, label); stockFields[key] = field; row.Children.Add(field); stock.Children.Add(row);
        }
        FillStock(draft.Stock);
        stock.Children.Add(Button("Proponi dimensioni dal percorso", () => FillStock(MillingSetup.SuggestStock(simulation))));
        stock.Children.Add(Info("Le dimensioni proposte sono un punto di partenza: controllale prima di applicare."));
        var quality = new StackPanel { Orientation = Orientation.Horizontal }; quality.Children.Add(new TextBlock { Text = "Qualità superficie", Width = 150, VerticalAlignment = VerticalAlignment.Center, Margin = new(3) }); quality.Children.Add(resolution); stock.Children.Add(quality);
        resolution.SelectedIndex = draft.Stock.Resolution < 90 ? 0 : draft.Stock.Resolution > 130 ? 2 : 1;
        stock.Children.Add(enable); stock.Children.Add(Info("Modello del materiale per fresatura verticale a 3 assi. Superficie discretizzata: non rappresenta sottosquadri, attrezzature o collisioni complete della macchina."));
        tabs.Items.Add(Tab("Grezzo", stock));

        var toolPanel = new DockPanel { Margin = new(12) };
        var toolHead = new StackPanel(); DockPanel.SetDock(toolHead, Dock.Top); toolPanel.Children.Add(toolHead);
        toolHead.Children.Add(TitleText("Utensili del programma"));
        toolHead.Children.Add(Info("I numeri T si ricavano dal programma. Inserisci diametro e lunghezza tagliente reali: 0 nel diametro significa da configurare. T0 identifica un programma senza utensile T attivo."));
        toolHead.Children.Add(Button("Rileggi utensili dal programma", MergeTools));
        toolGrid = Grid(tools); toolGrid.Columns.Add(TextColumn("T", "Number", 55)); toolGrid.Columns.Add(TextColumn("Descrizione", "Name", 210));
        toolGrid.Columns.Add(new DataGridComboBoxColumn { Header = "Forma", ItemsSource = new[] { new ToolKind("flat", "Fresa piana"), new ToolKind("ball", "Fresa sferica"), new ToolKind("drill", "Punta") }, DisplayMemberPath = "Label", SelectedValuePath = "Key", SelectedValueBinding = new Binding("Kind"), Width = 155 });
        toolGrid.Columns.Add(TextColumn("Diametro mm", "Diameter", 100)); toolGrid.Columns.Add(TextColumn("Tagliente mm", "Length", 100)); toolGrid.Columns.Add(TextColumn("Angolo punta °", "TipAngle", 100));
        toolPanel.Children.Add(toolGrid); tabs.Items.Add(new TabItem { Header = "Utensili", Content = toolPanel });
        MergeTools();

        var originPanel = new DockPanel { Margin = new(12) };
        var originHead = new StackPanel(); DockPanel.SetDock(originHead, Dock.Top); originPanel.Children.Add(originHead);
        originHead.Children.Add(TitleText("Origini pezzo"));
        originHead.Children.Add(Info("Per programmi con più origini, indica la posizione di ogni zero rispetto allo stesso blocco grezzo. Esempio: G54 = 0,0,0; G55 = 100,0,0. Le origini estese si scrivono G54.1 P1. Con una sola origine puoi lasciare vuota la tabella."));
        originGrid = Grid(origins); originGrid.Columns.Add(TextColumn("Origine", "Name", 180)); originGrid.Columns.Add(TextColumn("X mm", "X", 150)); originGrid.Columns.Add(TextColumn("Y mm", "Y", 150)); originGrid.Columns.Add(TextColumn("Z mm", "Z", 150)); originPanel.Children.Add(originGrid);
        tabs.Items.Add(new TabItem { Header = "Origini", Content = originPanel });
    }
    static TabItem Tab(string title, UIElement content) => new() { Header = title, Content = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } };
    static TextBlock TitleText(string text) => new() { Text = text, FontSize = 21, FontWeight = FontWeights.SemiBold, Margin = new(3, 0, 3, 10) };
    static TextBlock Info(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.LightSteelBlue, Margin = new(3, 4, 3, 12) };
    static Button Button(string text, Action action) { var b = new Button { Content = text, HorizontalAlignment = HorizontalAlignment.Left }; AutomationProperties.SetName(b, text); b.Click += (_, _) => action(); return b; }
    static DataGrid Grid(object items) => new() { ItemsSource = (System.Collections.IEnumerable)items, AutoGenerateColumns = false, CanUserAddRows = true, CanUserDeleteRows = true, Background = new SolidColorBrush(Color.FromRgb(22, 33, 43)), Foreground = Brushes.Black, RowBackground = Brushes.WhiteSmoke, AlternatingRowBackground = Brushes.LightGray, BorderBrush = Brushes.SlateGray, HeadersVisibility = DataGridHeadersVisibility.Column, SelectionUnit = DataGridSelectionUnit.FullRow, Margin = new(3) };
    static DataGridTextColumn TextColumn(string title, string name, int width) => new() { Header = title, Binding = new Binding(name) { UpdateSourceTrigger = UpdateSourceTrigger.LostFocus, ValidatesOnExceptions = true, ValidatesOnDataErrors = true }, Width = width };
    void FillStock(StockDefinition s)
    {
        foreach (var key in stockFields.Keys) stockFields[key].Text = ((double)typeof(StockDefinition).GetProperty(key)!.GetValue(s)!).ToString("0.###", CultureInfo.CurrentCulture);
    }
    void MergeTools()
    {
        foreach (var tool in MillingSetup.DetectTools(source)) if (!tools.Any(t => t.Number == tool.Number)) tools.Add(tool);
        if (simulation.Segments.Any(s => !s.Rapid && s.ToolNumber == 0) && !tools.Any(t => t.Number == 0)) tools.Add(new() { Number = 0, Name = "Utensile senza T", Diameter = 0 });
    }
    internal bool ApplyChanges()
    {
        try
        {
            if (!toolGrid.CommitEdit(DataGridEditingUnit.Cell, true) || !toolGrid.CommitEdit(DataGridEditingUnit.Row, true) || !originGrid.CommitEdit(DataGridEditingUnit.Cell, true) || !originGrid.CommitEdit(DataGridEditingUnit.Row, true)) throw new ArgumentException("Correggi i valori evidenziati nelle tabelle.");
            foreach (var (key, field) in stockFields)
            {
                string text = field.Text.Trim().Replace(',', '.');
                if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) || !double.IsFinite(value)) throw new ArgumentException("Controlla il valore di " + AutomationProperties.GetName(field) + ".");
                typeof(StockDefinition).GetProperty(key)!.SetValue(draft.Stock, value);
            }
            draft.Stock.Resolution = resolution.SelectedIndex == 0 ? 64 : resolution.SelectedIndex == 2 ? 160 : 100;
            draft.Tools = tools.ToList(); draft.WorkOffsets = new(StringComparer.OrdinalIgnoreCase);
            foreach (var origin in origins)
            {
                string name = System.Text.RegularExpressions.Regex.Replace(origin.Name.Trim().ToUpperInvariant(), @"\s+", " ");
                if (!draft.WorkOffsets.TryAdd(name, new(origin.X, origin.Y, origin.Z))) throw new ArgumentException("Origine ripetuta: " + name);
            }
            draft.ShowStock = enable.IsChecked == true; draft.Validate();
            if (draft.ShowStock)
            {
                var required = simulation.Segments.Where(s => !s.Rapid && s.MaterialRemovalKnown).Select(s => s.ToolNumber).Distinct();
                var missing = required.Where(n => !draft.Tools.Any(t => t.Number == n && t.Diameter > 0)).ToList();
                if (missing.Count > 0) throw new ArgumentException("Inserisci il diametro reale degli utensili: " + string.Join(", ", missing.Select(n => "T" + n)) + ".");
            }
            apply(Storage.Clone(draft)); Close(); return true;
        }
        catch (Exception ex) { error.Text = ex.Message; return false; }
    }
}
