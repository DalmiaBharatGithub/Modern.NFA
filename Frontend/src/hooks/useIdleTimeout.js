import { useEffect, useRef, useState } from 'react';

/** Legacy Site.Master idle timer (600 s). Resets on click/mousemove/keypress/scroll/touch. */
export function useIdleTimeout({ timeoutSeconds, warningSeconds, onTimeout, enabled = true }) {
  const [remaining, setRemaining] = useState(timeoutSeconds);
  const last = useRef(Date.now());
  const cb = useRef(onTimeout);
  cb.current = onTimeout;

  useEffect(() => {
    if (!enabled) return undefined;
    last.current = Date.now();
    const reset = () => { last.current = Date.now(); };
    const events = ['click', 'mousemove', 'keydown', 'scroll', 'touchstart'];
    events.forEach((e) => window.addEventListener(e, reset, { passive: true }));
    const t = setInterval(() => {
      const left = Math.max(0, timeoutSeconds - Math.floor((Date.now() - last.current) / 1000));
      setRemaining(left);
      if (left === 0) { clearInterval(t); cb.current?.(); }
    }, 1000);
    return () => { clearInterval(t); events.forEach((e) => window.removeEventListener(e, reset)); };
  }, [enabled, timeoutSeconds]);

  return { remaining, warning: enabled && remaining <= warningSeconds, keepAlive: () => { last.current = Date.now(); setRemaining(timeoutSeconds); } };
}
