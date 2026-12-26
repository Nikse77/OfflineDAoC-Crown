# Armor Set Studio

Owner 2026-12-12. A separate program next to the dashboard that adds a new armor set of the owner, or edits one of the owner's
sets, for the **Catacombs figure models**: the owner paints PNGs on the game's layouts, the program puts them into the client and
offers the new pieces at the **Bounty Reskin Master**. Stock sets and the crowns are never touched.

**Since 2026-12-26 it works for the new client (Crown Client) alone** (owner). The files of the original client in `app` are only
read, for the stock layouts and models; what the owner makes is written to `client-opendaoc\crown-client\sets`. The original
client keeps the sets it had on that day and does not get new ones, new pictures or new names.

Source: `source/tools/OfflineDaoc.ArmorSets` (the window, `ArmorSetStudio.exe`), `source/tools/OfflineDaoc.ArmorSets.Core` (the
logic), `source/tools/OfflineDaoc.ArmorSets.Tests`. Icon: `tools/claude-version/make_armor_set_studio_icon.py`.

## 1. Start

- `playable\ARMOR SET STUDIO.cmd`, or the **Armor Set Studio** shortcut on the desktop (written by `install.ps1`).
- The program lives in `playable\runtime\armor-set-studio`. It finds `runtime\client-opendaoc` by itself; elsewhere it asks for
  the folder once and remembers it (`%LOCALAPPDATA%\OfflineDaoc\armor-set-studio.txt`).

## 2. What a set is

A set is five items (Breast, Legs, Arms, Gloves, Boots), shaped as the five stock items of its material, named `<set> <piece>`,
that wear six pictures of the owner. It has no shapes of its own, so the new client needs no conversion of its people: it reads
`crown-client\sets\sets.csv` and the pictures beside it (`<texture>.dds`, DXT1 with every mip level) when it starts
(`repo-client`, `client/sets.h`):

```
model;like;name;pictures
4842;46;Royal Armor Breast;man=cata_royal_pltbody01_03_m woman=cata_royal_pltbody01_03_f
4843;47;Royal Armor Legs;legs=cata_royal_cthlegs01_plt03
4907;63;Royal Chain Alb Cap Helm - Albion Chain Helmet 1 (Cap);helm=helm_royalchainalbcap
```

`model` is the item's model number, as the server and the Bounty Reskin Master know it; `like` the stock item it is shaped as; the
parts are `man`, `woman` (the body), `arms`, `gloves`, `legs`, `boots` and `helm`. A thing whose picture is missing wears the stock
one. The 17 sets and 7 helm looks of the original client's files were taken over on 2026-12-26 (`repo-client`,
`tools/old_sets.py`), with the same numbers, names and pictures.

| Material | Stock items copied |
|---|---|
| Plate | 46-50 (Alb Plate 1) |
| Chain | 41-45 |
| Leather | 36-40 |
| Studded | 51, 52, 53, 80, 54 (Alb Riveted) |
| Reinforced | 383-387 (Celtic Reinforced 1) |
| Scale | 388-392 (Celtic Scaled 1) |
| Cloth | 139-143 |

## 3. Use

