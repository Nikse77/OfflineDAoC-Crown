'use strict';
// The MAPS tab of the web dashboard (owner 2026-11-18): where the bots and the players were at the last refresh. One tab per realm, and in each
// realm a choice of frontier, classic zones or Shrouded Isles; a fourth tab lists the other places (dungeons, cities) that have somebody in
// them. The pictures are the game client's own zone maps, served by the dashboard; nothing here refreshes by itself.

const MAP_REALM_TABS = ['Albion', 'Midgard', 'Hibernia', 'Places'];
const MAP_KINDS = [{ kind: 'frontier', title: 'FRONTIER' }, { kind: 'classic', title: 'CLASSIC ZONES' }, { kind: 'si', title: 'SHROUDED ISLES' }];

function mapDot(point, map) {
  const label = `${point.name} · ${point.className || '?'} · level ${point.level}${point.isAlive ? '' : ' · dead'}`;
  return el('span', {
    class: `dot ${point.kind} ${realmClass(point.realm)}${point.isAlive ? '' : ' dead'}`,
    style: `left:${(point.column / map.columns * 100).toFixed(3)}%;top:${(point.row / map.rows * 100).toFixed(3)}%`,
    title: label,
  });
}

function drawMap(map) {
  const bots = map.points.filter(p => p.kind === 'bot').length;
  const players = map.points.filter(p => p.kind === 'player').length;
  const pictures = map.zones.map(zone => el('img', {
    src: zone.image, alt: zone.name, loading: 'lazy', draggable: 'false',
    style: `left:${(zone.column / map.columns * 100).toFixed(3)}%;top:${(zone.row / map.rows * 100).toFixed(3)}%;` +
      `width:${(zone.width / map.columns * 100).toFixed(3)}%;height:${(zone.height / map.rows * 100).toFixed(3)}%`,
    onerror: event => event.target.classList.add('missing'),
  }));
  return el('div', null,
    el('p', { class: 'note' }, `${map.title}: ${bots} bots and ${players} players on this map.`),
    el('div', { class: 'worldmap', style: `--ar:${map.columns / map.rows};aspect-ratio:var(--ar)` }, ...pictures, ...map.points.map(p => mapDot(p, map))),
    el('div', { class: 'legend' },
      el('span', null, el('i', { class: 'dot bot alb' }), ' Albion bot'), el('span', null, el('i', { class: 'dot bot mid' }), ' Midgard bot'),
      el('span', null, el('i', { class: 'dot bot hib' }), ' Hibernia bot'), el('span', null, el('i', { class: 'dot player' }), ' player'),
      el('span', null, el('i', { class: 'dot bot dead' }), ' dead')));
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
  }, name === 'Places' ? 'DUNGEONS & PLACES' : name.toUpperCase()));

  let choice;
  let map;
  if (state.realm === 'Places') {
    if (!places.length) {
      choice = el('p', { class: 'note' }, 'Nobody is in a dungeon or another place in this picture.');
    } else {
      if (!places.some(m => m.id === state.place)) state.place = places[0].id;
      map = places.find(m => m.id === state.place);
      choice = el('div', { class: 'toolbar' }, ...places.map(m => el('button', {
        type: 'button', class: m.id === state.place ? 'on' : '', onclick: () => { state.place = m.id; redraw(); },
      }, `${m.title} (${m.points.length})`)));
    }
  } else {
    const available = MAP_KINDS.filter(k => realmMaps.some(m => m.kind === k.kind));
    if (!available.some(k => k.kind === state.kind)) state.kind = available[0]?.kind;
    map = realmMaps.find(m => m.kind === state.kind);
    choice = el('div', { class: 'toolbar' }, ...available.map(k => el('button', {
      type: 'button', class: k.kind === state.kind ? 'on' : '', onclick: () => { state.kind = k.kind; redraw(); },
    }, `${k.title} (${realmMaps.find(m => m.kind === k.kind).points.length})`)));
  }

  return el('div', null,
    el('div', { class: 'toolbar' }, ...realmButtons),
    choice,
    map ? drawMap(map) : el('p', { class: 'note' }, 'There is no map for this choice.'),
    data.elsewhere > 0
      ? el('p', { class: 'note' }, `${data.elsewhere} more are in places with no map (a house, a region the world data does not describe).`) : '');
}
