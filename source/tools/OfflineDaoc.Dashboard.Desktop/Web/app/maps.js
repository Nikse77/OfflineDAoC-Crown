'use strict';
// The MAPS tab of the web dashboard (owner 2026-11-18): where the bots and the players were at the last refresh. One tab per realm, and in each
// realm a choice of frontier, classic zones or Shrouded Isles; a fourth tab lists the other places (dungeons, cities) that have somebody in
// them. The pictures are the game client's own zone maps, served by the dashboard; nothing here refreshes by itself.

const MAP_REALM_TABS = ['Albion', 'Midgard', 'Hibernia', 'Places'];
const MAP_KINDS = [{ kind: 'frontier', title: 'FRONTIER', short: 'FRONTIER' }, { kind: 'classic', title: 'CLASSIC ZONES', short: 'CLASSIC' },
  { kind: 'si', title: 'SHROUDED ISLES', short: 'SI' }];

// A button label with a short form for a phone, where the buttons of a row share the width (the CSS shows one of the two).
const twoLabels = (long, short) => [el('span', { class: 'long' }, long), el('span', { class: 'short' }, short)];

function place(map, thing) {
  return `left:${(thing.column / map.columns * 100).toFixed(3)}%;top:${(thing.row / map.rows * 100).toFixed(3)}%`;
}

// What a tap on a dot shows under the map: a touch screen has no pop-up of the mouse (the title of the dot).
let mapInfo = null;
const showMapInfo = text => { if (mapInfo) mapInfo.textContent = text; };

function mapDot(point, map) {
  const label = `${point.name} · ${point.className || '?'} · level ${point.level}${point.isAlive ? '' : ' · dead'}`;
  return el('span', { class: `dot ${point.kind} ${realmClass(point.realm)}${point.isAlive ? '' : ' dead'}`, style: place(map, point), title: label,
    onclick: () => showMapInfo(label) });
}

// Bots close together are drawn as one marker, and so are players, each kind among itself (owner 2026-11-18). The distance is in blocks (a block
// is 8,192 units), so it does not depend on the size of the window.
const CLUSTER_RADIUS = 0.4;
const CLUSTER_NAMES = 15;

function clusterThings(things) {
  const clusters = [];
  for (const bot of things) {
    let cluster = clusters.find(c => Math.hypot(c.column - bot.column, c.row - bot.row) <= CLUSTER_RADIUS);
    if (!cluster) clusters.push(cluster = { column: bot.column, row: bot.row, members: [] });
    cluster.members.push(bot);
    cluster.column += (bot.column - cluster.column) / cluster.members.length;
    cluster.row += (bot.row - cluster.row) / cluster.members.length;
  }
  return clusters;
}

function mapPlayerCluster(cluster, map) {
  if (cluster.members.length === 1) return mapDot(cluster.members[0], map);
  const names = cluster.members.slice(0, CLUSTER_NAMES).map(p => `${p.name} · ${p.realm} ${p.className || '?'} · ${p.level}${p.isAlive ? '' : ' · dead'}`);
  if (cluster.members.length > CLUSTER_NAMES) names.push(`and ${cluster.members.length - CLUSTER_NAMES} more`);
  return el('span', {
    class: `dot player cluster${cluster.members.every(p => !p.isAlive) ? ' dead' : ''}`, style: place(map, cluster),
    title: `${cluster.members.length} players\n${names.join('\n')}`,
    onclick: () => showMapInfo(`${cluster.members.length} players\n${names.join('\n')}`),
  }, String(cluster.members.length));
}

function mapCluster(cluster, map) {
  if (cluster.members.length === 1) return mapDot(cluster.members[0], map);
  const counts = {};
  for (const bot of cluster.members) counts[bot.realm] = (counts[bot.realm] || 0) + 1;
  const realms = REALMS.filter(r => counts[r]);
  const majority = realms.reduce((best, r) => (counts[r] > (counts[best] || 0) ? r : best), realms[0]);
  const fight = realms.length > 1;
  const names = cluster.members.slice(0, CLUSTER_NAMES).map(b => `${b.name} · ${b.className || '?'} · ${b.level}${b.isAlive ? '' : ' · dead'}`);
  if (cluster.members.length > CLUSTER_NAMES) names.push(`and ${cluster.members.length - CLUSTER_NAMES} more`);
  const title = `${cluster.members.length} bots (${realms.map(r => `${counts[r]} ${r}`).join(', ')})${fight ? ' — different realms: a fight' : ''}\n${names.join('\n')}`;
  const allDead = cluster.members.every(b => !b.isAlive);
  return el('span', {
    class: `dot bot cluster ${fight ? 'fight' : 'together'} ${realmClass(majority)}${allDead ? ' dead' : ''}`,
    style: place(map, cluster), title, onclick: () => showMapInfo(title),
  }, fight ? '⚔' : String(cluster.members.length));
}

