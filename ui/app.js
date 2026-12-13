'use strict';

const token = location.hash.slice(1) || sessionStorage.getItem('t') || '';
sessionStorage.setItem('t', token);
history.replaceState(null, '', '/');

const $ = id => document.getElementById(id);
const GB = 1024 ** 3, MB = 1024 ** 2;
const TOP = 12; // linhas mostradas antes do "Mostrar mais"

// As partes do disco no anel da tela inicial, sempre nesta ordem e com estas cores.
const PARTS = {
  jogos: { color: 1, name: 'Jogos', note: 'Instalados pela Steam e pela Riot', tab: 'programs' },
  programas: { color: 2, name: 'Programas', note: 'Aplicativos instalados no PC', tab: 'programs' },
  meus: { color: 3, name: 'Seus arquivos', note: 'Documentos, fotos e downloads', tab: 'explore' },
  lixo: { color: 4, name: 'Lixo', note: 'Sobras que podem sair sem medo', tab: 'junk' },
  apps: { color: 5, name: 'Dados dos aplicativos', note: 'O que navegadores e programas guardam', tab: 'explore' },
  windows: { color: 6, name: 'Windows', note: 'O sistema e a memória virtual', tab: 'explore' },
  outros: { color: 7, name: 'Outros', note: 'Inclui o que o Windows não deixa ver', tab: 'explore' }
};
const JUNK_ICONS = { discord: '\uE8BD', steam: '\uE7FC', roblox: '\uE7FC', spotify: '\uE8D6', vscode: '\uE943', temp: '\uE81C', chrome: '\uE774', edge: '\uE774', brave: '\uE774', npm: '\uE7B8', gradle: '\uE7B8', shaders: '\uE7F4', crash: '\uE7BA' };
const FILE_TYPES = [
  [/\.(zip|rar|7z|gz|tar|iso)$/i, 'Arquivo compactado', '\uE7B8'],
  [/\.(exe|msi|msix)$/i, 'Instalador ou programa', '\uE896'],
  [/\.(mp4|mkv|avi|mov|wmv|webm)$/i, 'Vídeo', '\uE714'],
  [/\.(mp3|wav|flac|m4a|ogg)$/i, 'Áudio', '\uE8D6'],
  [/\.(png|jpe?g|gif|webp|heic|psd|bmp)$/i, 'Imagem', '\uEB9F'],
  [/\.pdf$/i, 'PDF', '\uE8A5']
];

let summary = null;
let dups = { running: true, searched: false, total: 0, groups: [] };
let tab = 'home';
let folder = 'home';   // 'home' mostra as maiores pastas do disco
let expanded = false;  // "Mostrar mais" na lista atual
let allFiles = false;
let cleaning = null;   // { done, total, tab } enquanto a limpeza roda
let lastClean = null;  // resultado da última limpeza, para a tela de "pronto"
const selected = new Map();

// Todo texto entra por textContent: nome de arquivo nunca vira HTML.
function el(tag, props, ...children) {
  const node = document.createElement(tag);
  for (const [key, value] of Object.entries(props || {})) {
    if (key === 'style') Object.assign(node.style, value);
    else if (key.startsWith('on')) node.addEventListener(key.slice(2), value);
    else if (key in node) node[key] = value;
    else node.setAttribute(key, value);
  }
  node.append(...children.flat(Infinity).filter(c => c !== null && c !== undefined && c !== false && c !== ''));
  return node;
}
function svg(tag, attrs, ...children) {
  const node = document.createElementNS('http://www.w3.org/2000/svg', tag);
  for (const [key, value] of Object.entries(attrs || {})) node.setAttribute(key, value);
  node.append(...children);
  return node;
}

function size(bytes) {
  const n = (v, d) => v.toLocaleString('pt-BR', { maximumFractionDigits: d });
  if (Math.abs(bytes) >= 1000 * MB) return n(bytes / GB, 1) + ' GB';
  if (Math.abs(bytes) >= MB) return n(bytes / MB, 0) + ' MB';
  if (Math.abs(bytes) >= 1024) return n(bytes / 1024, 0) + ' KB';
  return n(bytes, 0) + ' bytes';
}
const count = n => n.toLocaleString('pt-BR');
const plural = (n, one, many) => count(n) + ' ' + (n === 1 ? one : many);
const sum = (list, f) => list.reduce((a, x) => a + f(x), 0);
const wait = ms => new Promise(r => setTimeout(r, ms));

async function api(method, path, body) {
  const res = await fetch('/api/' + path, {
    method,
    headers: { 'X-Token': token, 'Content-Type': 'application/json' },
    body: body ? JSON.stringify(body) : undefined
  });
  if (!res.ok) throw new Error(res.status === 403 ? 'Sessão antiga. Feche e abra o programa de novo.' : 'O programa não respondeu. Tente de novo.');
  return res.json();
}

let toastTimer;
function toast(text) {
  $('toast').textContent = text;
  $('toast').hidden = false;
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => { $('toast').hidden = true; }, 7000);
}
const fail = e => toast(e.message === 'Failed to fetch' ? 'O programa foi encerrado. Abra de novo pelo atalho.' : e.message);

function ask(title, yes, ...body) {
  const dialog = $('confirm');
  $('confirm-title').textContent = title;
  $('confirm-yes').textContent = yes;
  $('confirm-body').replaceChildren(...body.filter(Boolean));
  dialog.returnValue = 'no';
  dialog.showModal();
  return new Promise(done => dialog.addEventListener('close', () => done(dialog.returnValue === 'yes'), { once: true }));
}

// ---------- peças ----------

const icon = glyph => el('span', { className: 'icon', 'aria-hidden': 'true', textContent: glyph });
const tile = (glyph, plain) => el('span', { className: 'tile' + (plain ? ' plain' : '') }, icon(glyph));
const button = (text, onclick, kind) => el('button', { className: 'button ' + (kind || ''), textContent: text, onclick });
const head = (title, note, action) => el('div', { className: 'head' },
  el('div', {}, el('h1', { textContent: title }), note && el('p', { className: 'sub', textContent: note })), action);
const section = (title, action) => el('div', { className: 'section' }, el('h2', { textContent: title }), action);
const list = rows => el('div', { className: 'panel list' }, rows);
const empty = (glyph, title, note) => el('div', { className: 'panel empty' }, icon(glyph), el('h2', { textContent: title }), el('p', { textContent: note }));
const paths = (files, extra) => el('ul', { className: 'paths' },
  files.map(f => el('li', {}, el('span', { textContent: f.path }), el('span', { textContent: size(f.size) }))),
  extra > 0 && el('li', {}, el('span', { textContent: 'e mais ' + plural(extra, 'arquivo menor', 'arquivos menores') })));

