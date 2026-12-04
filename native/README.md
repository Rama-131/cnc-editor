# Rama Edit per Windows

Applicazione nativa in C#/.NET 10 e WPF, con editor AvalonEdit e porte COM gestite da Windows. Editor, simulazione e porte COM funzionano offline; l'assistente ChatGPT facoltativo richiede Internet. L'installer comprende il runtime .NET. La versione web resta disponibile allo stesso indirizzo.

## Assistente ChatGPT

In **Scrittura / Simulazione**, apri **Assistente AI → Accedi con ChatGPT** e completa l'accesso nella pagina ufficiale aperta nel browser. Per questo uso personale sul PC viene utilizzato il tuo piano ChatGPT, con i modelli e i limiti disponibili sul tuo account; non occorre inserire una chiave API. [Guida all'assistente](ASSISTANT.md).

Scegli il programma completo o la selezione, scrivi la richiesta e premi **Invia**. Il confronto mostra originale e proposta; **Applica al programma** esegue una sola modifica annullabile e aggiorna la simulazione. File e trasmissione alla CNC restano comandi espliciti. Le proposte vengono rifiutate se il documento originale è stato chiuso o modificato nel frattempo.

## Installazione e blocco di Windows 11

La versione EXE 0.2.2 non è firmata. Su Windows 11 con **Controllo intelligente delle app** attivo, Windows può impedirne completamente l'avvio. Anche lo ZIP contiene un eseguibile non firmato: non costituisce una soluzione al blocco.

