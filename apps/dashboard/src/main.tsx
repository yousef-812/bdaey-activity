import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import App from './App';
import './index.css';
// The shop's own stylesheet, scoped to .store-ui, so the canvas is styled like the shop.
import '@bdaey/store-ui/store.css';

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <App />
  </StrictMode>,
);