// Anel de fatias. "rows" recebe linhas com data-key: passar o mouse liga os dois.
function ring(slices, total, big, small) {
  const R = 84, name = 'sweep' + Math.random().toString(36).slice(2);
  const circle = attrs => svg('circle', { cx: 100, cy: 100, r: R, pathLength: 100, ...attrs });
  const b = el('b', { textContent: big }), s = el('span', { textContent: small });
  let at = 0;
  const arcs = slices.filter(x => x.size > 0).map(x => {
    const share = x.size / total * 100, gap = Math.min(.7, share * .3);
    const arc = circle({ class: 'slice k' + x.color, 'stroke-dasharray': Math.max(.25, share - gap) + ' 100', 'stroke-dashoffset': -at });
    at += share;
    arc.addEventListener('pointerenter', () => node.highlight(x.key));
    arc.addEventListener('pointerleave', () => node.highlight(null));
    if (x.go) arc.addEventListener('click', x.go);
    x.arc = arc;
    return arc;
  });
  const node = el('div', { className: 'ring' },
    svg('svg', { viewBox: '0 0 200 200', 'aria-hidden': 'true' },
      svg('mask', { id: name, maskUnits: 'userSpaceOnUse', x: -10, y: -10, width: 220, height: 220 }, circle({ class: 'sweep' })),
      circle({ class: 'track' }), svg('g', { mask: 'url(#' + name + ')' }, ...arcs)),
    el('div', { className: 'center' }, b, s));
  node.highlight = key => {
    const x = slices.find(i => i.key === key);
    node.classList.toggle('active', !!(x && x.arc));
    for (const i of slices) if (i.arc) i.arc.classList.toggle('on', i === x);
    b.textContent = x ? size(x.size) : big;
    s.textContent = x ? x.name : small;
    for (const row of node.parentElement ? node.parentElement.querySelectorAll('[data-key]') : []) row.classList.toggle('on', key !== 'resto' && row.dataset.key === String(key));
  };
  return node;
}
function link(row, key, getRing) {
  row.dataset.key = key;
  row.addEventListener('pointerenter', () => getRing().highlight(key));
  row.addEventListener('pointerleave', () => getRing().highlight(null));
  return row;
}

// Anel de andamento, para varrer e limpar.
function progressRing() {
  const bar = svg('circle', { class: 'bar', cx: 100, cy: 100, r: 84, pathLength: 100, 'stroke-dasharray': '0 100' });
  const b = el('b', { textContent: '0%' }), s = el('span', {});
  const node = el('div', { className: 'ring' },
    svg('svg', { viewBox: '0 0 200 200', 'aria-hidden': 'true' }, svg('circle', { class: 'track', cx: 100, cy: 100, r: 84 }), bar),
    el('div', { className: 'center' }, b, s));
  node.set = (done, note) => {
    const pct = Math.max(0, Math.min(100, done * 100));
    bar.setAttribute('stroke-dasharray', pct + ' 100');
    bar.style.visibility = pct < .5 ? 'hidden' : '';
    b.textContent = Math.floor(pct) + '%';
    s.textContent = note;
  };
  return node;
}

// ---------- varredura ----------

let scanningNow = false; // só Início (que mostra o andamento) e Otimizar abrem durante a varredura
async function watch() {
  scanningNow = true;
  if (tab !== 'optimize') show('home');
  $('scan-retry').hidden = true;
  $('scan-title').textContent = 'Olhando o seu disco';
  $('scan-note').textContent = 'Nada é apagado agora. Costuma levar cerca de um minuto.';
  for (const b of [...$('tabs').children, $('rescan')]) b.disabled = !['home', 'optimize'].includes(b.dataset.tab);
  selected.clear();
  lastClean = null;
  dups = { running: true, searched: false, total: 0, groups: [] };
  amounts();
  showSelection();
  const progress = progressRing();
  $('scan-ring').replaceChildren(progress);

  for (;;) {
    const s = await api('GET', 'status');
    setTheme(s.theme);
    progress.set(s.used ? Math.min(.99, s.bytes / s.used) : 0, plural(s.files, 'arquivo', 'arquivos'));
    $('current').textContent = s.current;
    if (s.error) {
      $('scan-title').textContent = 'A varredura falhou';
      $('scan-note').textContent = s.error;
      $('scan-retry').hidden = false;
      return;
    }
    if (s.ready) break;
    await wait(400);
  }
  folder = 'home';
  scanningNow = false;
  await refresh();
  followDups().catch(fail);
}

async function refresh() {
  summary = await api('GET', 'summary');
  if (!summary.ready) return watch();
  if (!tune) await loadTune().catch(() => {}); // sem isso a tela inicial ainda serve
  for (const b of [...$('tabs').children, $('rescan')]) b.disabled = false;
  $('rescan').disabled = !!cleaning;
  $('tabs').querySelector('[data-tab=projects]').hidden = !summary.projects.length && tab !== 'projects';
  await show(tab);
}

// Os duplicados são procurados em segundo plano; a aba abre na hora, pronta ou não.
let following = false;
async function followDups() {
  if (following) return;
  following = true;
  try {
    for (;;) {
      dups = await api('GET', 'duplicates');
      amounts();
      if (tab === 'dups' && !$('view').hidden) dupsView($('view'));
      if (!dups.running) break;
      await wait(1000);
    }
    if (tab === 'home' && !$('view').hidden) homeView($('view'));
  } finally { following = false; }
}

const mine = () => summary.bigFiles.filter(f => f.seal === 'decide');

// Quanto dá para resolver em cada aba, ao lado do nome no menu.
function amounts() {
  const set = (name, text) => { $('tabs').querySelector('[data-tab=' + name + '] .amount').textContent = text; };
  const big = n => n >= MB ? size(n) : '';
  const running = where => cleaning && cleaning.tab === where ? Math.floor(cleaning.done / Math.max(1, cleaning.total) * 100) + '%' : '';
  set('junk', running('junk') || (summary ? big(summary.safeTotal) : ''));
  set('projects', running('projects') || (summary ? big(sum(summary.projects || [], p => p.size)) : ''));
  set('files', summary ? big(sum(mine(), f => f.size)) : '');
  set('dups', dups.searched ? big(dups.wasted) : '');
  set('optimize', advised().length ? plural(advised().length, 'ajuste', 'ajustes') : '');
}

// ---------- início ----------

