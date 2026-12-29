import React from 'react';

/** Without this, one render error or a chunk that has gone after a deploy leaves a blank page. */
export class ErrorBoundary extends React.Component<
  { children: React.ReactNode; resetKey?: string; fallback?: React.ReactNode; onError?: () => void },
  { failed: boolean }
> {
  state = { failed: false };

  static getDerivedStateFromError() {
    return { failed: true };
  }

  componentDidCatch() {
    this.props.onError?.();
  }

  // Moving to another page clears the error
  componentDidUpdate(prev: { resetKey?: string }) {
    if (this.state.failed && prev.resetKey !== this.props.resetKey) this.setState({ failed: false });
  }

  render() {
    if (!this.state.failed) return this.props.children;
    if (this.props.fallback !== undefined) return this.props.fallback;
    return (
      <div className="empty-state" role="alert">
        <h1>Something went wrong</h1>
        <p>Reload the page to carry on. If you have just seen an update, reloading picks up the new version.</p>
        <button type="button" className="btn btn-primary" onClick={() => window.location.reload()}>
          Reload
        </button>
      </div>
    );
  }
}
