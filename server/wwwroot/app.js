'use strict';
const ROLES = ['مدير النظام', 'مشرف التسجيل', 'أسطى الماكينة', 'مهندس الإنتاج', 'التكاليف', 'رئيس المرتبات', 'مدير الموارد البشرية', 'المراجعة الداخلية'];
const SHIFTS = ['الأولى', 'الثانية', 'الثالثة'];
const ACTIONS = { created: 'إنشاء', edited: 'تعديل', voided: 'إلغاء', approved: 'اعتماد', 'admin-approved': 'اعتماد من مدير النظام', returned: 'إرجاع', proposed: 'طلب تعديل', 'proposal-accepted': 'قبول التعديل', 'proposal-rejected': 'رفض التعديل', paid: 'صرف', distributed: 'إثبات توزيع', imported: 'استيراد', 'user-saved': 'حفظ مستخدم', 'prices-changed': 'تغيير الأسعار', 'password-changed': 'تغيير كلمة المرور', 'admin-created': 'إنشاء المدير' };
const FIELD_AR = { Machine: 'الماكينة', Date: 'التاريخ', Master: 'اسم أسطى الماكينة', Product: 'الارتكل', Kind: 'النوع', StageId: 'المرحلة', Grade1: 'درجة أولى', Grade2: 'درجة ثانية', Peeling: 'تسليخ', Repair: 'تصليح', Hours: 'ساعات العمل', Produced: 'الإنتاج', Rejected: 'الهالك', Workers: 'العاملون' };
// Old audit rows stored the values before an edit as raw JSON; show them in Arabic. New rows are already readable text.
function detailText(a) {
  if (a.action === 'edited' && a.detail.startsWith('{')) {
    try {
      const o = JSON.parse(a.detail);
      const val = (k, v) => k === 'Workers' ? v.map(w => `${w.Name} ${w.Percent}%`).join('، ') : k === 'StageId' ? stageName(v) : k === 'Machine' ? mname(v) : v;
      return 'سجل قديم، القيم قبل التعديل:\n' + Object.entries(o).filter(([k]) => k in FIELD_AR && !['Produced', 'Rejected'].includes(k)).map(([k, v]) => `${FIELD_AR[k]}: ${val(k, v)}`).join('\n');
    } catch { }
  }
  return a.detail;
}
const historyTable = rows => table(['الوقت', 'المستخدم', 'الإجراء', 'التفاصيل'], rows.map(a => [el('span', { class: 'nowrap' }, new Date(a.utc).toLocaleString('ar-EG', { dateStyle: 'short', timeStyle: 'short' })), a.actor, ACTIONS[a.action] ?? a.action, el('div', { class: 'detail' }, detailText(a))]));
const $ = id => document.getElementById(id);
let me = null, catalog = { departments: [], machines: [], stages: [] }, entries = [], page = 'dashboard', editing = null;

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
const stageName = id => catalog.stages.find(x => x.id === id)?.name ?? '';
const stagesFor = machineId => catalog.stages.filter(x => x.active && x.department === mach(machineId)?.department);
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
async function upload(path, file) {
  const r = await fetch('/api/' + path, { method: 'POST', headers: { 'X-App': '1', 'Content-Type': 'application/octet-stream' }, body: file });
  const text = await r.text(); let data = null; try { data = text ? JSON.parse(text) : null; } catch { }
  if (r.status === 401 && path.startsWith('import')) { me = null; render(); throw Error('انتهت الجلسة، سجل الدخول'); }
  if (!r.ok) throw Error(data?.error || 'تعذر تنفيذ العملية (' + r.status + ')');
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

function entryForm() {
  const e = editing;
  const machine = machineSelect(myMachines(), e?.machine);
  const stage = el('select');
  const num = (v = '') => el('input', { type: 'number', min: 0, step: 1, required: true, value: v });
  const g1 = num(e ? (e.version >= 2 ? e.grade1 : e.produced - e.rejected) : ''), g2 = num(e?.version >= 2 ? e.grade2 : 0), peel = num(e?.peeling ?? 0), repair = num(e?.repair ?? 0);
  const money0 = v => el('input', { type: 'number', min: 0, step: 0.01, value: v ?? 0 });
  const peelDed = money0(e?.peelingDeduction), otherDed = money0(e?.otherDeduction), otherNote = el('input', { maxLength: 200, value: e?.otherNote ?? '' });
  const hours = el('input', { type: 'number', min: 0.5, max: 24, step: 0.5, required: true, value: e?.hours || '' });
  const date = el('input', { type: 'date', required: true, max: today(), value: e?.date ?? today() });
  const master = el('input', { required: true, maxLength: 100, value: e?.master ?? '' });
  const product = el('input', { required: true, maxLength: 100, value: e?.product ?? '' });
  const kind = el('input', { required: true, maxLength: 100, value: e?.kind ?? '' });
  const notes = el('input', { maxLength: 1000, value: e?.notes ?? '' });
  const late = !!e && e.stage > 1, editReason = el('input', { maxLength: 500, required: late });
  const workers = el('div');
  const l1 = el('span'), l2 = el('span'), l3 = el('span'), l4 = el('span'), preview = el('b');
  const refresh = () => {
    const u = unit(+machine.value), st = catalog.stages.find(x => x.id === +stage.value);
    l1.textContent = `درجة أولى (${u})`; l2.textContent = `درجة تانية (${u})`; l3.textContent = `تسليخ (${u})`; l4.textContent = `تصليح (${u})`;
    const gross = st ? +g1.value * st.price1 + +g2.value * st.price2 : 0;
    const ins = sum([...workers.children], r => +r.children[2].value || 0), ded = (+peelDed.value || 0) + (+otherDed.value || 0);
    preview.textContent = st ? `القيمة: ${money(gross)} − خصومات ${money(ded)} − تأمينات ${money(ins)} = الصافي للأسطى ${money(gross - ded - ins)} جنيه (أولى ${money(st.price1)} | تانية ${money(st.price2)})` : 'اختر المرحلة لعرض الأسعار';
  };
  const fillStages = () => { const keep = stage.value; stage.replaceChildren(...stagesFor(+machine.value).map(x => el('option', { value: x.id }, x.name))); if (keep) stage.value = keep; refresh(); };
  if (e?.stageId) stage.value = e.stageId;
  machine.addEventListener('change', fillStages); stage.addEventListener('change', refresh); g1.addEventListener('input', refresh); g2.addEventListener('input', refresh); peelDed.addEventListener('input', refresh); otherDed.addEventListener('input', refresh);
  fillStages(); if (e?.stageId && [...stage.options].some(o => +o.value === e.stageId)) { stage.value = e.stageId; refresh(); }
  const total = el('b');
  const count = () => { total.textContent = 'مجموع النسب: ' + sum([...workers.children], r => Number(r.children[1].value)) + '%'; refresh(); };
  const addWorker = (w = {}) => {
    const row = el('div', { class: 'row' }, el('input', { placeholder: 'اسم العامل', required: true, value: w.name ?? '' }), el('input', { type: 'number', placeholder: 'النسبة %', min: 0.01, max: 100, step: 0.01, required: true, value: w.percent ?? '', oninput: count }), el('input', { type: 'number', placeholder: 'تأمينات (جنيه)', title: 'خصم تأمينات من مستحق هذا العامل', min: 0, step: 0.01, value: w.insurance || '', oninput: count }));
    row.append(el('button', { type: 'button', class: 'alt', onclick: () => { row.remove(); count(); } }, 'حذف'));
    workers.append(row); count();
  };
  (e?.workers ?? e?.shares ?? [{}]).forEach(addWorker);
  return el('section', {}, el('h2', {}, e ? 'تعديل كشف' : 'تسجيل كشف إنتاج'), late ? el('div', { class: 'db-alert bad' }, `تعديل بعد الاعتماد (${e.stageName}): سيُسجَّل باسمك مع القيم قبل وبعد، وسيُلغى أي طلب تعديل معلق، وتبقى حالة الاعتماد كما هي.${e.payout ? ' الكشف مصروف بالفعل، راجع المبالغ المصروفة بعد التعديل.' : ''}`) : null, el('form', { onsubmit: ev => {
    ev.preventDefault();
    const body = { editReason: editReason.value, machine: +machine.value, date: date.value, master: master.value, product: product.value, kind: kind.value, stageId: +stage.value, grade1: +g1.value, grade2: +g2.value, peeling: +peel.value, repair: +repair.value, hours: +hours.value, peelingDeduction: +peelDed.value || 0, otherDeduction: +otherDed.value || 0, otherNote: otherNote.value, notes: notes.value, workers: [...workers.children].map(r => ({ name: r.children[0].value, percent: +r.children[1].value, insurance: +r.children[2].value || 0 })) };
    run(async () => { await api(e ? `entries/${e.id}/edit` : 'entries', body); editing = null; page = 'list'; await reload(); }, 'تم الحفظ. اعتمد الكشف من قائمة الكشوف لإرساله.');
  } }, el('div', { class: 'grid' }, field('الماكينة', machine), field('التاريخ', date), field('اسم أسطى الماكينة', master), field('الارتكل', product), field('النوع', kind), field('المرحلة', stage), field(l1, g1), field(l2, g2), field(l3, peel), field(l4, repair), field('ساعات العمل', hours), field('تسليخ غير مسموح به (خصم بالجنيه)', peelDed), field('خصومات أخرى (جنيه)', otherDed), field('بيان الخصومات الأخرى', otherNote), field('ملاحظات', notes), late ? field('سبب التعديل بعد الاعتماد (مطلوب)', editReason) : null), el('p', {}, preview), el('h2', {}, 'العاملون ونسبهم وتأميناتهم'), el('p', {}, 'خانة التأمينات تخصم من مستحق العامل المؤمن عليه فقط، وتُخصم من إجمالي ما يستلمه الأسطى.'), workers, el('div', { class: 'row' }, el('button', { type: 'button', class: 'alt', onclick: () => addWorker() }, 'إضافة عامل'), total), el('button', {}, 'حفظ الكشف')));
}

function entryCard(e) {
  const actions = el('div', { class: 'row' });
  const add = (title, fn, cls) => actions.append(button(title, fn, cls));
  const url = 'entries/' + e.id;
  if (!e.void) {
    if (e.stage === me.role) add(me.role === 1 ? 'إرسال للاعتماد' : 'اعتماد', async () => { if (await ask('تأكيد الاعتماد', el('p', {}, `${e.product} — ${mname(e.machine)} — ${money(e.value)} جنيه`))) await act(`${url}/approve/${e.stage}`, {}, 'تم الاعتماد'); });
    if (me.role === 0 && e.stage < 8 && !e.void) add('اعتماد نهائي من مدير النظام', async () => {
      const reason = el('textarea', { maxLength: 500 });
      if (await ask('اعتماد نهائي من مدير النظام', el('p', {}, `سيُعتمد الكشف نهائياً مباشرة (${e.stageName}) ويتخطى كل الاعتمادات المتبقية، ويُسجَّل باسمك وبالوقت.${e.pending ? ' وسيُلغى طلب التعديل المعلق.' : ''}`), field('السبب (اختياري)', reason))) await act(`${url}/admin-approve`, { reason: reason.value }, 'تم الاعتماد النهائي من مدير النظام');
    }, 'danger');
    if ((me.role === 1 || me.role === 0) && e.stage === 1) {
      add('تعديل', async () => { editing = e; page = 'entry'; render(); }, 'alt');
      add('إلغاء الكشف', async () => { const r = await askReason('إلغاء الكشف'); if (r !== null) await act(`${url}/void`, { reason: r }, 'تم الإلغاء'); }, 'danger');
    }
    if (me.role === 0 && e.stage > 1 && !e.void) add('تعديل بعد الاعتماد', async () => { editing = e; page = 'entry'; render(); }, 'alt');
    if (e.stage === me.role && me.role > 1) add('إرجاع للتسجيل', async () => { const r = await askReason('إرجاع الكشف للتسجيل'); if (r !== null) await act(`${url}/return`, { reason: r }, 'تم الإرجاع'); }, 'alt');
    if ((me.role === 3 || me.role === 4) && e.stage === me.role && !e.pending) add('طلب تعديل الكميات', async () => {
      const v2 = e.version >= 2;
      const p = el('input', { type: 'number', min: 0, step: 1, required: true, value: v2 ? e.grade1 : e.produced - e.rejected }), r = el('input', { type: 'number', min: 0, step: 1, required: true, value: v2 ? e.grade2 : e.rejected });
      const reason = el('textarea', { required: true, maxLength: 1000 }), file = el('input', { type: 'file', accept: '.pdf,.jpg,.jpeg,.png' });
      if (!await ask('طلب تعديل', field(`${v2 ? 'درجة أولى' : 'الإنتاج المقبول'} (${unit(e.machine)})`, p), field(`${v2 ? 'درجة تانية' : 'الإنتاج الهالك'} (${unit(e.machine)})`, r), field('السبب', reason), field('مذكرة مرفقة (اختياري)', file))) return;
      await act(`${url}/proposal`, { ...(v2 ? { grade1: +p.value, grade2: +r.value } : { produced: +p.value + +r.value, rejected: +r.value }), reason: reason.value, attachment: file.files[0] ? await readFile(file.files[0]) : null }, 'تم تسجيل الطلب');
    }, 'alt');
    if (me.role === 4 && e.stage === 4 && e.pending) for (const accept of [true, false]) add(accept ? 'قبول التعديل' : 'رفض التعديل', async () => { const r = await askReason(accept ? 'قبول التعديل' : 'رفض التعديل', !accept); if (r !== null) await act(`${url}/proposal/${e.pending.id}/decision`, { accept, reason: r }, 'تم تسجيل القرار'); }, accept ? '' : 'danger');
    if (me.role === 5 && e.payout === 'paid') add('إثبات التوزيع', async () => {
      const file = el('input', { type: 'file', required: true, accept: '.pdf,.jpg,.jpeg,.png' });
      if (await ask('إرفاق كشف التوزيع الموقع', el('p', {}, 'لا تؤكد إلا بعد مراجعة توقيعات استلام العاملين.'), field('الكشف الموقع', file))) await act(`${url}/distribution`, await readFile(file.files[0]), 'تم إثبات التوزيع');
    });
  }
  if (!e.void) add('طباعة كشف للتوقيع اليدوي', async () => printSheet(e), 'alt');
  add('طباعة الإقرار', async () => printReceipt([e], `${mname(e.machine)} — ${e.date} — ${e.product}`), 'alt');
  add('السجل', async () => { const h = await api(url + '/history'); await ask('سجل الكشف', historyTable(h)); }, 'alt');

  const files = [...e.changes.filter(c => c.attachmentId).map(c => [c.attachmentId, 'مذكرة التعديل']), e.proofId && [e.proofId, 'كشف التوزيع الموقع']].filter(Boolean);
  return el('div', { class: 'card' + (needsMe(e) ? ' mine' : '') + (e.void ? ' void' : '') },
    el('b', {}, `${mname(e.machine)} | ${e.date} | ${e.product} — ${e.kind}${e.version >= 2 ? ' | ' + stageName(e.stageId) : ''}`), ' ', el('span', { class: 'tag' }, e.stageName), e.emergency && el('span', { class: 'tag' }, 'إدخال طارئ بواسطة المدير'), e.payout && el('span', { class: 'tag' }, e.payout === 'paid' ? 'صرف للأسطى — بانتظار التوزيع' : 'تم التوزيع'),
    el('div', {}, e.version >= 2
      ? `درجة أولى ${e.grade1} × ${money(e.price1)} + درجة تانية ${e.grade2} × ${money(e.price2)} = ${money(e.value)} جنيه`
      : `مقبول ${e.produced - e.rejected} ${unit(e.machine)} × ${money(e.price)} = ${money(e.value)} جنيه | هالك ${e.rejected}`),
    (e.deductions > 0 || e.insurance > 0) && el('div', {}, `خصومات: تسليخ غير مسموح به ${money(e.peelingDeduction)} | أخرى ${money(e.otherDeduction)}${e.otherNote ? ' (' + e.otherNote + ')' : ''} | تأمينات ${money(e.insurance)} ← الصافي ${money(e.net)} جنيه`),
    e.version >= 2 && el('div', {}, `الأسطى: ${e.master} | تسليخ ${e.peeling} | تصليح ${e.repair} | ساعات العمل ${e.hours}`),
    el('div', {}, e.shares.map(s => `${s.name} ${s.percent}%: ${money(s.amount)}${s.insurance ? ' (بعد تأمينات ' + money(s.insurance) + ')' : ''}`).join(' | ')),
    e.adminEdited && el('div', { class: 'rp-admin' }, `عدّل مدير النظام (${e.adminEditedBy}) هذا الكشف بعد الاعتماد في ${new Date(e.adminEditedUtc).toLocaleString('ar-EG')} — السبب: ${e.adminEditReason}`),
    e.adminApproved && el('div', { class: 'rp-admin' }, `اعتمد مدير النظام (${e.adminApprovedBy}) هذا الكشف نهائياً في ${new Date(e.adminApprovedUtc).toLocaleString('ar-EG')} وتخطى: ${e.adminSkipped}${e.adminReason ? ' — السبب: ' + e.adminReason : ''}`),
    e.notes && el('div', {}, 'ملاحظات: ' + e.notes),
    e.pending && el('p', {}, e.version >= 2
      ? `طلب معلق من ${e.pending.actor}: درجة أولى ${e.pending.oldGrade1} ← ${e.pending.newGrade1}، درجة تانية ${e.pending.oldGrade2} ← ${e.pending.newGrade2} — ${e.pending.reason}`
      : `طلب معلق من ${e.pending.actor}: المقبول ${e.pending.oldProduced - e.pending.oldRejected} ← ${e.pending.newProduced - e.pending.newRejected}، الهالك ${e.pending.oldRejected} ← ${e.pending.newRejected} — ${e.pending.reason}`),
    files.map(([id, title]) => el('div', {}, el('a', { href: '/api/attachments/' + id, download: '' }, 'تنزيل ' + title))), actions);
}

let filter = { machine: 0, mine: false, text: '' };
function listView() {
  const results = el('div');
  const draw = () => {
    const found = entries.filter(e => (!filter.machine || e.machine === filter.machine) && (!filter.mine || needsMe(e)) && (!filter.text || (e.product + ' ' + e.kind + ' ' + (e.master ?? '') + ' ' + e.date).includes(filter.text)));
    results.replaceChildren(el('p', {}, `${found.length} كشف — إجمالي ${money(sum(found.filter(e => !e.void), e => e.value))} جنيه`), ...found.slice(0, 200).map(entryCard));
  };
  const m = machineSelect(seenMachines(), filter.machine, 'كل الماكينات');
  const mine = el('input', { type: 'checkbox', checked: filter.mine });
  const text = el('input', { placeholder: 'بحث بالمنتج أو التاريخ', value: filter.text });
  m.onchange = () => { filter.machine = +m.value; draw(); }; mine.onchange = () => { filter.mine = mine.checked; draw(); }; text.oninput = () => { filter.text = text.value; draw(); };
  draw();
  return el('section', {}, el('h2', {}, 'الكشوف والاعتمادات'), el('div', { class: 'row' }, m, text, el('label', {}, 'المطلوب مني فقط', mine), button('تحديث', reload, 'alt')), results);
}

let weekRange = { from: '', to: '' };
function weekView() {
  weekRange.from ||= weekStart(today()); weekRange.to ||= addDays(weekRange.from, 6);
  const from = weekRange.from, to = weekRange.to, days = []; for (let d = from; d <= to && days.length < 62; d = addDays(d, 1)) days.push(d);
  const isWeek = days.length === 7 && from === weekStart(from), showDays = days.length <= 10;
  const inWeek = live().filter(e => e.date >= from && e.date <= to);
  const setRange = (f, t) => { if (!f || !t) return; weekRange = f <= t ? { from: f, to: t } : { from: t, to: f }; render(); };
  const pf = el('input', { type: 'date', value: from, onchange: ev => setRange(ev.target.value, to) }), pt = el('input', { type: 'date', value: to, onchange: ev => setRange(from, ev.target.value) });
  const w0 = weekStart(today());
  const rows = seenMachines().map(m => {
    const list = inWeek.filter(e => e.machine === m);
    const due = list.filter(e => e.stage === 8 && !e.payout);
    const action = el('div', {}, me.role === 5 && due.length && isWeek ? button(`صرف ${money(sum(due, e => e.net))}`, async () => { if (await ask('تأكيد الصرف للأسطى', el('p', {}, `${mname(m)}: ${due.length} كشف بصافي ${money(sum(due, e => e.net))} جنيه بعد الخصومات. لا تسجل إلا بعد التسليم الفعلي.`))) await act('payouts', { machine: m, weekStart: from }, 'تم تسجيل الصرف'); }) : '', list.length ? button('تقرير الماكينة (3 أوراق)', async () => machineReport(m, from, days, list)) : '', list.length ? button(isWeek ? 'إقرار الأسبوع' : 'إقرار الفترة', async () => printReceipt(list.filter(e => e.stage === 8), `${mname(m)} — ${isWeek ? 'أسبوع' : 'فترة'} ${from} إلى ${to}`), 'alt') : '');
    return [mname(m), ...(showDays ? days.map(d => { const x = list.filter(e => e.date === d); return x.length ? sum(x, e => e.produced - e.rejected).toLocaleString('en-US') : '—'; }) : []), money(sum(list, e => e.net)), money(sum(list.filter(e => e.stage === 8), e => e.net)), action];
  });
  const presets = [['الأسبوع الحالي', w0, addDays(w0, 6)], ['الأسبوع الماضي', addDays(w0, -7), addDays(w0, -1)], ['آخر 14 يوم', addDays(today(), -13), today()]];
  return el('section', {}, el('h2', {}, 'متابعة الأسبوع / الفترة'), el('div', { class: 'row' }, field('من تاريخ', pf), field('إلى تاريخ', pt)), el('div', { class: 'db-presets' }, presets.map(([t, f, e]) => el('button', { class: from === f && to === e ? 'on' : '', onclick: () => setRange(f, e) }, t))), el('p', {}, isWeek ? `من الأربعاء ${from} إلى الثلاثاء ${to} — الصرف الخميس ${addDays(from, 8)}` : `فترة مخصصة: من ${from} إلى ${to} (${days.length} يوم). الصرف والإقرار الأسبوعي يتمان من الأسبوع الكامل (أربعاء إلى ثلاثاء).`), table(['الماكينة', ...(showDays ? days.map(d => d.slice(5)) : []), 'القيمة', 'المعتمد', ''], rows));
}

function printArea(...pages) {
  $('print').replaceChildren(...pages);
  const print = () => window.AndroidPrint ? window.AndroidPrint.print() : window.print();
  const images = [...$('print').querySelectorAll('img')].filter(i => !i.complete);
  Promise.all(images.map(i => new Promise(r => { i.onload = i.onerror = r; }))).then(() => { try { rpFit(); } catch { } print(); });
}
const heading = title => [el('img', { src: 'logo.png', width: 120 }), el('h2', {}, title)];

// Receipt for the machine master plus the signature sheet. Only fully approved entries may be receipted.
function printReceipt(list, title) {
  if (!list.length || list.some(e => e.stage !== 8 || e.void)) throw Error('الإقرار يطبع للكشوف المعتمدة نهائياً فقط');
  const totals = new Map(), insBy = new Map();
  for (const e of list) for (const s of e.shares) { totals.set(s.name, (totals.get(s.name) ?? 0) + Math.round(s.amount * 100)); insBy.set(s.name, (insBy.get(s.name) ?? 0) + Math.round(s.insurance * 100)); }
  const total = money(sum(list, e => e.net));
  const gross = sum(list, e => e.value), ded = sum(list, e => e.deductions), ins = sum(list, e => e.insurance);
  const rows = [...totals].map(([n, c]) => [n, money((insBy.get(n) ?? 0) / 100), money(c / 100), '', '']);
  const badge = list.every(e => e.payout) ? 'تم الصرف' : 'معتمد للصرف';
  printArea(
    rpPage(1, 2, badge, 'إقرار استلام ومسؤولية توزيع مستحقات الإنتاج', '', [
      rpInfo([['البيان', title], ['عدد الكشوف المعتمدة', String(list.length)], ['الصافي المستلم', total + ' جنيه'], ['تاريخ الإقرار', rpDate(today())]]),
      el('div', { class: 'rp-grid4' }, rpStat('إجمالي قيمة الكشوف', money(gross) + ' ج.م'), rpStat('تسليخ غير مسموح به وخصومات أخرى', money(ded) + ' ج.م'), rpStat('تأمينات', money(ins) + ' ج.م'), rpStat('الصافي المستلم', total + ' ج.م', '', 'rp-net')),
      rpTitle('إقرار'),
      el('div', { class: 'rp-note' }, el('p', {}, 'أقر أنا / .................................... باستلام المبلغ لتوزيعه على العاملين بالكشف طبقاً للمبالغ المعتمدة، وأتحمل مسؤولية التوزيع وإعادة المتبقي وتقديم كشف موقع من العاملين بما يفيد الاستلام.')),
      rpSign(['توقيع الأسطى', 'مسؤول الصرف', 'مدير الموارد البشرية']),
    ]),
    rpPage(2, 2, badge, 'كشف توزيع مستحقات العاملين', '', [
      rpInfo([['البيان', title], ['الإجمالي الصافي', total + ' جنيه']]),
      rpTable(['العامل', 'تأمينات (خصم)', 'المستحق (جنيه)', 'التوقيع بالاستلام', 'التاريخ'], rows, ['الإجمالي', money(ins), total, '', '']),
      rpSign(['توقيع الأسطى', 'مسؤول الصرف']),
    ]));
}

// Paper sheet for manual signatures (used when the system is down). Printable at any stage.
function printSheet(e) {
  const u = unit(e.machine);
  const items = [['القسم / الماكينة', mname(e.machine)], ['التاريخ', e.date], ...(e.version >= 2 ? [['اسم أسطى الماكينة', e.master], ['الارتكل', e.product], ['النوع', e.kind], ['المرحلة', stageName(e.stageId)], [`درجة أولى (${u}) × ${money(e.price1)}`, e.grade1], [`درجة تانية (${u}) × ${money(e.price2)}`, e.grade2], ['تسليخ', e.peeling], ['تصليح', e.repair], ['ساعات العمل', e.hours], ['تسليخ غير مسموح به (خصم)', money(e.peelingDeduction)], ['خصومات أخرى' + (e.otherNote ? ' — ' + e.otherNote : ''), money(e.otherDeduction)], ['تأمينات', money(e.insurance)]] : [['الوردية', e.shift], ['الارتكل', e.product], ['النوع', e.kind], [`الإنتاج المقبول (${u})`, e.produced - e.rejected], [`الإنتاج الهالك (${u})`, e.rejected], ['سعر الوحدة', money(e.price)]]), ['ملاحظات', e.notes || '—']];
  printArea(rpPage(1, 1, e.emergency ? 'إدخال طارئ' : 'كشف يدوي', 'كشف إنتاج للتوقيع اليدوي', mname(e.machine), [
    rpInfo([['الماكينة', mname(e.machine)], ['التاريخ', rpDate(e.date)], ['الأسطى', e.master || '—'], ['حالة الكشف', e.stageName]]),
    el('div', { class: 'rp-grid3' }, rpStat('القيمة', money(e.value) + ' ج.م'), rpStat('الخصومات والتأمينات', money(e.deductions + e.insurance) + ' ج.م'), rpStat('الصافي', money(e.net) + ' ج.م', '', 'rp-net')),
    rpTitle('بيانات الكشف'), rpTable(['البند', 'القيمة'], items.map(([k, v]) => [k, String(v)]), null, 'nw'),
    rpTitle('العاملون'), rpTable(['العامل', 'النسبة', 'تأمينات', 'المستحق (جنيه)', 'التوقيع'], e.shares.map(s => [s.name, s.percent + '%', money(s.insurance), money(s.amount), '']), ['الإجمالي', '', money(e.insurance), money(e.net), '']),
    rpTitle('الاعتمادات'), rpTable(['الجهة', 'الاسم', 'التوقيع / التاريخ'], ROLES.slice(1).map(r => [r, '', '']), null, 'sig'),
  ]));
}

let range = { from: '', to: '', machine: 0 };
function reports() {
  range.from ||= weekStart(today()); range.to ||= addDays(range.from, 6);
  const from = el('input', { type: 'date', value: range.from }), to = el('input', { type: 'date', value: range.to });
  const machine = machineSelect(seenMachines(), range.machine, 'كل الماكينات');
  for (const c of [from, to, machine]) c.onchange = () => { range = { from: from.value, to: to.value, machine: +machine.value }; render(); };
  const list = live().filter(e => e.date >= range.from && e.date <= range.to && (!range.machine || e.machine === range.machine)).reverse();
  const summary = () => table(['الماكينة', 'التاريخ', 'الأسطى', 'الارتكل', 'النوع', 'المرحلة', 'درجة أولى', 'درجة تانية', 'تسليخ', 'تصليح', 'ساعات', 'القيمة', 'تسليخ غير مسموح به', 'خصومات أخرى', 'تأمينات', 'الصافي', 'حالة الاعتماد'], list.map(e => [mname(e.machine), e.date, e.master || '', e.product, e.kind, stageName(e.stageId), e.version >= 2 ? e.grade1 : e.produced - e.rejected, e.version >= 2 ? e.grade2 : '', e.version >= 2 ? e.peeling : '', e.version >= 2 ? e.repair : '', e.version >= 2 ? e.hours : '', money(e.value), e.stageName]));
  const workers = () => {
    const totals = new Map();
    for (const e of list) for (const s of e.shares) totals.set(s.name, (totals.get(s.name) ?? 0) + Math.round(s.amount * 100));
    return table(['العامل', 'المستحق'], [...totals].map(([n, c]) => [n, money(c / 100)]));
  };
  const total = `إجمالي قيمة الإنتاج: ${money(sum(list, e => e.value))} جنيه`;
  return el('section', {}, el('h2', {}, 'تقارير الإنتاج'), el('div', { class: 'row' }, field('من', from), field('إلى', to), field('الماكينة', machine), button('طباعة / حفظ PDF (ملوّن)', async () => { if (!list.length) throw Error('لا توجد كشوف في الفترة'); periodReport(list, range.from, range.to, range.machine); }), el('a', { class: 'button', href: `/api/report.csv?from=${range.from}&to=${range.to}&machine=${range.machine}`, download: '' }, 'تصدير CSV')), el('p', {}, el('b', {}, total)), summary(), el('h2', {}, 'مستحقات العاملين'), workers());
}

function dataTools() {
  const xl = el('input', { type: 'file', accept: '.xlsx' }), mode = select([['approved_paid', 'معتمدة نهائياً ومصروفة (بيانات قديمة للتقارير فقط)'], ['approved_unpaid', 'معتمدة نهائياً ولم تُصرف بعد (تدخل كشف الصرف)'], ['draft', 'مسودة للمراجعة والاعتماد العادي']]);
  const zip = el('input', { type: 'file', accept: '.zip' });
  const showError = async e => { await ask('لم يتم الاستيراد', el('div', { class: 'detail' }, e.message)); };
  return el('section', {}, el('h2', {}, 'النسخ الاحتياطي وإدخال البيانات من Excel'),
    el('h3', {}, 'نسخة احتياطية'), el('p', {}, 'ملف واحد فيه كل البيانات والمرفقات. احتفظ به خارج الجهاز (فلاشة أو سحابة). البرنامج أيضاً يحفظ نسخة تلقائية كل يوم، ونسخة قبل كل تشغيل.'),
    el('div', { class: 'row' }, el('a', { class: 'btn', href: '/api/backup', download: '' }, 'تنزيل نسخة احتياطية الآن'), field('استرجاع من نسخة احتياطية (.zip)', zip),
      button('استرجاع', async () => {
        if (!zip.files[0]) throw Error('اختر ملف النسخة الاحتياطية أولاً');
        if (!await ask('استرجاع نسخة احتياطية', el('p', {}, 'سيتم استبدال كل بيانات البرنامج الحالية بمحتوى النسخة (وتُحفظ نسخة من الحالية قبل الاستبدال). ستحتاج لتسجيل الدخول من جديد.'))) return;
        const r = await upload('restore', zip.files[0]); me = null; toast(`تم استرجاع ${r.count} كشف. سجل الدخول من جديد.`); render();
      }, 'danger')),
    el('h3', {}, 'إدخال الكشوف من ملف Excel'), el('p', {}, 'نزّل القالب، املأ كل كشف في صف (التاريخ، الماكينة، الأسطى، الارتكل، النوع، المرحلة، الدرجات، الساعات، الخصومات، العاملون)، ثم ارفعه ويحسب البرنامج كل الأرقام. لو في خطأ في أي صف لا يُستورد شيء ويظهر لك رقم الصف.'),
    el('div', { class: 'row' }, el('a', { class: 'btn', href: '/api/entries/template.xlsx', download: '' }, 'تنزيل قالب Excel'), field('حالة الكشوف المستوردة', mode), field('ملف Excel المملوء (.xlsx)', xl),
      button('رفع واستيراد', async () => {
        if (!xl.files[0]) throw Error('اختر ملف Excel أولاً');
        try { const r = await upload('import/excel?mode=' + mode.value, xl.files[0]); xl.value = ''; await reload(); toast(`تم استيراد ${r.added} كشف`); } catch (e) { await showError(e); }
      })));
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
  const mId = { v: null }, mName = el('input', { maxLength: 50, required: true }), mDept = el('select', {}, catalog.departments.map(d => el('option', { value: d.id }, d.name))), mActive = el('input', { type: 'checkbox', checked: true });
  const clear = () => { dId.v = mId.v = null; dName.value = mName.value = ''; dActive.checked = mActive.checked = true; };
  const deptTable = table(['القسم', 'وحدة القياس', 'الحالة', ''], catalog.departments.map(d => [d.name, d.unit, d.active ? 'يعمل' : 'موقوف', button('تعديل', async () => { dId.v = d.id; dName.value = d.name; dUnit.value = d.unit; dActive.checked = d.active; dName.closest('form').scrollIntoView({ block: 'center', behavior: 'smooth' }); toast('عدّل البيانات ثم اضغط حفظ'); }, 'alt')]));
  const sId = { v: null }, sName = el('input', { maxLength: 50, required: true }), sDept = el('select', {}, catalog.departments.map(d => el('option', { value: d.id }, d.name))), sP1 = el('input', { type: 'number', min: 0.01, step: 'any', required: true }), sP2 = el('input', { type: 'number', min: 0, step: 'any', required: true }), sActive = el('input', { type: 'checkbox', checked: true });
  const stageTable = table(['المرحلة', 'القسم', 'سعر الدرجة الأولى', 'سعر الدرجة التانية', 'الحالة', ''], catalog.stages.map(x => [x.name, catalog.departments.find(d => d.id === x.department)?.name, money(x.price1), money(x.price2), x.active ? 'تعمل' : 'موقوفة', button('تعديل', async () => { sId.v = x.id; sName.value = x.name; sDept.value = x.department; sP1.value = x.price1; sP2.value = x.price2; sActive.checked = x.active; sName.closest('form').scrollIntoView({ block: 'center', behavior: 'smooth' }); toast('عدّل البيانات ثم اضغط حفظ'); }, 'alt')]));
  const machTable = table(['الماكينة', 'القسم', 'الحالة', ''], catalog.machines.map(m => [m.name, catalog.departments.find(d => d.id === m.department)?.name, m.active ? 'تعمل' : 'موقوفة', button('تعديل', async () => { mId.v = m.id; mName.value = m.name; mDept.value = m.department; mActive.checked = m.active; mName.closest('form').scrollIntoView({ block: 'center', behavior: 'smooth' }); toast('عدّل البيانات ثم اضغط حفظ'); }, 'alt')]));
  const file = el('input', { type: 'file', accept: '.json' });
  return [
    dataTools(),
    el('section', {}, el('h2', {}, 'الأقسام'), el('form', { onsubmit: ev => { ev.preventDefault(); run(async () => { await api('departments', { id: dId.v, name: dName.value, unit: dUnit.value, active: dActive.checked }); clear(); await reload(); }, 'تم حفظ القسم'); } }, el('div', { class: 'grid' }, field('اسم القسم (مثل: الطباعة)', dName), field('وحدة القياس (قطعة، جوز، متر...)', dUnit), field('يعمل', dActive)), el('button', {}, 'حفظ القسم')), deptTable),
    el('section', {}, el('h2', {}, 'المراحل وأسعارها'), el('p', {}, 'المرحلة (مثل رجالي، حريمي) لها سعر للدرجة الأولى وسعر للدرجة التانية، والدرجة التالتة هالك ولا تُدفع. تغيير السعر يسري على الكشوف الجديدة فقط.'), el('form', { onsubmit: ev => { ev.preventDefault(); run(async () => { await api('stages', { id: sId.v, name: sName.value, department: +sDept.value, price1: +sP1.value, price2: +sP2.value, active: sActive.checked }); sId.v = null; sName.value = sP1.value = sP2.value = ''; sActive.checked = true; await reload(); }, 'تم حفظ المرحلة'); } }, el('div', { class: 'grid' }, field('اسم المرحلة', sName), field('القسم', sDept), field('سعر الدرجة الأولى (جنيه)', sP1), field('سعر الدرجة التانية (جنيه)', sP2), field('تعمل', sActive)), el('button', {}, 'حفظ المرحلة')), stageTable),
    el('section', {}, el('h2', {}, 'الماكينات'), el('p', {}, 'الماكينة الموقوفة لا تقبل كشوفاً جديدة وتبقى كشوفها القديمة. السعر يتحدد من المراحل (القسم ← المرحلة ← سعر الدرجة الأولى والثانية)، وتختار المرحلة عند إدخال الإنتاج.'), el('form', { onsubmit: ev => { ev.preventDefault(); run(async () => { await api('machines', { id: mId.v, name: mName.value, department: +mDept.value, active: mActive.checked }); clear(); await reload(); }, 'تم حفظ الماكينة'); } }, el('div', { class: 'grid' }, field('اسم الماكينة', mName), field('القسم', mDept), field('تعمل', mActive)), el('button', {}, 'حفظ الماكينة')), machTable),
    el('section', {}, el('h2', {}, 'المستخدمون'), el('form', { onsubmit: ev => { ev.preventDefault(); run(async () => { await api('users', { name: name.value, password: pass.value, role: +role.value, disabled: disabled.checked, machines: machines.filter(c => c.checked).map(c => +c.value) }); pass.value = ''; await loadUsers(); }, 'تم حفظ المستخدم'); } }, el('div', { class: 'grid' }, field('اسم المستخدم', name), field('كلمة المرور (اتركها فارغة للإبقاء)', pass), field('الدور', role), field('موقوف', disabled)), el('div', { class: 'row' }, 'الماكينات (بدون اختيار = الكل):', machines.map((c, i) => el('label', {}, mname(catalog.machines[i].id), c))), el('button', {}, 'حفظ المستخدم')), users),
    el('section', {}, el('h2', {}, 'استيراد بيانات برنامج Windows القديم'), el('p', {}, 'اختر الملف data.json من %LOCALAPPDATA%\\InjectionProduction. الكشوف المكررة يتم تجاهلها.'), el('div', { class: 'row' }, file, button('استيراد', async () => { if (!file.files[0]) throw Error('اختر الملف'); const r = await api('import/windows', JSON.parse((await file.files[0].text()).replace(/^\uFEFF/, ''))); await reload(); toast(`تم استيراد ${r.added} وتجاهل ${r.skipped}`); })))
  ];
}

function auditView() {
  const box = el('section', {}, el('h2', {}, 'سجل المراجعة'));
  run(async () => { const a = await api('audit'); box.append(el('p', {}, a.intact ? 'سلسلة السجل سليمة' : 'تحذير: تم العبث بالسجل'), historyTable(a.events)); });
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
