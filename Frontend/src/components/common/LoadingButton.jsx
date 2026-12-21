import { Spinner } from './Loader';

/** Button that shows a spinner and blocks double-submit while `loading` (legacy btnwaiting()). */
export default function LoadingButton({ loading, icon, children, className = 'btn btn-primary', loadingText, disabled, ...rest }) {
  return (
    <button type="button" className={`${className} nfa-btn`} disabled={loading || disabled} {...rest}>
      {loading ? <Spinner /> : icon && <i className={icon} aria-hidden="true" />}
      <span>{loading && loadingText ? loadingText : children}</span>
    </button>
  );
}
