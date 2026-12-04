# TODO

- [x] Popolazione automatica dei bot per fasce: target per fascia, creazione/parcheggio automatico, parametri numerici/percentuali, tetti e piano livello 50 invariato.
- [ ] RvR in scioglimento: timeout + teleport al keep se il gruppo non arriva (il nudge lungo il path è stato aggiunto; manca la garanzia)
- [x] Revisione scelta keep da assaltare
- [x] Verificare la difesa a pattuglia dei gruppi e il terzo reame: arrivo al keep, combattimento, nessun posto individuale e incidenza sugli assedi.
- [ ] Revisione classi stealth
- [ ] Apertura dallo stealth dei bot stealth: stili degli assassini (Perforate Artery davanti, Backstab/Backstab II dietro, con il posizionamento dietro il bersaglio e l'annullamento delle difese come per i giocatori) e Critical Shot degli arcieri (abilità Longbow, solo da nascosto, con le condizioni del bersaglio e la scelta se restare nascosto dopo il colpo). Da fare dopo aver verificato che la 0.1.25 non abbia problemi grossi
- [ ] /duel — implementato; va fatto tuning.
- [x] Verificare i cap ai PR (punti reame) nei battleground
- [x] Dashboard web, versione mobile: aggiungere la voce di menu "Active Population" mostrando solo la prima tabella e il filtro reame.
- [x] Aggiornamento del client di gioco (oltre alla dashboard client): gestire le modifiche ai file di `runtime\client-opendaoc\app`
  - [x] Ambito: aggiornare solo i file gestiti dal progetto (patch, UI/mappe, art) e non il client base da 5 GB, che resta installato una volta; decidere se resta fuori dallo zip
  - [x] Manifest e hash separati da `runtime\dashboard-client`, con esclusione di file utente, log, configurazioni locali e `paths.dat`; versione/patch set distinto da dashboard e server
  - [x] Applicazione sicura: rilevare il client di gioco in esecuzione e aspettare/rifiutare, backup dei soli file cambiati, rollback, verifica SHA-256 dopo la copia, `game.dll` solo con hash guard
  - [x] Trasporto: scaricare solo i file cambiati, progresso, spazio disco, ripresa dei file grandi, log e comportamento con dashboard spenta
  - [x] Test: unitari su manifest/filtro/percorsi/esclusioni, integrazione su cartella finta, prova in gioco; aggiornare LAN-PLAY e WORKFLOW
- [ ] Raid di reame: Drago
- [ ] Raid di reame: RELIC
- [ ] Notifiche push server-dashboard su eventi prestabiliti (eventi configurabili lato server).
