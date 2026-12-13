'use strict';
// The actions of the web dashboard (phase 2): the buttons of the desktop dashboard, with the one key. They appear only when the dashboard's
// OPTIONS tab has "Web actions" on and the key was given here (kept for this browser session only). Every destructive one asks again.

const KEY_STORE = 'adminKey';
let adminKey = sessionStorage.getItem(KEY_STORE) || '';

function canAct() { return Boolean(capabilities?.actionsEnabled) && adminKey !== ''; }

const sleep = ms => new Promise(resolve => setTimeout(resolve, ms));

/* ---------- messages and questions ---------- */

function toast(text, bad) {
  let box = document.getElementById('toasts');
  if (!box) { box = el('div', { id: 'toasts' }); document.body.append(box); }
  const note = el('div', { class: 'toast' + (bad ? ' bad' : '') }, text);
  box.append(note);
  setTimeout(() => note.remove(), bad ? 12000 : 6000);
}

// A question with OK and CANCEL; with confirmText the person must type it exactly. Resolves to true or false.
function ask(title, text, confirmText, secret) {
  return new Promise(resolve => {
    const input = (confirmText || secret) ? el('input', { type: secret ? 'password' : 'text', autocomplete: 'off', spellcheck: 'false' }) : null;
    const ok = el('button', { type: 'button', class: 'primary' }, 'OK');
    const done = value => { overlay.remove(); resolve(value); };
    ok.addEventListener('click', () => done(secret ? input.value : true));
    const cancel = el('button', { type: 'button' }, 'CANCEL');
    cancel.addEventListener('click', () => done(secret ? '' : false));
    if (confirmText) {
      ok.disabled = true;
      input.addEventListener('input', () => { ok.disabled = input.value.trim() !== confirmText; });
    }
    const overlay = el('div', { class: 'overlay' }, el('div', { class: 'dialog' },
      el('h3', null, title), el('p', null, text),
      confirmText ? el('p', { class: 'muted' }, 'Type ', el('b', null, confirmText), ' to confirm.') : null,
      input, el('div', { class: 'buttons' }, cancel, ok)));
    document.body.append(overlay);
    input?.focus();
  });
}

/* ---------- calls ---------- */

async function act(method, path, body) {
  const response = await fetch(API + path, {
    method,
    headers: { 'X-Admin-Key': adminKey, ...(body ? { 'Content-Type': 'application/json' } : {}) },
    body: body ? JSON.stringify(body) : undefined,
  });
  let data = null;
  try { data = await response.json(); } catch { /* no body */ }
  if (response.status === 401) { adminKey = ''; sessionStorage.removeItem(KEY_STORE); drawActionsBar(); }
  if (!response.ok) {
    const error = new Error(data?.message || response.statusText);
    error.status = response.status;
    error.code = data?.code;
    throw error;
  }
  return data;
}

// A queued action: starts it, follows the job once a second, tells how it ended, and reads the world again.
async function runJob(label, method, path, body, { reload = true } = {}) {
  try {
    const job = await act(method, path, body);
    toast(label + ': started…');
    for (let i = 0; i < 900; i++) {
      await sleep(1000);
      const state = await act('GET', '/jobs/' + job.id);
      if (state.state === 'done') { toast(`${label}: ${state.message || 'done'}`); if (reload) await refresh(); return true; }
      if (state.state === 'failed') { toast(`${label}: ${state.message || 'failed'}`, true); if (reload) await refresh(); return false; }
    }
    toast(label + ': still running; look again later.', true);
  } catch (error) {
    toast(`${label}: ${error.message}`, true);
  }
  return false;
}

async function runNow(label, method, path, body) {
  try {
    const data = await act(method, path, body);
    toast(label + ': done');
    await refresh();
    return data;
  } catch (error) {
    toast(`${label}: ${error.message}`, true);
    return null;
  }
}

/* ---------- the bar of the header ---------- */

async function unlock() {
  const key = await ask('Unlock the actions', 'Paste the key from the dashboard\'s OPTIONS tab (WEB ACTIONS KEY).', null, true);
  if (!key) return;
  adminKey = key.trim();
  try {
    await act('GET', '/jobs/none'); // 404 when the key is right, 401 when it is wrong
  } catch (error) {
    if (error.status !== 404) { adminKey = ''; toast(error.message, true); drawActionsBar(); return; }
  }
  sessionStorage.setItem(KEY_STORE, adminKey);
  drawActionsBar();
  await show();
}

