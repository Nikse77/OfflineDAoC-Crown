"""Owner 2026-11-10: removes from the NPC templates the spell ids that name no spell (a spell missing from the Spell table, or 0).

The server logs "Tried to load a null spell into NPC template" at every start, once per such id, and skips the spell. This script
takes those ids out of the template's Spells list (the valid ones stay) so the log is clean; nothing changes in the game, since the
spell was skipped anyway.

    python -I remove_broken_npc_spells.py            (server must be stopped)
    python -I remove_broken_npc_spells.py restore    (puts the original lists back)
    python -I remove_broken_npc_spells.py --db PATH  (another database file)
"""
import json, os, re, sqlite3, subprocess, sys

HERE = os.path.dirname(os.path.abspath(__file__))
DB = os.path.normpath(os.path.join(HERE, '..', '..', 'runtime', 'data', 'opendaoc.sqlite3.db'))
if '--db' in sys.argv:
    DB = os.path.abspath(sys.argv[sys.argv.index('--db') + 1])
if not os.path.exists(DB):
    # A repository checkout: the playable install sits next to it.
    alt = os.path.normpath(os.path.join(HERE, '..', '..', '..', 'playable', 'runtime', 'data', 'opendaoc.sqlite3.db'))
    if os.path.exists(alt):
        DB = alt
BACKUP = os.path.join(os.path.dirname(DB), 'remove_broken_npc_spells.backup.json')


def main():
    if 'coreserver' in subprocess.run(['tasklist'], capture_output=True, text=True).stdout.lower():
        sys.exit('Stop the server first.')
    con = sqlite3.connect(DB)
    if 'restore' in sys.argv:
        saved = json.load(open(BACKUP, encoding='utf-8'))
        with con:
            for key, spells in saved.items():
                con.execute('UPDATE NpcTemplate SET Spells=? WHERE TemplateId=?', (spells, key))
        os.remove(BACKUP)
        print(f'restored {len(saved)} templates')
        return
    if os.path.exists(BACKUP):
        sys.exit('Already applied (a backup file exists); restore it first.')

    known = {r[0] for r in con.execute('SELECT SpellID FROM Spell')}
    changes = {}
    for key, spells in con.execute("SELECT TemplateId, Spells FROM NpcTemplate WHERE Spells IS NOT NULL AND Spells != ''"):
        separator = ';' if ';' in str(spells) else ','
        tokens = [t.strip() for t in re.split(r'[;,]', str(spells)) if t.strip() != '']
        kept = [t for t in tokens if not t.lstrip('-').isdigit() or (int(t) != 0 and int(t) in known)]
        if kept != tokens or any(t.lstrip('-').isdigit() and int(t) == 0 for t in tokens):
            changes[key] = (spells, separator.join(kept))

    json.dump({key: old for key, (old, _) in changes.items()}, open(BACKUP, 'w', encoding='utf-8'), indent=1)
    with con:
        for key, (_, new) in changes.items():
            con.execute('UPDATE NpcTemplate SET Spells=? WHERE TemplateId=?', (new, key))
    for key, (old, new) in changes.items():
        print(f'{key}: "{old}" -> "{new}"')
    print(f'cleaned {len(changes)} templates (backup {os.path.basename(BACKUP)})')


if __name__ == '__main__':
    main()
