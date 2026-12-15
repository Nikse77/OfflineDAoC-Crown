# SEQ client window specification

**Server status:** implemented for styles, spells, the backup style and the sequence's weapon.
This document describes the contract the server code implements for the SEQ window patch in `game.dll`.

---

## 1. Transport

The window needs no new client packets. It uses:

- **ordinary chat commands** from the client to the server (`/seq ...`);
- **system messages** from the server to the client, in particular the `@@SEQ ...` line.

The sync line is sent with `eChatType.CT_System` and `eChatLoc.CL_SystemWindow`. The client must hide it from the chat by filtering the lines that start with:

```text
@@SEQ 
```

The server adds no other prefix.

---

## 2. Style and spell IDs

### Styles

Styles use **`Style.InternalID`**, the `ushort` value the server writes in the skill list:

```text
packet 0x16, subcode 1, PacketLib1112
pak.WriteShort((ushort)style.InternalID);
```

`DbStyle.ID` must not be used.

- Decimal IDs, unsigned, `1..65535`.
- In the current database the styles' `InternalID` values go up to `1239`.

### Spells

Spells use **`Spell.InternalID`** (`TooltipId`), the same `ushort` value written in the skill list and in the spell lists:

```text
pak.WriteShort((ushort)spell.InternalID);
```

In the window and in the commands spells have the prefix **`p`**:

```text
p5310
```

- Lower-case `p`; the server also accepts `P` in input, but the sync always uses `p`.
- Decimal IDs, unsigned, `1..65535`.
- A number **without** a prefix is always a style: sequences already saved stay valid.
- The same number can exist as a style and as a spell: the prefix tells them apart.

### Backup style

A weapon style can be marked as the sequence's **backup**, with the prefix **`b`**:

```text
b1300
```

- The backup uses **`Style.InternalID`**, not `Style.ID`, like the ordinary styles.
- Weapon styles only: a spell (`p...`) cannot be a backup.
- At most **one** per sequence; it does not count among the **6 steps**.
- It is allowed only in a sequence that has at least one style step.
- In input it can be in any position; the server always writes it **at the end** of the entry.
- The backup does not change the spell steps: it is never queued during a cast.

### The sequence's weapon

A sequence can say which weapon, among those **already equipped**, it must be run with. It does not move items from the backpack.

```text
w0
w1
```

- `w0` = `eActiveWeaponSlot.Standard`: right hand, with a shield or a left-hand weapon.
- `w1` = `eActiveWeaponSlot.TwoHanded`: two-handed weapon.
- No token = today's behaviour: no weapon switch.
- At most **one `w` token** per sequence.
- The `w` token is allowed only if the sequence has **at least one style**. In a spells-only sequence it is refused, like the backup.
- In `setid` input the token can be in any position; the server always writes it **last**, after the backup.
- `set` takes no `w` token: it keeps the previous weapon only if the new sequence still has at least one style; if it becomes spells-only, the weapon is removed.
- `setid` defines the whole sequence: if it has no `w`, the previous weapon is removed.
- The `w` token does not count among the **6 steps**.

### Resolution

- The window must map the IDs to its own skill list **by ID, not by index**: the order can change.
- If the window has an internal ID of its own, it must convert it to `InternalID` before sending `setid` and convert it back when it reads the sync.
- For spells the window must look the ID up in the spell list, not in the style list.

---

## 3. Client → server commands

All commands are ordinary chat commands, available to players.

| Command | Effect | Answer |
|---|---|---|
| `/seq <1-10>` | Starts that sequence | `Seq ...` messages; plain-text errors |
| `/seq set <1-10> <style\|spell>, ...` | Defines by name, 1–6 steps | `Seq n: saved.` + `@@SEQ` line; if n was running, first `Seq n stopped: Sequence changed.` |
| `/seq setid <1-10> <id\|pId\|bId\|w0\|w1>, ...` | Defines by ID, 1-6 steps + optional backup and weapon | Only the `@@SEQ` line; if n was running, silent stop |
| `/seq backup <1-10> <style>` | Sets the backup style (weapon styles only) | `Seq n: saved.` + `@@SEQ` line; if n was running, first `Seq n stopped: Sequence changed.` |
| `/seq backup <1-10> clear` | Removes the backup style | `Seq n: saved.` + `@@SEQ` line; if n was running, first `Seq n stopped: Sequence changed.` |
| `/seq weapon <1-10> <standard\|twohanded\|clear>` | Sets or removes the sequence's weapon | `Seq n: saved.` + `@@SEQ` line; if n was running, first `Seq n stopped: Sequence changed.` |
| `/seq list` | Lists the defined sequences | Readable lines, backup and weapon included; no sync; does not stop the sequence |
| `/seq clear <1-10>` | Empties a sequence | `Seq n: cleared.` + `@@SEQ` line; if n was running, first `Seq n stopped: Sequence cleared.` |
| `/seq sync` | Sends again the state of all 10 sequences | Only the `@@SEQ` line; does not stop the sequence |
| `/seq stop` | Stops the running sequence | Stop message, or `No sequence is running.` |
| `/seq` or `/seq help` | Help | Help text; does not stop the sequence |