// One scale for every map (owner 2026-11-18): a zone is as large on each map as it is on Albion's frontier, the model, so the maps can be compared.
// That size is what the model map gets in this window (the width of the page or the height of the screen, whichever is smaller); a map that is
// larger than the page scrolls sideways. On a phone it is the other way: every map fits the width of the screen.
function blockPixels(data, map) {
  const view = document.getElementById('view');
  const style = getComputedStyle(view);
  const room = view.clientWidth - parseFloat(style.paddingLeft) - parseFloat(style.paddingRight);
  if (window.matchMedia('(max-width: 700px)').matches) return room / map.columns;
  const model = data.maps.find(m => m.id === 'albion-frontier') || data.maps[0];
  return model ? Math.min(room, window.innerHeight * 0.82 * (model.columns / model.rows)) / model.columns : 1;
}

function drawMap(map, blockPx) {
  const bots = map.points.filter(p => p.kind === 'bot').length;
  const players = map.points.filter(p => p.kind === 'player').length;
  const pictures = map.zones.map(zone => el('img', {
    src: zone.image, alt: zone.name, loading: 'lazy', draggable: 'false',
    style: `left:${(zone.column / map.columns * 100).toFixed(3)}%;top:${(zone.row / map.rows * 100).toFixed(3)}%;` +
      `width:${(zone.width / map.columns * 100).toFixed(3)}%;height:${(zone.height / map.rows * 100).toFixed(3)}%`,
    onerror: event => event.target.classList.add('missing'),
  }));
  mapInfo = el('pre', { class: 'details' }, 'Tap a dot to read who is there.');
  return el('div', null,
    el('p', { class: 'note' }, `${map.title}: ${bots} bots and ${players} players on this map.`),
    el('div', { class: 'mapframe' },
      el('div', { class: 'worldmap', style: `width:${(map.columns * blockPx).toFixed(1)}px;aspect-ratio:${map.columns}/${map.rows}` }, ...pictures,
        ...clusterThings(map.points.filter(p => p.kind === 'bot')).map(c => mapCluster(c, map)),
        ...clusterThings(map.points.filter(p => p.kind === 'player')).map(c => mapPlayerCluster(c, map)))),
    el('div', { class: 'legend' },
      el('span', null, el('i', { class: 'dot bot alb' }), ' Albion bot'), el('span', null, el('i', { class: 'dot bot mid' }), ' Midgard bot'),
      el('span', null, el('i', { class: 'dot bot hib' }), ' Hibernia bot'), el('span', null, el('i', { class: 'dot player' }), ' player'),
      el('span', null, el('i', { class: 'dot player cluster' }, '2'), ' players together (number)'),
      el('span', null, el('i', { class: 'dot bot dead' }), ' dead'),
      el('span', null, el('i', { class: 'dot bot cluster together' }, '3'), ' bots together (number)'),
      el('span', null, el('i', { class: 'dot bot cluster fight' }, '⚔'), ' bots of different realms together (a fight)')),
    mapInfo);
}

async function renderMaps() {
  const data = await call('/maps');
  const state = filters('maps', { realm: REALMS[0], kind: 'frontier', place: '' });
  const realmMaps = state.realm === 'Places' ? [] : data.maps.filter(m => m.realm === state.realm && m.kind !== 'place');
  const places = data.maps.filter(m => m.kind === 'place');
  const redraw = () => show();

  const realmButtons = MAP_REALM_TABS.map(name => el('button', {
    type: 'button', class: state.realm === name ? 'on' : '',
    onclick: () => { state.realm = name; redraw(); },
  }, ...(name === 'Places' ? twoLabels('DUNGEONS & PLACES', 'PLACES') : [name.toUpperCase()])));

  let choice;
  let map;
  if (state.realm === 'Places') {
    if (!places.length) {
      choice = el('p', { class: 'note' }, 'Nobody is in a dungeon or another place in this picture.');
    } else {
      if (!places.some(m => m.id === state.place)) state.place = places[0].id;
      map = places.find(m => m.id === state.place);
      choice = el('div', { class: 'toolbar scrolling' }, ...places.map(m => el('button', {
        type: 'button', class: m.id === state.place ? 'on' : '', onclick: () => { state.place = m.id; redraw(); },
      }, `${m.title} (${m.points.length})`)));
    }
  } else {
    const available = MAP_KINDS.filter(k => realmMaps.some(m => m.kind === k.kind));
    if (!available.some(k => k.kind === state.kind)) state.kind = available[0]?.kind;
    map = realmMaps.find(m => m.kind === state.kind);
    choice = el('div', { class: 'toolbar segmented' }, ...available.map(k => {
      const count = realmMaps.find(m => m.kind === k.kind).points.length;
      return el('button', {
        type: 'button', class: k.kind === state.kind ? 'on' : '', onclick: () => { state.kind = k.kind; redraw(); },
      }, ...twoLabels(`${k.title} (${count})`, `${k.short} (${count})`));
    }));
  }

  return el('div', null,
    el('div', { class: 'toolbar segmented' }, ...realmButtons),
    choice,
    map ? drawMap(map, blockPixels(data, map)) : el('p', { class: 'note' }, 'There is no map for this choice.'),
    data.elsewhere > 0
      ? el('p', { class: 'note' }, `${data.elsewhere} more are in places with no map (a house, a region the world data does not describe).`) : '');
}
