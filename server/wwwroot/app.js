'use strict';
const ROLES = ['مدير النظام', 'مشرف التسجيل', 'أسطى الماكينة', 'مهندس الإنتاج', 'التكاليف', 'رئيس المرتبات', 'مدير الموارد البشرية', 'المراجعة الداخلية'];
const SHIFTS = ['الأولى', 'الثانية', 'الثالثة'];
const ACTIONS = { created: 'إنشاء', edited: 'تعديل', voided: 'إلغاء', approved: 'اعتماد', returned: 'إرجاع', proposed: 'طلب تعديل', 'proposal-accepted': 'قبول التعديل', 'proposal-rejected': 'رفض التعديل', paid: 'صرف', distributed: 'إثبات توزيع', imported: 'استيراد', 'user-saved': 'حفظ مستخدم', 'prices-changed': 'تغيير الأسعار', 'password-changed': 'تغيير كلمة المرور', 'admin-created': 'إنشاء المدير' };
const $ = id => document.getElementById(id);
let me = null, catalog = { departments: [], machines: [] }, entries = [], page = 'dashboard', editing = null;

// DOM builder: text is always inserted as text nodes, never as HTML.
function el(tag, props = {}, ...kids) {
  const node = document.createElement(tag);
  for (const [k, v] of Object.entries(props)) {
    if (k.startsWith('on')) node.addEventListener(k.slice(2), v);
    else if (k === 'class') node.className = v;
    else if (k in node) node[k] = v;
    else node.setAttribute(k, v);
  }
  node.append(...kids.flat().filter(x => x !== null && x !== undefined && x !== false));
  return node;
}
const money = n => Number(n).toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
const iso = d => d.toLocaleDateString('en-CA');
const today = () => iso(new Date());
function weekStart(value) { // weeks run Wednesday..Tuesday, paid on Thursday
  const d = new Date(value + 'T12:00:00');
  d.setDate(d.getDate() - ((d.getDay() - 3 + 7) % 7));
  return iso(d);
}
const addDays = (value, n) => { const d = new Date(value + 'T12:00:00'); d.setDate(d.getDate() + n); return iso(d); };
const mach = id => catalog.machines.find(m => m.id === id);
const deptOf = id => catalog.departments.find(d => d.id === mach(id)?.department);
const mname = id => mach(id) ? `${deptOf(id)?.name ?? ''} — ${mach(id).name}` : 'ماكينة ' + id;
const unit = id => deptOf(id)?.unit ?? 'جوز';
const visible = m => !me.machines.length || me.machines.includes(m.id);
const usable = m => m.active && catalog.departments.find(d => d.id === m.department)?.active;
// Machines the user can record on, and machines to show in reports (also stopped ones that have entries).
const myMachines = () => catalog.machines.filter(m => visible(m) && usable(m)).map(m => m.id);
const seenMachines = () => catalog.machines.filter(m => visible(m) && (usable(m) || entries.some(e => e.machine === m.id))).map(m => m.id);
function machineSelect(ids, value, all) {
  const s = el('select');
  if (all) s.append(el('option', { value: 0 }, all));
  for (const d of catalog.departments) {
    const group = ids.filter(id => mach(id)?.department === d.id);
    if (group.length) s.append(el('optgroup', { label: d.name }, group.map(id => el('option', { value: id }, mach(id).name))));
  }
  if (value !== undefined) s.value = value;
  return s;
}
const sum = (list, f) => list.reduce((s, x) => s + f(x), 0);
const live = () => entries.filter(e => !e.void);

