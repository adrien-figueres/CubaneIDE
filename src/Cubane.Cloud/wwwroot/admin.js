'use strict';
const $ = id => document.getElementById(id);
const make = (tag, classes, text) => {
  const node = document.createElement(tag);
  if (classes) node.className = classes;
  if (text !== undefined) node.textContent = text;
  return node;
};
const date = new Intl.DateTimeFormat('fr', {dateStyle: 'short', timeStyle: 'short'});
let signature = '';

async function call(method, path, body) {
  const response = await fetch(path, {method, headers: body ? {'Content-Type': 'application/json'} : {}, body: body && JSON.stringify(body)});
  if (response.status === 401) { location.href = '/'; throw new Error('Votre session a expiré.'); }
  const answer = await response.json().catch(() => ({}));
  if (!response.ok) throw new Error(answer.message || 'Le serveur a refusé la demande.');
  return answer;
}
function status(text, error = false) {
  $('admin-status').textContent = text;
  $('admin-status').classList.toggle('error', error);
}
async function act(work, done) {
  try { await work(); await load(); status(done); return true; }
  catch (error) { status(error.message, true); return false; }
}
// Rend le mot de passe saisi, true pour une simple confirmation, ou null après une annulation.
function ask(title, text, password = false) {
  $('ask-title').textContent = title;
  $('ask-text').textContent = text;
  $('ask-field').hidden = !password;
  $('ask-password').required = password;
  $('ask-password').value = '';
  $('ask').returnValue = 'cancel';
  $('ask').showModal();
  return new Promise(resolve => $('ask').addEventListener('close', () => {
    const value = $('ask').returnValue === 'ok' ? password ? $('ask-password').value : true : null;
    $('ask-password').value = '';
    resolve(value);
  }, {once: true}));
}
function button(text, action, classes = '') {
  const node = make('button', classes, text);
  node.type = 'button';
  node.addEventListener('click', action);
  return node;
}
function deviceLine(device) {
  const line = make('div', 'device-line');
  const seen = device.lastSeen ? 'Vu le ' + date.format(new Date(device.lastSeen)) : 'Jamais connecté';
  line.append(make('strong', 'name', device.name),
    make('span', device.online ? 'hint available' : 'hint',
      (device.online ? 'Connecté' : seen) + (device.copied ? ' · conversations copiées sur ce serveur' : '')),
    button('Révoquer', async () => {
      if (await ask('Révoquer « ' + device.name + ' » ?', 'Ce PC devra se reconnecter avec le mot de passe. Sa copie sur le serveur est supprimée ; ses conversations restent sur le PC.'))
        act(() => call('DELETE', '/api/admin/devices/' + device.id), 'Appareil révoqué.');
    }, 'danger'));
  return line;
}
const count = value => new Intl.NumberFormat('fr').format(value);
function usageLine(usage) {
  const describe = day => count(day.messages) + ' message(s), ' + count(day.tokens) + ' jetons' + (day.cost > 0 ? ', environ ' + day.cost.toFixed(2) + ' $' : '');
  const line = make('p', usage.isWarning ? 'hint error' : 'hint', 'Aujourd’hui : ' + describe(usage.today) + ' · Ce mois-ci : ' + describe(usage.month) +
    ' · ' + (usage.text ? 'Limite : ' + usage.text + (usage.isReached ? ' (bloqué)' : '') : 'Sans limite'));
  return line;
}
function editLimit(user) {
  const limit = user.usage.limit;
  $('limit-title').textContent = 'Limite de « ' + user.name + ' »';
  $('limit-on').checked = Boolean(limit);
  $('limit-max').value = limit?.max ?? 50;
  $('limit-unit').value = limit?.unit ?? 'messages';
  $('limit-period').value = limit?.period ?? 'day';
  paintLimit();
  $('limit').returnValue = 'cancel';
  $('limit').showModal();
  $('limit').addEventListener('close', () => {
    if ($('limit').returnValue !== 'ok') return;
    const body = $('limit-on').checked ? {max: Number($('limit-max').value), unit: $('limit-unit').value, period: $('limit-period').value} : {max: null};
    act(() => call('POST', '/api/admin/users/' + user.id + '/limit', body), 'Limite enregistrée.');
  }, {once: true});
}
function paintLimit() {
  $('limit-fields').hidden = !$('limit-on').checked;
  $('limit-max').disabled = !$('limit-on').checked;
}
$('limit-on').addEventListener('change', paintLimit);
function userCard(user) {
  const path = '/api/admin/users/' + user.id;
  const card = make('article', 'card user');
  const head = make('div', 'card-head');
  head.append(make('h3', '', user.name));
  if (user.isSelf) head.append(make('span', 'chip', 'Vous'));
  if (user.isAdmin) head.append(make('span', 'chip', 'Administrateur'));
  if (user.suspended) head.append(make('span', 'chip claude', 'Suspendu'));
  const actions = make('div', 'actions');
  actions.append(
    button('Limite…', () => editLimit(user)),
    button('Changer le mot de passe', async () => {
      const password = await ask('Mot de passe de « ' + user.name + ' »', 'Ses sessions web ouvertes seront fermées. 12 caractères au moins.', true);
      if (password) act(() => call('POST', path + '/password', {password}), 'Mot de passe changé.');
    }),
    button(user.isAdmin ? 'Retirer l’administration' : 'Rendre administrateur', () =>
      act(() => call('POST', path + '/admin', {value: !user.isAdmin}), 'Droits modifiés.')),
    button(user.suspended ? 'Réactiver' : 'Suspendre', () =>
      act(() => call('POST', path + '/suspended', {value: !user.suspended}), user.suspended ? 'Compte réactivé.' : 'Compte suspendu.')),
    button('Supprimer', async () => {
      if (await ask('Supprimer « ' + user.name + ' » ?', 'Le compte, ses appareils et leurs copies sur ce serveur sont supprimés. Les conversations restent sur les PC.'))
        act(() => call('DELETE', path), 'Utilisateur supprimé.');
    }, 'danger'));
  const devices = make('div');
  devices.append(...(user.devices.length ? user.devices.map(deviceLine) : [make('p', 'hint', 'Aucun appareil.')]));
  card.append(head, usageLine(user.usage), actions, devices);
  return card;
}
function paintUpdate(update) {
  $('update').hidden = $('update-card').hidden = !update;
  if (!update) return;
  $('update-title').textContent = 'CubaneCloud ' + update.version + ' est disponible';
  $('update-text').textContent = update.automatic && !update.blocked
    ? 'Elle s’installera seule cette nuit, entre 3 h et 5 h. Le serveur sera indisponible quelques instants ; les comptes et les réglages sont conservés.'
    : 'Téléchargez le nouvel installeur et lancez-le sur le serveur. Les comptes et les réglages sont conservés.';
  $('update-error').hidden = !update.error;
  $('update-error').textContent = update.error ? 'Dernier essai : ' + update.error : '';
  $('update-page').href = update.page;
}
// La pastille ne clignote plus une fois ouverte.
$('update').addEventListener('click', () => { $('update').classList.add('seen'); $('update-title').focus(); });
async function load() {
  const data = await call('GET', '/api/admin/overview');
  // Rien n'est redessiné sans changement : le focus clavier reste en place.
  const next = JSON.stringify(data);
  if (next === signature) return;
  signature = next;
  paintUpdate(data.update);
  $('users').replaceChildren(...data.users.map(userCard));
  const facts = [['Version', data.version], ['Mises à jour', data.autoUpdate ? 'Automatiques, la nuit' : 'À installer à la main'],
    ['Accès', data.network ? 'Réseau' : 'Cette machine seulement'],
    ['Chiffrement', data.https ? 'HTTPS' : 'Aucun, accès local'], ['Port', data.port]];
  if (data.hosts.length) facts.push(['Noms acceptés', data.hosts.join(', ')]);
  $('server').replaceChildren(...facts.flatMap(([name, value]) => [make('dt', '', name), make('dd', '', String(value))]));
}
$('new-user').addEventListener('submit', async event => {
  event.preventDefault();
  const user = {name: $('new-name').value, password: $('new-password').value, isAdmin: $('new-admin').checked};
  if (await act(() => call('POST', '/api/admin/users', user), 'Utilisateur ajouté.')) $('new-user').reset();
});
(async () => {
  try {
    const session = await call('GET', '/api/session');
    if (!session.isAdmin) { location.href = '/'; return; }
    $('admin-page').hidden = false;
    await load();
    setInterval(() => { if (!document.hidden && !$('ask').open && !$('limit').open) load().catch(() => {}); }, 5000);
  } catch (error) { $('admin-page').hidden = false; status(error.message, true); }
})();
