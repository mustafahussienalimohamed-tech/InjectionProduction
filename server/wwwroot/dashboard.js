'use strict';
// Colourful analysis dashboard (date range from/to) with PDF export, plus the colourful period report used by the reports page.
// Repair rule: repair pieces should stay at or below 1% of the produced pieces; above that is flagged as danger.
const DB_REPAIR_LIMIT = 1;
const DB_COLORS = ['#0f7f72', '#2f9bd3', '#e16f18', '#7c5cbf', '#d9a21b', '#138a55', '#d64545', '#1d3557'];
let dbRange = { from: '', to: '', machine: 0 };

const dbYmd = d => d.toLocaleDateString('en-CA');
const dbMonth = off => { const t = new Date(today() + 'T12:00:00'); return [dbYmd(new Date(t.getFullYear(), t.getMonth() + off, 1, 12)), dbYmd(new Date(t.getFullYear(), t.getMonth() + off + 1, 0, 12))]; };
const dbFmt = n => (n >= 100 ? rpInt(n) : (+n).toFixed(1));

function dbAgg(list) {
  const v2 = list.filter(e => e.version >= 2);
  const pieces = sum(list, e => rpG1(e) + rpG2(e)), p2 = sum(v2, e => e.grade1 + e.grade2), hours = sum(v2, e => e.hours);
  const a = { n: list.length, g1: sum(list, rpG1), g2: sum(list, rpG2), pieces, gross: sum(list, e => e.value), net: sum(list, e => e.net),
    ded: sum(list, e => e.deductions + e.insurance), pd: sum(list, e => e.peelingDeduction), peel: sum(v2, e => e.peeling), repair: sum(v2, e => e.repair), hours, p2 };
  a.q = pieces ? a.g1 * 100 / pieces : 0;
  a.perHour = hours ? p2 / hours : 0;
  a.valueHour = hours ? sum(v2, e => e.value) / hours : 0;
  a.repairPct = p2 ? a.repair * 100 / p2 : 0;
  a.peelPct = p2 ? a.peel * 100 / p2 : 0;
  return a;
}
function dbGroup(list, keyOf) {
  const m = new Map();
  for (const e of list) { const k = keyOf(e); (m.get(k) ?? m.set(k, []).get(k)).push(e); }
  return [...m].map(([label, x]) => ({ label, ...dbAgg(x) })).sort((a, b) => b.gross - a.gross);
}
const dbRepairColor = p => (p > DB_REPAIR_LIMIT ? RP_BAD : p > DB_REPAIR_LIMIT * 0.8 ? RP_WARN : RP_GOOD);
const dbBadge = (pct, has = true) => has ? el('span', { class: 'db-badge ' + (pct > DB_REPAIR_LIMIT ? 'bad' : pct > DB_REPAIR_LIMIT * 0.8 ? 'warn' : 'ok') }, (pct > DB_REPAIR_LIMIT ? '⚠ ' : '') + pct.toFixed(2) + '%') : el('span', {}, '—');

function dbSvg(tag, attrs, text) {
  const n = document.createElementNS('http://www.w3.org/2000/svg', tag);
  for (const [k, v] of Object.entries(attrs)) n.setAttribute(k, v);
  if (text !== undefined) n.textContent = text;
  return n;
}