Le versioni di prova successive vengono pubblicate solo con un incremento esplicito della versione o una richiesta manuale; restano non firmate e non risolvono il blocco. L’aggiornamento corrente è [Rama Edit 0.2.43](https://github.com/Rama-131/cnc-editor/releases/tag/windows-v0.2.43). Per l'autore privato in Italia è predisposto il [percorso Microsoft Store](store/README.md): serve ancora registrare e verificare l'autore, ottenere l'identità dell'app e completare la certificazione Microsoft. Il pacchetto di sola verifica tecnica non è installabile e non risolve il problema. Nel frattempo rimane disponibile la versione web.

## Funzioni

- Pezzo 3D opaco con corretta visibilità delle superfici nascoste, grezzo chiaro e lavorazioni azzurre. Rotazione col tasto sinistro, spostamento con destro/centrale o Maiusc + sinistro, zoom con rotella. Espandi/Affianca per ispezionare il pezzo più grande; pulsante ↻ per la vista iniziale. La camera ruota senza ricostruire il materiale e conserva l'orientamento durante la riproduzione.

- Simulazione fresatrice ampliata con **Grezzo e utensili**: blocco rettangolare, posizione rispetto allo zero, utensili T con diametro e lunghezza reali, fresa piana, sferica e punta. **Pezzo lavorato** mostra la rimozione progressiva del materiale in 3D o XY, con riavvolgimento, percorso sovrapponibile, origini configurabili e impostazioni conservate per ogni scheda. Calcolo in background cancellabile e percorso grafico memorizzato. G28/G30/G53 non bloccano la fresatrice; riconosciuti G43/G44 H, cicli di foratura comuni e sottoprogrammi locali M98/M99. [Formati e limiti fresatrice](MILLING.md).

- Pulsante Colori con pallino multicolore sfumato, bordo chiaro e riflesso delicato.

- Finestra ridimensionabile fino a 420 punti di larghezza, per affiancamento a metà schermo. Intestazione e comandi file vanno a capo nelle finestre strette.

- Ricezione: attesa predefinita 10 secondi; tempi finiti inferiori vengono portati a 10, tempi più lunghi e modalità manuale conservati. Messaggio esplicito alla scadenza per inattività e dati acquisiti conservati.
- Titolo Ricezione verde e Trasmissione blu, abbinati alle frecce laterali.

- Pagina attiva sempre riconoscibile nella barra laterale: cornice verde tenue leggermente più sottile e sfondo evidenziato su Scrittura, Invia o Ricevi, anche dopo aver cliccato nel testo.

- Dati ricevuti rimosso dalla barra di Trasmissione.

- Pulsanti laterali su tre righe: CNC, freccia blu piena verso alto, INVIA; RICEVI, freccia verde piena verso basso, PC.

- Utensile precedente e Prossimo utensile anche in Trasmissione, dopo Collega/Disconnetti porta. Frecce rosse e verdi con tratto più spesso in entrambe le pagine.

- Passaggio diretto tra Scrittura / Simulazione e Trasmissione senza ricalcolare il programma invariato. Colori, simulazione, cursore e selezione vengono conservati.

- Invia intervallo: scelta delle righe iniziale e finale comprese, anteprima e invio con i parametri della macchina. Il documento originale resta intero; lo stato trasmissione riporta le righe scelte.

- Apertura di file fino a 64 MB con colori e simulazione attivi anche oltre 2 MB. Le funzionalità e la palette personalizzata restano disponibili.

- Annulla e Ripristina si disabilitano e diventano attenuati quando la cronologia del file attivo non contiene operazioni disponibili. Lo stato segue le modifiche e il cambio di scheda.

- Menu del clic destro sul testo con Seleziona tutto, Copia e Incolla. La selezione viene conservata per Copia; Incolla usa la cronologia Annulla/Ripristina ed è disabilitato in ricezione e senza documenti aperti.

- Icona Apri con cartella gialla e icone Salva/Salva con nome con dischetto blu classico, mantenendo le etichette dei pulsanti.
- Intestazione a tutta larghezza, con Rama Edit, versione, pagina e comandi file allineati verso il bordo sinistro della finestra.
- Barra laterale senza la R verde: pulsante Scrittura allineato alle schede file, INVIA allineato ai tasti funzione e INVIA/RICEVI della stessa altezza. Allineamenti adattati al ridimensionamento della finestra.
- Versione del software visibile accanto a Rama Edit e nella barra del titolo, ricavata automaticamente dall’app installata.
- Editor a schede, scheda attiva blu, nuovi programmi TXT, chiusura con protezione delle modifiche e cronologia separata per documento.
- Pulsante Apri più largo con freccia per gli ultimi 20 file aperti, conservati tra le sessioni e con cartella visibile per distinguere nomi uguali. Apri file multipli da Questo PC, trascina file nella finestra, Salva e Salva con nome tramite finestre Windows, stampa del programma completo o della lista utensili.
- Colori nella barra superiore con campioni visibili, selettore Windows e anteprima. Palette ISO dalle foto di riferimento: rapido giallo, lineare turchese, G2 azzurro, G3 blu, commenti verdi e testo chiaro su sfondo scuro. I colori corrispondono nel testo e nel disegno, anche sui blocchi modali. Testo, sfondo e selezione sono personalizzabili; resta disponibile la colorazione per codici G/M. Descrizioni G/M al passaggio del mouse.
- Aggiungi spazi, imposta valori F/S (anche nella selezione), trova precedente/successivo, sostituisci, ricerca con parola intera/maiuscole/espressioni regolari e navigazione dei cambi utensile.
- Lista utensili con descrizioni, correttori e preselezioni, esportabile in TXT e stampabile.
- Anteprima geometrica fresatrice/tornio, piani 3D/XY/XZ/YZ, X a diametro o raggio, avanzamento con evidenziazione della riga, zoom con rotella e trascinamento, origine attiva G54–G59 e G10 P0.
- Interprete tornio Fanuc ampliato: G32/G33/G34, G50, G70–G76, G81–G89 e cicli modali G90/G92/G94. Profili tipo I esterni/interni con archi, angoli A, raccordi R e smussi C ortogonali. Modalità separata per ISO G90/G91 con cicli G77/G78/G79. G28/G30/G53 riconosciuti con omissione esplicita dei tratti macchina non determinabili. G41/G42 mostrano il profilo nominale senza compensazione della punta. [Formati e limiti Fanuc](FANUC.md). Il pulsante Dettagli elenca codici, note e limitazioni del programma; le funzioni non supportate interrompono l’anteprima conservando la parte già calcolata.
- Pagine Trasmissione e Ricezione con testo a tutta larghezza e comandi nella barra superiore. A fine ricezione, apertura automatica in una nuova scheda attiva di Scrittura / Simulazione, modificabile e ancora da salvare. Apri in scrittura recupera anche una ricezione precedente. Filtri e trigger, timeout, arresto e recupero del testo dopo un errore. Il profilo Biglia S131 omette le righe vuote, normalizza i fine riga in CR/LF e rimuove DC2/DC4, conservando il testo dei blocchi e gli spazi nei commenti.
- Configuratore macchine con schede Porta, Trasmissione, Ricezione, Directory e Info versione. Profili locali importabili/esportabili in JSON. Sono incluse le sette configurazioni MCH già fornite.
- Nella pagina Trasmissione i comandi sono adiacenti: Macchina, COM, INVIA PROGRAMMA blu, Collega/Disconnetti porta, Dati ricevuti, Aggiungi spazi, Crea lista utensili e Aggiorna porte. AVVIA RICEZIONE verde rimane a sinistra nella pagina Ricezione.
- Porte COM reali, parità, bit dati/stop, DTR/RTS, handshake RTS/CTS e XON/XOFF anche combinati e con caratteri configurabili. L'invio viene avviato dall'utente dopo la scelta di macchina e porta.
- Trasmissione con coda limitata e attesa dello svuotamento del driver, pausa XON/XOFF e CTS rispettati insieme. Il timeout zero resta illimitato. La verifica degli errori di parità ricevuti è separata dal formato della parità: i profili MCH forniti usano USEPARITY=0. Frame, overflow e altri errori restano bloccanti. Dati ricevuti conserva il motivo originale, parametri e segnali di flusso; non modifica il programma.
- Pannello Stato trasmissione aperto automaticamente all’invio: macchina, porta, file, parametri, byte, percentuale, tempo e attese XON/XOFF o CTS. Registro aggiornato durante il trasferimento, copia dei dettagli e interruzione. Il pannello resta consultabile al termine e si riapre in caso di errore. La X a destra, più grande e rosso acceso, chiude completamente il riquadro dopo il termine o l’interruzione dell’invio.
- Ripristino della sessione e delle impostazioni da %LOCALAPPDATA%\Rama Edit. Il salvataggio dei file sul disco resta esplicito.

Dal primo avvio della versione 0.2.6 viene applicata la nuova palette ISO. L’eventuale palette precedente è conservata in palette-before-iso-reference.json nella cartella dei dati locali. Le personalizzazioni effettuate dopo l’aggiornamento vengono mantenute ai successivi avvii.

Le impostazioni modificate nel browser non sono accessibili automaticamente all'app nativa. Le sette macchine di partenza sono incluse; i cambi successivi si impostano nel configuratore nativo o si importano da un JSON con lo schema machines della versione web.

L'anteprima tornio rappresenta percorsi geometrici. La fresatrice offre anche asportazione con utensili verticali su una griglia di altezze: dimensioni utensile e grezzo devono essere configurate. Non sono rappresentati sottosquadri, portautensili, attrezzature o collisioni complete della macchina. G41/G42 mostrano il profilo nominale e sospendono l'asportazione nei tratti compensati. Macro, assi rotativi e cicli specifici non implementati interrompono l'anteprima con indicazione esplicita della riga e del risultato parziale. L'invio conferma la scrittura sulla porta e non la ricezione effettiva sulla CNC.

## Compilazione e verifiche

Su Windows con SDK .NET 10:

    dotnet run --project native/RamaEdit.Core.Tests -c Release
    dotnet run --project native/RamaEdit.Windows
    dotnet publish native/RamaEdit.Windows -c Release -r win-x64 --self-contained true -o native/artifacts/win-x64

Il motore C# viene confrontato, segmento per segmento e passo per passo, con 25 programmi della versione TypeScript. I test coprono anche formattazione, utensili, filtri di ricezione, delimitatori ASCII e attesa XON con una porta simulata. La compilazione WPF può essere verificata su Linux con EnableWindowsTargeting; l'interfaccia viene eseguita e controllata dal workflow Windows, anche dopo un'installazione silenziosa. I risultati e le schermate sono allegati alla relativa esecuzione GitHub Actions.

Il workflow .github/workflows/windows.yml genera installer, ZIP portatile e SHA256 e li conserva come artefatti di test. Le release di prova richiedono una modifica esplicita della versione o la richiesta manuale; questi file non risolvono il blocco di Controllo intelligente delle app. La verifica MSIX usa un’identità tecnica e non produce un pacchetto installabile. Per ricompilare manualmente, apri **Actions → Rama Edit · Windows nativo → Run workflow**.

I dati iniziali e i casi di confronto si aggiornano dalla radice del repository con:

    npx vite-node scripts/export-native-data.ts
