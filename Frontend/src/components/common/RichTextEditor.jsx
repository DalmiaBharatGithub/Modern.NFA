import { useEffect, useRef } from 'react';
import { sanitizeHtml } from '../../utils/sanitizeHtml';

const TOOLS = [
  ['bold', 'fa-bold', 'Bold'], ['italic', 'fa-italic', 'Italic'], ['underline', 'fa-underline', 'Underline'],
  ['insertUnorderedList', 'fa-list-ul', 'Bullet list'], ['insertOrderedList', 'fa-list-ol', 'Numbered list'],
  ['removeFormat', 'fa-eraser', 'Clear formatting'],
];

/** Lightweight offline rich-text editor (replaces Summernote). Output is sanitised HTML. */
export default function RichTextEditor({ id, value, onChange, placeholder, minHeight = 140, readOnly, maxLength }) {
  const ref = useRef(null);
  useEffect(() => {
    if (ref.current && ref.current.innerHTML !== (value || '')) ref.current.innerHTML = sanitizeHtml(value || '');
  }, [value]);

  const emit = () => {
    const html = sanitizeHtml(ref.current.innerHTML);
    const text = ref.current.innerText || '';
    if (maxLength && text.length > maxLength) return;
    onChange?.(text.trim() ? html : '');
  };
  const exec = (cmd) => { ref.current.focus(); document.execCommand(cmd, false); emit(); };
  const textLength = (ref.current?.innerText || String(value || '').replace(/<[^>]*>/g, '')).trim().length;

  return (
    <div className={`nfa-rte ${readOnly ? 'readonly' : ''}`}>
      {!readOnly && (
        <div className="nfa-rte-toolbar" role="toolbar" aria-label="Formatting">
          {TOOLS.map(([cmd, icon, label]) => (
            <button key={cmd} type="button" className="btn btn-sm" title={label} aria-label={label} onMouseDown={(e) => e.preventDefault()} onClick={() => exec(cmd)}>
              <i className={`fa-solid ${icon}`} />
            </button>
          ))}
          {maxLength && <span className="ms-auto small text-body-secondary pe-2">{textLength}/{maxLength}</span>}
        </div>
      )}
      <div id={id} ref={ref} className="nfa-rte-body" contentEditable={!readOnly} suppressContentEditableWarning role="textbox" aria-multiline="true"
        data-placeholder={placeholder} style={{ minHeight }} onInput={emit} onBlur={emit}
        onPaste={(e) => { e.preventDefault(); document.execCommand('insertText', false, e.clipboardData.getData('text/plain')); }} />
    </div>
  );
}
