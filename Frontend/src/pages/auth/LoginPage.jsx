/* global __APP_BUILD__ */
import { useEffect, useState } from 'react';
import { Navigate, useNavigate } from 'react-router-dom';
import { useAuth } from '../../context/AuthContext';
import { useToast } from '../../context/ToastContext';
import { appConfig } from '../../config/appConfig';
import { ROUTES } from '../../routes/routePaths';
import { useDocumentTitle } from '../../hooks/useDocumentTitle';
import { Spinner } from '../../components/common/Loader';

export default function LoginPage() {
  useDocumentTitle('Sign in');
  const { loginLdap, loginSso, isAuthenticated, initialising, ssoError, ssoEnabled } = useAuth();
  const toast = useToast();
  const navigate = useNavigate();
  // Requirement: after login the landing page is always the Dashboard (not the originally requested page).
  // The Android app has no dashboard: it opens the first of its three pages.
  const target = appConfig.mobileApp ? '/' : ROUTES.DASHBOARD;

  const [form, setForm] = useState({ username: '', password: '' });
  const [errors, setErrors] = useState({});
  const [showPwd, setShowPwd] = useState(false);
  const [capsLock, setCapsLock] = useState(false);
  const [busy, setBusy] = useState(null); // 'ldap' | 'sso'
  const [alert, setAlert] = useState('');

  useEffect(() => {
    const reason = sessionStorage.getItem('nfa.logoutReason');
    if (reason) { setAlert(reason); sessionStorage.removeItem('nfa.logoutReason'); }
  }, []);
  useEffect(() => { if (ssoError) setAlert(ssoError); }, [ssoError]);

  if (!initialising && isAuthenticated) return <Navigate to={target} replace />;

  const validate = () => {
    const e = {};
    if (!form.username.trim()) e.username = 'Please enter your domain user name.';
    else if (!/^[a-zA-Z0-9._@\\-]{2,100}$/.test(form.username.trim())) e.username = 'User name contains invalid characters.';
    if (!form.password) e.password = 'Please enter your password.';
    setErrors(e);
    return Object.keys(e).length === 0;
  };

  const submitLdap = async (ev) => {
    ev.preventDefault();
    setAlert('');
    if (!validate()) return;
    setBusy('ldap');
    try {
      const u = await loginLdap(form.username, form.password);
      toast.success(`Welcome, ${u.userName}!`);
      navigate(target, { replace: true });
    } catch (e) {
      setForm((f) => ({ ...f, password: '' }));
      setAlert(e.status === 503 || e.status === 0 ? 'The directory server is not reachable right now. Please try again or use Azure SSO.' : e.message);
      toast.error(e.message);
    } finally { setBusy(null); }
  };

  const submitSso = async () => {
    setAlert(''); setBusy('sso');
    try {
      const u = await loginSso();
      if (u) { toast.success(`Welcome, ${u.userName}!`); navigate(target, { replace: true }); }
    } catch (e) { setAlert(e.message || 'Single sign-on failed.'); toast.error(e.message || 'Single sign-on failed.'); setBusy(null); }
  };

  const BRAND = `${import.meta.env.BASE_URL}assets/images/brand/`;

  return (
    <div className="gate gate--art">
      {/* Text-free scenery image; the brand, headline, flow and tagline below are real HTML with responsive fonts. */}
      <div className="gate-bg" aria-hidden="true">
        <span className="g-photo" style={{ backgroundImage: `url(${BRAND}signin-bg.jpg)` }} />
      </div>

      <div className="gate-grid">
        <section className="gate-copy" aria-hidden="true">
          <p className="art-brand"><b>DALMIA</b> <span>BHARAT</span></p>
          <h1 className="art-head">Note for Approval</h1>
          <p className="art-sub">Digitised. Simplified. Accelerated.</p>
          <p className="art-tag">Streamlining approvals. Strengthening accountability.</p>
          <ul className="art-flow">
            <li><span className="af-ic"><i className="fa-solid fa-file-circle-plus" /></span>Create</li>
            <li className="af-arrow"><i className="fa-solid fa-chevron-right" /></li>
            <li><span className="af-ic"><i className="fa-solid fa-users" /></span>Review</li>
            <li className="af-arrow"><i className="fa-solid fa-chevron-right" /></li>
            <li><span className="af-ic"><i className="fa-solid fa-circle-check" /></span>Approve</li>
            <li className="af-arrow"><i className="fa-solid fa-chevron-right" /></li>
            <li><span className="af-ic"><i className="fa-solid fa-chart-line" /></span>Track</li>
          </ul>
        </section>

        <section className="gate-main">
          <form className="gate-card" onSubmit={submitLdap} noValidate>
            <div className="gate-card-head">
              <span className="gate-badge" aria-hidden="true"><img src={`${BRAND}dalmia-mark.png`} alt="" width="59" height="59" /></span>
              <h2>Sign in to <span className="accent">{appConfig.appTitle}</span></h2>
              <p className="gate-sub">Use your company account, the one you use for Outlook and Teams.</p>
            </div>

            {alert && <div className="gate-alert" role="alert"><i className="fa-solid fa-triangle-exclamation" /><span>{alert}</span></div>}

            <button type="button" className="btn btn-sso gate-btn gate-sso" onClick={submitSso} disabled={!!busy}>
              {busy === 'sso' ? <Spinner /> : <i className="fa-solid fa-shield-halved" aria-hidden="true" />}
              <span>{busy === 'sso' ? 'Redirecting to Microsoft…' : 'SSO Login'}</span>
              <i className="fa-solid fa-chevron-right gate-sso-arrow" aria-hidden="true" />
            </button>
            {ssoEnabled === false && <p className="gate-hint"><i className="fa-solid fa-circle-info" />{appConfig.useMockApi ? 'SSO demo mode – no Microsoft sign-in in the demo.' : 'SSO is not set up on this server yet. Please use your network login below.'}</p>}

            <p className="gate-or"><span>or use your Dalmia network login</span></p>

            <div className="gate-field">
              <label htmlFor="username">Username</label>
              <div className="gate-input">
                <i className="fa-regular fa-user" aria-hidden="true" />
                <input id="username" type="text" autoComplete="username" spellCheck="false" autoCapitalize="off" placeholder="e.g. a.singh"
                  className={errors.username ? 'is-invalid' : ''} value={form.username} maxLength={100} disabled={!!busy} autoFocus
                  onChange={(e) => setForm({ ...form, username: e.target.value })} aria-invalid={!!errors.username} aria-describedby="uErr" />
              </div>
              {errors.username && <div id="uErr" className="gate-err">{errors.username}</div>}
            </div>
            <div className="gate-field">
              <label htmlFor="password">Password</label>
              <div className="gate-input">
                <i className="fa-solid fa-lock" aria-hidden="true" />
                <input id="password" type={showPwd ? 'text' : 'password'} autoComplete="current-password" placeholder="Your Windows password"
                  className={errors.password ? 'is-invalid' : ''} value={form.password} maxLength={128} disabled={!!busy}
                  onChange={(e) => setForm({ ...form, password: e.target.value })} onKeyUp={(e) => setCapsLock(e.getModifierState?.('CapsLock'))}
                  aria-invalid={!!errors.password} aria-describedby="pErr" />
                <button type="button" className="gate-eye" onClick={() => setShowPwd((v) => !v)} aria-label={showPwd ? 'Hide password' : 'Show password'} aria-pressed={showPwd}>
                  <i className={`fa-regular ${showPwd ? 'fa-eye-slash' : 'fa-eye'}`} />
                </button>
              </div>
              {errors.password && <div id="pErr" className="gate-err">{errors.password}</div>}
              {capsLock && <div className="gate-warn"><i className="fa-solid fa-arrow-up" />Caps Lock is on</div>}
            </div>

            <button className="btn gate-alt gate-btn" type="submit" disabled={!!busy}>
              {busy === 'ldap' ? <><Spinner /> <span>Verifying credentials…</span></> : 'Sign in'}
            </button>

            <p className="gate-note"><i className="fa-solid fa-circle-info" /><span>Your password is verified by the corporate directory and never stored.</span></p>
          </form>
        </section>
      </div>

      <p className="art-foot" aria-hidden="true">PAPERLESS WORKFLOWS <i>•</i> TRANSPARENT TRACKING <i>•</i> FASTER DECISIONS</p>

      <footer className="gate-foot">{appConfig.orgName} · {appConfig.appTitle} <span className="gate-build" title="Version">· v{appConfig.appVersion}</span> <span className="gate-build" title="Build">· build {__APP_BUILD__}</span></footer>
    </div>
  );
}