- **New set**: type the name (3 to 40 letters, digits, spaces, apostrophes or dashes; not used by another item or set) and
  choose the material. The program shows the item ids it will take (the first free ones, in the game's table and in the list) and the names.
- **Edit a set**: pick it on the left. Material and ids do not change; load only the textures to change.
- **Rename a set** (owner 2026-12-12): pick it, type the new name and press **Rename** (same rules as a new name, case changes
  allowed). It writes the list and the reskin file, after a backup, and changes nothing else: ids and texture names stay (the
  textures keep the old look word, so a new set cannot take the old name). The Bounty Reskin Master shows the new name; items
  already reskinned and the companions keep their model ids, and the names of items in the game come from the server, so they
  do not change. Loaded textures are not installed by a rename.
- **Download template**: a zip with the six stock layouts of the material, at the game's size, named as the program expects
  them back (`cata_<look>_<layout>.png`). For a set of yours, **Download current textures** gives its textures as they are.
- **Load PNG** per texture, or **Load PNGs from a zip / folder**: a file goes to the texture whose layout name it ends with.
  A painting of another size is resized to the game's (Lanczos); the preview shows the texture as the game will get it
  (DXT1). A new set needs all six textures.
- **Install**: shows the files it will write and asks for confirmation. The new client may run meanwhile: it shows the change
  after its next start.
- **Safety** (owner 2026-12-12): one window at a time (a second start says it is already open). Before Install or Rename writes,
  the list and the pictures must still be as the program read them; if another install, a restore or a client update changed them,
  nothing is written, the files are read again and the change is made again. A missing texture of a set shows "Missing": load its
  picture (`runtime\armor-sets\paintings` keeps the last installed one) and Install puts it back. An unexpected error is shown in a
  message instead of closing the program.

## 3b. Helms (owner 2026-12-13)

The main window has two tabs (owner 2026-12-14): **Armor sets** and **Helms** (until then a separate window opened by
**Helms...**). Both stay open; a tab shown again reads the files again when the other tab or a restore changed them, and the
old-read guard before every write stays. **Restore a backup...** is in the Armor sets tab and reads both tabs again. A **helm look** is one picture worn by one helm
item per **shape** the owner ticks:

- In `objects.csv` a stock helm has its texture in column 12 (Helm) and its twelve Catacombs models, one per race, in columns
  79-90. A helm of the owner takes the models of the stock helm it is `like`, with the look's picture on all of them.
- Helms that share a model also share the texture layout, so one painting fits every shape of a **layout**:
  **Classic** (template `b_plt1_helm1`, 256x256): 15 shapes, the classic helms of the three realms (Albion, Norse, Celtic,
  cap and full); **ToA** (template `toa_o_plt1_helm1`, 512x256): 9 shapes, Oceanus helms 1-3 of each realm. Since 2026-12-14
  every other stock headgear family is a layout too (29 in all): ToA Winged Helm, ToA Crown (Zahur, Coral), the three realms'
  tiaras (the Albion one with the VFX eye masks, the pumpkin and the tentacled mask), the nine masks (skull, plague, feline,
  satyr, golden eye, horned, slitted, devour, death), the Yule hat and the single hats (Gandalf, Robin Hood, fur cap, tarboosh,
  leaf, wing, jester, stag, wolf).
- A look is one picture `helm_<look>`; each shape is a row of the list, like its stock helm (the lowest id with those models), named
  `<look> Helm - <stock helm name>`.
- **Download templates** saves a zip with every stock texture of the layout, one per material (Classic 11, ToA 24: chain, cloth,
  leather, plate, scale, studded for Atlantis, Oceanus, Stygia and Volcanus; the other layouts 1 to 4), named
  `<layout>-<material>-<texture>.png` (spaces in the layout name become dashes; the owner's own crowns are not offered): start
  from any of them; one PNG is loaded for the whole look. All the shapes of a layout wear the same texture, each on its own
  parts of it: a cap and a full helm of the Classic layout both wear `b_chn1_helm1`, for example.
- **Preview** (owner 2026-12-14, under the textures): choose a shape and see it in 3D wearing the loaded picture as the game gets it
  (else the look's texture now, else the stock layout); **Turn** and **Tilt** rotate it. The model is the shape's first
  Catacombs model (`items.csv` row, `app\items\<name>.nif`), read without its node transforms, centred, simple light, no head.
  A few models are in a newer NIF format and have no preview: the Bonedancer Commander helm, the VFX eyes, the pumpkin heads,
  the tentacled masks and the Yule hats.
- The Bounty Reskin Master offers every item of every look as a helm, for any helm, whatever the realm.
- An existing look: a new picture changes all its helms; more shapes can be ticked; shapes made stay (items in the game may wear
  them). **Rename** renames the look and all its helms; ids and the texture name stay. A missing texture shows as missing; loading
  the picture puts it back.

## 4. What Install writes

1. A backup of every file it is about to change in `runtime\armor-sets\backups\<set>-<date-time>\`, with `armorset-backup.txt`
   (the list).
2. `client-opendaoc\crown-client\sets`: the textures, then `sets.csv`. Each file is written to a temporary name and moved over the
   old one.
3. The paintings as painted in `runtime\armor-sets\paintings\<texture>.png` (this PC only).
4. `runtime\data\armor_set_looks.csv` (next to the database): one row `id;name;category` per piece of every owner set
   (Breast torso, Legs legs, Arms arms, Gloves hands, Boots feet) and one row per helm of every helm look (category helm). The
   Bounty Reskin Master reads it again whenever it changes, so the set is offered at the next hand-over, with no restart (log
   `ARMORY_RESKIN_OWNER_LOOKS`).
5. A check of the written files: the set is listed, its textures are there, the reskin file lists it.

The LAN PCs get the folder with the dashboard's client update (`client-sync-files.txt` lists `crown-client/sets`): a new set is some
hundred KB. **Restore a backup** puts every file of a backup back and removes the files that install added. The backups made before
2026-12-26 (`runtime\client-opendaoc-backup-armorset-*`) belong to the original client's files and are no longer offered.

## 5. Install

Armor Set Studio is its own component of `tools/dev-workflow/install.ps1`, **`studio`**, with its own version
`0.2.<VERSION.STUDIO>` (shown in the window title); `all` installs it too. `-Components studio` leaves the server and the
dashboard as they are: its tests run first, an open Armor Set Studio stops the install, then it is built and copied to
`runtime\armor-set-studio`, `ARMOR SET STUDIO.cmd` is copied to `playable`, the desktop shortcut is written when missing or wrong
and, when `runtime\data\armor_set_looks.csv` is missing, that file is written (`ArmorSetStudio.exe --write-reskin-file`): the
server reads it, and without it the owner's sets leave the Bounty Reskin Master.

## 6. Limits

- Only the Catacombs figure models (the owner does not use the classic ones).
- Helms: the stock headgear layouts listed above; one painting covers every shape of a layout.
- No deletion: items in the database keep the model ids.
- The companions' looks (`CompanionArmorAppearance`) use fixed models of the owner's sets: editing those sets changes them too.
- Textures the program does not change are not written again.
