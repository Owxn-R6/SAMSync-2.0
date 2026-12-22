import React from 'react';

/** Without this, one render error or a chunk that has gone after a deploy leaves a blank page. */
export class ErrorBoundary extends React.Component<{ children: React.ReactNode; resetKey?: string }, { failed: boolean }> {
  state = { failed: false };

  static getDerivedStateFromError() {
    return { failed: true };
  }

  // Moving to another page clears the error
  componentDidUpdate(prev: { resetKey?: string }) {
    if (this.state.failed && prev.resetKey !== this.props.resetKey) this.setState({ failed: false });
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