// True while this page waits for a start or a stop it asked for: both buttons are off.
let serverJobRunning = false;

async function startServer(ignoreLowMemory) {
  if (!ignoreLowMemory && !await ask('Start the server', 'Start the game server now?')) return;
  serverJobRunning = true;
  drawActionsBar();
  try {
    await act('POST', '/server/start', ignoreLowMemory ? { ignoreLowMemory: true } : null).then(async job => {
      toast('Starting the server…');
      for (let i = 0; i < 300; i++) {
        await sleep(1000);
        const state = await act('GET', '/jobs/' + job.id);
        if (state.state !== 'running') { toast(state.message || state.state, state.state === 'failed'); break; }
      }
    });
    await refresh();
  } catch (error) {
    if (error.code === 'low-memory' && await ask('Low memory', error.message + ' Start anyway?')) return startServer(true);
    toast(error.message, true);
  } finally {
    serverJobRunning = false;
    drawActionsBar();
  }
}

async function stopServer(force) {
  if (!force && !await ask('Stop the server', 'Stop the game server? It saves and exits cleanly.', 'STOP-SERVER')) return;
  const body = force ? { confirm: 'STOP-SERVER', forceIfNotStartedHere: true, confirmForce: 'FORCE-CLOSE-SERVER' } : { confirm: 'STOP-SERVER' };
  serverJobRunning = true;
  drawActionsBar();
  try {
    const job = await act('POST', '/server/stop', body);
    toast('Stopping the server…');
    for (let i = 0; i < 120; i++) {
      await sleep(1000);
      const state = await act('GET', '/jobs/' + job.id);
      if (state.state !== 'running') { toast(state.message || state.state, state.state === 'failed'); break; }
    }
    await refresh();
  } catch (error) {
    if (error.code === 'not-started-here' && !force &&
        await ask('Force-close the server', error.message, 'FORCE-CLOSE-SERVER')) return stopServer(true);
    toast(error.message, true);
  } finally {
    serverJobRunning = false;
    drawActionsBar();
  }
}

function drawActionsBar() {
  let bar = document.getElementById('actions');
  if (!bar) { bar = el('div', { id: 'actions', class: 'actions' }); document.querySelector('header').append(bar); }
  if (!capabilities?.actionsEnabled) { bar.replaceChildren(); return; }
  if (!adminKey) {
    bar.replaceChildren(el('button', { type: 'button', onclick: unlock }, 'UNLOCK ACTIONS'));
    return;
  }
  // Start only when the server is stopped, stop only when it runs or is starting; with no picture yet the server decides.
  const state = lastStatus?.updatedUtc ? lastStatus.serverState : null;
  bar.replaceChildren(
    el('button', { type: 'button', class: 'primary', disabled: serverJobRunning || (state !== null && state !== 'Stopped'), onclick: () => startServer(false) }, 'START SERVER'),
    el('button', { type: 'button', disabled: serverJobRunning || state === 'Stopped', onclick: () => stopServer(false) }, 'STOP SERVER'),
    el('button', { type: 'button', onclick: () => { adminKey = ''; sessionStorage.removeItem(KEY_STORE); drawActionsBar(); show(); } }, 'LOCK'));
}

/* ---------- per bot ---------- */

// The ACTIONS column of the population table: teleport to an online bot, delete one.
function botActions(bot) {
  const cell = el('span', { class: 'row-actions' });
  if (bot.state === 'Online') cell.append(el('button', { type: 'button', onclick: async event => {
    event.stopPropagation();
    await runJob('Teleport', 'POST', `/bots/${bot.id}/teleport`, null, { reload: false });
  } }, 'GO'));
  if (bot.canDelete && bot.id != null) cell.append(el('button', { type: 'button', class: 'danger', onclick: async event => {
    event.stopPropagation();
    if (!await ask('Delete a bot forever', `Permanently delete ${bot.name}, the level ${bot.level} ${bot.raceName} ${bot.className}? ` +
        'This removes the character, equipment, backpack, bank, coins and Realm Exchange listings. It cannot be undone.')) return;
    await runJob('Delete ' + bot.name, 'DELETE', '/bots/' + bot.id);
  } }, 'DELETE'));
  return cell;
}

