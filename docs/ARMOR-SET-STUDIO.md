# Armor Set Studio

Owner 2026-12-12. A separate program next to the dashboard that adds a new armor set of the owner, or edits one of the owner's
sets, for the **Catacombs figure models**: the owner paints PNGs on the game's layouts, the program puts them into the client and
offers the new pieces at the **Bounty Reskin Master**. Stock sets and the crowns are never touched.

Source: `source/tools/OfflineDaoc.ArmorSets` (the window, `ArmorSetStudio.exe`), `source/tools/OfflineDaoc.ArmorSets.Core` (the
logic), `source/tools/OfflineDaoc.ArmorSets.Tests`. Icon: `tools/claude-version/make_armor_set_studio_icon.py`.

## 1. Start

- `playable\ARMOR SET STUDIO.cmd`, or the **Armor Set Studio** shortcut on the desktop (written by `install.ps1`).
- The program lives in `playable\runtime\armor-set-studio`. It finds `runtime\client-opendaoc` by itself; elsewhere it asks for
  the folder once and remembers it (`%LOCALAPPDATA%\OfflineDaoc\armor-set-studio.txt`).

## 2. What a set is

A set is five items (Breast, Legs, Arms, Gloves, Boots), copies of the five stock items of its material, named
`<set> <piece>`. Their Catacombs skin columns of `objects.csv` (66 male body, 67 female body, 68 arms, 69 gloves, 70 legs,
71 boots) point to new `pskins.csv` rows, whose material is a new `mskins.csv` row in the owner's archive
`app\figures\Mskins\mskin097.mpk`. The classic columns stay stock: a character with the classic figure models sees the stock
armor of the material.

| Material | Stock items copied |
|---|---|
| Plate | 46-50 (Alb Plate 1) |
| Chain | 41-45 |
| Leather | 36-40 |
| Studded | 51, 52, 53, 80, 54 (Alb Riveted) |
| Reinforced | 383-387 (Celtic Reinforced 1) |
| Scale | 388-392 (Celtic Scaled 1) |
| Cloth | 139-143 |

The program lists as "your sets" every item whose Catacombs column leads to `mskin097.mpk`: in December 2026 the eleven sets
Royal Armor, Silver Armor, Royal Chain, Royal Leather, Regal Mage Cloth, Royal Guard Plate/Chain/Cloth, Royal Studded Leather,
Royal Reinforced Leather and Royal Scale Armor (items 4842-4896).

## 3. Use

- **New set**: type the name (3 to 40 letters, digits, spaces, apostrophes or dashes; not used by another item or set) and
  choose the material. The program shows the item ids it will take (after the last ones) and the names.
- **Edit a set**: pick it on the left. Material and ids do not change; load only the textures to change.
- **Rename a set** (owner 2026-12-12): pick it, type the new name and press **Rename** (same rules as a new name, case changes
  allowed). It writes `app\gamedata.mpk` (the five items become `<new name> <piece>`, the set's pskins rows `<new name> Cata`; every
  other line keeps its bytes) and the reskin file, after a backup, and changes nothing else: ids and texture names stay (the
  textures keep the old look word, so a new set cannot take the old name). The Bounty Reskin Master shows the new name; items
  already reskinned and the companions keep their model ids, and the names of items in the game come from the server, so they
  do not change. Loaded textures are not installed by a rename.
- **Download template**: a zip with the six stock layouts of the material, at the game's size, named as the program expects
  them back (`cata_<look>_<layout>.png`). For a set of yours, **Download current textures** gives its textures as they are.
- **Load PNG** per texture, or **Load PNGs from a zip / folder**: a file goes to the texture whose layout name it ends with.
  A painting of another size is resized to the game's (Lanczos); the preview shows the texture as the game will get it
  (DXT1). A new set needs all six textures.
- **Install**: shows the files it will write and asks for confirmation; refuses while `game.exe` runs on this PC.
- **Safety** (owner 2026-12-12): one window at a time (a second start says it is already open). Before Install or Rename writes,
  `gamedata.mpk` and `mskin097.mpk` must still be as the program read them; if another install, a restore or a client update
  changed them, nothing is written, the files are read again and the change is made again. A texture of a set missing from
  `mskin097.mpk` shows "Missing from mskin097.mpk": load its picture (`tools\skins` keeps the last installed one) and Install
  puts it back. An unexpected error is shown in a message instead of closing the program.

## 3b. Helms (owner 2026-12-13)

