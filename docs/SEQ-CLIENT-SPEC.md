# Specifiche per la finestra client SEQ

**Stato server:** commit `32981b7` — non ancora compilato, testato o installato.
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
| `/seq set <1-10> <stile>, <stile>` | Definisce per nome, 1–6 stili | `Seq n: saved.` + riga `@@SEQ` |
| `/seq setid <1-10> <id>,<id>` | Definisce per ID `InternalID`, 1–6 stili | Solo riga `@@SEQ` |
| `/seq list` | Elenca le sequenze definite | Righe leggibili; nessun sync |
| `/seq clear <1-10>` | Svuota una sequenza | `Seq n: cleared.` + riga `@@SEQ` |
| `/seq sync` | Reinvia lo stato di tutte e 10 le sequenze | Solo riga `@@SEQ` |
| `/seq stop` | Ferma la sequenza attiva | Messaggio di stop, oppure `No sequence is running.` |
| `/seq` o `/seq help` | Aiuto | Testo di aiuto |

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

---

## 5. Comportamento della finestra

### Apertura

1. Inviare `/seq sync`.
2. Attendere la riga `@@SEQ ...`.
3. Validare il formato: 10 voci, ID numerici, massimo 6 per voce.
4. Per ogni ID, cercare lo stile nella lista skill.
5. Se un ID non esiste più, mostrarlo come **non valido** (vuoto, rosso, "sconosciuto"), senza eliminarlo automaticamente.
6. Non inviare nulla al login: il sync va chiesto solo quando la finestra si apre.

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

### Cancellazione

1. Inviare `/seq clear <n>`.
2. Attendere `Seq n: cleared.` e la riga `@@SEQ`.
3. La voce `n` deve risultare vuota (`n:`).

### Sequenze con ID non validi

- Il sync continua a includerli.
- La finestra li mostra come non validi.
- Se l'utente modifica **quella** sequenza, deve rimuovere o sostituire gli ID non validi prima di inviare `setid`; altrimenti il server rifiuta tutta la lista.
- Modificare un'altra sequenza non richiede di sistemare quella invalida.

---

## 6. Messaggi di combattimento

Il server manda questi messaggi nella system window. La finestra può ignorarli o usarli per lo stato attivo.

### Accodamento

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
```

I normali messaggi di combattimento (hit, miss, danno, parry, block, evade, fumble) restano attivi. La finestra non deve sopprimerli.

---

## 7. Quando la sequenza parte

`/seq <n>` richiede:

- player vivo;
- non stordito;
- non mezmerizzato;
- non disarmato;
- arma melee presente;
- target nemico valido e attaccabile;
- target **in portata** (inclusa l'eventuale portata speciale dello stile);
- target **davanti** e **in vista**;
- endurance sufficiente per il primo stile.

Se i requisiti sono soddisfatti:

- il server avvia la modalità attacco come `/attack`;
- accoda il primo stile tramite il normale `NextCombatStyle`;
- manda `Seq <n>: 1/<tot> <stile>`.

Se il target è fuori portata, il comando **non parte** e risponde:

```text
Seq <n>: target out of range.
```

Non aspetta che il target entri in portata. Se la finestra vuole un comportamento "aspetta come `/attack`", è una modifica server separata.

---

## 8. Quando la sequenza avanza e quando si ferma

### Avanza solo se

- il colpo è `HitStyle`;
- lo stile effettivamente eseguito è **lo stesso** stile atteso, per `InternalID`;
- il target non è cambiato;
- il player è vivo e non stordito/mezmerizzato.

Dopo un hit valido accoda lo stile successivo e manda il messaggio `Seq n: i/tot stile`.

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
- qualsiasi altro `/seq` mentre è attiva;
- respec/trainer che azzerano gli stili, con nome dello stile mancante.

Alla fine dell'ultimo stile manda `Seq n complete.`.

Lo stile accodato dalla sequenza **non** viene considerato manuale.

---

## 9. Interazione con gli altri comandi `/seq`

Se una sequenza è attiva e arriva un nuovo `/seq`:

| Comando | Comportamento |
|---|---|
| `/seq <n>` | Ferma la vecchia, poi parte dalla 1 con la nuova |
| `/seq set ...` | Ferma la vecchia con messaggio, poi salva |
| `/seq clear n` | Ferma la vecchia con messaggio, poi pulisce |
| `/seq list` | Ferma la vecchia con messaggio, poi elenca |
| `/seq help` | Ferma la vecchia con messaggio, poi aiuto |
| `/seq stop` | Ferma con messaggio |
| `/seq setid ...` | **Ferma in silenzio**, poi esegue |
| `/seq sync` | **Ferma in silenzio**, poi manda il sync |

Conseguenza importante: **aprire la finestra e inviare `/seq sync` mentre una sequenza è attiva la ferma senza messaggio di stop**. Se la finestra viene aperta in combattimento, la sequenza si interrompe. La finestra dovrebbe evitare sync automatici mentre il player è in combattimento, oppure mostrare un avviso locale.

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
Seq 1: target out of range.
Seq 1: target not in view.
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

La finestra deve mostrare questi testi e non aggiornare lo stato se l'operazione è fallita.

---

## 12. Test di accettazione lato client

1. `/seq setid 1 123,456` → arriva:
   ```text
   @@SEQ 1:123,456;2:;3:;4:;5:;6:;7:;8:;9:;10:
   ```
2. `/seq set 2 Amethyst Slash` → arriva una riga `@@SEQ` con la voce 2 compilata.
3. `/seq clear 1` → arriva una riga `@@SEQ` con `1:`.
4. Tutte e 10 le sequenze piene da 6 ID → la riga arriva intera e viene parsata; il caso peggiore server è sotto i 512 caratteri.
5. Sequenza salvata con un ID non più conosciuto → il sync lo include; la finestra lo mostra invalido; un `setid` di quella sequenza viene rifiutato senza modifiche.
6. Apertura finestra → `/seq sync` → arriva la riga.
7. Login → nessuna riga `@@SEQ` automatica.
8. `/seq sync` e `/seq setid` mentre una sequenza è attiva → nessun messaggio di stop, solo la riga `@@SEQ`.
9. Combattimento: opener + due follow-up → `Seq 1: 1/3`, `2/3`, `3/3`, poi `Seq 1 complete.`
10. Mob che para → `Seq 1 stopped: <stile> was parried.`
11. Cambio target o stile manuale → stop immediato.
12. Logout/login → la sequenza è ancora definita; riparte da 1.

---

## 13. Punti aperti da confermare in gioco

1. **`InternalID` vs `Style.ID`**: il server usa `InternalID`, il campo del pacchetto `0x16/1`. Se la patch client legge `Style.ID`, gli ID non coincidono.
2. **Lunghezza riga chat**: il server genera una riga sotto i 512 caratteri nel caso peggiore; va verificato che il parser chat del client la accetti intera.
3. **Apertura finestra in combattimento**: `/seq sync` ferma silenziosamente la sequenza attiva. Se non è desiderato, serve una modifica server (es. comando di sola lettura) o la finestra deve evitare il sync automatico.
4. **Partenza fuori portata**: il server rifiuta con errore; non aspetta come `/attack`. Se serve l'attesa, è una modifica server separata.
5. **Salvataggio**: le modifiche reali vengono salvate subito; solo i write inutili sono evitati. Non c'è debounce.