/* ---------- the tabs ---------- */

function wrapTab(id, extra) {
  const tab = TABS.find(t => t.id === id);
  if (!tab) return;
  const original = tab.render;
  tab.render = async () => {
    const content = await original();
    if (canAct()) await extra(content);
    return content;
  };
}

wrapTab('population', content => {
  const f = filters('population', {});
  const realm = select(REALMS.map(r => [r, r]), f.realm || 'Albion', () => {});
  const level = select([['1', 'Level 1'], ['50', 'Level 50']], '1', () => {});
  const count = select([['8', '8 bots (a party)'], ['80', '80 bots']], '8', () => {});
  const create = el('button', { type: 'button', class: 'primary', onclick: async () => {
    if (!await ask('Create bots', `Create ${count.value} level ${level.value} ${realm.value} characters? They are queued for staggered login.`)) return;
    await runJob('Create bots', 'POST', '/bots', { realm: realm.value, count: Number(count.value), level: Number(level.value) });
  } }, 'CREATE');
  const deleteAll = el('button', { type: 'button', class: 'danger', onclick: async () => {
    if (!await ask('Delete every bot forever?', 'This removes every bot\'s character, equipment, backpack, bank, coins and Realm Exchange records, ' +
        'and the guilds the bots founded. Your account, player characters and player guilds are not affected. It cannot be undone.', 'DELETE-ALL-BOTS')) return;
    await runJob('Delete all bots', 'POST', '/bots/delete-all', { confirm: 'DELETE-ALL-BOTS' });
  } }, 'DELETE ALL BOTS');
  content.querySelector('.toolbar')?.append(el('span', { class: 'sep' }), realm, level, count, create, deleteAll);
});

wrapTab('frontiers', content => {
  const reset = el('button', { type: 'button', class: 'danger', onclick: async () => {
    if (!await ask('Reset keeps and relics', 'Return all keeps to their original realms, clear the guild claims and return the six relics to their home shrines. ' +
        'Characters and bots are not changed. The server must be fully stopped.', 'RESET-KEEPS-RELICS')) return;
    await runJob('Reset keeps and relics', 'POST', '/keeps/reset', { confirm: 'RESET-KEEPS-RELICS' });
  } }, 'RESET KEEPS & RELICS');
  content.prepend(el('div', { class: 'toolbar' }, reset));
});

wrapTab('events', async content => {
  const f = filters('events', {});
  const realm = select([['1', 'Albion acts'], ['2', 'Midgard acts'], ['3', 'Hibernia acts']], '1', () => {});
  const events = await call('/events');
  const target = events.find(e => e.id === f.selected);
  const confirmFor = (action, kind) => action === 'stop' ? 'STOP-EVENT' : action === 'reset-cooldown' ? 'RESET-COOLDOWN'
    : kind === 'Dragon' ? 'DRAGON-RAID'
    : ['Epic dungeon', 'Neutral raid'].includes(kind) ? 'FORCE-EXPEDITION'
    : action === 'start' && kind === 'Relic keep' ? 'RELIC-RAID' : '';
  const button = (label, action, cls) => el('button', { type: 'button', class: cls, disabled: !target, onclick: async () => {
    const needed = confirmFor(action, target.kind);
    const text = action === 'start' && needed === 'RELIC-RAID'
      ? `Start a relic raid (test) on ${target.name}? It reserves the whole relic raid army out of level 50 groups; STOP EVENT ends it.`
      : action === 'start' && needed === 'DRAGON-RAID'
      ? `Start a dragon raid (test) on ${target.name}? The dragon's own realm hunts it whatever realm acts; it reserves the whole dragon raid army out of level 50 groups; STOP EVENT ends it.`
      : action === 'start' && needed ? 'Force this expedition? It needs 300 available level 50 bots and reassigns their ordinary tasks.'
      : action === 'stop' && target.kind === 'Dragon' ? `Stop the dragon raid on ${target.name} now? It ends as failed, its groups are released and a new raid can start at once.`
      : action === 'stop' && target.kind === 'Relic keep' ? `Stop the relic raid on ${target.name} now? It ends as failed, its groups are released and a new raid can start at once. A relic already taken stays with its carrier.`
      : action === 'stop' ? `Stop the ${target.name} expedition now? The bots stop and return to their own goals.`
      : action === 'reset-cooldown' ? 'Reset this event\'s cooldown? Monsters might not have respawned yet.' : `Start ${target.name}?`;
    if (!await ask(label, text, needed || null)) return;
    await runJob(label, 'POST', `/events/${encodeURIComponent(target.id)}/${action}`, { actingRealm: Number(realm.value), confirm: needed });
  } }, label);
  content.prepend(el('div', { class: 'toolbar' }, realm, button('START EVENT', 'start', 'primary'),
    button('RESET COOLDOWN', 'reset-cooldown'), button('STOP EVENT', 'stop', 'danger'),
    el('span', { class: 'muted' }, target ? 'Selected: ' + target.name : 'Select an event first.')));
});

