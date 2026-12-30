'use client';

import { useState } from 'react';

/**
 * The two things a buyer asks before adding to a cart: what size, and when it arrives. Both are
 * closed until asked, because on a phone they would otherwise push the page down for everyone who
 * already knows.
 */
export type AccordionItem = { title: string; body: string };

export function ProductAccordions({ items }: { items: AccordionItem[] }) {
  const [open, setOpen] = useState(-1);

  if (items.length === 0) {
    return null;
  }

  return (
    <div className="accordions">
      {items.map((item, index) => {
        const isOpen = open === index;
        return (
          <div key={item.title} className={isOpen ? 'accordion accordion-open' : 'accordion'}>
            <button
              type="button"
              className="accordion-title"
              aria-expanded={isOpen}
              onClick={() => setOpen(isOpen ? -1 : index)}
            >
              <span>{item.title}</span>
              <span aria-hidden="true">{isOpen ? '−' : '+'}</span>
            </button>
            {isOpen ? <p className="accordion-body">{item.body}</p> : null}
          </div>
        );
      })}
    </div>
  );
}