function toast(message, bad) {
  const t = $('toast'); t.textContent = message; t.className = bad ? 'bad' : '';
  clearTimeout(toast.timer); toast.timer = setTimeout(() => { t.textContent = ''; }, 5000);
}
async function api(path, body) {
  const r = await fetch('/api/' + path, body === undefined ? {} : { method: 'POST', headers: { 'Content-Type': 'application/json', 'X-App': '1' }, body: JSON.stringify(body) });
  if (r.status === 401 && path !== 'login') { me = null; render(); throw Error('انتهت الجلسة، سجل الدخول'); }
  const text = await r.text();
  let data = null; try { data = text ? JSON.parse(text) : null; } catch { }
  if (!r.ok) throw Error(data?.error || (r.status === 429 ? 'محاولات كثيرة، انتظر قليلاً' : 'تعذر تنفيذ العملية (' + r.status + ')'));
  return data;
}
async function run(fn, done) {
  try { await fn(); if (done) toast(done); } catch (e) { toast(e.message, true); }
}
const button = (title, fn, cls = '') => el('button', { type: 'button', class: cls, onclick: e => { const b = e.currentTarget; b.disabled = true; run(fn).finally(() => { b.disabled = false; }); } }, title);
const field = (label, input) => el('label', {}, label, input);
const select = (options, value) => { const s = el('select', {}, options.map(([v, t]) => el('option', { value: v }, t))); if (value !== undefined) s.value = value; return s; };
const table = (heads, rows) => el('div', { class: 'scroll' }, el('table', {}, el('thead', {}, el('tr', {}, heads.map(h => el('th', {}, h)))), el('tbody', {}, rows.map(r => el('tr', {}, r.map(c => el('td', {}, c)))))));
const readFile = file => new Promise((ok, bad) => { const r = new FileReader(); r.onload = () => ok({ name: file.name, data: r.result.split(',')[1] }); r.onerror = () => bad(Error('تعذر قراءة الملف')); r.readAsDataURL(file); });

// Modal form: resolves to true on confirm, false on cancel.
function ask(title, ...content) {
  const d = $('dialog');
  return new Promise(resolve => {
    const form = el('form', { method: 'dialog' }, el('h2', {}, title), content, el('div', { class: 'row' }, el('button', { value: 'ok' }, 'تأكيد'), el('button', { value: 'no', class: 'alt', formNoValidate: true }, 'رجوع')));
    d.replaceChildren(form); d.returnValue = 'no';
    d.onclose = () => resolve(d.returnValue === 'ok'); d.showModal();
  });
}
async function askReason(title, required = true) {
  const t = el('textarea', { rows: 3, required, maxLength: 500 });
  return await ask(title, field(required ? 'السبب' : 'ملاحظة (اختياري)', t)) ? t.value : null;
}

async function reload() { [entries, catalog] = await Promise.all([api('entries'), api('catalog')]); render(); }
const act = (path, body, message) => run(async () => { await api(path, body); await reload(); }, message);

function render() {
  $('who').replaceChildren(); $('nav').hidden = !me;
  if (!me) { $('nav').replaceChildren(); $('main').replaceChildren(loginView()); return; }
  $('who').append(me.name + ' — ' + ROLES[me.role] + ' ', button('خروج', async () => { await api('logout', {}); me = null; entries = []; render(); }, 'alt'));
  const pages = [['dashboard', 'لوحة المتابعة', dashboard], (me.role === 1 || me.role === 0) && ['entry', editing ? 'تعديل كشف' : 'تسجيل الإنتاج', entryForm], ['list', 'الكشوف والاعتمادات', listView], ['week', 'متابعة الأسبوع', weekView], ['reports', 'التقارير', reports], me.role === 0 && ['admin', 'الإدارة', admin], (me.role === 0 || me.role === 7) && ['audit', 'سجل المراجعة', auditView], ['account', 'حسابي', account]].filter(Boolean);
  if (!pages.some(p => p[0] === page)) page = 'dashboard';
  $('nav').replaceChildren(...pages.map(([id, title]) => el('button', { class: id === page ? 'on' : '', onclick: () => go(id) }, title)));
  const current = pages.find(p => p[0] === page)[2]();
  $('main').replaceChildren(...[current].flat());
}
function go(id) { if (id !== 'entry') editing = null; page = id; render(); }

function loginView() {
  const u = el('input', { autocomplete: 'username', required: true }), p = el('input', { type: 'password', autocomplete: 'current-password', required: true });
  return el('section', {}, el('h2', {}, 'تسجيل الدخول'), el('form', { class: 'row', onsubmit: ev => { ev.preventDefault(); run(async () => { me = await api('login', { name: u.value, password: p.value }); page = 'dashboard'; await reload(); }); } }, field('اسم المستخدم', u), field('كلمة المرور', p), el('button', {}, 'دخول')));
}

const needsMe = e => !e.void && (e.stage === me.role || (me.role === 5 && e.stage === 8 && e.payout !== 'distributed'));

