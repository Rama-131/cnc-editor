# Simulazione fresatrice

La fresatrice usa un interprete ISO a tre assi e una rappresentazione del grezzo con altezza campionata lungo Z. Le impostazioni del grezzo, gli utensili e gli spostamenti delle origini appartengono al singolo documento. Il testo del programma e la trasmissione seriale non vengono modificati dalla simulazione.

## Ispezione del pezzo

La vista 3D usa superfici opache e nasconde correttamente utensile e percorsi dietro il materiale. Il grezzo non lavorato è metallico chiaro; le superfici lavorate sono azzurre, con pareti e bordi più scuri. I fori passanti restano aperti anche osservando il pezzo dal basso.

- Tasto sinistro premuto e trascinamento: rotazione 3D.
- Tasto destro, centrale oppure Maiusc + sinistro: spostamento della vista.
- Rotella: zoom; doppio clic oppure Centra: centratura.
- Pulsante ↻: ritorno alla vista 3D iniziale.
- Espandi/Affianca: vista del pezzo a tutta larghezza o accanto al programma.

La rotazione modifica la camera, mantenendo le superfici già calcolate. L'orientamento rimane durante la riproduzione e il riavvolgimento. Il percorso è inizialmente nascosto quando si mostra il pezzo lavorato e si può riattivare con Percorso; le parti dietro al materiale restano nascoste. Nei percorsi 3D molto estesi, oltre 80.000 tratti visivi dopo l'unione dei tratti allineati, il disegno dei soli percorsi può essere ridotto con indicazione esplicita: programma, asportazione e righe eseguite restano completi.

## Codici del percorso

- G0/G1; G2/G3 con centro I/J/K oppure raggio R positivo/negativo, cerchi completi ed eliche; piani G17/G18/G19.
- G20/G21, G90/G91 e centri G90.1/G91.1. Le dimensioni del grezzo e degli utensili si inseriscono sempre in millimetri.
- G54–G59 e G54.1 P1–P300. La prima origine non configurata viene usata come riferimento locale. Per sovrapporre lavorazioni con origini diverse sullo stesso grezzo occorre compilare gli spostamenti reali: quando mancano, l'asportazione viene sospesa per i percorsi non collocabili.
- G10 L2 P1–P6 imposta G54–G59; G52 e G92 applicano traslazioni locali in un blocco separato.
- G28/G30/G53 vengono riconosciuti. Lo zero macchina non coincide necessariamente con lo zero pezzo: il ritorno macchina non viene inventato e la posizione degli assi interessati diventa sconosciuta. La geometria riprende dopo G90 G0 con quote assolute degli assi interessati. Per G28/G30 il punto intermedio programmato viene rappresentato quando determinabile.
- G43/G44 richiedono H e mostrano la traiettoria della punta nelle quote programmate. La tabella correttori del controllo, le corse del mandrino e la sua struttura non vengono simulate.
- T preseleziona l'utensile; M6 lo rende attivo. Un successivo T senza M6 non cambia il diametro usato sul grezzo.
- G40/G41/G42: G41/G42 richiedono D e mostrano il **profilo nominale**; la compensazione raggio reale del controllo non viene applicata. Per questi tratti e per il tratto di annullamento G40 l'asportazione viene sospesa e segnalata.
- G4, G9, G61/G64, F/S e le normali funzioni mandrino/refrigerante vengono riconosciuti; accelerazioni, tempi reali, sincronizzazione e organi macchina non vengono calcolati.
- M0/M1 vengono annotati e l'anteprima prosegue. M2/M30 terminano la simulazione, anche se affiancati ad altri comandi riconosciuti.

## Cicli e sottoprogrammi

G81/G82/G83/G85/G86/G89, G73 e la geometria di maschiatura G74/G84. R e profondità restano modali; G98 torna al piano iniziale, G99 al piano R. In G91, R è riferito al piano iniziale e la profondità è riferita a R; L ripete le posizioni incrementali. L0 imposta il ciclo senza eseguire il primo foro. G80 oppure G0/G1/G2/G3 annullano il ciclo.

G83 usa Q costante e scarica al piano R. G73 usa una ritrazione rompitruciolo convenzionale fino a 1 mm, segnalata nei dettagli: il valore reale dipende dalle impostazioni del controllo. Formati a passo variabile I/J/K, cicli G76/G77/G87/G88 e varianti proprietarie richiedono dati ulteriori e interrompono l'anteprima. Le soste P sono riconosciute, ma non aggiungono una simulazione temporale. Maschiatura e orientamento mandrino sono rappresentati geometricamente, senza verifica del sincronismo.

I cicli nei piani G18/G19 sono rappresentati nel percorso, ma non asportano materiale perché il grezzo usa un utensile verticale lungo Z.

M98 Pn Lm richiama un sottoprogramma On presente nello stesso testo; M99 ritorna al chiamante. I numeri O devono essere univoci; i file esterni non vengono caricati automaticamente. M99 nel principale termina una sola anteprima, senza ripetizione continua. La sintassi Fanuc con ripetizioni codificate nelle cifre alte di P, i salti M99 P e le macro non sono interpretati.

## Limiti espliciti

Il modello del grezzo è adatto a fresatura verticale a tre assi. Non rappresenta sottosquadri, cavità laterali chiuse, staffaggi, portautensili o cinematica a 4/5 assi. La risoluzione scelta determina i dettagli visibili: non è una misura metrologica. Il rilevamento dei numeri T non può determinare automaticamente diametri e forme reali; devono essere inseriti dall'operatore.

Macro (#, espressioni, IF/WHILE/GOTO), G65, rotazioni/inclinazioni, assi rotativi e comandi di movimento non gestiti interrompono l'anteprima conservando il tratto già calcolato. Non vengono ignorati per far apparire completo un pezzo sbagliato.

L'espansione è limitata a 500.000 segmenti, 2.000.000 blocchi eseguiti, 16 richiami annidati, 10.000 ripetizioni e 10.000 affondi per foro. Un limite raggiunto viene segnalato come anteprima parziale. Il calcolo può essere annullato quando cambia il documento.

La simulazione è un aiuto alla lettura del programma: la conformità allo specifico controllo deve essere verificata con i dati macchina e il programma reale.

## Riferimenti di implementazione

- [Haas: G28, ritorno al riferimento macchina](https://www.haascnc.com/service/codes-settings.type%3Dgcode.machine%3Dmill.value%3DG28.html).
- [Haas: codici G fresatrice e cicli](https://www.haascnc.com/service/online-operator-s-manuals/mill-operator-s-manual/mill---g-codes.html).
- [Haas: M98 e ripetizioni L](https://www.haascnc.com/service/codes-settings.type%3Dmcode.machine%3Dmill.value%3DM98.html).
- [LinuxCNC: piani, coordinate, archi e cicli ISO](https://linuxcnc.org/docs/html/gcode/g-code.html).
