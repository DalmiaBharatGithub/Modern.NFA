import { useCallback, useEffect, useRef, useState } from 'react';

/** Runs an async loader, tracks loading/error, and ignores results from stale calls. */
export function useAsync(loader, deps = [], { immediate = true, initial = null } = {}) {
  const [data, setData] = useState(initial);
  const [loading, setLoading] = useState(immediate);
  const [error, setError] = useState(null);
  const callId = useRef(0);

  const run = useCallback(async (...args) => {
    const id = ++callId.current;
    setLoading(true); setError(null);
    try {
      const result = await loader(...args);
      if (id === callId.current) setData(result);
      return result;
    } catch (e) {
      if (id === callId.current) setError(e);
      throw e;
    } finally {
      if (id === callId.current) setLoading(false);
    }
  // eslint-disable-next-line react-hooks/exhaustive-deps
  }, deps);

  useEffect(() => { if (immediate) run().catch(() => {}); }, [run, immediate]);
  return { data, setData, loading, error, reload: run };
}