function dashboard() {
  const from = weekStart(today()), week = live().filter(e => e.date >= from && e.date <= addDays(from, 6));
  const stat = (title, value, target) => el('section', { class: 'stat', onclick: () => go(target) }, title, el('b', {}, value));
  const max = Math.max(1, ...seenMachines().map(m => sum(week.filter(e => e.machine === m), e => e.value)));
  return [
    el('div', { class: 'grid' }, stat('قيمة إنتاج الأسبوع (جنيه)', money(sum(week, e => e.value)), 'week'), stat('الكمية المقبولة هذا الأسبوع', sum(week, e => e.produced - e.rejected).toLocaleString('en-US'), 'week'), stat('بانتظار الاعتماد', live().filter(e => e.stage < 8).length, 'list'), stat('مطلوب منك', entries.filter(needsMe).length, 'list')),
    el('section', {}, el('h2', {}, 'قيمة إنتاج الأسبوع حسب الماكينة'), seenMachines().map(m => { const v = sum(week.filter(e => e.machine === m), e => e.value); const fill = el('i'); fill.style.width = (v * 100 / max) + '%'; return el('div', {}, `${mname(m)} — ${money(v)}`, el('div', { class: 'bar' }, fill)); })),
    el('section', {}, el('h2', {}, 'أحدث الكشوف'), table(['الماكينة', 'التاريخ', 'المنتج', 'القيمة', 'المرحلة'], live().slice(0, 10).map(e => [mname(e.machine), e.date, e.product, money(e.value), e.stageName])))
  ];
}

function entryForm() {
  const e = editing;
  const machine = machineSelect(myMachines(), e?.machine);
  const pLabel = el('span'), rLabel = el('span');
  const unitLabels = () => { const u = unit(+machine.value); pLabel.textContent = `الإنتاج المقبول (${u})`; rLabel.textContent = `الإنتاج الهالك (${u})`; };
  machine.addEventListener('change', unitLabels); unitLabels();
  const date = el('input', { type: 'date', required: true, max: today(), value: e?.date ?? today() });
  const shift = select(SHIFTS.map(s => [s, s]), e?.shift);
  const product = el('input', { required: true, maxLength: 100, value: e?.product ?? '' });
  const kind = el('input', { required: true, maxLength: 100, value: e?.kind ?? '' });
  const produced = el('input', { type: 'number', min: 0, step: 1, required: true, value: e ? e.produced - e.rejected : '' }); // accepted
  const rejected = el('input', { type: 'number', min: 0, step: 1, required: true, value: e?.rejected ?? 0 });
  const notes = el('input', { maxLength: 1000, value: e?.notes ?? '' });
  const workers = el('div');
  const total = el('b');
  const count = () => { total.textContent = 'مجموع النسب: ' + sum([...workers.children], r => Number(r.children[1].value)) + '%'; };
  const addWorker = (w = {}) => {
    const row = el('div', { class: 'row' }, el('input', { placeholder: 'اسم العامل', required: true, value: w.name ?? '' }), el('input', { type: 'number', placeholder: 'النسبة %', min: 0.01, max: 100, step: 0.01, required: true, value: w.percent ?? '', oninput: count }));
    row.append(el('button', { type: 'button', class: 'alt', onclick: () => { row.remove(); count(); } }, 'حذف'));
    workers.append(row); count();
  };
  (e?.workers ?? e?.shares ?? [{}]).forEach(addWorker);
  return el('section', {}, el('h2', {}, e ? 'تعديل كشف' : 'تسجيل كشف إنتاج يومي'), el('form', { onsubmit: ev => {
    ev.preventDefault();
    const body = { machine: +machine.value, date: date.value, shift: shift.value, product: product.value, kind: kind.value, produced: +produced.value + +rejected.value, rejected: +rejected.value, notes: notes.value, workers: [...workers.children].map(r => ({ name: r.children[0].value, percent: +r.children[1].value })) };
    run(async () => { await api(e ? `entries/${e.id}/edit` : 'entries', body); editing = null; page = 'list'; await reload(); }, 'تم الحفظ. اعتمد الكشف من قائمة الكشوف لإرساله.');
  } }, el('div', { class: 'grid' }, field('الماكينة', machine), field('التاريخ', date), field('الوردية', shift), field('اسم الموديل', product), field('النوع', kind), field(pLabel, produced), field(rLabel, rejected), field('ملاحظات', notes)), el('h2', {}, 'العاملون ونسبهم'), workers, el('div', { class: 'row' }, el('button', { type: 'button', class: 'alt', onclick: () => addWorker() }, 'إضافة عامل'), total), el('button', {}, 'حفظ الكشف')));
}

