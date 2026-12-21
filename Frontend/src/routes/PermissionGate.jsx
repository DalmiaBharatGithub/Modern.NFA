import { usePermissions } from '../hooks/usePermissions';
import { LoadingBlock } from '../components/common/Loader';
import AccessDenied from '../pages/errors/AccessDenied';

/** Form-level authorisation (legacy getMy_authorisation + "Access Denied" modal). */
export default function PermissionGate({ formId, children }) {
  const perms = usePermissions(formId);
  if (perms.loading) return <div className="p-4"><LoadingBlock text="Checking authorisation…" /></div>;
  if (!perms.canAccess) return <AccessDenied />;
  return typeof children === 'function' ? children(perms) : children;
}