// Value per day (or per week for long periods) as coloured columns.
function dbTrend(list, from, to) {
  const days = []; for (let d = from; d <= to && days.length < 400; d = addDays(d, 1)) days.push(d);
  const weekly = days.length > 45, key = d => (weekly ? weekStart(d) : d);
  const keys = [...new Set(days.map(key))];
  const rows = keys.map(k => ({ k, a: dbAgg(list.filter(e => key(e.date) === k)) }));
  const W = 720, H = 230, pl = 8, pb = 34, pt = 24, max = Math.max(1, ...rows.map(r => r.a.gross)), bw = (W - pl * 2) / rows.length;
  const svg = dbSvg('svg', { viewBox: `0 0 ${W} ${H}`, class: 'db-trend', role: 'img' });
  for (const f of [0.25, 0.5, 0.75, 1]) svg.append(dbSvg('line', { x1: pl, x2: W - pl, y1: pt + (H - pt - pb) * (1 - f), y2: pt + (H - pt - pb) * (1 - f), stroke: '#e3e8ef', 'stroke-dasharray': '3 4' }));
  const step = Math.ceil(rows.length / 14), best = rows.reduce((a, b) => (b.a.gross > a.a.gross ? b : a), rows[0]);
  rows.forEach((r, i) => {
    const h = (H - pt - pb) * r.a.gross / max, x = pl + i * bw + bw * 0.14, w = bw * 0.72, y = H - pb - h;
    const bar = dbSvg('rect', { x, y, width: w, height: Math.max(h, r.a.gross ? 2 : 0), rx: 4, fill: r === best && r.a.gross ? '#e16f18' : DB_COLORS[0] });
    bar.append(dbSvg('title', {}, `${rpDate(r.k)}${weekly ? ' (أسبوع)' : ''}: ${money(r.a.gross)} جنيه — ${rpInt(r.a.pieces)} جوز`));
    svg.append(bar);
    if (rows.length <= 16 && r.a.gross) svg.append(dbSvg('text', { x: x + w / 2, y: y - 5, 'text-anchor': 'middle', 'font-size': 10, fill: '#1d3557', 'font-weight': 600 }, rpInt(r.a.gross)));
    if (i % step === 0) svg.append(dbSvg('text', { x: x + w / 2, y: H - 14, 'text-anchor': 'middle', 'font-size': 10, fill: '#6b7886' }, r.k.slice(5).replace('-', '/')));
  });
  return svg;
}

// Horizontal bars: label, coloured bar for value, and a small line with pieces / per hour / repair %.
function dbBars(rows, limit = 12) {
  const max = Math.max(1, ...rows.map(r => r.gross));
  return el('div', { class: 'db-bars' }, rows.slice(0, limit).map((r, i) => {
    const fill = el('i'); fill.style.width = (r.gross * 100 / max) + '%'; fill.style.background = DB_COLORS[i % DB_COLORS.length];
    return el('div', { class: 'db-row' }, el('b', {}, r.label || '—'), el('div', { class: 'db-track' }, fill), el('strong', {}, money(r.gross)),
      el('small', {}, `${rpInt(r.pieces)} جوز`, r.hours ? ` · ${dbFmt(r.perHour)}/ساعة` : '', ' · تصليح ', dbBadge(r.repairPct, r.p2 > 0)));
  }));
}

function dbGauge(pct) {
  const fill = el('i'); fill.style.width = Math.min(100, pct / (DB_REPAIR_LIMIT * 2) * 100) + '%'; fill.style.background = dbRepairColor(pct);
  const mark = el('u'); mark.style.right = '50%';
  return el('div', { class: 'db-gauge' }, el('div', { class: 'db-gtrack' }, fill, mark), el('small', {}, `الحد المسموح ${DB_REPAIR_LIMIT}% من الإنتاج`));
}

function dbKpis(a) {
  const card = (title, value, sub, cls = '') => rpStat(title, value, sub, cls);
  const rep = el('div', { class: 'rp-card rp-stat ' + (a.repairPct > DB_REPAIR_LIMIT ? 'db-danger' : 'db-safe') }, el('small', {}, 'نسبة التصليح'), el('strong', {}, a.p2 ? a.repairPct.toFixed(2) + '%' : '—'), el('small', {}, `${rpInt(a.repair)} جوز تصليح`), dbGauge(a.repairPct));
  return [
    el('div', { class: 'rp-grid4' }, card('إجمالي قيمة الإنتاج', money(a.gross) + ' ج.م', `${a.n} كشف`), card('الصافي بعد الخصومات', money(a.net) + ' ج.م', `خصومات وتأمينات ${money(a.ded)}`, 'rp-net'),
      card('الإنتاج المقبول', rpInt(a.pieces) + ' جوز', `أولى ${rpInt(a.g1)} · ثانية ${rpInt(a.g2)}`), card('جودة الدرجة الأولى', a.q.toFixed(1) + '%', 'من الإنتاج المقبول')),
    el('div', { class: 'rp-grid4' }, card('متوسط الإنتاج في الساعة', a.hours ? dbFmt(a.perHour) + ' جوز' : '—', a.hours ? `${rpInt(a.hours)} ساعة عمل` : 'لا توجد ساعات'), card('قيمة إنتاج الساعة', a.hours ? money(a.valueHour) + ' ج.م' : '—', 'قبل الخصومات'),
      rep, card('نسبة التسليخ', a.p2 ? a.peelPct.toFixed(2) + '%' : '—', `${rpInt(a.peel)} جوز · خصم غير مسموح ${money(a.pd)}`)),
  ];
}

