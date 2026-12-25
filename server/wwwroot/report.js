'use strict';
// Weekly machine report, three A4 pages in the look of the bonus statement:
//   1) full analysis of every number, 2) weekly account statement, 3) receipt and distribution responsibility of the machine master.
// Relies on helpers from app.js (el, money, sum, mname, mach, unit, stageName, catalog).

const RP_GOOD = '#138a55', RP_WARN = '#d9a21b', RP_BAD = '#d64545';
const rpInt = n => Math.round(Number(n)).toLocaleString('en-US');
const rpPct = (a, b) => (b > 0 ? a * 100 / b : 0);
const rpColor = p => (p >= 80 ? RP_GOOD : p >= 50 ? RP_WARN : RP_BAD);
const rpG1 = e => (e.version >= 2 ? e.grade1 : e.produced - e.rejected);
const rpG2 = e => (e.version >= 2 ? e.grade2 : 0);
const rpDate = iso => iso.replaceAll('-', '/');

function rpDonut(pct, color, size = 66) {
  const NS = 'http://www.w3.org/2000/svg', r = 34, c = 2 * Math.PI * r, p = Math.max(0, Math.min(100, pct));
  const mk = (tag, attrs) => { const n = document.createElementNS(NS, tag); for (const [k, v] of Object.entries(attrs)) n.setAttribute(k, v); return n; };
  const svg = mk('svg', { viewBox: '0 0 80 80', width: size, height: size });
  svg.append(mk('circle', { cx: 40, cy: 40, r, fill: 'none', stroke: '#e3e8ef', 'stroke-width': 9 }));
  svg.append(mk('circle', { cx: 40, cy: 40, r, fill: 'none', stroke: color, 'stroke-width': 9, 'stroke-dasharray': `${c * p / 100} ${c}`, transform: 'rotate(-90 40 40)' }));
  const t = mk('text', { x: 40, y: 45.5, 'text-anchor': 'middle', 'font-size': pct >= 1000 ? 13 : 16, 'font-weight': 700, fill: '#1d3557' });
  t.textContent = pct.toFixed(1) + '%'; svg.append(t);
  return svg;
}
const rpRing = (title, pct, color, ...lines) => el('div', { class: 'rp-card rp-ring' }, el('b', {}, title), rpDonut(pct, color), ...lines.map(l => el('small', {}, l)));
const rpStat = (title, value, sub, cls = '') => el('div', { class: 'rp-card rp-stat ' + cls }, el('small', {}, title), el('strong', {}, value), sub ? el('small', {}, sub) : null);
const rpInfo = pairs => el('div', { class: 'rp-info' }, pairs.map(([k, v]) => el('div', {}, el('span', {}, k), el('b', {}, v))));
const rpTitle = t => el('h3', { class: 'rp-h' }, t);
const rpSign = names => el('div', { class: 'rp-sign' }, names.map(n => el('div', {}, el('i'), el('span', {}, n))));

function rpTable(head, rows, foot, cls = '') {
  return el('table', { class: 'rp-table ' + cls }, el('thead', {}, el('tr', {}, head.map(h => el('th', {}, h)))),
    el('tbody', {}, rows.map(r => el('tr', {}, r.map(c => el('td', {}, c))))),
    foot ? el('tfoot', {}, el('tr', {}, foot.map(c => el('td', {}, c)))) : null);
}

function rpPage(n, total, badge, title, sub, body) {
  const d = new Date().toLocaleDateString('en-CA').replaceAll('-', '/');
  return el('div', { class: 'page rp' }, el('div', { class: 'rp-in' },
    el('div', { class: 'rp-head' }, el('img', { src: 'logo.png', alt: '' }), el('div', {}, el('h1', {}, 'شركة الغرباوى للتصنيع'), el('p', {}, title + (sub ? ' · ' + sub : ''))),
      el('div', { class: 'rp-badge' }, el('span', {}, d), el('b', {}, badge))),
    ...body,
    el('div', { class: 'rp-foot' }, el('span', { class: 'rp-m' }, 'M'), el('div', { class: 'rp-credit', dir: 'ltr' }, el('small', {}, 'Designed & Developed by'), el('b', {}, 'Mustafa Hussein — HR Consultant')), el('em', {}, `صفحة ${n}/${total}`))));
}

