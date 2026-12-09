'use strict';
// The web dashboard of Offline DAoC (read only). It shows what the desktop dashboard shows, from /api/v1. Nothing refreshes by itself:
// the page reads the world when it opens and when REFRESH is pressed; only the task clocks tick every second.

const API = '/api/v1';
const REALMS = ['Albion', 'Midgard', 'Hibernia'];
const realmClass = r => ({ Albion: 'alb', Midgard: 'mid', Hibernia: 'hib' }[r] || '');

function el(tag, props, ...kids) {
  const node = document.createElement(tag);
  for (const [key, value] of Object.entries(props || {})) {
    if (key === 'class') node.className = value;
    else if (key.startsWith('on')) node.addEventListener(key.slice(2), value);
    else if (value !== false && value != null) node.setAttribute(key, value === true ? '' : value);
  }
  for (const kid of kids.flat()) node.append(kid instanceof Node ? kid : document.createTextNode(kid ?? ''));
  return node;
}

async function call(path, options) {
  const response = await fetch(API + path, options);
  let body = null;
  try { body = await response.json(); } catch { /* no body */ }
  if (!response.ok) {
    const error = new Error(body?.message || response.statusText);
    error.status = response.status;
    error.code = body?.code;
    throw error;
  }
  return body;
}

const query = params => {
  const parts = Object.entries(params).filter(([, v]) => v !== '' && v != null && v !== false).map(([k, v]) => `${k}=${encodeURIComponent(v)}`);
  return parts.length ? '?' + parts.join('&') : '';
};

/* ---------- clocks ---------- */

const mmss = ms => {
  const s = Math.ceil(Math.max(0, ms) / 1000);
  return `${String(Math.floor(s / 60)).padStart(2, '0')}:${String(s % 60).padStart(2, '0')}`;
};
const left = iso => (iso ? Math.max(0, new Date(iso).getTime() - Date.now()) : null);

function taskText(bot) {
  if (bot.state !== 'Online') return bot.state === 'Deleting' ? 'Deleting…' : 'Offline';
  const phase = bot.group?.phase;
  if (phase === 'Player-led') return 'Player-led';
  if (phase === 'Leader staging' && bot.task.meetUpDeadlineUtc) return mmss(left(bot.task.meetUpDeadlineUtc)) + ' (staging)';
  if (phase === 'Meeting up' && bot.task.meetUpDeadlineUtc) return mmss(left(bot.task.meetUpDeadlineUtc)) + ' (meetup)';
  const paused = bot.task.hasGroupClock && bot.task.paused;
  const remaining = paused ? bot.task.remainingMsWhenPaused
    : left(bot.task.hasGroupClock ? bot.task.groupTaskExpiresUtc : bot.task.objectiveExpiresUtc);
  if (remaining == null) return '—';
  if (bot.objective.assignmentId.startsWith('between-pve-services-')) return 'Town ' + mmss(remaining);
  return mmss(remaining) + (paused ? ' (paused)' : '');
}
setInterval(() => {
  for (const cell of document.querySelectorAll('[data-clock]')) cell.textContent = cell._clock();
}, 1000);

function clockCell(text) {
  const cell = el('span', { 'data-clock': true }, text());
  cell._clock = text;
  return cell;
}

/* ---------- table ---------- */

// columns: { label, get(row) -> string|Node, sort(row) -> comparable (optional), cls(row) -> class (optional), key (the server's name of the column) }
// A list the server cuts into pages passes `server` ({ sort, desc, onSort(key, desc) }): the server sorts the whole list, so the table shows the rows as
// they come and a click on a header asks the server again; sorting here would only reorder the page on screen.
function table(columns, rows, { rowClass, onPick, selected, actions, server, sortable = true, groups = null } = {}) {
  // The ACTIONS column (actions.js) appears only when the actions are unlocked.
  if (actions && typeof canAct === 'function' && canAct()) columns = [...columns, { label: 'ACTIONS', get: actions, sort: () => 0 }];
  let sortIndex = -1, descending = false;
  const body = el('tbody');
  const head = el('tr');
  const draw = () => {
    const ordered = [...rows];
    if (server) { sortIndex = columns.findIndex(col => col.key === server.sort); descending = !!server.desc; }
    else if (sortIndex >= 0) {
      const key = columns[sortIndex].sort || (row => columns[sortIndex].get(row));
      ordered.sort((a, b) => {
        const x = key(a), y = key(b);
        const result = typeof x === 'number' && typeof y === 'number' ? x - y : String(x).localeCompare(String(y), undefined, { numeric: true });
        return descending ? -result : result;
      });
    }
    const rowFor = row => {
      const tr = el('tr', { class: [rowClass?.(row) || '', onPick ? 'pick' : '', selected?.(row) ? 'selected' : ''].join(' ').trim() },
        columns.map(col => el('td', { class: col.cls?.(row) || '' }, col.get(row))));
      tr._row = row; // the actions add their buttons to the rows (actions.js)
      if (onPick) tr.addEventListener('click', () => onPick(row));
      return tr;
    };
    const shown = [];
    if (groups) {
      for (const group of groups) {
        const grouped = ordered.filter(group.match);
        if (!grouped.length) continue;
        shown.push(el('tr', { class: 'event-group' }, el('th', { colspan: columns.length }, `${group.label} (${grouped.length})`)));
        for (const row of grouped) shown.push(rowFor(row));
      }
    } else {
      for (const row of ordered) shown.push(rowFor(row));
    }
    body.replaceChildren(...shown);
    [...head.children].forEach((th, i) => {
      const base = th.dataset.headerClass || '';
      const sorted = i === sortIndex ? 'sorted' + (descending ? ' desc' : '') : '';
      th.className = [base, sorted].filter(Boolean).join(' ');
    });
  };
  columns.forEach((col, i) => head.append(el('th', {
    class: col.headerClass || '',
    'data-header-class': col.headerClass || '',
    onclick: () => {
      if (!sortable) return;
      if (server) { if (col.key) server.onSort(col.key, server.sort === col.key && !server.desc); return; }
      descending = sortIndex === i && !descending; sortIndex = i; draw();
    }
  }, col.label)));
  draw();
  return el('div', { class: 'scroll' }, el('table', null, el('thead', null, head), body));
}

