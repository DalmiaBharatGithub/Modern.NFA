import { Navigate, Outlet, useLocation } from 'react-router-dom';
import { useAuth } from '../context/AuthContext';
import { ROUTES } from './routePaths';
import { LoadingOverlay } from '../components/common/Loader';

/** Redirects anonymous users to the login page and remembers where they were going. */
export default function ProtectedRoute() {
  const { isAuthenticated, initialising } = useAuth();
  const location = useLocation();
  if (initialising) return <LoadingOverlay show text="Restoring your session…" />;
  if (!isAuthenticated) return <Navigate to={ROUTES.LOGIN} replace state={{ from: location }} />;
  return <Outlet />;
}
