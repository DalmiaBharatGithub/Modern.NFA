import { useEffect, useRef, useState } from 'react';
import { removeActiveContent } from '../../utils/sanitizeHtml';

/**
 * Lightweight WYSIWYG HTML editor (Summernote-style) with a toolbar and an HTML-source toggle.
 * No external dependency — uses the browser's rich-text editing. For internal admin content
 * (mail-template bodies), where the HTML is authored by administrators.
 */
const CMDS = [
  { cmd: 'bold', icon: 'fa-bold', title: 'Bold' },
  { cmd: 'italic', icon: 'fa-italic', title: 'Italic' },
  { cmd: 'underline', icon: 'fa-underline', title: 'Underline' },
  { cmd: 'insertUnorderedList', icon: 'fa-list-ul', title: 'Bullet list' },
  { cmd: 'insertOrderedList', icon: 'fa-list-ol', title: 'Numbered list' },
];

export default function HtmlEditor({ value = '', onChange, disabled = false }) {
  const ref = useRef(null);
  const [source, setSource] = useState(false);

  // Sync the editable surface when the value changes from outside (not on every keystroke).
  useEffect(() => {
    if (!source && ref.current && ref.current.innerHTML !== (value || '')) ref.current.innerHTML = removeActiveContent(value);
  }, [value, source]);

  const emit = () => { if (ref.current) onChange?.(ref.current.innerHTML); };
  const exec = (cmd) => { document.execCommand(cmd, false, null); emit(); };
  const link = () => { const url = window.prompt('Link URL (https://...)'); if (url) { document.execCommand('createLink', false, url); emit(); } };

  return (
    <div className={`border rounded ${disabled ? 'opacity-75' : ''}`} data-raw-input>
      <div className="d-flex flex-wrap gap-1 p-1 border-bottom bg-body-tertiary">
        {CMDS.map((c) => (
          <button key={c.cmd} type="button" className="btn btn-sm btn-light" title={c.title} disabled={disabled || source}
            onMouseDown={(e) => e.preventDefault()} onClick={() => exec(c.cmd)}>
            <i className={`fa-solid ${c.icon}`} />
          </button>
        ))}
        <button type="button" className="btn btn-sm btn-light" title="Insert link" disabled={disabled || source}
          onMouseDown={(e) => e.preventDefault()} onClick={link}><i className="fa-solid fa-link" /></button>
        <button type="button" className={`btn btn-sm ms-auto ${source ? 'btn-secondary' : 'btn-light'}`} title="Edit HTML source"
          disabled={disabled} onClick={() => setSource((s) => !s)}><i className="fa-solid fa-code" /></button>
      </div>
      {source
        ? <textarea className="form-control border-0" rows={10} style={{ fontFamily: 'monospace', fontSize: 13 }}
            disabled={disabled} value={value || ''} onChange={(e) => onChange?.(e.target.value)} />
        : <div ref={ref} className="p-2" style={{ minHeight: 200, maxHeight: 360, overflowY: 'auto', outline: 'none' }}
            contentEditable={!disabled} suppressContentEditableWarning onInput={emit} />}
    </div>
  );
}
