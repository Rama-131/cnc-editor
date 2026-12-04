using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace RamaEdit.Windows;

internal static class AssistantSmoke
{
    internal static async Task Run(Action<bool, string> check, Action<FrameworkElement, string> shot)
    {
        var editor = new MainWindow(true); editor.Show(); AssistantWindow? assistant = null;
        try
        {
            editor.NewDocument();
            const string source = "G90 G54\r\nT1 M6\r\nG0 X0 Y0 Z5\r\nG1 X10 F100\r\nM30\r\n";
            const string selected = "G1 X10 F100\r\n";
            editor.Editor.Text = source; editor.Editor.Select(source.IndexOf(selected, StringComparison.Ordinal), selected.Length);
            editor.RebuildSimulation(); await editor.WaitForSimulationAsync();
            var originalDocument = editor.Documents[^1];
            var fake = new FakeConnection(); assistant = editor.CreateAssistantWindow(fake); assistant.Show();
            await editor.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            assistant.RequestBox.Text = "Porta l'avanzamento della selezione a F800.";
            await assistant.SendRequestAsync();
            check(fake.Sends == 0 && !assistant.ApplyEnabled && assistant.StatusText.Contains("Accedi"), "Assistente AI: nessun programma inviato prima dell'accesso e dell'azione Invia");
            await assistant.ConnectForTestAsync();
            check(fake.Connects == 1 && fake.ModelLoads >= 1 && fake.Sends == 0 && assistant.UseSelection.IsChecked == true, "Account ChatGPT e modelli configurati con collegamento di prova, senza richieste AI o dati CNC automatici");
            fake.Reply = Reply("Avanzamento portato a F800 nella sola selezione.", "G1 X10 F800\n");
            assistant.RequestBox.Text = "Porta l'avanzamento della selezione a F800.";
            await assistant.SendRequestAsync();
            check(fake.Sends == 1 && fake.LastMessages![0].Role == "developer" && fake.LastMessages.Last().Content.Contains("G1 X10 F100") && !fake.LastMessages.Last().Content.Contains("M30"), "Solo la selezione scelta viene inclusa nel contesto della richiesta");
            check(editor.Editor.Text == source && assistant.ApplyEnabled && assistant.ProposedText == "G1 X10 F800\r\n", "Risposta completa mostrata come confronto, CRLF conservati e programma originale non modificato automaticamente");
            shot(assistant, "assistente-chatgpt-proposta-selezione");
            check(assistant.ApplyProposal() && editor.Editor.Text == source.Replace("F100", "F800") && originalDocument.Model.Dirty, "Applica AI usa il documento originale e registra una modifica esplicita ancora da salvare");
            editor.Editor.Undo(); editor.RebuildSimulation(); await editor.WaitForSimulationAsync();
            check(editor.Editor.Text == source, "La modifica AI è annullabile con una sola operazione nell'editor");

            assistant.UseSelection.IsChecked = false;
            fake.Reply = Reply("Il programma usa quote assolute G90 e origine G54.", null);
            assistant.RequestBox.Text = "Spiega il programma completo."; await assistant.SendRequestAsync();
            check(fake.LastMessages!.Last().Content.Contains("M30") && !assistant.ApplyEnabled && editor.Editor.Text == source && assistant.ChatText.Contains("quote assolute"), "Programma completo scelto esplicitamente; risposta informativa senza proposta non abilita Applica");

            editor.Editor.Select(source.IndexOf(selected, StringComparison.Ordinal), selected.Length); assistant.UseSelection.IsChecked = true;
            fake.Reply = Reply("Avanzamento portato a F500.", "G1 X10 F500\n");
            assistant.RequestBox.Text = "Imposta F500."; await assistant.SendRequestAsync();
            editor.Editor.Document.Insert(0, "(MODIFICA MANUALE)\r\n"); string manuallyChanged = editor.Editor.Text;
            check(!assistant.ApplyProposal() && editor.Editor.Text == manuallyChanged && !assistant.ApplyEnabled, "Proposta AI obsoleta rifiutata se il programma cambia dopo la richiesta");
            editor.Editor.Undo(); editor.RebuildSimulation(); await editor.WaitForSimulationAsync();

            editor.Editor.Select(source.IndexOf(selected, StringComparison.Ordinal), selected.Length);
            fake.Block = true; assistant.RequestBox.Text = "Prepara un'altra modifica.";
            var pending = assistant.SendRequestAsync();
            ButtonByName(assistant, "Interrompi")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await pending.WaitAsync(TimeSpan.FromSeconds(3)); fake.Block = false;
            check(fake.Cancelled && assistant.RequestBox.IsEnabled && !assistant.ApplyEnabled && editor.Editor.Text == source, "Richiesta AI interrotta: controlli ripristinati e nessuna modifica applicata");

            fake.Reply = Reply("Avanzamento portato a F400.", "G1 X10 F400\n");
            editor.Editor.Select(source.IndexOf(selected, StringComparison.Ordinal), selected.Length);
            assistant.RequestBox.Text = "Imposta F400."; await assistant.SendRequestAsync();
            editor.NewDocument(); var otherDocument = editor.Documents[^1];
            check(assistant.ApplyProposal() && editor.Editor.Text == source.Replace("F100", "F400") && otherDocument.Text.Text.Length == 0, "Cambio scheda: la proposta si applica al suo documento originale, senza scrivere nella nuova scheda");
            editor.Editor.Undo(); editor.RebuildSimulation(); await editor.WaitForSimulationAsync();
            editor.Editor.Select(source.IndexOf(selected, StringComparison.Ordinal), selected.Length);
            fake.Reply = Reply("Avanzamento portato a F300.", "G1 X10 F300\n");
            assistant.RequestBox.Text = "Imposta F300."; await assistant.SendRequestAsync();
            originalDocument.Model.Dirty = false; await editor.CloseDocument(originalDocument); string remaining = editor.Editor.Text;
            check(!assistant.ApplyProposal() && editor.Editor.Text == remaining, "Documento originale chiuso: la proposta non viene applicata a un altro programma");
            int beforeLargeContext = fake.Sends;
            editor.Editor.Text = new string('A', RamaEdit.Core.AssistantEdits.MaxContextCharacters + 1);
            assistant.UseSelection.IsChecked = false; assistant.RequestBox.Text = "Spiega tutto questo programma.";
            await assistant.SendRequestAsync();
            check(fake.Sends == beforeLargeContext && assistant.StatusText.Contains("contesto supera"), "Programma troppo lungo per il contesto AI: richiesta fermata prima dell'invio, senza troncamento automatico");
        }
        finally { assistant?.Close(); editor.Close(); }
    }
    static string Reply(string explanation, string? replacement) => JsonSerializer.Serialize(new { explanation, replacement });
    static Button? ButtonByName(DependencyObject root, string name)
    {
        if (root is Button button && AutomationProperties.GetName(button) == name) return button;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) if (ButtonByName(VisualTreeHelper.GetChild(root, i), name) is { } child) return child;
        return null;
    }
    sealed class FakeConnection : IChatGptConnection
    {
        public bool IsConnected { get; private set; }
        public string? AccountDisplayName => IsConnected ? "Account di prova" : null;
        public int Connects, ModelLoads, Sends;
        public bool Block, Cancelled;
        public string Reply = "";
        public IReadOnlyList<ChatGptMessage>? LastMessages;
        public Task ConnectAsync(CancellationToken cancellationToken = default) { cancellationToken.ThrowIfCancellationRequested(); Connects++; IsConnected = true; return Task.CompletedTask; }
        public Task DisconnectAsync(CancellationToken cancellationToken = default) { IsConnected = false; return Task.CompletedTask; }
        public Task<IReadOnlyList<ChatGptModel>> GetModelsAsync(CancellationToken cancellationToken = default) { ModelLoads++; return Task.FromResult<IReadOnlyList<ChatGptModel>>([new("test-model", "Modello di prova")]); }
        public async Task<string> SendAsync(string model, IReadOnlyList<ChatGptMessage> history, Action<string>? onDelta = null, CancellationToken cancellationToken = default)
        {
            if (!IsConnected) throw new InvalidOperationException("Account non collegato."); Sends++; LastMessages = history.ToArray();
            if (Block) { try { await Task.Delay(Timeout.Infinite, cancellationToken); } catch (OperationCanceledException) { Cancelled = true; throw; } }
            onDelta?.Invoke(Reply); cancellationToken.ThrowIfCancellationRequested(); return Reply;
        }
    }
}