function dbMix(a) {
  return el('div', { class: 'db-mix' }, rpDonut(a.q, rpColor(a.q), 120),
    el('div', {}, el('p', {}, el('i', { class: 'dot g1' }), `درجة أولى: ${rpInt(a.g1)} جوز`), el('p', {}, el('i', { class: 'dot g2' }), `درجة ثانية: ${rpInt(a.g2)} جوز`), el('p', {}, 'الدرجة الثالثة هالك ولا تُحتسب')));
}

function dbRepairTable(rows, label) {
  return rpTable([label, 'الإنتاج (جوز)', 'تصليح', 'نسبة التصليح', 'تسليخ', 'نسبة التسليخ', 'خصم تسليخ غير مسموح', 'متوسط/ساعة'],
    rows.slice().sort((a, b) => b.repairPct - a.repairPct).map(r => [r.label || '—', rpInt(r.pieces), r.p2 ? rpInt(r.repair) : '—', dbBadge(r.repairPct, r.p2 > 0), r.p2 ? rpInt(r.peel) : '—', r.p2 ? r.peelPct.toFixed(2) + '%' : '—', money(r.pd), r.hours ? dbFmt(r.perHour) : '—']), null, 'nw');
}

function dbOver(list) { return [...dbGroup(list, e => mname(e.machine)).map(r => ['ماكينة', r]), ...dbGroup(list, e => e.product).map(r => ['ارتكل', r])]  .filter(([, r]) => r.p2 > 0 && r.repairPct > DB_REPAIR_LIMIT); }
function dbAlerts(list, a) {
  const over = dbOver(list);
  if (!over.length && a.repairPct <= DB_REPAIR_LIMIT) return el('div', { class: 'db-alert ok' }, `✔ نسبة التصليح ضمن الحد المسموح (${DB_REPAIR_LIMIT}%) في هذه الفترة.`);
  return el('div', { class: 'db-alert bad' }, el('b', {}, `⚠ تنبيه خطر: التصليح أعلى من ${DB_REPAIR_LIMIT}% من الإنتاج`),
    a.repairPct > DB_REPAIR_LIMIT ? el('p', {}, `النسبة الإجمالية ${a.repairPct.toFixed(2)}%`) : null,
    el('p', {}, over.map(([k, r]) => `${k} ${r.label}: ${r.repairPct.toFixed(2)}%`).join(' · ')));
}

function dbData() {
  const list = live().filter(e => e.date >= dbRange.from && e.date <= dbRange.to && (!dbRange.machine || e.machine === dbRange.machine));
  return { list, a: dbAgg(list) };
}
const dbSection = (title, ...body) => el('section', { class: 'db-card' }, el('h2', {}, title), ...body);

