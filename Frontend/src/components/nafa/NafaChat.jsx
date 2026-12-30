import { useCallback, useEffect, useRef, useState } from 'react';
import { createPortal } from 'react-dom';
import { nafaService } from '../../services/nafaService';
import { matchFaq } from '../../data/nafaFaq';
import { useAuth } from '../../context/AuthContext';
import { formatDate, formatLacs } from '../../utils/formatters';

// A message that looks like a document/data query goes to the search API, not the how-to knowledge base.
const DATA_QUERY = /\b(\d{2,})\b|how many|count|list|show|pending|approved by|created by|rejected|returned|download|excel|export|this fy|last month|financial year/i;

export const NAFA_AVATAR = `${import.meta.env.BASE_URL}assets/images/nafa/nafa-avatar.svg`;

const emptyFilter = () => ({
  docNumbers: [], fyStartYears: [], plantIds: [], plantNames: [], fromDate: null, toDate: null,
  createdBy: null, createdByIds: [], approvedBy: null, approvedByIds: [], pendingWith: null, pendingWithIds: [], statuses: [], keyword: null,
});
const isEmpty = (f) => !f || (!f.docNumbers?.length && !f.fyStartYears?.length && !f.plantIds?.length && !f.fromDate && !f.toDate
  && !f.createdBy && !f.approvedBy && !f.pendingWith && !f.statuses?.length && !f.keyword);
const tone = (s) => ({ 9: 'success', 5: 'danger', 7: 'orange', 0: 'secondary' }[s] || 'warning');
let seq = 0;

