# Assistente ChatGPT in Rama Edit

L'assistente è facoltativo e usa il tuo account ChatGPT per spiegare il programma aperto o proporre una modifica. Editor, simulazione e comunicazione seriale continuano a funzionare anche senza un account o senza Internet.

## Utilizzo

1. Apri un programma in **Scrittura / Simulazione**. Se vuoi lavorare su poche righe, selezionale nell'editor.
2. Premi **Assistente AI**, poi **Accedi con ChatGPT**. Completa l'accesso nella pagina ufficiale di OpenAI aperta nel browser e torna a Rama Edit.
3. Scegli un modello tra quelli disponibili per il tuo account e controlla il contesto indicato: **solo selezione** o **programma completo**. **Aggiorna dal programma** aggiorna il contesto visibile.
4. Scrivi la richiesta e premi **Invia**. **Interrompi** annulla l'attesa; non applica modifiche parziali.
5. Leggi la risposta e il confronto tra originale e proposta. Se vuoi accettarla, premi **Applica al programma**. La modifica si può annullare con **Annulla** e la simulazione viene ricalcolata. Il salvataggio e l'invio alla CNC richiedono i rispettivi comandi.

Controlla sempre il risultato della simulazione e il programma prima dell'uso in macchina. Le risposte AI possono contenere errori; l'assistente non verifica attrezzaggio, collisioni complete o configurazione reale della CNC. Un limite del simulatore non dimostra che un codice CNC sia errato.

## Dati e account

- Al momento di **Invia**, Rama Edit comunica a OpenAI la richiesta, il testo scelto, il nome del documento, le impostazioni del tipo di macchina e i dettagli della simulazione. Le richieste successive nella stessa chat comprendono anche i messaggi precedenti. **Nuova chat** elimina questo contesto dalla conversazione locale; cambiando programma il contesto viene azzerato.
- Aprire l'assistente o collegare l'account non invia automaticamente il programma. Dopo l'accesso viene consultato l'elenco dei modelli disponibili.
- Non vengono importate le conversazioni o le memorie del sito ChatGPT. La chat dell'assistente rimane nella finestra aperta e non viene salvata su disco.
- Le credenziali sono conservate separatamente nella cartella dati locale di Rama Edit, cifrate con la protezione dell'utente Windows. Non vengono lette le credenziali di Codex e non vengono incluse credenziali nell'installer o nel repository. **Esci** rimuove il collegamento locale e prova a revocare la sessione presso OpenAI; se la revoca online non riesce viene indicato nel messaggio.
- Il piano e i limiti dell'account regolano l'utilizzo. Non esiste un passaggio automatico a una chiave API o a fatturazione API separata. Il servizio OpenAI può richiedere un account idoneo o limitare modelli e accesso.

Per evitare invii incompleti, il contesto di una richiesta è limitato a 120.000 caratteri e non viene troncato automaticamente. Per file più grandi scegli una selezione. Questo limite riguarda solo l'assistente: il limite di apertura dell'editor rimane 64 MB.

Una proposta è collegata al documento originale e all'intero testo presente al momento della richiesta. Se quel testo cambia, anche fuori dalla selezione, occorre richiedere una nuova proposta. Il cambio di scheda non trasferisce la proposta a un altro programma.

## Integrazione e verifiche

Questa integrazione usa **Sign in with ChatGPT per applicazioni locali / open source** e le sole API pubbliche documentate. La distribuzione come servizio remoto o funzionalità commerciale richiede di verificare le modalità previste da OpenAI; questa implementazione è predisposta per l'uso personale locale richiesto.

Le verifiche automatiche usano account, risposte e collegamenti simulati: non accedono a un account reale e non consumano richieste del piano. Coprono la separazione selezione / programma, le risposte incomplete, il rifiuto di proposte obsolete, l'applicazione sul documento giusto e la cronologia Annulla.

Documentazione ufficiale: [accesso da app locali](https://developers.openai.com/siwc/token-sharing-open-source/sign-in), [modelli e richieste](https://developers.openai.com/siwc/token-sharing-open-source/models-and-inference), [uso del piano in altre app](https://help.openai.com/en/articles/20001542-using-your-chatgpt-plan-in-other-apps-and-sites).