### Important rules

- **At most 10 sequences**, numbered `1..10`.
- **At most 6 steps** per sequence, **styles and spells together**. The backup and the `w` token do not count among these 6.
- **At most one backup** per sequence, weapon style only; it is not allowed in a spells-only sequence. **At most one `w` token**, also not allowed in a spells-only sequence.
- `/seq setid` accepts:
  - style IDs without a prefix, only if the character knows that style;
  - spell IDs with the `p` prefix, only if the character has that spell (hybrids and lists included);
  - backup style IDs with the `b` prefix, only if the character knows that style and the sequence has at least one style step;
  - a `w0` or `w1` token, at most one, only if the sequence has at least one style step. It can be in any position; the server writes it last.
- For spells **any level the player has** is valid: the given ID must be exactly that one; the server does not replace one level with another.
- If an ID is not known:
  - the command fails;
  - it **changes nothing**;
  - it answers with a plain-text error.
- `/seq setid` does not accept an empty list: use `/seq clear` to empty a sequence.
- Duplicate styles and spells are allowed: the same ID can appear more than once. The backup and the `w` token, instead, can appear **only once**.
- `/seq set` accepts names regardless of case, and partial names.
  - **Styles come first**: if a name matches a style, the style is used.
  - If it matches no style, the spells are searched.
  - For spells, several levels with the same name resolve to the **highest level the player has**.
  - A partial name that is ambiguous between different spells is refused with the list of candidates.
  - `set` sets **neither** the backup nor the weapon: it keeps those already there only if the new sequence still has at least one style; if it becomes spells-only, the backup and the weapon are removed.
- `/seq backup <n> <style>` resolves the name like `set`, but **among the styles only** (never spells). An ambiguous or unknown name is refused with no change.
- `/seq backup <n> clear` removes the backup and leaves the steps untouched.
- `/seq weapon <n> standard|twohanded|clear` sets or removes the sequence's weapon. `standard` and `twohanded` need at least one style; `clear` does not. If the sequence is running and the command succeeds, `Seq n stopped: Sequence changed.` comes first.
- `setid` defines the whole sequence: if it has no `w0`/`w1`, the previous weapon is removed.
- The window should **always use `setid`**, not `set`: a name can change or be ambiguous, an ID cannot. In `setid` it must include the `w` token to keep the weapon.
- `sync`, `list` and `help` are **read-only**: they do not stop a running sequence.
- `setid`, `set`, `clear`, `backup` and `weapon` stop the sequence **only if the number is the running one and the operation succeeds**. If they fail, the running sequence goes on and nothing changes.
- `setid`, `set` and `clear` on another sequence do not touch the running one. `backup` and `weapon` on another sequence save the value without touching the running one.

---

## 4. The sync line

### Exact format

```text
@@SEQ 1:<step>[,<step>...];2:<step>[,<step>...];3:;4:;5:;6:;7:;8:;9:;10:
```

Grammar:

```text
sync-line = "@@SEQ " entry *9(";" entry)
entry     = n ":" [ step *("," step) [ "," "b" backup-style-id ] [ "," "w" weapon-slot ] ]
n         = "1" ... "10"
step      = style-id | "p" spell-id
style-id  = decimal integer 1..65535
spell-id  = decimal integer 1..65535
backup-style-id = decimal integer 1..65535
weapon-slot = "0" | "1"
```

Rules:

- **Always 10 entries**, in order from 1 to 10.
- Separator between entries: `;`.
- Separator between steps: `,`.
- No spaces.
- No final `;`.
- Empty sequence: `n:` (for example `3:`).
- Decimal IDs, with no leading zeros required.
- IDs no longer known are **sent anyway**.
- One line, one message.
- **At most 6 steps** per entry; the backup and the `w` token do not count.
- At most one backup and one `w` token per entry.
- The backup and the `w` token are **always at the end** of the entry, even if they were elsewhere in the input: the backup first, then the `w` token.
- The backup and the `w` token appear only if the entry has at least one style step; a spells-only entry has neither backup nor weapon.
- The `w` token is `w0` for Standard or `w1` for TwoHanded.

### Examples

All empty:

```text
@@SEQ 1:;2:;3:;4:;5:;6:;7:;8:;9:;10:
```

Sequence 1 with two styles:

```text
@@SEQ 1:123,456;2:;3:;4:;5:;6:;7:;8:;9:;10:
```

Sequence 3 with a style and a spell:

```text
@@SEQ 1:;2:;3:1204,p5310,1207;4:;5:;6:;7:;8:;9:;10:
```

Sequence 3 with a style, a spell and a backup:

```text
@@SEQ 1:;2:;3:1204,p5310,1207,b1300;4:;5:;6:;7:;8:;9:;10:
```

The same result comes with the backup in any position:

```text
/seq setid 3 1204,b1300,p5310,1207
```

Sequence 3 with a two-handed weapon:

```text
@@SEQ 1:;2:;3:1204,p5310,1207,w1;4:;5:;6:;7:;8:;9:;10:
```

Sequence 3 with a backup and the standard weapon:

```text
@@SEQ 1:;2:;3:1204,p5310,1207,b1300,w0;4:;5:;6:;7:;8:;9:;10:
```

The same result comes with the tokens in any position:

```text
/seq setid 3 w0,1204,b1300,p5310,1207
```

### When it is sent

- In answer to `/seq sync`.
- Automatically after a successful `/seq set`.
- Automatically after a successful `/seq setid`.
- Automatically after a successful `/seq backup`.
- Automatically after a successful `/seq weapon`.
- Automatically after a successful `/seq clear`.
- **Never at login.**
- The window asks for it when it opens.

### What is not sent

- `/seq list`: no sync.
- `/seq stop`: no sync.
- Errors: no sync, only plain text.
- A failed `/seq setid`: no sync and no change.
- A failed `/seq set`: no sync and no change.
- A failed `/seq backup`: no sync and no change.
- A failed `/seq weapon`: no sync and no change.
- A failed `/seq clear`: no sync and no change.

---

## 5. Window behaviour

### Opening

1. Send `/seq sync`.
2. Wait for the `@@SEQ ...` line.
3. Validate the format: 10 entries, steps `id`, `p<id>`, `b<id>` or `w0`/`w1`, at most 6 ordinary steps per entry, at most one backup and at most one `w` token.
4. For every step without a prefix, look the style up in the skill list.
5. For every `p<id>` step, look the spell up in the spell list.
6. For every `b<id>` step, look the backup style up in the skill list; show it apart from the steps (e.g. `backup: <name>`), not as a 7th step.
7. For `w0`/`w1`, show the sequence's weapon (`one-handed` or `two-handed`), apart from the steps.
8. If an ID no longer exists, show it as **invalid** (empty, red, "unknown"), without removing it automatically.
9. Send nothing at login: the sync is asked for only when the window opens.

The sync is read-only: **it does not stop a running sequence**. The window can ask for it in combat too.

### Editing

1. The window builds the whole list of the sequence, in order, from 1 to 6 ordinary steps, plus the backup and the `w` token if any, **at the end**: the backup first, then `w0`/`w1`.
2. Send:

```text
/seq setid <n> <id|pId>,[<id|pId>...],b<id>,w<slot>
```

3. Do not send an empty list: use `/seq clear <n>`.
4. Do not send more than 6 ordinary steps; the backup and the `w` token do not count.
5. Do not send more than one `b` or more than one `w` token.
6. Do not send `b` or `w` in a sequence that has no style step.
7. Do not send invalid IDs: the server refuses the whole operation.
8. Wait for the `@@SEQ` line to confirm success. Do not update the state optimistically before the sync.
9. If a plain-text error arrives, show it and keep the previous state.
10. If the edited sequence is the running one, the server stops it: silently for `setid`, with a message for `set`, `clear`, `backup` and `weapon`.
11. If the window does not include `w` in `setid`, the previous weapon is removed: `setid` defines the whole sequence.

### Backup