/** NAFA – live chat panel. Stays mounted while closed so the conversation is kept for the session. */
export default function NafaChat({ open, onClose }) {
  const { user } = useAuth();
  const first = (user?.userName || '').split(' ')[0];
  const [messages, setMessages] = useState(() => [{
    id: ++seq, role: 'bot', at: new Date(),
    text: `Hi${first ? ` ${titleCase(first)}` : ''}! I'm NAFA, your NFA assistant. Ask me to find NFAs – by number, financial year, plant, dates, who created or approved them – and I'll give you the results in Excel. You can also ask me how things work, like "How do I create a Custom Document?".`,
    reply: { suggestions: ['NFA 123', 'How many NFAs in this FY?', 'How do I use a Custom Document?', 'What is in the Status Summary export?'] },
  }]);
  const [filter, setFilter] = useState(emptyFilter);
  const [input, setInput] = useState('');
  const [busy, setBusy] = useState(false);
  const listRef = useRef(null);
  const inputRef = useRef(null);

  useEffect(() => { if (open) setTimeout(() => inputRef.current?.focus(), 50); }, [open]);
  useEffect(() => { listRef.current?.scrollTo({ top: listRef.current.scrollHeight, behavior: 'smooth' }); }, [messages, busy]);
  useEffect(() => {
    if (!open) return undefined;
    const h = (e) => { if (e.key === 'Escape') onClose(); };
    window.addEventListener('keydown', h); return () => window.removeEventListener('keydown', h);
  }, [open, onClose]);

  const push = (m) => setMessages((list) => [...list, { id: ++seq, at: new Date(), ...m }]);

  const handle = useCallback(async (call) => {
    setBusy(true);
    try {
      const reply = await call();
      push({ role: 'bot', text: reply.text, reply });
      if (reply.intent === 'reset') setFilter(emptyFilter());
      else if (!['help', 'clarify'].includes(reply.intent)) setFilter(reply.filter || emptyFilter());
    } catch (e) {
      push({ role: 'bot', error: true, text: e?.status === 429 ? 'You are typing faster than I can search – please wait a few seconds.' : `Sorry, that didn't work: ${e?.message || 'unexpected error'}` });
    } finally { setBusy(false); }
  }, []);

  const send = (text) => {
    const t = (text ?? input).trim();
    if (!t || busy) return;
    push({ role: 'user', text: t });
    setInput('');
    // "How-to / what-is" questions about the app are answered from the knowledge base; anything that looks
    // like a document or data query goes to the search API as before.
    if (!DATA_QUERY.test(t)) {
      const hit = matchFaq(t);
      if (hit) { push({ role: 'bot', text: hit.entry.a, reply: { intent: 'help', suggestions: hit.related } }); return; }
    }
    handle(() => nafaService.chat(t, isEmpty(filter) ? null : filter));
  };

  const query = (intent, removeChip, label) => {
    if (busy) return;
    push({ role: 'user', text: label });
    handle(() => nafaService.query(filter, intent, removeChip));
  };

  const download = async (exp) => {
    try { await nafaService.download(exp); } catch (e) { push({ role: 'bot', error: true, text: `Download failed: ${e?.message || 'please export again.'}` }); }
  };

  const chips = messages.slice().reverse().find((m) => m.reply?.chips)?.reply.chips ?? [];
  const lastBot = messages.slice().reverse().find((m) => m.role === 'bot');

  // Rendered under <body> so no sticky header / page stacking context can sit on top of the panel.
  return createPortal(
    <aside className={`nafa-panel${open ? ' is-open' : ''}`} role="dialog" aria-modal="false" aria-label="NAFA chat assistant" aria-hidden={!open}>
      <header className="nafa-head">
        <img src={NAFA_AVATAR} alt="" className="nafa-head-avatar" />
        <div className="nafa-head-txt">
          <b>NAFA</b>
          <span><i className="nafa-dot" />NFA assistant · online</span>
        </div>
        <button type="button" className="nafa-icon" title="New conversation" aria-label="New conversation"
          onClick={() => { setFilter(emptyFilter()); push({ role: 'bot', text: 'Started a new search. What would you like to find?', reply: { suggestions: ['How many NFAs in this FY?', 'NFA 123'] } }); }}>
          <i className="fa-solid fa-rotate-right" />
        </button>
        <button type="button" className="nafa-icon" onClick={onClose} aria-label="Close NAFA"><i className="fa-solid fa-xmark" /></button>
      </header>

      {!isEmpty(filter) && (
        <div className="nafa-filters" aria-label="Active filters">
          <span className="nafa-filters-lbl">Filters</span>
          {chips.map((c) => (
            <button key={c.key} type="button" className="nafa-chip" title="Remove this filter" disabled={busy}
              onClick={() => query('list', c.key, `Remove filter: ${c.label}`)}>
              {c.label}<i className="fa-solid fa-xmark" />
            </button>
          ))}
          <span className="nafa-filters-acts">
            <button type="button" className="nafa-mini" disabled={busy} onClick={() => query('count', null, 'Count these')}><i className="fa-solid fa-hashtag" />Count</button>
            <button type="button" className="nafa-mini" disabled={busy} onClick={() => query('export', null, 'Download these in Excel')}><i className="fa-regular fa-file-excel" />Excel</button>
          </span>
        </div>
      )}

      <div className="nafa-body" ref={listRef} aria-live="polite">
        {messages.map((m) => (
          <div key={m.id} className={`nafa-msg nafa-${m.role}${m.error ? ' is-error' : ''}`}>
            {m.role === 'bot' && <img src={NAFA_AVATAR} alt="" className="nafa-msg-avatar" />}
            <div className="nafa-bubble-wrap">
              <div className="nafa-bubble">
                <p>{m.text}</p>
                {m.reply && <Result reply={m.reply} onAsk={send} onDownload={download} />}
              </div>
              <time>{m.at.toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' })}{m.reply?.engine === 'azure-openai' ? ' · AI' : ''}</time>
              {m === lastBot && !busy && m.reply?.suggestions?.length > 0 && (
                <div className="nafa-suggest">
                  {m.reply.suggestions.map((s) => <button key={s} type="button" onClick={() => send(s)}>{s}</button>)}
                </div>
              )}
            </div>
          </div>
        ))}
        {busy && (
          <div className="nafa-msg nafa-bot">
            <img src={NAFA_AVATAR} alt="" className="nafa-msg-avatar" />
            <div className="nafa-bubble nafa-typing" aria-label="NAFA is typing"><span /><span /><span /></div>
          </div>
        )}
      </div>

      <form className="nafa-input" onSubmit={(e) => { e.preventDefault(); send(); }}>
        <textarea ref={inputRef} rows={1} maxLength={500} value={input} placeholder="Ask NAFA about any NFA…"
          onChange={(e) => setInput(e.target.value)}
          onKeyDown={(e) => { if (e.key === 'Enter' && !e.shiftKey) { e.preventDefault(); send(); } }} aria-label="Message to NAFA" />
        <button type="submit" className="nafa-send" disabled={busy || !input.trim()} aria-label="Send"><i className="fa-solid fa-paper-plane" /></button>
      </form>
    </aside>,
    document.body,
  );
}

function Result({ reply, onAsk, onDownload }) {
  const max = Math.max(1, ...(reply.byStatus || []).map((x) => x.count));
  return (
    <>
      {reply.intent === 'count' && reply.total > 0 && (
        <div className="nafa-count">
          <div className="nafa-count-big"><b>{reply.total.toLocaleString('en-IN')}</b><span>NFAs</span></div>
          <div className="nafa-bars">
            {reply.byStatus.map((b) => (
              <div key={b.label} className="nafa-bar"><span>{b.label}</span><i style={{ width: `${(b.count / max) * 100}%` }} /><b>{b.count}</b></div>
            ))}
          </div>
          {reply.byPlant?.length > 1 && (
            <div className="nafa-plants">{reply.byPlant.map((p) => <span key={p.label}>{p.label} <b>{p.count}</b></span>)}</div>
          )}
        </div>
      )}

      {reply.rows?.length > 0 && (
        <div className="nafa-table-wrap">
          <table className="nafa-table">
            <thead><tr><th>NFA</th><th>Subject</th><th className="text-end">Status</th></tr></thead>
            <tbody>
              {reply.rows.map((r) => (
                <tr key={r.documentNo}>
                  <td className="nafa-nowrap"><button type="button" className="nafa-link" title={`${r.documentNo} – show details`} onClick={() => onAsk(`NFA ${r.docNumber}`)}>{r.docNumber}</button>
                    <small title={`FY ${r.financialYear}`}>{r.financialYear}</small></td>
                  <td className="nafa-title"><span title={r.title}>{r.title}</span>
                    <small title={`${r.plant} · ${r.createdBy}`}>{[r.plant, formatDate(r.createdOn), r.createdBy].filter(Boolean).join(' · ')}</small></td>
                  <td className="nafa-nowrap text-end"><span className={`nafa-st nafa-st-${tone(r.status)}`}>{r.statusText}</span>
                    <small>₹ {formatLacs(r.cost)} L</small></td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      {reply.documents?.map((d) => (
        <div key={d.summary.documentNo} className="nafa-doc">
          <div className="nafa-doc-head">
            <b>{d.summary.documentNo}</b>
            <span className={`nafa-st nafa-st-${tone(d.summary.status)}`}>{d.summary.statusText}</span>
          </div>
          <p className="nafa-doc-title">{d.summary.title}</p>
          <dl>
            <dt>Cost</dt><dd>₹ {formatLacs(d.summary.cost)} Lacs</dd>
            <dt>FY</dt><dd>{d.summary.financialYear}</dd>
            <dt>Plant</dt><dd>{d.summary.plant || '–'}</dd>
            <dt>Department</dt><dd>{d.summary.department || '–'}</dd>
            <dt>Type</dt><dd>{d.summary.nfaType} · {d.summary.docType}</dd>
            <dt>Budget</dt><dd>{d.budget || '–'}</dd>
            <dt>Created</dt><dd>{formatDate(d.summary.createdOn)} by {d.summary.createdBy}</dd>
            {d.summary.pendingWith && (<><dt>Pending with</dt><dd>{d.summary.pendingWith}</dd></>)}
            {d.approvedOn && (<><dt>Approved on</dt><dd>{formatDate(d.approvedOn)}</dd></>)}
            <dt>Attachments</dt><dd>{d.attachments}</dd>
          </dl>
          {d.levels?.length > 0 && (
            <ol className="nafa-levels">
              {d.levels.map((l) => (
                <li key={`${l.level}-${l.id}`} className={/approv/i.test(l.status) ? 'is-done' : /pend|submit/i.test(l.status) ? 'is-now' : ''}>
                  <b>L{l.level}</b> {l.approver}<small>{l.status}{l.actionOn ? ` · ${formatDate(l.actionOn) || l.actionOn}` : ''}</small>
                </li>
              ))}
            </ol>
          )}
        </div>
      ))}

      {reply.export && (
        <div className="nafa-export">
          <i className="fa-regular fa-file-excel" />
          <div><b>{reply.export.fileName}</b><small>{reply.export.rows.toLocaleString('en-IN')} row{reply.export.rows === 1 ? '' : 's'} · link valid until {new Date(reply.export.expiresAt).toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' })}</small></div>
          <button type="button" className="btn btn-sm btn-success" onClick={() => onDownload(reply.export)}><i className="fa-solid fa-download me-1" />Download</button>
        </div>
      )}
    </>
  );
}

function titleCase(s) { return s ? s[0].toUpperCase() + s.slice(1).toLowerCase() : s; }
