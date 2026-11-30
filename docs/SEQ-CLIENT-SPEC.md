# Specifiche per la finestra client SEQ

**Stato server:** implementazione corrente di `/seq` (base `32981b7` + sync di sola lettura e attesa del target) — non ancora compilata, testata o installata.
Questo documento descrive il contratto implementato nel codice del server per la patch della finestra SEQ in `game.dll`.

---

## 1. Trasporto

La finestra non richiede nuovi pacchetti client. Usa:

- **comandi chat normali** dal client verso il server (`/seq ...`);
- **messaggi di sistema** dal server verso il client, in particolare la riga `@@SEQ ...`.

La riga di sync viene inviata con `eChatType.CT_System` e `eChatLoc.CL_SystemWindow`. Il client deve nasconderla dalla chat filtrando le righe che iniziano con:

```text
@@SEQ 
```

Il server non aggiunge altri prefissi.

---

## 2. ID degli stili — punto critico

La finestra deve usare **`Style.InternalID`**, cioè il valore `ushort` che il server scrive nella lista skill:

```text
pacchetto 0x16, subcode 1, PacketLib1112
pak.WriteShort((ushort)style.InternalID);
```

Non va usato `DbStyle.ID`: è un campo diverso.

- Gli ID sono decimali, senza segno, nel range `1..65535`.
- Nel DB attuale gli `InternalID` arrivano a `1239`, quindi al massimo 4 cifre.
- La finestra deve mappare gli ID alla propria lista skill **per ID, non per indice**: l'ordine della lista può cambiare.
- Se la finestra ha un proprio ID interno diverso, deve convertirlo in `InternalID` prima di inviare `setid` e convertirlo all'indietro quando legge il sync.

Se la patch della finestra legge `Style.ID` invece di `InternalID`, tutti gli ID sono sbagliati. Va verificato in gioco confrontando un ID mostrato dalla finestra con:

```sql
SELECT StyleID, ID, Name FROM Style WHERE Name = '...';
```

Il valore della finestra deve essere `StyleID`.

---

## 3. Comandi client → server

Tutti i comandi sono comandi chat normali, accessibili ai player.

| Comando | Effetto | Risposta |
|---|---|---|
| `/seq <1-10>` | Avvia quella sequenza contro il target corrente | Messaggi `Seq ...`; errori in chiaro |
| `/seq set <1-10> <stile>, <stile>` | Definisce per nome, 1–6 stili | `Seq n: saved.` + riga `@@SEQ`; se era attiva la n, prima `Seq n stopped: Sequence changed.` |
| `/seq setid <1-10> <id>,<id>` | Definisce per ID `InternalID`, 1–6 stili | Solo riga `@@SEQ`; se era attiva la n, stop silenzioso |
| `/seq list` | Elenca le sequenze definite | Righe leggibili; nessun sync; non ferma la sequenza |
| `/seq clear <1-10>` | Svuota una sequenza | `Seq n: cleared.` + riga `@@SEQ`; se era attiva la n, prima `Seq n stopped: Sequence cleared.` |
| `/seq sync` | Reinvia lo stato di tutte e 10 le sequenze | Solo riga `@@SEQ`; non ferma la sequenza |
| `/seq stop` | Ferma la sequenza attiva | Messaggio di stop, oppure `No sequence is running.` |
| `/seq` o `/seq help` | Aiuto | Testo di aiuto; non ferma la sequenza |

### Regole importanti

- **Massimo 10 sequenze**, numerate `1..10`.
- **Massimo 6 stili** per sequenza.
- `/seq setid` accetta solo ID di stili conosciuti dal personaggio. Se un ID non è conosciuto:
  - il comando fallisce;
  - **non modifica nulla**;
  - risponde con un errore in chiaro.
- `/seq setid` non accetta una lista vuota: per svuotare usare `/seq clear`.
- I duplicati sono ammessi: la stessa `InternalID` può comparire più volte.
- `/seq set` accetta nomi senza distinzione di maiuscole/minuscole e anche parziali, ma il nome deve risolvere a **un solo** stile. Se è ambiguo, il server elenca i candidati.
- La finestra dovrebbe usare **sempre `setid`**, non `set`: il nome può cambiare o essere ambiguo, l'ID no.
- `sync`, `list` e `help` sono di **sola lettura**: non fermano una sequenza attiva.
- `setid`, `set` e `clear` fermano la sequenza **solo se il numero è quello attivo e l'operazione riesce**. Se falliscono, la sequenza attiva continua e non viene modificato nulla.
- `setid`, `set` e `clear` su un'altra sequenza non toccano quella attiva.