wrapTab('records', content => {
  const wipe = el('button', { type: 'button', class: 'danger', onclick: async () => {
    if (!await ask('Delete all records', 'Delete every Realm Records entry? This clears only the event history, not any game data.', 'DELETE-ALL-RECORDS')) return;
    await runNow('Delete all records', 'POST', '/records/delete-all', { confirm: 'DELETE-ALL-RECORDS' });
  } }, 'DELETE ALL RECORDS');
  content.querySelector('.toolbar')?.append(el('span', { class: 'sep' }), wipe);
});

// While the server runs the options and the goals cannot be saved: the numbers stay readable (read-only), the boxes and lists, which have no
// read-only state, are greyed out, and the save button is off.
async function serverRuns() { return (await call('/status')).serverState !== 'Stopped'; }
function lockFields(locked, ...nodes) {
  if (!locked) return;
  for (const node of nodes) {
    if (node.type === 'number') node.readOnly = true; else node.disabled = true;
  }
}

wrapTab('options', async content => {
  const [o, classes] = await Promise.all([call('/options'), call('/bot-classes')]);
  const locked = await serverRuns();
  const field = (label, node) => [el('dt', null, label), el('dd', null, node)];
  const rates = [1, 2, 3, 5, 10].map(r => [String(r), r + '×']);
  const pxp = select(rates, String(o.playerXpRate), () => {}), bxp = select(rates, String(o.botXpRate), () => {});
  const check = value => { const box = el('input', { type: 'checkbox', checked: value }); return box; };
  const gm = check(o.makeMeGm), rvr = check(o.rvrAnnouncements), pve = check(o.pveAnnouncements), face = check(o.autoFace),
    fairplay = check(o.fairplayMode), winter = check(o.disableWinterEvent ?? false), allied = check(o.sendAlliedBots), enemy = check(o.sendEnemyBots);
  const number = (value, min, max, step) => el('input', { type: 'number', value, min, max, step: step || 1, class: 'num' });
  const lmin = number(o.loginMinimumLevel, 1, 50), lmax = number(o.loginMaximumLevel, 0, 50), ramp = number(o.startupRampMinutes, 0, 60);
  const mana = number(o.manaRegenModifier, 0.1, 50, 0.1), endu = number(o.enduranceRegenModifier, 0.1, 50, 0.1);
  const botRp = number(o.botRr3RpRate ?? 0.25, 0, 1, 0.01);
  const visibility = number(o.clientVisibilityDistance ?? 6000, 6000, 12000, 100);
  const raidAttackers = number(o.relicRaidAttackers ?? 80, 8, 240);
  const raidDefenders = number(o.relicRaidDefenders ?? 32, 0, 240);
  const raidThird = number(o.relicRaidThirdRealm ?? 0, 0, 240);
  const raidMissing = number(o.relicRaidMusterMissingGroups ?? 2, 0, 10);
  const dragonAttackers = number(o.dragonRaidAttackers ?? 80, 8, 240);
  const dragonDamageCap = number(o.dragonAttackDamageCap ?? 900, 0, 10000);
  const raidSongReduction = number(o.raidMarchLeaderSpeedSongReduction ?? 15, 0, 100);
  const save = el('button', { type: 'button', class: 'primary', onclick: async () => {
    await runNow('Save options', 'PUT', '/options', {
      playerXpRate: Number(pxp.value), botXpRate: Number(bxp.value), makeMeGm: gm.checked, rvrAnnouncements: rvr.checked,
      pveAnnouncements: pve.checked, loginMinimumLevel: Number(lmin.value), loginMaximumLevel: Number(lmax.value),
      startupRampMinutes: Number(ramp.value), populationEnabled: o.populationEnabled, autoFace: face.checked,
      manaRegenModifier: Number(mana.value), enduranceRegenModifier: Number(endu.value), fairplayMode: fairplay.checked,
      disableWinterEvent: winter.checked, sendAlliedBots: allied.checked, sendEnemyBots: enemy.checked,
      botRr3RpRate: Number(botRp.value), clientVisibilityDistance: Number(visibility.value),
      relicRaidAttackers: Number(raidAttackers.value), relicRaidDefenders: Number(raidDefenders.value),
      relicRaidThirdRealm: Number(raidThird.value), relicRaidMusterMissingGroups: Number(raidMissing.value),
      dragonRaidAttackers: Number(dragonAttackers.value),
      dragonAttackDamageCap: Number(dragonDamageCap.value),
      raidMarchLeaderSpeedSongReduction: Number(raidSongReduction.value),
    });
  } }, 'SAVE OPTIONS');
  lockFields(locked, pxp, bxp, gm, rvr, pve, face, fairplay, winter, allied, enemy, lmin, lmax, ramp, mana, endu,
    botRp, visibility, raidAttackers, raidDefenders, raidThird, raidMissing, dragonAttackers, dragonDamageCap,
    raidSongReduction);
  save.disabled = locked;

  // BOT MANAGEMENT (the desktop's block at the top of its OPTIONS tab): add a chosen class and level, delete matching, delete all.
  const classSelect = el('select');
  classSelect.append(el('option', { value: '' }, 'Any class (delete only)'));
  for (const realm of REALMS) {
    const group = el('optgroup', { label: realm });
    for (const choice of classes.filter(c => c.realmName === realm))
      group.append(el('option', { value: `${choice.realm}:${choice.classId}` }, choice.className));
    classSelect.append(group);
  }
  const batchLevel = number('', 1, 50), batchCount = number(1, 1, 80);
  const chosen = () => {
    if (!classSelect.value) return null;
    const [realm, classId] = classSelect.value.split(':').map(Number);
    return { realm: REALMS[realm - 1], classId, name: classSelect.selectedOptions[0]?.textContent || '' };
  };
  const readLevel = required => {
    const text = batchLevel.value.trim();
    if (text === '') {
      if (required) toast('Enter a level between 1 and 50.', true);
      return required ? null : { level: null };
    }
    const value = Number(text);
    if (!(value >= 1 && value <= 50)) { toast('Enter a level between 1 and 50.', true); return null; }
    return { level: value };
  };
  const add = el('button', { type: 'button', class: 'primary', onclick: async () => {
    const choice = chosen();
    if (!choice) return toast('Choose a specific class, not "Any class".', true);
    const level = readLevel(true); if (!level) return;
    const count = Number(batchCount.value);
    if (!(count >= 1 && count <= 80)) return toast('Enter a number between 1 and 80.', true);
    if (!await ask('Create bots', `Create ${count} level ${level.level} ${choice.realm} ${choice.name} characters? They are queued for staggered login.`)) return;
    await runJob('Create bots', 'POST', '/bots', { realm: choice.realm, count, level: level.level, classId: choice.classId });
  } }, 'ADD BOTS');
  const deleteMatching = el('button', { type: 'button', class: 'danger', onclick: async () => {
    const level = readLevel(false); if (!level) return;
    const choice = chosen();
    if (level.level === null && !choice) return toast('Choose a level, a class, or both.', true);
    const what = `${level.level === null ? 'any level' : 'level ' + level.level}, ${choice ? choice.name : 'any class'}`;
    if (!await ask('Delete matching bots forever', `Permanently delete every bot matching ${what}? This removes their character progress, equipment, backpack, bank contents, coins, Realm Exchange records and the guilds they founded. Your account and characters are not affected. It cannot be undone.`, 'DELETE-MATCHING-BOTS')) return;
    await runJob('Delete matching bots', 'POST', '/bots/delete-matching', { level: level.level, classId: choice?.classId ?? null, confirm: 'DELETE-MATCHING-BOTS' });
  } }, 'DELETE MATCHING...');
  const deleteAll = el('button', { type: 'button', class: 'danger', onclick: async () => {
    if (!await ask('Delete every bot forever?', 'This removes every bot\'s character, equipment, backpack, bank, coins and Realm Exchange records, and the guilds the bots founded. Your account, player characters and player guilds are not affected. It cannot be undone.', 'DELETE-ALL-BOTS')) return;
    await runJob('Delete all bots', 'POST', '/bots/delete-all', { confirm: 'DELETE-ALL-BOTS' });
  } }, 'DELETE ALL BOTS...');
  const botManagement = el('div', null,
    el('h2', null, 'BOT MANAGEMENT'),
    el('div', { class: 'toolbar' },
      el('span', { class: 'muted' }, 'LEVEL'), batchLevel,
      el('span', { class: 'muted' }, 'CLASS'), classSelect,
      el('span', { class: 'muted' }, 'COUNT'), batchCount,
      add, deleteMatching, deleteAll),
    el('p', { class: 'note' }, 'ADD BOTS needs a specific class, a level and a count; it makes exactly that many bots. DELETE MATCHING needs a level, a class, or both; leave the level blank or choose "Any class" to widen it.'));

  content.replaceChildren(botManagement,
    el('h2', { style: 'margin-top:20px' }, 'OPTIONS'),
    el('dl', { class: 'kv' },
      field('Your player XP', pxp), field('Autonomous bot XP', bxp), field('Autonomous bot RP (RR3L0+)', botRp),
      field('Make me a GM', gm),
      field('RvR and battleground announcements', rvr), field('PvE announcements', pve),
      field('Bot login level, lowest', lmin), field('Bot login level, highest (0 = no limit)', lmax),
      field('Bot startup ramp (min)', ramp), field('Autonomous bots', el('span', null, o.populationEnabled ? 'Enabled (changed on the server, not here)' : 'Disabled (changed on the server, not here)')),
      field('Auto face (spells and arrows)', face), field('Fairplay Mode', fairplay),
      field('Disable winter event', winter),
      field('Allied bots on the map', allied), field('Enemy bots on the map', enemy),
      field('Client visibility distance', visibility),
      field('Mana regen ×', mana), field('Endurance regen ×', endu)),
    el('h2', { style: 'margin-top:20px' }, 'REALM RAIDS'),
    el('dl', { class: 'kv' },
      field('Relic raid attackers (8-240)', raidAttackers), field('Relic raid defenders (0-240)', raidDefenders),
      field('Relic raid third realm (0-240)', raidThird), field('Missing groups at the muster (0-10)', raidMissing),
      field('Dragon raid attackers (8-240)', dragonAttackers),
      field('Dragon damage cap per hit (0-10000; 0 = no cap)', dragonDamageCap),
      field('March leader speed song reduction (%) (0-100)', raidSongReduction)),
    el('div', { class: 'toolbar' }, save),
    el('p', { class: 'note' }, locked ? 'Locked: stop the server to change these settings.' : 'Saved only with the server fully stopped; used at the next server startup.'));
});