1. To set it: `/seq backup <n> <style>`; to remove it: `/seq backup <n> clear`.
2. The name is resolved among the weapon styles only, with the same logic as `set` (exact, then partial; ambiguous refused).
3. The answer is `Seq n: saved.` + the `@@SEQ` line; if the sequence was running, `Seq n stopped: Sequence changed.` comes first.
4. The window can also put the backup straight into `setid`; then no separate command is needed.
5. If the backup is removed, the `@@SEQ` entry no longer has `b<id>`; the steps stay as they were.
6. `/seq list` shows the backup in the sequence's line, as `backup: <name>`.

### Weapon

1. To set it: `/seq weapon <n> standard` or `/seq weapon <n> twohanded`; to remove it: `/seq weapon <n> clear`.
2. The answer is `Seq n: saved.` + the `@@SEQ` line; if the sequence was running, `Seq n stopped: Sequence changed.` comes first.
3. `standard` needs a one-handed weapon in the right-hand slot; `twohanded` needs a real two-handed weapon in its own slot. Whether it is there is checked when the sequence starts, not when it is saved.
4. The window can also put `w0`/`w1` straight into `setid`; then no separate command is needed.
5. If the weapon is removed, the `@@SEQ` entry no longer has `w0`/`w1`; the steps stay as they were.
6. `/seq list` shows the weapon in the sequence's line, as `weapon: one-handed` or `weapon: two-handed`.
7. `setid` without `w` removes the previous weapon; `set` keeps it only if styles remain; `clear` removes it.

### Clearing

1. Send `/seq clear <n>`.
2. Wait for `Seq n: cleared.` and the `@@SEQ` line.
3. Entry `n` must be empty (`n:`), with no steps, no backup and no weapon.
4. If the cleared sequence is the running one, `Seq n stopped: Sequence cleared.` comes first.

### Sequences with invalid IDs

- The sync keeps including them, even when the backup is no longer known.
- The window shows them as invalid.
- If the user edits **that** sequence, they must remove or replace the invalid IDs before sending `setid`; otherwise the server refuses the whole list.
- Editing another sequence does not require fixing the invalid one.

---

## 6. Combat messages

The server sends these messages to the system window. The window can ignore them or use them for the running state.

### Waiting for the target

When a style or a spell starts out of range:

```text
Seq <n>: waiting for target...
```

### Step

When a style is queued or a spell starts:

```text
Seq <n>: <i>/<total> <name>
```

Examples:

```text
Seq 2: 2/3 Amethyst Slash
Seq 4: 1/2 Minor Heal
```

- `<n>`: sequence number.
- `<i>`: current step, from 1.
- `<total>`: total number of steps (styles + spells).
- `<name>`: name of the style or spell.

### Completion

```text
Seq <n> complete.
```

### Stop

```text
Seq <n> stopped: <reason>.
```

Examples:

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

The `... not usable, backup ... used.` message comes **after** the backup's hit: the hit is made, then the sequence stops. The ordinary combat and casting messages stay on. The window must not suppress them.

---

## 7. When the sequence starts

### General requirements

`/seq <n>` does not start, and answers with a plain-text error, if any of these is missing:

- the player is alive;
- the player is not stunned;
- the player is not mesmerized;
- the sequence is defined;
- the character still knows all its styles and spells;
- the character still knows the backup style, if there is one;
- the required weapon, if any, is there and usable in the given slot.

### Styles

If the sequence has at least one style:

- a melee weapon is needed (as today);
- the first style step needs a valid, attackable enemy target;
- melee attack is turned on when the style step is queued.

### Backup style

If the sequence has a backup:

- at **every style step**, the server queues the step's style as the main style and the backup as the fallback style, with the game's own double queue (`NextCombatStyle` + `NextCombatBackupStyle`);
- the backup is considered only when, at the moment of the hit, the step's style does not meet its prerequisites (opening, position, reaction, chain, etc.);
- if the backup is chosen and the hit is made, the sequence stops **after that hit** with the message `Seq n stopped: <style> not usable, backup <backup> used.`;
- if the backup cannot go off either (prerequisites, endurance, range, etc.), the ordinary stop of the step's style applies;
- spell steps never queue or use the backup.

### The sequence's weapon

If the sequence has a `w0` or `w1` token:

