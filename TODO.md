# TODO

- [ ] Gruppo RvR da 7: decidere se i 45 minuti devono valere sulla dimensione finale, non solo sul numero di candidati (l'ottavo può essere inutilizzabile per i limiti di ruolo)
- [ ] RvR in scioglimento: timeout + teleport al keep se il gruppo non arriva (il nudge lungo il path è stato aggiunto; manca la garanzia)
- [ ] Revisione scelta keep da assaltare
- [ ] Revisione classi stealth
- [ ] Apertura dallo stealth dei bot stealth: stili degli assassini (Perforate Artery davanti, Backstab/Backstab II dietro, con il posizionamento dietro il bersaglio e l'annullamento delle difese come per i giocatori) e Critical Shot degli arcieri (abilità Longbow, solo da nascosto, con le condizioni del bersaglio e la scelta se restare nascosto dopo il colpo). Da fare dopo aver verificato che la 0.1.25 non abbia problemi grossi
- [ ] Definire come i bot di livello 50 scelgono il proprio equipaggiamento (anche in base ai bonus delle abilità, ora contati dal calcolatore)
- [ ] /duel
- [ ] Riportare le immunità ai tempi originali (verificare e ripristinare le durate originali DAoC, in particolare dopo mez, stun e root)
- [ ] Verificare i cap ai PR (punti reame) nei battleground
- [ ] Allineare i battleground alle regole di movimento e morte della frontiera (gruppo insieme, morti al portal keep, ritorno a fine evento); per ora restano come oggi, senza muster separato
- [ ] Aggiornamento del client di gioco (oltre alla dashboard client): gestire le modifiche ai file di `runtime\client-opendaoc\app`
  - [ ] Ambito: aggiornare solo i file gestiti dal progetto (patch, UI/mappe, art) e non il client base da 5 GB, che resta installato una volta; decidere se resta fuori dallo zip
  - [ ] Manifest e hash separati da `runtime\dashboard-client`, con esclusione di file utente, log, configurazioni locali e `paths.dat`; versione/patch set distinto da dashboard e server
  - [ ] Applicazione sicura: rilevare il client di gioco in esecuzione e aspettare/rifiutare, backup dei soli file cambiati, rollback, verifica SHA-256 dopo la copia, `game.dll` solo con hash guard
  - [ ] Trasporto: scaricare solo i file cambiati, progresso, spazio disco, ripresa dei file grandi, log e comportamento con dashboard spenta
  - [ ] Test: unitari su manifest/filtro/percorsi/esclusioni, integrazione su cartella finta, prova in gioco; aggiornare LAN-PLAY e WORKFLOW
