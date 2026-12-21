import { Component } from 'react';

/** Catches render errors so users see a friendly message instead of a blank screen. */
export default class ErrorBoundary extends Component {
  constructor(props) { super(props); this.state = { error: null }; }
  static getDerivedStateFromError(error) { return { error }; }
  componentDidCatch(error, info) { console.error('UI error', error, info?.componentStack); }
  render() {
    if (!this.state.error) return this.props.children;
    return (
      <div className="nfa-error-page">
        <div className="nfa-error-icon text-danger"><i className="fa-solid fa-bug" /></div>
        <h2>Something went wrong</h2>
        <p className="text-body-secondary">An unexpected error occurred. Please reload the page. If the problem continues, contact the administrator.</p>
        <button type="button" className="btn btn-primary" onClick={() => window.location.reload()}><i className="fa-solid fa-rotate-right me-1" />Reload</button>
      </div>
    );
  }
}