function entryCard(e) {
  const actions = el('div', { class: 'row' });
  const add = (title, fn, cls) => actions.append(button(title, fn, cls));
  const url = 'entries/' + e.id;
  if (!e.void) {
    if (e.stage === me.role) add(me.role === 1 ? 'إرسال للاعتماد' : 'اعتماد', async () => { if (await ask('تأكيد الاعتماد', el('p', {}, `${e.product} — ${mname(e.machine)} — ${money(e.value)} جنيه`))) await act(`${url}/approve/${e.stage}`, {}, 'تم الاعتماد'); });
    if ((me.role === 1 || me.role === 0) && e.stage === 1) {
      add('تعديل', async () => { editing = e; page = 'entry'; render(); }, 'alt');
      add('إلغاء الكشف', async () => { const r = await askReason('إلغاء الكشف'); if (r !== null) await act(`${url}/void`, { reason: r }, 'تم الإلغاء'); }, 'danger');
    }
    if (e.stage === me.role && me.role > 1) add('إرجاع للتسجيل', async () => { const r = await askReason('إرجاع الكشف للتسجيل'); if (r !== null) await act(`${url}/return`, { reason: r }, 'تم الإرجاع'); }, 'alt');
    if ((me.role === 3 || me.role === 4) && e.stage === me.role && !e.pending) add('طلب تعديل الكميات', async () => {
      const p = el('input', { type: 'number', min: 0, step: 1, required: true, value: e.produced - e.rejected }), r = el('input', { type: 'number', min: 0, step: 1, required: true, value: e.rejected });
      const reason = el('textarea', { required: true, maxLength: 1000 }), file = el('input', { type: 'file', accept: '.pdf,.jpg,.jpeg,.png' });
      if (!await ask('طلب تعديل', field(`الإنتاج المقبول (${unit(e.machine)})`, p), field(`الإنتاج الهالك (${unit(e.machine)})`, r), field('السبب', reason), field('مذكرة مرفقة (اختياري)', file))) return;
      await act(`${url}/proposal`, { produced: +p.value + +r.value, rejected: +r.value, reason: reason.value, attachment: file.files[0] ? await readFile(file.files[0]) : null }, 'تم تسجيل الطلب');
    }, 'alt');
    if (me.role === 4 && e.stage === 4 && e.pending) for (const accept of [true, false]) add(accept ? 'قبول التعديل' : 'رفض التعديل', async () => { const r = await askReason(accept ? 'قبول التعديل' : 'رفض التعديل', !accept); if (r !== null) await act(`${url}/proposal/${e.pending.id}/decision`, { accept, reason: r }, 'تم تسجيل القرار'); }, accept ? '' : 'danger');
    if (me.role === 5 && e.payout === 'paid') add('إثبات التوزيع', async () => {
      const file = el('input', { type: 'file', required: true, accept: '.pdf,.jpg,.jpeg,.png' });
      if (await ask('إرفاق كشف التوزيع الموقع', el('p', {}, 'لا تؤكد إلا بعد مراجعة توقيعات استلام العاملين.'), field('الكشف الموقع', file))) await act(`${url}/distribution`, await readFile(file.files[0]), 'تم إثبات التوزيع');
    });
  }
  if (!e.void) add('طباعة كشف للتوقيع اليدوي', async () => printSheet(e), 'alt');
  add('طباعة الإقرار', async () => printReceipt([e], `${mname(e.machine)} — ${e.date} — ${e.product}`), 'alt');
  add('السجل', async () => { const h = await api(url + '/history'); await ask('سجل الكشف', table(['الوقت', 'المستخدم', 'الإجراء', 'التفاصيل'], h.map(a => [new Date(a.utc).toLocaleString('ar-EG'), a.actor, ACTIONS[a.action] ?? a.action, a.detail]))); }, 'alt');

  const files = [...e.changes.filter(c => c.attachmentId).map(c => [c.attachmentId, 'مذكرة التعديل']), e.proofId && [e.proofId, 'كشف التوزيع الموقع']].filter(Boolean);
  return el('div', { class: 'card' + (needsMe(e) ? ' mine' : '') + (e.void ? ' void' : '') },
    el('b', {}, `${mname(e.machine)} | ${e.date} | وردية ${e.shift} | ${e.product} — ${e.kind}`), ' ', el('span', { class: 'tag' }, e.stageName), e.emergency && el('span', { class: 'tag' }, 'إدخال طارئ بواسطة المدير'), e.payout && el('span', { class: 'tag' }, e.payout === 'paid' ? 'صرف للأسطى — بانتظار التوزيع' : 'تم التوزيع'),
    el('div', {}, `مقبول ${e.produced - e.rejected} ${unit(e.machine)} × ${money(e.price)} = ${money(e.value)} جنيه | هالك ${e.rejected}`),
    el('div', {}, e.shares.map(s => `${s.name} ${s.percent}%: ${money(s.amount)}`).join(' | ')),
    e.notes && el('div', {}, 'ملاحظات: ' + e.notes),
    e.pending && el('p', {}, `طلب معلق من ${e.pending.actor}: المقبول ${e.pending.oldProduced - e.pending.oldRejected} ← ${e.pending.newProduced - e.pending.newRejected}، الهالك ${e.pending.oldRejected} ← ${e.pending.newRejected} — ${e.pending.reason}`),
    files.map(([id, title]) => el('div', {}, el('a', { href: '/api/attachments/' + id, download: '' }, 'تنزيل ' + title))), actions);
}

