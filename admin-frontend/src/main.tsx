import React from 'react';
import ReactDOM from 'react-dom/client';
import App from './App';
import { ErrorBoundary } from './components/ErrorBoundary';
import './styles.css';
import { installDialogFocus } from './utils/dialogFocus';
import { reloadOnChunkError } from './utils/reloadOnChunkError';

installDialogFocus();
reloadOnChunkError();

ReactDOM.createRoot(document.getElementById('root')!).render(
  <React.StrictMode>
    <ErrorBoundary>
      <App />
    </ErrorBoundary>
  </React.StrictMode>
);
