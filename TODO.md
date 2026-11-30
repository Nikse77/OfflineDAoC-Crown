# TODO

- [ ] Gruppo RvR da 7: decidere se i 45 minuti devono valere sulla dimensione finale, non solo sul numero di candidati (l'ottavo può essere inutilizzabile per i limiti di ruolo)
- [ ] RvR in scioglimento: timeout + teleport al keep se il gruppo non arriva (il nudge lungo il path è stato aggiunto; manca la garanzia)
- [ ] Revisione scelta keep da assaltare
- [ ] Revisione assedi: job d'assedio per gruppo, non per bot. Oggi ogni membro idoneo prende uno slot individuale (ram/trebuchet/catapulta/ballista) e il gruppo si divide; il gruppo deve restare unito con le funzioni condivise.
  - [ ] Decidere A (un engine/post per gruppo, leader o crew leader designato, membri a supporto) oppure B (cap attuale, slot assegnati ai gruppi).
  - [ ] Decidere se i solo bot mantengono il job individuale.
  - [ ] Test: gruppo unito al keep, nessuno slot individuale per i membri, PvE invariato.
- [ ] Verificare il comportamento dei gruppi in difesa e del terzo reame: raccolta e marcia dei difensori (nella sessione 0.1.77 quasi sempre 0), intervento del terzo reame e sua incidenza sugli assedi.
- [ ] Revisione classi stealth
- [ ] Apertura dallo stealth dei bot stealth: stili degli assassini (Perforate Artery davanti, Backstab/Backstab II dietro, con il posizionamento dietro il bersaglio e l'annullamento delle difese come per i giocatori) e Critical Shot degli arcieri (abilità Longbow, solo da nascosto, con le condizioni del bersaglio e la scelta se restare nascosto dopo il colpo). Da fare dopo aver verificato che la 0.1.25 non abbia problemi grossi
- [ ] /duel
- [ ] Verificare i cap ai PR (punti reame) nei battleground
- [ ] Aggiornamento del client di gioco (oltre alla dashboard client): gestire le modifiche ai file di `runtime\client-opendaoc\app`
  - [ ] Ambito: aggiornare solo i file gestiti dal progetto (patch, UI/mappe, art) e non il client base da 5 GB, che resta installato una volta; decidere se resta fuori dallo zip
  - [ ] Manifest e hash separati da `runtime\dashboard-client`, con esclusione di file utente, log, configurazioni locali e `paths.dat`; versione/patch set distinto da dashboard e server
  - [ ] Applicazione sicura: rilevare il client di gioco in esecuzione e aspettare/rifiutare, backup dei soli file cambiati, rollback, verifica SHA-256 dopo la copia, `game.dll` solo con hash guard
  - [ ] Trasporto: scaricare solo i file cambiati, progresso, spazio disco, ripresa dei file grandi, log e comportamento con dashboard spenta
  - [ ] Test: unitari su manifest/filtro/percorsi/esclusioni, integrazione su cartella finta, prova in gioco; aggiornare LAN-PLAY e WORKFLOW
