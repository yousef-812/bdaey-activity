'use client';

import { useEffect, useState } from 'react';

import { formatPrice } from '@/lib/money';
import type { StoreProduct } from '@/lib/storefront';

/**
 * One product on a shelf, the way the reference shop draws it: the photograph is the card, edge
 * to edge, with three lines under it (name, one line of description, price) and nothing else
 * competing. A second photograph replaces the first while a pointer rests on the card, and on a
 * phone the two actions that would be hover-only elsewhere are always visible.
 */

const SAVED_KEY = 'bdaey.saved.v1';

function readSaved(): string[] {
  try {
    const raw = window.localStorage.getItem(SAVED_KEY);
    const parsed = raw ? JSON.parse(raw) : [];
    return Array.isArray(parsed) ? parsed.filter((id): id is string => typeof id === 'string') : [];
  } catch {
    return [];
  }
}

export function ProductCard({ product }: { product: StoreProduct }) {
  const [saved, setSaved] = useState(false);

  useEffect(() => {
    setSaved(readSaved().includes(product.id));
  }, [product.id]);

  function toggleSaved() {
    const current = readSaved();
    const next = current.includes(product.id)
      ? current.filter((id) => id !== product.id)
      : [...current, product.id];
    try {
      window.localStorage.setItem(SAVED_KEY, JSON.stringify(next));
    } catch {
      // A browser that refuses storage simply does not remember the heart.
    }
    setSaved(next.includes(product.id));
  }

  const href = `/shop/${product.slug}`;

  return (
    <article className={product.available ? 'card' : 'card card-sold-out'}>
      <a className="card-media" href={href} aria-label={product.nameAr}>
        {product.imageUrl ? (
          <img className="card-photo" src={product.imageUrl} alt="" width={480} height={600} loading="lazy" />
        ) : (
          <span className="card-photo card-photo-empty" aria-hidden="true" />
        )}
        {product.hoverImageUrl ? (
          <img
            className="card-photo card-photo-hover"
            src={product.hoverImageUrl}
            alt=""
            width={480}
            height={600}
            loading="lazy"
          />
        ) : null}
        {product.available ? null : <span className="card-pill">نفد</span>}
      </a>

      <div className="card-actions">
        <a className="card-action" href={href} aria-label={`اعرض ${product.nameAr}`}>
          <svg viewBox="0 0 24 24" width="18" height="18" aria-hidden="true">
            <path
              d="M6 8h12l-1 12H7L6 8Zm3 0a3 3 0 0 1 6 0"
              fill="none"
              stroke="currentColor"
              strokeWidth="1.6"
              strokeLinecap="round"
              strokeLinejoin="round"
            />
          </svg>
        </a>
        <button
          type="button"
          className={saved ? 'card-action card-action-saved' : 'card-action'}
          onClick={toggleSaved}
          aria-pressed={saved}
          aria-label={saved ? `أزل ${product.nameAr} من المحفوظ` : `احفظ ${product.nameAr}`}
        >
          <svg viewBox="0 0 24 24" width="18" height="18" aria-hidden="true">
            <path
              d="M12 20s-7-4.4-7-9a4 4 0 0 1 7-2.6A4 4 0 0 1 19 11c0 4.6-7 9-7 9Z"
              fill={saved ? 'currentColor' : 'none'}
              stroke="currentColor"
              strokeWidth="1.6"
              strokeLinecap="round"
              strokeLinejoin="round"
            />
          </svg>
        </button>
      </div>

      <a className="card-name" href={href}>
        {product.nameAr}
      </a>
      {product.description ? <p className="card-line">{product.description}</p> : null}
      <span className="card-price">{formatPrice(product.price)}</span>

      {product.optionValues && product.optionValues.length > 1 ? (
        <ul className="card-swatches">
          {product.optionValues.slice(0, 5).map((value) => (
            <li key={value} className="card-swatch" title={value}>
              <span>{value.slice(0, 1)}</span>
            </li>
          ))}
        </ul>
      ) : null}
    </article>
  );
}
