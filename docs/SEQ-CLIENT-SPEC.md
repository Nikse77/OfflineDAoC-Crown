# Specifiche per la finestra client SEQ

**Stato server:** implementazione estesa a stili, incantesimi, stile di backup e arma della sequenza.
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

## 2. ID di stili e incantesimi

### Stili

Gli stili usano **`Style.InternalID`**, il valore `ushort` che il server scrive nella lista skill:

```text
pacchetto 0x16, subcode 1, PacketLib1112
pak.WriteShort((ushort)style.InternalID);
```

Non va usato `DbStyle.ID`.

- ID decimali, senza segno, `1..65535`.
- Nel DB attuale gli `InternalID` degli stili arrivano a `1239`.

### Incantesimi

Gli incantesimi usano **`Spell.InternalID`** (`TooltipId`), lo stesso valore `ushort` scritto nella lista skill e nelle liste incantesimi:

```text
pak.WriteShort((ushort)spell.InternalID);
```

Nella finestra e nei comandi gli incantesimi hanno il prefisso **`p`**:

```text
p5310
```

- `p` minuscola; il server accetta anche `P` in input, ma il sync usa sempre `p`.
- ID decimali, senza segno, `1..65535`.
- Un numero **senza** prefisso è sempre uno stile: le sequenze già salvate restano valide.
- Lo stesso numero può esistere come stile e come incantesimo: il prefisso li distingue.

### Stile di backup

Uno stile d'arma può essere marcato come **backup** della sequenza, con il prefisso **`b`**:

```text
b1300
```

- Il backup usa **`Style.InternalID`**, non `Style.ID`, come gli stili normali.
- Solo stili d'arma: un incantesimo (`p...`) non può essere backup.
- Al massimo **uno** per sequenza; non conta nei **6 passi**.
- È ammesso solo in una sequenza che contiene almeno un passo stile.
- In input può stare in qualsiasi posizione; il server lo scrive **sempre in fondo** alla voce.
- Il backup non cambia i passi incantesimo: non viene mai accodato durante un cast.

### Arma della sequenza

Una sequenza puo indicare con quale arma, tra quelle **gia equipaggiate**, deve essere eseguita. Non sposta oggetti dallo zaino.

```text
w0
w1
```

- `w0` = `eActiveWeaponSlot.Standard`: mano destra, con scudo o arma sinistra.
- `w1` = `eActiveWeaponSlot.TwoHanded`: arma a due mani.
- Nessun token = comportamento di oggi: nessun cambio arma.
- Massimo **un token `w`** per sequenza.
- Il token `w` e ammesso solo se la sequenza contiene **almeno uno stile**. In una sequenza di soli incantesimi viene rifiutato, come il backup.
- In input `setid` il token puo stare in qualsiasi posizione; il server lo scrive **sempre per ultimo**, dopo il backup.
- `set` non accetta un token `w`: conserva l'arma precedente solo se la nuova sequenza contiene ancora almeno uno stile; se diventa di soli incantesimi, l'arma viene tolta.
- `setid` definisce la sequenza completa: se non contiene `w`, l'arma precedente viene tolta.
- Il token `w` non conta nei **6 passi**.

### Risoluzione

- La finestra deve mappare gli ID alla propria lista skill **per ID, non per indice**: l'ordine può cambiare.
- Se la finestra ha un proprio ID interno diverso, deve convertirlo in `InternalID` prima di inviare `setid` e convertirlo all'indietro quando legge il sync.
- Per gli incantesimi la finestra deve cercare l'ID nella lista incantesimi, non in quella degli stili.

---

## 3. Comandi client → server

Tutti i comandi sono comandi chat normali, accessibili ai player.