const select = (options, value, onchange) => {
  const box = el('select', { onchange: () => onchange(box.value) }, options.map(([v, label]) => el('option', { value: v, selected: v === value }, label)));
  return box;
};

function pager(page, pageSize, total, go) {
  const last = Math.max(1, Math.ceil(total / pageSize));
  return el('div', { class: 'pager' },
    el('button', { type: 'button', disabled: page <= 1, onclick: () => go(page - 1) }, 'PREVIOUS'),
    `Page ${page} of ${last} · ${total.toLocaleString()} rows`,
    el('button', { type: 'button', disabled: page >= last, onclick: () => go(page + 1) }, 'NEXT'));
}

// A search runs when the SEARCH button or Enter is pressed, never while the person is still typing (owner 2026-11-18): the list is drawn again
// at every search, which would also take the cursor away from the box.
function searchBox(placeholder, value, run) {
  const input = el('input', { type: 'search', placeholder, value });
  const go = () => run(input.value);
  input.addEventListener('keydown', event => { if (event.key === 'Enter') go(); });
  return el('span', { class: 'searchbox' }, input, el('button', { type: 'button', onclick: go }, 'SEARCH'));
}

/* ---------- tabs ---------- */

const view = document.getElementById('view');
const saved = {}; // the filters of each tab, kept while the page is open

function filters(tab, defaults) { return (saved[tab] ??= { ...defaults }); }

const TABS = [
  { id: 'population', title: 'ACTIVE POPULATION', render: renderPopulation, phone: 1 },
  { id: 'groups', title: 'ACTIVE GROUPS', render: renderGroups },
  { id: 'rvr', title: 'ACTIVE RVR', render: renderRvr },
  { id: 'frontiers', title: 'FRONTIERS', render: renderFrontiers, phone: 3 },
  { id: 'maps', title: 'MAPS', render: renderMaps, phone: 2 },
  { id: 'events', title: 'REALM EVENTS', render: renderEvents, phone: 5 },
  { id: 'records', title: 'REALM RECORDS', render: renderRecords, phone: 6 },
  { id: 'wanted', title: 'WANTED', render: renderWanted, phone: 4 },
  { id: 'classes', title: 'CLASS SKILLS', render: renderClasses },
  { id: 'options', title: 'OPTIONS', render: renderOptions },
  { id: 'goals', title: 'BOT GOALS', render: renderGoals },
  { id: 'exchange', title: 'REALM EXCHANGE', render: renderExchange },
];
// On a phone (the width where the tabs become a menu) the menu shows only the tabs that have a `phone` position, in that order (owner 2026-11-20).
// Active Population is first there and shows only its summary: the roster table is too wide for a phone (owner 2026-12-02).
const phoneScreen = window.matchMedia('(max-width: 700px)');
const visibleTabs = () => phoneScreen.matches ? TABS.filter(t => t.phone).sort((a, b) => a.phone - b.phone) : TABS;
// A link such as /#groups opens that tab; otherwise the tab of the last visit.
const fromLink = location.hash.slice(1);
let current = TABS.some(t => t.id === fromLink) ? fromLink : sessionStorage.getItem('tab') || TABS[0].id;
let renderToken = 0;

// On a phone the tabs are a menu behind the button at the top (the usual app way): the button shows the open tab, a tap opens the list, choosing one closes it.
const menuButton = document.getElementById('menu');
function setMenu(open) {
  document.body.classList.toggle('menu-open', open);
  menuButton.setAttribute('aria-expanded', String(open));
}
menuButton.addEventListener('click', () => setMenu(!document.body.classList.contains('menu-open')));
document.addEventListener('keydown', event => { if (event.key === 'Escape') setMenu(false); });

function drawTabs() {
  const tabs = visibleTabs();
  if (!tabs.some(t => t.id === current)) current = tabs[0].id;
  document.getElementById('tabs').replaceChildren(...tabs.map(tab =>
    el('button', { type: 'button', class: tab.id === current ? 'active' : '', onclick: () => { current = tab.id; sessionStorage.setItem('tab', current); location.hash = current; setMenu(false); drawTabs(); show(); } }, tab.title)));
  document.getElementById('menu-title').textContent = (tabs.find(tab => tab.id === current) || tabs[0]).title;
}
phoneScreen.addEventListener('change', () => { drawTabs(); show(); });

async function show() {
  const token = ++renderToken;
  const tab = TABS.find(t => t.id === current) || TABS[0];
  try {
    const content = await tab.render();
    if (token === renderToken) view.replaceChildren(content);
  } catch (error) {
    if (token === renderToken) view.replaceChildren(el('p', { class: error.code === 'no-picture' ? 'note' : 'error' },
      error.code === 'no-picture' ? 'There is no picture yet. Press REFRESH to read the world.' : error.message));
  }
}