function homeView(view) {
  const s = summary, free = s.free / s.total;
  const title = free > .25 ? 'Seu disco está com folga' : free > .1 ? 'Seu disco está enchendo' : 'Seu disco está quase cheio';
  let note = 'Você usa ' + size(s.used) + ' de ' + size(s.total) + '.';
  if (s.previousScan && Math.abs(s.delta) >= 100 * MB) note += ' ' + (s.delta > 0 ? 'São ' + size(s.delta) + ' a mais' : 'São ' + size(-s.delta) + ' a menos') + ' que na última vez.';

  const slices = Object.entries(PARTS).map(([key, p]) => {
    const part = s.parts.find(x => x.key === key) || { size: 0, node: 0 };
    return { key, color: p.color, name: p.name, size: part.size, go: () => p.tab === 'explore' ? explore(part.node || 'home') : show(p.tab) };
  });
  const circle = ring(slices, s.total, size(s.free), 'livres');
  const rows = slices.filter(x => x.size >= 10 * MB).map(x => link(el('button', { className: 'row', onclick: x.go },
    el('span', { className: 'dot k' + x.color }),
    el('span', { className: 'text' }, el('b', { textContent: x.name }), el('small', { textContent: PARTS[x.key].note })),
    el('span', { className: 'size', textContent: size(x.size) }), el('span', { className: 'icon go', textContent: '\uE76C' })), x.key, () => circle));

  const tip = (glyph, title, note, action, onclick, kind) => el('div', { className: 'row' }, tile(glyph),
    el('span', { className: 'text' }, el('b', { textContent: title }), el('small', { className: 'wrap', textContent: note })), button(action, onclick, kind));
  const files = mine(), game = s.programs.find(p => p.kind !== 'Programa');
  const tips = [
    cleaning ? tip('\uE74D', 'Limpando agora', 'Você pode usar o resto do programa enquanto isso.', 'Acompanhar', () => show(cleaning.tab))
      : s.safeTotal >= 10 * MB && tip('\uE74D', 'Limpar ' + size(s.safeTotal) + ' de lixo', 'Temporários e caches. Nenhum documento, foto ou download seu.', 'Ver e limpar', () => show('junk'), 'primary'),
    files.length && tip('\uE8A5', 'Rever ' + plural(files.length, 'arquivo grande', 'arquivos grandes'), 'Somam ' + size(sum(files, f => f.size)) + '. O maior é ' + files[0].name + '.', 'Rever', () => show('files')),
    s.projects.length > 0 && tip('\uE943', 'Liberar ' + size(sum(s.projects, p => p.size)) + ' de projetos parados', 'Só o que dá para gerar ou instalar de novo. O código fica.', 'Ver projetos', () => show('projects')),
    dups.searched && dups.wasted >= 10 * MB && tip('\uE8C8', 'Tirar ' + size(dups.wasted) + ' de cópias repetidas', plural(dups.total, 'arquivo está', 'arquivos estão') + ' guardado' + (dups.total === 1 ? '' : 's') + ' mais de uma vez.', 'Ver cópias', () => show('dups')),
    game && tip('\uE7FC', 'Ainda joga ' + game.name + '?', 'É o seu maior jogo e ocupa ' + size(game.size) + '.', 'Ver jogos', () => show('programs')),
    s.recycleSize >= 100 * MB && tip('\uE74D', 'Esvaziar a Lixeira', 'Há ' + size(s.recycleSize) + ' esperando nela.', 'Ver', () => show('junk'))
  ].filter(Boolean);
  const pending = advised(), back = pending.filter(t => t.reverted);
  const faster = pending.length > 0 && tip('\uEC4A', back.length ? 'O Windows desfez ' + plural(back.length, 'ajuste seu', 'ajustes seus') : 'Ligar ' + plural(pending.length, 'ajuste', 'ajustes') + ' de desempenho',
    back.length ? 'Costuma acontecer depois de uma atualização. Dá para religar em um clique.' : 'Para jogos e para o Windows ficar mais leve. Tudo pode ser desfeito.', 'Ver ajustes', () => show('optimize'));

  view.replaceChildren(head(title, note),
    el('div', { className: 'panel split' }, circle, el('div', { className: 'rows' }, rows)),
    ...(tips.length ? [section('Para liberar espaço'), list(tips)] : []),
    ...(faster ? [section('Para deixar o PC mais rápido'), list(faster)] : []));
}

// ---------- limpar lixo ----------

function progressView(view) {
  const progress = progressRing();
  cleaning.ring = progress;
  progress.set(cleaning.done / Math.max(1, cleaning.total), size(cleaning.done) + ' de ' + size(cleaning.total));
  view.replaceChildren(el('div', { className: 'progress' }, progress, el('h1', { textContent: 'Limpando' }),
    el('p', { className: 'sub', textContent: 'Pode usar as outras telas enquanto isso.' })));
}

function junkView(view) {
  if (cleaning && cleaning.tab === 'junk') return progressView(view);
  const cats = summary.junk.filter(c => c.count > 0 && c.size > 0).sort((a, b) => a.optional - b.optional || b.size - a.size);
  const boxes = [];
  const go = button('', () => clean(boxes.filter(b => b.input.checked).map(b => b.cat)).catch(fail), 'primary large');
  const update = () => {
    const chosen = boxes.filter(b => b.input.checked);
    go.disabled = !chosen.length || !!cleaning;
    go.textContent = chosen.length ? 'Limpar ' + size(sum(chosen, b => b.cat.size)) : 'Nada marcado';
  };
  const rows = cats.map(cat => {
    const input = el('input', { type: 'checkbox', checked: !cat.optional, onchange: update, 'aria-label': 'Limpar ' + cat.title });
    boxes.push({ input, cat });
    const body = el('div', {});
    const details = el('details', {
      className: 'files',
      ontoggle: async () => {
        if (!details.open || body.childElementCount) return;
        try {
          const d = await api('GET', 'junk?cat=' + cat.key);
          body.replaceChildren(paths(d.files, d.count - d.files.length));
        } catch (e) { fail(e); }
      }
    }, el('summary', { textContent: 'Ver ' + plural(cat.count, 'arquivo', 'arquivos') }), body);
    return el('div', {}, el('label', { className: 'row' }, input, tile(JUNK_ICONS[cat.key] || '\uE74D'),
      el('span', { className: 'text' }, el('b', { textContent: cat.title }), el('small', { className: 'wrap', textContent: cat.note })),
      el('span', { className: 'size', textContent: size(cat.size) })), details);
  });
  update();

  const bin = el('div', { className: 'row' }, tile('\uE74D', true),
    el('span', { className: 'text' }, el('b', { textContent: 'Lixeira do Windows' }),
      el('small', { className: 'wrap', textContent: summary.recycleCount ? 'Tem ' + plural(summary.recycleCount, 'item', 'itens') + '. Esvaziar não tem volta.' : 'Está vazia.' })),
    el('span', { className: 'size', textContent: size(summary.recycleSize) }),
    el('button', { className: 'button', textContent: 'Esvaziar', disabled: !summary.recycleCount, onclick: () => emptyBin().catch(fail) }));

  view.replaceChildren(...[
    doneHead('junk', cats.length ? go : null) || (cats.length
      ? head('Limpar lixo', 'Temporários e caches. Seus documentos, fotos e downloads não entram nesta lista.', go)
      : head('Nada para limpar', 'O lixo seguro já saiu.')),
    cats.length ? list(rows) : empty('\uE73E', 'Tudo limpo', 'Para liberar mais, veja Arquivos grandes ou Jogos e programas.'),
    section('O que você já jogou fora'), list(bin)]);
}

// Cabeçalho de "pronto", logo depois de uma limpeza feita nesta tela.
function doneHead(where, action) {
  const r = lastClean;
  if (!r || r.tab !== where) return null;
  return head('Pronto, ' + size(r.freed) + ' liberados', plural(r.deleted, 'arquivo apagado', 'arquivos apagados') + '.' +
    (r.skipped ? ' ' + plural(r.skipped, 'ficou porque estava', 'ficaram porque estavam') + ' em uso.' : '') +
    (r.kept ? ' ' + plural(r.kept, 'projeto ficou porque voltou', 'projetos ficaram porque voltaram') + ' a ser usado.' : ''), action);
}

async function clean(cats) {
  const total = sum(cats, c => c.size);
  const lists = await Promise.all(cats.map(c => api('GET', 'junk?cat=' + c.key)));
  const ok = await ask('Limpar ' + size(total) + '?', 'Limpar ' + size(total),
    el('p', { textContent: 'Estes arquivos são apagados de vez, sem passar pela Lixeira. O que estiver em uso fica.' }),
    ...cats.map((c, i) => el('details', {}, el('summary', { textContent: c.title + ', ' + size(c.size) }), paths(lists[i].files, lists[i].count - lists[i].files.length))));
  if (ok) await work('junk', total, 'clean', { cats: cats.map(c => c.key) });
}

