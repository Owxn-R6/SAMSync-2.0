import React from 'react';

/** Without this, one render error or a chunk that has gone after a deploy leaves a blank page. */
export class ErrorBoundary extends React.Component<{ children: React.ReactNode }, { failed: boolean }> {
  state = { failed: false };

  static getDerivedStateFromError() {
    return { failed: true };
  }

  render() {
    if (!this.state.failed) return this.props.children;
    return (
      <div className="login-shell">
        <div className="login-card" role="alert">
          <div className="login-card-header">
            <strong>Something went wrong</strong>
          </div>
          <div className="login-card-body">
            <p>Reload the page to carry on. If you have just seen an update, reloading picks up the new version.</p>
            <button type="button" className="btn" onClick={() => window.location.reload()}>
              Reload
            </button>
          </div>
        </div>
      </div>
    );
  }
}