// The Activity column shows what comes before the first colon; the whole text is in the pop-up of the mouse (owner 2026-11-18). A touch screen has
// no mouse pop-up: a tap shows the whole text, and another tap the short one again.
function activityCell(text) {
  const colon = text.indexOf(':');
  if (colon < 0) return text;
  const cell = el('span', { class: 'more', title: text }, text.slice(0, colon));
  cell.addEventListener('click', () => { cell.textContent = cell.textContent === text ? text.slice(0, colon) : text; });
  return cell;
}

/* ---------- population ---------- */

// The first table of the tab: the roster by Bot Goals band and active goal.
function populationSummary(rows, filters, redraw) {
  return rows.length ? table([
    { label: 'BAND', get: r => r.band },
    { label: 'SOLO PVE', get: r => r.soloPve, cls: () => 'num', headerClass: 'num' },
    { label: 'GROUP PVE', get: r => r.groupPve, cls: () => 'num', headerClass: 'num' },
    { label: 'RVR', get: r => r.rvr, cls: () => 'num', headerClass: 'num' },
    { label: 'BG', get: r => r.battleground, cls: () => 'num', headerClass: 'num' },
    { label: 'PARKED', get: r => r.parked, cls: () => 'num', headerClass: 'num' },
    { label: 'OFFLINE', get: r => r.offline, cls: () => 'num', headerClass: 'num' },
    { label: 'OTHER', get: r => r.other, cls: () => 'num', headerClass: 'num' },
    { label: 'TOTAL', get: r => r.total, cls: () => 'num', headerClass: 'num' },
  ], rows, {
    rowClass: r => r.isTotal ? 'total' : '',
    onPick: filters && redraw ? r => {
      filters.band = r.isTotal ? '' : r.band;
      filters.page = 1;
      redraw();
    } : null,
    selected: filters ? r => r.isTotal ? !filters.band : r.band === filters.band : null,
    sortable: false,
  }) : null;
}

function populationRealm(f, redraw) {
  return el('div', { class: 'population-realm' },
    el('span', null, 'REALM'),
    select([['', 'All realms'], ...REALMS.map(r => [r, r])], f.realm, v => { f.realm = v; f.page = 1; redraw(); }));
}

// On a phone this tab is the summary only (owner 2026-12-02): the realm filter and the first table, without the roster below it.
async function renderPopulationSummary(f) {
  const data = await call('/population' + query({ realm: f.realm, pageSize: 1 }));
  const summary = populationSummary(data.summary?.rows || []);
  return el('div', null,
    populationRealm(f, show),
    summary ? el('div', { class: 'population-summary' }, summary) : el('p', { class: 'note' }, 'There is no population summary yet. Press REFRESH to read the world.'));
}

async function renderPopulation() {
  const f = filters('population', { realm: '', band: '', q: '', onlineOnly: false, parkedOnly: false, page: 1, sort: '', desc: false });
  if (phoneScreen.matches) return renderPopulationSummary(f);
  const data = await call('/population' + query({ realm: f.realm, band: f.band, q: f.q, onlineOnly: f.onlineOnly, parkedOnly: f.parkedOnly, page: f.page, pageSize: 200, sort: f.sort, desc: f.desc }));
  const redraw = () => show();
  const search = searchBox('Search name, class, zone, activity', f.q, text => { f.q = text; f.page = 1; redraw(); });
  const columns = [
    { label: 'NAME', key: 'name', get: b => b.name },
    { label: 'REALM', key: 'realm', get: b => b.realm, cls: b => realmClass(b.realm) + '-t' },
    { label: 'RACE', key: 'race', get: b => b.raceName },
    { label: 'GENDER', key: 'gender', get: b => b.gender },
    { label: 'CLASS', key: 'class', get: b => b.className },
    { label: 'LVL', key: 'level', get: b => b.level },
    { label: 'ZONE', key: 'zone', get: b => b.zoneName },
    { label: 'TASK LEFT', key: 'task', get: b => clockCell(() => taskText(b)) },
    { label: 'ACTIVITY', key: 'activity', get: b => activityCell(b.activity), cls: () => 'activity' },
    { label: 'STATE', key: 'state', get: b => b.state, cls: b => b.state === 'Online' ? 'ok' : 'muted' },
  ];
  const summary = populationSummary(data.summary?.rows || [], f, redraw);
  const realmSelect = populationRealm(f, redraw);
  return el('div', null,
    realmSelect,
    el('h2', { class: 'population-title' }, `POPULATION BY BAND AND GOAL · ${f.realm ? f.realm.toUpperCase() : 'ALL REALMS'}${f.band ? ` · BAND ${f.band}` : ''}`),
    summary ? el('div', { class: 'population-summary' }, summary) : null,
    el('div', { class: 'toolbar detail-toolbar' },
      el('label', null, el('input', { type: 'checkbox', checked: f.onlineOnly, onchange: e => { f.onlineOnly = e.target.checked; f.page = 1; redraw(); } }), 'Online only'),
      el('label', null, el('input', { type: 'checkbox', checked: f.parkedOnly, onchange: e => { f.parkedOnly = e.target.checked; f.page = 1; redraw(); } }), 'Parked only'),
      search),
    table(columns, data.bots, { rowClass: b => realmClass(b.realm), actions: window.botActions, server: { sort: f.sort, desc: f.desc, onSort: (key, desc) => { f.sort = key; f.desc = desc; f.page = 1; redraw(); } } }),
    pager(data.page, data.pageSize, data.total, p => { f.page = p; redraw(); }));
}

