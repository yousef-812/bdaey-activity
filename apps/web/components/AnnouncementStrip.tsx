'use client';

import { useEffect, useState } from 'react';

/**
 * The line across the top of the shop. Dismissal is remembered per line: when the owner writes
 * a different announcement, it comes back rather than staying hidden under an old decision.
 */
const KEY = 'bdaey.announcement.dismissed';

export function AnnouncementStrip({ text }: { text: string }) {
  const [hidden, setHidden] = useState(true);

  useEffect(() => {
    setHidden(window.localStorage.getItem(KEY) === text);
  }, [text]);

  if (hidden) {
    return null;
  }

  return (
    <div className="announcement">
      <span>{text}</span>
      <button
        type="button"
        aria-label="إغلاق"
        onClick={() => {
          window.localStorage.setItem(KEY, text);
          setHidden(true);
        }}
      >
        ×
      </button>
    </div>
  );
}

/** How many things are in the cart, read from the cart the buyer already holds. */
export function CartCount() {
  const [count, setCount] = useState(0);

  useEffect(() => {
    const read = () => {
      try {
        const raw = window.localStorage.getItem('bdaey.cart.v1');
        const lines = raw ? JSON.parse(raw) : [];
        setCount(
          (Array.isArray(lines) ? lines : []).reduce(
            (total: number, line: { quantity?: number }) => total + (Number(line.quantity) || 0),
            0,
          ),
        );
      } catch {
        setCount(0);
      }
    };

    read();
    window.addEventListener('storage', read);
    return () => window.removeEventListener('storage', read);
  }, []);

  return <span className="cart-count">{count > 0 ? count : null}</span>;
}