// Roda uma limpeza mostrando o andamento, sem prender as outras telas.
async function work(where, total, path, body) {
  cleaning = { done: 0, total, tab: where };
  $('rescan').disabled = true;
  let running = true;
  amounts();
  show(where);
  const request = api('POST', path, body).finally(() => { running = false; });
  (async () => {
    while (running) {
      await wait(300);
      const s = await api('GET', 'status');
      if (!running || !cleaning) break;
      cleaning.done = Math.min(total, s.cleanDone);
      if (cleaning.ring) cleaning.ring.set(cleaning.done / Math.max(1, total), size(cleaning.done) + ' de ' + size(total));
      amounts();
    }
  })().catch(() => {});
  try {
    const r = await request;
    if (r.error) throw new Error(r.error);
    lastClean = { ...r, tab: where };
    if (tab !== where) toast('Limpeza pronta: ' + size(r.freed) + ' liberados.');
  } finally {
    cleaning = null;
    await refresh();
  }
}

async function emptyBin() {
  const ok = await ask('Esvaziar a Lixeira?', 'Esvaziar a Lixeira',
    el('p', { textContent: plural(summary.recycleCount, 'item some', 'itens somem') + ' para sempre, inclusive o que você jogou fora antes de usar este programa.' }));
  if (!ok) return;
  const r = await api('POST', 'empty-bin');
  toast(r.error || 'Lixeira esvaziada: ' + size(r.freed) + ' liberados.');
  await refresh();
}

// ---------- marcar e mandar para a Lixeira ----------

function showSelection() {
  // Só nas telas em que dá para marcar arquivos.
  $('selection').hidden = selected.size === 0 || !['explore', 'files', 'dups'].includes(tab);
  $('selected-text').textContent = plural(selected.size, 'item marcado', 'itens marcados') + ', ' + size(sum([...selected.values()], i => i.size));
}

async function recycle() {
  const all = [...selected.values()];
  // O que já está dentro de uma pasta marcada sai junto com ela.
  const items = all.filter(i => !all.some(o => o.dir && o !== i && i.path.toLowerCase().startsWith(o.path.toLowerCase() + '\\')));
  const ok = await ask('Mandar ' + plural(items.length, 'item', 'itens') + ' para a Lixeira?', 'Mandar para a Lixeira',
    el('p', { textContent: 'Dá para recuperar pela Lixeira. O espaço só volta quando ela for esvaziada.' }),
    items.some(i => i.cloud) && el('p', { className: 'alert', textContent: 'Há arquivos do OneDrive: eles também saem da nuvem.' }),
    paths(items, 0));
  if (!ok) return;
  $('recycle').disabled = true;
  try {
    const r = await api('POST', 'recycle', { ids: items.map(i => i.id) });
    if (r.error) throw new Error(r.error);
    selected.clear();
    toast(plural(r.done, 'item foi', 'itens foram') + ' para a Lixeira (' + size(r.freed) + ').' +
      (r.failed.length ? ' ' + plural(r.failed.length, 'ficou', 'ficaram') + ' no lugar: em uso, alterado, protegido ou última cópia.' : ''));
    dups = await api('GET', 'duplicates');
    await refresh();
  } finally { $('recycle').disabled = false; }
}

// Linha de pasta ou arquivo. "opts": note, glyph, color (bolinha do anel), open (ação ao clicar).
function line(r, opts) {
  const pick = r.seal === 'decide' && !r.locked;
  const info = friendly(r);
  const name = opts.plainName ? r.name : info.name;
  const row = el('div', { className: 'row' + (opts.open ? ' opens' : '') + (selected.has(r.id) ? ' picked' : ''), title: r.path || '' });
  const left = pick ? el('input', {
    type: 'checkbox', checked: selected.has(r.id), 'aria-label': 'Marcar ' + name,
    onchange: e => { e.target.checked ? selected.set(r.id, r) : selected.delete(r.id); row.classList.toggle('picked', e.target.checked); showSelection(); }
  }) : r.seal === 'naomexer' ? el('span', { title: 'Protegido: não dá para apagar por aqui' }, icon('\uE72E')) : null;
  const jump = r.seal === 'seguro' ? ['Pode limpar', 'junk'] : r.seal === 'desinstalar' ? ['Desinstalar', 'programs'] : null;
  row.append(...[
    opts.color && el('span', { className: 'dot k' + opts.color }),
    el('span', { className: 'slot' }, left),
    opts.glyph && tile(opts.glyph),
    el('span', { className: 'text' },
      opts.open ? el('button', { className: 'name', onclick: opts.open }, el('b', { textContent: name })) : el('b', { textContent: name }),
      el('small', { textContent: opts.note !== undefined ? opts.note : (r.denied ? 'O Windows não deixa ver.' : info.note || r.path) })),
    jump && el('button', { className: 'text-button', textContent: jump[0], onclick: () => show(jump[1]) }),
    el('span', { className: 'size', textContent: size(r.size) }),
    r.id && el('button', { className: 'icon-button', title: 'Mostrar no Explorador de Arquivos', 'aria-label': 'Mostrar ' + name + ' no Explorador de Arquivos', onclick: () => api('POST', 'reveal', { id: r.id }).catch(fail) }, icon('\uE8A7'))
  ].filter(Boolean));
  // A linha inteira abre a pasta, menos os controles dentro dela.
  if (opts.open) row.addEventListener('click', e => { if (!e.target.closest('button, input')) opts.open(); });
  if (opts.open) row.style.cursor = 'pointer';
  return row;
}
function cut(rows, again) {
  const extra = rows.length - TOP;
  if (expanded || extra <= 0) return { rows, more: null };
  return { rows: rows.slice(0, TOP), more: el('div', { className: 'more' }, el('button', { className: 'text-button', textContent: 'Mostrar mais ' + extra, onclick: () => { expanded = true; again(); } })) };
}

// ---------- explorar pastas ----------

function explore(id) {
  folder = id;
  expanded = false;
  $('view').scrollTop = 0;
  return show('explore', true);
}