/* ---------- groups ---------- */

async function renderGroups() {
  const f = filters('groups', { kind: '', q: '' });
  const data = await call('/groups' + query({ kind: f.kind, q: f.q }));
  const search = searchBox('Search bot, zone or goal', f.q, text => { f.q = text; show(); });
  const cards = data.groups.map(group => {
    const clock = () => {
      const remaining = group.task.hasGroupClock && group.task.paused ? group.task.remainingMsWhenPaused
        : left(group.task.hasGroupClock ? group.task.groupTaskExpiresUtc : group.task.objectiveExpiresUtc);
      return remaining == null ? '—' : 'TASK LEFT: ' + mmss(remaining) + (group.task.paused ? ' (paused)' : '');
    };
    const leaderZone = group.leaderZone || group.members.find(member => member.name === group.leaderName)?.zoneName || '—';
    const members = el('div', { class: 'group-members', hidden: true }, table([
      { label: 'NAME', get: m => m.name }, { label: 'ROLE', get: m => m.role }, { label: 'CLASS', get: m => m.className },
      { label: 'LVL', get: m => m.level, sort: m => m.level }, { label: 'ZONE', get: m => m.zoneName },
      { label: 'STATE', get: m => m.isOnline ? 'Online' : 'Offline', cls: m => m.isOnline ? 'ok' : 'muted' },
    ], group.members));
    const toggle = el('button', { type: 'button', class: 'group-toggle', onclick: () => {
      const open = members.hasAttribute('hidden');
      if (open) members.removeAttribute('hidden'); else members.setAttribute('hidden', '');
      toggle.textContent = open ? 'HIDE MEMBERS' : `SHOW MEMBERS (${group.members.length})`;
    } }, `SHOW MEMBERS (${group.members.length})`);
    return el('div', { class: 'group' },
      el('h3', null, `${group.id} · ${group.kind.toUpperCase()} · `, el('span', { class: realmClass(group.realm) + '-t' }, group.realm),
        ` · leader ${group.leaderName || '—'} · ${leaderZone}`),
      el('div', { class: 'meta' }, `${group.phase} · puller ${group.pullerName || '—'} · ${group.rendezvousName || 'no meeting point'} · `, clockCell(clock)),
      el('div', { class: 'goal' }, group.sharedGoal),
      el('div', { class: 'meta' }, group.status),
      toggle,
      members);
  });
  return el('div', null,
    el('div', { class: 'toolbar' }, select([['', 'PvE and RvR'], ['pve', 'PvE'], ['rvr', 'RvR']], f.kind, v => { f.kind = v; show(); }), search),
    cards.length ? el('div', { class: 'groups' }, cards) : el('p', { class: 'note' }, 'No active playerbot groups in the current picture. Groups appear after matchmaking and disappear after disbanding.'));
}

/* ---------- RvR ---------- */

async function renderRvr() {
  const f = filters('rvr', { realm: '', q: '', page: 1, sort: '', desc: false });
  const data = await call('/rvr' + query({ realm: f.realm, q: f.q, page: f.page, pageSize: 200, sort: f.sort, desc: f.desc }));
  const search = searchBox('Search name, class, zone, activity', f.q, text => { f.q = text; f.page = 1; show(); });
  const columns = [
    { label: 'NAME', key: 'name', get: b => b.name },
    { label: 'REALM', key: 'realm', get: b => b.realm, cls: b => realmClass(b.realm) + '-t' },
    { label: 'CLASS', key: 'class', get: b => b.className },
    { label: 'LVL', key: 'level', get: b => b.level },
    { label: 'ZONE', key: 'zone', get: b => b.zoneName },
    { label: 'FORMATION', key: 'formation', get: b => b.group ? `Warband ${b.group.id}` : 'Solo roamer' },
    { label: 'PHASE', key: 'phase', get: b => b.objective.phase },
    { label: 'TASK LEFT', key: 'task', get: b => clockCell(() => taskText(b)) },
    { label: 'CURRENT OBJECTIVE', key: 'activity', get: b => activityCell(b.activity), cls: () => 'activity' },
  ];
  return el('div', null,
    el('div', { class: 'toolbar' }, select([['', 'All realms'], ...REALMS.map(r => [r, r])], f.realm, v => { f.realm = v; f.page = 1; show(); }), search),
    table(columns, data.bots, { rowClass: b => realmClass(b.realm), server: { sort: f.sort, desc: f.desc, onSort: (key, desc) => { f.sort = key; f.desc = desc; f.page = 1; show(); } } }),
    pager(data.page, data.pageSize, data.total, p => { f.page = p; show(); }));
}

/* ---------- frontiers ---------- */

// The frontier keeps first, then the two battleground lists (owner 2026-11-20): the realm points list moved to the WANTED tab.
const isFrontierKeep = k => k.location.endsWith(' frontier');

