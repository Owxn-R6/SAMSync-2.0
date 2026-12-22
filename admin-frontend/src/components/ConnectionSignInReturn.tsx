import React, { useEffect, useRef } from 'react';
import { useLocation, useNavigate } from 'react-router-dom';
import { adminApi, ApiError } from '../api/adminApi';
import { parsePendingSignIn, readSignInReturn, SIGN_IN_STORAGE_KEY, stateMatches } from '../utils/oauthSignIn';

interface Props {
  onToast: (msg: string, kind?: 'info' | 'error') => void;
}

/**
 * Finishes a connection's OAuth sign-in when the platform sends the admin back to the console with a code.
 * Renders nothing. The code is sent to the API once, then removed from the address bar.
 */
export const ConnectionSignInReturn: React.FC<Props> = ({ onToast }) => {
  const location = useLocation();
  const navigate = useNavigate();
  const handled = useRef(false);

  useEffect(() => {
    if (handled.current) return;
    const ret = readSignInReturn(location.search);
    if (!ret) return;
    handled.current = true;

    const pending = parsePendingSignIn(sessionStorage.getItem(SIGN_IN_STORAGE_KEY));
    sessionStorage.removeItem(SIGN_IN_STORAGE_KEY);
    // ServiceNow is the only platform with this kind of sign-in (IOAuthAuthorizationCodeAdapter)
    navigate('/connections/servicenow', { replace: true });

    if (ret.kind === 'error') {
      onToast(`Sign-in was not completed: ${ret.description || ret.error}`, 'error');
      return;
    }

    if (!stateMatches(pending, ret.state)) {
      onToast('This sign-in was not started from this browser, so it was ignored. Start it again from the connection.', 'error');
      return;
    }

    void (async () => {
      try {
        const res = await adminApi.post<{ succeeded: boolean; message: string }>('/api/connections/oauth/callback', {
          code: ret.code,
          state: ret.state,
        });
        onToast(res.succeeded ? 'Signed in. Use Test on the connection to check it.' : res.message, res.succeeded ? 'info' : 'error');
      } catch (err) {
        onToast(err instanceof ApiError ? err.message : 'Sign-in failed.', 'error');
      }
    })();
  }, [location.search, navigate, onToast]);

  return null;
};
