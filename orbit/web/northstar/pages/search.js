// Ask ORBIT: the search box and its answers

/* ============================================================ ASK ORBIT */
// SAMPLE: the questions it can answer so far. re: the words it looks for, run: works out the answer. They're tried from the top and the first match wins, so put the most specific first.
// run gives back a the sentence, cols the headings, rows the table (the customer's name has to be in the first or second column, so the row can open them), used where it came from.
// In the full version a question would go to ORBIT's service, which reads every connected source. Never send customer names to an outside AI without Softcat's sign-off
const ASKS = [
  { re: /renew.*(problem|broken|error|issue|connector)|(problem|broken|error|connector).*renew/i, run: () => { const r = CUST.filter((c) => c.ren <= 60 && c.err.length).sort((a, b) => a.ren - b.ren); return { a: `<b>${plural(r.length, 'customer')}</b> ${r.length === 1 ? 'renews in the next 60 days and has' : 'renew in the next 60 days and have'} open technical problems, worth <b>${gbp(r.reduce((s, c) => s + c.val, 0))}</b> in renewals. Contoso is the most urgent.`, cols: ['Customer', 'Renews in', 'Problem', 'Value'], rows: r.map((c) => [c.n, `${plural(c.ren, 'day')}`, c.err[0], gbp(c.val)]), used: ['Snow Atlas', 'Renewals', 'ServiceNow'] }; } },
  { re: /block|readiness|report/i, run: () => { const r = CUST.filter((c) => c.rd < 60).sort((a, b) => a.rd - b.rd); return { a: `<b>${r.length} reports</b> are blocked this month. Most are caused by missing inventory, which the Technical team can fix.`, cols: ['Customer', 'Readiness', 'Why'], rows: r.map((c) => [c.n, `${c.rd} / 100`, c.err[0] || 'Licences not entered']), used: ['Snow Atlas', 'Renewals'] }; } },
  { re: /sav|money|spare|cost/i, run: () => { const r = CUST.slice().sort((a, b) => b.save - a.save).slice(0, 6); return { a: `Customers could save about <b>${gbp(CUST.reduce((s, c) => s + c.save, 0))}</b> at renewal by removing spare licences. These 6 account for <b>${gbp(r.reduce((s, c) => s + c.save, 0))}</b>.`, cols: ['Customer', 'Could save', 'Renews in'], rows: r.map((c) => [c.n, gbp(c.save), `${plural(c.ren, 'day')}`]), used: ['Snow Atlas', 'Renewals'] }; } },
  { re: /flexera/i, run: () => { const r = CASES.filter((k) => k.src === 'Flexera'); return { a: `<b>${r.length} Flexera cases</b> are waiting on your reply. The oldest has been waiting a day.`, cols: ['Case', 'Customer', 'Waiting'], rows: r.map((k) => [`#${k.id} · ${k.title}`, k.cust, k.age], 1), used: ['Flexera', 'ServiceNow'] }; } },
  { re: /health|worst|risk|danger/i, run: () => { const r = CUST.slice().sort((a, b) => a.t - b.t).slice(0, 6); return { a: `These are the <b>least healthy</b> customers right now, worst first.`, cols: ['Customer', 'Technical', 'Engagement', 'Renews in'], rows: r.map((c) => [c.n, c.t, c.e, `${plural(c.ren, 'day')}`]), used: ['Snow Atlas', 'ServiceNow', 'Engagement'] }; } },
];
function askOverlay() {
  return `<div class="scrim" data-act="closeask"><div class="askbox" data-stop="1"><div class="in">${ic('spark')}<input id="askin" placeholder="Ask ORBIT a question…" value="${E(S.ask)}"><kbd style="font:600 11px inherit;color:var(--muted)">Esc</kbd></div><div class="body" id="askbody">${askBody()}</div></div></div>`;
}
// askRes is empty before a question, 'thinking' while it works, then the answer
function askBody() {
  if (!S.askRes) return `<div class="hint">Try asking</div><div class="sugg">${['Who renews in the next 60 days with problems?', 'Which reports are blocked this month?', 'Where could customers save money?', 'What Flexera cases need me?', 'Which customers are most at risk?'].map((q) => `<button data-ask="${E(q)}">${ic('search')}${q}</button>`).join('')}</div>`;
  if (S.askRes === 'thinking') return `<div class="thinking"><i></i><i></i><i></i>Checking ServiceNow, Snow Atlas, Flexera and renewals…</div>`;
  const r = S.askRes;
  if (!r.rows) return `<div class="answer"><p class="a">${r.a}</p></div>`;
  return `<div class="answer reveal"><p class="a">${r.a}</p><table><tr>${r.cols.map((c) => `<th>${c}</th>`).join('')}</tr>${r.rows.map((row) => `<tr class="go" data-c="${E(find(row[0]) ? row[0] : row[1])}" data-open="1">${row.map((v, i) => `<td>${i === 0 ? `<b>${E(v)}</b>` : E(v)}</td>`).join('')}</tr>`).join('')}</table>
    <div class="used">Answered from ${r.used.map(srcTag).join('')} · 0.4 s</div></div>`;
}
// The box sits outside the page itself, so a redraw behind it doesn't close it
function openAsk(q) {
  S.ask = q || ''; S.askRes = null;
  let el = document.getElementById('askwrap'); if (el && el.classList.contains('closing')) { el.remove(); el = null; }
  if (!el) { el = document.createElement('div'); el.id = 'askwrap'; document.body.appendChild(el); el.innerHTML = askOverlay();
    el.querySelector('#askin').addEventListener('keydown', (e) => { if (e.key === 'Enter' && e.target.value.trim()) runAsk(e.target.value.trim()); }); }
  if (q) runAsk(q); else { document.getElementById('askbody').innerHTML = askBody(); focusAsk(); }
}
function closeAsk() {
  const el = document.getElementById('askwrap'); S.ask = null; S.askRes = null; if (!el) return;
  shut('askwrap');
}
function runAsk(q) {
  if (!document.getElementById('askwrap')) return openAsk(q);
  S.ask = q; S.askRes = 'thinking'; const inp = document.getElementById('askin'); inp.value = q; document.getElementById('askbody').innerHTML = askBody(); focusAsk();
  // SAMPLE: the short wait is only for show
  setTimeout(() => { const m = ASKS.find((x) => x.re.test(q)); S.askRes = m ? m.run() : { a: `In the full ORBIT, this question would be answered from every connected source. In this prototype, try one of the suggested questions.` }; const b = document.getElementById('askbody'); if (b) b.innerHTML = askBody(); }, 750);
}
function focusAsk() { const i = document.getElementById('askin'); if (i) { i.focus(); i.setSelectionRange(i.value.length, i.value.length); } }