async function renderFrontiers() {
  const [battlegrounds, keeps] = await Promise.all([call('/battlegrounds'), call('/frontiers')]);
  const total = b => b.inside.albion + b.inside.midgard + b.inside.hibernia;
  const keepTable = rows => table([
    { label: 'KEEP', get: k => k.name }, { label: 'LOCATION', get: k => k.location },
    { label: 'OWNER', get: k => k.realm, cls: k => realmClass(k.realm) + '-t' }, { label: 'LVL', get: k => k.level, sort: k => k.level },
    { label: 'CLAIMED BY', get: k => k.claimedBy },
  ], rows, { rowClass: k => realmClass(k.realm) });
  return el('div', null,
    el('h2', null, 'FRONTIER KEEPS'),
    keepTable(keeps.filter(isFrontierKeep)),
    el('h2', null, 'BATTLEGROUNDS'),
    battlegrounds.length ? table([
      { label: 'BATTLEGROUND', get: b => b.name }, { label: 'LEVELS', get: b => `${b.minLevel}–${b.maxLevel}`, sort: b => b.minLevel },
      { label: 'CENTRAL KEEP', get: b => b.centralKeep || '(none)' },
      { label: 'HELD BY', get: b => b.owner || '—', cls: b => realmClass(b.owner) + '-t' },
      { label: 'ALBION', get: b => b.inside.albion, sort: b => b.inside.albion }, { label: 'MIDGARD', get: b => b.inside.midgard, sort: b => b.inside.midgard },
      { label: 'HIBERNIA', get: b => b.inside.hibernia, sort: b => b.inside.hibernia }, { label: 'TOTAL', get: total, sort: total },
      { label: 'ON THEIR WAY (A / M / H)', get: b => `${b.travelling.albion} / ${b.travelling.midgard} / ${b.travelling.hibernia}` },
    ], battlegrounds) : el('p', { class: 'note' }, 'No battleground report in the current picture.'),
    el('h2', null, 'BATTLEGROUND KEEPS'),
    keepTable(keeps.filter(k => !isFrontierKeep(k))));
}

/* ---------- wanted ---------- */

async function renderWanted() {
  const f = filters('wanted', { realm: '' });
  const [wantedAll, recordsAll, leadersAll, rulers] = await Promise.all([
    call('/wanted'), call('/wanted/records'), call('/leaders'), call('/rulers').catch(() => []),
  ]);
  // Each realm has its own top (owner 2026-11-20): a row carries its rank in the list of all realms (position, 0 when it is outside that top)
  // and its rank among its realm (realmPosition, 0 when outside).
  const view = rows => f.realm
    ? rows.filter(r => r.realm === f.realm && r.realmPosition > 0).sort((a, b) => a.realmPosition - b.realmPosition).map(r => ({ ...r, position: r.realmPosition }))
    : rows.filter(r => r.position > 0);
  const wanted = view(wantedAll), records = view(recordsAll), leaders = view(leadersAll);
  const rulerText = ruler => ruler
    ? `${ruler.name} - ${ruler.className} L${ruler.level} · ${ruler.zoneName || '-'}`
    : 'Vacant';
  const rulerRows = REALMS.map(realm => ({
    realm,
    highKing: rulerText((rulers || []).find(ruler => ruler.realm === realm && ruler.role === 'High King')),
    king: rulerText((rulers || []).find(ruler => ruler.realm === realm && ruler.role === 'King')),
  }));
  return el('div', null,
    el('div', { class: 'toolbar' }, select([['', 'All realms'], ...REALMS.map(r => [r, r])], f.realm, v => { f.realm = v; show(); })),
    el('h2', null, 'REALM RULERS'),
    table([
      { label: 'REALM', get: r => r.realm },
      { label: 'HIGH KING', get: r => r.highKing },
      { label: 'KING', get: r => r.king },
    ], rulerRows),
    el('h2', null, 'MOST WANTED'),
    wanted.length ? table([
      { label: '#', get: w => w.position, sort: w => w.position }, { label: 'STREAK', get: w => w.streak, sort: w => w.streak }, { label: 'NAME', get: w => w.name },
      { label: 'REALM', get: w => w.realm, cls: w => realmClass(w.realm) + '-t' }, { label: 'TYPE', get: w => w.kind },
      { label: 'CLASS', get: w => w.className },
      { label: 'BOUNTY POINTS', get: w => w.bountyPoints.toLocaleString(), sort: w => w.bountyPoints },
      { label: 'STATE', get: w => w.state }, { label: 'ZONE', get: w => w.zone },
    ], wanted, { rowClass: w => realmClass(w.realm) }) : el('p', { class: 'note' }, f.realm ? `Nobody of ${f.realm} is on a streak of 2 deathblows or more.` : 'Nobody is on a streak of 2 deathblows or more.'),
    el('h2', null, 'STREAK RECORDS'),
    records.length ? table([
      { label: '#', get: r => r.position, sort: r => r.position }, { label: 'STREAK', get: r => r.streak, sort: r => r.streak }, { label: 'NAME', get: r => r.name },
      { label: 'REALM', get: r => r.realm, cls: r => realmClass(r.realm) + '-t' }, { label: 'TYPE', get: r => r.kind },
      { label: 'CLASS', get: r => r.className },
      { label: 'FIRST REACHED', get: r => r.when }, { label: 'STATE', get: r => r.state },
    ], records, { rowClass: r => realmClass(r.realm) }) : el('p', { class: 'note' }, f.realm ? `Nobody of ${f.realm} has reached a streak of 2 deathblows yet.` : 'Nobody has reached a streak of 2 deathblows yet.'),
    el('h2', null, 'MOST REALM POINTS (BOTS)'),
    leaders.length ? table([
      { label: '#', get: l => l.position, sort: l => l.position }, { label: 'RANK', get: l => l.realmRank, sort: l => l.realmPoints }, { label: 'NAME', get: l => l.name },
      { label: 'REALM', get: l => l.realm, cls: l => realmClass(l.realm) + '-t' },
      { label: 'CLASS', get: l => l.className }, { label: 'LVL', get: l => l.level, sort: l => l.level },
      { label: 'REALM POINTS', get: l => l.realmPoints.toLocaleString(), sort: l => l.realmPoints },
    ], leaders, { rowClass: l => realmClass(l.realm) }) : el('p', { class: 'note' }, f.realm ? `No ${f.realm} bot has earned any realm points yet.` : 'No bot has earned any realm points yet.'));
}

