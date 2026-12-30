'use client';

import { useState } from 'react';

/**
 * The questions a shop answers on every product: how long delivery takes, what happens on a
 * return, how to pay, how to pick a size. Each one renders only when the shop has said something
 * about it, and the first is open so the block never looks like a closed door.
 */
export type FaqItem = { question: string; answer: string };

export function ProductFaq({ items }: { items: FaqItem[] }) {
  const [open, setOpen] = useState(0);

  if (items.length === 0) {
    return null;
  }

  return (
    <section className="faq" aria-label="أسئلة متكررة">
      <h2>أسئلة متكررة</h2>
      <ul>
        {items.map((item, index) => {
          const isOpen = open === index;
          return (
            <li key={item.question} className={isOpen ? 'faq-item faq-open' : 'faq-item'}>
              <button
                type="button"
                className="faq-question"
                aria-expanded={isOpen}
                onClick={() => setOpen(isOpen ? -1 : index)}
              >
                <span>{item.question}</span>
                <span aria-hidden="true">{isOpen ? '−' : '+'}</span>
              </button>
              {isOpen ? <p className="faq-answer">{item.answer}</p> : null}
            </li>
          );
        })}
      </ul>
    </section>
  );
}