---

## 4. Riga di sync

### Formato esatto

```text
@@SEQ 1:<id>[,<id>...];2:<id>[,<id>...];3:;4:;5:;6:;7:;8:;9:;10:
```

Grammatica:

```text
sync-line = "@@SEQ " entry *9(";" entry)
entry     = n ":" [ id *("," id) ]
n         = "1" ... "10"
id        = intero decimale 1..65535
```

Regole:

- **Sempre 10 voci**, in ordine da 1 a 10.
- Separatore tra voci: `;`.
- Separatore tra ID: `,`.
- Nessuno spazio.
- Nessun `;` finale.
- Sequenza vuota: `n:` (esempio `3:`).
- ID decimali, senza zeri iniziali obbligatori.
- Gli ID di stili non più conosciuti vengono **comunque inviati**.
- Una sola riga, un solo messaggio.

### Esempi

Tutte vuote:

```text
@@SEQ 1:;2:;3:;4:;5:;6:;7:;8:;9:;10:
```

Sequenza 1 con due stili:

```text
@@SEQ 1:123,456;2:;3:;4:;5:;6:;7:;8:;9:;10:
```

Sequenza 3 con uno stile:

```text
@@SEQ 1:;2:;3:789;4:;5:;6:;7:;8:;9:;10:
```

### Quando viene inviata

- In risposta a `/seq sync`.
- Automaticamente dopo `/seq set` riuscito.
- Automaticamente dopo `/seq setid` riuscito.
- Automaticamente dopo `/seq clear` riuscito.
- **Mai al login.**
- La finestra la richiede quando si apre.

### Cosa non viene inviato

- `/seq list`: nessun sync.
- `/seq stop`: nessun sync.
- Errori: nessun sync, solo testo in chiaro.
- `/seq setid` fallito: nessun sync e nessuna modifica.
- `/seq set` fallito: nessun sync e nessuna modifica.
- `/seq clear` fallito: nessun sync e nessuna modifica.

---

## 5. Comportamento della finestra

### Apertura

1. Inviare `/seq sync`.
2. Attendere la riga `@@SEQ ...`.
3. Validare il formato: 10 voci, ID numerici, massimo 6 per voce.
4. Per ogni ID, cercare lo stile nella lista skill.
5. Se un ID non esiste più, mostrarlo come **non valido** (vuoto, rosso, "sconosciuto"), senza eliminarlo automaticamente.
6. Non inviare nulla al login: il sync va chiesto solo quando la finestra si apre.

Il sync è di sola lettura: **non ferma una sequenza attiva**. La finestra può chiederlo anche in combattimento.

### Modifica

1. La finestra costruisce la lista completa della sequenza, in ordine, da 1 a 6 ID.
2. Inviare:

```text
/seq setid <n> <id1>,<id2>,...
```

3. Non inviare una lista vuota: usare `/seq clear <n>`.
4. Non inviare più di 6 ID.
5. Non inviare ID non validi: il server rifiuta l'intera operazione.
6. Attendere la riga `@@SEQ` per confermare il successo. Non aggiornare lo stato in modo ottimistico prima del sync.
7. Se arriva un errore in chiaro, mostrarlo e mantenere lo stato precedente.
8. Se la sequenza modificata è quella attiva, il server la ferma: in silenzio per `setid`, con un messaggio per `set` e `clear`.

### Cancellazione

1. Inviare `/seq clear <n>`.
2. Attendere `Seq n: cleared.` e la riga `@@SEQ`.
3. La voce `n` deve risultare vuota (`n:`).
4. Se la sequenza cancellata è quella attiva, prima arriva `Seq n stopped: Sequence cleared.`

### Sequenze con ID non validi

- Il sync continua a includerli.
- La finestra li mostra come non validi.
- Se l'utente modifica **quella** sequenza, deve rimuovere o sostituire gli ID non validi prima di inviare `setid`; altrimenti il server rifiuta tutta la lista.
- Modificare un'altra sequenza non richiede di sistemare quella invalida.

---

## 6. Messaggi di combattimento

Il server manda questi messaggi nella system window. La finestra può ignorarli o usarli per lo stato attivo.

### Attesa del target

All'avvio, se il target non è ancora raggiungibile:

```text
Seq <n>: waiting for target...
```

### Accodamento

Quando lo stile viene accodato (avvio normale) o quando il primo stile viene realmente eseguito dopo un'attesa:

```text
Seq <n>: <i>/<tot> <stile>
```

Esempio:

