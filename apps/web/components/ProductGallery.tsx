'use client';

import { useState } from 'react';

/**
 * The product's pictures: the one being looked at, and every other one under it.
 *
 * The first image is rendered on the server by the page, so a visitor with no script still sees
 * a photograph; this component takes over the swapping when the script runs.
 */
export function ProductGallery({ images, name }: { images: string[]; name: string }) {
  const [active, setActive] = useState(0);

  if (images.length === 0) {
    return null;
  }

  const current = images[Math.min(active, images.length - 1)];

  return (
    <div className="gallery">
      <img className="gallery-main" src={current} alt={name} width={720} height={900} />
      {images.length > 1 ? (
        <ul className="gallery-thumbs">
          {images.map((image, at) => (
            <li key={image}>
              <button
                type="button"
                className={at === active ? 'gallery-thumb gallery-thumb-active' : 'gallery-thumb'}
                onClick={() => setActive(at)}
                aria-pressed={at === active}
                aria-label={`${name} ${at + 1}`}
              >
                <img src={image} alt="" width={120} height={150} loading="lazy" />
              </button>
            </li>
          ))}
        </ul>
      ) : null}
    </div>
  );
}