async function exploreView(view) {
  let rows, total, trail = [];
  if (folder === 'home') {
    // Arquivos soltos na raiz do disco, como a memória virtual do Windows.
    const loose = summary.bigFiles.filter(f => /^[A-Z]:\\[^\\]+$/i.test(f.path));
    rows = [...summary.villains, ...loose];
    total = summary.used;
  } else {
    const asked = folder;
    const data = await api('GET', 'tree?id=' + folder);
    if (tab !== 'explore' || folder !== asked) return; // a pessoa já foi para outro lugar
    if (data.error) { folder = 'home'; return exploreView(view); }
    rows = data.children;
    total = data.size;
    let path = '';
    trail = data.trail.map(t => { path = path ? path + '\\' + t.name : t.name; return { node: t.node, ...friendly({ name: t.name, path }) }; }).slice(1);
  }
  rows = rows.filter(r => r.size > 0).sort((a, b) => b.size - a.size);

  const slices = rows.slice(0, 5).map((r, i) => ({ key: String(r.id), color: i + 1, name: friendly(r).name, size: r.size, go: r.open ? () => explore(r.node) : null }));
  const rest = Math.max(0, total - sum(slices, x => x.size));
  if (rest > 0) slices.push({ key: 'resto', color: 7, name: 'Todo o resto', size: rest });
  const here = trail[trail.length - 1];
  const circle = ring(slices, Math.max(1, total), size(total), here ? 'nesta pasta' : 'em uso');
  const shown = cut(rows, () => exploreView(view));
  const lines = shown.rows.map((r, i) => link(line(r, { color: i < 5 ? i + 1 : 7, open: r.open ? () => explore(r.node) : null }), i < 5 ? String(r.id) : 'resto', () => circle));

  view.replaceChildren(...[
    trail.length ? el('div', { className: 'crumbs' }, el('button', { className: 'text-button', textContent: 'Maiores pastas', onclick: () => explore('home') }),
      trail.slice(0, -1).map(t => [icon('\uE76C'), el('button', { className: 'text-button', textContent: t.name, onclick: () => explore(t.node) })])) : null,
    here ? head(here.name, here.note) : head('Explorar pastas', 'As pastas que mais ocupam espaço. Clique em uma para ver o que tem dentro.'),
    rows.length ? el('div', { className: 'panel split tall' }, circle, el('div', { className: 'rows' }, lines, shown.more))
      : empty('\uE8B7', 'Nada grande aqui', 'Só há arquivos pequenos nesta pasta, ou o Windows não deixa ver.')].filter(Boolean));
}

// ---------- arquivos grandes ----------

const typeOf = f => FILE_TYPES.find(t => t[0].test(f.name)) || [null, 'Arquivo', '\uE8A5'];
function where(f) {
  const parts = f.path.split('\\');
  const path = parts.slice(0, -1).join('\\');
  return friendly({ name: parts[parts.length - 2], path }).name;
}

function filesView(view) {
  const yours = mine();
  const files = (allFiles ? [...summary.bigFiles] : yours).sort((a, b) => b.size - a.size);
  const shown = cut(files, () => filesView(view));
  view.replaceChildren(...[
    head('Arquivos grandes', yours.length ? 'Você tem ' + plural(yours.length, 'arquivo', 'arquivos') + ' com mais de 100 MB. Marque os que não quer mais.' : 'Você não tem arquivos com mais de 100 MB.',
      button(allFiles ? 'Mostrar só os meus' : 'Incluir jogos e sistema', () => { allFiles = !allFiles; expanded = false; filesView(view); })),
    files.length ? list([shown.rows.map(f => line(f, { plainName: true, glyph: typeOf(f)[2], note: typeOf(f)[1] + ' em ' + where(f) + ', de ' + f.modified })), shown.more])
      : empty('\uE73E', 'Nada para rever', 'Seus arquivos são todos menores que 100 MB.')]);
}

// ---------- duplicados ----------

// Qual cópia fica: de preferência fora de Downloads e com o nome mais curto.
function keeper(files) {
  const score = f => (/\\Downloads\\/i.test(f.path) ? 10000 : 0) + (/\(\d+\)|c[oó]pia|copy/i.test(f.name) ? 5000 : 0) + f.path.length;
  return [...files].sort((a, b) => score(a) - score(b))[0];
}

function dupsView(view) {
  if (!dups.searched) {
    view.replaceChildren(head('Duplicados', 'Procurando arquivos repetidos nas suas pastas. Pode usar as outras telas enquanto isso.'),
      el('div', { className: 'panel empty' }, icon('\uE721'), el('h2', { textContent: 'Comparando arquivos' }), el('p', { className: 'current', style: { margin: '6px auto 0' }, textContent: dups.current || '' })));
    return;
  }
  if (!dups.total) {
    view.replaceChildren(head('Duplicados', 'Procurei em Área de Trabalho, Documentos, Downloads, Imagens, Vídeos e Músicas.'),
      empty('\uE73E', 'Nenhuma cópia repetida', 'Não há dois arquivos iguais com mais de 1 MB nessas pastas.'));
    return;
  }
  const extras = dups.groups.flatMap(g => { const keep = keeper(g.files); return g.files.filter(f => f !== keep && f.seal === 'decide'); });
  const top = $('view').scrollTop;
  view.replaceChildren(
    head('Duplicados', plural(dups.total, 'arquivo está', 'arquivos estão') + ' guardado' + (dups.total === 1 ? '' : 's') + ' mais de uma vez. Dá para liberar ' + size(dups.wasted) + ', e uma cópia sempre fica.',
      button('Marcar as cópias extras', () => { for (const f of extras) selected.set(f.id, f); dupsView(view); showSelection(); }, 'primary')),
    ...dups.groups.map(g => el('div', { className: 'panel list group' },
      el('header', {}, plural(g.files.length, 'cópia', 'cópias') + ' de ' + size(g.size)),
      g.files.map(f => line(f, { plainName: true, glyph: typeOf(f)[2], note: f.path.slice(0, f.path.lastIndexOf('\\')) })))));
  $('view').scrollTop = top;
}

// ---------- projetos parados ----------

const ago = days => days >= 730 ? Math.floor(days / 365) + ' anos' : days >= 365 ? '1 ano' : Math.floor(days / 30) + ' meses';

function projectsView(view) {
  if (cleaning && cleaning.tab === 'projects') return progressView(view);
  const boxes = [];
  const go = button('', () => cleanProjects(boxes.filter(b => b.input.checked).map(b => b.p)).catch(fail), 'primary large');
  const update = () => {
    const chosen = boxes.filter(b => b.input.checked);
    for (const b of boxes) b.row.classList.toggle('picked', b.input.checked);
    go.disabled = !chosen.length || !!cleaning;
    go.textContent = chosen.length ? 'Liberar ' + size(sum(chosen, b => b.p.size)) : 'Nada marcado';
    all.textContent = chosen.length === boxes.length ? 'Desmarcar todos' : 'Marcar todos';
  };
  const all = el('button', { className: 'text-button', onclick: () => {
    const on = boxes.some(b => !b.input.checked);
    for (const b of boxes) b.input.checked = on;
    update();
  } });
  const rows = summary.projects.map(p => {
    const input = el('input', { type: 'checkbox', onchange: update, 'aria-label': 'Marcar ' + p.name });
    const row = el('label', { className: 'row', title: p.path }, input, tile('\uE943'),
      el('span', { className: 'text' }, el('b', { textContent: p.name }), el('small', { textContent: 'Sem mudanças há ' + ago(p.days) + '. ' + p.path })),
      el('span', { className: 'size', textContent: size(p.size) }));
    boxes.push({ input, p, row });
    return row;
  });
  update();
  view.replaceChildren(
    doneHead('projects', rows.length ? go : null) || head('Projetos parados', 'Projetos de programação sem mudanças há mais de 60 dias. Saem só as dependências e o que foi compilado; o código fica.', rows.length ? go : null),
    ...(rows.length ? [section(plural(rows.length, 'projeto', 'projetos'), all), list(rows)] : [empty('\uE73E', 'Nenhum projeto parado', 'Quando um projeto ficar 60 dias sem mudanças, ele aparece aqui.')]));
}

