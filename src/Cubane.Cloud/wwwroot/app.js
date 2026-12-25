'use strict';
const $ = id => document.getElementById(id);
const make = (tag, classes, text) => {
  const node = document.createElement(tag);
  if (classes) node.className = classes;
  if (text !== undefined) node.textContent = text;
  return node;
};
const fold = value => value.normalize('NFD').replace(/\p{Diacritic}/gu, '').toLocaleLowerCase('fr');
const date = new Intl.DateTimeFormat('fr', {dateStyle:'short', timeStyle:'short'});
const shortDate = new Intl.DateTimeFormat('fr', {day:'numeric', month:'short'});
let devices = [];
let current = '';
let nodes = [];
let active = '';
let activeAgent = '';
let unreadBefore = 0;
let revision = '';
let state = {online: false, running: [], receipts: []};
let treeSignature = '';
let treeRead = 0;
let treeDirty = 0;
let runningOnly = false;
let polling = false;
let lastPoll = 0;
const POLL = 2000;
const ANSWER_DELAY = 45000;
const shown = new Map();   // rang du message → élément affiché
const drafts = new Map();  // conversation → texte non envoyé
const failures = new Map(); // conversation → motif du dernier échec d'envoi
const pending = new Map(); // conversation → {id, text, since, warning}
let treeRequest;
let messageRequest;
const closed = new Set();
const paths = new Map();
const children = new Map();

async function get(path, signal) {
  const response = await fetch(path, {signal});
  if (response.status === 401) expired();
  if (!response.ok) throw new Error((await response.json().catch(() => ({}))).message || 'Le serveur n’a pas pu lire les données.');
  return response.json();
}
async function post(path, body) {
  const response = await fetch(path, {method: 'POST', headers: {'Content-Type': 'application/json'}, body: JSON.stringify(body)});
  if (response.status === 401) expired();
  const answer = await response.json().catch(() => ({}));
  if (!response.ok) throw new Error(answer.message || 'Le serveur n’a pas pu transmettre le message.');
  return answer;
}
const api = () => '/api/devices/' + encodeURIComponent(current);