- at the start, **before the first step**, the server checks the requested slot;
- if the active weapon is a different one, it calls `SwitchWeapon` on the player with that slot and then goes on as today;
- the check and the switch happen **only at the start**, never at every step;
- `w0` needs a one-handed weapon in the right-hand slot (with a shield or a left-hand weapon);
- `w1` needs a real two-handed weapon in its own slot;
- if the slot is empty or holds no usable weapon, the sequence does not start and one of these messages arrives:
  - `Seq n stopped: no one-handed weapon equipped.`
  - `Seq n stopped: no two-handed weapon equipped.`
- the switch made by the sequence does **not** count as an interruption;
- a manual weapon switch during the sequence interrupts sequences with at least one style, like a manual style (`Seq n stopped: Manual weapon change.`). A spells-only sequence is not stopped by a manual weapon switch.

### Spells only

A spells-only sequence **needs no weapon**, **does not turn on melee attack**, **cannot have a backup** and **cannot have a sequence weapon**.

The first spell is resolved by its target:

- `SELF`: the player;
- `GROUP`/`REALM`: the selected friendly target if valid, otherwise the player;
- `PET`/`CONTROLLED`: the controlled pet;
- `ENEMY`/`CORPSE`: the current target;
- `AREA`: the ground target.

### Requirements that no longer block

These do not prevent the start:

- the target's range (the style's special range too);
- target in front;
- target in view.

If at the start the target is **already reachable**, the sequence starts at once.
If it is not reachable, the sequence starts in the **WAITING** state:

- for a style: attack mode turned on as with `/attack`, style queued;
- for a spell: no cast until the target is in range;
- the message `Seq <n>: waiting for target...` instead of the step message.

### Timeout of the WAITING state

- The timeout is **5 seconds**.
- It counts **only** while the target is out of reach (for spells: range; for styles also direction and view).
- The check runs in the sequence's timer (250 ms).
- If the target becomes reachable within 5 seconds:
  - the wait ends;
  - the step starts;
  - the message `Seq n: i/total <name>` is sent when the step really starts.
- When the 5 seconds run out:
  - stop with `Seq n stopped: Target not reached in time.`;
  - a queued style, if any, is removed (`NextCombatStyle = null`, only if it is still the one the sequence put there);
  - for styles, attack mode **stays on**, as with `/attack`.

### While waiting

All the stop rules apply:

- target change;
- target dead or no longer valid;
- leaving attack mode (only sequences with at least one style);
- death, stun, mez or silence (for spell steps);
- manual style (only sequences with at least one style);
- manual spell;
- `/seq stop`;
- another `/seq <n>`;
- `setid`, `set`, `backup`, `weapon` or `clear` of the **same** sequence.

---

## 8. When the sequence moves on and when it stops

### It moves on only if

**Style:**

- the hit is `HitStyle`;
- the style actually made is **the same** as the expected one, by `InternalID`;
- the target has not changed;
- the player is alive and not stunned/mesmerized.

**Spell:**

- the cast reached its end (`CastFinished`, spell gone off);
- a resist counts as a success;
- the target has not changed;
- the player is alive and not stunned/mesmerized/silenced.

After a successful step it queues or starts the next step and sends `Seq n: i/total name`.

### It stops on

- miss, parry, block, evade, fumble;
- style not made (`HitUnstyled`);
- **backup used** because the step's style did not meet its prerequisites: stop **after the hit** with `Seq n stopped: <style> not usable, backup <backup> used.`;
- backup chosen but not possible (prerequisites, endurance, range): ordinary stop of the step's style;
- style replaced by another style;
- style dropped from the queue;
- target changed;
- target dead;
- target no longer valid;
- leaving attack mode (only sequences with at least one style);
- death of the player;
- stun, mez, silence (spell steps);
- manual style (only sequences with at least one style; skill window, quickbar, RA style);
- manual weapon switch (only sequences with at least one style; `Manual weapon change.`);
- **manual spell** (quickbar, skill window, `/buff`);
- `/seq stop`;
- another `/seq <n>` (which stops the old one and starts the new one);
- `setid` of the same running sequence, if it succeeds (silent stop);
- `set` of the same running sequence, if it succeeds (`Sequence changed.`);
- `backup` of the same running sequence, if it succeeds (`Sequence changed.`);
- `weapon` of the same running sequence, if it succeeds (`Sequence changed.`);
- `clear` of the same running sequence, if it succeeds (`Sequence cleared.`);
- a respec or a trainer that resets the styles, with the name of the missing style;
- not enough endurance before the hit (`not enough endurance`);
- spell interrupted, out of power, in reuse, with a target not valid or not in view, or a player who cannot cast;
- target not reached within 5 seconds of a waiting start (`Target not reached in time.`).