The main window has two tabs (owner 2026-12-14): **Armor sets** and **Helms** (until then a separate window opened by
**Helms...**). Both stay open; a tab shown again reads the files again when the other tab or a restore changed them, and the
old-read guard before every write stays. **Restore a backup...** is in the Armor sets tab and reads both tabs again. A **helm look** is one picture worn by one helm
item per **shape** the owner ticks:

- In `objects.csv` a helm has its texture in column 12 (Helm) and its twelve Catacombs models, one per race, in columns 79-90;
  column 91 (Cata Helm Texture) gives the Catacombs models a texture of their own. The test of 2026-12-13 ("Test Helm Red", a
  copy of item 64 with a red texture in columns 12, 22 and 91) showed red on the Catacombs models.
- Helms that share a model also share the texture layout, so one painting fits every shape of a **layout**:
  **Classic** (template `b_plt1_helm1`, 256x256): 15 shapes, the classic helms of the three realms (Albion, Norse, Celtic,
  cap and full); **ToA** (template `toa_o_plt1_helm1`, 512x256): 9 shapes, Oceanus helms 1-3 of each realm. Since 2026-12-14
  every other stock headgear family is a layout too (29 in all): ToA Winged Helm, ToA Crown (Zahur, Coral), the three realms'
  tiaras (the Albion one with the VFX eye masks, the pumpkin and the tentacled mask), the nine masks (skull, plague, feline,
  satyr, golden eye, horned, slitted, devour, death), the Yule hat and the single hats (Gandalf, Robin Hood, fur cap, tarboosh,
  leaf, wing, jester, stag, wolf).
- A look is a `pskins.csv` row `<look> Helm` on `helm_<look>.dds` in `app\items\pskins\pskin097.mpk`; each shape is a copy of
  its stock helm (the lowest id with those models) named `<look> Helm - <stock helm name>`, with the look's row in column 12, in
  column 22 where the stock helm had its texture there, and in column 91.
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
  them). **Rename** renames the look and all its helms; ids and the texture name stay. A texture missing from `pskin097.mpk`
  shows as missing; loading the picture puts it back.

## 4. What Install writes

1. A backup of every file it is about to change in `runtime\client-opendaoc-backup-armorset-<set>-<date-time>\`, with
   `armorset-backup.txt` (the list) and `RESTORE.txt`.
2. `app\gamedata.mpk` (new set or helm look, or new shapes: their rows added after the last ones; nothing else changes),
   `app\items\pskins\pskin097.mpk` (helm looks) and `app\figures\Mskins\mskin097.mpk` (DXT1 textures with every mip level, entries sorted by name: the client finds files by
   binary search). Each file is written to a temporary name and moved over the old one.
3. The paintings as painted in `tools\skins\<texture>.png`, added to `client-sync-files.txt` and `tools\CHECKSUMS.txt`.
4. `runtime\data\armor_set_looks.csv` (next to the database): one row `id;name;category` per piece of every owner set
   (Breast torso, Legs legs, Arms arms, Gloves hands, Boots feet) and one row per helm of every helm look (category helm). The Bounty Reskin Master reads it again whenever it changes,
   so the set is offered at the next hand-over, with no restart (log `ARMORY_RESKIN_OWNER_LOOKS`).
5. A check of the written files: the set is listed, its textures are in the archive, the archive is sorted, the reskin file
   lists it.

The LAN PCs get the client files with the dashboard's client update. **Restore a backup** puts every file of a backup back
and removes the files that install added.

## 5. Install

Armor Set Studio is its own component of `tools/dev-workflow/install.ps1`, **`studio`**, with its own version
`0.2.<VERSION.STUDIO>` (shown in the window title); `all` installs it too. `-Components studio` leaves the server and the
dashboard as they are: its tests run first, an open Armor Set Studio stops the install, then it is built and copied to
`runtime\armor-set-studio`, `ARMOR SET STUDIO.cmd` is copied to `playable`, the desktop shortcut is written when missing or wrong
and, when `runtime\data\armor_set_looks.csv` is missing, that file is written (`ArmorSetStudio.exe --write-reskin-file`): the
server reads it, and without it the owner's sets leave the Bounty Reskin Master.

## 6. Limits

- Only the Catacombs figure models (the owner does not use the classic ones; helms write column 12 too, unchecked there).
- Helms: the stock headgear layouts listed above; one painting covers every shape of a layout.
- No deletion: items in the database keep the model ids.
- The companions' looks (`CompanionArmorAppearance`) use fixed models of the owner's sets: editing those sets changes them too.
- Textures the program does not change stay byte for byte as they are in `mskin097.mpk`.