let filter = { machine: 0, mine: false, text: '' };
function listView() {
  const results = el('div');
  const draw = () => {
    const found = entries.filter(e => (!filter.machine || e.machine === filter.machine) && (!filter.mine || needsMe(e)) && (!filter.text || (e.product + ' ' + e.kind + ' ' + e.date).includes(filter.text)));
    results.replaceChildren(el('p', {}, `${found.length} كشف — إجمالي ${money(sum(found.filter(e => !e.void), e => e.value))} جنيه`), ...found.slice(0, 200).map(entryCard));
  };
  const m = machineSelect(seenMachines(), filter.machine, 'كل الماكينات');
  const mine = el('input', { type: 'checkbox', checked: filter.mine });
  const text = el('input', { placeholder: 'بحث بالمنتج أو التاريخ', value: filter.text });
  m.onchange = () => { filter.machine = +m.value; draw(); }; mine.onchange = () => { filter.mine = mine.checked; draw(); }; text.oninput = () => { filter.text = text.value; draw(); };
  draw();
  return el('section', {}, el('h2', {}, 'الكشوف والاعتمادات'), el('div', { class: 'row' }, m, text, el('label', {}, 'المطلوب مني فقط', mine), button('تحديث', reload, 'alt')), results);
}

let weekDate = today();
function weekView() {
  const from = weekStart(weekDate), days = [0, 1, 2, 3, 4, 5, 6].map(i => addDays(from, i));
  const inWeek = live().filter(e => e.date >= from && e.date <= days[6]);
  const picker = el('input', { type: 'date', value: weekDate, onchange: ev => { weekDate = ev.target.value || today(); render(); } });
  const rows = seenMachines().map(m => {
    const list = inWeek.filter(e => e.machine === m);
    const due = list.filter(e => e.stage === 8 && !e.payout);
    const action = el('div', {}, me.role === 5 && due.length ? button(`صرف ${money(sum(due, e => e.value))}`, async () => { if (await ask('تأكيد الصرف للأسطى', el('p', {}, `${mname(m)}: ${due.length} كشف بإجمالي ${money(sum(due, e => e.value))} جنيه. لا تسجل إلا بعد التسليم الفعلي.`))) await act('payouts', { machine: m, weekStart: from }, 'تم تسجيل الصرف'); }) : '', list.length ? button('إقرار الأسبوع', async () => printReceipt(list.filter(e => e.stage === 8), `${mname(m)} — أسبوع ${from} إلى ${days[6]}`), 'alt') : '');
    return [mname(m), ...days.map(d => { const x = list.filter(e => e.date === d); return x.length ? sum(x, e => e.produced - e.rejected).toLocaleString('en-US') : '—'; }), money(sum(list, e => e.value)), money(sum(list.filter(e => e.stage === 8), e => e.value)), action];
  });
  return el('section', {}, el('h2', {}, 'متابعة الأسبوع'), field('أي تاريخ من الأسبوع', picker), el('p', {}, `من الأربعاء ${from} إلى الثلاثاء ${days[6]} — الصرف الخميس ${addDays(from, 8)}`), table(['الماكينة', ...days.map(d => d.slice(5)), 'القيمة', 'المعتمد', ''], rows));
}