/* ---------- events ---------- */

async function renderEvents() {
  const f = filters('events', { activeOnly: true, selected: '' });
  const events = await call('/events' + query({ activeOnly: f.activeOnly }));
  const stamp = lastStatus?.updatedUtc ? new Date(lastStatus.updatedUtc).getTime() : Date.now();
  const remaining = ms => ms > 0 ? mmss(Math.max(0, ms - (Date.now() - stamp))) : '—';
  const holder = el('div');
  const showBots = async id => {
    if (!id) { holder.replaceChildren(el('p', { class: 'note' }, 'Select an event to see the bots assigned to it.')); return; }
    try {
      const bots = await call(`/events/${encodeURIComponent(id)}/bots`);
      holder.replaceChildren(bots.length ? table([
        { label: 'NAME', get: p => p.name }, { label: 'REALM', get: p => p.realm, cls: p => realmClass(p.realm) + '-t' },
        { label: 'GROUP', get: p => p.groupId }, { label: 'LOCATION', get: p => p.location }, { label: 'ACTIVITY', get: p => p.activity },
      ], bots, { rowClass: p => realmClass(p.realm) }) : el('p', { class: 'note' }, 'No bot is assigned to this event.'));
    } catch (error) { holder.replaceChildren(el('p', { class: 'error' }, error.message)); }
  };
  showBots(f.selected);
  // Owner 2026-12-09: one table with group headers, in the same order as the desktop dashboard.
  const isKind = (e, kind) => e.kind.toLowerCase() === kind;
  const EVENT_GROUPS = [
    { label: '▣ RELIC KEEP', match: e => isKind(e, 'relic keep') },
    { label: '▣ KEEP', match: e => isKind(e, 'keep') },
    { label: '◆ DRAGON', match: e => isKind(e, 'dragon') },
    { label: '◆ EPIC DUNGEON', match: e => isKind(e, 'epic dungeon') },
    { label: '◆ RELIC', match: e => isKind(e, 'relic') },
    { label: '▣ PATROL', match: e => isKind(e, 'patrol') },
    { label: '◆ NEUTRAL RAID', match: e => isKind(e, 'neutral raid') },
  ];
  const eventTable = rows => table([
    { label: 'KIND', get: e => e.kind }, { label: 'NAME', get: e => e.name },
    { label: 'OWNER', get: e => e.attacker ? `${e.owner} (attacked by ${e.attacker})` : e.owner, cls: e => realmClass(e.owner) + '-t' }, { label: 'STATE', get: e => e.state },
    { label: 'PHASE', get: e => e.phase }, { label: 'LOCATION', get: e => e.location }, { label: 'CARRIER', get: e => e.carrier },
    { label: 'PRESENT / ASSIGNED', get: e => e.forces, cls: () => 'forces' }, { label: 'COOLDOWN', get: e => remaining(e.cooldownMs), sort: e => e.cooldownMs },
    { label: 'PHASE LEFT', get: e => remaining(e.phaseRemainingMs), sort: e => e.phaseRemainingMs },
  ], rows, { rowClass: e => realmClass(e.owner), onPick: e => { f.selected = e.id; show(); }, selected: e => e.id === f.selected, groups: EVENT_GROUPS });
  return el('div', null,
    el('div', { class: 'toolbar' }, el('label', null, el('input', { type: 'checkbox', checked: f.activeOnly, onchange: e => { f.activeOnly = e.target.checked; show(); } }), 'Active events only')),
    eventTable(events),
    el('h2', null, 'BOTS ASSIGNED'), holder);
}

/* ---------- records ---------- */

async function renderRecords() {
  const f = filters('records', { realm: '', kind: '', outcome: '', q: '', page: 1, sort: '', desc: false });
  const data = await call('/records' + query({ realm: f.realm, kind: f.kind, outcome: f.outcome, q: f.q, page: f.page, pageSize: 100, sort: f.sort, desc: f.desc }));
  const when = iso => iso ? new Date(iso).toLocaleString() : 'Unknown / not ended';
  const details = el('pre', { class: 'details' }, 'Select a record to see its details.');
  const search = searchBox('Search name or details', f.q, text => { f.q = text; f.page = 1; show(); });
  const kinds = ['Dragon', 'Epic dungeon', 'Neutral raid', 'Keep', 'Relic keep', 'Relic'];
  const outcomes = ['In progress', 'Boss defeated', 'Failed rally', 'Stopped by player', 'Route blocked', 'Timed out', 'Defended (timeout)',
    'Captured', 'Captured / returned', 'Relic taken', 'Interrupted', 'Ended (unconfirmed)', 'Encounter unavailable'];
  return el('div', null,
    el('div', { class: 'toolbar selects' },
      select([['', 'All realms'], ...REALMS.map(r => [r, r])], f.realm, v => { f.realm = v; f.page = 1; show(); }),
      select([['', 'All events'], ...kinds.map(k => [k, k])], f.kind, v => { f.kind = v; f.page = 1; show(); }),
      select([['', 'All outcomes'], ...outcomes.map(o => [o, o])], f.outcome, v => { f.outcome = v; f.page = 1; show(); }),
      search),
    table([
      { label: 'STARTED', key: 'started', get: r => when(r.startedUtc) }, { label: 'ENDED', key: 'ended', get: r => when(r.endedUtc) },
      { label: 'NAME', key: 'name', get: r => r.name }, { label: 'KIND', key: 'kind', get: r => r.kind },
      { label: 'REALM', key: 'realm', get: r => r.realm, cls: r => realmClass(r.realm) + '-t' }, { label: 'OUTCOME', key: 'outcome', get: r => r.outcome },
    ], data.records, { rowClass: r => realmClass(r.realm), onPick: r => { details.textContent = `${r.details}\nEvent: ${r.eventId} | Record: ${r.id}`; },
      server: { sort: f.sort, desc: f.desc, onSort: (key, desc) => { f.sort = key; f.desc = desc; f.page = 1; show(); } } }),
    pager(data.page, data.pageSize, data.total, p => { f.page = p; show(); }),
    details);
}