```text
Seq 2: 2/3 Amethyst Slash
```

- `<n>`: numero sequenza.
- `<i>`: passo corrente, da 1.
- `<tot>`: numero totale di stili della sequenza.
- `<stile>`: nome dello stile.

### Completamento

```text
Seq <n> complete.
```

### Stop

```text
Seq <n> stopped: <motivo>.
```

Esempi:

```text
Seq 2 stopped: Amethyst Slash missed.
Seq 2 stopped: Amethyst Slash was parried.
Seq 2 stopped: Target changed.
Seq 2 stopped: Attack mode ended.
Seq 2 stopped: Manual style Side Slash.
Seq 2 stopped: Style 'Old Style' is no longer known.
Seq 2 stopped: Target not reached in time.
Seq 2 stopped: not enough endurance.
Seq 2 stopped: Sequence changed.
Seq 2 stopped: Sequence cleared.
```

I normali messaggi di combattimento (hit, miss, danno, parry, block, evade, fumble) restano attivi. La finestra non deve sopprimerli.

---

## 7. Quando la sequenza parte

### Requisiti che bloccano la partenza

`/seq <n>` non parte e risponde con un errore in chiaro se manca uno di questi:

- player vivo;
- player non stordito;
- player non mezmerizzato;
- player non disarmato;
- arma melee presente;
- target nemico valido e attaccabile;
- sequenza definita;
- tutti gli stili ancora conosciuti dal personaggio;
- endurance sufficiente per il primo stile.

### Requisiti che non bloccano più

Questi non impediscono la partenza:

- portata del target (anche quella speciale dello stile);
- target davanti;
- target in vista.

Se all'avvio il target è **già raggiungibile** (portata + direzione + vista), la sequenza parte subito, come prima:

- modalità attacco attivata come `/attack`;
- primo stile messo in coda con `NextCombatStyle`;
- messaggio `Seq <n>: 1/<tot> <stile>`.

Se il target **non è raggiungibile**, la sequenza parte in stato **IN ATTESA**:

- modalità attacco attivata come `/attack` (con i normali messaggi del gioco "too far", "not in view", ecc.);
- primo stile messo in coda con `NextCombatStyle`;
- messaggio `Seq <n>: waiting for target...` al posto di `Seq <n>: 1/<tot> <stile>`.

### Timeout dello stato IN ATTESA

- Il timeout è di **5 secondi**.
- Conta **solo** mentre il target non è raggiungibile per portata, direzione o vista.
- Il controllo avviene nel timer della sequenza (250 ms); la precisione di qualche decimo di secondo è accettabile.
- Se entro 5 secondi il target diventa raggiungibile:
  - l'attesa finisce;
  - non c'è più alcun timeout;
  - il primo stile parte al prossimo colpo con la velocità normale dell'arma, anche se il colpo arriva dopo più di 5 secondi dalla pressione;
  - il messaggio `Seq <n>: 1/<tot> <stile>` viene mandato quando il primo stile viene **realmente eseguito**, non quando il target entra in portata.
- Allo scadere dei 5 secondi:
  - stop con `Seq <n> stopped: Target not reached in time.`;
  - lo stile della sequenza viene tolto dalla coda (`NextCombatStyle = null`, solo se è ancora quello messo dalla sequenza);
  - la modalità attacco **resta accesa**, come `/attack`.

### Durante l'attesa

Valgono tutte le regole di stop esistenti:

- cambio target;
- target morto o non valido;
- uscita dalla modalità attacco (ESC, `/attack`, tasto attacco);
- morte, stun o mez del player;
- stile manuale;
- `/seq stop`;
- un altro `/seq <n>`;
- `setid`, `set` o `clear` della **stessa** sequenza.

Se l'endurance cala durante l'attesa, vale la regola normale: stile non eseguito = stop `not enough endurance`.

Il timeout vale **solo per l'avvio**. Dopo il primo stile eseguito, se il target diventa irraggiungibile valgono le regole normali (stile non eseguito o scartato = stop con il motivo).

---

## 8. Quando la sequenza avanza e quando si ferma

### Avanza solo se

- il colpo è `HitStyle`;
- lo stile effettivamente eseguito è **lo stesso** stile atteso, per `InternalID`;
- il target non è cambiato;
- il player è vivo e non stordito/mezmerizzato.

Dopo un hit valido accoda lo stile successivo e manda `Seq n: i/tot stile`.

### Si ferma su

