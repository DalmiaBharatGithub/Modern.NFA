import { Link } from 'react-router-dom';
import { ROUTES } from '../../routes/routePaths';

export default function AccessDenied() {
  return (
    <div className="nfa-error-page">
      <div className="nfa-error-icon text-danger"><i className="fa-solid fa-lock" /></div>
      <h2>Access Denied</h2>
      <p className="text-body-secondary">You do not have authorisation, please contact the administrator and try again.</p>
      <Link to={ROUTES.DASHBOARD} className="btn btn-primary"><i className="fa-solid fa-house me-1" />Back to dashboard</Link>
    </div>
  );
}