function printArea(...pages) {
  $('print').replaceChildren(...pages);
  const print = () => window.AndroidPrint ? window.AndroidPrint.print() : window.print();
  const images = [...$('print').querySelectorAll('img')].filter(i => !i.complete);
  Promise.all(images.map(i => new Promise(r => { i.onload = i.onerror = r; }))).then(print);
}
const heading = title => [el('img', { src: 'logo.png', width: 120 }), el('h2', {}, title)];

// Receipt for the machine master plus the signature sheet. Only fully approved entries may be receipted.
function printReceipt(list, title) {
  if (!list.length || list.some(e => e.stage !== 8 || e.void)) throw Error('الإقرار يطبع للكشوف المعتمدة نهائياً فقط');
  const totals = new Map();
  for (const e of list) for (const s of e.shares) totals.set(s.name, (totals.get(s.name) ?? 0) + Math.round(s.amount * 100));
  const total = money(sum(list, e => e.value));
  printArea(
    el('div', { class: 'page' }, heading('إقرار استلام ومسؤولية توزيع مستحقات الإنتاج'), el('p', {}, title), el('p', {}, `إجمالي المبلغ: ${total} جنيه`), el('p', {}, 'أقر أنا / .................................... باستلام المبلغ لتوزيعه على العاملين بالكشف طبقاً للمبالغ المعتمدة، وأتحمل مسؤولية التوزيع وإعادة المتبقي وتقديم كشف موقع من العاملين بما يفيد الاستلام.'), el('p', {}, 'توقيع الأسطى: ....................      مسؤول الصرف: ....................')),
    el('div', { class: 'page' }, heading('كشف التوزيع'), el('p', {}, title), table(['العامل', 'المستحق (جنيه)', 'التوقيع'], [...totals].map(([n, c]) => [n, money(c / 100), ''])), el('p', {}, `الإجمالي: ${total} جنيه`)));
}

// Paper sheet for manual signatures (used when the system is down). Printable at any stage.
function printSheet(e) {
  const sign = ROLES.slice(1).map(r => [r, '', '']);
  printArea(el('div', { class: 'page' }, heading('كشف إنتاج للتوقيع اليدوي'),
    table(['البند', 'القيمة'], [['القسم / الماكينة', mname(e.machine)], ['التاريخ', e.date], ['الوردية', e.shift], ['اسم الموديل', e.product], ['النوع', e.kind], [`الإنتاج المقبول (${unit(e.machine)})`, e.produced - e.rejected], [`الإنتاج الهالك (${unit(e.machine)})`, e.rejected], ['سعر الوحدة', money(e.price)], ['القيمة', money(e.value) + ' جنيه'], ['ملاحظات', e.notes || '']]),
    el('h2', {}, 'العاملون'), table(['العامل', 'النسبة', 'المستحق (جنيه)', 'التوقيع'], e.shares.map(s => [s.name, s.percent + '%', money(s.amount), ''])),
    el('h2', {}, 'الاعتمادات'), table(['الجهة', 'الاسم', 'التوقيع / التاريخ'], sign),
    el('p', {}, e.emergency ? 'إدخال طارئ بواسطة المدير' : '')));
}

