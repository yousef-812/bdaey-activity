import { render, screen } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import App from './App';

describe('App', () => {
  it('renders the product title', () => {
    render(<App />);

    expect(screen.getByRole('heading', { level: 1 }).textContent).toContain('dashboard');
  });

  it('states that no features exist yet', () => {
    render(<App />);

    expect(screen.getByText(/Skeleton only/)).toBeTruthy();
  });
});