/* ---------- options and goals (read only) ---------- */

async function renderOptions() {
  const o = await call('/options');
  const yes = v => v ? 'On' : 'Off';
  const rows = [
    ['Your player XP', `${o.playerXpRate}×`], ['Autonomous bot XP', `${o.botXpRate}×`],
    ['Autonomous bot RP (RR3L0+)', `${o.botRr3RpRate ?? 0.25}×`], ['Make me a GM', yes(o.makeMeGm)],
    ['RvR and battleground announcements', yes(o.rvrAnnouncements)], ['PvE announcements', yes(o.pveAnnouncements)],
    ['Bot login level range', `${o.loginMinimumLevel} to ${o.loginMaximumLevel === 0 ? 'no upper limit' : o.loginMaximumLevel}`],
    ['Bot startup ramp', `${o.startupRampMinutes} min`], ['Autonomous bots', o.populationEnabled ? 'Enabled' : 'Disabled'],
    ['Auto face (spells and arrows)', yes(o.autoFace)],
    ['Client visibility distance', `${o.clientVisibilityDistance} units`], ['Fairplay Mode', yes(o.fairplayMode)],
    ['Yule helmets (bots, NPCs, companions)', yes(o.yuleHelmets)],
    ['Allied bots on the map', yes(o.sendAlliedBots)], ['Enemy bots on the map', yes(o.sendEnemyBots)],
    ['Mana regen ×', o.manaRegenModifier], ['Endurance regen ×', o.enduranceRegenModifier],
  ];
  return el('div', null, el('dl', { class: 'kv' }, rows.flatMap(([k, v]) => [el('dt', null, k), el('dd', null, String(v))])),
    el('p', { class: 'note' }, 'Read only. Options are changed in the desktop dashboard, with the server stopped.'));
}

async function renderGoals() {
  const [g, p] = await Promise.all([call('/goals'), call('/population-settings')]);
  const rows = [
    ['Levels 1–14', g.levels1To14], ['Levels 15–19 (Abermenai)', g.levels15To19],
    ['Levels 20–24 (Thidranki)', g.levels20To24], ['Levels 25–29 (Murdaigean)', g.levels25To29],
    ['Levels 30–35 (Caledonia)', g.levels30To35], ['Levels 36–49', g.levels36To49], ['Level 50', g.level50],
  ];
  const autoRows = [
    ['Enabled', p.enabled ? 'On' : 'Off'],
    ['Target normal 1–14 / realm', p.targetPerRealm],
    ['Cap 36–49 / realm', p.cap36To49],
    ['Cap 50 / realm', p.cap50],
    ['Total database cap', p.totalCap],
    ['Creation every (min)', p.creationMinutes],
    ['Creation batch / realm', p.creationBatch],
    ['Cap check (min)', p.capMinutes],
  ];
  return el('div', null,
    el('h2', null, 'AUTO POPULATION'),
    el('dl', { class: 'kv' }, autoRows.flatMap(([key, value]) => [el('dt', null, key), el('dd', null, String(value))])),
    el('p', { class: 'note' }, 'Read only. Auto population is dashboard-owned and is saved only with the server fully stopped.'),
    el('h2', { style: 'margin-top:20px' }, 'BOT GOALS'),
    table([
      { label: 'LEVELS', get: r => r[0] }, { label: 'SOLO PVE %', get: r => r[1].soloPve, sort: r => r[1].soloPve },
      { label: 'GROUP PVE %', get: r => r[1].groupPve, sort: r => r[1].groupPve }, { label: 'RVR %', get: r => r[1].rvr, sort: r => r[1].rvr },
      { label: 'BG BOTS', get: r => r[1].battlegrounds, sort: r => r[1].battlegrounds },
    ], rows),
    el('p', { class: 'note' }, 'Read only. The percentages and fixed BG counts are changed in the desktop dashboard.'));
}

/* ---------- realm exchange ---------- */

