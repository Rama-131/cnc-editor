Aggiornamento **Rama Edit 0.2.43 per Windows**.

- Vista 3D del pezzo ricostruita con superfici completamente opache e corretta visibilità delle parti nascoste: il percorso non attraversa visivamente il materiale. Grezzo metallico chiaro, lavorazioni azzurre, pareti e bordi più scuri.
- Rotazione con il tasto sinistro del mouse, spostamento con destro/centrale o Maiusc + sinistro e zoom con rotella. Centratura con doppio clic e ritorno alla vista iniziale con ↻.
- Espandi/Affianca per osservare il pezzo più grande e tornare al programma. Orientamento conservato durante riproduzione e riavvolgimento.
- Rotazione della camera senza ricalcolare il grezzo; superfici costruite in background e riutilizzate per mantenere fluida l'ispezione.
- Percorso inizialmente nascosto sul pezzo lavorato e riattivabile; scelta conservata per ogni scheda. I programmi senza grezzo mantengono il proprio percorso visibile.

- Vista dall'alto XY: superficie del pezzo disegnata senza bordi sfumati tra celle, per distinguere chiaramente cave e fori anche nelle finestre compatte.

- Programmi CAM grandi: i tratti lineari consecutivi allineati vengono calcolati insieme senza cambiare la geometria. Verificata una sfacciatura da oltre 50.000 movimenti anche con fresa da 50 mm, conservando il risultato completo e il riavvolgimento per riga.
- Più spazio al disegno nelle finestre compatte: stato sintetico, dettagli completi consultabili, coordinate più compatte e inquadratura adattata.

- Simulatore fresatrice ISO a 3 assi ampliato: G28/G30/G53 con ripresa dalle quote assolute, G43/G44 H, origini pezzo, G52/G92/G10 L2, archi/eliche e centri assoluti o incrementali.
- Cicli di foratura G73/G74/G81/G82/G83/G84/G85/G86/G89, modalità G98/G99, ripetizioni L e sottoprogrammi locali M98/M99 con limiti di esecuzione.
- **Grezzo e utensili**: dimensioni e posizione del blocco, utensili T ricavati dal programma, diametro e lunghezza tagliente reali, fresa piana, sferica o punta. Impostazioni separate per ogni scheda e conservate nella sessione.
- **Pezzo lavorato**: asportazione progressiva del materiale su una superficie campionata, visualizzazione 3D/XY e riavvolgimento della lavorazione. Percorso sovrapponibile o nascondibile.
- Segnalazioni di rapido nel materiale residuo campionato, utensile mancante, lunghezza insufficiente e calcolo parziale. Nessuna dimensione utensile inventata.
- Calcolo in background cancellabile e disegno del percorso memorizzato per mantenere reattivo l'editor.

La simulazione del grezzo riguarda utensili verticali a tre assi e una superficie a celle. Non rappresenta sottosquadri, attrezzature o collisioni complete della macchina. G41/G42 mostrano il percorso nominale, sospendendo l'asportazione nei tratti compensati. Macro, assi rotativi e cicli specifici non implementati sono segnalati alla riga interessata; il pezzo viene indicato come parziale. Vedere MILLING.md per i formati e i limiti.

Chiudere Rama Edit e installare RamaEdit-Setup-0.2.43-x64.exe sopra la versione precedente. Impostazioni conservate.

Versione di prova non firmata digitalmente.
