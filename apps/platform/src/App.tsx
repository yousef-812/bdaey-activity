import { useEffect, useState } from 'react';
import { ApiError, api, setCsrfToken } from './api';
import Billing from './Billing';
import Coupons from './Coupons';
import Enquiries from './Enquiries';
import Leaving from './Leaving';
import Grants from './Grants';
import Shops from './Shops';
import Terms from './Terms';

type Stage = 'checking' | 'login' | 'totp' | 'ready';

type Tab = 'shops' | 'billing' | 'grants' | 'terms' | 'coupons' | 'enquiries' | 'leaving';

/** The tab in the address, so a screen can be linked to and reloaded on. */
function tabFromHash(): Tab {
  const hash = window.location.hash.replace('#', '');
  return hash === 'billing' || hash === 'grants' || hash === 'terms' || hash === 'coupons' ||
    hash === 'enquiries' || hash === 'leaving'
    ? hash
    : 'shops';
}

export default function App() {
  const [stage, setStage] = useState<Stage>('checking');
  const [tab, setTab] = useState<Tab>(tabFromHash);
  // A shop picked on the shops tab is the one the billing and grants tabs open on.
  const [tenantId, setTenantId] = useState<string | undefined>(undefined);
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [code, setCode] = useState('');
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    const onHash = () => setTab(tabFromHash());
    window.addEventListener('hashchange', onHash);
    return () => window.removeEventListener('hashchange', onHash);
  }, []);

  function show(next: Tab) {
    setTab(next);
    window.location.hash = `#${next}`;
  }

  useEffect(() => {
    void (async () => {
      try {
        await api.me();
        setStage('ready');
      } catch {
        setStage('login');
      }
    })();
  }, []);

  async function signIn(event: React.FormEvent) {
    event.preventDefault();
    setError(null);

    try {
      const result = await api.login(email, password);
      setCsrfToken(result.csrfToken);
      setStage(result.mfaRequired ? 'totp' : 'ready');
    } catch (failure) {
      setError(failure instanceof ApiError ? failure.message : 'Could not sign in.');
    }
  }

  async function secondFactor(event: React.FormEvent) {
    event.preventDefault();
    setError(null);

    try {
      const result = await api.totp(code);
      setCsrfToken(result.csrfToken);
      setCode('');
      setStage('ready');
    } catch (failure) {
      setError(failure instanceof ApiError ? failure.message : 'That code was not accepted.');
    }
  }

  if (stage === 'checking') {
    return <main className="centered">Checking the session…</main>;
  }

  if (stage === 'login') {
    return (
      <main className="centered">
        <h1>bdaey platform</h1>
        <form className="panel" onSubmit={signIn}>
          <h2>Sign in</h2>
          <label>
            Email
            <input type="email" value={email} onChange={(event) => setEmail(event.target.value)} required />
          </label>
          <label>
            Password
            <input
              type="password"
              value={password}
              onChange={(event) => setPassword(event.target.value)}
              required
            />
          </label>
          <button type="submit">Continue</button>
          {error === null ? null : <p className="bad">{error}</p>}
        </form>
        <p className="muted">The platform needs the second factor after the password. There is no self sign-up.</p>
      </main>
    );
  }

  if (stage === 'totp') {
    return (
      <main className="centered">
        <h1>bdaey platform</h1>
        <form className="panel" onSubmit={secondFactor}>
          <h2>Second factor</h2>
          <label>
            Code from the authenticator app
            <input
              inputMode="numeric"
              autoComplete="one-time-code"
              value={code}
              onChange={(event) => setCode(event.target.value)}
              required
            />
          </label>
          <button type="submit">Verify</button>
          {error === null ? null : <p className="bad">{error}</p>}
        </form>
      </main>
    );
  }

  return (
    <main>
      <header>
        <h1>bdaey platform</h1>
        <nav>
          <button type="button" aria-pressed={tab === 'shops'} onClick={() => show('shops')}>
            Shops
          </button>
          <button type="button" aria-pressed={tab === 'billing'} onClick={() => show('billing')}>
            Billing
          </button>
          <button type="button" aria-pressed={tab === 'grants'} onClick={() => show('grants')}>
            Grants
          </button>
          <button type="button" aria-pressed={tab === 'terms'} onClick={() => show('terms')}>
            Terms
          </button>
          <button type="button" aria-pressed={tab === 'coupons'} onClick={() => show('coupons')}>
            Coupons
          </button>
          <button type="button" aria-pressed={tab === 'enquiries'} onClick={() => show('enquiries')}>
            Enquiries
          </button>
          <button type="button" aria-pressed={tab === 'leaving'} onClick={() => show('leaving')}>
            Leaving
          </button>
        </nav>
      </header>

      {tab === 'shops' ? (
        <Shops
          onOpenBilling={(id) => {
            setTenantId(id);
            show('billing');
          }}
          onOpenGrants={(id) => {
            setTenantId(id);
            show('grants');
          }}
        />
      ) : tab === 'billing' ? (
        <Billing initialTenantId={tenantId} />
      ) : tab === 'grants' ? (
        <Grants initialTenantId={tenantId} />
      ) : tab === 'terms' ? (
        <Terms />
      ) : tab === 'coupons' ? (
        <Coupons />
      ) : tab === 'enquiries' ? (
        <Enquiries />
      ) : (
        <Leaving />
      )}
    </main>
  );
}