wrapTab('goals', async content => {
  const [g, p] = await Promise.all([call('/goals'), call('/population-settings')]);
  const locked = await serverRuns();
  const field = (label, node) => [el('dt', null, label), el('dd', null, node)];
  const number = (value, min, max, step) => el('input', { type: 'number', value, min, max, step: step || 1, class: 'num' });
  const enabled = el('input', { type: 'checkbox', checked: p.enabled });
  const target = number(p.targetPerRealm, 0, 1000), cap36 = number(p.cap36To49, 0, 10000),
    cap50 = number(p.cap50, 0, 10000), total = number(p.totalCap, 0, 1000000),
    creation = number(p.creationMinutes, 1, 1440), batch = number(p.creationBatch, 1, 80),
    capCheck = number(p.capMinutes, 1, 60);
  const autoSave = el('button', { type: 'button', class: 'primary', onclick: async () => {
    await runNow('Save auto population', 'PUT', '/population-settings', {
      enabled: enabled.checked, targetPerRealm: Number(target.value), cap36To49: Number(cap36.value),
      cap50: Number(cap50.value), totalCap: Number(total.value), creationMinutes: Number(creation.value),
      creationBatch: Number(batch.value), capMinutes: Number(capCheck.value),
    });
  } }, 'SAVE AUTO POPULATION');
  lockFields(locked, enabled, target, cap36, cap50, total, creation, batch, capCheck);
  autoSave.disabled = locked;
  const auto = el('div', null,
    el('h2', null, 'AUTO POPULATION'),
    el('dl', { class: 'kv' },
      field('Enabled', enabled), field('Target normal 1–14 / realm', target), field('Cap 36–49 / realm', cap36),
      field('Cap 50 / realm', cap50), field('Total database cap', total), field('Creation every (min)', creation),
      field('Creation batch / realm', batch), field('Cap check (min)', capCheck)),
    el('div', { class: 'toolbar' }, autoSave),
    el('p', { class: 'note' }, locked ? 'Locked: stop the server to change auto population.'
      : 'Dashboard-owned; saved only with the server fully stopped. The 1–14 target counts normal bots; the 3% stealth quota is additional.'));

  // Every row is one level band: the four battleground bands have a fixed BG count and a PvE split.
  const rows = [
    ['levels1To14', 'Levels 1–14', { rvr: false, battlegrounds: false }],
    ['levels15To19', 'Levels 15–19 (Abermenai)', { rvr: false }],
    ['levels20To24', 'Levels 20–24 (Thidranki)', { rvr: false }],
    ['levels25To29', 'Levels 25–29 (Murdaigean)', { rvr: false }],
    ['levels30To35', 'Levels 30–35 (Caledonia)', { rvr: false }],
    ['levels36To49', 'Levels 36–49', { battlegrounds: false }],
    ['level50', 'Level 50', { battlegrounds: false }],
  ];
  const fields = ['soloPve', 'groupPve', 'rvr', 'battlegrounds'];
  const inputs = {};
  const body = rows.map(([key, label, blocked]) => {
    inputs[key] = fields.map(fieldName => {
      const input = el('input', { type: 'number', min: 0, max: 100, value: g[key][fieldName], class: 'num' });
      // A goal the band cannot use stays at 0 and cannot be typed into.
      if (blocked[fieldName] === false) { input.value = 0; input.readOnly = true; }
      return input;
    });
    return el('tr', null, el('td', null, label), inputs[key].map(input => el('td', null, input)));
  });
  const save = el('button', { type: 'button', class: 'primary', onclick: async () => {
    const row = key => { const [soloPve, groupPve, rvr, battlegrounds] = inputs[key].map(i => Number(i.value)); return { soloPve, groupPve, rvr, battlegrounds }; };
    await runNow('Save bot goals', 'PUT', '/goals', {
      levels1To14: row('levels1To14'), levels15To19: row('levels15To19'), levels20To24: row('levels20To24'),
      levels25To29: row('levels25To29'), levels30To35: row('levels30To35'), levels36To49: row('levels36To49'),
      level50: row('level50'),
    });
  } }, 'SAVE GOALS');
  lockFields(locked, ...Object.values(inputs).flat());
  save.disabled = locked;
  content.replaceChildren(
    auto,
    el('h2', { style: 'margin-top:20px' }, 'BOT GOALS'),
    el('div', { class: 'scroll' }, el('table', null, el('thead', null, el('tr', null,
      ['LEVELS', 'SOLO PVE %', 'GROUP PVE %', 'RVR %', 'BG BOTS'].map(h => el('th', null, h)))), el('tbody', null, body))),
    el('div', { class: 'toolbar', style: 'margin-top:10px' }, save),
    el('p', { class: 'note' }, 'Solo + Group + RvR must total 100; BG BOTS is a fixed count per realm (default 32). Levels 1–14 cannot do RvR or battlegrounds; levels 15–35 cannot do RvR; levels 36–49 and 50 cannot do battlegrounds. Saved only with the server fully stopped.' + (locked ? ' Locked now: the server is running.' : '')));
});

drawActionsBar();