async function cleanProjects(chosen) {
  const total = sum(chosen, p => p.size);
  const ok = await ask('Liberar ' + size(total) + '?', 'Liberar ' + size(total),
    el('p', { textContent: 'Estas pastas são apagadas de vez, sem passar pela Lixeira.' + (chosen.some(p => p.restore) ? ' Para voltar a usar um projeto, abra a pasta dele no terminal e rode o comando indicado.' : ' O projeto cria tudo de novo quando você rodar.') }),
    chosen.some(p => p.cloud) && el('p', { className: 'alert', textContent: 'Há projetos no OneDrive: estas pastas também saem da nuvem.' }),
    el('ul', { className: 'paths' }, chosen.map(p => el('li', {}, el('span', { textContent: p.path + ' (' + p.folders.join(' e ') + ')' }), el('span', { textContent: p.restore || 'volta sozinho' })))));
  if (ok) await work('projects', total, 'projects', { paths: chosen.map(p => p.path) });
}

// ---------- jogos e programas ----------

function programsView(view) {
  const all = summary.programs, top = all.length ? all[0].size : 1;
  const rows = (items, glyph, color) => list(items.map(p => el('div', { className: 'row' }, tile(glyph),
    el('span', { className: 'text' }, el('b', { textContent: p.name }),
      el('span', { className: 'meter k' + color }, el('i', { style: { width: Math.max(1, p.size / top * 100) + '%' } }))),
    el('span', { className: 'size', textContent: size(p.size) }),
    el('button', { className: 'button', textContent: 'Desinstalar', 'aria-label': 'Desinstalar ' + p.name, onclick: () => uninstall(p).catch(fail) }))));
  const games = all.filter(p => p.kind !== 'Programa'), apps = all.filter(p => p.kind === 'Programa');
  view.replaceChildren(...[
    head('Jogos e programas', 'Tire o que não usa mais. A Steam ou o Windows faz a desinstalação e confirma com você antes.'),
    games.length && section('Jogos'), games.length && rows(games, '\uE7FC', 1),
    apps.length && section('Programas'), apps.length && rows(apps, '\uE71D', 2),
    !all.length && empty('\uE73E', 'Nada grande instalado', 'Nenhum jogo ou programa passa de 200 MB.')].filter(Boolean));
}

async function uninstall(p) {
  const place = p.steam ? 'a Steam' : 'a tela "Aplicativos instalados" do Windows';
  const ok = await ask('Desinstalar ' + p.name + '?', 'Continuar', el('p', { textContent: 'Vou abrir ' + place + ' para você confirmar por lá. Depois, clique em Varrer de novo aqui.' }));
  if (!ok) return;
  const r = await api('POST', 'uninstall', { id: p.id });
  if (r.error) toast(r.error);
}

// ---------- histórico ----------

function historyView(view) {
  const s = summary;
  const when = iso => new Date(iso).toLocaleString('pt-BR', { dateStyle: 'short', timeStyle: 'short' });
  const entry = (glyph, plain, title, note, value, full) => el('div', { className: 'row', title: full || '' }, tile(glyph, plain),
    el('span', { className: 'text' }, el('b', { textContent: title }), el('small', { textContent: note })), el('span', { className: 'size', textContent: value }));
  view.replaceChildren(
    head('Histórico', s.log.length ? 'Você já limpou ' + size(sum(s.log.filter(l => l.What !== 'Lixeira esvaziada'), l => l.Freed)) + ' com este programa.' : 'Cada limpeza fica registrada aqui.'),
    section('O que você limpou'),
    s.log.length ? list(s.log.map(l => entry('\uE73E', false, l.What, when(l.When) + ', ' + plural(l.Count, 'item', 'itens'), size(l.Freed))))
      : empty('\uE81C', 'Nenhuma limpeza ainda', 'Comece por Limpar lixo.'),
    section('O que mudou de tamanho'),
    s.changes.length ? list(s.changes.map(c => {
      const info = friendly({ name: c.path.split('\\').pop(), path: c.path });
      return entry(c.delta > 0 ? '\uE74A' : '\uE74B', true, info.name, c.path, (c.delta > 0 ? '+' : '−') + size(Math.abs(c.delta)), c.path);
    })) : empty('\uE73E', 'Nada mudou', s.previousScan ? 'Nenhuma pasta grande variou mais de 100 MB desde ' + when(s.previousScan) + '.' : 'Na próxima varredura, mostro o que cresceu.'));
}

// ---------- otimizar ----------

const TWEAK_ICONS = { modojogo: '', captura: '', janela: '', energia: '', mouse: '', prioridade: '', hags: '', transparencia: '', sugestoes: '', animacoes: '', menus: '', widgets: '', edge: '', entrega: '' };
const CHECK_ICONS = { memoria: '', canal: '', quantidade: '', cabo: '', monitor: '', disco: '', driver: '', isolamento: '' };
const OPEN_LABELS = { tela: 'Abrir vídeo', isolamento: 'Ver no Windows', amd: 'Site da AMD', nvidia: 'Site da NVIDIA', intel: 'Site da Intel' };
const MYTHS = [
  ['Desligar o antivírus', 'Nos testes não deu nenhum FPS a mais, e deixa o PC aberto para vírus.'],
  ['Ajustes que prometem baixar o ping', 'Nos testes o ping ficou igual. Ele depende da sua internet e da distância até o servidor.'],
  ['HPET, timer resolution e dynamic tick', 'São os mais vendidos e não mudaram nada quando alguém mediu.'],
  ['Desligar a memória virtual', 'Não dá FPS e faz jogo pesado fechar sozinho.'],
  ['Desligar dezenas de serviços ou usar Windows modificado', 'Nos testes, alguns pacotes assim travaram jogos ou impediram o Windows de ligar.'],
  ['Apagar registros do Windows', 'Não deixa nada mais rápido, e numa telagem parece que você está escondendo algo.']
];

let tune = null;                // última resposta de /api/optimize
let pc = null;                  // última resposta de /api/pc
const chosen = new Map();       // o que a pessoa marcou ou desmarcou
const isOff = t => t.state === 'desligado';
const isChosen = t => isOff(t) && (chosen.has(t.key) ? chosen.get(t.key) : t.recommended || t.reverted);
// O que vale sugerir: some daqui o que a pessoa desmarcou ou desfez.
const advised = () => tune ? tune.tweaks.filter(t => isChosen(t) && (t.recommended || t.reverted)) : [];
const measuring = () => !!(tune && tune.fps && ['esperando', 'medindo'].includes(tune.fps.Stage));

async function loadTune() {
  tune = await api('GET', 'optimize');
  amounts();
}

async function optimizeView(view) {
  if (tune) drawOptimize(view);
  else view.replaceChildren(head('Otimizar o PC', 'Vendo como o seu PC está.'));
  await Promise.all([loadTune(), api('GET', 'pc').then(r => { pc = r; })]);
  if (tab === 'optimize') drawOptimize(view);
  if (measuring()) followFps().catch(fail);
}

