Aggiornamento **Rama Edit 0.2.40 per Windows**.

- Simulatore fresatrice ISO a 3 assi ampliato: G28/G30/G53 con ripresa dalle quote assolute, G43/G44 H, origini pezzo, G52/G92/G10 L2, archi/eliche e centri assoluti o incrementali.
- Cicli di foratura G73/G74/G81/G82/G83/G84/G85/G86/G89, modalità G98/G99, ripetizioni L e sottoprogrammi locali M98/M99 con limiti di esecuzione.
- **Grezzo e utensili**: dimensioni e posizione del blocco, utensili T ricavati dal programma, diametro e lunghezza tagliente reali, fresa piana, sferica o punta. Impostazioni separate per ogni scheda e conservate nella sessione.
- **Pezzo lavorato**: asportazione progressiva del materiale su una superficie campionata, visualizzazione 3D/XY e riavvolgimento della lavorazione. Percorso sovrapponibile o nascondibile.
- Segnalazioni di rapido nel materiale residuo campionato, utensile mancante, lunghezza insufficiente e calcolo parziale. Nessuna dimensione utensile inventata.
- Calcolo in background cancellabile e disegno del percorso memorizzato per mantenere reattivo l'editor.

La simulazione del grezzo riguarda utensili verticali a tre assi e una superficie a celle. Non rappresenta sottosquadri, attrezzature o collisioni complete della macchina. G41/G42 mostrano il percorso nominale, sospendendo l'asportazione nei tratti compensati. Macro, assi rotativi e cicli specifici non implementati sono segnalati alla riga interessata; il pezzo viene indicato come parziale. Vedere MILLING.md per i formati e i limiti.

Chiudere Rama Edit e installare RamaEdit-Setup-0.2.40-x64.exe sopra la versione precedente. Impostazioni conservate.

Versione di prova non firmata digitalmente.
