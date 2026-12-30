import { useEffect, useState } from 'react';
import { userMasterService } from '../../services/userMasterService';

/** Limit of the signed-in user: null while loading, { allUnits: false, ouId, ouName } for an MDM user of one unit (Rule 12). The server checks it again. */
export function useUnitScope() {
  const [scope, setScope] = useState(null);
  useEffect(() => { let live = true; userMasterService.scope().then((s) => live && setScope(s)).catch(() => live && setScope({ allUnits: true })); return () => { live = false; }; }, []);
  return scope;
}

export default function UnitLimitNote({ scope, children }) {
  if (!scope || scope.allUnits) return null;
  return <div className="alert alert-info small py-2"><i className="fa-solid fa-building-lock me-1" />Operating unit <strong>{scope.ouName || 'not set'}</strong> only (Rule 12). {children}</div>;
}