function drawOptimize(view) {
  const tweaks = tune.tweaks, ours = tweaks.filter(t => t.state === 'ligado'), back = tweaks.filter(t => t.reverted);
  // O mesmo botão no alto e no fim da lista, para não precisar rolar de volta.
  const [go, goEnd] = [0, 1].map(() => button('', () => turnOn(tweaks.filter(isChosen)).catch(fail), 'primary large'));
  const update = () => {
    const n = tweaks.filter(isChosen).length;
    for (const b of [go, goEnd]) {
      b.disabled = !n;
      b.textContent = n ? 'Ligar ' + plural(n, 'ajuste', 'ajustes') : 'Nada marcado';
    }
  };
  const row = t => {
    const state = isOff(t)
      ? el('input', { type: 'checkbox', checked: isChosen(t), 'aria-label': 'Ligar ' + t.title, onchange: e => { chosen.set(t.key, e.target.checked); update(); amounts(); } })
      : el('span', { className: 'slot on' }, icon(''));
    const extra = t.reverted ? 'O Windows voltou atrás neste.' : isOff(t) && t.admin ? 'O Windows pede permissão.' : t.state === 'ja' ? 'Já estava assim.' : '';
    return el(isOff(t) ? 'label' : 'div', { className: 'row tweak' }, state, tile(TWEAK_ICONS[t.key] || '', !isOff(t)),
      el('span', { className: 'text' }, el('b', { textContent: t.title }), el('small', { className: 'wrap', textContent: t.note }),
        el('small', { className: 'wrap gain', textContent: t.gain + (extra ? ' ' + extra : '') })),
      t.state === 'ligado' && button('Desfazer', () => undo([t]).catch(fail)));
  };
  const group = name => list(tweaks.filter(t => t.group === name).map(row));
  update();

  const left = advised().length;
  const title = back.length ? 'O Windows desfez ' + plural(back.length, 'ajuste', 'ajustes')
    : left ? 'Seu PC tem ' + plural(left, 'ajuste', 'ajustes') + ' a ligar' : tweaks.some(t => t.recommended && isOff(t)) ? 'Otimizar o PC' : 'Seu PC está ajustado';
  const parts = pc && [pc.cpu, pc.integrated ? 'vídeo integrado' : pc.gpu, pc.memory && size(pc.memory), pc.hz && pc.hz + ' Hz'].filter(Boolean).join(', ');

  view.replaceChildren(...[
    head(title, parts ? parts + '.' : 'Cada ajuste pode ser desfeito.', go),
    ...(pc ? limits(pc.checks) : []),
    section('FPS antes e depois', measuring() ? button('Parar', () => stopFps().catch(fail)) : button('Medir em um jogo', () => measure(false).catch(fail))),
    fpsPanel(),
    section('Para jogos'), group('jogos'),
    section('Windows mais leve'), group('windows'),
    el('div', { className: 'after' }, ours.length > 0 && button('Desfazer ' + (ours.length === 1 ? 'o ajuste ligado' : 'os ' + ours.length + ' ligados'), () => undo(ours).catch(fail), 'large'), goEnd),
    section('Abrem junto com o Windows', el('button', { className: 'text-button', textContent: 'Ver no Windows', onclick: () => openPlace('inicio') })), startupList(),
    el('details', { className: 'myths' }, el('summary', { textContent: 'O que vendem por aí e o Limpeza não faz' }),
      el('div', { className: 'panel' }, MYTHS.map(([what, why]) => el('p', {}, el('b', { textContent: what + '. ' }), why))))
  ]);
}

// O que o Windows não resolve sozinho: memória lenta, monitor, driver.
function limits(checks) {
  const bad = checks.filter(c => c.level !== 'ok').sort((a, b) => (a.level === 'info') - (b.level === 'info')), good = checks.filter(c => c.level === 'ok');
  if (!checks.length) return [];
  return [section(bad.some(c => c.level === 'atencao') ? 'O que mais segura o seu PC' : 'As peças do seu PC'), list([
    ...bad.map(c => el('div', { className: 'row' + (c.level === 'atencao' ? ' warn' : '') }, tile(CHECK_ICONS[c.key] || '', c.level === 'info'),
      el('span', { className: 'text' }, el('b', { textContent: c.title }), el('small', { className: 'wrap', textContent: c.text })),
      c.open && button(OPEN_LABELS[c.open], () => openPlace(c.open)))),
    good.length > 0 && el('div', { className: 'row' }, tile('', true),
      el('span', { className: 'text' }, el('b', { textContent: 'O resto está certo' }), el('small', { className: 'wrap', textContent: good.map(c => c.title).join('. ') + '.' })))
  ].filter(Boolean))];
}

async function openPlace(what) {
  try { const r = await api('POST', 'open', { what }); if (r.error) throw new Error(r.error); } catch (e) { fail(e); }
}

async function turnOn(items) {
  const admin = items.filter(t => t.admin).length;
  const ok = await ask('Ligar ' + plural(items.length, 'ajuste', 'ajustes') + '?', 'Ligar ' + plural(items.length, 'ajuste', 'ajustes'),
    el('p', { textContent: 'O Limpeza guarda como cada um estava. Dá para desfazer quando quiser.' }),
    admin > 0 && el('p', { textContent: (admin === 1 ? 'Um deles vale' : count(admin) + ' deles valem') + ' para o computador todo, então o Windows vai pedir permissão.' }),
    el('ul', { className: 'bullets' }, items.map(t => el('li', { textContent: t.title }))));
  if (ok) await switchTweaks({ on: items.map(t => t.key) }, items);
}
const undo = items => switchTweaks({ off: items.map(t => t.key) }, items);

async function switchTweaks(body, items) {
  for (const b of $('view').querySelectorAll('button, input')) b.disabled = true;
  try {
    const r = await api('POST', 'optimize', body);
    if (r.error) throw new Error(r.error);
    const did = body.on ? ['ajuste ligado', 'ajustes ligados'] : ['ajuste desfeito', 'ajustes desfeitos'];
    const names = items.filter(t => r.failed.includes(t.key)).map(t => t.title);
    toast([r.done > 0 && plural(r.done, ...did) + '.', names.length > 0 && 'Sem permissão, não mudei: ' + names.join(', ') + '.', r.restart && 'Reinicie o PC para valer tudo.'].filter(Boolean).join(' '));
    for (const t of items) if (!r.failed.includes(t.key)) body.on ? chosen.delete(t.key) : chosen.set(t.key, false);
  } finally {
    await loadTune();
    if (tab === 'optimize') drawOptimize($('view'));
  }
}

function startupList() {
  const items = tune.startup.filter(i => i.mine || i.on).sort((a, b) => b.on - a.on || b.mine - a.mine || b.memory - a.memory);
  if (!items.length) return empty('', 'Nada abre junto com o Windows', 'O PC liga sem peso extra.');
  return list(items.map(i => {
    const note = [!i.mine ? 'Vale para todos os usuários, então só muda pelo Windows.' : i.on ? 'Abre sozinho.' : 'Só abre quando você quiser.', i.memory >= MB && 'Usa ' + size(i.memory) + ' agora.'].filter(Boolean).join(' ');
    return el(i.mine ? 'label' : 'div', { className: 'row' }, tile('', !i.on),
      el('span', { className: 'text' }, el('b', { textContent: i.name }), el('small', { className: 'wrap', textContent: note })),
      i.mine && el('input', { type: 'checkbox', className: 'switch', checked: i.on, 'aria-label': 'Abrir ' + i.name + ' com o Windows', onchange: e => toggleStartup(i, e.target).catch(fail) }));
  }));
}