async function renderExchange() {
  const f = filters('exchange', { realm: 'Albion', q: '', page: 1, sort: '', desc: false });
  const [listings, sales] = await Promise.all([
    call('/exchange/listings' + query({ realm: f.realm, q: f.q, page: f.page, pageSize: 200, sort: f.sort, desc: f.desc })), call('/exchange/sales')]);
  const search = searchBox('Search item or seller', f.q, text => { f.q = text; f.page = 1; show(); });
  return el('div', null,
    el('div', { class: 'toolbar' }, REALMS.map(r => el('button', { type: 'button', class: r === f.realm ? 'on' : '', onclick: () => { f.realm = r; f.page = 1; show(); } }, r)), search),
    table([
      { label: 'ITEM', key: 'item', get: l => l.itemName }, { label: 'SELLER', key: 'seller', get: l => l.seller }, { label: 'LVL', key: 'level', get: l => l.itemLevel },
      { label: 'QTY', key: 'quantity', get: l => l.quantity }, { label: 'PRICE', key: 'price', get: l => l.buyout },
      { label: 'EXPIRES', key: 'expires', get: l => l.expires },
    ], listings.listings, { server: { sort: f.sort, desc: f.desc, onSort: (key, desc) => { f.sort = key; f.desc = desc; f.page = 1; show(); } } }),
    pager(listings.page, listings.pageSize, listings.total, p => { f.page = p; show(); }),
    el('h2', null, 'LATEST SALES'),
    sales.length ? table([
      { label: 'SOLD', get: s => s.sold }, { label: 'REALM', get: s => s.realm, cls: s => realmClass(s.realm) + '-t' }, { label: 'ITEM', get: s => s.itemName },
      { label: 'QTY', get: s => s.quantity, sort: s => s.quantity }, { label: 'SELLER', get: s => s.seller }, { label: 'BUYER', get: s => s.buyer }, { label: 'PRICE', get: s => s.price },
    ], sales) : el('p', { class: 'note' }, 'No sales yet.'));
}

/* ---------- header and refresh ---------- */

let lastStatus = null;
const refreshButton = document.getElementById('refresh');

function drawStatus(status) {
  lastStatus = status;
  const roster = realm => { const r = status.realms?.[realm]; return r ? `${r.total.toLocaleString()} ROSTER\n${r.online.toLocaleString()} ONLINE` : '—'; };
  const delay = status.botAiDelay ? `${status.botAiDelay.averageMs.toFixed(1)} ms` : '—';
  const card = (cls, name, value) => el('div', { class: 'card ' + cls }, el('b', null, name), el('span', null, value));
  document.getElementById('cards').replaceChildren(
    card('', 'SERVER', status.updatedUtc ? status.serverState.toUpperCase() : '—'),
    card('', 'BOTS ONLINE', status.updatedUtc ? status.onlineBots.toLocaleString() : '—'),
    card('alb', 'ALBION', roster('Albion')), card('mid', 'MIDGARD', roster('Midgard')), card('hib', 'HIBERNIA', roster('Hibernia')),
    card('', 'BOT AI DELAY', delay));
  document.getElementById('updated').textContent = status.updatedUtc ? 'Picture of ' + new Date(status.updatedUtc).toLocaleTimeString() : 'No picture yet';
  if (typeof drawActionsBar === 'function') drawActionsBar();
  const versions = capabilities
    ? `\nDASHBOARD  ${capabilities.version ?? '?'}  ·  commit ${capabilities.commit ?? '?'}  ·  build ${capabilities.buildTime ?? '?'}` +
      `\nSERVER     ${capabilities.serverVersion ?? '?'}  ·  commit ${capabilities.serverCommit ?? '?'}  ·  build ${capabilities.serverBuildTime ?? '?'}` +
      `\nCLIENT-ONLY ${capabilities.clientVersion ?? '?'}  ·  commit ${capabilities.clientCommit ?? '?'}  ·  build ${capabilities.clientBuildTime ?? '?'}`
    : '';
  document.getElementById('footer').textContent =
    `Offline DAoC web dashboard${versions}\ncontract ${capabilities?.contract ?? ''}  ·  nothing refreshes by itself`;
}

let capabilities = null;

async function refresh() {
  refreshButton.disabled = true;
  refreshButton.textContent = 'READING…';
  try {
    drawStatus(await call('/refresh', { method: 'POST' }));
    await show();
  } catch (error) {
    view.replaceChildren(el('p', { class: 'error' }, 'Refresh failed: ' + error.message));
  } finally {
    refreshButton.disabled = false;
    refreshButton.textContent = 'REFRESH';
  }
}

refreshButton.addEventListener('click', refresh);

// The files are never cached (the service says no-store), but an app on a phone's home screen is never closed, only put away: it would keep the old files
// after the site changed. Coming back after a few minutes (or from the browser's back-forward memory) the page loads the files again; it does not read the world again.
const AWAY_RELOAD_MILLISECONDS = 5 * 60 * 1000;
let hiddenSince = 0;
document.addEventListener('visibilitychange', () => {
  if (document.hidden) { hiddenSince = Date.now(); return; }
  if (hiddenSince && Date.now() - hiddenSince > AWAY_RELOAD_MILLISECONDS) location.reload();
});
window.addEventListener('pageshow', event => { if (event.persisted) location.reload(); });

(async function start() {
  drawTabs();
  try {
    capabilities = await call('/capabilities');
    document.getElementById('client-download').hidden = !capabilities.hasClientPackage;
    if (typeof drawActionsBar === 'function') drawActionsBar();
    const status = await call('/status');
    drawStatus(status);
    // Like the desktop dashboard, the page reads the world once when it opens.
    if (status.updatedUtc) await show(); else await refresh();
  } catch (error) {
    view.replaceChildren(el('p', { class: 'error' }, 'The dashboard service did not answer: ' + error.message));
  }
})();