- miss;
- parry;
- block;
- evade;
- fumble;
- stile non eseguito (`HitUnstyled`);
- stile sostituito da un backup o da un altro stile;
- stile scartato dalla coda;
- target cambiato;
- target morto;
- target non più valido;
- uscita dalla modalità attacco;
- morte del player;
- stun;
- mez;
- stile manuale (skill window, quickbar, RA style);
- `/seq stop`;
- un altro `/seq <n>` (che ferma la vecchia e parte con la nuova);
- `setid` della stessa sequenza attiva, se riesce (stop silenzioso);
- `set` della stessa sequenza attiva, se riesce (`Sequence changed.`);
- `clear` della stessa sequenza attiva, se riesce (`Sequence cleared.`);
- respec/trainer che azzerano gli stili, con nome dello stile mancante;
- endurance insufficiente prima del colpo (`not enough endurance`);
- target non raggiunto entro 5 secondi dall'avvio in attesa (`Target not reached in time.`).

Alla fine dell'ultimo stile manda `Seq n complete.`.

Lo stile accodato dalla sequenza **non** viene considerato manuale.

Se la sequenza è in attesa, il primo stile non viene annunciato con `1/<tot>` finché non viene realmente eseguito. Il timeout è l'unico caso in cui l'attesa scade **per tempo** senza che il primo stile sia stato eseguito; cambio target, morte, uscita dall'attacco, stun/mez, stile manuale o comandi fermano comunque la sequenza.

---

## 9. Interazione con gli altri comandi `/seq`

| Comando | Comportamento con una sequenza attiva |
|---|---|
| `/seq sync` | **Sola lettura**: non ferma la sequenza, manda solo `@@SEQ` |
| `/seq list` | **Sola lettura**: non ferma la sequenza, elenca |
| `/seq help` o `/seq` | **Sola lettura**: non ferma la sequenza, aiuto |
| `/seq setid <n>` | Se n è la sequenza attiva e l'operazione riesce: stop silenzioso. Se n è un'altra: salva senza toccare l'attiva. Se fallisce: nessuna modifica e l'attiva continua. Poi `@@SEQ` |
| `/seq set <n>` | Come `setid`; se n è la sequenza attiva e riesce: `Seq n stopped: Sequence changed.`, poi `saved` + `@@SEQ` |
| `/seq clear <n>` | Come `setid`; se n è la sequenza attiva e riesce: `Seq n stopped: Sequence cleared.`, poi `cleared` + `@@SEQ` |
| `/seq <n>` | Invariato: ferma la vecchia e parte dalla 1 con la nuova |
| `/seq stop` | Invariato: ferma la sequenza attiva |
| `/seq <comando sconosciuto>` | Aiuto, sola lettura: non ferma la sequenza |

Conseguenze:

- Aprire la finestra e inviare `/seq sync` **non ferma** la sequenza attiva.
- `list` e `help` **non fermano** la sequenza attiva.
- `setid`, `set` e `clear` fermano **solo la sequenza toccata**, e solo se l'operazione riesce.
- Se `setid`, `set` o `clear` falliscono, la sequenza attiva continua e non viene modificato nulla.
- `setid` della sequenza attiva ferma in silenzio; `set` e `clear` della stessa sequenza mandano il messaggio di stop indicato.

---

## 10. Persistenza

Le definizioni sono per personaggio e vengono salvate nel DB:

```text
DOLCharacters.SerializedStyleSequences
```

Formato interno, senza prefisso:

```text
1:123,456;2:;3:789;4:;5:;6:;7:;8:;9:;10:
```

- Caricate al login.
- Salvate dopo `set`/`setid`/`clear`.
- Salvate anche al logout/salvataggio personaggio.
- Lo stato **attivo** non viene persistito.
- Dopo il login la finestra deve chiedere `/seq sync`; il server non lo manda da solo.
- Il DB live non ha ancora la colonna: viene aggiunta automaticamente al primo avvio del nuovo build. Nessuna migrazione manuale. Fare backup prima dell'installazione.

---

## 11. Errori in chiaro

Gli errori non sono righe `@@SEQ`: sono normali messaggi `CT_System`.

Esempi:

```text
Sequence number must be between 1 and 10.
Seq 1: not defined.
Seq 1: no valid target.
Seq 1: you do not have a weapon.
Seq 1: you do not have the right weapon for this style.
Seq 1: you do not have enough endurance.
Seq 1: you are dead.
Seq 1: you are stunned.
Seq 1: you are mesmerized.
Seq 1: style 'Old Style' is no longer known.
Seq 1: Invalid style ID 'abc'.
Seq 1: Unknown style ID: 123.
Seq 1: A sequence can contain at most 6 styles.
Seq 1: At least one style ID is required.
Seq 1: No style matches 'xyz'.
Seq 1: More than one style matches 'xyz': A, B.
```

