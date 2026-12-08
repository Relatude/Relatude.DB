'use strict';

// The token comes in the address's fragment, which is never sent to a server, and is kept for this tab alone.
const TOKEN_KEY = 'relatude.ui.token';
(function takeToken() {
  const match = /(?:^#|&)token=([0-9a-f]+)/.exec(location.hash);
  if (match) {
    sessionStorage.setItem(TOKEN_KEY, match[1]);
    history.replaceState(null, '', location.pathname);
  }
})();

const view = {
  state: null,
  hosting: null,
  hostingError: null,
  chosen: null,
  creating: false,
  createError: null,
  job: null,
  log: [],
  connectError: null,
  busy: false,
};

class ApiError extends Error {
  constructor(message, status) { super(message); this.status = status; }
}

async function api(method, path, body) {
  let response;
  try {
    response = await fetch('/api' + path, {
      method,
      headers: { 'X-Relatude-Token': sessionStorage.getItem(TOKEN_KEY) || '', ...(body ? { 'Content-Type': 'application/json' } : {}) },
      body: body ? JSON.stringify(body) : undefined,
    });
  } catch {
    throw new ApiError('The tool is not answering. Is relatude ui still running?', 0);
  }
  const text = await response.text();
  const data = text ? JSON.parse(text) : null;
  if (!response.ok) throw new ApiError((data && data.reason) || 'Failed (' + response.status + ')', response.status);
  return data;
}

function h(tag, attrs, ...children) {
  const el = document.createElement(tag);
  for (const [k, v] of Object.entries(attrs || {})) {
    if (v === null || v === undefined || v === false) continue;
    if (k.startsWith('on')) el.addEventListener(k.slice(2), v);
    else if (k === 'class') el.className = v;
    else if (v === true) el.setAttribute(k, '');
    else el.setAttribute(k, v);
  }
  for (const child of children.flat()) {
    if (child === null || child === undefined || child === false) continue;
    el.append(child instanceof Node ? child : document.createTextNode(String(child)));
  }
  return el;
}

function bytes(n) {
  const units = ['B', 'KB', 'MB', 'GB'];
  let v = n, u = 0;
  while (v >= 1024 && u < units.length - 1) { v /= 1024; u++; }
  return (u === 0 ? v.toFixed(0) : v.toFixed(1)) + ' ' + units[u];
}

function hostOf(address) {
  try { return new URL(address).host; } catch { return address; }
}

// ------------------------------------------------------------------ loading

async function start() {
  if (!sessionStorage.getItem(TOKEN_KEY)) {
    render(h('div', { class: 'notice bad' }, 'Open this page at the address relatude ui printed in the terminal.'));
    return;
  }
  try {
    view.state = await api('GET', '/state');
  } catch (e) {
    render(h('div', { class: 'notice bad' }, e.message));
    return;
  }
  view.chosen = view.state.appId;
  if (view.state.connected) await loadHosting();
  if (view.state.running) follow(view.state.running);
  draw();
}

async function loadHosting() {
  view.hostingError = null;
  try {
    view.hosting = await api('GET', '/hosting');
    const apps = allApps();
    if (view.chosen && !apps.some((a) => a.id === view.chosen)) view.chosen = null;
    if (!view.chosen && apps.length === 1) view.chosen = apps[0].id;
  } catch (e) {
    view.hosting = null;
    view.hostingError = e.message;
    if (e.status === 401) view.state.connected = false;
  }
}

function allApps() {
  return view.hosting ? view.hosting.servers.flatMap((s) => s.apps) : [];
}

// ------------------------------------------------------------------ drawing

function render(...nodes) {
  document.getElementById('main').replaceChildren(...nodes);
}

function draw() {
  const s = view.state;
  const project = document.getElementById('project');
  if (s.candidates.length > 1) {
    const select = h('select', { onchange: (e) => chooseProject(e.target.value), 'aria-label': 'Project' },
      s.candidates.map((c) => h('option', { value: c, selected: s.project && c === s.project.file }, c.slice(s.folder.length + 1) || c)));
    project.replaceChildren(select, h('span', { class: 'path' }, s.folder));
  } else {
    project.replaceChildren(h('strong', {}, s.project ? s.project.name : 'No project'), h('span', { class: 'path' }, s.project ? s.project.file : s.folder));
  }
  document.getElementById('foot').textContent = 'relatude ui ' + s.version + ' · runs on this computer only';

  if (!s.project) {
    render(h('h1', {}, 'Publish to Relatude hosting'),
      h('div', { class: 'notice bad' }, 'There is no .NET project in ' + s.folder + '. Run relatude ui in the folder of your site, or give it the folder: relatude ui path/to/site.'));
    return;
  }
  render(
    h('div', {}, h('h1', {}, 'Publish to Relatude hosting'),
      h('p', { class: 'lead' }, 'Builds ' + s.project.name + ' on this computer, zips it and sends it to an app on Relatude hosting.')),
    connectCard(),
    targetCard(),
    publishCard(),
  );
}

function cardHead(num, title, done, ...extra) {
  return h('div', { class: 'card-head' }, h('span', { class: 'num' + (done ? ' done' : '') }, done ? '✓' : num), h('h2', {}, title), ...extra);
}

function connectCard() {
  const s = view.state;
  if (s.connected) {
    return h('section', { class: 'card' },
      cardHead(1, 'Relatude hosting', true,
        h('span', { class: 'muted small' }, hostOf(s.service) + ' · key …' + s.keyHint),
        h('button', { class: 'link', onclick: disconnect }, 'Use another key')),
      view.hostingError ? h('div', { class: 'notice bad' }, view.hostingError) : null);
  }
  const service = h('input', { id: 'service', value: s.service, spellcheck: 'false' });
  const key = h('input', { id: 'key', type: 'password', placeholder: 'rdbk_…', autocomplete: 'off', spellcheck: 'false' });
  const keysAt = () => service.value.replace(/\/+$/, '') + '/hosting';
  const link = h('a', { href: keysAt(), target: '_blank', rel: 'noopener' }, 'Make a key in the portal');
  service.addEventListener('input', () => { link.href = keysAt(); });
  const form = h('form', { onsubmit: (e) => { e.preventDefault(); connect(service.value, key.value); } },
    h('div', { class: 'row' },
      h('label', { class: 'field' }, 'Personal key', key, h('span', { class: 'hint' }, link, ' (Hosting › Keys). It is kept in your user folder, never in the project.')),
    ),
    h('details', {}, h('summary', { class: 'muted small' }, 'Another Relatude service'),
      h('div', { class: 'row', style: 'margin-top:8px' }, h('label', { class: 'field' }, 'Service', service))),
    h('div', { class: 'row', style: 'margin-top:12px' }, h('button', { class: 'primary', type: 'submit', disabled: view.busy }, view.busy ? 'Connecting…' : 'Connect')));
  setTimeout(() => key.focus());
  return h('section', { class: 'card' },
    cardHead(1, 'Connect to Relatude hosting', false),
    view.connectError ? h('div', { class: 'notice bad' }, view.connectError) : null,
    form);
}

function targetCard() {
  const s = view.state;
  const off = !s.connected || !view.hosting;
  const card = h('section', { class: 'card' + (off ? ' off' : '') }, cardHead(2, 'Choose the app', !off && !!view.chosen));
  if (off) return card;
  const servers = view.hosting.servers;
  if (servers.length === 0) {
    card.append(h('div', { class: 'notice info' }, 'You have no hosting servers yet. Relatude sets servers up: ask us, then come back here. ',
      h('a', { href: s.service.replace(/\/+$/, '') + '/hosting', target: '_blank', rel: 'noopener' }, 'Hosting in the portal')));
    return card;
  }
  const apps = allApps();
  if (apps.length > 0) {
    const list = h('div', { class: 'apps', role: 'radiogroup', 'aria-label': 'Apps' });
    for (const server of servers) {
      if (server.apps.length === 0) continue;
      list.append(h('div', { class: 'server' }, server.name + ' · ' + server.providerName));
      for (const app of server.apps) {
        const chosen = app.id === view.chosen;
        list.append(h('label', { class: 'app' + (chosen ? ' chosen' : '') },
          h('input', { type: 'radio', name: 'app', value: app.id, checked: chosen, onchange: () => choose(app.id) }),
          h('div', { class: 'grow' },
            h('div', { class: 'name' }, app.name),
            h('div', { class: 'meta' }, app.address || app.slug, app.deployment ? ' · deployment #' + app.deployment : ' · nothing deployed yet')),
          h('span', { class: 'pill ' + app.state }, app.busy || app.state)));
      }
    }
    card.append(list);
  } else if (!view.creating) {
    card.append(h('p', { class: 'muted', style: 'margin:0' }, 'No apps yet. Make one for this site.'));
  }
  card.append(view.creating ? newAppForm() : h('div', {}, h('button', { onclick: () => { view.creating = true; view.createError = null; draw(); } }, '+ New app')));
  return card;
}

function newAppForm() {
  const s = view.state;
  const ready = view.hosting.servers.filter((x) => ['ready', 'creating', 'resizing'].includes(x.state));
  const name = h('input', { value: s.project.name, required: true, maxlength: 80 });
  const slug = h('input', { value: slugOf(s.project.name), required: true, maxlength: 40, pattern: '[a-z0-9]([a-z0-9-]*[a-z0-9])?', spellcheck: 'false' });
  let slugTouched = false;
  name.addEventListener('input', () => { if (!slugTouched) slug.value = slugOf(name.value); });
  slug.addEventListener('input', () => { slugTouched = true; });
  const server = h('select', {}, ready.map((x) => h('option', { value: x.id }, x.name + ' (' + x.region + ')')));
  const licenses = view.hosting.licenses;
  const license = h('select', {}, licenses.map((l) => h('option', { value: l.id }, l.name)), h('option', { value: '' }, 'No license'));
  return h('form', { onsubmit: (e) => { e.preventDefault(); createApp(server.value, name.value, slug.value, license.value || null); } },
    h('div', { class: 'row' },
      h('label', { class: 'field' }, 'Name', name),
      h('label', { class: 'field' }, 'Short name', slug, h('span', { class: 'hint' }, 'In its address. Lower-case letters, digits and hyphens.'))),
    h('div', { class: 'row', style: 'margin-top:10px' },
      h('label', { class: 'field' }, 'Server', server),
      h('label', { class: 'field' }, 'License', license, h('span', { class: 'hint' }, 'The license the site runs under.'))),
    view.createError ? h('div', { class: 'notice bad', style: 'margin-top:10px' }, view.createError) : null,
    ready.length === 0 ? h('div', { class: 'notice info', style: 'margin-top:10px' }, 'None of your servers is ready for a new app.') : null,
    h('div', { class: 'row', style: 'margin-top:12px' },
      h('button', { class: 'primary', type: 'submit', disabled: view.busy || ready.length === 0 }, view.busy ? 'Making it…' : 'Make the app'),
      h('button', { type: 'button', onclick: () => { view.creating = false; draw(); } }, 'Cancel')));
}

function slugOf(name) {
  const ascii = name.toLowerCase().normalize('NFD').replace(/\p{M}/gu, '').replace(/æ/g, 'ae').replace(/ø/g, 'o').replace(/ß/g, 'ss');
  const slug = ascii.replace(/[^a-z0-9]+/g, '-').replace(/^-+|-+$/g, '').slice(0, 40).replace(/-+$/, '');
  return slug || 'site';
}

function publishCard() {
  const s = view.state;
  const app = allApps().find((a) => a.id === view.chosen);
  const job = view.job;
  const off = !s.connected || !app;
  const card = h('section', { class: 'card' + (off && !job ? ' off' : '') }, cardHead(3, 'Publish', job && job.state === 'succeeded'));
  if (!job) {
    card.append(
      h('p', { class: 'muted', style: 'margin:0' }, app
        ? 'Runs dotnet publish in Release, zips the output and sends it to ' + app.name + '. Your local database is not sent: the site on hosting has its own.'
        : 'Choose an app first.'),
      h('div', {}, h('button', { class: 'primary big', disabled: off || view.busy, onclick: () => publish(app.id) }, app ? 'Publish to ' + app.name : 'Publish')));
    return card;
  }
  card.append(progressOf(job).root);
  updateProgress();
  return card;
}

const LABELS = { build: 'Build with dotnet publish', zip: 'Zip the published files', upload: 'Send to Relatude hosting', deploy: 'Deploy on the server' };

// Built once per publish and changed in place as it goes: a press on a button replaced mid-click is lost, and an
// opened log would fold shut again.
function progressOf(job) {
  if (view.progress && view.progress.id === job.id) return view.progress;
  const steps = job.steps.map((key) => {
    const mark = h('span', { class: 'mark' });
    const label = h('span', { class: 'label' }, LABELS[key]);
    const detail = h('span', { class: 'detail' });
    return { key, el: h('div', { class: 'step waiting' }, mark, label, detail), mark, label, detail };
  });
  const fill = h('div', { style: 'width:0%' });
  const p = {
    id: job.id,
    steps,
    fill,
    bar: h('div', { class: 'bar', hidden: true }, fill),
    message: h('div', { class: 'message' }),
    notes: h('div', { style: 'display:flex;flex-direction:column;gap:8px' }),
    end: h('div'),
    actions: h('div'),
    summary: h('summary'),
    pre: h('pre'),
    lines: 0,
    shownState: null,
  };
  p.details = h('details', { class: 'log' }, p.summary, p.pre);
  p.root = h('div', { style: 'display:flex;flex-direction:column;gap:12px' },
    h('div', { class: 'steps' }, steps.map((s) => s.el)), p.bar, p.message, p.notes, p.end, p.actions, p.details);
  view.progress = p;
  return p;
}

function updateProgress() {
  const job = view.job;
  if (!job || !view.progress || view.progress.id !== job.id) return;
  const p = view.progress;
  const at = ['build', 'zip', 'upload', 'deploy', 'done'].indexOf(job.step);
  const failed = job.state === 'failed' || job.state === 'cancelled';
  p.steps.forEach((s, i) => {
    const cls = i < at || job.state === 'succeeded' ? 'done' : i === at ? (failed ? 'failed' : 'now') : 'waiting';
    if (!s.el.classList.contains(cls)) s.el.className = 'step ' + cls;
    s.mark.textContent = cls === 'done' ? '✓' : cls === 'failed' ? '!' : '';
    s.label.textContent = LABELS[s.key] + (s.key === 'deploy' && job.deployment ? ' (#' + job.deployment + ')' : '');
    let detail = '';
    if (s.key === 'zip' && job.zipBytes) detail = bytes(job.zipBytes);
    if (s.key === 'upload' && job.zipBytes && i <= at) detail = bytes(job.sentBytes) + ' of ' + bytes(job.zipBytes);
    if (s.key === 'deploy' && job.deploySteps.length && i <= at) {
      detail = job.deploySteps.map((d, n) => (n < job.deployStep || job.deployState === 'succeeded' ? '✓ ' : n === job.deployStep ? '› ' : '') + d).join('  ');
    }
    s.detail.textContent = detail;
  });
  p.bar.hidden = !(job.step === 'upload' && job.state === 'running' && job.zipBytes);
  if (job.zipBytes) p.fill.style.width = Math.round((100 * job.sentBytes) / job.zipBytes) + '%';
  p.message.hidden = job.state !== 'running';
  p.message.textContent = job.message + ' · ' + job.seconds + ' s';
  if (p.notes.childElementCount !== job.warnings.length) p.notes.replaceChildren(...job.warnings.map((w) => h('div', { class: 'notice info' }, w)));

  const pinned = p.pre.scrollTop + p.pre.clientHeight >= p.pre.scrollHeight - 4;
  if (view.log.length > p.lines) {
    p.pre.append(document.createTextNode((p.lines ? '\n' : '') + view.log.slice(p.lines).join('\n')));
    p.lines = view.log.length;
    if (pinned) p.pre.scrollTop = p.pre.scrollHeight;
  }
  p.summary.textContent = 'Log (' + p.lines + ' lines)';

  // what can be done changes with the state alone, so the buttons are made again only then
  const shown = job.state + (job.step === 'deploy' ? ':deploy' : '');
  if (p.shownState === shown) return;
  p.shownState = shown;
  if (job.state === 'running') {
    p.end.replaceChildren();
    p.actions.replaceChildren(h('button', { onclick: cancel }, job.step === 'deploy' ? 'Stop following' : 'Stop'));
  } else if (job.state === 'succeeded') {
    p.end.replaceChildren(h('div', { class: 'live' },
      h('div', { class: 'notice ok grow' }, 'Live' + (job.address ? ' ' : '.'), job.address ? h('a', { class: 'address', href: job.address, target: '_blank', rel: 'noopener' }, job.address) : null),
      h('button', { onclick: reset }, 'Done')));
    p.actions.replaceChildren();
  } else {
    p.end.replaceChildren(h('div', { class: 'notice bad' }, job.error || 'Failed.'));
    p.actions.replaceChildren(h('div', { class: 'row' }, h('button', { class: 'primary', onclick: () => publish(job.appId) }, 'Try again'), h('button', { onclick: reset }, 'Close')));
    if (job.step === 'build' && job.state === 'failed') p.details.open = true;
  }
}

// ------------------------------------------------------------------ doing

async function chooseProject(file) {
  view.state = await api('POST', '/project', { file });
  view.chosen = view.state.appId;
  draw();
}

async function connect(service, key) {
  view.busy = true;
  view.connectError = null;
  draw();
  try {
    view.state = await api('POST', '/connect', { service, key });
    view.chosen = view.state.appId;
    await loadHosting();
  } catch (e) {
    view.connectError = e.message;
  }
  view.busy = false;
  draw();
}

async function disconnect() {
  view.state = await api('POST', '/disconnect');
  view.hosting = null;
  draw();
}

async function choose(appId) {
  view.chosen = appId;
  draw();
  try { await api('POST', '/choose', { appId }); } catch { /* remembered next time it is chosen */ }
}

async function createApp(serverId, name, slug, licenseId) {
  view.busy = true;
  view.createError = null;
  draw();
  try {
    const made = await api('POST', '/apps', { serverId, name, slug, licenseId });
    view.creating = false;
    view.chosen = made.app.id;
    await loadHosting();
  } catch (e) {
    view.createError = e.message;
  }
  view.busy = false;
  draw();
}

async function publish(appId) {
  view.busy = true;
  view.job = null;
  view.progress = null;
  view.log = [];
  draw();
  try {
    const job = await api('POST', '/publish', { appId });
    view.busy = false;
    follow(job.id);
    return;
  } catch (e) {
    view.job = {
      id: 'refused-' + Date.now(), appId, state: 'failed', step: 'build', steps: ['build', 'zip', 'upload', 'deploy'], error: e.message,
      message: '', seconds: 0, zipBytes: 0, sentBytes: 0, warnings: [], deploySteps: [],
    };
  }
  view.busy = false;
  draw();
}

let following = null;
function follow(id) {
  following = id;
  const tick = async () => {
    if (following !== id) return;
    try {
      const job = await api('GET', '/publish/' + id + '?after=' + view.log.length);
      if (job.logFrom === view.log.length) view.log.push(...job.log);
      const shown = view.progress && view.progress.id === job.id;
      view.job = job;
      if (job.state !== 'running') {
        following = null;
        if (job.state === 'succeeded') await loadHosting();
        draw();
      } else if (shown) {
        updateProgress();
      } else {
        draw();
      }
    } catch (e) {
      if (view.job) {
        view.job = { ...view.job, state: 'failed', error: e.message };
        draw();
      }
      following = null;
      return;
    }
    if (following === id) setTimeout(tick, 700);
  };
  tick();
}

async function cancel() {
  if (view.job) {
    try { await api('POST', '/publish/' + view.job.id + '/cancel'); } catch { /* the next look says how it ended */ }
  }
}

function reset() {
  view.job = null;
  view.progress = null;
  view.log = [];
  draw();
}

start();