// Every printed page is exactly one A4 sheet: content that is slightly too tall is scaled down to fit, so a stray word never creates an extra sheet.
function rpFit() {
  const root = $('print'), keep = root.style.cssText;
  root.style.cssText = 'display:block;position:absolute;left:-10000px;top:0;width:194mm';
  const probe = el('div'); probe.style.cssText = 'height:277mm;width:1px'; root.append(probe);
  const avail = probe.offsetHeight; probe.remove();
  for (const page of root.querySelectorAll('.rp')) {
    const inner = page.firstElementChild;
    inner.style.cssText = 'height:auto;width:100%;transform:none';
    const natural = inner.offsetHeight;
    if (natural > avail) {
      const z = Math.max(0.55, avail / natural);
      inner.style.cssText = `width:${100 / z}%;height:${avail / z}px;transform:scale(${z})`;
    } else inner.style.cssText = `height:${avail}px`;
  }
  root.style.cssText = keep;
}
const rpSplit = (rows, first, per) => { const out = [rows.slice(0, first)]; for (let i = first; i < rows.length; i += per) out.push(rows.slice(i, i + per)); return out; };

function machineReport(m, from, days, list) {
  if (!list.length) throw Error('لا توجد كشوف لهذه الماكينة في الفترة المحددة');
  const approved = list.filter(e => e.stage === 8), paid = approved.filter(e => e.payout);
  const T = x => ({
    n: x.length, g1: sum(x, rpG1), g2: sum(x, rpG2), gross: sum(x, e => e.value), pd: sum(x, e => e.peelingDeduction), od: sum(x, e => e.otherDeduction),
    ins: sum(x, e => e.insurance), net: sum(x, e => e.net), peel: sum(x, e => (e.version >= 2 ? e.peeling : 0)), repair: sum(x, e => (e.version >= 2 ? e.repair : 0)), hours: sum(x, e => (e.version >= 2 ? e.hours : 0)),
  });
  const all = T(list), ok = T(approved), u = unit(m);
  const dept = catalog.departments.find(d => d.id === mach(m)?.department)?.name ?? '';
  const masters = [...new Set(list.map(e => e.master).filter(Boolean))].join(' / ') || '—';
  const last = days[days.length - 1], isWeek = days.length === 7 && from === weekStart(from);
  const week = `${rpDate(from)} – ${rpDate(last)}`, per = isWeek ? 'أسبوعي' : 'للفترة';
  const badge = approved.length === list.length ? (paid.length === approved.length ? 'تم الصرف' : 'معتمد للصرف') : `قيد الاعتماد (${approved.length}/${list.length})`;
  const sub = `${mname(m)} · ${dept}`;
  const ded = all.pd + all.od, dedAll = ded + all.ins;
  const q = rpPct(all.g1, all.g1 + all.g2), ap = rpPct(approved.length, list.length), pp = rpPct(sum(paid, e => e.net), ok.net), dp = rpPct(dedAll, all.gross);
  const dayRows = days.map(d => { const x = list.filter(e => e.date === d); return { d, t: T(x) }; });
  const maxDay = Math.max(1, ...dayRows.map(r => r.t.gross));
  const best = dayRows.reduce((a, b) => (b.t.gross > a.t.gross ? b : a));
  const stageIds = [...new Set(list.map(e => e.stageId))];
  const stageRows = stageIds.map(id => ({ id, t: T(list.filter(e => e.stageId === id)) })).sort((a, b) => b.t.gross - a.t.gross);

  const rows = list.slice().sort((a, b) => a.date.localeCompare(b.date)).map(e => [
    rpDate(e.date), e.product + (e.kind ? ' — ' + e.kind : ''), e.version >= 2 ? stageName(e.stageId) : '—',
    e.version >= 2 ? `${rpInt(e.grade1)} × ${money(e.price1)}` : `${rpInt(rpG1(e))} × ${money(e.price)}`, e.version >= 2 ? `${rpInt(e.grade2)} × ${money(e.price2)}` : '—',
    money(e.value), money(e.peelingDeduction), money(e.otherDeduction), money(e.insurance), money(e.net), (e.stage === 8 ? (e.payout ? 'تم الصرف' : e.adminApproved ? 'معتمد (مدير النظام)' : 'معتمد') : 'قيد الاعتماد') + (e.adminEdited ? ' *' : '')]);
  const chunks = rpSplit(rows, 22, 38), total = 2 + chunks.length;

  // ---- page 1: analysis
  const bars = (days.length > 10 ? dayRows.filter(r => r.t.n) : dayRows).map(({ d, t }) => {
    const fill = el('i'); fill.style.width = (t.gross * 100 / maxDay) + '%';
    return [rpDate(d), t.n || '—', t.n ? rpInt(t.g1 + t.g2) : '—', t.n ? money(t.gross) : '—', t.n ? money(t.pd + t.od + t.ins) : '—', t.n ? money(t.net) : '—', el('div', { class: 'rp-bar' }, fill)];
  });
  const stageTable = rpTable(['المرحلة', `درجة أولى (${u})`, `درجة ثانية (${u})`, 'القيمة (جنيه)', 'نسبة المرحلة', 'مؤشر'],
    stageRows.map(({ id, t }) => { const p = rpPct(t.gross, all.gross); return [stageName(id), rpInt(t.g1), rpInt(t.g2), money(t.gross), p.toFixed(1) + '%', rpDonut(p, rpColor(p), 34)]; }),
    ['الإجمالي', rpInt(all.g1), rpInt(all.g2), money(all.gross), '100%', '']);
  const p1 = rpPage(1, total, badge, 'تحليل إنتاج ' + per, sub, [
    rpInfo([['الماكينة / القسم', `${mname(m)} — ${dept}`], ['أسطى الماكينة', masters], [isWeek ? 'الأسبوع (أربعاء – ثلاثاء)' : 'الفترة', week], ['عدد الكشوف', `${all.n} (معتمد ${approved.length})`]]),
    el('div', { class: 'rp-grid4' }, rpRing('جودة الإنتاج (درجة أولى)', q, rpColor(q), `${rpInt(all.g1)} من ${rpInt(all.g1 + all.g2)} ${u}`, `درجة ثانية ${rpInt(all.g2)}`),
      rpRing('نسبة الكشوف المعتمدة', ap, rpColor(ap), `${approved.length} من ${list.length} كشف`, `صافي معتمد ${money(ok.net)}`),
      rpRing('نسبة المصروف من المعتمد', pp, ok.net ? rpColor(pp) : '#9aa7b5', `مصروف ${money(sum(paid, e => e.net))}`, `من ${money(ok.net)} جنيه`),
      rpRing('نسبة الخصومات من القيمة', dp, dp <= 5 ? RP_GOOD : dp <= 15 ? RP_WARN : RP_BAD, `خصومات ${money(ded)}`, `تأمينات ${money(all.ins)}`)),
    el('div', { class: 'rp-grid4' }, rpStat('صافي المستحق للأسطى', money(all.net) + ' ج.م', 'بعد الخصومات والتأمينات', 'rp-net'), rpStat('إجمالي قيمة الإنتاج', money(all.gross) + ' ج.م', 'قبل الخصومات'),
      rpStat('تسليخ غير مسموح به + أخرى', money(ded) + ' ج.م', `${money(all.pd)} + ${money(all.od)}`), rpStat('تأمينات العاملين', money(all.ins) + ' ج.م', 'تُخصم من نصيب المؤمَّن عليه')),
    el('div', { class: 'rp-grid4' }, rpStat(`إنتاج مقبول (${u})`, rpInt(all.g1 + all.g2), `أولى ${rpInt(all.g1)} · ثانية ${rpInt(all.g2)}`), rpStat('تسليخ / تصليح', `${rpInt(all.peel)} / ${rpInt(all.repair)}`, u),
      rpStat('ساعات العمل', all.hours ? all.hours.toLocaleString('en-US') : '—', all.hours ? `${(all.n)} كشف` : ''), rpStat('إنتاجية الساعة', all.hours ? `${(( all.g1 + all.g2) / all.hours).toFixed(1)} ${u}` : '—', all.hours ? `${money(all.net / all.hours)} ج.م صافي/ساعة` : '')),
    rpTitle('التحليل حسب المرحلة'), stageTable,
    rpTitle('التحليل اليومي'), rpTable(['اليوم', 'الكشوف', `الإنتاج (${u})`, 'القيمة', 'الخصومات والتأمينات', 'الصافي', 'مؤشر'], bars, ['الإجمالي', all.n, rpInt(all.g1 + all.g2), money(all.gross), money(dedAll), money(all.net), '']),
    el('div', { class: 'rp-note' }, el('b', {}, 'تفصيل الحساب:'),
      el('p', {}, `القيمة = Σ (درجة أولى × سعر المرحلة + درجة ثانية × سعر المرحلة) = ${money(all.gross)} جنيه من ${all.n} كشف. الدرجة الثالثة هالك ولا تُحتسب.`),
      el('p', {}, `الخصومات: تسليخ غير مسموح به ${money(all.pd)} + خصومات أخرى ${money(all.od)} = ${money(ded)} · التأمينات ${money(all.ins)} (${new Set(list.flatMap(e => e.shares.filter(s => s.insurance > 0).map(s => s.name))).size} عامل).`),
      el('p', {}, `الصافي = ${money(all.gross)} − ${money(ded)} − ${money(all.ins)} = ${money(all.net)} جنيه · أعلى يوم إنتاجاً ${rpDate(best.d)} بقيمة ${money(best.t.gross)} · جودة الدرجة الأولى ${q.toFixed(1)}%.`)),
    rpSign(['مسجل الإنتاج', 'التكاليف', 'رئيس المرتبات', 'مدير الموارد البشرية']),
  ]);

  // ---- page 2 (and continuation pages): weekly account statement
  const byWorker = new Map();
  for (const e of list) for (const s of e.shares) { const w = byWorker.get(s.name) ?? { before: 0, ins: 0 }; w.before += Math.round((s.amount + s.insurance) * 100); w.ins += Math.round(s.insurance * 100); byWorker.set(s.name, w); }
  const wrows = [...byWorker].map(([n, w]) => [n, money(w.before / 100), money(w.ins / 100), money((w.before - w.ins) / 100)]);
  const tHead = ['التاريخ', 'الارتكل / النوع', 'المرحلة', 'درجة أولى × السعر', 'درجة ثانية × السعر', 'القيمة', 'تسليخ غير مسموح به', 'خصومات أخرى', 'تأمينات', 'الصافي', 'الحالة'];
  const tFoot = ['الإجمالي', '', '', rpInt(all.g1) + ' ' + u, rpInt(all.g2) + ' ' + u, money(all.gross), money(all.pd), money(all.od), money(all.ins), money(all.net), ''];
  const p2s = chunks.map((chunk, k) => {
    const last = k === chunks.length - 1;
    return rpPage(2 + k, total, badge, 'كشف حساب إنتاج ' + per + (k ? ' (تابع)' : ''), sub, [
      k === 0 ? rpInfo([['الماكينة / القسم', `${mname(m)} — ${dept}`], ['أسطى الماكينة', masters], [isWeek ? 'الأسبوع' : 'الفترة', week], isWeek ? ['موعد الصرف (الخميس)', rpDate(addDays(from, 8))] : ['عدد الأيام', String(days.length)]]) : null,
      k === 0 ? el('div', { class: 'rp-grid4' }, rpStat('إجمالي قيمة الإنتاج', money(all.gross) + ' ج.م'), rpStat('الخصومات', money(ded) + ' ج.م', `تسليخ ${money(all.pd)} · أخرى ${money(all.od)}`), rpStat('التأمينات', money(all.ins) + ' ج.م'), rpStat('الصافي', money(all.net) + ' ج.م', 'المستحق للأسطى', 'rp-net')) : null,
      rpTitle('بيان الكشوف: الإنتاج المحسوب وسعره والخصومات'),
      rpTable(tHead, chunk, last ? tFoot : null, 'nw'),
      ...(last ? [
        list.some(e => e.otherNote) ? el('div', { class: 'rp-note' }, el('b', {}, 'بيان الخصومات الأخرى:'), ...list.filter(e => e.otherNote).map(e => el('p', {}, `${rpDate(e.date)} — ${e.otherNote}: ${money(e.otherDeduction)} جنيه`))) : null,
        list.some(e => e.adminEdited) ? el('div', { class: 'rp-admin' }, 'تنبيه: ' + list.filter(e => e.adminEdited).length + ' كشف عُدّل بواسطة مدير النظام بعد الاعتماد (راجع سجل الكشف).') : null,
        rpTitle('توزيع المستحق على العاملين'),
        rpTable(['العامل', 'النصيب بعد خصم التسليخ والأخرى', 'تأمينات', 'الصافي المستحق'], wrows, ['الإجمالي', money(sum(wrows, r => Number(r[1].replaceAll(',', '')))), money(all.ins), money(all.net)]),
        rpSign(['مسجل الإنتاج', 'مهندس الإنتاج', 'التكاليف', 'مدير الموارد البشرية'])] : []),
    ]);
  });

  // ---- page 3: receipt of money and distribution responsibility
  const rec = new Map();
  for (const e of approved) for (const s of e.shares) { const w = rec.get(s.name) ?? { amount: 0, ins: 0 }; w.amount += Math.round(s.amount * 100); w.ins += Math.round(s.insurance * 100); rec.set(s.name, w); }
  const rrows = [...rec].map(([n, w]) => [n, money(w.ins / 100), money(w.amount / 100), '', '']);
  const p3 = rpPage(total, total, badge, 'إقرار استلام وصرف مستحقات الإنتاج', sub, [
    rpInfo([['أسطى الماكينة', masters], ['الماكينة / القسم', `${mname(m)} — ${dept}`], [isWeek ? 'الأسبوع' : 'الفترة', week], ['كشوف الإقرار', `${approved.length} معتمد من ${list.length}` + (approved.some(e => e.adminApproved) ? ` (منها ${approved.filter(e => e.adminApproved).length} باعتماد مدير النظام)` : '')]]),
    approved.length < list.length ? el('div', { class: 'rp-warn' }, `تنبيه: ${list.length - approved.length} كشف لم يُعتمد نهائياً بعد، والإقرار أدناه يشمل الكشوف المعتمدة فقط.`) : null,
    el('div', { class: 'rp-grid4' }, rpStat('قيمة الكشوف المعتمدة', money(ok.gross) + ' ج.م'), rpStat('الخصومات', money(ok.pd + ok.od) + ' ج.م'), rpStat('التأمينات', money(ok.ins) + ' ج.م'), rpStat('صافي المبلغ المستلم', money(ok.net) + ' ج.م', isWeek ? 'يُصرف يوم الخميس' : 'صافي الفترة', 'rp-net')),
    rpTitle('إقرار'),
    el('div', { class: 'rp-note' },
      el('p', {}, `أقر أنا / ${masters === '—' ? '.................................' : masters} أسطى ${mname(m)} بأنني استلمت من الشركة مبلغ ${money(ok.net)} جنيه فقط (صافي مستحقات إنتاج الفترة ${week}) بعد خصم ${money(ok.pd + ok.od)} جنيه خصومات و${money(ok.ins)} جنيه تأمينات.`),
      el('p', {}, 'وأتعهد بأنني المسؤول مسؤولية كاملة عن صرف هذا المبلغ للعاملين معي كلٌّ بحسب المستحق له في الجدول أدناه، وعن إعادة أي مبلغ متبقٍّ للشركة.'),
      el('p', {}, 'وألتزم بتسليم هذا الكشف موقَّعاً من كل عامل بما يفيد استلامه نصيبه، ولا تتحمل الشركة أي مطالبة من العاملين بعد توقيعي على هذا الإقرار.')),
    rpTitle('كشف صرف العاملين'),
    rpTable(['العامل', 'تأمينات (خصم)', 'المستحق (جنيه)', 'التوقيع بالاستلام', 'التاريخ'], rrows.length ? rrows : [['—', '—', '—', '', '']], ['الإجمالي', money(ok.ins), money(ok.net), '', '']),
    el('div', { class: 'rp-grid3' }, el('div', { class: 'rp-card rp-line' }, el('span', {}, 'اسم الأسطى'), el('i')), el('div', { class: 'rp-card rp-line' }, el('span', {}, 'الرقم القومي'), el('i')), el('div', { class: 'rp-card rp-line' }, el('span', {}, 'تاريخ الاستلام'), el('i'))),
    rpSign(['توقيع أسطى الماكينة', 'مسؤول الصرف', 'مدير الموارد البشرية']),
  ]);
  printArea(p1, ...p2s, p3);
}