let range = { from: '', to: '', machine: 0 };
function reports() {
  range.from ||= weekStart(today()); range.to ||= addDays(range.from, 6);
  const from = el('input', { type: 'date', value: range.from }), to = el('input', { type: 'date', value: range.to });
  const machine = machineSelect(seenMachines(), range.machine, 'كل الماكينات');
  for (const c of [from, to, machine]) c.onchange = () => { range = { from: from.value, to: to.value, machine: +machine.value }; render(); };
  const list = live().filter(e => e.date >= range.from && e.date <= range.to && (!range.machine || e.machine === range.machine)).reverse();
  const summary = () => table(['الماكينة', 'التاريخ', 'الوردية', 'الموديل', 'النوع', 'مقبول', 'هالك', 'السعر', 'القيمة', 'المرحلة'], list.map(e => [mname(e.machine), e.date, e.shift, e.product, e.kind, e.produced - e.rejected, e.rejected, money(e.price), money(e.value), e.stageName]));
  const workers = () => {
    const totals = new Map();
    for (const e of list) for (const s of e.shares) totals.set(s.name, (totals.get(s.name) ?? 0) + Math.round(s.amount * 100));
    return table(['العامل', 'المستحق'], [...totals].map(([n, c]) => [n, money(c / 100)]));
  };
  const total = `إجمالي قيمة الإنتاج: ${money(sum(list, e => e.value))} جنيه`;
  return el('section', {}, el('h2', {}, 'تقارير الإنتاج'), el('div', { class: 'row' }, field('من', from), field('إلى', to), field('الماكينة', machine), button('طباعة / حفظ PDF', async () => printArea(el('div', {}, heading('تقرير الإنتاج'), el('p', {}, `الفترة: ${range.from} إلى ${range.to}`), el('p', {}, total), summary(), el('h2', {}, 'مستحقات العاملين'), workers()))), el('a', { class: 'button', href: `/api/report.csv?from=${range.from}&to=${range.to}&machine=${range.machine}`, download: '' }, 'تصدير CSV')), el('p', {}, el('b', {}, total)), summary(), el('h2', {}, 'مستحقات العاملين'), workers());
}

function admin() {
  const name = el('input', { maxLength: 50, required: true }), pass = el('input', { type: 'password', autocomplete: 'new-password', minLength: 12 });
  const role = select(ROLES.map((r, i) => [i, r]), 1), disabled = el('input', { type: 'checkbox' });
  const machines = catalog.machines.map(m => el('input', { type: 'checkbox', value: m.id }));
  const users = el('div');
  const loadUsers = async () => users.replaceChildren(table(['الاسم', 'الدور', 'الماكينات', 'الحالة', ''], (await api('users')).map(u => [u.name, ROLES[u.role], u.machines.map(id => mach(id)?.name ?? id).join('، ') || 'الكل', u.disabled ? 'موقوف' : 'نشط', button('تعديل', async () => { name.value = u.name; role.value = u.role; disabled.checked = u.disabled; machines.forEach(c => { c.checked = u.machines.includes(+c.value); }); pass.value = ''; name.closest('form').scrollIntoView({ block: 'center', behavior: 'smooth' }); toast('عدّل البيانات ثم اضغط حفظ'); }, 'alt')])));
  run(loadUsers);
  // Departments and machines: added here, never deleted (old entries keep pointing at them), only stopped.
  const dId = { v: null }, dName = el('input', { maxLength: 50, required: true }), dUnit = el('input', { maxLength: 20, required: true, value: 'قطعة' }), dActive = el('input', { type: 'checkbox', checked: true });
  const mId = { v: null }, mName = el('input', { maxLength: 50, required: true }), mDept = el('select', {}, catalog.departments.map(d => el('option', { value: d.id }, d.name))), mPrice = el('input', { type: 'number', min: 0, step: 'any', required: true }), mActive = el('input', { type: 'checkbox', checked: true });
  const clear = () => { dId.v = mId.v = null; dName.value = mName.value = mPrice.value = ''; dActive.checked = mActive.checked = true; };
  const deptTable = table(['القسم', 'وحدة القياس', 'الحالة', ''], catalog.departments.map(d => [d.name, d.unit, d.active ? 'يعمل' : 'موقوف', button('تعديل', async () => { dId.v = d.id; dName.value = d.name; dUnit.value = d.unit; dActive.checked = d.active; dName.closest('form').scrollIntoView({ block: 'center', behavior: 'smooth' }); toast('عدّل البيانات ثم اضغط حفظ'); }, 'alt')]));
  const machTable = table(['الماكينة', 'القسم', 'السعر للوحدة', 'الحالة', ''], catalog.machines.map(m => [m.name, catalog.departments.find(d => d.id === m.department)?.name, m.price ? money(m.price) : 'غير محدد', m.active ? 'تعمل' : 'موقوفة', button('تعديل', async () => { mId.v = m.id; mName.value = m.name; mDept.value = m.department; mPrice.value = m.price; mActive.checked = m.active; mName.closest('form').scrollIntoView({ block: 'center', behavior: 'smooth' }); toast('عدّل البيانات ثم اضغط حفظ'); }, 'alt')]));
  const file = el('input', { type: 'file', accept: '.json' });
  return [
    el('section', {}, el('h2', {}, 'الأقسام'), el('form', { onsubmit: ev => { ev.preventDefault(); run(async () => { await api('departments', { id: dId.v, name: dName.value, unit: dUnit.value, active: dActive.checked }); clear(); await reload(); }, 'تم حفظ القسم'); } }, el('div', { class: 'grid' }, field('اسم القسم (مثل: الطباعة)', dName), field('وحدة القياس (قطعة، جوز، متر...)', dUnit), field('يعمل', dActive)), el('button', {}, 'حفظ القسم')), deptTable),
    el('section', {}, el('h2', {}, 'الماكينات وأسعارها'), el('p', {}, 'تغيير السعر يسري على الكشوف الجديدة فقط. الماكينة الموقوفة لا تقبل كشوفاً جديدة وتبقى كشوفها القديمة.'), el('form', { onsubmit: ev => { ev.preventDefault(); run(async () => { await api('machines', { id: mId.v, name: mName.value, department: +mDept.value, price: +mPrice.value, active: mActive.checked }); clear(); await reload(); }, 'تم حفظ الماكينة'); } }, el('div', { class: 'grid' }, field('اسم الماكينة', mName), field('القسم', mDept), field('سعر الوحدة (جنيه)', mPrice), field('تعمل', mActive)), el('button', {}, 'حفظ الماكينة')), machTable),
    el('section', {}, el('h2', {}, 'المستخدمون'), el('form', { onsubmit: ev => { ev.preventDefault(); run(async () => { await api('users', { name: name.value, password: pass.value, role: +role.value, disabled: disabled.checked, machines: machines.filter(c => c.checked).map(c => +c.value) }); pass.value = ''; await loadUsers(); }, 'تم حفظ المستخدم'); } }, el('div', { class: 'grid' }, field('اسم المستخدم', name), field('كلمة المرور (اتركها فارغة للإبقاء)', pass), field('الدور', role), field('موقوف', disabled)), el('div', { class: 'row' }, 'الماكينات (بدون اختيار = الكل):', machines.map((c, i) => el('label', {}, mname(catalog.machines[i].id), c))), el('button', {}, 'حفظ المستخدم')), users),
    el('section', {}, el('h2', {}, 'استيراد بيانات برنامج Windows القديم'), el('p', {}, 'اختر الملف data.json من %LOCALAPPDATA%\\InjectionProduction. الكشوف المكررة يتم تجاهلها.'), el('div', { class: 'row' }, file, button('استيراد', async () => { if (!file.files[0]) throw Error('اختر الملف'); const r = await api('import/windows', JSON.parse((await file.files[0].text()).replace(/^\uFEFF/, ''))); await reload(); toast(`تم استيراد ${r.added} وتجاهل ${r.skipped}`); })))
  ];
}