function navigation(open) {
  $('sidebar').classList.toggle('mobile-hidden', !open);
  $('navigation').setAttribute('aria-expanded', String(open));
}
const deviceStatus = device => device.online ? 'Connecté' : device.copied ? 'Hors ligne, copie consultable' : 'Hors ligne';
function picker() {
  const options = [new Option('Choisir un appareil…', '')];
  const choices = [];
  for (const device of devices) {
    const status = deviceStatus(device);
    options.push(new Option(device.name + ' · ' + status, device.id));
    const item = make('button', 'device-choice');
    item.type = 'button';
    item.append(make('strong', 'name', device.name), make('span', device.online ? 'hint available' : 'hint', status));
    item.addEventListener('click', () => selectDevice(device.id));
    choices.push(item);
  }
  $('device').replaceChildren(...options);
  $('device').value = current;
  $('device').disabled = options.length === 1;
  $('devices').replaceChildren(...choices);
  $('devices').hidden = Boolean(current);
  const selected = devices.find(item => item.id === current);
  $('device-status').textContent = selected ? deviceStatus(selected) : devices.length ? devices.length + ' appareil(s)' :
    'Aucun appareil. Dans Cubane Desktop, connectez-vous à ce serveur avec votre compte.';
}
function clearConversation() {
  messageRequest?.abort();
  saveDraft();
  active = '';
  unreadBefore = 0;
  revision = '';
  shown.clear();
  $('composer').hidden = true;
  $('working').hidden = true;
  $('messages').replaceChildren();
  $('older').hidden = true;
  $('feedback').textContent = '';
}
function indexTree() {
  paths.clear();
  children.clear();
  for (const item of nodes) {
    if (!children.has(item.parent)) children.set(item.parent, []);
    children.get(item.parent).push(item);
    paths.set(item.key, item);
  }
}
const isRunning = id => state.running.some(item => item.id === id);
function paintTree() {
  const query = fold($('search').value.trim());
  const filtered = Boolean(query) || runningOnly;
  const focused = $('tree').contains(document.activeElement) ? document.activeElement.dataset.id : undefined;
  const working = new Map();
  const visible = new Set();
  const counts = new Map();
  for (const item of [...nodes].reverse()) {
    if (item.kind === 'conversation') counts.set(item.key, (counts.get(item.key) || 0) + 1);
    if (item.kind === 'conversation' && isRunning(item.conversationId)) working.set(item.key, (working.get(item.key) || 0) + 1);
    if (item.parent && working.has(item.key)) working.set(item.parent, (working.get(item.parent) || 0) + working.get(item.key));
    if (item.parent && counts.has(item.key)) counts.set(item.parent, (counts.get(item.parent) || 0) + counts.get(item.key));
  }
  for (const target of nodes) {
    const lineage = [];
    for (let item = target; item; item = paths.get(item.parent)) lineage.push(item);
    if (runningOnly && !(target.kind === 'conversation' && isRunning(target.conversationId))) continue;
    if (!query || fold(lineage.map(item => item.title).reverse().join(' ')).includes(query))
      for (const item of lineage) visible.add(item.key);
  }
  function draw(item, depth) {
    const nested = (children.get(item.key) || []).filter(child => visible.has(child.key));
    const hasChildren = nested.length > 0;
    const conversation = item.kind === 'conversation';
    const container = make(hasChildren && !conversation ? 'details' : 'div', 'branch');
    let toggle;
    if (hasChildren && !conversation) {
      container.open = filtered || !closed.has(item.key);
      container.addEventListener('toggle', () => {
        if (filtered || !container.isConnected) return;
        if (container.open) closed.delete(item.key); else closed.add(item.key);
      });
    }
    if (conversation) {
      const row = make('div', 'session-row');
      const title = make('button', 'conversation-title');
      title.type = 'button';
      title.dataset.id = item.conversationId;
      if (item.conversationId === active) title.setAttribute('aria-current', 'true');
      const chips = make('span', 'chips');
      if (isRunning(item.conversationId)) chips.append(make('span', 'chip running', 'En cours'));
      const agentClass = item.agent === 'Claude Code' ? ' claude' : item.agent === 'Codex' ? ' codex' : '';
      chips.append(make('span', 'chip' + agentClass, item.agent));
      if (item.updated) chips.append(make('span', 'chip', shortDate.format(new Date(item.updated))));
      title.append(make('span', 'name', item.title), chips);
      title.addEventListener('click', () => openConversation(item.conversationId, item.title));
      container.append(row);
      if (hasChildren) {
        toggle = make('button', 'child-toggle');
        toggle.type = 'button';
        toggle.setAttribute('aria-label', 'Sous-sessions de ' + item.title);
        toggle.append(make('span', 'chevron'));
        row.append(toggle);
      }
      row.append(title);
    } else {
      const label = make(hasChildren ? 'summary' : 'div', 'branch-label label ' + item.kind);
      if (hasChildren) label.append(make('span', 'chevron'));
      label.append(make('span', 'folder'), make('span', 'name', item.title));
      if (working.has(item.key)) label.append(make('span', 'chip running', working.get(item.key) + ' en cours'));
      label.append(make('span', 'count', counts.get(item.key) || 0));
      container.append(label);
    }
    if (hasChildren) {
      const body = make('div', depth < 6 ? 'subtree' : '');
      body.append(...nested.map(child => draw(child, depth + 1)));
      container.append(body);
      if (toggle) {
        body.hidden = !filtered && closed.has(item.key);
        toggle.setAttribute('aria-expanded', String(!body.hidden));
        toggle.addEventListener('click', () => {
          body.hidden = !body.hidden;
          toggle.setAttribute('aria-expanded', String(!body.hidden));
          if (!filtered) {
            if (body.hidden) closed.add(item.key); else closed.delete(item.key);
          }
        });
      }
    }
    return container;
  }
  const roots = (children.get(null) || []).filter(item => visible.has(item.key));
  $('tree').replaceChildren(...(roots.length ? roots.map(item => draw(item, 0)) :
    [make('p', 'hint empty', query ? 'Aucun résultat sur cet appareil.' : runningOnly ? 'Aucune conversation en cours.' : 'Aucune conversation enregistrée.')]));
  if (focused) $('tree').querySelector('button[data-id="' + focused + '"]')?.focus({preventScroll: true});
}
async function readTree(signal) {
  const device = current;
  const result = await get(api() + '/tree', signal);
  if (device !== current) return;
  treeRead = Date.now();
  const signature = JSON.stringify(result);
  if (signature === treeSignature) return;
  treeSignature = signature;
  nodes = result;
  indexTree();
  paintTree();
}
function paintState() {
  const count = state.running.length;
  $('link').hidden = !current;
  $('link').textContent = state.online ? 'Cubane connecté' : 'Cubane non connecté';
  $('link').classList.toggle('available', state.online);
  $('running').disabled = !state.online && !runningOnly;
  $('running').textContent = state.online ? 'En cours · ' + count : 'État inconnu, Cubane n’est pas connecté';
  $('running').setAttribute('aria-pressed', String(runningOnly));
  $('running').classList.toggle('has-running', count > 0);
  paintComposer();
}
function paintComposer() {
  $('composer').hidden = !active;
  if (!active) return;
  const run = state.running.find(item => item.id === active);
  const waiting = pending.get(active);
  $('working').hidden = !run;
  $('working').textContent = !run ? '' : (activeAgent || 'L’agent') + ' travaille…' +
    (run.queued ? ' ' + run.queued + (run.queued > 1 ? ' messages en attente.' : ' message en attente.') : '');
  $('notice').hidden = !waiting?.warning;
  $('notice-text').textContent = waiting?.warning || '';
  $('prompt').readOnly = Boolean(waiting);
  $('send').disabled = !state.online || Boolean(waiting) || !$('prompt').value.trim();
  $('send').textContent = run ? 'Mettre en file' : 'Envoyer';
  $('composer-status').textContent = waiting ? waiting.warning ? '' : 'Transmission à Cubane…' :
    failures.has(active) ? failures.get(active) :
    !state.online ? 'Ouvrez Cubane sur ce poste pour envoyer un message.' :
    run ? 'Le message partira à la fin du tour en cours.' : 'Ctrl+Entrée pour envoyer';
  $('composer-status').classList.toggle('error', !waiting && failures.has(active));
}
function saveDraft() {
  if (!active) return;
  if ($('prompt').value) drafts.set(active, $('prompt').value); else drafts.delete(active);
}
function setDraft(id, text) {
  if (text) drafts.set(id, text); else drafts.delete(id);
  if (id === active) $('prompt').value = text;
}
async function send(confirmed) {
  const id = active;
  const text = confirmed ? pending.get(id)?.text : $('prompt').value.trim();
  if (!id || !text || !state.online || (!confirmed && pending.has(id))) return;
  const entry = {id: '', text, since: Date.now(), warning: ''};
  failures.delete(id);
  pending.set(id, entry);
  paintComposer();
  try {
    entry.id = (await post(api() + '/conversations/' + encodeURIComponent(id) + '/messages', {text, confirmed})).id;
    entry.since = Date.now();
    poll();
  } catch (error) {
    pending.delete(id);
    failures.set(id, error.message);
    paintComposer();
  }
}
function readReceipts() {
  for (const [id, entry] of [...pending]) {
    if (!entry.id || entry.warning) continue;
    const receipt = state.receipts.find(item => item.id === entry.id);
    if (receipt?.state === 'confirm') { entry.warning = receipt.detail; continue; }
    if (receipt?.state === 'sent' || receipt?.state === 'queued') {
      pending.delete(id);
      setDraft(id, '');
    } else if (receipt || Date.now() - entry.since > ANSWER_DELAY) {
      // Le texte reste dans la saisie.
      pending.delete(id);
      failures.set(id, receipt?.detail || 'Cubane n’a pas confirmé la réception. Vérifiez le fil avant de renvoyer.');
    }
  }
}
async function poll() {
  // Page masquée : relevé ralenti, repris aussitôt à son retour.
  if (polling || !current || (document.hidden && Date.now() - lastPoll < 10000)) return;
  polling = true;
  lastPoll = Date.now();
  const device = current;
  const conversation = active;
  try {
    const next = await get(api() + '/state' + (conversation ? '?conversation=' + encodeURIComponent(conversation) : ''));
    if (device !== current) return;
    const key = value => value.running.map(item => item.id).join();
    const changed = key(next) !== key(state);
    state = next;
    readReceipts();
    if (changed) { treeDirty = 2; paintTree(); }
    paintState();
    if (conversation && conversation === active && revision && next.revision && next.revision !== revision) await refreshConversation();
    if (treeDirty > 0 || Date.now() - treeRead > 30000) {
      treeDirty = Math.max(0, treeDirty - 1);
      await readTree();
    }
  } catch {
    if (device !== current) return;
    state = {online: false, running: [], receipts: state.receipts};
    readReceipts();
    paintTree();
    paintState();
  } finally { polling = false; }
}
async function selectDevice(id, refresh = false) {
  treeRequest?.abort();
  const request = new AbortController();
  treeRequest = request;
  if (!refresh) {
    clearConversation();
    current = id;
    nodes = [];
    closed.clear();
    drafts.clear();
    pending.clear();
    failures.clear();
    state = {online: false, running: [], receipts: []};
    treeSignature = '';
    runningOnly = false;
    $('search').value = '';
    $('tree').replaceChildren();
    navigation(true);
  }
  picker();
  paintState();
  $('catalog').hidden = !id;
  if (!id) {
    $('title').textContent = 'Choisir un appareil';
    $('subtitle').textContent = 'Sélectionnez un appareil pour retrouver ses projets et ses conversations.';
    return;
  }
  if (!refresh || !active) {
    $('title').textContent = devices.find(device => device.id === id)?.name || 'Appareil';
    $('subtitle').textContent = 'Sélectionnez une conversation dans l’arborescence.';
  }
  $('refresh').disabled = true;
  $('feedback').textContent = 'Chargement de l’arborescence…';
  try {
    if (refresh) {
      devices = await get('/api/devices', request.signal);
      picker();
    }
    treeSignature = '';
    await readTree(request.signal);
    if (request.signal.aborted) return;
    $('feedback').textContent = '';
    poll();
  } catch (error) {
    if (request.signal.aborted) return;
    $('tree').replaceChildren();
    clearConversation();
    $('title').textContent = devices.find(device => device.id === id)?.name || 'Appareil';
    $('subtitle').textContent = '';
    $('feedback').textContent = error.message;
  } finally {
    if (treeRequest === request) $('refresh').disabled = false;
  }
}
function inlines(items) {
  return items.map(item => {
    if (item.text === '\n' && !item.code) return make('br');
    let node = item.code ? make('code', '', item.text) : document.createTextNode(item.text);
    for (const [on, tag] of [[item.strike, 's'], [item.italic, 'em'], [item.bold, 'strong']])
      if (on) { const outer = make(tag); outer.append(node); node = outer; }
    if (item.url) {
      const link = make('a');
      link.href = item.url;
      link.target = '_blank';
      link.rel = 'noopener noreferrer';
      link.append(node);
      node = link;
    }
    return node;
  });
}
function block(item) {
  const fill = (node, items) => { node.append(...inlines(items)); return node; };
  switch (item.type) {
    case 'heading': return fill(make('h' + Math.min(6, item.level + 1)), item.inlines);
    case 'code': {
      const box = make('div', 'code');
      const code = make('pre');
      code.tabIndex = 0;
      code.append(make('code', '', item.code));
      const copy = make('button', '', 'Copier');
      copy.type = 'button';
      copy.addEventListener('click', async () => {
        try { await navigator.clipboard.writeText(item.code); copy.textContent = 'Copié'; }
        catch { copy.textContent = 'Copie refusée'; }
        setTimeout(() => copy.textContent = 'Copier', 1500);
      });
      const bar = make('div', 'code-bar');
      bar.append(make('span', '', item.language || ''), copy);
      box.append(bar, code);
      return box;
    }
    case 'list': {
      const list = make(item.ordered ? 'ol' : 'ul');
      if (item.ordered) list.start = item.start;
      for (const entry of item.items) {
        const row = make('li');
        if (typeof entry.checked === 'boolean') {
          row.className = 'task';
          const box = make('input');
          box.type = 'checkbox';
          box.checked = entry.checked;
          box.disabled = true;
          row.append(box);
        }
        row.append(...entry.blocks.map(block));
        list.append(row);
      }
      return list;
    }
    case 'quote': {
      const quote = make('blockquote');
      quote.append(...item.blocks.map(block));
      return quote;
    }
    case 'table': {
      const box = make('div', 'table');
      const table = make('table');
      const row = (cells, tag) => { const line = make('tr'); line.append(...cells.map(cell => fill(make(tag), cell))); return line; };
      const head = make('thead');
      head.append(row(item.header, 'th'));
      const body = make('tbody');
      body.append(...item.rows.map(cells => row(cells, 'td')));
      table.append(head, body);
      box.append(table);
      return box;
    }
    case 'rule': return make('hr');
    default: return fill(make('p'), item.inlines);
  }
}
function article(message, agent) {
  const node = make('article', 'message ' + message.role);
  node.append(make('div', 'meta', (message.role === 'user' ? 'Vous' : agent) + ' · ' + date.format(new Date(message.time))));
  if (message.blocks) node.append(...message.blocks.map(block)); else node.append(make('p', 'plain', message.text));
  return node;
}
// Place une page de messages selon leur rang, sans recréer ceux déjà affichés.
function placeMessages(page, before) {
  const start = (before || page.count) - page.messages.length;
  const known = shown.size ? Math.max(...shown.keys()) + 1 : 0;
  if (!before && (start > known || page.count < known)) {
    shown.clear();
    $('messages').replaceChildren();
  }
  page.messages.forEach((message, offset) => {
    if (!shown.has(start + offset)) shown.set(start + offset, article(message, page.agent));
  });
  const ranks = [...shown.keys()].sort((a, b) => a - b);
  ranks.forEach((rank, index) => {
    const node = shown.get(rank);
    if ($('messages').children[index] !== node) $('messages').insertBefore(node, $('messages').children[index] || null);
  });
  unreadBefore = ranks[0] || 0;
  $('older').hidden = unreadBefore <= 0;
  $('feedback').textContent = page.count ? '' : 'Aucun message enregistré dans cette conversation.';
}
async function refreshConversation() {
  const id = active;
  const page = await get(api() + '/conversations/' + encodeURIComponent(id));
  if (id !== active) return;
  const thread = $('thread');
  const follow = thread.scrollHeight - thread.scrollTop - thread.clientHeight < 80;
  revision = page.revision || '';
  $('title').textContent = page.title;
  placeMessages(page, 0);
  if (follow) thread.scrollTop = thread.scrollHeight;
}
async function openConversation(id, title, before = 0) {
  messageRequest?.abort();
  const request = new AbortController();
  messageRequest = request;
  const thread = $('thread');
  if (!before) {
    saveDraft();
    active = id;
    activeAgent = nodes.find(item => item.conversationId === id)?.agent || '';
    revision = '';
    shown.clear();
    $('messages').replaceChildren();
    $('title').textContent = title;
    $('subtitle').textContent = activeAgent;
    $('prompt').value = drafts.get(id) || '';
    failures.delete(id);
    paintComposer();
    for (const item of $('tree').querySelectorAll('button[data-id]')) {
      if (item.dataset.id === id) item.setAttribute('aria-current', 'true'); else item.removeAttribute('aria-current');
    }
    navigation(false);
    $('title').focus();
  }
  $('older').hidden = true;
  $('feedback').textContent = 'Chargement de la conversation…';
  try {
    const page = await get(api() + '/conversations/' + encodeURIComponent(id) + '?before=' + before, request.signal);
    if (request.signal.aborted) return;
    const bottom = thread.scrollHeight - thread.scrollTop;
    placeMessages(page, before);
    if (!before) revision = page.revision || '';
    thread.scrollTop = before ? thread.scrollHeight - bottom : thread.scrollHeight;
  } catch (error) {
    if (!request.signal.aborted) {
      $('feedback').textContent = error.message;
      $('older').hidden = !before;
    }
  }
}
function expired() {
  showLogin();
  throw new Error('Votre session a expiré.');
}
function showLogin() {
  // Rien de la session précédente ne doit rester lisible ni actif derrière la connexion.
  devices = [];
  selectDevice('');
  $('layout').hidden = true;
  $('logout').hidden = true;
  $('admin').hidden = true;
  $('navigation').hidden = true;
  $('login').hidden = false;
  $('login-user').focus();
}
let creating = false;
function setupForm(session) {
  creating = Boolean(session);
  $('login-title').textContent = !session ? 'Connexion' : session.canSetup ? 'Créer le compte administrateur' : 'Serveur à configurer';
  $('login-hint').textContent = !session ? 'Utilisez votre compte CubaneCloud.' :
    session.canSetup ? 'Premier démarrage : choisissez un nom et un mot de passe d’au moins ' + session.minPassword + ' caractères.' :
    'Ouvrez cette page sur la machine qui héberge le serveur pour créer le compte administrateur.';
  $('login-again').hidden = !creating;
  $('login-repeat').required = creating;
  $('login-repeat').value = '';
  $('login-password').autocomplete = creating ? 'new-password' : 'current-password';
  $('login-submit').textContent = creating ? 'Créer le compte' : 'Se connecter';
  $('login-submit').disabled = creating && !session.canSetup;
}
async function login(event) {
  event.preventDefault();
  if (creating && $('login-password').value !== $('login-repeat').value) {
    $('login-error').textContent = 'Les deux mots de passe sont différents.';
    return;
  }
  $('login-submit').disabled = true;
  $('login-error').textContent = '';
  try {
    const response = await fetch(creating ? '/api/setup' : '/api/login', {method: 'POST', headers: {'Content-Type': 'application/json'},
      body: JSON.stringify({user: $('login-user').value, password: $('login-password').value, remember: $('login-remember').checked})});
    if (!response.ok) throw new Error(creating && response.status !== 429 ? (await response.json().catch(() => ({}))).message || 'La création a échoué.' :
      response.status === 403 ? 'Nom d’utilisateur ou mot de passe incorrect, ou compte suspendu.' :
      response.status === 429 ? 'Trop d’essais. Réessayez dans une minute.' : 'La connexion a échoué.');
    $('login-password').value = '';
    if (creating) setupForm(null);
    await start();
  } catch (error) {
    $('login-error').textContent = error instanceof TypeError ? 'Le serveur ne répond pas.' : error.message;
  } finally {
    $('login-submit').disabled = false;
  }
}
async function logout() {
  try {
    const response = await fetch('/api/logout', {method: 'POST'});
    if (!response.ok) throw new Error();
    showLogin();
  } catch { $('feedback').textContent = 'La déconnexion a échoué.'; }
}
async function readUsage() {
  if (!$('login').hidden) return;
  const usage = await get('/api/usage');
  const parts = [usage.text ? 'Limite : ' + usage.text : usage.today.messages + ' message(s) aujourd’hui, sans limite'];
  if (usage.isReached) parts.push('Nouveaux messages bloqués par l’administrateur.');
  $('usage').textContent = parts.join('. ');
  $('usage').classList.toggle('error', usage.isWarning);
  $('usage').hidden = false;
}
setInterval(() => { if (!document.hidden) readUsage().catch(() => {}); }, 15000);
async function start() {
  try {
    const session = await get('/api/session');
    if (session.needsSetup) { showLogin(); setupForm(session); return; }
    if (!session.signedIn) { showLogin(); return; }
    $('login').hidden = true;
    $('layout').hidden = false;
    $('navigation').hidden = false;
    $('logout').hidden = false;
    $('admin').hidden = !session.isAdmin;
    $('update').hidden = !session.updateAvailable;
    devices = await get('/api/devices');
    picker();
    readUsage().catch(() => {});
  } catch (error) {
    if ($('login').hidden) $('layout').hidden = false;
    $('device-status').textContent = error.message;
  }
}
$('login').addEventListener('submit', login);
$('logout').addEventListener('click', logout);
$('device').addEventListener('change', event => selectDevice(event.target.value));
$('search').addEventListener('input', paintTree);
$('refresh').addEventListener('click', () => selectDevice(current, true));
$('navigation').addEventListener('click', () => navigation($('sidebar').classList.contains('mobile-hidden')));
$('older').addEventListener('click', () => openConversation(active, $('title').textContent, unreadBefore));
$('running').addEventListener('click', () => { runningOnly = !runningOnly; paintTree(); paintState(); });
$('prompt').addEventListener('input', () => { failures.delete(active); saveDraft(); paintComposer(); });
$('prompt').addEventListener('keydown', event => {
  if (event.key === 'Enter' && (event.ctrlKey || event.metaKey)) { event.preventDefault(); if (!$('send').disabled) send(false); }
});
$('send').addEventListener('click', () => send(false));
$('confirm').addEventListener('click', () => send(true));
$('cancel').addEventListener('click', () => { pending.delete(active); paintComposer(); $('prompt').focus(); });
document.addEventListener('visibilitychange', poll);
setInterval(poll, POLL);
start();