function dashboard() {
  dbRange.from ||= weekStart(today()); dbRange.to ||= addDays(dbRange.from, 6);
  const from = el('input', { type: 'date', value: dbRange.from }), to = el('input', { type: 'date', value: dbRange.to });
  const machine = machineSelect(seenMachines(), dbRange.machine, 'كل الماكينات');
  const apply = (f, t) => { dbRange = { from: f, to: t, machine: +machine.value }; render(); };
  for (const c of [from, to, machine]) c.onchange = () => apply(from.value <= to.value ? from.value : to.value, from.value <= to.value ? to.value : from.value);
  const w = weekStart(today());
  const presets = [['هذا الأسبوع', w, addDays(w, 6)], ['الأسبوع الماضي', addDays(w, -7), addDays(w, -1)], ['هذا الشهر', ...dbMonth(0)], ['الشهر الماضي', ...dbMonth(-1)], ['آخر 30 يوم', addDays(today(), -29), today()]];
  const { list, a } = dbData();
  const stat = (title, value, target) => el('section', { class: 'stat', onclick: () => go(target) }, title, el('b', {}, value));
  const empty = list.length === 0;
  return [
    el('section', { class: 'db-filter' }, el('div', { class: 'row' }, field('من تاريخ', from), field('إلى تاريخ', to), field('الماكينة', machine), button('تصدير PDF', async () => { if (empty) throw Error('لا توجد كشوف في الفترة المحددة'); dashboardPdf(); })),
      el('div', { class: 'db-presets' }, presets.map(([t, f, e]) => el('button', { class: dbRange.from === f && dbRange.to === e ? 'on' : '', onclick: () => apply(f, e) }, t)))),
    el('div', { class: 'grid' }, stat('بانتظار الاعتماد', live().filter(e => e.stage < 8).length, 'list'), stat('مطلوب منك', entries.filter(needsMe).length, 'list')),
    empty ? el('section', { class: 'db-card' }, el('p', {}, `لا توجد كشوف من ${rpDate(dbRange.from)} إلى ${rpDate(dbRange.to)}. غيّر الفترة من الأعلى.`)) : el('div', { class: 'db' },
      dbAlerts(list, a), ...dbKpis(a),
      el('div', { class: 'db-two' }, dbSection('قيمة الإنتاج ' + (rpDate(dbRange.from) === rpDate(dbRange.to) ? 'اليوم' : 'بالأيام'), dbTrend(list, dbRange.from, dbRange.to)), dbSection('الدرجة الأولى والثانية', dbMix(a))),
      el('div', { class: 'db-two' }, dbSection('حسب الماكينة', dbBars(dbGroup(list, e => mname(e.machine)))), dbSection('حسب الارتكل', dbBars(dbGroup(list, e => e.product)))),
      el('div', { class: 'db-two' }, dbSection('حسب النوع', dbBars(dbGroup(list, e => e.kind || '—'))), dbSection('حسب المرحلة', dbBars(dbGroup(list, e => (e.version >= 2 ? stageName(e.stageId) : 'كشوف قديمة'))))),
      dbSection('تحليل التصليح والتسليخ حسب الماكينة', dbRepairTable(dbGroup(list, e => mname(e.machine)), 'الماكينة')),
      dbSection('تحليل التصليح والتسليخ حسب الارتكل', dbRepairTable(dbGroup(list, e => e.product), 'الارتكل')),
      dbSection('أحدث الكشوف', table(['الماكينة', 'التاريخ', 'الارتكل', 'القيمة', 'المرحلة'], list.slice(0, 10).map(e => [mname(e.machine), e.date, e.product, money(e.value), e.stageName])))),
  ];
}

function dashboardPdf() {
  const { list, a } = dbData();
  const machineName = dbRange.machine ? mname(dbRange.machine) : 'كل الماكينات';
  const info = rpInfo([['الفترة', `من ${rpDate(dbRange.from)} إلى ${rpDate(dbRange.to)}`], ['الماكينة', machineName], ['عدد الكشوف', String(a.n)], ['حد التصليح المسموح', DB_REPAIR_LIMIT + '% من الإنتاج']]);
  const badge = a.repairPct > DB_REPAIR_LIMIT || dbOver(list).length ? 'تصليح فوق الحد' : 'ضمن الحدود';
  const sub = `${rpDate(dbRange.from)} – ${rpDate(dbRange.to)}`;
  const p1 = rpPage(1, 2, badge, 'لوحة متابعة وتحليل الإنتاج', sub, [info, dbAlerts(list, a), ...dbKpis(a),
    el('div', { class: 'db-two' }, dbSection('قيمة الإنتاج بالأيام', dbTrend(list, dbRange.from, dbRange.to)), dbSection('الدرجة الأولى والثانية', dbMix(a))),
    el('div', { class: 'db-two' }, dbSection('حسب الماكينة', dbBars(dbGroup(list, e => mname(e.machine)), 8)), dbSection('حسب الارتكل', dbBars(dbGroup(list, e => e.product), 8)))]);
  const p2 = rpPage(2, 2, badge, 'لوحة متابعة وتحليل الإنتاج', sub, [
    el('div', { class: 'db-two' }, dbSection('حسب النوع', dbBars(dbGroup(list, e => e.kind || '—'), 8)), dbSection('حسب المرحلة', dbBars(dbGroup(list, e => (e.version >= 2 ? stageName(e.stageId) : 'كشوف قديمة')), 8))),
    dbSection('تحليل التصليح والتسليخ حسب الماكينة', dbRepairTable(dbGroup(list, e => mname(e.machine)), 'الماكينة')),
    dbSection('تحليل التصليح والتسليخ حسب الارتكل', dbRepairTable(dbGroup(list, e => e.product).slice(0, 14), 'الارتكل'))]);
  printArea(p1, p2);
}

