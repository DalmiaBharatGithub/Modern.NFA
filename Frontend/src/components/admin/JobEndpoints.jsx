import { useEffect, useState } from 'react';
import LoadingButton from '../common/LoadingButton';
import { LoadingBlock } from '../common/Loader';
import { useToast } from '../../context/ToastContext';
import { schedulerService } from '../../services/schedulerService';

const KIND = { SQL: ['fa-solid fa-database', 'SQL'], API: ['fa-solid fa-cloud', 'API'], SMTP: ['fa-solid fa-envelope', 'Mail server'], FILE: ['fa-solid fa-file-csv', 'File'] };
const ROLES = [['SOURCE', 'Source of data', 'fa-solid fa-right-from-bracket'], ['DESTINATION', 'Destination', 'fa-solid fa-right-to-bracket']];

function TestResult({ result }) {
  return (
    <div className="mt-2">
      <div className="d-flex flex-wrap align-items-center gap-2 mb-1">
        <span className={`nfa-status ${result.ok ? 'nfa-status-success' : 'nfa-status-danger'}`}>{result.ok ? 'Successful' : 'Failed'}</span>
        <span className="small text-body-secondary">{(result.durationMs / 1000).toFixed(1)} s{result.total !== null && result.total !== undefined ? ` · ${result.total} row(s)` : ''}</span>
      </div>
      <div className="small fw-semibold">Request</div>
      <pre className="nfa-code">{result.request}</pre>
      <div className="small fw-semibold">Response</div>
      <pre className="nfa-code">{result.response}</pre>
      {result.rows.length > 0 && (
        <div className="table-responsive">
          <table className="table table-sm small mb-0">
            <thead><tr>{result.columns.map((c) => <th key={c} className="text-nowrap">{c}</th>)}</tr></thead>
            <tbody>{result.rows.map((r, i) => <tr key={i}>{r.map((v, j) => <td key={j}>{v}</td>)}</tr>)}</tbody>
          </table>
        </div>
      )}
    </div>
  );
}

/** Where a job reads and writes: SQL statements, API requests, mail server. Shown only; a source can be tested, which changes no data. */
export default function JobEndpoints({ jobId }) {
  const toast = useToast();
  const [list, setList] = useState(null);
  const [results, setResults] = useState({});   // endpoint id -> answer of the test
  const [busy, setBusy] = useState(null);

  useEffect(() => {
    let live = true;
    schedulerService.endpoints(jobId).then((x) => live && setList(x || [])).catch((e) => { if (live) { toast.error(e); setList([]); } });
    return () => { live = false; };
  }, [jobId, toast]);

  const test = async (id) => {
    setBusy(id);
    try { const r = await schedulerService.testEndpoint(jobId, id); setResults((x) => ({ ...x, [id]: r })); }
    catch (e) { toast.error(e); } finally { setBusy(null); }
  };
  const hide = (id) => setResults((x) => { const n = { ...x }; delete n[id]; return n; });

  if (!list) return <LoadingBlock rows={4} />;
  const several = new Set(list.map((e) => e.task)).size > 1;
  return ROLES.map(([role, title, icon]) => {
    const rows = list.filter((e) => e.role === role);
    return rows.length > 0 && (
      <section key={role} className="mb-3">
        <h6 className="border-top pt-3 mb-2"><i className={`${icon} me-2 text-body-secondary`} aria-hidden="true" />{title}</h6>
        {rows.map((e) => {
          const [kindIcon, kind] = KIND[e.kind] || KIND.SQL;
          return (
            <div key={`${e.task}-${e.id}`} className="border rounded p-3 mb-2">
              <div className="d-flex flex-wrap align-items-center gap-2">
                <span className="badge text-bg-light border"><i className={`${kindIcon} me-1`} aria-hidden="true" />{kind}</span>
                <strong>{e.title}</strong>
                {several && <span className="small text-body-secondary">{e.task}</span>}
                {!e.used && <span className="badge text-bg-warning">Not used by this job</span>}
                {e.canTest && (
                  <span className="ms-auto d-inline-flex gap-1">
                    {results[e.id] && <button type="button" className="btn btn-sm btn-light" onClick={() => hide(e.id)}>Hide</button>}
                    <LoadingButton loading={busy === e.id} disabled={!!busy} icon="fa-solid fa-right-left" className="btn btn-sm btn-outline-primary" onClick={() => test(e.id)}>Show request and response</LoadingButton>
                  </span>
                )}
              </div>
              <div className="small text-body-secondary mt-1 text-break">{e.system}</div>
              {results[e.id] ? <TestResult result={results[e.id]} /> : e.text && <pre className="nfa-code mt-2">{e.text}</pre>}
              {e.note && <div className="small text-body-secondary">{e.note}</div>}
            </div>
          );
        })}
      </section>
    );
  });
}
