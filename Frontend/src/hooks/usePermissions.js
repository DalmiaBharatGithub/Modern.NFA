import { useEffect, useState } from 'react';
import { authService } from '../services/authService';
import { useAuth } from '../context/AuthContext';
/**
 * Form-level rights decided by the API (active user → group restriction such as MDM → individual denial → individual grant → groups;
 * the administrator user type is handled on the server). The UI only reflects them – every API call is checked again on the server.
 */
export function usePermissions(formId) {
  const { user } = useAuth();
  const [state, setState] = useState({ loading: !!formId, rights: null });

  useEffect(() => {
    let live = true;
    if (!formId || !user) { setState({ loading: false, rights: null }); return undefined; }
    authService.permissions(formId)
      .then((r) => live && setState({ loading: false, rights: r }))
      .catch(() => live && setState({ loading: false, rights: { access: 0 } }));
    return () => { live = false; };
  }, [formId, user]);

  const r = state.rights || {};
  return {
    loading: state.loading,
    canAccess: !formId || Number(r.access) === 1,
    canCreate: Number(r.create) === 1,
    canModify: Number(r.modify) === 1,
    canDelete: Number(r.delete) === 1,
    canView: Number(r.view) === 1,
  };
}