function auditView() {
  const box = el('section', {}, el('h2', {}, 'سجل المراجعة'));
  run(async () => { const a = await api('audit'); box.append(el('p', {}, a.intact ? 'سلسلة السجل سليمة' : 'تحذير: تم العبث بالسجل'), table(['الوقت', 'المستخدم', 'الإجراء', 'التفاصيل'], a.events.map(x => [new Date(x.utc).toLocaleString('ar-EG'), x.actor, ACTIONS[x.action] ?? x.action, x.detail]))); });
  return box;
}

function account() {
  const current = el('input', { type: 'password', required: true, autocomplete: 'current-password' }), next = el('input', { type: 'password', required: true, minLength: 12, autocomplete: 'new-password' });
  return el('section', {}, el('h2', {}, 'تغيير كلمة المرور'), el('form', { class: 'row', onsubmit: ev => { ev.preventDefault(); run(async () => { await api('password', { current: current.value, password: next.value }); me = null; render(); }, 'تم التغيير، سجل الدخول من جديد'); } }, field('الحالية', current), field('الجديدة (12 حرفاً على الأقل)', next), el('button', {}, 'حفظ')));
}

// Refresh in the background so new approvals show up; never while the user is typing.
setInterval(() => {
  if (me && ['dashboard', 'week'].includes(page) && !$('dialog').open && document.activeElement === document.body) reload().catch(() => { });
}, 60000);

(async () => {
  const r = await fetch('/api/me');
  if (r.ok) { me = await r.json(); await run(reload); } else render();
})();