At the end of the last step it sends `Seq n complete.`.

The style queued by the sequence is **not** treated as manual. The spell cast by the sequence is **not** treated as manual. The weapon switch made by the sequence at the start is **not** treated as a manual switch.

### Outcome of the backup

- If the step's style can be made, the backup stays queued but **is not used**: the step moves on as today.
- If the step's style cannot be made and the backup is chosen, the hit uses the backup. If the hit goes off (even if it is then parried, blocked, evaded or missed), the sequence stops with `Seq n stopped: <style> not usable, backup <backup> used.`
- If the backup cannot be made either (`HitUnstyled`) or does not go off for endurance/range, the ordinary stop of the step's style applies (`<style> was not executed.` or `not enough endurance.`).
- The backup is **never** queued in spell steps and does not change their outcome.

### Style after a spell

When a spell has finished and the next step is a style:

- the style is queued as today, together with the sequence's backup;
- if melee attack is off, it is turned on again (`RequestStartAttack`).

### Melee attack

- If the sequence has at least one style, the attack is turned on when needed (first style step, or a style after a spell).
- A spells-only sequence does not turn the attack on.
- A non-instant spell stops the attack as from the quickbar; the next style turns it on again.

### Melee actions in spells-only sequences

A sequence **without weapon styles** (all steps `p<id>`) is not interrupted by melee actions:

- a weapon style used by hand (quickbar, styles window, `/style` or anything else) is made normally;
- the sequence goes on from the step it was at;
- entering or leaving melee attack mode does not stop the sequence.

All the other interruptions still apply: manual spell, target change, death/stun/mez/silence, `/seq` again, `/seq stop`, cast interrupted, not enough power, etc.

If the manual style and the sequence's spell overlap, the game's ordinary rules apply (a non-instant cast stops the attack as from the quickbar). The sequence stops only if the cast of its step fails or is interrupted, with the ordinary stop message.

A sequence **with at least one style** keeps the earlier behaviour: a manual style and leaving attack mode stop it.

---

## 9. Interaction with the other `/seq` commands

| Command | Behaviour with a running sequence |
|---|---|
| `/seq sync` | **Read-only**: does not stop the sequence, sends only `@@SEQ` |
| `/seq list` | **Read-only**: does not stop the sequence, lists |
| `/seq help` or `/seq` | **Read-only**: does not stop the sequence, help |
| `/seq setid <n>` | If n is the running sequence and the operation succeeds: silent stop. If n is another one: saves without touching the running one. If it fails: no change and the running one goes on. Then `@@SEQ`. Accepts `b<id>` and `w0`/`w1`. |
| `/seq set <n>` | Like `setid`; if n is the running sequence and it succeeds: `Seq n stopped: Sequence changed.`, then `saved` + `@@SEQ`. Keeps the backup and the weapon only if the new sequence has at least one style. |
| `/seq backup <n> <style>` or `clear` | Like `set`; if n is the running sequence and it succeeds: `Seq n stopped: Sequence changed.`, then `saved` + `@@SEQ`. |
| `/seq weapon <n> <standard\|twohanded\|clear>` | Like `backup`; if n is the running sequence and it succeeds: `Seq n stopped: Sequence changed.`, then `saved` + `@@SEQ`. |
| `/seq clear <n>` | Like `setid`; if n is the running sequence and it succeeds: `Seq n stopped: Sequence cleared.`, then `cleared` + `@@SEQ`. Also removes the backup and the weapon. |
| `/seq <n>` | Unchanged: stops the old one and starts the new one from step 1 |
| `/seq stop` | Unchanged: stops the running sequence |
| `/seq <unknown command>` | Help, read-only: does not stop the sequence |

---

## 10. Persistence

The definitions are per character and are saved in the database:

```text
DOLCharacters.SerializedStyleSequences
```

Internal format:

```text
1:123,456,p5310,b1300,w0;2:;3:789,w1;4:;5:;6:;7:;8:;9:;10:
```

