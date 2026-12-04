using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ICSharpCode.AvalonEdit;
using RamaEdit.Core;

namespace RamaEdit.Windows;

internal sealed class AssistantWindow : Window
{
    readonly Func<AssistantEditorState> capture;
    readonly Func<AssistantProposal, bool> apply;
    readonly IChatGptConnection connection;
    readonly bool ownsConnection;
    readonly List<ChatGptMessage> history = [];
    readonly ComboBox models = new() { MinWidth = 160, MaxWidth = 300, DisplayMemberPath = "DisplayName" };
    readonly TextBlock account = Info("Accedi con il tuo account ChatGPT per iniziare."), context = Info(""), state = Info(""), comparison = Info("Nessuna modifica proposta.");
    readonly TextBox chat = new() { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, FontSize = 14, BorderThickness = new(0), Margin = new(5) };
    readonly TextBox request = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Height = 76, MaxLength = AssistantEdits.MaxRequestCharacters };
    readonly CheckBox selectedOnly = new() { Content = "Usa solo la selezione nell'editor" };
    readonly TextEditor original = CodeEditor(), proposed = CodeEditor();
    readonly GCodeColorizer originalColors = new(), proposedColors = new();
    readonly TabControl tabs = new();
    readonly Button connect, disconnect, send, stop, applyButton, refresh, newChat;
    AssistantEditorState? displayed;
    AssistantProposal? proposal;
    CancellationTokenSource? cancellation;
    bool busy, closed, initializing = true;

    public AssistantWindow(Func<AssistantEditorState> capture, Func<AssistantProposal, bool> apply, IChatGptConnection? connection = null)
    {
        this.capture = capture; this.apply = apply; this.connection = connection ?? new ChatGptConnection(); ownsConnection = connection is null;
        Style = (Style)Application.Current.FindResource(typeof(Window));
        Title = "Rama Edit · Assistente AI"; Width = 1080; Height = 760; MinWidth = 650; MinHeight = 470;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var root = new DockPanel { Margin = new(12) }; Content = root;
        var top = new StackPanel(); DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);
        top.Children.Add(new TextBlock { Text = "Assistente AI", FontSize = 21, FontWeight = FontWeights.SemiBold, Margin = new(3, 0, 3, 5) });
        var accountRow = new WrapPanel(); top.Children.Add(accountRow);
        connect = Button("Accedi con ChatGPT", async () => await ConnectAsync()); accountRow.Children.Add(connect);
        disconnect = Button("Esci", async () => await DisconnectAsync()); accountRow.Children.Add(disconnect);
        accountRow.Children.Add(models); account.Margin = new(4, 3, 4, 5); top.Children.Add(account);
        var sourceRow = new WrapPanel(); top.Children.Add(sourceRow); sourceRow.Children.Add(selectedOnly);
        refresh = Button("Aggiorna dal programma", () => { RefreshContext(); return Task.CompletedTask; }); sourceRow.Children.Add(refresh);
        top.Children.Add(context);
        top.Children.Add(Info("Quando premi Invia, la richiesta e il testo scelto vengono inviati a OpenAI. Le modifiche vengono applicate solo con Applica al programma."));

        var bottom = new StackPanel(); DockPanel.SetDock(bottom, Dock.Bottom); root.Children.Add(bottom);
        bottom.Children.Add(state);
        bottom.Children.Add(new TextBlock { Text = "Scrivi cosa vuoi cambiare o chiedi una spiegazione", Margin = new(3, 7, 3, 2), FontWeight = FontWeights.SemiBold });
        AutomationProperties.SetName(request, "Richiesta all'assistente"); bottom.Children.Add(request);
        var commands = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right }; bottom.Children.Add(commands);
        newChat = Button("Nuova chat", () => { ClearConversation(); return Task.CompletedTask; }); commands.Children.Add(newChat);
        stop = Button("Interrompi", () => { cancellation?.Cancel(); return Task.CompletedTask; }); commands.Children.Add(stop);
        send = Button("Invia", SendRequestAsync); commands.Children.Add(send);
        applyButton = Button("Applica al programma", () => { ApplyProposal(); return Task.CompletedTask; }); commands.Children.Add(applyButton);

        tabs.Items.Add(new TabItem { Header = "Chat", Content = chat });
        var compare = new DockPanel { Margin = new(3) }; DockPanel.SetDock(comparison, Dock.Top); compare.Children.Add(comparison);
        var editors = new Grid(); editors.ColumnDefinitions.Add(new()); editors.ColumnDefinitions.Add(new() { Width = new(5) }); editors.ColumnDefinitions.Add(new());
        editors.Children.Add(WithLabel("Originale", original));
        var divider = new GridSplitter { HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch, Width = 5, Background = Brushes.SlateGray }; Grid.SetColumn(divider, 1); editors.Children.Add(divider);
        var proposedBox = WithLabel("Proposta", proposed); Grid.SetColumn(proposedBox, 2); editors.Children.Add(proposedBox); compare.Children.Add(editors);
        tabs.Items.Add(new TabItem { Header = "Confronta modifica", Content = compare }); root.Children.Add(tabs);
        original.TextArea.TextView.LineTransformers.Add(originalColors); proposed.TextArea.TextView.LineTransformers.Add(proposedColors);
        selectedOnly.Checked += (_, _) => { if (!initializing) RefreshContext(); }; selectedOnly.Unchecked += (_, _) => { if (!initializing) RefreshContext(); };
        models.SelectionChanged += (_, _) => RefreshCommands(); request.TextChanged += (_, _) => RefreshCommands();
        request.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter && Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && send.IsEnabled) { e.Handled = true; _ = SendRequestAsync(); } };
        Loaded += async (_, _) => { if (this.connection.IsConnected) await LoadModelsAsync(); };
        Activated += (_, _) => { if (!busy && !initializing) RefreshCommands(); };
        Closed += (_, _) => { closed = true; cancellation?.Cancel(); if (ownsConnection && this.connection is IDisposable disposable) disposable.Dispose(); };
        try { displayed = capture(); selectedOnly.IsChecked = displayed.SelectionLength > 0; } catch (Exception ex) { SetState(Friendly(ex), true); }
        initializing = false; RefreshContext(); RefreshCommands();
        chat.Text = "Puoi chiedere una spiegazione o una proposta di modifica del programma CNC.\r\n\r\nEsempio: «Porta l'avanzamento di questa operazione a F800, lasciando invariato il resto».\r\n\r\nControlla la proposta e la simulazione prima di utilizzare il programma sulla macchina.\r\n";
    }

    internal TextBox RequestBox => request;
    internal CheckBox UseSelection => selectedOnly;
    internal bool ApplyEnabled => applyButton.IsEnabled;
    internal string StatusText => state.Text;
    internal string ChatText => chat.Text;
    internal string ProposedText => proposed.Text;
    internal AssistantProposal? CurrentProposal => proposal;
    internal Task ConnectForTestAsync() => ConnectAsync();

    static TextBlock Info(string value) => new() { Text = value, Foreground = Brushes.LightSteelBlue, TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new(3, 3, 3, 5) };
    static TextEditor CodeEditor() => new() { IsReadOnly = true, ShowLineNumbers = true, FontFamily = new("Consolas"), FontSize = 14, Background = new SolidColorBrush(Color.FromRgb(18, 22, 28)), Foreground = Brushes.LightGray, LineNumbersForeground = Brushes.SlateGray, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    static DockPanel WithLabel(string title, UIElement content)
    {
        var panel = new DockPanel(); var label = new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, Margin = new(4, 6, 4, 6) }; DockPanel.SetDock(label, Dock.Top); panel.Children.Add(label); panel.Children.Add(content); return panel;
    }
    static int LineAt(string text, int offset)
    {
        int line = 1;
        for (int i = 0; i < Math.Min(offset, text.Length); i++)
            if (text[i] == '\n') line++;
            else if (text[i] == '\r')
            {
                if (i + 1 < text.Length && text[i + 1] == '\n') { if (i + 1 >= offset) break; i++; }
                line++;
            }
        return line;
    }
    void ShowContext(AssistantEditorState source)
    {
        bool selection = selectedOnly.IsChecked == true;
        int start = selection ? source.SelectionStart : 0, count = selection ? source.SelectionLength : source.Text.Length;
        int first = LineAt(source.Text, start), last = LineAt(source.Text, count == 0 ? start : start + count - 1);
        context.Text = source.Name + " · " + (selection ? "solo selezione" : "programma completo") + $" · righe {first:N0}–{last:N0} · {count:N0} caratteri";
        context.Foreground = selection && count == 0 ? Brushes.LightSalmon : Brushes.LightSteelBlue;
    }
    static string DifferenceSummary(string before, string after)
    {
        int prefix = 0, suffix = 0;
        while (prefix < before.Length && prefix < after.Length && before[prefix] == after[prefix]) prefix++;
        while (suffix < before.Length - prefix && suffix < after.Length - prefix && before[before.Length - suffix - 1] == after[after.Length - suffix - 1]) suffix++;
        return prefix == before.Length && prefix == after.Length ? "Nessuna differenza." : $"Prima differenza alla riga {LineAt(before, prefix):N0} del contesto · tratto diverso: {before.Length - prefix - suffix:N0} → {after.Length - prefix - suffix:N0} caratteri";
    }
    Button Button(string label, Func<Task> action)
    {
        var button = new Button { Content = label }; AutomationProperties.SetName(button, label);
        button.Click += async (_, _) => { try { await action(); } catch (Exception ex) { if (!closed) SetState(Friendly(ex), true); } }; return button;
    }
    void SetState(string text, bool error = false) { if (closed) return; state.Foreground = error ? Brushes.LightSalmon : Brushes.LightSteelBlue; state.Text = text; }
    static string Friendly(Exception ex) => ex is ArgumentException or InvalidOperationException ? ex.Message : "Operazione non riuscita. Controlla il collegamento e riprova. Il programma non è stato modificato.";
    void Append(string who, string text) { chat.AppendText("\r\n" + who + "\r\n" + text + "\r\n"); chat.ScrollToEnd(); }
    void ClearConversation()
    {
        history.Clear(); chat.Clear(); request.Clear(); ClearProposal(); SetState("Nuova chat. Scegli il testo da utilizzare e scrivi la richiesta."); RefreshContext();
    }
    void ClearProposal()
    {
        proposal = null; original.Text = ""; proposed.Text = ""; comparison.Text = "Nessuna modifica proposta."; RefreshCommands();
    }
    void RefreshContext()
    {
        if (closed || busy) return;
        try
        {
            var next = capture();
            if (displayed is not null && next.DocumentId != displayed.DocumentId)
            {
                history.Clear(); chat.Clear(); ClearProposal();
                SetState("È stato selezionato un nuovo programma. La chat precedente non viene inviata insieme al nuovo programma.");
            }
            displayed = next;
            ShowContext(displayed);
        }
        catch (Exception ex) { displayed = null; context.Text = Friendly(ex); context.Foreground = Brushes.LightSalmon; }
        RefreshCommands();
    }
    void RefreshCommands()
    {
        if (closed || initializing) return;
        connect.Content = connection.IsConnected ? "Ricollega ChatGPT" : "Accedi con ChatGPT";
        connect.IsEnabled = !busy; disconnect.IsEnabled = !busy && (connection.IsConnected || connection.AccountDisplayName is not null);
        selectedOnly.IsEnabled = refresh.IsEnabled = models.IsEnabled = newChat.IsEnabled = request.IsEnabled = !busy;
        send.IsEnabled = !busy && connection.IsConnected && models.SelectedItem is ChatGptModel && displayed is not null && !string.IsNullOrWhiteSpace(request.Text) && (selectedOnly.IsChecked != true || displayed.SelectionLength > 0);
        stop.IsEnabled = busy;
        applyButton.IsEnabled = !busy && proposal?.HasChanges == true;
        if (applyButton.IsEnabled)
        {
            try { var current = capture(); if (current.DocumentId == proposal!.Snapshot.DocumentId && !string.Equals(current.Text, proposal.Snapshot.SourceText, StringComparison.Ordinal)) applyButton.IsEnabled = false; }
            catch { applyButton.IsEnabled = false; }
        }
    }
    async Task ConnectAsync()
    {
        if (busy) return; ClearConversation(); busy = true; cancellation = new(); SetState("Completa l'accesso nella pagina ufficiale di ChatGPT aperta nel browser."); RefreshCommands();
        try { await connection.ConnectAsync(cancellation.Token); await PopulateModelsAsync(cancellation.Token); if (!closed) SetState("ChatGPT collegato. Scegli il programma o la selezione e scrivi la richiesta."); }
        catch (OperationCanceledException) { if (!closed) SetState("Accesso interrotto."); }
        catch (Exception ex) { if (!closed) SetState(Friendly(ex), true); }
        finally { cancellation?.Dispose(); cancellation = null; busy = false; if (!closed) { UpdateAccount(); RefreshContext(); RefreshCommands(); } }
    }
    async Task LoadModelsAsync()
    {
        if (busy || closed) return; busy = true; cancellation = new(); SetState("Verifica dell'account ChatGPT…"); RefreshCommands();
        try { await PopulateModelsAsync(cancellation.Token); if (!closed) SetState("Account collegato. Il programma viene inviato solo quando premi Invia."); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!closed) SetState(Friendly(ex), true); }
        finally { cancellation?.Dispose(); cancellation = null; busy = false; if (!closed) { UpdateAccount(); RefreshCommands(); } }
    }
    async Task PopulateModelsAsync(CancellationToken token)
    {
        var available = await connection.GetModelsAsync(token);
        if (closed) return; models.ItemsSource = available; models.SelectedItem = available.FirstOrDefault();
        if (available.Count == 0) throw new InvalidOperationException("Nessun modello disponibile per questo account. Verifica l'accesso e i limiti del piano ChatGPT.");
    }
    void UpdateAccount() => account.Text = connection.IsConnected ? "Collegato a ChatGPT" + (string.IsNullOrWhiteSpace(connection.AccountDisplayName) ? "" : " · " + connection.AccountDisplayName)
        : connection.AccountDisplayName is { } known ? known + " · accesso al piano da completare. Puoi ricollegare l'account o uscire."
        : "Accedi con il tuo account ChatGPT per iniziare.";
    async Task DisconnectAsync()
    {
        if (busy) return; busy = true; RefreshCommands();
        try { await connection.DisconnectAsync(); models.ItemsSource = null; ClearConversation(); SetState("Account scollegato da Rama Edit."); }
        catch (Exception ex) { SetState(Friendly(ex), true); }
        finally { busy = false; UpdateAccount(); RefreshContext(); RefreshCommands(); }
    }
    internal async Task SendRequestAsync()
    {
        if (busy || closed) return;
        if (!connection.IsConnected || models.SelectedItem is not ChatGptModel model) { SetState("Accedi con ChatGPT prima di inviare una richiesta.", true); return; }
        if (string.IsNullOrWhiteSpace(request.Text)) return;
        AssistantSnapshot snapshot; AssistantPrompt prompt;
        try
        {
            var current = capture();
            if (displayed is not null && current.DocumentId != displayed.DocumentId) { RefreshContext(); SetState("È cambiato il programma attivo. Controlla il contesto aggiornato e premi di nuovo Invia.", true); return; }
            snapshot = AssistantEdits.Capture(current, selectedOnly.IsChecked == true); prompt = AssistantEdits.BuildPrompt(snapshot, request.Text.Trim());
            if (history.Sum(m => m.Content.Length) + prompt.Input.Length > 500000) throw new InvalidOperationException("La conversazione è diventata troppo lunga. Inizia una Nuova chat prima di continuare.");
            displayed = current; ShowContext(current);
        }
        catch (Exception ex) { SetState(Friendly(ex), true); return; }
        string instruction = request.Text.Trim(); ClearProposal(); Append("Tu", instruction); tabs.SelectedIndex = 0;
        busy = true; cancellation = new(); SetState("Analisi del programma in corso…"); RefreshCommands();
        try
        {
            var messages = new List<ChatGptMessage> { new("developer", prompt.Instructions) }; messages.AddRange(history); messages.Add(new("user", prompt.Input));
            var progress = new Progress<string>(_ => { if (!closed && busy) SetState("ChatGPT sta preparando la risposta…"); });
            string reply = await connection.SendAsync(model.Id, messages, delta => ((IProgress<string>)progress).Report(delta), cancellation.Token);
            if (closed) return;
            var parsed = AssistantEdits.Parse(snapshot, reply);
            history.Add(new("user", prompt.Input)); history.Add(new("assistant", reply));
            Append("Assistente", parsed.Explanation); request.Clear();
            if (parsed.HasReplacement)
            {
                proposal = parsed; originalColors.Machine = proposedColors.Machine = snapshot.Machine; originalColors.LatheSystem = proposedColors.LatheSystem = snapshot.LatheSystem;
                original.Text = snapshot.ContextText; proposed.Text = parsed.Replacement ?? "";
                comparison.Text = snapshot.Name + " · " + (snapshot.IsSelection ? "sostituzione della sola selezione" : "sostituzione del programma completo") + $" · righe {snapshot.StartLine:N0}–{snapshot.EndLine:N0}\nOriginale: {snapshot.ContextText.Length:N0} caratteri · Proposta: {parsed.Replacement?.Length ?? 0:N0} caratteri\n" + DifferenceSummary(snapshot.ContextText, parsed.Replacement ?? "");
                tabs.SelectedIndex = 1; SetState(parsed.HasChanges ? "Proposta pronta. Controlla il confronto, poi scegli Applica al programma." : "La proposta coincide con il testo originale: nessuna modifica da applicare.");
            }
            else SetState("Risposta pronta. Non sono state proposte modifiche al programma.");
        }
        catch (OperationCanceledException) { if (!closed) { Append("Assistente", "Richiesta interrotta. Nessuna modifica applicata."); SetState("Richiesta interrotta."); } }
        catch (Exception ex) { if (!closed) { Append("Assistente", "La richiesta non è stata completata con una proposta valida. Il programma non è stato modificato."); SetState(Friendly(ex), true); } }
        finally { cancellation?.Dispose(); cancellation = null; busy = false; if (!closed) RefreshCommands(); }
    }
    internal bool ApplyProposal()
    {
        if (busy || proposal?.HasChanges != true) return false;
        try
        {
            if (!apply(proposal)) { SetState("La proposta non è stata applicata. Il programma potrebbe essere cambiato, chiuso o non disponibile per la modifica. Aggiorna il contesto e chiedi una nuova proposta.", true); applyButton.IsEnabled = false; return false; }
            Append("Rama Edit", "Modifica applicata al programma originale. Puoi usare Annulla nell'editor e controllare la nuova simulazione.");
            proposal = null; SetState("Modifica applicata. Il salvataggio del file resta esplicito."); RefreshContext(); RefreshCommands(); return true;
        }
        catch (Exception ex) { SetState(Friendly(ex), true); applyButton.IsEnabled = false; return false; }
    }
}
