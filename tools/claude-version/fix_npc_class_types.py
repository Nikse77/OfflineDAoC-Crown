"""Owner 2026-11-10: fixes the NPC class names the server cannot load (one error per start each).

 - The NPC templates of Scout Argyle and Qan'ris Duros name their class without the namespace ("ScoutArgyle"); the classes exist as
   DOL.GS.ScoutArgyle and DOL.GS.QanrisDuros (the Mob rows already say so). The template is corrected, so they are the real NPCs again.
 - The mob "drakoran mage" has the class "0"; its template says DOL.GS.GameNPC, which is what the server used anyway.
 - Scholar Nenet (DOL.GS.Scholar, part of the Atlantis artifact system, whose code is commented out here) is removed: it answers nothing.
The three Parthanan Farm Controllers are left (their class does not exist, but they are marked "DO NOT REMOVE").

    python -I fix_npc_class_types.py            (server must be stopped)
    python -I fix_npc_class_types.py restore    (puts everything back)
    python -I fix_npc_class_types.py --db PATH  (another database file)
"""
import json, os, sqlite3, subprocess, sys

HERE = os.path.dirname(os.path.abspath(__file__))
DB = os.path.normpath(os.path.join(HERE, '..', '..', 'runtime', 'data', 'opendaoc.sqlite3.db'))
if '--db' in sys.argv:
    DB = os.path.abspath(sys.argv[sys.argv.index('--db') + 1])
if not os.path.exists(DB):
    # A repository checkout: the playable install sits next to it.
    alt = os.path.normpath(os.path.join(HERE, '..', '..', '..', 'playable', 'runtime', 'data', 'opendaoc.sqlite3.db'))
    if os.path.exists(alt):
        DB = alt
BACKUP = os.path.join(os.path.dirname(DB), 'fix_npc_class_types.backup.json')
TEMPLATE_FIXES = {'ScoutArgyle': 'DOL.GS.ScoutArgyle', 'QanrisDuros': 'DOL.GS.QanrisDuros'}


def main():
    if 'coreserver' in subprocess.run(['tasklist'], capture_output=True, text=True).stdout.lower():
        sys.exit('Stop the server first.')
    con = sqlite3.connect(DB)
    cols = [r[1] for r in con.execute('PRAGMA table_info(Mob)')]
    if 'restore' in sys.argv:
        saved = json.load(open(BACKUP, encoding='utf-8'))
        with con:
            for key, old in saved['templates'].items():
                con.execute('UPDATE NpcTemplate SET ClassType=? WHERE TemplateId=?', (old, key))
            for key, old in saved['mobs'].items():
                con.execute('UPDATE Mob SET ClassType=? WHERE Mob_ID=?', (old, key))
            for row in saved['removed']:
                con.execute(f"INSERT INTO Mob ({','.join(cols)}) VALUES ({','.join('?' * len(cols))})", [row[c] for c in cols])
        os.remove(BACKUP)
        print('restored')
        return
    if os.path.exists(BACKUP):
        sys.exit('Already applied (a backup file exists); restore it first.')

    templates = {key: cls for key, cls in con.execute('SELECT TemplateId, ClassType FROM NpcTemplate') if cls in TEMPLATE_FIXES}
    mobs = {key: cls for key, cls in con.execute("SELECT Mob_ID, ClassType FROM Mob WHERE ClassType='0'")}
    removed = [dict(zip(cols, r)) for r in con.execute(
        'SELECT * FROM Mob WHERE NPCTemplateID IN (SELECT TemplateId FROM NpcTemplate WHERE ClassType=?)', ('DOL.GS.Scholar',))]
    json.dump({'templates': templates, 'mobs': mobs, 'removed': removed}, open(BACKUP, 'w', encoding='utf-8'), indent=1)
    with con:
        for key, cls in templates.items():
            con.execute('UPDATE NpcTemplate SET ClassType=? WHERE TemplateId=?', (TEMPLATE_FIXES[cls], key))
        for key in mobs:
            con.execute("UPDATE Mob SET ClassType='DOL.GS.GameNPC' WHERE Mob_ID=?", (key,))
        for row in removed:
            con.execute('DELETE FROM Mob WHERE Mob_ID=?', (row['Mob_ID'],))
    print(f"{len(templates)} templates corrected, {len(mobs)} mob classes set to GameNPC, {len(removed)} NPCs removed ({[r['Name'] for r in removed]})")
    print(f'(backup {os.path.basename(BACKUP)})')


if __name__ == '__main__':
    main()