Portata, direzione e vista non producono più errori all'avvio: la sequenza entra in attesa. `target out of range` e `target not in view` non sono più errori di partenza.

La finestra deve mostrare questi testi e non aggiornare lo stato se l'operazione è fallita.

---

## 12. Test di accettazione lato client

### Sync e comandi di sola lettura

1. Sequenza attiva, `/seq sync` → arriva **solo** la riga `@@SEQ` e la sequenza continua; il passo successivo arriva normalmente.
2. Sequenza 1 attiva, `/seq setid 2 ...` → salvata, la 1 continua.
3. Sequenza 1 attiva, `/seq setid 1 ...` → la 1 si ferma senza messaggio, arriva `@@SEQ`.
4. Sequenza attiva, `/seq list` e `/seq help` → testo, e la sequenza continua.
5. Sequenza 1 attiva, `/seq clear 1` → `Seq 1 stopped: Sequence cleared.`, `Seq 1: cleared.`, `@@SEQ` con `1:`.
6. `/seq setid 1 123,456` → arriva:
   ```text
   @@SEQ 1:123,456;2:;3:;4:;5:;6:;7:;8:;9:;10:
   ```
7. `/seq set 2 Amethyst Slash` → arriva una riga `@@SEQ` con la voce 2 compilata.
8. `/seq clear 1` → arriva una riga `@@SEQ` con `1:`.
9. Tutte e 10 le sequenze piene da 6 ID → la riga arriva intera e viene parsata; il caso peggiore server è sotto i 512 caratteri.
10. Sequenza salvata con un ID non più conosciuto → il sync lo include; la finestra lo mostra invalido; un `setid` di quella sequenza viene rifiutato senza modifiche.
11. Apertura finestra → `/seq sync` → arriva la riga.
12. Login → nessuna riga `@@SEQ` automatica.

### Attesa del target

13. Mob a 1500, fermo: `Seq 1: waiting for target...`, modalità attacco attiva; dopo circa 5 s `Seq 1 stopped: Target not reached in time.`, attacco ancora acceso, nessuno stile in coda.
14. Mob che corre verso il player: entra a portata entro 5 s, poi `Seq 1: 1/3 ...`, `2/3`, `3/3`, `Seq 1 complete.`
15. Bersaglio alle spalle o dietro un muro, ma vicino: parte in attesa; il player si gira o esce dal muro entro 5 s e la catena parte.
16. In attesa, cambio target o spengo l'attacco: `Seq 1 stopped: ...`.
17. Arma lenta (due mani), mob già a portata: nessun timeout, il primo stile parte al primo colpo anche dopo più di 5 s.
18. In attesa, endurance insufficiente: `Seq 1 stopped: not enough endurance.`

### Combattimento normale

19. Opener + due follow-up: `Seq 1: 1/3`, `2/3`, `3/3`, poi `Seq 1 complete.`
20. Mob che para: `Seq 1 stopped: <stile> was parried.`
21. Cambio target o stile manuale: stop immediato.
22. Logout/login: la sequenza è ancora definita; riparte da 1.

---

## 13. Punti aperti da confermare in gioco

1. **`InternalID` vs `Style.ID`**: il server usa `InternalID`, il campo del pacchetto `0x16/1`. Se la patch client legge `Style.ID`, gli ID non coincidono.
2. **Lunghezza riga chat**: il server genera una riga sotto i 512 caratteri nel caso peggiore; va verificato che il parser chat del client la accetti intera.
3. **Raggiungibilità in attesa**: il timer controlla portata, `IsObjectInFront` e `TargetInView` ogni 250 ms. `TargetInView` arriva dai pacchetti di posizione/target del client; va verificato in gioco il caso "dietro un muro" e il caso "mi giro".
4. **Messaggio del primo stile in attesa**: `Seq n: 1/<tot> <stile>` arriva quando il primo stile viene eseguito, non quando il target entra in portata. Verificare l'ordine rispetto ai messaggi di combattimento.
5. **Timeout 5 s**: precisione del timer 250 ms; verificare il caso limite in cui il target entra in portata intorno al quinto secondo.
6. **Salvataggio**: le modifiche reali vengono salvate subito; solo i write inutili sono evitati. Non c'è debounce.
7. **Sola lettura**: verificare in gioco che `sync`, `list` e `help` non fermino davvero una sequenza attiva, anche durante l'attesa.