- Styles are numbers without a prefix.
- Spells are `p<InternalID>`.
- The backup is `b<InternalID>`, at most one per entry.
- The weapon is `w0` (Standard) or `w1` (TwoHanded), at most one per entry.
- The backup and the `w` token are **always at the end** when the server writes: the backup first, then `w`.
- Old sequences with numbers only stay valid and are read as styles.
- Old sequences without `b` stay valid and simply have no backup.
- Old sequences without `w` stay valid and simply have no weapon.
- A `b` or a `w` without at least one style step is ignored when read and never written.
- The backup and the `w` token do not count among the 6 steps.
- `set` keeps the backup and the weapon only if the new sequence has at least one style; `setid` replaces everything (without `w` it removes the weapon); `clear` removes everything.
- Loaded at login.
- Saved after `set`/`setid`/`backup`/`weapon`/`clear`.
- Also saved at logout/character save.
- The **running** state is not saved.
- After login the window must ask for `/seq sync`; the server does not send it on its own.

---

## 11. Plain-text errors

Errors are not `@@SEQ` lines: they are ordinary `CT_System` messages.

Examples:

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

Range, direction and view no longer give errors at the start: the sequence starts waiting.
The window must show these texts and must not update its state if the operation failed.

---

## 12. Client-side acceptance tests

### Sync and read-only commands

1. Sequence running, `/seq sync` → **only** the `@@SEQ` line arrives and the sequence goes on.
2. Sequence 1 running, `/seq setid 2 ...` → saved, sequence 1 goes on.
3. Sequence 1 running, `/seq setid 1 ...` → sequence 1 stops with no message, `@@SEQ` arrives.
4. Sequence running, `/seq list` and `/seq help` → text, and the sequence goes on.
5. Sequence 1 running, `/seq clear 1` → `Seq 1 stopped: Sequence cleared.`, `Seq 1: cleared.`, `@@SEQ` with `1:`.
6. `/seq setid 1 1204,p5310,1207` → this arrives:
   ```text
   @@SEQ 1:1204,p5310,1207;2:;3:;4:;5:;6:;7:;8:;9:;10:
   ```
7. `/seq set 2 Minor Heal` → an `@@SEQ` line with `p<id>` arrives.
8. `/seq clear 1` → an `@@SEQ` line with `1:` arrives.
9. All 10 sequences full with 6 IDs, a backup and a `w` token → the line arrives whole and is parsed; the `w` token adds up to 3 characters per entry, so the worst case must be checked again against the 512 limit (see open point 2).
10. Sequence saved with an ID no longer known → the sync includes it; the window shows it as invalid; a `setid` of that sequence is refused with no change.
11. Window opened → `/seq sync` → the line arrives.
12. Login → no automatic `@@SEQ` line.

### Spells

13. `/seq setid 1 p<id>` with a known spell → sync with `p<id>`.
14. `/seq setid 1 p<id>` with an unknown spell → error, no sync, sequence unchanged.
15. Spells-only sequence: starts without a weapon and without turning the attack on.
16. Harmful spell on the current target: starts, `Seq 1: 1/1 <name>` arrives, at the end of the cast `Seq 1 complete.`
17. Resist: counts as a success, the sequence moves on or completes.
18. Spell interrupted: `Seq 1 stopped: The cast was interrupted.`
19. Not enough power: `Seq 1 stopped: not enough power.`
20. Spell in reuse: `Seq 1 stopped: the spell is still in reuse.`
21. Target not valid / not in view: stop with the reason.
22. Target out of range: `Seq 1: waiting for target...`; within 5 s it starts; after 5 s `Target not reached in time.`
23. Manual spell during the sequence: `Seq 1 stopped: Manual spell <name>.`
24. Style after a spell: at the end of the cast the style is queued and the attack starts again.
25. Spell after a style: the style hits, then the cast starts.
26. Spells-only sequence running, style used by hand: the style is made, the sequence does **not** stop and goes on from the current step.
27. Spells-only sequence running, entering or leaving attack mode: the sequence does **not** stop.
28. Sequence with at least one style running, manual style or leaving the attack: stop as before.
29. Spells-only sequence running, manual spell: stop `Manual spell <name>.`

### Ordinary combat

30. Opener + two follow-ups: `Seq 1: 1/3`, `2/3`, `3/3`, then `Seq 1 complete.`
31. A mob that parries: `Seq 1 stopped: <style> was parried.`
32. Target change or manual style in a sequence with styles: immediate stop.
33. Logout/login: the sequence is still defined; it starts again from 1.

### Backup style