| Comando | Effetto | Risposta |
|---|---|---|
| `/seq <1-10>` | Avvia quella sequenza | Messaggi `Seq ...`; errori in chiaro |
| `/seq set <1-10> <stile\|incantesimo>, ...` | Definisce per nome, 1–6 passi | `Seq n: saved.` + riga `@@SEQ`; se era attiva la n, prima `Seq n stopped: Sequence changed.` |
| `/seq setid <1-10> <id\|pId\|bId\|w0\|w1>, ...` | Definisce per ID, 1-6 passi + backup e arma opzionali | Solo riga `@@SEQ`; se era attiva la n, stop silenzioso |
| `/seq backup <1-10> <stile>` | Imposta lo stile di backup (solo stili d'arma) | `Seq n: saved.` + riga `@@SEQ`; se era attiva la n, prima `Seq n stopped: Sequence changed.` |
| `/seq backup <1-10> clear` | Toglie lo stile di backup | `Seq n: saved.` + riga `@@SEQ`; se era attiva la n, prima `Seq n stopped: Sequence changed.` |
| `/seq weapon <1-10> <standard\|twohanded\|clear>` | Imposta o toglie l'arma della sequenza | `Seq n: saved.` + riga `@@SEQ`; se era attiva la n, prima `Seq n stopped: Sequence changed.` |
| `/seq list` | Elenca le sequenze definite | Righe leggibili, inclusi backup e arma; nessun sync; non ferma la sequenza |
| `/seq clear <1-10>` | Svuota una sequenza | `Seq n: cleared.` + riga `@@SEQ`; se era attiva la n, prima `Seq n stopped: Sequence cleared.` |
| `/seq sync` | Reinvia lo stato di tutte e 10 le sequenze | Solo riga `@@SEQ`; non ferma la sequenza |
| `/seq stop` | Ferma la sequenza attiva | Messaggio di stop, oppure `No sequence is running.` |
| `/seq` o `/seq help` | Aiuto | Testo di aiuto; non ferma la sequenza |

### Regole importanti

- **Massimo 10 sequenze**, numerate `1..10`.
- **Massimo 6 passi** per sequenza, **stili + incantesimi insieme**. Il backup e il token `w` non contano in questi 6.
- **Massimo un backup** per sequenza, solo stile d'arma; non è ammesso in una sequenza di soli incantesimi. **Massimo un token `w`**, anch'esso non ammesso in una sequenza di soli incantesimi.
- `/seq setid` accetta:
  - ID di stile senza prefisso, solo se il personaggio conosce quello stile;
  - ID di incantesimo con prefisso `p`, solo se il personaggio possiede quell'incantesimo (ibridi e liste compresi);
  - ID di stile di backup con prefisso `b`, solo se il personaggio conosce quello stile e la sequenza contiene almeno un passo stile;
  - token `w0` o `w1`, al massimo uno, solo se la sequenza contiene almeno un passo stile. Puo stare in qualsiasi posizione; il server lo scrive per ultimo.
- Per gli incantesimi vale **qualsiasi livello che il giocatore possiede**: l'ID indicato deve essere esattamente quello; il server non sostituisce un livello con un altro.
- Se un ID non è conosciuto:
  - il comando fallisce;
  - **non modifica nulla**;
  - risponde con un errore in chiaro.
- `/seq setid` non accetta una lista vuota: per svuotare usare `/seq clear`.
- I duplicati di stili e incantesimi sono ammessi: lo stesso ID può comparire più volte. Il backup e il token `w` invece possono comparire **una sola volta**.
- `/seq set` accetta nomi senza distinzione di maiuscole/minuscole e anche parziali.
  - **Gli stili hanno la precedenza**: se un nome corrisponde a uno stile, viene usato lo stile.
  - Se non corrisponde a nessuno stile, si cercano gli incantesimi.
  - Per gli incantesimi, più livelli con lo stesso nome risolvono al **livello più alto posseduto**.
  - Un nome parziale ambiguo tra più incantesimi diversi viene rifiutato con l'elenco dei candidati.
  - `set` **non** imposta il backup ne l'arma: conserva quelli gia presenti solo se la nuova sequenza contiene ancora almeno uno stile; se diventa di soli incantesimi, il backup e l'arma vengono tolti.
- `/seq backup <n> <stile>` risolve il nome come `set`, ma **solo tra gli stili** (mai gli incantesimi). Un nome ambiguo o sconosciuto viene rifiutato senza modifiche.
- `/seq backup <n> clear` toglie il backup e lascia intatti i passi.
- `/seq weapon <n> standard|twohanded|clear` imposta o toglie l'arma della sequenza. `standard` e `twohanded` richiedono almeno uno stile; `clear` no. Se la sequenza e attiva e il comando riesce, prima arriva `Seq n stopped: Sequence changed.`
- `setid` definisce la sequenza completa: se non contiene `w0`/`w1`, l'arma precedente viene tolta.
- La finestra dovrebbe usare **sempre `setid`**, non `set`: il nome può cambiare o essere ambiguo, l'ID no. In `setid` deve includere il token `w` se vuole conservare l'arma.
- `sync`, `list` e `help` sono di **sola lettura**: non fermano una sequenza attiva.
- `setid`, `set`, `clear`, `backup` e `weapon` fermano la sequenza **solo se il numero è quello attivo e l'operazione riesce**. Se falliscono, la sequenza attiva continua e non viene modificato nulla.
- `setid`, `set` e `clear` su un'altra sequenza non toccano quella attiva. `backup` e `weapon` su un'altra sequenza salvano il valore senza toccare quella attiva.

---

## 4. Riga di sync

### Formato esatto

```text
@@SEQ 1:<passo>[,<passo>...];2:<passo>[,<passo>...];3:;4:;5:;6:;7:;8:;9:;10:
```

Grammatica:

```text
sync-line = "@@SEQ " entry *9(";" entry)
entry     = n ":" [ step *("," step) [ "," "b" backup-style-id ] [ "," "w" weapon-slot ] ]
n         = "1" ... "10"
step      = style-id | "p" spell-id
style-id  = intero decimale 1..65535
spell-id  = intero decimale 1..65535
backup-style-id = intero decimale 1..65535
weapon-slot = "0" | "1"
```

Regole:

- **Sempre 10 voci**, in ordine da 1 a 10.
- Separatore tra voci: `;`.
- Separatore tra passi: `,`.
- Nessuno spazio.
- Nessun `;` finale.
- Sequenza vuota: `n:` (esempio `3:`).
- ID decimali, senza zeri iniziali obbligatori.
- Gli ID non più conosciuti vengono **comunque inviati**.
- Una sola riga, un solo messaggio.
- **Massimo 6 passi** per voce; il backup e il token `w` non contano.
- Il backup e il token `w` possono essere al massimo uno per voce.
- Il backup e il token `w` compaiono **sempre in fondo** alla voce, anche se in input erano in un'altra posizione: prima il backup, poi il token `w`.
- Il backup e il token `w` compaiono solo se la voce contiene almeno un passo stile; una voce di soli incantesimi non ha ne backup ne arma.
- Il token `w` vale `w0` per Standard o `w1` per TwoHanded.

### Esempi

Tutte vuote:

```text
@@SEQ 1:;2:;3:;4:;5:;6:;7:;8:;9:;10:
```

Sequenza 1 con due stili:

```text
@@SEQ 1:123,456;2:;3:;4:;5:;6:;7:;8:;9:;10:
```

Sequenza 3 con stile e incantesimo:

```text
@@SEQ 1:;2:;3:1204,p5310,1207;4:;5:;6:;7:;8:;9:;10:
```

Sequenza 3 con stile, incantesimo e backup:

```text
@@SEQ 1:;2:;3:1204,p5310,1207,b1300;4:;5:;6:;7:;8:;9:;10:
```

Lo stesso risultato si ottiene con il backup in qualsiasi posizione:

```text
/seq setid 3 1204,b1300,p5310,1207
```

Sequenza 3 con arma a due mani:

```text
@@SEQ 1:;2:;3:1204,p5310,1207,w1;4:;5:;6:;7:;8:;9:;10:
```

Sequenza 3 con backup e arma standard:

```text
@@SEQ 1:;2:;3:1204,p5310,1207,b1300,w0;4:;5:;6:;7:;8:;9:;10:
```

Lo stesso risultato si ottiene con i token in qualsiasi posizione:

```text
/seq setid 3 w0,1204,b1300,p5310,1207
```

### Quando viene inviata

- In risposta a `/seq sync`.
- Automaticamente dopo `/seq set` riuscito.
- Automaticamente dopo `/seq setid` riuscito.
- Automaticamente dopo `/seq backup` riuscito.
- Automaticamente dopo `/seq weapon` riuscito.
- Automaticamente dopo `/seq clear` riuscito.
- **Mai al login.**
- La finestra la richiede quando si apre.

### Cosa non viene inviato

- `/seq list`: nessun sync.
- `/seq stop`: nessun sync.
- Errori: nessun sync, solo testo in chiaro.
- `/seq setid` fallito: nessun sync e nessuna modifica.
- `/seq set` fallito: nessun sync e nessuna modifica.
- `/seq backup` fallito: nessun sync e nessuna modifica.
- `/seq weapon` fallito: nessun sync e nessuna modifica.
- `/seq clear` fallito: nessun sync e nessuna modifica.

---

## 5. Comportamento della finestra

### Apertura

1. Inviare `/seq sync`.
2. Attendere la riga `@@SEQ ...`.
3. Validare il formato: 10 voci, passi `id`, `p<id>`, `b<id>` o `w0`/`w1`, massimo 6 passi normali per voce, al massimo un backup e al massimo un token `w`.
4. Per ogni passo senza prefisso, cercare lo stile nella lista skill.
5. Per ogni passo `p<id>`, cercare l'incantesimo nella lista incantesimi.
6. Per ogni passo `b<id>`, cercare lo stile di backup nella lista skill; mostrarlo separato dai passi (es. `backup: <nome>`), non come 7º passo.
7. Per `w0`/`w1`, mostrare l'arma della sequenza (`one-handed` o `two-handed`), separata dai passi.
8. Se un ID non esiste più, mostrarlo come **non valido** (vuoto, rosso, "sconosciuto"), senza eliminarlo automaticamente.
9. Non inviare nulla al login: il sync va chiesto solo quando la finestra si apre.

Il sync è di sola lettura: **non ferma una sequenza attiva**. La finestra può chiederlo anche in combattimento.

### Modifica

1. La finestra costruisce la lista completa della sequenza, in ordine, da 1 a 6 passi normali, più l'eventuale backup e l'eventuale token `w`, **in fondo**: prima il backup, poi `w0`/`w1`.
2. Inviare:

```text
/seq setid <n> <id|pId>,[<id|pId>...],b<id>,w<slot>
```

3. Non inviare una lista vuota: usare `/seq clear <n>`.
4. Non inviare più di 6 passi normali; il backup e il token `w` non contano.
5. Non inviare più di un `b` e più di un token `w`.
6. Non inviare `b` o `w` in una sequenza che non contiene almeno un passo stile.
7. Non inviare ID non validi: il server rifiuta l'intera operazione.
8. Attendere la riga `@@SEQ` per confermare il successo. Non aggiornare lo stato in modo ottimistico prima del sync.
9. Se arriva un errore in chiaro, mostrarlo e mantenere lo stato precedente.
10. Se la sequenza modificata è quella attiva, il server la ferma: in silenzio per `setid`, con un messaggio per `set`, `clear`, `backup` e `weapon`.
11. Se la finestra non include `w` in `setid`, l'arma precedente viene tolta: `setid` definisce la sequenza completa.

### Backup

1. Per impostarlo: `/seq backup <n> <stile>`; per toglierlo: `/seq backup <n> clear`.
2. Il nome è risolto solo tra gli stili d'arma, con la stessa logica di `set` (esatto, poi parziale; ambiguo rifiutato).
3. La risposta è `Seq n: saved.` + riga `@@SEQ`; se la sequenza era attiva, prima arriva `Seq n stopped: Sequence changed.`
4. La finestra può anche includere il backup direttamente in `setid`; in quel caso non serve un comando separato.
5. Se il backup viene tolto, la voce `@@SEQ` non contiene più `b<id>`; i passi restano invariati.
6. `/seq list` mostra il backup nella riga della sequenza, nella forma `backup: <nome>`.

### Arma

1. Per impostarla: `/seq weapon <n> standard` oppure `/seq weapon <n> twohanded`; per toglierla: `/seq weapon <n> clear`.
2. La risposta è `Seq n: saved.` + riga `@@SEQ`; se la sequenza era attiva, prima arriva `Seq n stopped: Sequence changed.`
3. `standard` richiede un'arma a una mano nello slot destro; `twohanded` richiede una vera arma a due mani nello slot dedicato. La disponibilita viene controllata quando la sequenza parte, non quando si salva.
4. La finestra può anche includere `w0`/`w1` direttamente in `setid`; in quel caso non serve un comando separato.
5. Se l'arma viene tolta, la voce `@@SEQ` non contiene più `w0`/`w1`; i passi restano invariati.
6. `/seq list` mostra l'arma nella riga della sequenza, nella forma `weapon: one-handed` o `weapon: two-handed`.
7. `setid` senza `w` toglie l'arma precedente; `set` la conserva solo se restano stili; `clear` la toglie.

### Cancellazione

1. Inviare `/seq clear <n>`.
2. Attendere `Seq n: cleared.` e la riga `@@SEQ`.
3. La voce `n` deve risultare vuota (`n:`), senza passi, senza backup e senza arma.
4. Se la sequenza cancellata è quella attiva, prima arriva `Seq n stopped: Sequence cleared.`

### Sequenze con ID non validi

- Il sync continua a includerli, anche se il backup non è più conosciuto.
- La finestra li mostra come non validi.
- Se l'utente modifica **quella** sequenza, deve rimuovere o sostituire gli ID non validi prima di inviare `setid`; altrimenti il server rifiuta tutta la lista.
- Modificare un'altra sequenza non richiede di sistemare quella invalida.

---

## 6. Messaggi di combattimento

Il server manda questi messaggi nella system window. La finestra può ignorarli o usarli per lo stato attivo.

### Attesa del target

All'avvio di uno stile o di un incantesimo fuori portata:

```text
Seq <n>: waiting for target...
```

### Passo

Quando uno stile viene accodato o un incantesimo parte:

```text
Seq <n>: <i>/<tot> <nome>
```

Esempi:

```text
Seq 2: 2/3 Amethyst Slash
Seq 4: 1/2 Minor Heal
```

- `<n>`: numero sequenza.
- `<i>`: passo corrente, da 1.
- `<tot>`: numero totale di passi (stili + incantesimi).
- `<nome>`: nome dello stile o dell'incantesimo.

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
Seq 2 stopped: Amethyst Slash not usable, backup Taunt used.
Seq 2 stopped: Target changed.
Seq 2 stopped: Attack mode ended.
Seq 2 stopped: Manual style Side Slash.
Seq 2 stopped: Manual spell Minor Heal.
Seq 2 stopped: Manual weapon change.
Seq 2 stopped: no one-handed weapon equipped.
Seq 2 stopped: no two-handed weapon equipped.
Seq 2 stopped: Style 'Old Style' is no longer known.
Seq 2 stopped: Spell 'Minor Heal' is no longer known.
Seq 2 stopped: Target not reached in time.
Seq 2 stopped: not enough endurance.
Seq 2 stopped: not enough power.
Seq 2 stopped: the spell is still in reuse.
Seq 2 stopped: Target not in view.
Seq 2 stopped: The cast was interrupted.
Seq 2 stopped: Sequence changed.
Seq 2 stopped: Sequence cleared.
```

Il messaggio `... not usable, backup ... used.` arriva **dopo** il colpo del backup: il colpo viene eseguito, poi la sequenza si ferma. I normali messaggi di combattimento e di lancio restano attivi. La finestra non deve sopprimerli.

---

## 7. Quando la sequenza parte

### Requisiti generali

`/seq <n>` non parte e risponde con un errore in chiaro se manca uno di questi:

- player vivo;
- player non stordito;
- player non mezmerizzato;
- sequenza definita;
- tutti gli stili e gli incantesimi ancora conosciuti dal personaggio;
- se presente, lo stile di backup ancora conosciuto dal personaggio;
- se presente, l'arma richiesta disponibile e utilizzabile nello slot indicato.

### Stili

Se la sequenza contiene almeno uno stile:

- serve un'arma melee (come oggi);
- il primo passo stile richiede un target nemico valido e attaccabile;
- l'attacco in mischia viene attivato quando il passo stile viene accodato.

### Stile di backup

Se la sequenza ha un backup:

- a **ogni passo stile**, il server accoda lo stile del passo come stile principale e il backup come stile di riserva, usando la stessa doppia coda del gioco (`NextCombatStyle` + `NextCombatBackupStyle`);
- il backup viene considerato solo quando, al momento del colpo, lo stile del passo non soddisfa i prerequisiti (apertura, posizione, reazione, catena, ecc.);
- se il backup viene scelto e il colpo parte, la sequenza si ferma **dopo quel colpo** con il messaggio `Seq n stopped: <stile> not usable, backup <backup> used.`;
- se nemmeno il backup riesce a partire (prerequisiti, endurance, portata, ecc.), vale lo stop normale dello stile del passo;
- i passi incantesimo non accodano e non usano mai il backup.

### Arma della sequenza

Se la sequenza ha un token `w0` o `w1`:

- all'avvio, **prima del primo passo**, il server controlla lo slot richiesto;
- se l'arma attiva e diversa, chiama `SwitchWeapon` sul player con quello slot e poi prosegue come oggi;
- il controllo e il cambio avvengono **solo all'avvio**, mai a ogni passo;
- `w0` richiede un'arma a una mano nello slot destro (con scudo o arma sinistra);
- `w1` richiede una vera arma a due mani nello slot dedicato;
- se lo slot e vuoto o non contiene un'arma utilizzabile, la sequenza non parte e arriva uno di questi messaggi:
  - `Seq n stopped: no one-handed weapon equipped.`
  - `Seq n stopped: no two-handed weapon equipped.`
- il cambio fatto dalla sequenza **non** conta come interruzione;
- un cambio arma manuale durante la sequenza interrompe le sequenze con almeno uno stile, come uno stile manuale (`Seq n stopped: Manual weapon change.`). Una sequenza di soli incantesimi non viene fermata da un cambio arma manuale.

### Soli incantesimi

Una sequenza di soli incantesimi **non richiede un'arma**, **non attiva l'attacco in mischia**, **non può avere un backup** e **non può avere un'arma di sequenza**.

Il primo incantesimo viene risolto secondo il suo target:

- `SELF`: il player;
- `GROUP`/`REALM`: il target amico selezionato se valido, altrimenti il player;
- `PET`/`CONTROLLED`: il pet controllato;
- `ENEMY`/`CORPSE`: il target corrente;
- `AREA`: il ground target.

### Requisiti che non bloccano più

Questi non impediscono la partenza:

- portata del target (anche quella speciale dello stile);
- target davanti;
- target in vista.

Se all'avvio il target è **già raggiungibile**, la sequenza parte subito.
Se non è raggiungibile, la sequenza parte in stato **IN ATTESA**:

- per uno stile: modalità attacco attivata come `/attack`, stile in coda;
- per un incantesimo: nessun cast finché il target non è a portata;
- messaggio `Seq <n>: waiting for target...` al posto del messaggio del passo.

### Timeout dello stato IN ATTESA

- Il timeout è di **5 secondi**.
- Conta **solo** mentre il target non è raggiungibile per portata (per gli incantesimi: portata; per gli stili anche direzione e vista).
- Il controllo avviene nel timer della sequenza (250 ms).
- Se il target diventa raggiungibile entro 5 secondi:
  - l'attesa finisce;
  - il passo parte;
  - il messaggio `Seq n: i/tot <nome>` viene mandato quando il passo parte davvero.
- Allo scadere dei 5 secondi:
  - stop con `Seq n stopped: Target not reached in time.`;
  - lo stile eventualmente in coda viene tolto (`NextCombatStyle = null`, solo se è ancora quello messo dalla sequenza);
  - per gli stili la modalità attacco **resta accesa**, come `/attack`.

### Durante l'attesa

Valgono tutte le regole di stop:

- cambio target;
- target morto o non valido;
- uscita dalla modalità attacco (solo sequenze con almeno uno stile);
- morte, stun, mez o silence (per i passi incantesimo);
- stile manuale (solo sequenze con almeno uno stile);
- incantesimo manuale;
- `/seq stop`;
- un altro `/seq <n>`;
- `setid`, `set`, `backup`, `weapon` o `clear` della **stessa** sequenza.

---

## 8. Quando la sequenza avanza e quando si ferma

### Avanza solo se

**Stile:**

- il colpo è `HitStyle`;
- lo stile effettivamente eseguito è **lo stesso** atteso, per `InternalID`;
- il target non è cambiato;
- il player è vivo e non stordito/mezmerizzato.

**Incantesimo:**

- il cast è arrivato alla fine (`CastFinished`, spell partito);
- un resist conta come riuscito;
- il target non è cambiato;
- il player è vivo e non stordito/mezmerizzato/silenced.

Dopo un passo riuscito accoda o avvia il passo successivo e manda `Seq n: i/tot nome`.

### Si ferma su

- miss, parry, block, evade, fumble;
- stile non eseguito (`HitUnstyled`);
- **backup usato** perché lo stile del passo non aveva i prerequisiti: stop **dopo il colpo** con `Seq n stopped: <stile> not usable, backup <backup> used.`;
- backup scelto ma non eseguibile (prerequisiti, endurance, portata): stop normale dello stile del passo;
- stile sostituito da un altro stile;
- stile scartato dalla coda;
- target cambiato;
- target morto;
- target non più valido;
- uscita dalla modalità attacco (solo sequenze con almeno uno stile);
- morte del player;
- stun, mez, silence (passi incantesimo);
- stile manuale (solo sequenze con almeno uno stile; skill window, quickbar, RA style);
- cambio arma manuale (solo sequenze con almeno uno stile; `Manual weapon change.`);
- **incantesimo manuale** (quickbar, skill window, `/buff`);
- `/seq stop`;
- un altro `/seq <n>` (che ferma la vecchia e parte con la nuova);
- `setid` della stessa sequenza attiva, se riesce (stop silenzioso);
- `set` della stessa sequenza attiva, se riesce (`Sequence changed.`);
- `backup` della stessa sequenza attiva, se riesce (`Sequence changed.`);
- `weapon` della stessa sequenza attiva, se riesce (`Sequence changed.`);
- `clear` della stessa sequenza attiva, se riesce (`Sequence cleared.`);
- respec/trainer che azzerano gli stili, con nome dello stile mancante;
- endurance insufficiente prima del colpo (`not enough endurance`);
- incantesimo interrotto, senza power, in ricarica, con target non valido/non in vista, o player che non può lanciare;
- target non raggiunto entro 5 secondi dall'avvio in attesa (`Target not reached in time.`).

Alla fine dell'ultimo passo manda `Seq n complete.`.

Lo stile accodato dalla sequenza **non** viene considerato manuale. L'incantesimo lanciato dalla sequenza **non** viene considerato manuale. Il cambio arma fatto dalla sequenza all'avvio **non** viene considerato un cambio manuale.

### Esito del backup

- Se lo stile del passo è eseguibile, il backup resta in coda ma **non viene usato**: il passo avanza come oggi.
- Se lo stile del passo non è eseguibile e il backup viene scelto, il colpo usa il backup. Se il colpo parte (anche se poi viene parato, bloccato, evaso o mancato), la sequenza si ferma con `Seq n stopped: <stile> not usable, backup <backup> used.`
- Se nemmeno il backup è eseguibile (`HitUnstyled`) o non parte per endurance/portata, vale lo stop normale dello stile del passo (`<stile> was not executed.` oppure `not enough endurance.`).
- Il backup **non** viene mai accodato nei passi incantesimo e non cambia il loro esito.

### Stile dopo incantesimo

Quando un incantesimo è finito e il passo successivo è uno stile:

- lo stile viene accodato come oggi, insieme al backup della sequenza;
- se l'attacco in mischia è spento, viene riacceso (`RequestStartAttack`).

### Attacco in mischia

- Se la sequenza contiene almeno uno stile, l'attacco viene attivato quando serve (primo passo stile o stile dopo incantesimo).
- Una sequenza di soli incantesimi non attiva l'attacco.
- Un incantesimo non istantaneo ferma l'attacco come dalla barra rapida; lo stile successivo lo riattiva.

### Azioni di mischia nelle sequenze di soli incantesimi

Una sequenza **senza stili d'arma** (tutti i passi `p<id>`) non viene interrotta dalle azioni di mischia:

- uno stile d'arma usato a mano (quickbar, finestra stili, `/style` o altro) viene eseguito normalmente;
- la sequenza continua dal passo in cui era;
- entrare o uscire dalla modalità di attacco in mischia non ferma la sequenza.

Restano invece valide tutte le altre interruzioni: incantesimo manuale, cambio bersaglio, morte/stun/mez/silence, `/seq` di nuovo, `/seq stop`, interruzione del cast, power insufficiente, ecc.

Se lo stile manuale e l'incantesimo della sequenza si sovrappongono, valgono le normali regole del gioco (un cast non istantaneo ferma l'attacco come dalla quickbar). La sequenza si ferma solo se il cast del suo passo fallisce o viene interrotto, con il messaggio di stop normale.

Una sequenza **con almeno uno stile** mantiene il comportamento precedente: stile manuale e uscita dalla modalità attacco la fermano.

---

## 9. Interazione con gli altri comandi `/seq`

| Comando | Comportamento con una sequenza attiva |
|---|---|
| `/seq sync` | **Sola lettura**: non ferma la sequenza, manda solo `@@SEQ` |
| `/seq list` | **Sola lettura**: non ferma la sequenza, elenca |
| `/seq help` o `/seq` | **Sola lettura**: non ferma la sequenza, aiuto |
| `/seq setid <n>` | Se n è la sequenza attiva e l'operazione riesce: stop silenzioso. Se n è un'altra: salva senza toccare l'attiva. Se fallisce: nessuna modifica e l'attiva continua. Poi `@@SEQ`. Accetta `b<id>` e `w0`/`w1`. |
| `/seq set <n>` | Come `setid`; se n è la sequenza attiva e riesce: `Seq n stopped: Sequence changed.`, poi `saved` + `@@SEQ`. Conserva backup e arma solo se la nuova sequenza contiene almeno uno stile. |
| `/seq backup <n> <stile>` o `clear` | Come `set`; se n è la sequenza attiva e riesce: `Seq n stopped: Sequence changed.`, poi `saved` + `@@SEQ`. |
| `/seq weapon <n> <standard\|twohanded\|clear>` | Come `backup`; se n è la sequenza attiva e riesce: `Seq n stopped: Sequence changed.`, poi `saved` + `@@SEQ`. |
| `/seq clear <n>` | Come `setid`; se n è la sequenza attiva e riesce: `Seq n stopped: Sequence cleared.`, poi `cleared` + `@@SEQ`. Toglie anche backup e arma. |
| `/seq <n>` | Invariato: ferma la vecchia e parte dalla 1 con la nuova |
| `/seq stop` | Invariato: ferma la sequenza attiva |
| `/seq <comando sconosciuto>` | Aiuto, sola lettura: non ferma la sequenza |

---

## 10. Persistenza

Le definizioni sono per personaggio e vengono salvate nel DB:

```text
DOLCharacters.SerializedStyleSequences
```

Formato interno:

```text
1:123,456,p5310,b1300,w0;2:;3:789,w1;4:;5:;6:;7:;8:;9:;10:
```

- Gli stili sono numeri senza prefisso.
- Gli incantesimi sono `p<InternalID>`.
- Il backup è `b<InternalID>`, al massimo uno per voce.
- L'arma è `w0` (Standard) o `w1` (TwoHanded), al massimo una per voce.
- Il backup e il token `w` sono **sempre in fondo** quando il server scrive: prima il backup, poi `w`.
- Le vecchie sequenze con soli numeri restano valide e vengono lette come stili.
- Le vecchie sequenze senza `b` restano valide e hanno semplicemente nessun backup.
- Le vecchie sequenze senza `w` restano valide e hanno semplicemente nessuna arma.
- Un `b` o un `w` senza almeno un passo stile viene ignorato in lettura e non viene mai scritto.
- Backup e token `w` non contano nei 6 passi.
- `set` conserva backup e arma solo se la nuova sequenza contiene almeno uno stile; `setid` sostituisce tutto (senza `w` toglie l'arma); `clear` toglie tutto.
- Caricate al login.
- Salvate dopo `set`/`setid`/`backup`/`weapon`/`clear`.
- Salvate anche al logout/salvataggio personaggio.
- Lo stato **attivo** non viene persistito.
- Dopo il login la finestra deve chiedere `/seq sync`; il server non lo manda da solo.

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
Seq 1: you are silenced.
Seq 1: you are already casting.
Seq 1: you cannot cast.
Seq 1: not enough power.
Seq 1: the spell is still in reuse.
Seq 1: target not in view.
Seq 1: style 'Old Style' is no longer known.
Seq 1: spell 'Minor Heal' is no longer known.
Seq 1: backup style 'Old Style' is no longer known.
Seq 1: Invalid style ID 'abc'.
Seq 1: Invalid spell ID 'pabc'.
Seq 1: Invalid backup style ID 'babc'.
Seq 1: Invalid weapon token 'w2'.
Seq 1: Unknown style ID: 123.
Seq 1: Unknown spell ID: p5310.
Seq 1: Unknown backup style ID: 1300.
Seq 1: A sequence can contain at most 6 steps (styles and spells).
Seq 1: A sequence can contain at most one backup style.
Seq 1: A sequence can contain at most one weapon.
Seq 1: A backup style requires at least one style step.
Seq 1: A weapon requires at least one style step.
Seq 1: At least one style or spell is required.
Seq 1: No style matches 'xyz'.
Seq 1: No style or spell matches 'xyz'.
Seq 1: More than one style matches 'xyz': A, B.
Seq 1: More than one spell matches 'xyz': A, B.
```

Portata, direzione e vista non producono più errori all'avvio: la sequenza entra in attesa.
La finestra deve mostrare questi testi e non aggiornare lo stato se l'operazione è fallita.

---

## 12. Test di accettazione lato client

### Sync e comandi di sola lettura

1. Sequenza attiva, `/seq sync` → arriva **solo** la riga `@@SEQ` e la sequenza continua.
2. Sequenza 1 attiva, `/seq setid 2 ...` → salvata, la 1 continua.
3. Sequenza 1 attiva, `/seq setid 1 ...` → la 1 si ferma senza messaggio, arriva `@@SEQ`.
4. Sequenza attiva, `/seq list` e `/seq help` → testo, e la sequenza continua.
5. Sequenza 1 attiva, `/seq clear 1` → `Seq 1 stopped: Sequence cleared.`, `Seq 1: cleared.`, `@@SEQ` con `1:`.
6. `/seq setid 1 1204,p5310,1207` → arriva:
   ```text
   @@SEQ 1:1204,p5310,1207;2:;3:;4:;5:;6:;7:;8:;9:;10:
   ```
7. `/seq set 2 Minor Heal` → arriva una riga `@@SEQ` con `p<id>`.
8. `/seq clear 1` → arriva una riga `@@SEQ` con `1:`.
9. Tutte e 10 le sequenze piene da 6 ID, con backup e token `w`, → la riga arriva intera e viene parsata; il token `w` aggiunge fino a 3 caratteri per voce, quindi il caso peggiore va riverificato rispetto al limite di 512 (vedi punto aperto 2).
10. Sequenza salvata con un ID non più conosciuto → il sync lo include; la finestra lo mostra invalido; un `setid` di quella sequenza viene rifiutato senza modifiche.
11. Apertura finestra → `/seq sync` → arriva la riga.
12. Login → nessuna riga `@@SEQ` automatica.

### Incantesimi

13. `/seq setid 1 p<id>` con un incantesimo conosciuto → sync con `p<id>`.
14. `/seq setid 1 p<id>` con un incantesimo non conosciuto → errore, nessun sync, sequenza invariata.
15. Sequenza di soli incantesimi: parte senza arma e senza attivare l'attacco.
16. Incantesimo dannoso sul target corrente: parte, arriva `Seq 1: 1/1 <nome>`, a fine cast `Seq 1 complete.`
17. Resist: conta come riuscito, la sequenza avanza o completa.
18. Incantesimo interrotto: `Seq 1 stopped: The cast was interrupted.`
19. Power insufficiente: `Seq 1 stopped: not enough power.`
20. Incantesimo in ricarica: `Seq 1 stopped: the spell is still in reuse.`
21. Target non valido / non in vista: stop con il motivo.
22. Target fuori portata: `Seq 1: waiting for target...`; entro 5 s parte; dopo 5 s `Target not reached in time.`
23. Incantesimo manuale durante la sequenza: `Seq 1 stopped: Manual spell <nome>.`
24. Stile dopo incantesimo: a fine cast lo stile viene accodato e l'attacco riparte.
25. Incantesimo dopo stile: lo stile colpisce, poi parte il cast.
26. Sequenza di soli incantesimi attiva, stile usato a mano: lo stile viene eseguito, la sequenza **non** si ferma e continua dal passo corrente.
27. Sequenza di soli incantesimi attiva, entrata o uscita dalla modalità attacco: la sequenza **non** si ferma.
28. Sequenza con almeno uno stile attiva, stile manuale o uscita dall'attacco: stop come prima.
29. Sequenza di soli incantesimi attiva, incantesimo manuale: stop `Manual spell <nome>.`

### Combattimento normale

30. Opener + due follow-up: `Seq 1: 1/3`, `2/3`, `3/3`, poi `Seq 1 complete.`
31. Mob che para: `Seq 1 stopped: <stile> was parried.`
32. Cambio target o stile manuale in una sequenza con stili: stop immediato.
33. Logout/login: la sequenza è ancora definita; riparte da 1.

### Stile di backup

34. `/seq setid 3 1204,p5310,1207,b1300` → la riga `@@SEQ` contiene `3:1204,p5310,1207,b1300`.
35. `/seq setid 3 1204,b1300,p5310,1207` → la riga `@@SEQ` scrive il backup in fondo: `3:1204,p5310,1207,b1300`.
36. `/seq setid 3 1204,b1300,b1400` → errore, nessun sync, sequenza invariata.
37. `/seq setid 3 p5310,b1300` → errore (`A backup style requires at least one style step.`), nessun sync.
38. `/seq setid 3 1204,b9999` con `b9999` sconosciuto → errore, nessun sync.
39. 6 passi + `b<id>` → accettato; 7 passi + `b<id>` → errore "at most 6".
40. Vecchia sequenza senza `b` → resta valida, nessun backup.
41. `/seq backup 3 Taunt` → `Seq 3: saved.` + `@@SEQ` con `3:...,b<id>`; `/seq list` mostra `backup: Taunt`.
42. `/seq backup 3 clear` → `Seq 3: saved.` + `@@SEQ` senza `b`; i passi restano.
43. `/seq set 3 <stile>` dopo un backup → il backup resta; `/seq set 3 <solo incantesimi>` → il backup sparisce.
44. Passo stile senza prerequisiti, backup che parte → il colpo del backup viene eseguito, poi `Seq n stopped: <stile> not usable, backup <backup> used.`
45. Passo stile eseguito → il backup non viene usato, la sequenza avanza.
46. Passo stile senza prerequisiti e backup anch'esso non eseguibile → stop normale dello stile del passo.
47. Passo incantesimo → il backup non viene accodato e non cambia l'esito.

### Arma della sequenza

48. `/seq setid 3 1204,p5310,w1` → la riga `@@SEQ` contiene `3:1204,p5310,w1`.
49. `/seq setid 3 w0,1204` → la riga `@@SEQ` scrive il token in fondo: `3:1204,w0`.
50. `/seq setid 3 1204,b1300,p5310,w1` → la riga `@@SEQ` scrive `3:1204,p5310,b1300,w1`.
51. `/seq setid 3 w0,w1,1204` → errore `A sequence can contain at most one weapon.`, nessun sync.
52. `/seq setid 3 p5310,w0` → errore `A weapon requires at least one style step.`, nessun sync.
53. `/seq weapon 3 standard` → `Seq 3: saved.` + `@@SEQ` con `3:...,w0`; `/seq list` mostra `weapon: one-handed`.
54. `/seq weapon 3 twohanded` → `Seq 3: saved.` + `@@SEQ` con `3:...,w1`; `/seq list` mostra `weapon: two-handed`.
55. `/seq weapon 3 clear` → `Seq 3: saved.` + `@@SEQ` senza `w`; i passi restano.
56. Sequenza 3 attiva, `/seq weapon 3 standard` → prima `Seq 3 stopped: Sequence changed.`, poi `saved` + `@@SEQ`.
57. Sequenza con `w1` e arma attiva `Standard` → all'avvio il server passa a `TwoHanded` e la sequenza parte; il cambio non produce `Manual weapon change.`
58. Sequenza con `w1` ma nessuna arma a due mani utilizzabile → non parte; `Seq n stopped: no two-handed weapon equipped.`
59. Sequenza con `w0` ma slot destro vuoto → non parte; `Seq n stopped: no one-handed weapon equipped.`
60. Sequenza con stili attiva, cambio arma manuale → `Seq n stopped: Manual weapon change.`
61. Sequenza di soli incantesimi attiva, cambio arma manuale → la sequenza continua.
62. `/seq set 3 <stile>` dopo `w1` → l'arma resta; `/seq set 3 <solo incantesimi>` → l'arma sparisce.

---

## 13. Punti aperti da confermare in gioco

1. **`InternalID` vs `Style.ID` / `Spell.ID`**: il server usa gli `InternalID`, i campi del pacchetto `0x16/1`.
2. **Lunghezza riga chat**: con 10 sequenze piene (6 passi + backup) il caso peggiore era di circa **506 caratteri**; il token `w` aggiunge fino a 3 caratteri per voce (circa 30 in piu) e puo portare la riga oltre i 512. Va verificato che il parser chat del client accetti la riga intera; se non lo fa, il token `w` richiede un trasporto diverso.
3. **Raggiungibilità in attesa**: il timer controlla portata, `IsObjectInFront` (stili) e `TargetInView` ogni 250 ms.
4. **Ordine dei messaggi**: `Seq n: i/tot` per un incantesimo arriva quando il cast parte, non quando finisce.
5. **Timeout 5 s**: precisione del timer 250 ms; verificare il caso limite in cui il target entra a portata intorno al quinto secondo.
6. **Salvataggio**: le modifiche reali vengono salvate subito; solo i write inutili sono evitati. Non c'è debounce.
7. **Sola lettura**: verificare in gioco che `sync`, `list` e `help` non fermino davvero una sequenza attiva, anche durante l'attesa.
8. **Incantesimi focus/channel**: il comportamento del passo successivo dopo uno spell focus va verificato in gioco.
9. **Backup in combattimento**: verificare in gioco che il backup scelto dal gioco compaia davvero quando lo stile del passo non ha prerequisiti, che la sequenza si fermi dopo quel colpo e che un backup parato/bloccato/evaso produca il messaggio `not usable, backup ... used.`. Verificare anche il caso in cui nemmeno il backup è eseguibile.
