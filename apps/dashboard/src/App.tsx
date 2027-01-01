import './builder.css';
import { useCallback, useEffect, useState } from 'react';

import { currentSession, signIn } from './api';
import { LeavingBar, LeavingBody } from './leaving/LeavingScreen';
import { useLeaving } from './leaving/useLeaving';
import { BuilderBar, BuilderBody } from './builder/BuilderScreen';
import { useBuilder } from './builder/useBuilder';
import { OrdersBar, OrdersBody } from './orders/OrdersScreen';
import { useOrders } from './orders/useOrders';
import { ProductsBar, ProductsBody } from './products/ProductsScreen';
import { useProducts } from './products/useProducts';
import { StoreFaceBar, StoreFaceBody } from './store/StoreFaceScreen';
import { useStoreFace } from './store/useStoreFace';

/**
 * The dashboard: a shell with one screen per thing the shop does, and the bar across the top.
 *
 * The shell owns what every screen shares - who is signed in, which screen is on show, and the
 * bar the screens hang their own controls on - so a new screen is a new file and one line here
 * rather than another branch in a file that already holds the builder.
 *
 * The screen lives in the address, the way the platform app keeps its tab: a screen can be
 * linked to and survives a reload, and no router is needed for two of them.
 */

export type ScreenId = 'builder' | 'orders' | 'store' | 'products' | 'leaving';

const SCREENS: { id: ScreenId; label: string }[] = [
  { id: 'builder', label: 'المصمم' },
  { id: 'orders', label: 'الطلبات' },
  { id: 'store', label: 'المتجر' },
  { id: 'products', label: 'المنتجات' },
  { id: 'leaving', label: 'بياناتي' },
];

function screenFromHash(): ScreenId {
  const id = window.location.hash.replace('#', '');
  return SCREENS.some((screen) => screen.id === id) ? (id as ScreenId) : 'builder';
}

export default function App() {
  const [session, setSession] = useState<'checking' | 'out' | 'in'>('checking');
  const [email, setEmail] = useState('owner@acme.localhost');
  const [password, setPassword] = useState('');
  const [status, setStatus] = useState('جار التحميل…');
  const [screen, setScreen] = useState<ScreenId>(screenFromHash);
  // The canvas is a desktop tool: below this width the editor refuses rather than squeezing the
  // shop into a phone. Reviewing the shop on a phone is the shop's job, not the builder's.
  const [narrow, setNarrow] = useState(false);

  useEffect(() => {
    const media = window.matchMedia('(max-width: 899px)');
    const sync = () => setNarrow(media.matches);
    sync();
    media.addEventListener('change', sync);
    return () => media.removeEventListener('change', sync);
  }, []);

  useEffect(() => {
    const onHash = () => setScreen(screenFromHash());
    window.addEventListener('hashchange', onHash);
    return () => window.removeEventListener('hashchange', onHash);
  }, []);

  // Who is signed in, and the CSRF token to write with: /me answers both, so a reload does not
  // need a fresh login to save anything.
  useEffect(() => {
    let live = true;
    void (async () => {
      const found = await currentSession();
      if (!live) {
        return;
      }
      setSession(found ? 'in' : 'out');
      if (!found) {
        setStatus('سجّل الدخول للمتابعة');
      }
    })();
    return () => {
      live = false;
    };
  }, []);

  const show = useCallback((next: ScreenId) => {
    setScreen(next);
    window.location.hash = next;
  }, []);

  /** A screen found the session gone: the shell shows the sign-in form, not an empty screen. */
  const unauthorized = useCallback(() => {
    setSession('out');
    setStatus('سجّل الدخول للمتابعة');
  }, []);

  const builder = useBuilder({ active: session === 'in' && screen === 'builder', onUnauthorized: unauthorized });
  const orders = useOrders({ active: session === 'in' && screen === 'orders', onUnauthorized: unauthorized });
  const face = useStoreFace({ active: session === 'in' && screen === 'store', onUnauthorized: unauthorized });
  const products = useProducts({ active: session === 'in' && screen === 'products', onUnauthorized: unauthorized });
  const leaving = useLeaving({ active: session === 'in' && screen === 'leaving', onUnauthorized: unauthorized });

  // One row per screen: what the bar shows, what fills the window, and what the frame calls
  // itself. A new screen is a hook, two components and one line here.
  const screens: Record<ScreenId, { title: string; frameClass: string; bar: React.ReactNode; body: React.ReactNode }> = {
    builder: {
      title: builder.title,
      frameClass: builder.frameClass,
      bar: <BuilderBar b={builder} />,
      body: <BuilderBody b={builder} />,
    },
    orders: {
      title: orders.title,
      frameClass: orders.frameClass,
      bar: <OrdersBar o={orders} />,
      body: <OrdersBody o={orders} />,
    },
    store: {
      title: face.title,
      frameClass: face.frameClass,
      bar: <StoreFaceBar s={face} />,
      body: <StoreFaceBody s={face} />,
    },
    products: {
      title: products.title,
      frameClass: products.frameClass,
      bar: <ProductsBar p={products} />,
      body: <ProductsBody p={products} />,
    },
    leaving: {
      title: leaving.title,
      frameClass: leaving.frameClass,
      bar: <LeavingBar l={leaving} />,
      body: <LeavingBody l={leaving} />,
    },
  };
  const shown = screens[screen];

  const login = useCallback(async () => {
    const statusCode = await signIn(email, password);
    if (statusCode >= 400) {
      setStatus(`تعذر الدخول (${statusCode})`);
      return;
    }
    setStatus('جار التحميل…');
    setSession('in');
  }, [email, password]);

  if (narrow) {
    return (
      <main className="builder-guard">
        <h1>التصميم يحتاج شاشة كمبيوتر</h1>
        <p>
          لوحة التصميم تعمل على شاشة كبيرة. من التلفون تقدر تراجع المتجر كما يراه العميل، أما تعديل
          التصميم نفسه فيحتاج جهاز كمبيوتر.
        </p>
        <a href="/">عرض المتجر</a>
      </main>
    );
  }

  if (session === 'checking') {
    return (
      <main className="builder-login">
        <h1>لوحة المتجر</h1>
        <p>جار التحميل…</p>
      </main>
    );
  }

  if (session === 'out') {
    return (
      <main className="builder-login">
        <h1>لوحة المتجر</h1>
        <p>{status}</p>
        <label>
          البريد
          <input value={email} onChange={(event) => setEmail(event.target.value)} />
        </label>
        <label>
          كلمة السر
          <input type="password" value={password} onChange={(event) => setPassword(event.target.value)} />
        </label>
        <button type="button" onClick={() => void login()}>
          دخول
        </button>
      </main>
    );
  }

  return (
    <div className={shown.frameClass}>
      <header className="builder-bar">
        <strong>{shown.title}</strong>
        <nav className="builder-group">
          {SCREENS.map((item) => (
            <button
              key={item.id}
              type="button"
              className={item.id === screen ? 'on' : ''}
              onClick={() => show(item.id)}
            >
              {item.label}
            </button>
          ))}
        </nav>
        {shown.bar}
      </header>
      {shown.body}
    </div>
  );
}
