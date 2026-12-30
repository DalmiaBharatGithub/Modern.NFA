import { useCallback, useEffect, useState } from 'react';
import FormField from '../common/FormField';
import Modal from '../common/Modal';
import LoadingButton from '../common/LoadingButton';
import { useAuth } from '../../context/AuthContext';
import { useConfirm } from '../../context/ConfirmContext';
import { useToast } from '../../context/ToastContext';
import { templateService } from '../../services/templateService';

/**
 * Saved templates of Find NFA. A template is personal; an ADMIN can also publish one for all users, who can load it but not change it.
 * current = { filters, cols } to save; onApply receives the same shape.
 */
export default function TemplateBar({ current, onApply }) {
  const { isAdmin } = useAuth();
  const toast = useToast();
  const confirm = useConfirm();
  const [list, setList] = useState([]);
  const [selected, setSelected] = useState('');
  const [editor, setEditor] = useState(null); // { name, shared, saving }

  const load = useCallback(() => templateService.list().then((rows) => { setList(rows); return rows; }), []);
  useEffect(() => {
    load().then(async (rows) => {
      if (await templateService.importFromBrowser(new Set(rows.map((t) => t.name)))) await load();
    }).catch((e) => toast.error(e));
  }, [load, toast]);

  const chosen = list.find((t) => String(t.id) === String(selected));
  const apply = (id) => {
    setSelected(id);
    const t = list.find((x) => String(x.id) === String(id));
    if (!t) return;
    try { onApply(JSON.parse(t.content)); } catch { toast.error('This template cannot be read.'); }
  };

  const save = async () => {
    const name = editor.name.trim();
    if (!name) { toast.warning('Please enter the template name.'); return; }
    const published = list.find((t) => t.shared && t.name.toLowerCase() === name.toLowerCase());
    if (published && !published.canEdit) { toast.warning(`"${published.name}" is a template of the administrator and cannot be overwritten. Please choose another name.`); return; }
    const same = list.find((t) => t.shared === editor.shared && t.name.toLowerCase() === name.toLowerCase());
    if (same && !(await confirm({ title: 'Overwrite template', message: `Replace the saved template "${same.name}"?`, confirmText: 'Replace', tone: 'primary' }))) return;
    setEditor((e) => ({ ...e, saving: true }));
    try {
      const t = await templateService.save({ name, content: current, shared: editor.shared });
      await load(); setSelected(String(t.id)); setEditor(null);
      toast.success(`Template "${name}" saved ${editor.shared ? 'for all users' : 'for you'}.`);
    } catch (e) { toast.error(e); setEditor((x) => ({ ...x, saving: false })); }
  };
  const remove = async () => {
    if (!(await confirm({ title: 'Delete template', message: chosen.shared ? `Delete "${chosen.name}" for all users?` : `Delete "${chosen.name}"?`, confirmText: 'Delete' }))) return;
    try { await templateService.remove(chosen.id); setSelected(''); await load(); toast.success('Template deleted.'); } catch (e) { toast.error(e); }
  };

  const mine = list.filter((t) => !t.shared);
  const shared = list.filter((t) => t.shared);
  return (
    <div className="mb-3 p-2 rounded border bg-body-tertiary">
      <FormField label="Template" htmlFor="tpl">
        <div className="input-group input-group-sm">
          <select id="tpl" className="form-select" value={selected} onChange={(e) => apply(e.target.value)}>
            <option value="">Load a saved template…</option>
            {mine.length > 0 && <optgroup label="My templates">{mine.map((t) => <option key={t.id} value={t.id}>{t.name}</option>)}</optgroup>}
            {shared.length > 0 && <optgroup label="For all users">{shared.map((t) => <option key={t.id} value={t.id}>{t.name}</option>)}</optgroup>}
          </select>
          <button type="button" className="btn btn-outline-primary" title="Save current filters and columns as template" aria-label="Save template" onClick={() => setEditor({ name: chosen?.canEdit ? chosen.name : '', shared: !!(chosen?.canEdit && chosen.shared), saving: false })}><i className="fa-solid fa-floppy-disk" /></button>
          {chosen?.canEdit && <button type="button" className="btn btn-outline-danger" title="Delete this template" aria-label="Delete template" onClick={remove}><i className="fa-solid fa-trash" /></button>}
        </div>
      </FormField>
      {chosen?.shared && !chosen.canEdit && <div className="form-text"><i className="fa-solid fa-lock me-1" />Published by the administrator, read-only.</div>}

      <Modal show={!!editor} onClose={() => setEditor(null)} size="sm" icon="fa-solid fa-floppy-disk" title="Save template"
        footer={editor && <><button type="button" className="btn btn-light" onClick={() => setEditor(null)}>Close</button><LoadingButton loading={editor.saving} icon="fa-regular fa-floppy-disk" onClick={save}>Save</LoadingButton></>}>
        {editor && (
          <>
            <FormField label="Name" required htmlFor="tpl-name" help="The current filters and columns are saved."><input id="tpl-name" className="form-control" maxLength={100} value={editor.name} onChange={(e) => setEditor((x) => ({ ...x, name: e.target.value }))} /></FormField>
            {isAdmin && (
              <fieldset className="mt-3">
                <legend className="form-label fs-6 mb-1">Available to</legend>
                {[[false, 'Only me'], [true, 'All users (read-only for them)']].map(([v, label]) => (
                  <label className="form-check mb-1" key={label}><input type="radio" className="form-check-input" name="tpl-scope" checked={editor.shared === v} onChange={() => setEditor((x) => ({ ...x, shared: v }))} /><span className="form-check-label">{label}</span></label>
                ))}
              </fieldset>
            )}
          </>
        )}
      </Modal>
    </div>
  );
}
