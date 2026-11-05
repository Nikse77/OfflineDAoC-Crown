# World scripts

The game database holds two kinds of data: the **world** (mobs, items, keeps, doors, server properties, quest data) and the **player's
progress** (accounts, characters, inventories, bots, guilds). This folder holds the changes to the world, one numbered SQL script each.

## How a version's world is made

- **The base** is the clean world database of release 0.1: the owner's own game database with his progress removed
  (`progress-policy.json` lists the progress tables; `release-world-defaults.json` restores keeps, doors and relics). It is a binary
  file, so it is never in Git: it is kept in the project's Releases.
- **The scripts** in this folder take the base to a later version. Release 0.1 needs none, so the folder starts empty (apart from this file).
- **The clean world of version N** is the base plus every script up to N. A check must prove that (see below).

## Rules for a script

- Name: `NNNN_short-description.sql` (four digits, in the order they are applied), for example `0001_raise-immunity-timer.sql`.
- Plain SQLite SQL, **idempotent** (running it twice changes nothing more) and touching only world tables, never progress tables.
- It records itself in the ledger as its last statement, in the table `offline_world_migrations`
  (`MigrationId`, `AppliedUtc`, `Description`, `ArchivedRows`):

  ```sql
  INSERT OR IGNORE INTO offline_world_migrations (MigrationId, AppliedUtc, Description, ArchivedRows)
  VALUES ('0001_raise-immunity-timer', strftime('%Y-%m-%dT%H:%M:%fZ', 'now'), 'Immunity after resurrection 60 -> 90 s', 0);
  ```
- A script is never edited after a release has shipped it: a correction is a new script.
- Apply scripts only with the server stopped, to a copy first.

## The check (to be written)

A tool applies the scripts to the base and compares the result with the clean world of the version (same tables, same rows, same ledger).
It is not written yet, nor is the release system: see section 13 of [docs/WORKFLOW-AND-COMMANDS.md](../docs/WORKFLOW-AND-COMMANDS.md).

## The 0.1 base: server properties that differ from the original project

The parameters the owner chose for the base (all other `ServerProperty` rows equal the original project's defaults):

| Category | Key | Value |
|---|---|---|
| atlas | `allow_bg_claim` | True |
| atlas | `immunity_timer_flat_length` | 90 |
| autonomous | `pve_realm_event_announcements` | False |
| autonomous | `rvr_battleground_announcements` | False |
| autonomous_population | `hard_active_cap` | 0 |
| autonomous_population | `population_enabled` | true |
| classes | `disabled_classes` | 33;34;39;58-62 |
| classes | `enable_sluaghbinder` | False |
| classes | `slash_level_target` | 19 |
| guild | `guilds_claim_limit` | 3 |
| pvp | `allow_all_realms_df` | True |
| pvp | `bg_release_to_portal_keep` | True |
| rates | `mana_regen_amount_halved_below_50_percent` | False |
| rates | `mana_regen_amount_modifier` | 3 |

The first start is empty: `active_target` is 0 (`offline_population_settings.ActiveTarget` too), `xp_rate` and `bot_xp_rate` are 1 and
`login_minimum_level` is 1. The bots are created from the launcher.
