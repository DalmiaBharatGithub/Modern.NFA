import { useEffect, useRef } from 'react';
import { htmlToText } from '../../utils/plainText';

/** Long text field (replaces the rich-text editor): plain text only, grows with its content. Older HTML content is shown as text. */
export default function PlainTextArea({ id, value, onChange, placeholder, minHeight = 140, readOnly, maxLength }) {
  const ref = useRef(null);
  const text = htmlToText(value);
  useEffect(() => {
    const el = ref.current;
    if (!el) return;
    el.style.height = 'auto';
    el.style.height = `${Math.min(Math.max(el.scrollHeight + 2, minHeight), 420)}px`;
  }, [text, minHeight]);
  return (
    <div>
      <textarea id={id} ref={ref} className="form-control nfa-plain-area" style={{ minHeight }} value={text} readOnly={readOnly} placeholder={placeholder}
        aria-label={placeholder} maxLength={maxLength} onChange={(e) => onChange?.(e.target.value)} />
      {maxLength && !readOnly && <div className="form-text text-end">{text.length}/{maxLength}</div>}
    </div>
  );
}
