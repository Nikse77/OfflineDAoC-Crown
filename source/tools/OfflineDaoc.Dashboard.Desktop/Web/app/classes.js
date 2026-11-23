'use strict';
// The CLASS SKILLS tab (owner 2026-11-21): choose a realm, then a class of it, and see the spell lines of the class with what each spell does
// and the levels it is got at. A base line is got without spending points, so its levels (character levels) have their own background.
// A spell is shown by its effect, not by its name. The data is the server's own (/classes, /classes/{id}), not the picture of the world.

function skillLine(line) {
  const kind = line.baseLine ? 'base' : 'spec';
  const note = line.styles ? 'WEAPON STYLES · got at these levels of the specialization'
    : line.baseLine ? 'BASE LINE · got at these character levels, no points needed' : 'SPEC LINE · got at these levels of the specialization';
  return el('div', { class: 'skillline ' + kind },
    el('h4', null, line.name, el('small', null, note)),
    el('div', { class: 'skillrows' }, line.effects.map(effect => el('div', { class: 'skillrow' },
      el('span', { class: 'effect' }, effect.effect),
      el('span', { class: 'levels' }, effect.levels.map(level =>
        el('span', { class: 'lv ' + kind, title: level.description || null }, level.level)))))));
}

// The builds of the class's bots, from their saved specs: the same lines at the same levels are one row.
function buildsTable(builds, realm) {
  if (!builds || builds.length === 0)
    return el('p', { class: 'note' }, 'No level-50 bot of this class in the roster.');
  return el('section', { class: 'classbuilds ' + realmClass(realm) },
    el('h3', null, 'BOT BUILDS · LEVEL 50'),
    el('table', { class: 'buildtable' },
      el('thead', null, el('tr', null, el('th', null, 'Build'), el('th', null, 'Bots'))),
      el('tbody', null, builds.map(build => el('tr', null,
        el('td', null, build.build),
        el('td', null, build.bots.toLocaleString()))))));
}

async function renderClasses() {
  const f = filters('classes', { realm: '', classId: 0 });
  const realms = await call('/classes');
  const classes = realms.find(r => r.realm === f.realm)?.classes || [];
  if (!classes.some(c => c.id === f.classId)) f.classId = 0;
  const head = el('div', { class: 'toolbar segmented' }, REALMS.map(r => el('button', {
    type: 'button', class: r === f.realm ? 'on' : '', onclick: () => { f.realm = r; f.classId = 0; show(); } }, r)));
  const picker = classes.length ? el('div', { class: 'toolbar scrolling' }, classes.map(c => el('button', {
    type: 'button', class: c.id === f.classId ? 'on' : '', onclick: () => { f.classId = c.id; show(); } }, c.name))) : null;
  if (!f.classId)
    return el('div', null, head, picker, el('p', { class: 'note' }, f.realm ? 'Choose a class.' : 'Choose a realm, then a class.'));
  const data = await call('/classes/' + f.classId);
  const legend = el('p', { class: 'legend skilllegend' },
    el('span', null, el('i', { class: 'lv base' }, '1'), 'base line: character level'),
    el('span', null, el('i', { class: 'lv spec' }, '1'), 'spec line: level of the specialization'),
    el('span', null, 'Pass the mouse over a level to read the spell.'));
  return el('div', null, head, picker,
    el('h2', null, `${data.name.toUpperCase()} (${data.realm})`),
    buildsTable(data.builds, data.realm),
    data.specs.length ? [legend, ...data.specs.map(spec => el('section', { class: 'skillspec ' + realmClass(data.realm) },
      el('h3', null, spec.name), spec.lines.map(skillLine)))]
      : el('p', { class: 'note' }, 'This class has no spells.'));
}