// Colourful period report for the reports page (A4, colours kept in print/PDF).
function periodReport(list, from, to, machineId) {
  const a = dbAgg(list), sorted = list.slice().sort((x, y) => x.date.localeCompare(y.date));
  const rows = sorted.map(e => { const p = e.version >= 2 ? e.grade1 + e.grade2 : 0; return [rpDate(e.date).slice(5), mname(e.machine), e.master || '—', e.product, e.kind || '', e.version >= 2 ? stageName(e.stageId) : '—', rpInt(rpG1(e)), e.version >= 2 ? rpInt(e.grade2) : '—', e.version >= 2 ? rpInt(e.peeling) : '—',
    e.version >= 2 ? rpInt(e.repair) : '—', e.version >= 2 ? dbBadge(p ? e.repair * 100 / p : 0, p > 0) : '—', e.version >= 2 ? e.hours : '—', money(e.value), money(e.deductions + e.insurance), money(e.net), e.stage === 8 ? (e.payout ? 'مصروف' : e.adminApproved ? 'معتمد (مدير)' : 'معتمد') : 'قيد الاعتماد']; });
  const wt = new Map();
  for (const e of list) for (const s of e.shares) wt.set(s.name, (wt.get(s.name) ?? 0) + Math.round(s.amount * 100));
  const sub = `${rpDate(from)} – ${rpDate(to)}`;
  const chunks = rpSplit(rows, 13, 36), lastRows = chunks[chunks.length - 1].length;
  const merge = lastRows <= (chunks.length === 1 ? 6 : 14), total = merge ? chunks.length : chunks.length + 1; // short tail shares the last table page, so no near-empty sheet is added
  const head = ['التاريخ', 'الماكينة', 'الأسطى', 'الارتكل', 'النوع', 'المرحلة', 'أولى', 'ثانية', 'تسليخ', 'تصليح', '% تصليح', 'ساعات', 'القيمة', 'الخصومات', 'الصافي', 'الحالة'];
  const foot = ['الإجمالي', '', '', '', '', '', rpInt(a.g1), rpInt(a.g2), rpInt(a.peel), rpInt(a.repair), a.p2 ? a.repairPct.toFixed(2) + '%' : '—', rpInt(a.hours), money(a.gross), money(a.ded), money(a.net), ''];
  const tail = () => [el('div', { class: 'db-two' }, dbSection('حسب الماكينة', dbBars(dbGroup(list, e => mname(e.machine)), 6)), dbSection('حسب الارتكل', dbBars(dbGroup(list, e => e.product), 6))),
    rpTitle('مستحقات العاملين'), rpTable(['العامل', 'المستحق (جنيه)'], [...wt].map(([n, c]) => [n, money(c / 100)]), ['الإجمالي', money(sum([...wt.values()], c => c) / 100)])];
  const pages = chunks.map((chunk, k) => rpPage(k + 1, total, `${a.n} كشف`, 'تقرير الإنتاج' + (k ? ' (تابع)' : ''), sub, [
    k === 0 ? rpInfo([['الفترة', `من ${rpDate(from)} إلى ${rpDate(to)}`], ['الماكينة', machineId ? mname(machineId) : 'كل الماكينات'], ['إجمالي القيمة', money(a.gross) + ' جنيه'], ['الصافي بعد الخصومات', money(a.net) + ' جنيه']]) : null,
    ...(k === 0 ? [...dbKpis(a), dbAlerts(list, a)] : []),
    rpTitle('تفصيل الكشوف'), rpTable(head, chunk, k === chunks.length - 1 ? foot : null, 'fit'),
    ...(merge && k === chunks.length - 1 ? tail() : [])]));
  if (!merge) pages.push(rpPage(total, total, `${a.n} كشف`, 'تقرير الإنتاج', sub, tail()));
  printArea(...pages);
}
