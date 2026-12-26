import { render, screen } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { Hero } from './Hero';

describe('Hero', () => {
  it('renders the product name', () => {
    render(<Hero />);

    expect(screen.getByRole('heading', { level: 1 }).textContent).toContain('bdaey');
  });

  it('renders the Arabic tagline', () => {
    render(<Hero />);

    expect(screen.getByText(/اشتراكات/)).toBeTruthy();
  });
});
