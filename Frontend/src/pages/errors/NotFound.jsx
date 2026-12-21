import { Link } from 'react-router-dom';
import { ROUTES } from '../../routes/routePaths';

export default function NotFound() {
  return (
    <div className="nfa-error-page">
      <div className="nfa-error-icon text-primary"><i className="fa-regular fa-compass" /></div>
      <h2>Page not found</h2>
      <p className="text-body-secondary">The page you are looking for does not exist or has moved.</p>
      <Link to={ROUTES.DASHBOARD} className="btn btn-primary"><i className="fa-solid fa-house me-1" />Go to dashboard</Link>
    </div>
  );
}