34. `/seq setid 3 1204,p5310,1207,b1300` → the `@@SEQ` line has `3:1204,p5310,1207,b1300`.
35. `/seq setid 3 1204,b1300,p5310,1207` → the `@@SEQ` line writes the backup at the end: `3:1204,p5310,1207,b1300`.
36. `/seq setid 3 1204,b1300,b1400` → error, no sync, sequence unchanged.
37. `/seq setid 3 p5310,b1300` → error (`A backup style requires at least one style step.`), no sync.
38. `/seq setid 3 1204,b9999` with `b9999` unknown → error, no sync.
39. 6 steps + `b<id>` → accepted; 7 steps + `b<id>` → "at most 6" error.
40. Old sequence without `b` → stays valid, no backup.
41. `/seq backup 3 Taunt` → `Seq 3: saved.` + `@@SEQ` with `3:...,b<id>`; `/seq list` shows `backup: Taunt`.
42. `/seq backup 3 clear` → `Seq 3: saved.` + `@@SEQ` without `b`; the steps stay.
43. `/seq set 3 <style>` after a backup → the backup stays; `/seq set 3 <spells only>` → the backup goes.
44. Style step without its prerequisites, backup that goes off → the backup's hit is made, then `Seq n stopped: <style> not usable, backup <backup> used.`
45. Style step made → the backup is not used, the sequence moves on.
46. Style step without its prerequisites and a backup that cannot be made either → ordinary stop of the step's style.
47. Spell step → the backup is not queued and does not change the outcome.

### The sequence's weapon

48. `/seq setid 3 1204,p5310,w1` → the `@@SEQ` line has `3:1204,p5310,w1`.
49. `/seq setid 3 w0,1204` → the `@@SEQ` line writes the token at the end: `3:1204,w0`.
50. `/seq setid 3 1204,b1300,p5310,w1` → the `@@SEQ` line writes `3:1204,p5310,b1300,w1`.
51. `/seq setid 3 w0,w1,1204` → error `A sequence can contain at most one weapon.`, no sync.
52. `/seq setid 3 p5310,w0` → error `A weapon requires at least one style step.`, no sync.
53. `/seq weapon 3 standard` → `Seq 3: saved.` + `@@SEQ` with `3:...,w0`; `/seq list` shows `weapon: one-handed`.
54. `/seq weapon 3 twohanded` → `Seq 3: saved.` + `@@SEQ` with `3:...,w1`; `/seq list` shows `weapon: two-handed`.
55. `/seq weapon 3 clear` → `Seq 3: saved.` + `@@SEQ` without `w`; the steps stay.
56. Sequence 3 running, `/seq weapon 3 standard` → first `Seq 3 stopped: Sequence changed.`, then `saved` + `@@SEQ`.
57. Sequence with `w1` and `Standard` as the active weapon → at the start the server switches to `TwoHanded` and the sequence starts; the switch gives no `Manual weapon change.`
58. Sequence with `w1` but no usable two-handed weapon → it does not start; `Seq n stopped: no two-handed weapon equipped.`
59. Sequence with `w0` but an empty right-hand slot → it does not start; `Seq n stopped: no one-handed weapon equipped.`
60. Sequence with styles running, manual weapon switch → `Seq n stopped: Manual weapon change.`
61. Spells-only sequence running, manual weapon switch → the sequence goes on.
62. `/seq set 3 <style>` after `w1` → the weapon stays; `/seq set 3 <spells only>` → the weapon goes.

---

## 13. Open points to confirm in game

1. **`InternalID` vs `Style.ID` / `Spell.ID`**: the server uses the `InternalID` values, the fields of packet `0x16/1`.
2. **Chat line length**: with 10 full sequences (6 steps + backup) the worst case was about **506 characters**; the `w` token adds up to 3 characters per entry (about 30 more) and can take the line past 512. Check that the client's chat parser accepts the whole line; if it does not, the `w` token needs another transport.
3. **Reachability while waiting**: the timer checks range, `IsObjectInFront` (styles) and `TargetInView` every 250 ms.
4. **Message order**: `Seq n: i/total` for a spell arrives when the cast starts, not when it ends.
5. **5 s timeout**: timer precision 250 ms; check the edge case where the target comes into range around the fifth second.
6. **Saving**: real changes are saved at once; only useless writes are skipped. There is no debounce.
7. **Read-only**: check in game that `sync`, `list` and `help` really do not stop a running sequence, also while waiting.
8. **Focus/channel spells**: the behaviour of the next step after a focus spell must be checked in game.
9. **Backup in combat**: check in game that the backup the game picks really shows up when the step's style lacks its prerequisites, that the sequence stops after that hit and that a parried/blocked/evaded backup gives the message `not usable, backup ... used.`. Also check the case where the backup cannot be made either.