async function toggleStartup(item, input) {
  input.disabled = true;
  try {
    const r = await api('POST', 'startup', { id: item.id, on: input.checked });
    if (r.error) throw new Error(r.error);
    toast(item.name + (input.checked ? ' vai abrir com o Windows.' : ' não abre mais com o Windows.'));
  } finally {
    await loadTune();
    if (tab === 'optimize') drawOptimize($('view'));
  }
}

function fpsPanel() {
  const f = tune.fps, all = tune.measures;
  if (measuring())
    return el('div', { className: 'panel fps' }, el('h2', { id: 'fps-now', textContent: fpsNow(f) }), el('p', { textContent: 'Jogue normalmente e não troque de janela. O resultado aparece aqui.' }));
  const error = f && f.Stage === 'erro' && el('p', { className: 'alert', textContent: f.Error });
  if (!all.length)
    return el('div', { className: 'panel fps' }, error, el('p', { textContent: 'Meça um jogo agora, ligue os ajustes e meça de novo. Assim você vê o que mudou no seu PC, e não em um vídeo.' }));

  const now = all[all.length - 1];
  const before = all.filter(m => m !== now && m.Game === now.Game && m.Tweaks !== now.Tweaks).pop();
  const fps = v => v.toLocaleString('pt-BR', { maximumFractionDigits: 0 });
  const change = (a, b) => { const p = Math.round((b / a - 1) * 100); return (p > 0 ? '+' : p < 0 ? '−' : '') + Math.abs(p) + '%'; };
  const line = (m, name) => el('tr', {}, el('th', { scope: 'row' }, name, el('small', { textContent: (m.Tweaks ? plural(m.Tweaks, 'ajuste ligado', 'ajustes ligados') : 'Nenhum ajuste ligado') + ', ' + new Date(m.When).toLocaleDateString('pt-BR') })),
    el('td', { textContent: fps(m.Average) }), el('td', { textContent: fps(m.Low1) }));
  const small = before && Math.abs(now.Average / before.Average - 1) <= .03 && Math.abs(now.Low1 / before.Low1 - 1) <= .03;
  return el('div', { className: 'panel fps' }, error, el('h2', { textContent: now.Game }),
    el('table', {}, el('thead', {}, el('tr', {}, el('td', {}), el('th', { scope: 'col', textContent: 'FPS médio' }), el('th', { scope: 'col', textContent: 'Nas piores quedas' }))),
      el('tbody', {}, before && line(before, 'Antes'), line(now, 'Agora'),
        before && el('tr', { className: 'change' }, el('th', { scope: 'row', textContent: 'Diferença' }), el('td', { textContent: change(before.Average, now.Average) }), el('td', { textContent: change(before.Low1, now.Low1) })))),
    el('p', { textContent: !before ? 'Agora mude os ajustes e meça de novo, no mesmo lugar do jogo.'
      : small ? 'Até 3% é a variação normal entre duas partidas. Na prática, ficou igual.' : 'Para ter certeza, meça de novo no mesmo lugar do jogo.' }));
}

const fpsNow = f => f.Stage === 'medindo' ? 'Medindo ' + f.Game + ', faltam ' + plural(f.Left, 'segundo', 'segundos') : 'Esperando você abrir o jogo';

async function measure(admin) {
  const ok = admin
    ? await ask('Medir com permissão?', 'Continuar', el('p', { textContent: 'Neste PC, o Windows só deixa contar os quadros com permissão de administrador. Ela vale só para esta medição.' }))
    : await ask('Medir o FPS de um jogo', 'Começar', el('p', { textContent: 'Depois de começar, você tem 2 minutos para ir ao jogo. Jogue 1 minuto sem trocar de janela.' }),
      el('p', { textContent: 'Para comparar, use sempre o mesmo lugar do jogo. O Limpeza só conta os quadros que o Windows recebe e não entra no jogo. Funciona com jogos em DirectX.' }));
  if (!ok) return;
  const r = await api('POST', 'fps', { admin });
  if (r.error) throw new Error(r.error);
  await followFps();
}

async function stopFps() {
  await api('POST', 'fps-stop');
  tune.fps = null;
  drawOptimize($('view'));
}

let followingFps = false;
async function followFps() {
  if (followingFps) return;
  followingFps = true;
  try {
    for (;;) {
      const r = await api('GET', 'fps');
      const was = measuring();
      tune.fps = r.fps;
      tune.measures = r.measures;
      const title = $('fps-now');
      if (measuring() && title) title.textContent = fpsNow(r.fps);
      else if (tab === 'optimize' && (measuring() || was)) drawOptimize($('view'));
      if (!measuring()) break;
      await wait(1000);
    }
  } finally { followingFps = false; }
  const f = tune.fps;
  if (f && f.Denied) await measure(true);
  else if (f && f.Stage === 'pronto' && tab !== 'optimize') toast('Medição pronta: ' + Math.round(f.Average) + ' FPS em ' + f.Game + '.');
}

// ---------- navegação ----------

const VIEWS = { home: homeView, junk: junkView, optimize: optimizeView, files: filesView, dups: dupsView, projects: projectsView, programs: programsView, explore: exploreView, history: historyView };

async function show(name, keep) {
  const changed = tab !== name;
  if (changed && !keep) { expanded = false; $('view').scrollTop = 0; }
  if (changed && lastClean && tab === lastClean.tab) lastClean = null;
  tab = name;
  for (const b of $('tabs').children) b.dataset.tab === name ? b.setAttribute('aria-current', 'page') : b.removeAttribute('aria-current');
  amounts();
  showSelection();
  const waiting = scanningNow && name !== 'optimize';
  $('scanning').hidden = !waiting;
  $('view').hidden = waiting;
  if (waiting) return;
  try { await VIEWS[name]($('view')); } catch (e) { fail(e); }
}

function setTheme(theme) {
  document.documentElement.dataset.theme = theme;
  $('theme').querySelector('.label').textContent = theme === 'escuro' ? 'Tema claro' : 'Tema escuro';
}

$('tabs').addEventListener('click', e => {
  const b = e.target.closest('[data-tab]');
  if (!b) return;
  if (b.dataset.tab === 'explore') folder = 'home';
  show(b.dataset.tab);
});
$('theme').onclick = () => {
  const theme = document.documentElement.dataset.theme === 'escuro' ? 'claro' : 'escuro';
  setTheme(theme);
  api('POST', 'theme', { theme }).catch(fail);
};
const rescan = async () => { try { await api('POST', 'scan'); tab = 'home'; await watch(); } catch (e) { fail(e); } };
$('rescan').onclick = rescan;
$('scan-retry').onclick = rescan;
$('recycle').onclick = () => recycle().catch(fail);
$('unselect').onclick = () => { selected.clear(); show(tab); };
window.addEventListener('unhandledrejection', e => fail(e.reason));

// Mantém o programa aberto enquanto a janela existir.
setInterval(() => api('POST', 'ping').catch(() => {}), 2000);
window.addEventListener('pagehide', () => fetch('/api/bye', { method: 'POST', headers: { 'X-Token': token }, keepalive: true }));

watch().catch(e => { setTheme('claro'); fail(e); });
